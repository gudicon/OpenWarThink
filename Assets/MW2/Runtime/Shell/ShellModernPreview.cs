using System;
using System.Collections.Generic;
using System.IO;
using MW2.Formats;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>Archive model preview, rendered to an HD target instead of a legacy SHP picture.</summary>
    public static class ShellModernPreview
    {
        static GameObject _model, _cameraObject;
        static Camera _camera;
        static Material _material;
        static RenderTexture _target;
        static readonly List<Material> PreviewMaterials = new List<Material>();
        static readonly List<Mesh> Meshes = new List<Mesh>();
        static string _key, _failure;
        static Bounds _bounds;
        static float _orbit, _zoom = 1, _renderedOrbit, _renderedZoom;
        static bool _renderDirty = true;
        static float _lastTurnTime, _resumeTurnAt;
        internal static float InspectionYaw => _orbit;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Initialize()
        { Mw2Mods.Changed -= Clear; Mw2Mods.Changed += Clear; }

        public static void Clear()
        {
            if (_model != null) UnityEngine.Object.Destroy(_model);
            foreach (var mesh in Meshes) if (mesh != null) UnityEngine.Object.Destroy(mesh);
            foreach (var material in PreviewMaterials) if (material != null) UnityEngine.Object.Destroy(material);
            PreviewMaterials.Clear();
            Meshes.Clear(); _model = null; _key = null; _failure = null; _orbit = 0; _zoom = 1;
            if (_target != null) { _target.Release(); UnityEngine.Object.Destroy(_target); _target = null; }
            if (_cameraObject != null) UnityEngine.Object.Destroy(_cameraObject);
            if (_material != null) UnityEngine.Object.Destroy(_material);
            _cameraObject = null; _camera = null; _material = null; _renderDirty = true;
            _lastTurnTime = Time.realtimeSinceStartup; _resumeTurnAt = 0;
        }

        public static void Draw(Mw2Shell shell, Rect content)
        {
            ShellAnim picture = null;
            int mechIndex = -1;
            foreach (var anim in shell.Anims.DisplayItems)
            {
                if (anim.Has(ShellAnim.Hidden | ShellAnim.Dead) || !anim.Name.StartsWith("a", StringComparison.OrdinalIgnoreCase)) continue;
                int index = shell.Data.Tables.FindMech(anim.Name.Substring(1));
                if (index >= 0) { picture = anim; mechIndex = index; break; }
            }
            if (picture == null) { if (_key != null) Clear(); return; }
            float x = picture.X - 4, y = picture.Y - 4, w = picture.W + 8, h = picture.H + 8;
            var rect = new Rect(content.x + x / 640 * content.width, content.y + y / 480 * content.height,
                w / 640 * content.width, h / 480 * content.height);
            Render(shell, shell.Data.Tables.MechModel(mechIndex), rect);
        }

        /// <summary>The mech of the screen's shown "a&lt;code&gt;" picture rendered into a given rectangle; false without one.</summary>
        public static bool Picture(Mw2Shell shell, Rect rect)
        {
            foreach (var anim in shell.Anims.DisplayItems)
            {
                if (anim.Has(ShellAnim.Hidden | ShellAnim.Dead) || !anim.Name.StartsWith("a", StringComparison.OrdinalIgnoreCase)) continue;
                int index = shell.Data.Tables.FindMech(anim.Name.Substring(1));
                if (index < 0) continue;
                Render(shell, shell.Data.Tables.MechModel(index), rect);
                return true;
            }
            if (_key != null) Clear();
            return false;
        }

        public static void Showcase(Mw2Shell shell, Rect rect)
        {
            int chassis = InstantAction.Chassis[InstantAction.Selected];
            if (chassis < 0) { if (_key != null) Clear(); return; }
            // The MEK the mission would load: the chosen variant, else the chassis' own (code + "00STD").
            int p = InstantAction.Selected;
            string mek = InstantAction.VariantOn[p] && InstantAction.Variants[p].Count > 0
                ? InstantAction.Variants[p][Mathf.Clamp(InstantAction.VariantIndex[p], 0, InstantAction.Variants[p].Count - 1)]
                : Formats.NetMechTable.Mek(shell.Data.Tables.MechCode(chassis), 0);
            Render(shell, shell.Data.Tables.MechModel(chassis), rect, mek);
        }

        public static void Mech(Mw2Shell shell, MechRecord mech, Rect rect)
        {
            if (mech == null) return;
            int index = shell.Data.Tables.FindMech(mech.Code);
            if (index < 0) index = shell.Data.Tables.FindMech(mech.MekName);
            if (index >= 0) Render(shell, shell.Data.Tables.MechModel(index), rect, mech.MekName);
        }

        public static void Inspect(Rect rect)
        {
            int id = GUIUtility.GetControlID(0x434d50, FocusType.Passive, rect);
            var e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && rect.Contains(e.mousePosition))
            { _resumeTurnAt = Time.realtimeSinceStartup + 3; if (e.clickCount > 1) { _orbit = 0; _zoom = 1; } GUIUtility.hotControl = id; e.Use(); }
            if (GUIUtility.hotControl == id)
            {
                if (e.type == EventType.MouseDrag) { AdjustInspection(e.delta.x * .55f, 0); e.Use(); }
                if (e.type == EventType.MouseUp) { GUIUtility.hotControl = 0; e.Use(); }
            }
            if (e.type == EventType.ScrollWheel && rect.Contains(e.mousePosition)) { AdjustInspection(0, e.delta.y * .045f); e.Use(); }
        }

        internal static int VisiblePixels()
        {
            if (_target == null) return 0;
            var prior = RenderTexture.active;
            var read = new Texture2D(_target.width, _target.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = _target;
                read.ReadPixels(new Rect(0,0,_target.width,_target.height),0,0); read.Apply();
                int count = 0;
                foreach (var pixel in read.GetPixels32()) if (pixel.a > 32) count++;
                return count;
            }
            finally { RenderTexture.active = prior; UnityEngine.Object.Destroy(read); }
        }

        internal static ulong FrameHash()
        {
            if (_target == null) return 0;
            var prior = RenderTexture.active;
            var read = new Texture2D(_target.width, _target.height, TextureFormat.RGBA32, false);
            try
            {
                RenderTexture.active = _target;
                read.ReadPixels(new Rect(0,0,_target.width,_target.height),0,0); read.Apply();
                ulong hash = 14695981039346656037UL;
                foreach (var pixel in read.GetPixels32())
                {
                    hash = unchecked((hash ^ pixel.r) * 1099511628211UL);
                    hash = unchecked((hash ^ pixel.g) * 1099511628211UL);
                    hash = unchecked((hash ^ pixel.b) * 1099511628211UL);
                    hash = unchecked((hash ^ pixel.a) * 1099511628211UL);
                }
                return hash;
            }
            finally { RenderTexture.active = prior; UnityEngine.Object.Destroy(read); }
        }

        internal static void AdjustInspection(float yaw, float zoom)
        { _orbit += yaw; _zoom = Mathf.Clamp(_zoom + zoom, .7f, 1.5f); _resumeTurnAt = Time.realtimeSinceStartup + 3; }

        static List<Formats.WeaponDef> _weaponTable;

        /// <summary>The weapons of a MEK (name, projectile type, AMS, section) for the MWO model's barrels; null when unknown.</summary>
        static List<(string, int, bool, int)> MekWeapons(Mw2Shell shell, string mek)
        {
            if (string.IsNullOrEmpty(mek)) return null;
            try
            {
                byte[] data = InstantAction.LoadMek(shell.Data, mek);
                if (data == null) return null;
                var loadout = Formats.MekLoadout.Decode(data);
                if (_weaponTable == null) _weaponTable = Formats.WeaponTable.Get(shell.GameFolder);
                var r = new List<(string, int, bool, int)>();
                for (int i = 0; i < loadout.WeaponIds.Count; i++)
                {
                    int type = loadout.WeaponIds[i] / 100;
                    if (type < 0 || type >= _weaponTable.Count) continue;
                    var def = _weaponTable[type];
                    r.Add((def.Name, def.ProjectileType, def.IsAms, loadout.WeaponSections[i]));
                }
                return r;
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is ArgumentException || e is IndexOutOfRangeException)
            {
                Debug.LogWarning("COMMAND preview: MEK " + mek + ": " + e.Message);
                return null;
            }
        }

        static void Render(Mw2Shell shell, string model, Rect rect, string mek = null)
        {

            if (string.IsNullOrEmpty(model)) { Debug.LogWarning("COMMAND preview: empty model name"); return; }
            // The mech table holds up to nine characters (centurion, highlande, trebuchet, vindicato, whitworth); the
            // archive and a GPS record's model field only the first eight (BWD CENTURIO ...).
            model = Formats.NetMechTable.Model8(model);
            string key = mek == null ? model : model + "|" + mek;
            if (_key != key)
            {
                Clear(); _key = key;
                try
                {
                    // Shader assets may be present in the player shader table without a Resources path entry.
                    // Resolve their declared shader name as well; never silently leave the showroom empty.
                    var shader = Resources.Load<Shader>("CommandPreview") ?? Shader.Find("MW2/CommandPreview");
                    if (shader == null || !shader.isSupported) shader = Shader.Find("MW2/VertexColorLit");
                    if (shader == null || !shader.isSupported) throw new InvalidOperationException("No supported preview shader is available");
                    _material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                    var palette = new Color32[256];
                    for (int i = 0; i < palette.Length; i++) palette[i] = new Color32(150, 165, 180, 255);
                    _model = MechAssembler.Build(shell.Prj, model, palette, _material, meshSink: (_, mesh) => Meshes.Add(mesh));
                    // This root is active only for the isolated manual camera pass. Keep it near zero
                    // so subpixel camera movement does not lose float precision at a distant world origin.
                    _model.transform.position = Vector3.zero;
                    bool replaced = _model.TryGetComponent<Mw2MwoMech>(out var replacement) && replacement.PrepareMenuPreview(MekWeapons(shell, mek));
                    if (replaced)
                    {
                        foreach (var renderer in _model.GetComponentsInChildren<Renderer>())
                        {
                            if (!renderer.enabled) continue;
                            var materials = renderer.sharedMaterials;
                            for (int i = 0; i < materials.Length; i++)
                            {
                                var source = materials[i];
                                var studio = new Material(source) { shader = shader, hideFlags = HideFlags.HideAndDontSave };
                                studio.SetFloat("_UseTextures", source.HasProperty("_Diffuse") ? 1 : 0);
                                materials[i] = studio; PreviewMaterials.Add(studio);
                            }
                            renderer.sharedMaterials = materials;
                        }
                    }
                    Debug.Log("COMMAND preview source " + model + ": " + (replaced ? "mod replacement " + replacement.Mech : "archive"));
                    foreach (var component in _model.GetComponentsInChildren<MonoBehaviour>()) component.enabled = false;
                    foreach (var transform in _model.GetComponentsInChildren<Transform>(true)) transform.gameObject.layer = 30;
                    _bounds = Mw2MissionBuilder.MechBounds(_model);
                    foreach (var renderer in _model.GetComponentsInChildren<Renderer>())
                    {
                        uint hash = 2166136261;
                        foreach (char ch in renderer.gameObject.name) hash = unchecked((hash ^ ch) * 16777619);
                        var block = new MaterialPropertyBlock(); renderer.GetPropertyBlock(block);
                        block.SetColor("_BaseColor", new Color(.25f, .28f, .30f, 1));
                        block.SetFloat("_PartSeed", (hash % 100) / 100f);
                        block.SetFloat("_AccentAmount", hash % 9 == 0 ? .7f : 0);
                        block.SetVector("_ModelCenter", _bounds.center);
                        block.SetFloat("_ModelScale", Mathf.Max(_bounds.size.y, 1));
                        renderer.SetPropertyBlock(block);
                    }
                    Debug.Log("COMMAND preview built " + model + ": renderers=" + _model.GetComponentsInChildren<Renderer>().Length + ", centre=" + _bounds.center + ", size=" + _bounds.size + ", shader=" + shader.name + ", supported=" + shader.isSupported);
                    _model.SetActive(false);
                    _cameraObject = new GameObject("COMMAND model preview") { hideFlags = HideFlags.HideAndDontSave };
                    _camera = _cameraObject.AddComponent<Camera>();
                    _camera.enabled = false; _camera.cullingMask = 1 << 30;
                    _camera.clearFlags = CameraClearFlags.SolidColor;
                    _camera.backgroundColor = Color.clear;
                    _camera.orthographic = true;
                    _camera.nearClipPlane = .01f;
                }
                catch (Exception e) { _failure = "Model preview unavailable"; Debug.LogWarning("COMMAND preview " + model + ": " + e.Message); if (_model != null) _model.SetActive(false); }
            }
            if (_model == null || _camera == null)
            {
                if (_failure != null) GUI.Label(rect, _failure, new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter,
                    wordWrap = true, fontSize = Mathf.RoundToInt(16 * Mathf.Clamp(Screen.height/900f,.65f,2.5f)), normal = { textColor = new Color(.65f,.7f,.75f) } });
                return;
            }
            if (Event.current.type != EventType.Repaint) return;
            float now = Time.realtimeSinceStartup;
            float turnDelta = Mathf.Clamp(now - Mathf.Max(_lastTurnTime, _resumeTurnAt), 0, .1f);
            _lastTurnTime = now;
            // One steady revolution per 30 seconds; no sinusoidal camera sway.
            if (GUIUtility.hotControl == 0) _orbit = Mathf.Repeat(_orbit - turnDelta * 12, 360);
            int tw = Mathf.Clamp(Mathf.CeilToInt(rect.width), 128, 1536), th = Mathf.Clamp(Mathf.CeilToInt(rect.height), 128, 1536);
            if (_target == null || _target.width != tw || _target.height != th)
            {
                if (_target != null) { _target.Release(); UnityEngine.Object.Destroy(_target); }
                _target = new RenderTexture(tw, th, 24) { antiAliasing = 4, hideFlags = HideFlags.HideAndDontSave };
                _target.Create(); _camera.targetTexture = _target; _renderDirty = true;
            }
            if (!_renderDirty && _renderedOrbit == _orbit && _renderedZoom == _zoom)
            {
                GUI.DrawTexture(rect, _target, ScaleMode.StretchToFill, true);
                return;
            }
            float radius = Mathf.Max(_bounds.extents.magnitude, 1);
            _camera.aspect = (float)tw / th;
            _camera.orthographicSize = Mathf.Max(_bounds.extents.y, _bounds.extents.x / _camera.aspect) * 1.3f * _zoom;
            _camera.farClipPlane = radius * 8;
            var direction = Quaternion.Euler(6, -28 + _orbit, 0) * Vector3.forward;
            _camera.transform.position = _bounds.center - direction * radius * 3;
            _camera.transform.LookAt(_bounds.center);
            var previous = RenderTexture.active;
            try { _model.SetActive(true); _camera.Render(); }
            finally { _model.SetActive(false); RenderTexture.active = previous; }
            _renderedOrbit = _orbit; _renderedZoom = _zoom; _renderDirty = false;
            GUI.DrawTexture(rect, _target, ScaleMode.StretchToFill, true);
        }
    }
}

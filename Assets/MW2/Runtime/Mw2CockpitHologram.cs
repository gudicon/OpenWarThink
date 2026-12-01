using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MW2
{
    public partial class Mw2Cockpit
    {
        Camera _holoCamera;
        RenderTexture _holoSelf, _holoTarget;
        Material[] _holoMaterials;

        void UpdateFlightHolograms()
        {
            if (!FlightHudEnabled || HudState == 0) return;
            bool damage = false;
            for (int i = 0; i < WindowModes.Length; i++)
                if (WindowModes[i] == 1 && !WindowHidden(WindowGauges[i])) damage = true;
            if (damage) RenderFlightHologram(_combat, _combat, ref _holoSelf, true);
            _holoTarget = null;
            if (_targetViewGauge < 0 || TargetViewMode == 0 ||
                (_targetViewGauge == 17 && (!RadarAvailable || TargetSensorHidden()))) return;
            var target = _combat.Target;
            if (target != null && !target.Destroyed) RenderFlightHologram(target, target, ref _holoTarget, false);
            else if (_combat.TargetStructure != null && !_combat.TargetStructure.Destroyed)
                RenderFlightHologram(_combat.TargetStructure, null, ref _holoTarget, false);
        }

        // Draw mesh geometry with override materials: world layers, materials and property blocks are untouched.
        void RenderFlightHologram(Component root, Mw2MechCombat unit, ref RenderTexture texture, bool self)
        {
            if (_holoMaterials == null)
            {
                var shader = Resources.Load<Shader>("FlightHologram");
                if (shader == null) return;
                _holoMaterials = new Material[3];
                for (int i = 0; i < 3; i++) _holoMaterials[i] = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            }
            _holoMaterials[0].SetColor("_Mw2HoloTint", FlightInk);
            _holoMaterials[1].SetColor("_Mw2HoloTint", new Color(1,.65f,.08f));
            _holoMaterials[2].SetColor("_Mw2HoloTint", new Color(1,.15f,.06f));
            root.TryGetComponent<Mw2LodGroup>(out var lods);
            int previous = lods != null ? lods.Current : 0;
            var commands = new CommandBuffer { name = "MW2 HUD hologram" };
            try
            {
                if (lods != null) lods.Show(1);
                // The model in use: a replacement (MWO mech, detailed Panther) where a mod shows one, else the MW2 parts.
                _holoParts.Clear();
                _holoSkinned.Clear();
                if (!(root.TryGetComponent<Mw2MwoMech>(out var mwo) && mwo.HologramParts(_holoParts)))
                {
                    root.TryGetComponent<Mw2PantherRemodel>(out var panther);
                    foreach (var renderer in root.GetComponentsInChildren<Renderer>())
                    {
                        if (!renderer.enabled || renderer is ParticleSystemRenderer || renderer is LineRenderer ||
                            (lods != null && lods.Shell.Contains(renderer))) continue;
                        if (renderer is SkinnedMeshRenderer skinned) { if (skinned.sharedMesh != null) _holoSkinned.Add(skinned); continue; }
                        Mesh mesh = renderer.TryGetComponent<MeshFilter>(out var filter) ? filter.sharedMesh : null;
                        if (panther != null) mesh = panther.HologramMesh(renderer) ?? mesh;
                        if (mesh != null) _holoParts.Add((mesh, renderer.localToWorldMatrix, renderer.transform));
                    }
                }
                if (_holoParts.Count == 0 && _holoSkinned.Count == 0) return;
                Bounds bounds = _holoSkinned.Count > 0 ? _holoSkinned[0].bounds : default;
                foreach (var skinned in _holoSkinned) bounds.Encapsulate(skinned.bounds);
                for (int i = 0; i < _holoParts.Count; i++)
                {
                    var (mesh, matrix, _) = _holoParts[i];
                    var b = mesh.bounds;
                    for (int corner = 0; corner < 8; corner++)
                    {
                        var point = matrix.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents,
                            new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1)));
                        if (i == 0 && corner == 0 && _holoSkinned.Count == 0) bounds = new Bounds(point, Vector3.zero); else bounds.Encapsulate(point);
                    }
                }
                // One persistent high-resolution surface per view; no per-frame texture allocation.
                var surface = self ? _holoSelf : _flightTargetSurface;
                if (surface == null)
                {
                    surface = new RenderTexture(384,384,24,RenderTextureFormat.ARGB32) { filterMode=FilterMode.Bilinear, name="MW2 hologram" };
                    surface.Create();
                    if (self) _holoSelf=surface; else _flightTargetSurface=surface;
                }
                texture=surface;
                if (_holoCamera == null)
                {
                    var go = new GameObject("MW2 hologram camera") { hideFlags=HideFlags.HideAndDontSave };
                    _holoCamera=go.AddComponent<Camera>(); _holoCamera.enabled=false;
                    _holoCamera.cullingMask=0; _holoCamera.clearFlags=CameraClearFlags.SolidColor;
                    _holoCamera.backgroundColor=Color.clear; _holoCamera.orthographic=true;
                    _holoCamera.allowHDR=false; _holoCamera.allowMSAA=false;
                }
                // Target: as the original window (0x1006606e) sees it, level along the player's bearing to the target, from
                // behind that bearing (the target as seen from the cockpit). Own mech: a three-quarter view from the front.
                Vector3 view;
                if (self) view=root.transform.rotation*new Vector3(.65f,.15f,1).normalized;
                else
                {
                    var bearing=root.transform.position-transform.position;
                    bearing.y=0;
                    view=bearing.sqrMagnitude>1e-6f ? -bearing.normalized : -transform.forward;
                }
                float radius=Mathf.Max(.5f,bounds.extents.magnitude);
                _holoCamera.transform.SetPositionAndRotation(bounds.center+view*radius*3,Quaternion.LookRotation(-view,Vector3.up));
                // Fit projected bounds instead of a bounding sphere (which wastes space on tall mechs).
                float halfWidth=0, halfHeight=0;
                for (int corner=0;corner<8;corner++)
                {
                    Vector3 offset=new Vector3((corner&1)==0 ? -bounds.extents.x : bounds.extents.x,
                        (corner&2)==0 ? -bounds.extents.y : bounds.extents.y,(corner&4)==0 ? -bounds.extents.z : bounds.extents.z);
                    halfWidth=Mathf.Max(halfWidth,Mathf.Abs(Vector3.Dot(offset,_holoCamera.transform.right)));
                    halfHeight=Mathf.Max(halfHeight,Mathf.Abs(Vector3.Dot(offset,_holoCamera.transform.up)));
                }
                _holoCamera.orthographicSize=Mathf.Max(.5f,Mathf.Max(halfWidth,halfHeight)*1.08f);
                _holoCamera.nearClipPlane=.01f; _holoCamera.farClipPlane=radius*6;
                _holoCamera.targetTexture=surface;
                commands.SetGlobalVector("_Mw2HoloBounds",new Vector4(bounds.min.y,1/Mathf.Max(.01f,bounds.size.y),0,0));
                root.TryGetComponent<Mw2HitMap>(out var hitMap);
                int Damage(Transform part)
                {
                    int damage=0;
                    if (unit != null && hitMap != null && part != null)
                    {
                        int section=hitMap.SectionOf(part);
                        if (section >= 0 && section < unit.Internal.Length)
                        {
                            int palette=MW2.Formats.HudLayout.DamageColor(unit.Front[section]/Mathf.Max(1,unit.ArmorFactor),unit.Rear[section]/Mathf.Max(1,unit.ArmorFactor),unit.Internal[section],
                                unit.DamageScale != null && section < unit.DamageScale.Length ? unit.DamageScale[section] : 0,unit.Internal[section]<=0);
                            damage=palette==0 || palette==11 ? 2 : palette==3 ? 1 : 0;
                        }
                    }
                    return damage;
                }
                foreach (var (mesh, matrix, part) in _holoParts)
                    for (int sub=0;sub<mesh.subMeshCount;sub++) commands.DrawMesh(mesh,matrix,_holoMaterials[Damage(part)],sub,0);
                foreach (var skinned in _holoSkinned)
                    for (int sub=0;sub<skinned.sharedMesh.subMeshCount;sub++) commands.DrawRenderer(skinned,_holoMaterials[Damage(skinned.transform)],sub,0);
                _holoCamera.AddCommandBuffer(CameraEvent.BeforeForwardOpaque,commands);
                _holoCamera.Render();
            }
            finally
            {
                if (_holoCamera != null) _holoCamera.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque,commands);
                commands.Release();
                if (lods != null && previous != 0) lods.Show(previous);
            }
        }
        readonly List<SkinnedMeshRenderer> _holoSkinned = new List<SkinnedMeshRenderer>();
        readonly List<(Mesh mesh, Matrix4x4 matrix, Transform part)> _holoParts = new List<(Mesh, Matrix4x4, Transform)>();
        RenderTexture _flightTargetSurface;

        void DrawFlightHologram(Rect rect, RenderTexture texture)
        {
            if (texture == null) return;
            GUI.DrawTexture(rect,texture,ScaleMode.ScaleToFit,true);
        }

        void ReleaseFlightHolograms()
        {
            if (_holoCamera != null) Destroy(_holoCamera.gameObject);
            foreach (var surface in new[] { _holoSelf,_flightTargetSurface })
                if (surface != null) { surface.Release(); Destroy(surface); }
            if (_holoMaterials != null) foreach (var material in _holoMaterials) if (material != null) Destroy(material);
        }
    }
}

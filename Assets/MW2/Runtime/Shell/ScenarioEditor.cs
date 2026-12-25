using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MW2.Formats;
using UnityEngine;
using UnityEngine.Rendering;

namespace MW2.Shell
{
    /// <summary>
    /// The scenario editor, a tool switched on by the Scenario Editor mod (tools/scenario-editor.json, Mw2ModTools) and
    /// opened from Mercenary -> Scenario Editor. Laid out after the mission editor of tactical games of the 2000s: the
    /// chosen map seen from above (the map's own terrain, roads and buildings built by the mission builder, named
    /// structures labelled), zoom and pan, icons of the units and lines of the routes. Modes UNITS, GROUPS, ROUTES and
    /// TRIGGERS: a double click on free ground adds an object of the mode, a double click on an icon opens its
    /// properties; icons are selected and dragged with the mouse and deleted with Delete. PREVIEW plays the current
    /// scenario (saved or not) through ScenarioRun and comes back with the same view, selection and edits; SAVE keeps it
    /// for editing (Scenarios/Editor), EXPORT writes the checked scenario that Mercenary -> Play Scenario plays.
    /// Port addition with no counterpart in the original program.
    /// </summary>
    public sealed partial class ScenarioEditor : MonoBehaviour
    {
        enum Page { Start, Loading, Edit, Preview }
        public enum Mode { Units, Groups, Routes, Triggers, Objectives }
        enum DialogKind { None, Unit, Group, Point, Trigger, Objective, SaveAs, ConfirmExit }

        /// <summary>What survives a preview and closing the editor: the scenario, its file, the view and the selection.</summary>
        sealed class State
        {
            public Scenario Scenario;
            public string Path;
            public bool Dirty;
            public bool ViewSet;
            public Vector3 Center;
            public float Size = 250f;
            public Mode Mode = Mode.Units;
            public string Unit, Group, Trigger, Objective;
            public int Point = -1;
            /// <summary>The scenario as last remembered and the edit history (kept through a preview).</summary>
            public string Snapshot;
            public readonly List<string> Undo = new List<string>(), Redo = new List<string>();
            /// <summary>Further selected mechs besides Unit (box, Shift+click, a paste).</summary>
            public readonly HashSet<string> Selection = new HashSet<string>();
        }

        static State _state;
        static ScenarioEditor _instance;
        static string _lastModel = "commando", _lastMek = "";

        public static bool IsOpen => _instance != null;
        /// <summary>For the checks: the scenario being edited (null when the editor never opened one).</summary>
        public static Scenario Current => _state?.Scenario;

        Mw2Shell _shell;
        Page _page = Page.Start;
        string _status = "";
        readonly List<ScenarioProblem> _problems = new List<ScenarioProblem>();
        NetMechTable _mechs;
        GameObject _map;
        Bounds _mapBounds;
        /// <summary>The map's named structures; index is the structure's place among the mission's GT records.</summary>
        readonly List<(string name, Vector3 at, int index)> _landmarks = new List<(string, Vector3, int)>();
        /// <summary>Every structure of the map, named or not (GT record place and centre).</summary>
        readonly List<(Vector3 at, int index)> _allStructures = new List<(Vector3, int)>();
        Camera _cam;
        bool _camSaved, _camOrtho, _cloudsWere;
        float _camFov, _camNear, _camFar;
        readonly ShellOptionsLook _big = new ShellOptionsLook(42f);
        readonly ShellOptionsLook _ui = new ShellOptionsLook(62f);
        Vector2 _scroll, _panelScroll, _dialogScroll;
        string _deleteDraft;
        Material _lineMaterial;
        GUIStyle _label;

        // ---- opening and closing ----

        /// <summary>Mercenary -> Scenario Editor (Mw2ModTools "scenario-editor").</summary>
        public static void Open(Mw2Shell shell)
        {
            if (_instance != null || ScenarioRun.Running || shell == null || shell.Prj == null) return;
            var go = new GameObject("MW2 scenario editor");
            var editor = go.AddComponent<ScenarioEditor>();
            editor._shell = shell;
            editor._mechs = new NetMechTable(shell.Prj);
            _instance = editor;
            shell.enabled = false;
            Debug.Log("MW2 scenario editor: opened");
        }

        void OnDestroy()
        {
            if (_instance == this) _instance = null;
            if (_lineMaterial != null) Destroy(_lineMaterial);
        }

        void Exit()
        {
            DestroyMap();
            RestoreCamera();
            Debug.Log("MW2 scenario editor: closed");
            Destroy(gameObject);
            ScenarioRun.ReturnToShell(_shell);
        }

        void NewScenario(ScenarioMaps.Map map)
        {
            _importNotes.Clear();
            _zoneOf.Clear();
            if (_importOrders && ImportMission(map) is Scenario imported)
            {
                var playerGroup = imported.PlayerUnit?.Group ?? imported.Groups.FirstOrDefault()?.Id;
                _state = new State { Scenario = imported, Dirty = true, Group = playerGroup };
                _problems.Clear();
                StartCoroutine(BuildMap());
                return;
            }
            if (_importOrders) return;
            var s = new Scenario
            {
                Name = "New scenario", Map = map.Ref, VictorySound = Radio.VictorySound, DefeatSound = Radio.DefeatSound,
                LeavingSound = Radio.LeavingSound, LeftSound = Radio.LeftSound
            };
            s.Groups.Add(new ScenarioGroup { Id = s.NewId("g"), Name = "Player lance", Side = ScenarioGroup.Friendly });
            _state = new State { Scenario = s, Dirty = true, Group = s.Groups[0].Id };
            _problems.Clear();
            StartCoroutine(BuildMap());
        }

        void OpenFile(string path)
        {
            var s = ScenarioStore.Read(path, out string error);
            if (s == null) { _status = error; return; }
            _state = new State { Scenario = s, Path = path };
            _importNotes.Clear();
            _zoneOf.Clear();
            foreach (var o in s.Objectives) KeepZone(o);
            _problems.Clear();
            StartCoroutine(BuildMap());
        }

        // ---- the map seen from above ----

        IEnumerator BuildMap()
        {
            _page = Page.Loading;
            yield return null;
            yield return null;
            var maps = ScenarioRun.Maps(_shell);
            var map = maps.Find(_state.Scenario.Map);
            if (map == null)
            {
                _status = maps.Problem(_state.Scenario.Map);
                _page = Page.Start;
                yield break;
            }
            DestroyMap();
            try
            {
                Mw2MechCombat.NetGame = false;
                // The map alone: its units, nav points, orders, weather and music are left out.
                Mw2MissionBuilder.MissionOverride = m =>
                {
                    m.Spawns.Clear();
                    m.Teams.Clear();
                    m.NavPoints.Clear();
                    m.Weather = null;
                    m.CdTrack = -1;
                };
                using (maps.Open(_state.Scenario.Map, _shell.Prj))
                    _map = Mw2MissionBuilder.Build(_shell.Prj, _shell.GameFolder, map.Prefix, null, 1, null);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                _status = "The map could not be built: " + e.Message;
            }
            finally
            {
                Mw2MissionBuilder.MissionOverride = null;
            }
            if (_map == null)
            {
                _page = Page.Start;
                yield break;
            }
            SetupView();
            AfterImport();
            _page = Page.Edit;
            Debug.Log($"MW2 scenario editor: map {map.Prefix} ({map.Title}), {_landmarks.Count} named structures, " +
                      $"bounds {_mapBounds.min:0}..{_mapBounds.max:0}");
        }

        void DestroyMap()
        {
            if (_map != null)
            {
                _map.SetActive(false);
                Destroy(_map);
            }
            _map = null;
        }

        void SetupView()
        {
            // The sky dome, the fog and the volumetric clouds belong to a view from the ground; from above they would hide
            // the map.
            foreach (var sky in _map.GetComponentsInChildren<Mw2FollowCameraXZ>(true)) sky.gameObject.SetActive(false);
            if (_map.TryGetComponent<Mw2Atmosphere>(out var atmosphere))
            {
                atmosphere.FogDistance = 0f;
                atmosphere.DensityA = 0f;
            }
            if (Mw2VolumetricClouds.Host != null && Mw2VolumetricClouds.Host.enabled)
            {
                _cloudsWere = true;
                Mw2VolumetricClouds.Host.enabled = false;
            }
            Physics.SyncTransforms();
            bool any = false;
            _mapBounds = new Bounds(Vector3.zero, Vector3.one * 200f);
            foreach (var r in _map.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || r.bounds.size.x > 4000f || r.bounds.size.z > 4000f) continue;   // the 40 km ground square
                if (!any) { _mapBounds = r.bounds; any = true; }
                else _mapBounds.Encapsulate(r.bounds);
            }
            _landmarks.Clear();
            _allStructures.Clear();
            foreach (var d in _map.GetComponentsInChildren<Mw2Destructible>())
            {
                var at = d.Position;
                _allStructures.Add((at, d.Index));
                if (!string.IsNullOrEmpty(d.DisplayName) && d.DisplayName.Length > 1) _landmarks.Add((d.DisplayName, at, d.Index));
            }
            _cam = Camera.main;
            if (_cam == null)
            {
                _cam = new GameObject("Scenario editor camera").AddComponent<Camera>();
                _cam.tag = "MainCamera";
            }
            if (!_camSaved)
            {
                _camSaved = true;
                _camOrtho = _cam.orthographic;
                _camFov = _cam.fieldOfView;
                _camNear = _cam.nearClipPlane;
                _camFar = _cam.farClipPlane;
            }
            if (!_state.ViewSet)
            {
                _state.ViewSet = true;
                var units = _state.Scenario.Units;
                _state.Center = units.Count > 0
                    ? new Vector3(units.Average(u => u.X), 0f, units.Average(u => u.Z))
                    : new Vector3(_mapBounds.center.x, 0f, _mapBounds.center.z);
                float aspect = Screen.width / (float)Mathf.Max(1, Screen.height);
                _state.Size = Mathf.Clamp(Mathf.Max(_mapBounds.extents.z, _mapBounds.extents.x / aspect) * 0.6f, 80f, 1500f);
            }
            ApplyCamera();
        }

        void ApplyCamera()
        {
            if (_cam == null) return;
            _state.Size = Mathf.Clamp(_state.Size, 15f, 4000f);
            float top = Mathf.Max(_mapBounds.max.y, 50f) + 200f;
            _cam.orthographic = true;
            _cam.orthographicSize = _state.Size;
            _cam.transform.SetPositionAndRotation(new Vector3(_state.Center.x, top, _state.Center.z), Quaternion.Euler(90f, 0f, 0f));
            _cam.nearClipPlane = 1f;
            _cam.farClipPlane = top - Mathf.Min(_mapBounds.min.y, -50f) + 200f;
        }

        void RestoreCamera()
        {
            if (_cam != null && _camSaved)
            {
                _cam.orthographic = _camOrtho;
                _cam.fieldOfView = _camFov;
                _cam.nearClipPlane = _camNear;
                _cam.farClipPlane = _camFar;
                _cam.clearFlags = CameraClearFlags.SolidColor;
                _cam.backgroundColor = Color.black;
            }
            _camSaved = false;
            if (_cloudsWere && Mw2VolumetricClouds.Host != null) Mw2VolumetricClouds.Host.enabled = true;
            _cloudsWere = false;
        }

        Vector2 ToGui(Vector3 world)
        {
            var p = _cam.WorldToScreenPoint(world);
            return new Vector2(p.x, Screen.height - p.y);
        }

        Vector3 ToWorld(Vector2 gui)
        {
            var w = _cam.ScreenToWorldPoint(new Vector3(gui.x, Screen.height - gui.y, 10f));
            return new Vector3(w.x, 0f, w.z);
        }

        float PixelsPerMetre => Screen.height / (2f * _state.Size);

        /// <summary>
        /// The walkable floors under (x, z), lowest first: the surfaces World_GroundHeight 0x100186b1 can stand a unit on
        /// (collision types 0 box top and 5 surface, Mw2Surface), and 0 (the engine's ground) when no surface lies at or
        /// below it.
        /// </summary>
        static List<float> Floors(float x, float z)
        {
            Physics.SyncTransforms();
            var from = new Vector3(x, 20000f, z);
            var hits = Physics.RaycastAll(from, Vector3.down, 40000f, Mw2HitPart.MovementMask, QueryTriggerInteraction.Ignore);
            var list = new List<float>();
            foreach (var h in hits)
            {
                var s = h.collider.GetComponentInParent<Mw2Surface>();
                if (s == null || !s.Walkable) continue;
                if (!list.Any(y => Mathf.Abs(y - h.point.y) < 0.5f)) list.Add(h.point.y);
            }
            list.Sort();
            // 0x100186b1 gives 0 (_DAT_100871d8) where no surface lies below the point: under a hangar's roof, whose floor
            // is the engine's ground and has no polygon of its own, a unit at height 0 stands on that ground.
            if (list.Count == 0 || list[0] > 0.5f) list.Insert(0, 0f);
            return list;
        }

        /// <summary>The floor at (x, z) nearest the height <paramref name="near"/> (the lowest when NaN).</summary>
        static float Floor(float x, float z, float near = float.NaN)
        {
            var floors = Floors(x, z);
            if (float.IsNaN(near)) return floors[0];
            return floors.OrderBy(y => Mathf.Abs(y - near)).First();
        }

        // ---- per frame ----

        void Update()
        {
            if (_page != Page.Edit || _dialog != DialogKind.None || _cam == null) return;
            if (GUIUtility.keyboardControl != 0) return;
#if ENABLE_LEGACY_INPUT_MANAGER
            // Ctrl+S, Ctrl+D... are commands, not panning.
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftCommand)) { ApplyCamera(); return; }
            float pan = _state.Size * 1.2f * Time.unscaledDeltaTime;
            var move = Vector3.zero;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) move.x -= pan;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) move.x += pan;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) move.z += pan;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) move.z -= pan;
            if (Input.GetKey(KeyCode.Equals) || Input.GetKey(KeyCode.KeypadPlus)) _state.Size *= 1f - Time.unscaledDeltaTime;
            if (Input.GetKey(KeyCode.Minus) || Input.GetKey(KeyCode.KeypadMinus)) _state.Size *= 1f + Time.unscaledDeltaTime;
            if (move != Vector3.zero) _state.Center += move;
#endif
            ApplyCamera();
        }

        // ---- drawing ----

        void OnGUI()
        {
            GUI.depth = -500;
            switch (_page)
            {
                case Page.Start: DrawStart(); break;
                case Page.Loading:
                    _big.Update(ShellOptionsLook.Picture().height);
                    if (Event.current.type == EventType.Repaint) GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _big.Black);
                    GUILayout.BeginArea(ShellOptionsLook.Picture());
                    _big.TitleLine(Mw2Lang.Tr("SCENARIO EDITOR"));
                    GUILayout.Label(Mw2Lang.Tr("Building the map..."), _big.WhiteText);
                    GUILayout.EndArea();
                    break;
                case Page.Edit: DrawEdit(); break;
            }
        }

        void DrawStart()
        {
            var picture = ShellOptionsLook.Picture();
            _big.Update(picture.height);
            _bigChrome.Apply(_big);
            var e = Event.current;
            if (e.type == EventType.Repaint) GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _big.Black);
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { e.Use(); Exit(); return; }
            GUILayout.BeginArea(new Rect(picture.x + picture.width * 0.03f, picture.y + picture.height * 0.02f, picture.width * 0.94f, picture.height * 0.96f));
            _big.TitleLine(Mw2Lang.Tr("SCENARIO EDITOR"));
            GUILayout.Label(Mw2Lang.Tr("Make a scenario on a map of the game: place mechs, give the groups routes and orders, add triggers, then PREVIEW it at once."), _big.GreyWrap);
            if (!string.IsNullOrEmpty(_status)) GUILayout.Label(_status, _big.RedWrap);
            GUILayout.Space(_big.FontSize * 0.5f);
            ScenarioMaps.Map pickMap = null;
            string pickFile = null, deleteFile = null;
            bool resume = false, back = false;
            _scroll = GUILayout.BeginScrollView(_scroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
            if (_state?.Scenario != null)
            {
                GUILayout.Label(Mw2Lang.Tr("CONTINUE"), _big.WhiteText);
                if (_big.Button(Mw2Lang.Format("%s  (map %s)", _state.Scenario.Name, _state.Scenario.Map.ToString()))) resume = true;
                GUILayout.Space(_big.FontSize * 0.5f);
            }
            var drafts = ScenarioStore.Drafts();
            if (drafts.Count > 0)
            {
                GUILayout.Label(Mw2Lang.Tr("OPEN A SAVED SCENARIO"), _big.WhiteText);
                // DELETE asks once more on the same button (DELETE?); any other choice takes the question back.
                foreach (string f in drafts)
                {
                    GUILayout.BeginHorizontal();
                    if (_big.Button(Path.GetFileNameWithoutExtension(f))) pickFile = f;
                    bool asking = _deleteDraft == f;
                    if (GUILayout.Button(Mw2Lang.Tr(asking ? "DELETE?" : "DELETE"), asking ? _bigChrome.Primary : _big.OptionGrey)) deleteFile = f;
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                }
                GUILayout.Space(_big.FontSize * 0.5f);
            }
            GUILayout.Label(Mw2Lang.Tr("NEW SCENARIO ON THE MAP"), _big.WhiteText);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(Mw2Lang.Tr(_importOrders ? "WITH THE MISSION'S UNITS AND ORDERS: ON" : "WITH THE MISSION'S UNITS AND ORDERS: OFF"),
                                 _importOrders ? _big.OptionOn : _big.Option, GUILayout.ExpandWidth(false))) _importOrders = !_importOrders;
            // The note sits on the button's text line and wraps in the rest of the row.
            var note = new GUIStyle(_bigChrome.RowGrey) { wordWrap = true };
            GUILayout.Label(Mw2Lang.Tr(_importOrders ? "The mission opens as a scenario: its units, routes, objectives and radio, to play or change."
                                                     : "An empty map: only the terrain and buildings."), note);
            GUILayout.EndHorizontal();
            var all = ScenarioRun.Maps(_shell).Maps;
            int columns = 3;
            float tileWidth = picture.width * 0.94f / columns - _big.FontSize;
            // Two lines a tile: the code and title, then the briefing's sender (MercNet for its maps) in grey.
            var tile = new GUIStyle(_big.Option) { richText = true, fontSize = Mathf.RoundToInt(_big.FontSize * 0.8f) };
            float inner = tileWidth - tile.padding.horizontal;
            string grey = ColorUtility.ToHtmlStringRGB(ShellOptionsLook.Grey);
            // Maps of the active mods (with the folders that cannot be used and why), MercNet maps, missions of the game.
            var broken = ScenarioRun.Maps(_shell).ModMaps.Where(m => m.Mod.Problem != null).ToList();
            foreach (int section in new[] { 0, 1, 2 })
            {
                var maps = all.Where(m => section == 0 ? m.Mod != null : section == 1 ? m.Archive != null : m.Mod == null && m.Archive == null).ToList();
                if (maps.Count == 0 && (section != 0 || broken.Count == 0)) continue;
                _bigChrome.Caption(Mw2Lang.Tr(section == 0 ? "MAPS OF MODS" : section == 1 ? "MERCNET MAPS" : "MISSIONS OF THE GAME"));
                if (section == 0)
                    foreach (var m in broken)
                        GUILayout.Label(EscapeRich($"{m.Prefix} ({m.Mod.ModId}): {m.Mod.Problem}"), note);
                for (int i = 0; i < maps.Count; i += columns)
                {
                    GUILayout.BeginHorizontal();
                    for (int k = i; k < i + columns && k < maps.Count; k++)
                    {
                        var m = maps[k];
                        string top = Fit(m.Title == m.Prefix ? m.Prefix : m.Prefix + "  " + m.Title, tile, inner);
                        string bottom = Fit(string.IsNullOrEmpty(m.Subtitle) ? " " : m.Subtitle, tile, inner * 1.2f);
                        string text = $"{EscapeRich(top)}\n<size={Mathf.RoundToInt(tile.fontSize * 0.82f)}><color=#{grey}>{EscapeRich(bottom)}</color></size>";
                        if (GUILayout.Button(text, tile, GUILayout.Width(tileWidth))) pickMap = m;
                    }
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                }
                GUILayout.Space(_big.FontSize * 0.4f);
            }
            GUILayout.EndScrollView();
            GUILayout.Space(_big.FontSize * 0.5f);
            GUILayout.BeginHorizontal();
            if (_big.Button(Mw2Lang.Tr("BACK"))) back = true;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
            if (deleteFile != null)
            {
                if (_deleteDraft != deleteFile) _deleteDraft = deleteFile;
                else
                {
                    _deleteDraft = null;
                    string error = ScenarioStore.Delete(deleteFile);
                    _status = error != null ? Mw2Lang.Format("Cannot delete: %s", error) : Mw2Lang.Format("Deleted: %s", Path.GetFileNameWithoutExtension(deleteFile));
                }
                return;
            }
            if (back || resume || pickFile != null || pickMap != null) _deleteDraft = null;
            if (back) Exit();
            else if (resume) StartCoroutine(BuildMap());
            else if (pickFile != null) OpenFile(pickFile);
            else if (pickMap != null) NewScenario(pickMap);
        }

        Scenario S => _state.Scenario;

        static Color SideColor(int side) =>
            side == ScenarioGroup.Friendly ? new Color(0.25f, 0.6f, 1f) : side == ScenarioGroup.Enemy ? new Color(1f, 0.25f, 0.2f) : new Color(1f, 0.85f, 0.2f);

        Color UnitColor(ScenarioUnit u) => SideColor(S.Group(u.Group)?.Side ?? ScenarioGroup.Neutral);

        void EnsureStyles()
        {
            _ui.Update(Screen.height);
            _chrome.Apply(_ui);
            if (_lineMaterial == null)
            {
                var shader = Shader.Find("Hidden/Internal-Colored");
                _lineMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                _lineMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                _lineMaterial.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                _lineMaterial.SetInt("_Cull", (int)CullMode.Off);
                _lineMaterial.SetInt("_ZWrite", 0);
                _lineMaterial.SetInt("_ZTest", (int)CompareFunction.Always);
            }
            if (_label == null || _label.fontSize != Mathf.Max(10, _ui.FontSize - 2) || _label.font != _ui.GreyText.font)
            {
                _label = new GUIStyle(GUI.skin.label) { font = _ui.GreyText.font, fontSize = Mathf.Max(10, _ui.FontSize - 2), normal = { textColor = Color.white }, wordWrap = false, richText = false };
            }
        }

        // GL in GUI pixel coordinates (y down).
        void GlBegin(int mode)
        {
            GL.PushMatrix();
            _lineMaterial.SetPass(0);
            GL.LoadPixelMatrix();
            GL.Begin(mode);
        }

        static void GlEnd()
        {
            GL.End();
            GL.PopMatrix();
        }

        static void V(Vector2 p) => GL.Vertex3(p.x, Screen.height - p.y, 0f);

        static void Line(Vector2 a, Vector2 b, Color c, float width = 1f)
        {
            GL.Color(c);
            var d = (b - a);
            var n = d.sqrMagnitude > 0f ? new Vector2(-d.y, d.x).normalized : Vector2.zero;
            int steps = Mathf.Max(1, Mathf.RoundToInt(width));
            for (int i = 0; i < steps; i++)
            {
                var o = n * (i - (steps - 1) * 0.5f);
                V(a + o);
                V(b + o);
            }
        }

        static void Circle(Vector2 c, float r, Color color, float width = 1f)
        {
            int n = Mathf.Clamp(Mathf.RoundToInt(r * 0.8f), 16, 96);
            for (int i = 0; i < n; i++)
            {
                float a0 = i * Mathf.PI * 2f / n, a1 = (i + 1) * Mathf.PI * 2f / n;
                Line(c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * r, c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * r, color, width);
            }
        }

        static Vector2 HeadingDir(float heading) => new Vector2(Mathf.Sin(heading * Mathf.Deg2Rad), -Mathf.Cos(heading * Mathf.Deg2Rad));

        float IconSize => Mathf.Max(7f, _ui.FontSize * 0.7f);

        Vector3 UnitPos(ScenarioUnit u) => new Vector3(u.X, 0f, u.Z);
        Vector3 PointPos(ScenarioWaypoint w) => new Vector3(w.X, 0f, w.Z);
        Vector3 TriggerPos(ScenarioTrigger t) => new Vector3(t.X, 0f, t.Z);
        Vector3 ObjectivePos(ScenarioObjective o) => new Vector3(o.X, 0f, o.Z);

        ScenarioObjective PickObjective(Vector2 mouse)
        {
            float best = IconSize * 1.8f;
            ScenarioObjective found = null;
            foreach (var o in S.Objectives)
            {
                float d = (ToGui(ObjectivePos(o)) - mouse).magnitude;
                if (d < best) { best = d; found = o; }
            }
            return found;
        }

        /// <summary>The leader the route line starts at: the player for the player's group, else the first member.</summary>
        ScenarioUnit Leader(ScenarioGroup g)
        {
            var members = S.Members(g.Id).ToList();
            return members.FirstOrDefault(u => u.Player) ?? members.FirstOrDefault();
        }

        void DrawOverlay()
        {
            if (Event.current.type != EventType.Repaint) return;
            float ppm = PixelsPerMetre;
            // Scale grid every 100 m (50 m close up).
            float step = _state.Size > 400f ? 200f : _state.Size > 120f ? 100f : 50f;
            var min = ToWorld(new Vector2(0, Screen.height));
            var max = ToWorld(new Vector2(Screen.width, 0));
            GlBegin(GL.LINES);
            var grid = new Color(1f, 1f, 1f, 0.07f);
            for (float x = Mathf.Floor(min.x / step) * step; x <= max.x; x += step)
                Line(ToGui(new Vector3(x, 0, min.z)), ToGui(new Vector3(x, 0, max.z)), grid);
            for (float z = Mathf.Floor(min.z / step) * step; z <= max.z; z += step)
                Line(ToGui(new Vector3(min.x, 0, z)), ToGui(new Vector3(max.x, 0, z)), grid);

            // Routes: all groups faint, the selected group bright.
            foreach (var g in S.Groups)
            {
                bool selected = g.Id == _state.Group;
                if (!selected && _state.Mode != Mode.Routes && _state.Mode != Mode.Groups) continue;
                var c = SideColor(g.Side);
                c.a = selected ? 0.95f : 0.35f;
                var leader = Leader(g);
                Vector2? prev = leader != null ? ToGui(UnitPos(leader)) : (Vector2?)null;
                for (int i = 0; i < g.Route.Count; i++)
                {
                    var p = ToGui(PointPos(g.Route[i]));
                    if (prev != null) Line(prev.Value, p, c, selected ? 2f : 1f);
                    prev = p;
                    Circle(p, Mathf.Max(4f, g.Route[i].Radius * ppm), new Color(c.r, c.g, c.b, c.a * 0.5f));
                    Circle(p, IconSize * 0.6f, c, selected && i == _state.Point ? 3f : 1.5f);
                }
                if (g.Loop && g.Route.Count > 1)
                {
                    var a = ToGui(PointPos(g.Route[g.Route.Count - 1]));
                    var b = ToGui(PointPos(g.Route[0]));
                    for (int k = 0; k < 10; k += 2) Line(Vector2.Lerp(a, b, k / 10f), Vector2.Lerp(a, b, (k + 1) / 10f), c, 1.5f);
                }
            }
            // Triggers.
            foreach (var t in S.Triggers)
            {
                bool selected = t.Id == _state.Trigger;
                var c = t.Action == ScenarioTrigger.Victory ? new Color(0.3f, 1f, 0.4f) : t.Action == ScenarioTrigger.Defeat ? new Color(1f, 0.4f, 0.9f) : new Color(1f, 0.65f, 0.1f);
                c.a = _state.Mode == Mode.Triggers || selected ? 0.95f : 0.45f;
                var p = ToGui(TriggerPos(t));
                if (t.Condition == ScenarioTrigger.PlayerInZone) Circle(p, Mathf.Max(3f, t.Radius * ppm), c, selected ? 3f : 1.5f);
                float s = IconSize * 0.7f;
                Line(p + new Vector2(-s, 0), p + new Vector2(0, -s), c, 2f);
                Line(p + new Vector2(0, -s), p + new Vector2(s, 0), c, 2f);
                Line(p + new Vector2(s, 0), p + new Vector2(0, s), c, 2f);
                Line(p + new Vector2(0, s), p + new Vector2(-s, 0), c, 2f);
                // A group-destroyed trigger points at the group it waits for.
                var target = t.Condition == ScenarioTrigger.GroupDestroyed ? S.Group(t.Group) : null;
                var tl = target != null ? Leader(target) : null;
                if (tl != null && (selected || _state.Mode == Mode.Triggers))
                    Line(p, ToGui(UnitPos(tl)), new Color(c.r, c.g, c.b, 0.4f));
            }
            // The mission area: the warning circle and, 200 m out, the one where the mission is lost.
            if (S.AreaRadius > 0f)
            {
                var centre = ToGui(new Vector3(S.AreaX, 0f, S.AreaZ));
                Circle(centre, S.AreaRadius * ppm, new Color(1f, 0.75f, 0.2f, 0.6f), 2f);
                Circle(centre, (S.AreaRadius + 200f) * ppm, new Color(1f, 0.3f, 0.2f, 0.6f), 2f);
            }
            // Objectives: a star; a zone to reach as a circle, a group to destroy or protect by a line to its leader.
            foreach (var o in S.Objectives)
            {
                bool selected = o.Id == _state.Objective;
                bool protect = o.Type == ScenarioObjective.ProtectGroup || o.Type == ScenarioObjective.ProtectStructures;
                bool identify = o.Type == ScenarioObjective.IdentifyGroup || o.Type == ScenarioObjective.IdentifyStructure;
                var c = protect ? new Color(0.3f, 0.8f, 1f) : o.Type == ScenarioObjective.ReachZone ? new Color(0.4f, 1f, 0.4f)
                      : identify ? new Color(0.85f, 0.55f, 1f) : new Color(1f, 0.9f, 0.2f);
                c.a = _state.Mode == Mode.Objectives || selected ? 0.95f : 0.5f;
                var p = ToGui(ObjectivePos(o));
                if (o.Type == ScenarioObjective.ReachZone || o.StructureList) Circle(p, Mathf.Max(3f, o.Radius * ppm), c, selected ? 3f : 1.5f);
                if (o.StructureList && (selected || _state.Mode == Mode.Objectives))
                    foreach (var (at, index) in _allStructures)
                        if (o.Structures.Contains(index)) Circle(ToGui(at), IconSize * 0.5f, c, 1.5f);
                float s5 = IconSize * 0.9f;
                for (int k = 0; k < 5; k++)
                {
                    float a0 = -Mathf.PI / 2f + k * Mathf.PI * 4f / 5f, a1 = -Mathf.PI / 2f + (k + 1) * Mathf.PI * 4f / 5f;
                    Line(p + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * s5, p + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * s5, c, selected ? 3f : 2f);
                }
                if (o.StructureList) continue;
                if (o.Type == ScenarioObjective.DestroyGroups)
                {
                    if (selected || _state.Mode == Mode.Objectives)
                        foreach (string gid in o.Groups)
                            if (S.Group(gid) is ScenarioGroup dg && Leader(dg) is ScenarioUnit dl) Line(p, ToGui(UnitPos(dl)), new Color(c.r, c.g, c.b, 0.45f));
                    continue;
                }
                if (o.OneStructure)
                {
                    int li = _landmarks.FindIndex(l => l.index == o.Structure);
                    if (li >= 0 && (selected || _state.Mode == Mode.Objectives))
                    {
                        var at = ToGui(_landmarks[li].at);
                        Line(p, at, new Color(c.r, c.g, c.b, 0.45f));
                        Circle(at, IconSize * 1.3f, c, selected ? 2.5f : 1.5f);
                    }
                    continue;
                }
                var target = o.Type != ScenarioObjective.ReachZone ? S.Group(o.Group) : null;
                var tl = target != null ? Leader(target) : null;
                if (tl != null && (selected || _state.Mode == Mode.Objectives)) Line(p, ToGui(UnitPos(tl)), new Color(c.r, c.g, c.b, 0.45f));
            }
            DrawGroupLinks();
            DrawSelectionOverlay();
            // Units: outlines and selection rings.
            foreach (var u in S.Units)
            {
                var p = ToGui(UnitPos(u));
                var c = UnitColor(u);
                bool selected = IsSelected(u) || (_state.Mode != Mode.Units && u.Group == _state.Group && _state.Group != null);
                if (selected) Circle(p, IconSize * 1.6f, Color.white, 2f);
                if (u.Player) Circle(p, IconSize * 1.25f, new Color(0.3f, 1f, 0.4f), 2f);
                var d = HeadingDir(u.Heading);
                var n = new Vector2(-d.y, d.x);
                float r = IconSize;
                Line(p + d * r * 1.3f, p - d * r * 0.8f + n * r * 0.8f, Color.black, 1f);
                Line(p - d * r * 0.8f + n * r * 0.8f, p - d * r * 0.8f - n * r * 0.8f, Color.black, 1f);
                Line(p - d * r * 0.8f - n * r * 0.8f, p + d * r * 1.3f, Color.black, 1f);

            }
            GlEnd();
            // Filled unit triangles.
            GlBegin(GL.TRIANGLES);
            foreach (var u in S.Units)
            {
                var p = ToGui(UnitPos(u));
                GL.Color(UnitColor(u));
                var d = HeadingDir(u.Heading);
                var n = new Vector2(-d.y, d.x);
                float r = IconSize;
                V(p + d * r * 1.3f);
                V(p - d * r * 0.8f + n * r * 0.8f);
                V(p - d * r * 0.8f - n * r * 0.8f);
            }
            GlEnd();
            // Texts by priority (a label that would cover an icon or an earlier label gives way): the selection, units, objectives,
            // triggers, route points, then the named structures (close up).
            _placedLabels.Clear();
            var chosen = S.Unit(_state.Unit ?? "");
            if (chosen != null) Label(ToGui(UnitPos(chosen)) + new Vector2(0, IconSize * 1.4f), (chosen.Player ? "[P] " : "") + chosen.Name, Color.white, true);
            foreach (var u in S.Units)
                if (u != chosen) Label(ToGui(UnitPos(u)) + new Vector2(0, IconSize * 1.4f), (u.Player ? "[P] " : "") + u.Name, Color.white);
            DrawGroupNames();
            // Then the unit icons count as taken: the other labels are not put over a mech.
            foreach (var u in S.Units)
            {
                var c = ToGui(UnitPos(u));
                float r = IconSize * 1.3f;
                _placedLabels.Add(new Rect(c.x - r, c.y - r, r * 2f, r * 2f));
            }
            foreach (var o in S.Objectives)
                Label(ToGui(ObjectivePos(o)) + new Vector2(0, IconSize), (o.Required ? "" : "(bonus) ") + o.Text, new Color(0.9f, 1f, 0.6f), o.Id == _state.Objective);
            foreach (var t in S.Triggers)
                Label(ToGui(TriggerPos(t)) + new Vector2(0, IconSize), t.Name, new Color(1f, 0.8f, 0.4f), t.Id == _state.Trigger);
            foreach (var g in S.Groups)
                if (g.Id == _state.Group || _state.Mode == Mode.Routes)
                    for (int i = 0; i < g.Route.Count; i++)
                    {
                        var w = g.Route[i];
                        string text = (i + 1).ToString() + (w.Action == ScenarioWaypoint.Hold ? $" hold {w.HoldSeconds}s"
                                      : w.Action == ScenarioWaypoint.Destroy ? " attack " + (S.Group(w.TargetGroup)?.Name ?? "?") : "");
                        Label(ToGui(PointPos(w)) + new Vector2(0, IconSize * 0.7f), text, SideColor(g.Side), g.Id == _state.Group && i == _state.Point);
                    }
            if (_state.Size < 700f)
                foreach (var (name, at, _) in _landmarks)
                    Label(ToGui(at) + new Vector2(0, -_label.fontSize * 0.6f), name, new Color(0.85f, 0.85f, 0.85f, 0.85f));
        }

        // ---- the editing page ----

        Rect _top, _left, _bottom;
        DialogKind _dialog;
        bool _overUi;

        void DrawEdit()
        {
            EnsureStyles();
            if (_state.Snapshot == null) _state.Snapshot = S.Write();
            var e = Event.current;
            float f = _ui.FontSize;
            _top = new Rect(0, 0, Screen.width, f * 3.6f);
            _bottom = new Rect(0, Screen.height - f * 3.1f, Screen.width, f * 3.1f);
            _left = new Rect(0, _top.yMax, Mathf.Max(260f, Screen.width * 0.22f), _bottom.y - _top.yMax);
            DrawOverlay();
            _overUi = _top.Contains(e.mousePosition) || _bottom.Contains(e.mousePosition) || _left.Contains(e.mousePosition);
            if (_dialog == DialogKind.None) MapInput();
            if (e.type == EventType.Repaint)
            {
                _chrome.Bar.Draw(_top, false, false, false, false);
                GUI.DrawTexture(new Rect(_top.x, _top.yMax - 2f, _top.width, 2f), _chrome.Accent);
                _chrome.Bar.Draw(_bottom, false, false, false, false);
                _chrome.Panel.Draw(_left, false, false, false, false);
            }
            DrawTopBar();
            DrawLeftPanel();
            DrawBottom();
            if (_dialog != DialogKind.None) DrawDialog();
        }

        void DrawTopBar()
        {
            float f = _ui.FontSize;
            GUILayout.BeginArea(new Rect(_top.x + f * 0.6f, _top.y + f * 0.3f, _top.width - f * 1.2f, _top.height - f * 0.3f));
            GUILayout.BeginHorizontal();
            // The title, name and map stand on the buttons' text line.
            GUILayout.Label(Mw2Lang.Tr("SCENARIO EDITOR"), _chrome.RowTitle);
            GUILayout.Label(S.Name + (_state.Dirty ? " *" : ""), _chrome.RowWhite);
            GUILayout.Label(Mw2Lang.Format("map %s", S.Map.ToString()), _chrome.RowGrey);
            GUILayout.FlexibleSpace();
            bool enabled = _dialog == DialogKind.None;
            GUI.enabled = enabled;
            GUI.enabled = enabled && _state.Undo.Count > 0;
            if (_ui.Button(Mw2Lang.Tr("UNDO"))) Undo(false);
            GUI.enabled = enabled && _state.Redo.Count > 0;
            if (_ui.Button(Mw2Lang.Tr("REDO"))) Undo(true);
            GUI.enabled = enabled;
            GUILayout.Space(f * 0.8f);
            if (_ui.Button(Mw2Lang.Tr("PREVIEW"), _chrome.Primary)) Preview();
            if (_ui.Button(Mw2Lang.Tr("SAVE"))) Save(false);
            if (_ui.Button(Mw2Lang.Tr("SAVE AS"))) { _nameEdit = S.Name; _descEdit = S.Description; _dialog = DialogKind.SaveAs; }
            if (_ui.Button(Mw2Lang.Tr("EXPORT"))) Export();
            if (_ui.Button(Mw2Lang.Tr("CHECK"))) RunCheck(true);
            if (_ui.Button(Mw2Lang.Tr("EXIT"))) { if (_state.Dirty) _dialog = DialogKind.ConfirmExit; else Exit(); }
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            foreach (Mode m in Enum.GetValues(typeof(Mode)))
            {
                string name = m == Mode.Units ? "UNITS" : m == Mode.Groups ? "GROUPS" : m == Mode.Routes ? "ROUTES" : m == Mode.Triggers ? "TRIGGERS" : "OBJECTIVES";
                if (GUILayout.Button(((int)m + 1) + "  " + Mw2Lang.Tr(name),
                        _state.Mode == m ? _ui.OptionOn : _ui.Option, GUILayout.ExpandWidth(false)) && enabled)
                    SetMode(m);
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        void SetMode(Mode m)
        {
            _state.Mode = m;
            if (m != Mode.Units) { _state.Unit = null; _state.Selection.Clear(); }
            if (m != Mode.Triggers) _state.Trigger = null;
            if (m != Mode.Routes) _state.Point = -1;
            if (m != Mode.Objectives) _state.Objective = null;
        }

        void DrawLeftPanel()
        {
            float f = _ui.FontSize;
            GUILayout.BeginArea(new Rect(_left.x + f * 0.6f, _left.y + f * 0.4f, _left.width - f, _left.height - f * 0.6f));
            _panelScroll = GUILayout.BeginScrollView(_panelScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
            bool enabled = _dialog == DialogKind.None;
            float rowWidth = _left.width - f * 2.2f;
            DrawFormationPanel(enabled);
            if (_problems.Count > 0)
            {
                _chrome.Caption(Mw2Lang.Tr("TO FIX"));
                foreach (var p in _problems.ToList())
                    if (GUILayout.Button("• " + Mw2Lang.Tr(p.Text), _ui.RedWrap) && enabled) SelectObject(p.Object, true);
                GUILayout.Space(f * 0.6f);
            }
            _chrome.Caption(Mw2Lang.Tr("GROUPS"));
            if (S.Groups.Count == 0) GUILayout.Label(Mw2Lang.Tr("No groups yet."), _ui.GreyWrap);
            foreach (var g in S.Groups.ToList())
            {
                int n = S.Members(g.Id).Count();
                var style = new GUIStyle(g.Id == _state.Group ? _ui.OptionOn : _ui.Option) { normal = { textColor = g.Id == _state.Group ? Color.white : SideColor(g.Side) } };
                string side = g.Side == ScenarioGroup.Friendly ? "friendly" : g.Side == ScenarioGroup.Enemy ? "enemy" : "neutral";
                if (GUILayout.Button(Fit($"{g.Name}  ({Mw2Lang.Tr(side)}, {n})", style, rowWidth - style.padding.horizontal), style) && enabled)
                {
                    _state.Group = g.Id;
                    _state.Point = -1;
                    if (Event.current.clickCount == 2) OpenGroupDialog(g, false);
                }
            }
            if (enabled && _ui.Button(Mw2Lang.Tr("+ NEW GROUP"))) OpenGroupDialog(null, true);
            var sel = S.Group(_state.Group ?? "");
            if (sel != null)
            {
                GUILayout.Space(f * 0.6f);
                _chrome.Caption(Mw2Lang.Format("GROUP %s", sel.Name));
                foreach (var u in S.Members(sel.Id).ToList())
                    if (GUILayout.Button(Fit((u.Player ? "[P] " : "") + u.Name + "  " + u.Mek, _ui.Option, rowWidth - _ui.Option.padding.horizontal), IsSelected(u) ? _ui.OptionOn : _ui.Option) && enabled)
                    {
                        SelectObject(u.Id, true);
                        if (Event.current.clickCount == 2) OpenUnitDialog(u, false);
                    }
                GUILayout.Label(Mw2Lang.Tr(sel.Route.Count == 0 ? "No route: the group holds its place." : "Route:"), _ui.GreyWrap);
                for (int i = 0; i < sel.Route.Count; i++)
                {
                    var w = sel.Route[i];
                    string text = $"{i + 1}. " + Mw2Lang.Tr(w.Action == ScenarioWaypoint.Hold ? "hold" : w.Action == ScenarioWaypoint.Destroy ? "attack" : "move") +
                                  (w.Action == ScenarioWaypoint.Hold ? $" {w.HoldSeconds} s" : w.Action == ScenarioWaypoint.Destroy ? " " + (S.Group(w.TargetGroup)?.Name ?? "?") : "");
                    if (GUILayout.Button(Fit(text, _ui.Option, rowWidth - _ui.Option.padding.horizontal), i == _state.Point ? _ui.OptionOn : _ui.Option) && enabled)
                    {
                        _state.Point = i;
                        if (_state.Mode != Mode.Routes) SetMode(Mode.Routes);
                        if (Event.current.clickCount == 2) OpenPointDialog(sel, i, false);
                    }
                }
                if (sel.Loop) GUILayout.Label(Mw2Lang.Tr("  ...then again from point 1"), _ui.GreyText);
            }
            GUILayout.Space(f * 0.6f);
            _chrome.Caption(Mw2Lang.Tr("OBJECTIVES"));
            if (S.Objectives.Count == 0)
                GUILayout.Label(Mw2Lang.Tr("No objectives: only triggers end the mission."), _ui.GreyWrap);
            foreach (var o in S.Objectives.ToList())
                if (GUILayout.Button(Fit((o.Return ? "Return: " : o.Required ? "Target: " : o.Bounty ? "Bounty: " : "Bonus: ") + o.Text + (string.IsNullOrEmpty(o.After) ? "" : "  (" + EventText(o.After) + ")"), _ui.Option, rowWidth - _ui.Option.padding.horizontal), o.Id == _state.Objective ? _ui.OptionOn : _ui.Option) && enabled)
                {
                    SelectObject(o.Id, true);
                    if (Event.current.clickCount == 2) OpenObjectiveDialog(o, false);
                }
            // The settings in one table: the labels in one column, the values in one column of the same width,
            // so every < and > stands under the one above.
            var order = RadioOrder();
            var periods = new[] { "the map's", "dawn", "day", "dusk", "night" };
            string[] labels = { Mw2Lang.Tr("Time limit"), Mw2Lang.Tr("Victory voice"), Mw2Lang.Tr("Defeat voice"), Mw2Lang.Tr("Time of day"), Mw2Lang.Tr("Mission area") };
            string[] values =
            {
                S.TimeLimit <= 0 ? Mw2Lang.Tr("none") : Mw2Lang.Format("%d min", S.TimeLimit / 60),
                string.IsNullOrEmpty(S.VictorySound) ? Mw2Lang.Tr("none") : S.VictorySound,
                string.IsNullOrEmpty(S.DefeatSound) ? Mw2Lang.Tr("none") : S.DefeatSound,
                Mw2Lang.Tr(periods[Mathf.Clamp(S.Period + 1, 0, 4)]),
                S.AreaRadius <= 0f ? Mw2Lang.Tr("none") : Mw2Lang.Format("%d m", Mathf.RoundToInt(S.AreaRadius)),
            };
            float labelWidth = 0f, valueWidth = _chrome.RowValue.CalcSize(new GUIContent(Mw2Lang.Tr("the map's"))).x;
            foreach (string l in labels) labelWidth = Mathf.Max(labelWidth, _chrome.RowGrey.CalcSize(new GUIContent(l)).x);
            foreach (string v in values) valueWidth = Mathf.Max(valueWidth, _chrome.RowValue.CalcSize(new GUIContent(v)).x);
            int Stepper(int row)
            {
                int step = 0;
                GUILayout.BeginHorizontal();
                GUILayout.Label(labels[row], _chrome.RowGrey, GUILayout.Width(labelWidth));
                if (_ui.Button("<") && enabled) step = -1;
                GUILayout.Label(values[row], _chrome.RowValue, GUILayout.Width(valueWidth));
                if (_ui.Button(">") && enabled) step = 1;
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                return step;
            }
            int s0 = Stepper(0);
            if (s0 != 0) { S.TimeLimit = s0 < 0 ? Math.Max(0, S.TimeLimit - 60) : Math.Min(180 * 60, S.TimeLimit + 60); Changed(); }
            // The mission's end on the radio (MTBL header +0x12 / +0x1D of the player's team).
            void Voice(int row, string value, System.Action<string> set)
            {
                int step = Stepper(row);
                if (step == 0) return;
                int i = order.FindIndex(x => string.Equals(x, value ?? "", StringComparison.OrdinalIgnoreCase));
                set(order[Wrap((i < 0 ? 0 : i) + step, order.Count)]);
                Changed();
            }
            Voice(1, S.VictorySound, v => S.VictorySound = v);
            Voice(2, S.DefeatSound, v => S.DefeatSound = v);
            // Time of day: the INIT period (the MercNet option sets it the same way).
            int s3 = Stepper(3);
            if (s3 < 0) { S.Period = S.Period <= -1 ? 3 : S.Period - 1; Changed(); }
            else if (s3 > 0) { S.Period = S.Period >= 3 ? -1 : S.Period + 1; Changed(); }
            // The mission area (BET1: a warning at 2500 m, the mission lost at 2700 m).
            int s4 = Stepper(4);
            if (s4 < 0) { S.AreaRadius = S.AreaRadius <= 500f ? 0f : S.AreaRadius - 250f; Changed(); }
            else if (s4 > 0)
            {
                if (S.AreaRadius <= 0f) AreaHere();
                S.AreaRadius = S.AreaRadius <= 0f ? 1500f : Mathf.Min(8000f, S.AreaRadius + 250f);
                Changed();
            }
            if (S.AreaRadius > 0f)
            {
                GUILayout.BeginHorizontal();
                if (_ui.Button(Mw2Lang.Tr("CENTRE ON VIEW")) && enabled) { AreaHere(); Changed(); }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.Label(Mw2Lang.Tr("Leaving it warns on the radio; 200 m further the mission is lost."), _ui.GreyWrap);
            }
            GUILayout.Space(f * 0.6f);
            _chrome.Caption(Mw2Lang.Tr("TRIGGERS"));
            if (S.Triggers.Count == 0) GUILayout.Label(Mw2Lang.Tr("No triggers yet."), _ui.GreyWrap);
            foreach (var t in S.Triggers.ToList())
                if (GUILayout.Button(Fit(t.Name + "  " + TriggerSummary(t), _ui.Option, rowWidth - _ui.Option.padding.horizontal), t.Id == _state.Trigger ? _ui.OptionOn : _ui.Option) && enabled)
                {
                    SelectObject(t.Id, true);
                    if (Event.current.clickCount == 2) OpenTriggerDialog(t, false);
                }
            DrawImportNotes();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        string TriggerSummary(ScenarioTrigger t)
        {
            string when = t.Condition == ScenarioTrigger.PlayerInZone ? Mw2Lang.Tr("player in zone")
                : t.Condition == ScenarioTrigger.ObjectiveDone ? Mw2Lang.Format("%s done", S.Objective(t.Objective)?.Text ?? "?")
                : t.Condition == ScenarioTrigger.ObjectiveFailed ? Mw2Lang.Format("%s failed", S.Objective(t.Objective)?.Text ?? "?")
                : t.Condition == ScenarioTrigger.TimePassed ? Mw2Lang.Format("%d:%s", t.Seconds / 60, (t.Seconds % 60).ToString("00"))
                : t.Condition == ScenarioTrigger.AfterEvent ? EventText(t.Event) + (t.Delay > 0 ? Mw2Lang.Format(" +%d s", t.Delay) : "")
                : Mw2Lang.Format("%s destroyed", S.Group(t.Group)?.Name ?? "?");
            string what = t.Action == ScenarioTrigger.Victory ? Mw2Lang.Tr("victory") : t.Action == ScenarioTrigger.Defeat ? Mw2Lang.Tr("defeat")
                : t.Action == ScenarioTrigger.Nothing ? Mw2Lang.Tr("event") : Mw2Lang.Tr("message");
            return $"({when} -> {what})";
        }

        void DrawBottom()
        {
            float f = _ui.FontSize;
            GUILayout.BeginArea(new Rect(_bottom.x + f * 0.6f, _bottom.y + f * 0.3f, _bottom.width - f * 1.2f, _bottom.height - f * 0.3f));
            string hint = _state.Mode == Mode.Units
                ? "Double-click: add a mech / its properties. Drag on ground: box select, Shift+click adds. Nose handle turns. Ctrl+C / V / D: copy, paste, duplicate."
                : _state.Mode == Mode.Groups
                ? "Click a unit or a group in the list: select the group, its units and route. Double-click a unit: the group's properties."
                : _state.Mode == Mode.Routes
                ? (S.Group(_state.Group ?? "") is ScenarioGroup rg
                    ? Mw2Lang.Format("Double-click the ground: a route point for %s (the whole group follows its leader). Click a mech to choose its group.", rg.Name)
                    : "Click a mech or a group in the list, then double-click the ground: add a route point. Drag points to move them; double-click one: its order.")
                  + "  " + Mw2Lang.Tr("Double-click a route line: insert a point. Right-click a point: delete.")
                : _state.Mode == Mode.Triggers
                ? "Double-click the ground: add a trigger there. Drag to move, double-click: its properties, Delete removes."
                : "Double-click the ground: add a mission objective (destroy or protect a group, reach a zone; by a structure's label: destroy it). F12 in the mission lists them.";
            GUILayout.Label(Mw2Lang.Tr(hint) + "   " + Mw2Lang.Tr("Pan: right or middle drag, W A S D. Zoom: wheel."), _ui.GreyText);
            var at = _cam != null ? ToWorld(Event.current.mousePosition) : Vector3.zero;
            GUILayout.BeginHorizontal();
            GUILayout.Label($"x {at.x:0}  z {at.z:0}   ", _ui.GreyText);
            if (!string.IsNullOrEmpty(_status)) GUILayout.Label(_status, _ui.WhiteText);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        // ---- mouse and keys on the map ----

        enum Drag { None, Pan, Unit, Point, Trigger, Objective, Rotate, Box }
        Drag _drag;
        Vector2 _dragFrom;
        bool _dragMoved;

        /// <summary>What lies under the mouse: unit id, (group, point) or trigger id, by the mode's priority.</summary>
        (ScenarioUnit unit, ScenarioGroup group, int point, ScenarioTrigger trigger) Pick(Vector2 mouse)
        {
            float best = IconSize * 1.8f;
            ScenarioUnit unit = null; ScenarioGroup group = null; int point = -1; ScenarioTrigger trigger = null;
            if (_state.Mode == Mode.Routes)
                foreach (var g in S.Groups)
                    for (int i = 0; i < g.Route.Count; i++)
                    {
                        float d = (ToGui(PointPos(g.Route[i])) - mouse).magnitude;
                        // The selected group's points first when points of two groups overlap.
                        if (g.Id == _state.Group) d *= 0.7f;
                        if (d < best) { best = d; group = g; point = i; }
                    }
            if (_state.Mode == Mode.Triggers)
                foreach (var t in S.Triggers)
                {
                    float d = (ToGui(TriggerPos(t)) - mouse).magnitude;
                    if (d < best) { best = d; trigger = t; }
                }
            if (group == null && trigger == null && _state.Mode != Mode.Triggers && _state.Mode != Mode.Objectives)
                foreach (var u in S.Units)
                {
                    float d = (ToGui(UnitPos(u)) - mouse).magnitude;
                    if (d < best) { best = d; unit = u; }
                }
            return (unit, group, point, trigger);
        }

        void MapInput()
        {
            var e = Event.current;
            var mouse = e.mousePosition;
            if (GUIUtility.keyboardControl == 0 && e.type == EventType.KeyDown) Keys(e);
            if (e.type == EventType.ScrollWheel && !_overUi)
            {
                var before = ToWorld(mouse);
                _state.Size *= Mathf.Pow(1.12f, e.delta.y > 0 ? 1f : -1f);
                ApplyCamera();
                var after = ToWorld(mouse);
                _state.Center += before - after;
                ApplyCamera();
                e.Use();
                return;
            }
            if (e.type == EventType.MouseDown && !_overUi)
            {
                GUI.FocusControl(null);
                if (e.button == 1 || e.button == 2) { _drag = Drag.Pan; _dragFrom = mouse; _rightFrom = mouse; e.Use(); return; }
                if (e.button != 0) return;
                // The heading handle of the chosen mech turns it (and the other selected mechs).
                if (OverHandle(mouse) && e.clickCount < 2) { BeginRotate(); _drag = Drag.Rotate; _dragFrom = mouse; _dragMoved = false; e.Use(); return; }
                var (unit, group, point, trigger) = Pick(mouse);
                bool twice = e.clickCount >= 2;
                var objective = _state.Mode == Mode.Objectives ? PickObjective(mouse) : null;
                if (objective != null)
                {
                    SelectObject(objective.Id, false);
                    if (twice) OpenObjectiveDialog(objective, false);
                    else { _drag = Drag.Objective; _dragFrom = mouse; _dragMoved = false; }
                    e.Use();
                    return;
                }
                if (unit != null)
                {
                    if (_state.Mode == Mode.Groups) { _state.Group = unit.Group; _state.Unit = null; if (twice) OpenGroupDialog(S.Group(unit.Group), false); }
                    // ROUTES: a mech chooses the group whose route the next points extend.
                    else if (_state.Mode == Mode.Routes) { _state.Group = unit.Group; _state.Unit = null; _state.Point = -1; if (twice) OpenGroupDialog(S.Group(unit.Group), false); }
                    else
                    {
                        if (_state.Mode != Mode.Units) SetMode(Mode.Units);
                        if (e.shift && !twice) ToggleSelect(unit);
                        else if (twice || !IsSelected(unit)) SelectObject(unit.Id, false);
                        else _state.Unit = unit.Id;   // one of several selected: it becomes the chosen one, the rest stay
                        if (twice) OpenUnitDialog(unit, false);
                        else if (IsSelected(unit)) { _drag = Drag.Unit; _dragFrom = mouse; _dragMoved = false; BeginMove(mouse); }
                    }
                }
                else if (group != null)
                {
                    _state.Group = group.Id;
                    _state.Point = point;
                    if (twice) OpenPointDialog(group, point, false);
                    else { _drag = Drag.Point; _dragFrom = mouse; _dragMoved = false; }
                }
                else if (trigger != null)
                {
                    SelectObject(trigger.Id, false);
                    if (twice) OpenTriggerDialog(trigger, false);
                    else { _drag = Drag.Trigger; _dragFrom = mouse; _dragMoved = false; }
                }
                else if (twice) AddAt(ToWorld(mouse));
                // UNITS: a drag on free ground draws a selection box; a click without a drag clears the selection.
                else if (_state.Mode == Mode.Units) { _drag = Drag.Box; _dragFrom = mouse; _boxTo = mouse; _dragMoved = false; }
                else
                {
                    _state.Selection.Clear();
                    _state.Unit = null;
                    _state.Trigger = null;
                    _state.Objective = null;
                    if (_state.Mode == Mode.Units) _state.Group = null;
                    _state.Point = -1;
                }
                e.Use();
            }
            else if (e.type == EventType.MouseDrag && _drag != Drag.None)
            {
                if (_drag == Drag.Pan)
                {
                    _state.Center -= ToWorld(mouse) - ToWorld(_dragFrom);
                    _dragFrom = mouse;
                    ApplyCamera();
                }
                else if ((mouse - _dragFrom).magnitude > 3f || _dragMoved)
                {
                    _dragMoved = true;
                    var w = ToWorld(mouse);
                    if (_drag == Drag.Unit) MoveTo(mouse);
                    else if (_drag == Drag.Rotate) RotateTo(mouse, e.shift);
                    else if (_drag == Drag.Box) _boxTo = mouse;
                    else if (_drag == Drag.Point && S.Group(_state.Group ?? "") is ScenarioGroup g && _state.Point >= 0 && _state.Point < g.Route.Count)
                    { g.Route[_state.Point].X = w.x; g.Route[_state.Point].Z = w.z; }
                    else if (_drag == Drag.Trigger && S.Trigger(_state.Trigger ?? "") is ScenarioTrigger t) { t.X = w.x; t.Z = w.z; }
                    else if (_drag == Drag.Objective && S.Objective(_state.Objective ?? "") is ScenarioObjective o) { o.X = w.x; o.Z = w.z; }
                }
                e.Use();
            }
            else if (e.type == EventType.MouseUp && _drag != Drag.None)
            {
                // A right click (no drag) on a route point deletes it.
                if (_drag == Drag.Pan && e.button == 1 && (mouse - _rightFrom).magnitude < 4f) RightClickDelete(mouse);
                if (_dragMoved && _drag == Drag.Box) FinishBox(e.shift);
                else if (_dragMoved)
                {
                    // The dropped object stands on the floor nearest the one it was on (a hangar floor stays the floor).
                    if (_drag == Drag.Unit) EndMove();
                    else if (_drag == Drag.Rotate) { }
                    else if (_drag == Drag.Point && S.Group(_state.Group ?? "") is ScenarioGroup g && _state.Point >= 0 && _state.Point < g.Route.Count)
                    { var w = g.Route[_state.Point]; w.Y = Floor(w.X, w.Z, w.Y); }
                    else if (_drag == Drag.Trigger && S.Trigger(_state.Trigger ?? "") is ScenarioTrigger t) t.Y = Floor(t.X, t.Z, t.Y);
                    else if (_drag == Drag.Objective && S.Objective(_state.Objective ?? "") is ScenarioObjective o) o.Y = Floor(o.X, o.Z, o.Y);
                    Changed();
                }
                else if (_drag == Drag.Box && !e.shift)
                {
                    _state.Selection.Clear();
                    _state.Unit = null;
                    _state.Group = null;
                    _state.Trigger = null;
                    _state.Objective = null;
                    _state.Point = -1;
                }
                _drag = Drag.None;
                _dragMoved = false;
                e.Use();
            }
        }

        void Keys(Event e)
        {
            bool ctrl = e.control || e.command;
            if (ctrl && (e.keyCode == KeyCode.Z || e.keyCode == KeyCode.Y)) { Undo(e.keyCode == KeyCode.Y || e.shift); e.Use(); return; }
            if (ctrl && e.keyCode == KeyCode.C) { Copy(); e.Use(); return; }
            if (ctrl && e.keyCode == KeyCode.V) { Paste(_overUi ? _state.Center : ToWorld(e.mousePosition)); e.Use(); return; }
            if (ctrl && e.keyCode == KeyCode.D) { Duplicate(); e.Use(); return; }
            if ((e.keyCode == KeyCode.Delete || e.keyCode == KeyCode.Backspace) && SelectedUnits().Count > 1) { DeleteUnits(SelectedUnits()); e.Use(); }
            else if (e.keyCode == KeyCode.Delete || e.keyCode == KeyCode.Backspace) { DeleteSelected(); e.Use(); }
            else if (e.keyCode == KeyCode.Escape) { _state.Selection.Clear(); _state.Unit = null; _state.Trigger = null; _state.Point = -1; e.Use(); }
            else if ((e.keyCode == KeyCode.Q || e.keyCode == KeyCode.E) && SelectedUnits().Count > 0)
            {
                TurnSelected(e.keyCode == KeyCode.E ? 15f : -15f);
                e.Use();
            }
            else if (e.keyCode == KeyCode.S && (e.control || e.command)) { Save(false); e.Use(); }
            else if (e.keyCode == KeyCode.Alpha1) SetMode(Mode.Units);
            else if (e.keyCode == KeyCode.Alpha2) SetMode(Mode.Groups);
            else if (e.keyCode == KeyCode.Alpha3) SetMode(Mode.Routes);
            else if (e.keyCode == KeyCode.Alpha4) SetMode(Mode.Triggers);
            else if (e.keyCode == KeyCode.Alpha5) SetMode(Mode.Objectives);
        }

        void Changed()
        {
            foreach (var o in S.Objectives) if (o.StructureList) ProtectList(o);
            _state.Dirty = true;
            Remember();
            if (_problems.Count > 0) RunCheck(false);
        }

        void SelectObject(string id, bool center)
        {
            if (id == null) return;
            _state.Selection.Clear();
            var u = S.Unit(id);
            var t = S.Trigger(id);
            var g = S.Group(id);
            var ob = S.Objective(id);
            Vector3? at = null;
            if (ob != null)
            {
                if (_state.Mode != Mode.Objectives) SetMode(Mode.Objectives);
                _state.Objective = ob.Id;
                _state.Unit = null;
                at = ObjectivePos(ob);
            }
            if (ob != null) { }
            else if (u != null) { _state.Unit = u.Id; _state.Group = u.Group; _state.Trigger = null; at = UnitPos(u); }
            else if (t != null) { _state.Trigger = t.Id; _state.Unit = null; if (_state.Mode != Mode.Triggers) SetMode(Mode.Triggers); _state.Trigger = t.Id; at = TriggerPos(t); }
            else if (g != null)
            {
                _state.Group = g.Id;
                _state.Unit = null;
                var leader = Leader(g);
                if (leader != null) at = UnitPos(leader);
                else if (g.Route.Count > 0) at = PointPos(g.Route[0]);
            }
            if (center && at != null)
            {
                _state.Center = at.Value;
                ApplyCamera();
            }
        }

        void AddAt(Vector3 w)
        {
            switch (_state.Mode)
            {
                case Mode.Units:
                {
                    var chassis = _mechs.Find(_lastModel);
                    if (chassis < 0) chassis = Math.Max(0, _mechs.Find("commando"));
                    var c = _mechs.Items[chassis];
                    var group = S.Group(_state.Group ?? "") ?? S.Groups.FirstOrDefault();
                    var u = new ScenarioUnit
                    {
                        Id = S.NewId("u"), Name = FreeName(c.Name), Model = c.Model, Mek = NetMechTable.Mek(c.Code, c.Variants.Count > 0 ? c.Variants[0] : 0),
                        Group = group?.Id ?? "", X = w.x, Z = w.z, Y = Floor(w.x, w.z),
                        Player = S.PlayerUnit == null && group != null && group.Side == ScenarioGroup.Friendly
                    };
                    // The last unit chosen was a vehicle: the new one is the same vehicle.
                    if (_mechs.Find(_lastModel) < 0 && Vehicles.Find(_lastModel, _lastMek) is ScenarioUnitCatalog.Entry v) PickVehicle(u, v);
                    OpenUnitDialog(u, true);
                    break;
                }
                case Mode.Groups:
                    OpenGroupDialog(null, true);
                    break;
                case Mode.Routes:
                {
                    var g = S.Group(_state.Group ?? "");
                    if (g == null) { _status = Mw2Lang.Tr("Select a group first: click one of its units or its name in the list."); return; }
                    var p = new ScenarioWaypoint { X = w.x, Z = w.z, Y = Floor(w.x, w.z) };
                    // On a segment of the route: inserted there; elsewhere added at the end.
                    OpenPointDialog(g, InsertIndex(g, ToGui(w)), true, p);
                    break;
                }
                case Mode.Triggers:
                {
                    var t = new ScenarioTrigger
                    {
                        Id = S.NewId("t"), Name = Mw2Lang.Format("Trigger %d", S.Triggers.Count + 1), X = w.x, Z = w.z, Y = Floor(w.x, w.z)
                    };
                    OpenTriggerDialog(t, true);
                    break;
                }
                case Mode.Objectives:
                {
                    var o = new ScenarioObjective { Id = S.NewId("o"), X = w.x, Z = w.z, Y = Floor(w.x, w.z),
                                                    SuccessSound = Radio.ObjectiveSuccess, FailureSound = Radio.ObjectiveFailure };
                    // A new objective by a structure's label is to destroy that structure; else it is about the nearest
                    // enemy group, else it is a zone to reach.
                    var nearest = S.Units.Where(u => S.Group(u.Group)?.Side == ScenarioGroup.Enemy)
                        .OrderBy(u => (u.X - w.x) * (u.X - w.x) + (u.Z - w.z) * (u.Z - w.z)).FirstOrDefault();
                    var structures = StructuresNear(w);
                    var mouse = Event.current != null ? Event.current.mousePosition : ToGui(w);
                    if (structures.Count > 0 && (ToGui(structures[0].at) - mouse).magnitude < IconSize * 3f)
                        SetStructure(o, structures[0]);
                    else if (nearest != null) { o.Group = nearest.Group; o.Text = Mw2Lang.Format("Destroy %s", S.Group(nearest.Group).Name); }
                    else { o.Type = ScenarioObjective.ReachZone; o.Text = Mw2Lang.Tr("Reach the zone"); }
                    OpenObjectiveDialog(o, true);
                    break;
                }
            }
        }

        void DeleteSelected()
        {
            if (S.Unit(_state.Unit ?? "") is ScenarioUnit u) DeleteUnit(u);
            else if (S.Trigger(_state.Trigger ?? "") is ScenarioTrigger t) DeleteTrigger(t);
            else if (S.Objective(_state.Objective ?? "") is ScenarioObjective o) DeleteObjective(o);
            else if (_state.Mode == Mode.Routes && S.Group(_state.Group ?? "") is ScenarioGroup g && _state.Point >= 0 && _state.Point < g.Route.Count)
            {
                g.Route.RemoveAt(_state.Point);
                _state.Point = Math.Min(_state.Point, g.Route.Count - 1);
                _status = Mw2Lang.Tr("Route point deleted.");
                Changed();
            }
            else if (_state.Mode == Mode.Groups && S.Group(_state.Group ?? "") is ScenarioGroup group) OpenGroupDialog(group, false);
        }

        void DeleteUnit(ScenarioUnit u)
        {
            S.Units.Remove(u);
            _state.Unit = null;
            _status = Mw2Lang.Format("%s deleted.", u.Name);
            Changed();
        }

        void DeleteObjective(ScenarioObjective o)
        {
            S.Objectives.Remove(o);
            _state.Objective = null;
            _status = Mw2Lang.Format("Objective %s deleted.", o.Text);
            Changed();
        }

        void DeleteTrigger(ScenarioTrigger t)
        {
            S.Triggers.Remove(t);
            _state.Trigger = null;
            _status = Mw2Lang.Format("%s deleted.", t.Name);
            Changed();
        }

        /// <summary>
        /// Deletes a group with its units. What depended on it (a trigger waiting for it to be destroyed, a point of
        /// another group attacking it) stays and is listed under TO FIX, so the author sees what to change.
        /// </summary>
        void DeleteGroup(ScenarioGroup g)
        {
            var dependents = S.Dependents(g.Id);
            S.Units.RemoveAll(u => u.Group == g.Id);
            S.Groups.Remove(g);
            if (_state.Group == g.Id) { _state.Group = null; _state.Point = -1; }
            _state.Dirty = true;
            _status = Mw2Lang.Format("Group %s deleted.", g.Name);
            RunCheck(dependents.Count > 0);
        }

        // ---- dialogs ----

        ScenarioUnit _unitEdit;
        ScenarioGroup _groupEdit;
        ScenarioWaypoint _pointEdit;
        ScenarioTrigger _triggerEdit;
        int _pointIndex;
        bool _isNew, _confirmDelete;
        string _nameEdit = "", _descEdit = "", _numberEdit = "";
        int _newGroupSide = -1;     // the unit dialog's choice of a new group (-1 none)

        void OpenUnitDialog(ScenarioUnit u, bool isNew)
        {
            _unitEdit = isNew ? u : Copy(u);
            _isNew = isNew;
            _newGroupSide = -1;
            _confirmDelete = false;
            _numberEdit = _unitEdit.Heading.ToString("0");
            if (isNew && S.Groups.Count == 0) _newGroupSide = ScenarioGroup.Friendly;
            _dialog = DialogKind.Unit;
        }

        void OpenGroupDialog(ScenarioGroup g, bool isNew)
        {
            if (g == null && !isNew) return;
            _groupEdit = isNew ? new ScenarioGroup { Id = S.NewId("g"), Name = Mw2Lang.Format("Group %d", S.Groups.Count + 1), Side = ScenarioGroup.Enemy } : g;
            _nameEdit = _groupEdit.Name;
            _isNew = isNew;
            _confirmDelete = false;
            _sideEdit = _groupEdit.Side;
            _loopEdit = _groupEdit.Loop;
            _startEdit = _groupEdit.StartAfter;
            _attackEdit = _groupEdit.AttackAfter;
            _attackGroupEdit = _groupEdit.AttackGroup;
            _dialog = DialogKind.Group;
        }

        int _sideEdit;
        bool _loopEdit;
        string _startEdit = "", _attackEdit = "", _attackGroupEdit = "";

        void OpenPointDialog(ScenarioGroup g, int index, bool isNew, ScenarioWaypoint p = null)
        {
            _groupEdit = g;
            _pointIndex = index;
            _isNew = isNew;
            _confirmDelete = false;
            var src = isNew ? p : g.Route[index];
            _pointEdit = new ScenarioWaypoint
            {
                X = src.X, Y = src.Y, Z = src.Z, Radius = src.Radius, Action = src.Action, HoldSeconds = src.HoldSeconds, TargetGroup = src.TargetGroup
            };
            _dialog = DialogKind.Point;
        }

        void OpenTriggerDialog(ScenarioTrigger t, bool isNew)
        {
            _triggerEdit = isNew ? t : new ScenarioTrigger
            {
                Id = t.Id, Name = t.Name, Condition = t.Condition, X = t.X, Y = t.Y, Z = t.Z, Radius = t.Radius, Group = t.Group,
                Action = t.Action, Message = t.Message, Once = t.Once, Objective = t.Objective, Seconds = t.Seconds, Sound = t.Sound,
                Event = t.Event, Delay = t.Delay
            };
            if (isNew && string.IsNullOrEmpty(_triggerEdit.Group)) _triggerEdit.Group = S.Groups.FirstOrDefault(g => g.Side == ScenarioGroup.Enemy)?.Id ?? "";
            _isNew = isNew;
            _confirmDelete = false;
            _dialog = DialogKind.Trigger;
        }

        static ScenarioUnit Copy(ScenarioUnit u) => new ScenarioUnit
        {
            Id = u.Id, Name = u.Name, Model = u.Model, Mek = u.Mek, Group = u.Group, X = u.X, Y = u.Y, Z = u.Z, Heading = u.Heading,
            Player = u.Player, Skill = u.Skill, AiStyle = u.AiStyle
        };

        // Every dialog row is a table row: the labels in one column wide enough for the longest label of the dialogs
        // (in the current font), the cycled values in one column of a fixed width, so every < and > lines up.
        static readonly string[] DialogLabels =
        {
            "After", "Attack group", "Attack", "Class", "Configuration", "Delay", "Event", "Floor", "Group", "Kind", "Mech",
            "Objective", "Order", "Pilot skill", "Radius", "Route starts", "Seconds", "Section", "Side", "Starts", "Structure",
            "Target", "Technology", "Then", "Type", "Unit", "When", "Zone radius", "Radio voice", "Voice: done", "Voice: failed",
            "Hidden until then", "Only once", "Player", "Repeat route", "Description", "Name", "Text", "Heading",
        };
        float _labelColumn;
        GUIStyle _labelColumnFor;

        float LabelColumn
        {
            get
            {
                if (_labelColumnFor != _chrome.RowGrey)
                {
                    _labelColumnFor = _chrome.RowGrey;
                    _labelColumn = _ui.FontSize * 9f;
                    foreach (string l in DialogLabels)
                        _labelColumn = Mathf.Max(_labelColumn, _chrome.RowGrey.CalcSize(new GUIContent(Mw2Lang.Tr(l))).x);
                    _labelColumn += _ui.FontSize * 0.6f;
                }
                return _labelColumn;
            }
        }

        float ValueColumn => _ui.FontSize * 22f;

        void RowLabel(string label) => GUILayout.Label(Mw2Lang.Tr(label), _chrome.RowGrey, GUILayout.Width(LabelColumn));

        /// <summary>One "&lt; value &gt;" row: returns -1 / +1 when an arrow was clicked.</summary>
        int Cycle(string label, string value)
        {
            int step = 0;
            GUILayout.BeginHorizontal();
            RowLabel(label);
            if (_ui.Button("<")) step = -1;
            GUILayout.Label(Fit(value, _chrome.RowValue, ValueColumn - _chrome.RowValue.padding.horizontal), _chrome.RowValue, GUILayout.Width(ValueColumn));
            if (_ui.Button(">")) step = 1;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            return step;
        }

        bool Switch(string label, bool value)
        {
            GUILayout.BeginHorizontal();
            RowLabel(label);
            if (_ui.Button(Mw2Lang.Tr(value ? "ON" : "OFF"), value ? _ui.Option : _ui.OptionGrey)) value = !value;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            return value;
        }

        string TextRow(string label, string value, float width)
        {
            GUILayout.BeginHorizontal();
            RowLabel(label);
            // The field's text on the label's line: the label's top margin and padding over the field's own padding.
            GUILayout.BeginVertical();
            GUILayout.Space(_chrome.RowGrey.margin.top + _chrome.RowGrey.padding.top - _ui.Field.padding.top);
            value = _ui.TextField(value, Mathf.Min(width, ValueColumn * 1.4f));
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            return value;
        }

        static int Wrap(int i, int n) => n <= 0 ? 0 : ((i % n) + n) % n;

        void DrawDialog()
        {
            float f = _ui.FontSize;
            float w = Mathf.Min(Screen.width * 0.6f, f * 46f), h = Mathf.Min(Screen.height * 0.8f, f * 30f);
            var box = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
            var e = Event.current;
            if (e.type == EventType.Repaint)
            {
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _chrome.Dim);
                _chrome.Panel.Draw(box, false, false, false, false);
                GUI.DrawTexture(new Rect(box.x, box.y, box.width, 3f), _chrome.Accent);
            }
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { _dialog = DialogKind.None; e.Use(); return; }
            GUILayout.BeginArea(new Rect(box.x + f, box.y + f * 0.6f, box.width - f * 2f, box.height - f * 1.2f));
            _dialogScroll = GUILayout.BeginScrollView(_dialogScroll, false, false, GUIStyle.none, GUI.skin.verticalScrollbar, GUIStyle.none);
            switch (_dialog)
            {
                case DialogKind.Unit: UnitDialog(box.width); break;
                case DialogKind.Group: GroupDialog(box.width); break;
                case DialogKind.Point: PointDialog(); break;
                case DialogKind.Trigger: TriggerDialog(box.width); break;
                case DialogKind.Objective: ObjectiveDialog(box.width); break;
                case DialogKind.SaveAs: SaveAsDialog(box.width); break;
                case DialogKind.ConfirmExit: ExitDialog(); break;
            }
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            // Clicks in the dialog must not reach the map below it.
            if (e.type == EventType.MouseDown || e.type == EventType.MouseUp || e.type == EventType.ScrollWheel) e.Use();
        }

        void UnitDialog(float width)
        {
            var u = _unitEdit;
            bool vehicle = IsVehicle(u);
            GUILayout.Label(Mw2Lang.Tr(_isNew ? (vehicle ? "NEW UNIT" : "NEW MECH") : (vehicle ? "UNIT" : "MECH")), _ui.WhiteText);
            GUILayout.Space(_ui.FontSize * 0.4f);
            u.Name = TextRow("Name", u.Name, width * 0.5f);
            int step = Cycle("Kind", Mw2Lang.Tr(vehicle ? "vehicle, aircraft or turret" : "mech"));
            if (step != 0 && Vehicles.Items.Count > 0)
            {
                if (vehicle) PickChassis(u, Math.Max(0, _mechs.Find("commando")), u.Name);
                else PickVehicle(u, Vehicles.Items[0]);
                vehicle = IsVehicle(u);
            }
            if (vehicle) VehicleRows(u);
            else MechRows(u);
            UnitRows(u, vehicle);
        }

        void MechRows(ScenarioUnit u)
        {
            // Side, then weight class, then the mech of that tech and class, then its configuration.
            int chassis = ChassisOf(u);
            var c = _mechs.Items[chassis];
            int tech = c.Tech, cls = WeightClass(c.Tons);
            int step = Cycle("Technology", Mw2Lang.Tr(tech == 0 ? "Clan" : "Inner Sphere"));
            if (step != 0)
            {
                int other = tech == 0 ? 1 : 0;
                // The same class on the other tech when it has one, else its nearest class.
                var classes = Enumerable.Range(0, 4).Where(k => Chassis(other, k).Count > 0).OrderBy(k => Math.Abs(k - cls)).ToList();
                if (classes.Count > 0) chassis = PickChassis(u, Chassis(other, classes[0])[0], c.Name);
            }
            c = _mechs.Items[chassis];
            tech = c.Tech;
            cls = WeightClass(c.Tons);
            var sideClasses = Enumerable.Range(0, 4).Where(k => Chassis(tech, k).Count > 0).ToList();
            step = Cycle("Class", Mw2Lang.Tr(ClassNames[cls]));
            if (step != 0 && sideClasses.Count > 0)
            {
                int at = Math.Max(0, sideClasses.IndexOf(cls));
                chassis = PickChassis(u, Chassis(tech, sideClasses[Wrap(at + step, sideClasses.Count)])[0], c.Name);
            }
            c = _mechs.Items[chassis];
            var same = Chassis(c.Tech, WeightClass(c.Tons));
            // Two entries share a name (Commando CMD and PLY): the code tells them apart.
            bool twin = _mechs.Items.Count(x => x.Name == c.Name && x.Variants.Count > 0) > 1;
            step = Cycle("Mech", twin ? $"{c.Name} ({c.Tons} t, {c.Code})" : $"{c.Name} ({c.Tons} t)");
            if (step != 0 && same.Count > 0)
            {
                int at = Math.Max(0, same.IndexOf(chassis));
                chassis = PickChassis(u, same[Wrap(at + step, same.Count)], c.Name);
            }
            c = _mechs.Items[chassis];
            var variants = c.Variants.Select(v => NetMechTable.Mek(c.Code, v)).ToList();
            if (variants.Count > 0)
            {
                int vi = Math.Max(0, variants.FindIndex(v => string.Equals(v, u.Mek, StringComparison.OrdinalIgnoreCase)));
                step = Cycle("Configuration", variants[vi]);
                if (step != 0) u.Mek = variants[Wrap(vi + step, variants.Count)];
            }
        }

        /// <summary>A vehicle of the game's catalog: its kind (gamepiece type), then the unit of that kind.</summary>
        void VehicleRows(ScenarioUnit u)
        {
            var items = Vehicles.Items;
            var kinds = items.Select(x => x.GpType).Distinct().ToList();
            var current = Vehicles.Find(u.Model, u.Mek) ?? items.FirstOrDefault(x => string.Equals(x.Model, u.Model, StringComparison.OrdinalIgnoreCase));
            if (current == null) return;
            int ki = Math.Max(0, kinds.IndexOf(current.GpType));
            int step = Cycle("Type", Mw2Lang.Tr(ScenarioUnitCatalog.Kind(current.GpType)));
            if (step != 0) { current = items.First(x => x.GpType == kinds[Wrap(ki + step, kinds.Count)]); PickVehicle(u, current); }
            var same = items.Where(x => x.GpType == current.GpType).ToList();
            int at = Math.Max(0, same.IndexOf(current));
            step = Cycle("Unit", $"{current.Name}  ({current.Model} / {current.Mek})");
            if (step != 0) { current = same[Wrap(at + step, same.Count)]; PickVehicle(u, current); }
            GUILayout.Label(Mw2Lang.Format("In the game's missions: %s. AI style %d, as there.", string.Join(" ", current.Missions.Take(8)), current.AiStyle), _ui.GreyWrap);
        }

        /// <summary>Sets the unit to a vehicle of the catalog; a name that was the old unit's follows.</summary>
        void PickVehicle(ScenarioUnit u, ScenarioUnitCatalog.Entry v)
        {
            var old = Vehicles.Find(u.Model, u.Mek);
            string oldName = old != null ? old.Name : _mechs.Find(u.Model) >= 0 ? _mechs.Items[_mechs.Find(u.Model)].Name : u.Name;
            if (u.Name == oldName || string.IsNullOrEmpty(u.Name) || u.Name.StartsWith(oldName + " ")) u.Name = FreeName(v.Name);
            u.Model = v.Model;
            u.Mek = v.Mek;
            u.AiStyle = v.AiStyle;
            u.Player = false;
        }

        ScenarioUnitCatalog _vehicles;

        /// <summary>The game's vehicles, aircraft and turrets, read from the files once per editor.</summary>
        ScenarioUnitCatalog Vehicles => _vehicles ??= ScenarioUnitCatalog.Load(_shell.Prj, _mechs);

        bool IsVehicle(ScenarioUnit u) => _mechs.Find(u.Model) < 0 && Vehicles.Has(u.Model);

        void UnitRows(ScenarioUnit u, bool vehicle)
        {
            int step;
            // Group: the existing ones, then a new group of each side.
            var options = S.Groups.Select(g => (id: g.Id, side: -1, text: $"{g.Name} ({SideName(g.Side)})")).ToList();
            for (int side = 0; side < 3; side++) options.Add((null, side, Mw2Lang.Format("new %s group", SideName(side))));
            int gi = _newGroupSide >= 0 ? options.FindIndex(o => o.side == _newGroupSide) : options.FindIndex(o => o.id == u.Group);
            if (gi < 0) gi = 0;
            step = Cycle("Group", options[gi].text);
            if (step != 0)
            {
                var o = options[Wrap(gi + step, options.Count)];
                _newGroupSide = o.side;
                if (o.id != null) u.Group = o.id;
            }
            GUILayout.BeginHorizontal();
            RowLabel("Heading");
            u.Heading = HeadingDial(u.Heading);
            GUILayout.Space(_ui.FontSize);
            GUILayout.BeginVertical();
            GUILayout.Label(Mw2Lang.Tr("Click or drag in the circle (Shift: by 1 degree)."), _ui.GreyWrap, GUILayout.Width(_ui.FontSize * 14f));
            GUILayout.BeginHorizontal();
            foreach (int d in new[] { -15, -1 }) if (_ui.Button(d.ToString())) u.Heading = Mathf.Repeat(u.Heading + d, 360f);
            string text = _ui.TextField(u.Heading.ToString("0"), _ui.FontSize * 3.5f);
            if (float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float typed)) u.Heading = Mathf.Repeat(typed, 360f);
            GUILayout.Label("°", _ui.WhiteText);
            GUILayout.Space(_ui.FontSize * 0.5f);
            foreach (int d in new[] { 1, 15 }) if (_ui.Button("+" + d)) u.Heading = Mathf.Repeat(u.Heading + d, 360f);
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            var floors = Floors(u.X, u.Z);
            int fi = floors.Select((y, i) => (y, i)).OrderBy(p => Mathf.Abs(p.y - u.Y)).First().i;
            step = Cycle("Floor", floors.Count > 1 ? Mw2Lang.Format("%s m (%d of %d)", floors[fi].ToString("0.0"), fi + 1, floors.Count) : Mw2Lang.Format("%s m", floors[fi].ToString("0.0")));
            if (step != 0) fi = Wrap(fi + step, floors.Count);
            u.Y = floors[fi];
            step = Cycle("Pilot skill", u.Skill.ToString());
            if (step != 0) u.Skill = Mathf.Clamp(u.Skill + step, 1, 6);
            if (!vehicle)
            {
                u.Player = Switch("Player", u.Player);
                GUILayout.Label(Mw2Lang.Tr("The player's mech must be in a friendly group; making this mech the player makes the previous one an AI pilot."), _ui.GreyWrap);
            }
            else u.Player = false;
            GUILayout.Space(_ui.FontSize * 0.6f);
            GUILayout.BeginHorizontal();
            if (OkButton())
            {
                if (_newGroupSide >= 0)
                {
                    var g = new ScenarioGroup { Id = S.NewId("g"), Name = Mw2Lang.Format("Group %d", S.Groups.Count + 1), Side = _newGroupSide };
                    S.Groups.Add(g);
                    u.Group = g.Id;
                }
                if (u.Player) foreach (var other in S.Units) if (other.Id != u.Id) other.Player = false;
                if (_isNew) S.Units.Add(u);
                else
                {
                    int at = S.Units.FindIndex(x => x.Id == u.Id);
                    if (at >= 0) S.Units[at] = u;
                }
                _lastModel = u.Model;
                _lastMek = u.Mek;
                _state.Unit = u.Id;
                _state.Group = u.Group;
                _dialog = DialogKind.None;
                Changed();
            }
            if (!_isNew && _ui.Button(Mw2Lang.Tr("DELETE")))
            {
                var original = S.Unit(u.Id);
                if (original != null) DeleteUnit(original);
                _dialog = DialogKind.None;
            }
            if (_ui.Button(Mw2Lang.Tr("CANCEL"))) _dialog = DialogKind.None;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        static readonly string[] ClassNames = { "Light", "Medium", "Heavy", "Assault" };

        /// <summary>The usual BattleTech weight classes (the mech table MTAB has only the tonnage, +0x29).</summary>
        static int WeightClass(int tons) => tons <= 35 ? 0 : tons <= 55 ? 1 : tons <= 75 ? 2 : 3;

        /// <summary>
        /// The mechs of the table (MTAB "MECH") of one side and class that have a standard configuration in MW2.PRJ, by
        /// tonnage and name. Side is MTAB +0x2d: 0 Clan, 1 Inner Sphere (the coding of a MercNet mission's side limit,
        /// FUN_1001c600).
        /// </summary>
        List<int> Chassis(int tech, int cls) =>
            Enumerable.Range(0, _mechs.Items.Count)
                .Where(i => _mechs.Items[i].Tech == tech && WeightClass(_mechs.Items[i].Tons) == cls && _mechs.Items[i].Variants.Count > 0)
                .OrderBy(i => _mechs.Items[i].Tons).ThenBy(i => _mechs.Items[i].Name, StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>The table entry of a unit: by the code of its configuration (CMD of CMD00STD), else by its model.</summary>
        int ChassisOf(ScenarioUnit u)
        {
            string code = u.Mek != null && u.Mek.Length >= 3 ? u.Mek.Substring(0, 3) : "";
            int i = _mechs.Items.FindIndex(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase) && c.Variants.Count > 0);
            return i >= 0 ? i : Math.Max(0, _mechs.Find(u.Model));
        }

        /// <summary>Sets the unit to a mech of the table with its first configuration; a name that was the old mech's follows.</summary>
        int PickChassis(ScenarioUnit u, int chassis, string oldName)
        {
            var c = _mechs.Items[chassis];
            if (u.Name == oldName || string.IsNullOrEmpty(u.Name) || u.Name.StartsWith(oldName + " ")) u.Name = FreeName(c.Name);
            u.Model = c.Model;
            u.Mek = NetMechTable.Mek(c.Code, c.Variants[0]);
            return chassis;
        }

        static string SideName(int side) => Mw2Lang.Tr(side == ScenarioGroup.Friendly ? "friendly" : side == ScenarioGroup.Enemy ? "enemy" : "neutral");

        void GroupDialog(float width)
        {
            var g = _groupEdit;
            GUILayout.Label(Mw2Lang.Tr(_isNew ? "NEW GROUP" : "GROUP"), _ui.WhiteText);
            GUILayout.Space(_ui.FontSize * 0.4f);
            _nameEdit = TextRow("Name", _nameEdit, width * 0.5f);
            int step = Cycle("Side", SideName(_sideEdit));
            if (step != 0) _sideEdit = Wrap(_sideEdit + step, 3);
            _loopEdit = Switch("Repeat route", _loopEdit);
            // The player's group follows the player, so only the other groups wait for events or attack on one.
            if (!S.Members(g.Id).Any(u => u.Player))
            {
                _startEdit = EventCycle("Route starts", _startEdit, "at once");
                _attackEdit = EventCycle("Attack", _attackEdit, "never");
                if (!string.IsNullOrEmpty(_attackEdit))
                {
                    var others = S.Groups.Where(x => x.Id != g.Id).ToList();
                    if (others.Count == 0) GUILayout.Label(Mw2Lang.Tr("There is no other group to attack."), _ui.RedWrap);
                    else
                    {
                        int ti = others.FindIndex(x => x.Id == _attackGroupEdit);
                        if (ti < 0)
                        {
                            // The player's group first: what the shipped missions' enemies do (destroy userstar).
                            ti = Math.Max(0, others.FindIndex(x => S.Members(x.Id).Any(u => u.Player)));
                            _attackGroupEdit = others[ti].Id;
                        }
                        step = Cycle("Attack group", $"{others[ti].Name} ({SideName(others[ti].Side)})");
                        if (step != 0) _attackGroupEdit = others[Wrap(ti + step, others.Count)].Id;
                    }
                }
                GUILayout.Label(Mw2Lang.Tr("Until its route starts the group stands at its place. Its attack comes before the route: it starts with the event and the route goes on once the attacked group is destroyed."), _ui.GreyWrap);
            }
            if (!_isNew)
            {
                var members = S.Members(g.Id).ToList();
                GUILayout.Label(Mw2Lang.Format("Units (%d of at most %d):", members.Count, Scenario.MaxGroupUnits), _ui.GreyText);
                foreach (var u in members) GUILayout.Label("   " + (u.Player ? "[P] " : "") + u.Name + "  " + u.Mek, _ui.WhiteText);
                GUILayout.Label(Mw2Lang.Format("Route: %d points. Orders the AI carries out at the points: move, hold for a time, attack a group.", g.Route.Count), _ui.GreyWrap);
            }
            if (_confirmDelete)
            {
                var deps = S.Dependents(g.Id);
                int count = S.Members(g.Id).Count();
                GUILayout.Label(Mw2Lang.Format("Delete the group and its %d units?", count), _ui.RedWrap);
                if (deps.Count > 0)
                {
                    GUILayout.Label(Mw2Lang.Tr("These depend on it and will need fixing:"), _ui.RedWrap);
                    foreach (var d in deps) GUILayout.Label("   " + Mw2Lang.Tr(d.Text), _ui.RedWrap);
                }
            }
            GUILayout.Space(_ui.FontSize * 0.6f);
            GUILayout.BeginHorizontal();
            if (OkButton())
            {
                g.Name = string.IsNullOrWhiteSpace(_nameEdit) ? g.Name : _nameEdit.Trim();
                g.Side = _sideEdit;
                g.Loop = _loopEdit;
                g.StartAfter = _startEdit ?? "";
                g.AttackAfter = _attackEdit ?? "";
                g.AttackGroup = string.IsNullOrEmpty(g.AttackAfter) ? "" : _attackGroupEdit ?? "";
                if (_isNew) S.Groups.Add(g);
                _state.Group = g.Id;
                _dialog = DialogKind.None;
                Changed();
            }
            if (!_isNew && _ui.Button(Mw2Lang.Tr(_confirmDelete ? "DELETE GROUP" : "DELETE")))
            {
                if (!_confirmDelete) _confirmDelete = true;
                else
                {
                    _dialog = DialogKind.None;
                    DeleteGroup(g);
                }
            }
            if (_ui.Button(Mw2Lang.Tr("CANCEL"))) _dialog = DialogKind.None;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        void PointDialog()
        {
            var g = _groupEdit;
            var p = _pointEdit;
            GUILayout.Label(_isNew ? Mw2Lang.Format("NEW POINT %d OF %s", (_pointIndex >= 0 ? _pointIndex : g.Route.Count) + 1, g.Name) : Mw2Lang.Format("POINT %d OF %s", _pointIndex + 1, g.Name), _ui.WhiteText);
            GUILayout.Space(_ui.FontSize * 0.4f);
            bool playerGroup = S.Members(g.Id).Any(u => u.Player);
            if (playerGroup)
                GUILayout.Label(Mw2Lang.Tr("The player's group: its points are the player's nav points (the wingmen follow the player)."), _ui.GreyWrap);
            var actions = new[] { ScenarioWaypoint.Move, ScenarioWaypoint.Hold, ScenarioWaypoint.Destroy };
            var names = new[] { "move here (go to nav 0x100)", "hold here (0x400)", "attack a group (destroy 0x2)" };
            int ai = Math.Max(0, Array.IndexOf(actions, p.Action));
            int step = Cycle("Order", Mw2Lang.Tr(names[ai]));
            if (step != 0) p.Action = actions[Wrap(ai + step, actions.Length)];
            if (p.Action == ScenarioWaypoint.Hold)
            {
                step = Cycle("Seconds", p.HoldSeconds.ToString());
                if (step != 0) p.HoldSeconds = Mathf.Clamp(p.HoldSeconds + step * 10, 10, 3600);
            }
            if (p.Action == ScenarioWaypoint.Destroy)
            {
                var others = S.Groups.Where(x => x.Id != g.Id).ToList();
                if (others.Count == 0) GUILayout.Label(Mw2Lang.Tr("There is no other group to attack."), _ui.RedWrap);
                else
                {
                    int ti = Math.Max(0, others.FindIndex(x => x.Id == p.TargetGroup));
                    step = Cycle("Target", $"{others[ti].Name} ({SideName(others[ti].Side)})");
                    if (step != 0) ti = Wrap(ti + step, others.Count);
                    p.TargetGroup = others[ti].Id;
                }
            }
            step = Cycle("Radius", Mw2Lang.Format("%d m", Mathf.RoundToInt(p.Radius)));
            if (step != 0) p.Radius = Mathf.Clamp(p.Radius + step * 10f, 10f, 500f);
            GUILayout.Space(_ui.FontSize * 0.6f);
            GUILayout.BeginHorizontal();
            if (OkButton())
            {
                if (_isNew && _pointIndex >= 0 && _pointIndex <= g.Route.Count) { g.Route.Insert(_pointIndex, p); _state.Point = _pointIndex; }
                else if (_isNew) { g.Route.Add(p); _state.Point = g.Route.Count - 1; }
                else if (_pointIndex < g.Route.Count) g.Route[_pointIndex] = p;
                _state.Group = g.Id;
                _dialog = DialogKind.None;
                Changed();
            }
            if (!_isNew && _ui.Button(Mw2Lang.Tr("DELETE")))
            {
                if (_pointIndex < g.Route.Count) g.Route.RemoveAt(_pointIndex);
                _state.Point = -1;
                _dialog = DialogKind.None;
                Changed();
            }
            if (_ui.Button(Mw2Lang.Tr("CANCEL"))) _dialog = DialogKind.None;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        void TriggerDialog(float width)
        {
            var t = _triggerEdit;
            GUILayout.Label(Mw2Lang.Tr(_isNew ? "NEW TRIGGER" : "TRIGGER"), _ui.WhiteText);
            GUILayout.Space(_ui.FontSize * 0.4f);
            t.Name = TextRow("Name", t.Name, width * 0.5f);
            var conditions = new[] { ScenarioTrigger.PlayerInZone, ScenarioTrigger.GroupDestroyed, ScenarioTrigger.ObjectiveDone,
                                     ScenarioTrigger.ObjectiveFailed, ScenarioTrigger.TimePassed, ScenarioTrigger.AfterEvent };
            var conditionNames = new[] { "the player enters the zone", "a group is destroyed", "an objective is done",
                                         "an objective fails", "mission time passes", "an event happens" };
            int ci = Math.Max(0, Array.IndexOf(conditions, t.Condition));
            int step = Cycle("When", Mw2Lang.Tr(conditionNames[ci]));
            if (step != 0) t.Condition = conditions[Wrap(ci + step, conditions.Length)];
            if (t.Condition == ScenarioTrigger.PlayerInZone)
            {
                step = Cycle("Zone radius", Mw2Lang.Format("%d m", Mathf.RoundToInt(t.Radius)));
                if (step != 0) t.Radius = Mathf.Clamp(t.Radius + step * 10f, 10f, 1000f);
            }
            else if (t.Condition == ScenarioTrigger.ObjectiveDone || t.Condition == ScenarioTrigger.ObjectiveFailed)
            {
                if (S.Objectives.Count == 0) GUILayout.Label(Mw2Lang.Tr("There are no objectives yet."), _ui.RedWrap);
                else
                {
                    int oi = S.Objectives.FindIndex(x => x.Id == t.Objective);
                    string shown = oi >= 0 ? S.Objectives[oi].Text : Mw2Lang.Tr("(choose an objective)");
                    step = Cycle("Objective", shown);
                    if (step != 0 || oi < 0) t.Objective = S.Objectives[Wrap(Math.Max(0, oi) + (oi < 0 ? 0 : step), S.Objectives.Count)].Id;
                }
            }
            else if (t.Condition == ScenarioTrigger.TimePassed)
            {
                step = Cycle("After", Mw2Lang.Format("%d:%s from the start", t.Seconds / 60, (t.Seconds % 60).ToString("00")));
                if (step != 0) t.Seconds = Mathf.Clamp(t.Seconds + step * (Event.current.shift ? 1 : 10), 0, 7200);
            }
            else if (t.Condition == ScenarioTrigger.AfterEvent)
            {
                // Several events (from an imported mission) show in words; the cycle picks one.
                if (ScenarioEvent.Split(t.Event).Count > 1) GUILayout.Label(Mw2Lang.Format("Any of: %s", EventText(t.Event)), _ui.GreyWrap);
                t.Event = EventCycle("Event", ScenarioEvent.Split(t.Event).Count > 1 ? ScenarioEvent.Split(t.Event)[0] : t.Event, "(choose an event)");
            }
            step = Cycle("Delay", t.Delay <= 0 ? Mw2Lang.Tr("none") : Mw2Lang.Format("%d s", t.Delay));
            if (step != 0) t.Delay = Mathf.Clamp(t.Delay + step * (Event.current.shift ? 1 : 5), 0, 3600);
            else
            {
                if (S.Groups.Count == 0) GUILayout.Label(Mw2Lang.Tr("There are no groups yet."), _ui.RedWrap);
                else
                {
                    int gi = S.Groups.FindIndex(x => x.Id == t.Group);
                    string shown = gi >= 0 ? $"{S.Groups[gi].Name} ({SideName(S.Groups[gi].Side)})" : Mw2Lang.Tr("(choose a group)");
                    step = Cycle("Group", shown);
                    if (step != 0) t.Group = S.Groups[Wrap(Math.Max(0, gi) + (gi < 0 ? 0 : step), S.Groups.Count)].Id;
                }
            }
            var actions = new[] { ScenarioTrigger.ShowMessage, ScenarioTrigger.Nothing, ScenarioTrigger.Victory, ScenarioTrigger.Defeat };
            var actionNames = new[] { "show a message", "nothing: only an event to wait for", "end the mission: victory", "end the mission: defeat" };
            int ai = Math.Max(0, Array.IndexOf(actions, t.Action));
            step = Cycle("Then", Mw2Lang.Tr(actionNames[ai]));
            if (step != 0) t.Action = actions[Wrap(ai + step, actions.Length)];
            t.Message = TextRow(t.Action == ScenarioTrigger.ShowMessage ? "Message" : "Message (optional)", t.Message, width * 0.6f);
            t.Sound = SoundRow("Radio voice", t.Sound);
            t.Once = Switch("Only once", t.Once);
            GUILayout.Label(Mw2Lang.Tr("Objectives, a group's route and a group's attack can wait for this trigger (their dialogs: Starts, Route starts, Attack)."), _ui.GreyWrap);
            GUILayout.Space(_ui.FontSize * 0.6f);
            GUILayout.BeginHorizontal();
            if (OkButton())
            {
                if (_isNew) S.Triggers.Add(t);
                else
                {
                    int at = S.Triggers.FindIndex(x => x.Id == t.Id);
                    if (at >= 0) S.Triggers[at] = t;
                }
                _state.Trigger = t.Id;
                _dialog = DialogKind.None;
                Changed();
            }
            if (!_isNew && _ui.Button(Mw2Lang.Tr("DELETE")))
            {
                var original = S.Trigger(t.Id);
                if (original != null) DeleteTrigger(original);
                _dialog = DialogKind.None;
            }
            if (_ui.Button(Mw2Lang.Tr("CANCEL"))) _dialog = DialogKind.None;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        ScenarioObjective _objectiveEdit;

        /// <summary>
        /// The map's named structures, nearest to the point first (by 10 m steps). Structures stacked on one spot (the
        /// floors of a tower) come with the one the map's own mission calls "Target:" first, then in record order.
        /// </summary>
        List<(string name, Vector3 at, int index)> StructuresNear(Vector3 w) =>
            _landmarks.OrderBy(l => Mathf.Round(new Vector2(l.at.x - w.x, l.at.z - w.z).magnitude / 10f))
                .ThenBy(l => (l.name ?? "").TrimStart().StartsWith("Target:", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(l => l.index).ToList();

        /// <summary>A structure's name for an objective text, without the "Target:" some maps put before it.</summary>
        static string StructureName(string name)
        {
            name = (name ?? "").Trim();
            return name.StartsWith("Target:", StringComparison.OrdinalIgnoreCase) ? name.Substring(7).Trim() : name;
        }

        /// <summary>
        /// A ProtectStructures objective's list: every structure whose centre is in the zone (flat distance), without
        /// the ones another objective is about (the compiler gives a structure to the first objective naming it).
        /// Nothing changes before the map is built (an opened file keeps its stored list).
        /// </summary>
        void ProtectList(ScenarioObjective o)
        {
            if (_allStructures.Count == 0 || !ZoneMoved(o)) return;
            KeepZone(o);
            var taken = new HashSet<int>(S.Objectives.Where(x => x.Id != o.Id && x.OneStructure).Select(x => x.Structure));
            o.Structures.Clear();
            foreach (var (at, index) in _allStructures)
                if (!taken.Contains(index) && new Vector2(at.x - o.X, at.z - o.Z).sqrMagnitude <= o.Radius * o.Radius)
                    o.Structures.Add(index);
            o.Structures.Sort();
        }

        void SetStructure(ScenarioObjective o, (string name, Vector3 at, int index) structure)
        {
            o.Type = ScenarioObjective.DestroyStructure;
            o.Structure = structure.index;
            o.Group = "";
            o.Text = Mw2Lang.Format("Destroy %s", StructureName(structure.name));
            if (o.Text.Length > ScenarioObjective.MaxText) o.Text = o.Text.Substring(0, ScenarioObjective.MaxText);
        }

        void OpenObjectiveDialog(ScenarioObjective o, bool isNew)
        {
            _objectiveEdit = isNew ? o : new ScenarioObjective
            {
                Id = o.Id, Text = o.Text, Type = o.Type, Group = o.Group, X = o.X, Y = o.Y, Z = o.Z, Radius = o.Radius, Required = o.Required,
                Structure = o.Structure, Return = o.Return, After = o.After, Hidden = o.Hidden, Bounty = o.Bounty,
                SuccessSound = o.SuccessSound, FailureSound = o.FailureSound
            };
            if (!isNew)
            {
                _objectiveEdit.Structures.AddRange(o.Structures);
                _objectiveEdit.Groups.AddRange(o.Groups);
            }
            _isNew = isNew;
            _dialog = DialogKind.Objective;
        }

        void ObjectiveDialog(float width)
        {
            var o = _objectiveEdit;
            GUILayout.Label(Mw2Lang.Tr(_isNew ? "NEW OBJECTIVE" : "OBJECTIVE"), _ui.WhiteText);
            GUILayout.Space(_ui.FontSize * 0.4f);
            o.Text = TextRow("Text", o.Text, width * 0.6f);
            if (o.Text.Length > ScenarioObjective.MaxText) o.Text = o.Text.Substring(0, ScenarioObjective.MaxText);
            var types = new[] { ScenarioObjective.DestroyGroup, ScenarioObjective.DestroyStructure, ScenarioObjective.ReachZone, ScenarioObjective.ProtectGroup,
                                ScenarioObjective.ProtectStructures, ScenarioObjective.IdentifyGroup, ScenarioObjective.IdentifyStructure,
                                ScenarioObjective.DestroyGroups, ScenarioObjective.DestroyStructures };
            var names = new[] { "destroy a group (0x2)", "destroy a structure (0x2)", "reach the zone (nav point 0x100)", "protect a group (0x4)",
                                "protect the structures in the zone (0x4)", "identify a group (0x8, key I)", "identify a structure (0x8, key I)",
                                "destroy several groups (all their units)", "destroy the structures in the zone (0x2)" };
            int ti = Math.Max(0, Array.IndexOf(types, o.Type));
            int step = Cycle("Type", Mw2Lang.Tr(names[ti]));
            if (step != 0) o.Type = types[Wrap(ti + step, types.Length)];
            string verb = o.Type == ScenarioObjective.IdentifyStructure ? "Identify %s" : "Destroy %s";
            if (o.Type == ScenarioObjective.ReachZone || o.StructureList)
            {
                step = Cycle("Zone radius", Mw2Lang.Format("%d m", Mathf.RoundToInt(o.Radius)));
                if (step != 0) o.Radius = Mathf.Clamp(o.Radius + step * 10f, 10f, 1000f);
                if (o.Type == ScenarioObjective.ReachZone)
                    GUILayout.Label(Mw2Lang.Tr("The zone is a nav point the player sees on the radar and the map (OBJ n)."), _ui.GreyWrap);
                else
                {
                    ProtectList(o);
                    GUILayout.Label(Mw2Lang.Format(o.Type == ScenarioObjective.ProtectStructures
                            ? "%d structures in the zone (other objectives' targets left out). Destroying any of them fails the objective; it is done when every required objective is."
                            : "%d structures in the zone (other objectives' targets left out). The objective is done when all of them are destroyed.", o.Structures.Count),
                                    o.Structures.Count > 0 ? _ui.GreyWrap : _ui.RedWrap);
                }
            }
            else if (o.OneStructure)
            {
                // The map's named structures, nearest to the objective first.
                var list = StructuresNear(new Vector3(o.X, 0f, o.Z));
                if (list.Count == 0) GUILayout.Label(Mw2Lang.Tr("This map has no named structures."), _ui.RedWrap);
                else
                {
                    int si = list.FindIndex(l => l.index == o.Structure);
                    string shown = si >= 0 ? Mw2Lang.Format("%s (%d m)", StructureName(list[si].name),
                        Mathf.RoundToInt(Vector2.Distance(new Vector2(o.X, o.Z), new Vector2(list[si].at.x, list[si].at.z)))) : Mw2Lang.Tr("(choose a structure)");
                    step = Cycle("Structure", shown);
                    if (step != 0 || si < 0)
                    {
                        var pick = list[Wrap(Math.Max(0, si) + (si < 0 ? 0 : step), list.Count)];
                        // A text the editor wrote follows the structure; one the author typed stays.
                        bool autoText = string.IsNullOrWhiteSpace(o.Text) || o.Text == Mw2Lang.Tr("Reach the zone")
                                        || o.Text.StartsWith(Mw2Lang.Format("Destroy %s", "")) || o.Text.StartsWith(Mw2Lang.Format("Identify %s", ""));
                        o.Structure = pick.index;
                        if (autoText) o.Text = Mw2Lang.Format(verb, StructureName(pick.name));
                    }
                    GUILayout.Label(Mw2Lang.Tr(o.Type == ScenarioObjective.IdentifyStructure
                        ? "The player targets the structure and inspects it with I. < > go from the nearest to the farthest."
                        : "The structure is a target on the objectives screen (F12); destroying it completes the objective. < > go from the nearest to the farthest."), _ui.GreyWrap);
                }
            }
            else if (o.Type == ScenarioObjective.DestroyGroups)
            {
                // BET1 "Destroy all enemy resistance": every unit of the chosen groups.
                var player = S.PlayerUnit;
                foreach (var g in S.Groups.Where(g => player == null || g.Id != player.Group))
                {
                    bool on = Switch(Fit($"{g.Name} ({SideName(g.Side)})", _chrome.RowGrey, _ui.FontSize * 8.5f), o.Groups.Contains(g.Id));
                    if (on && !o.Groups.Contains(g.Id)) o.Groups.Add(g.Id);
                    else if (!on) o.Groups.Remove(g.Id);
                }
                GUILayout.Label(Mw2Lang.Format("%d groups; done when all their units are destroyed.", o.Groups.Count), o.Groups.Count > 0 && o.Groups.Count <= 8 ? _ui.GreyWrap : _ui.RedWrap);
            }
            else
            {
                var player = S.PlayerUnit;
                var groups = S.Groups.Where(g => player == null || g.Id != player.Group).ToList();
                if (groups.Count == 0) GUILayout.Label(Mw2Lang.Tr("There is no other group yet."), _ui.RedWrap);
                else
                {
                    int gi = groups.FindIndex(x => x.Id == o.Group);
                    string shown = gi >= 0 ? $"{groups[gi].Name} ({SideName(groups[gi].Side)})" : Mw2Lang.Tr("(choose a group)");
                    step = Cycle("Group", shown);
                    if (step != 0 || gi < 0) o.Group = groups[Wrap(Math.Max(0, gi) + (gi < 0 ? 0 : step), groups.Count)].Id;
                }
            }
            if (o.Type == ScenarioObjective.IdentifyGroup)
                GUILayout.Label(Mw2Lang.Tr("The player targets every unit of the group and inspects it with I."), _ui.GreyWrap);
            // The objectives screen's groups (MTBL +0x2E): 1 Target and 8 Return decide the mission, 2 Bonus and 4
            // Bounty do not.
            int section = o.Return ? 2 : o.Required ? 0 : o.Bounty ? 3 : 1;
            var sections = new[] { "Target (required)", "Bonus (optional)", "Return (required, the way out)", "Bounty (optional)" };
            step = Cycle("Section", Mw2Lang.Tr(sections[section]));
            if (step != 0)
            {
                section = Wrap(section + step, 4);
                o.Required = section == 0 || section == 2;
                o.Return = section == 2;
                o.Bounty = section == 3;
            }
            GUILayout.Label(Mw2Lang.Tr(o.Type == ScenarioObjective.ProtectGroup || o.Type == ScenarioObjective.ProtectStructures
                ? (o.Required ? "Required: the mission is lost if one of them is destroyed." : "Bonus: shown on the objectives screen, it does not decide the mission.")
                : o.Return ? "Return: listed under Return on the objectives screen; required like a Target. Usually a zone that starts after the targets are done."
                : (o.Required ? "Required (Target): the mission is won when every required objective is done." : "Bonus: shown on the objectives screen, it does not decide the mission.")), _ui.GreyWrap);
            o.SuccessSound = SoundRow("Voice: done", o.SuccessSound);
            o.FailureSound = SoundRow("Voice: failed", o.FailureSound);
            o.After = EventCycle("Starts", o.After, "at the start", o.Id);
            if (!string.IsNullOrEmpty(o.After))
            {
                o.Hidden = Switch("Hidden until then", o.Hidden);
                GUILayout.Label(Mw2Lang.Tr(o.Hidden ? "Not on the objectives screen until it starts." : "On the objectives screen from the start (In progress), counted only from the event."), _ui.GreyWrap);
            }
            GUILayout.Space(_ui.FontSize * 0.6f);
            GUILayout.BeginHorizontal();
            if (OkButton())
            {
                if (_isNew) S.Objectives.Add(o);
                else
                {
                    int at = S.Objectives.FindIndex(x => x.Id == o.Id);
                    if (at >= 0) S.Objectives[at] = o;
                }
                _state.Objective = o.Id;
                _dialog = DialogKind.None;
                Changed();
            }
            if (!_isNew && _ui.Button(Mw2Lang.Tr("DELETE")))
            {
                var original = S.Objective(o.Id);
                if (original != null) DeleteObjective(original);
                _dialog = DialogKind.None;
            }
            if (_ui.Button(Mw2Lang.Tr("CANCEL"))) _dialog = DialogKind.None;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// The heading dial of the unit dialog: a compass circle (N up, as the map) with the hull's direction as a needle;
        /// a click or a drag in the circle points the hull there, in steps of 5 degrees (Shift: 1 degree).
        /// </summary>
        float HeadingDial(float heading)
        {
            float size = _ui.FontSize * 7f;
            var rect = GUILayoutUtility.GetRect(size, size, GUILayout.Width(size), GUILayout.Height(size));
            int id = GUIUtility.GetControlID(FocusType.Passive);
            var e = Event.current;
            var centre = rect.center;
            float radius = size * 0.45f;
            switch (e.GetTypeForControl(id))
            {
                case EventType.MouseDown:
                    if (e.button == 0 && (e.mousePosition - centre).magnitude <= radius * 1.1f) { GUIUtility.hotControl = id; heading = DialAngle(e, centre, heading); e.Use(); }
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == id) { heading = DialAngle(e, centre, heading); e.Use(); }
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id) { GUIUtility.hotControl = 0; e.Use(); }
                    break;
                case EventType.Repaint:
                {
                    // GL works in screen pixels; the dialog's layout area and scroll move the rectangle.
                    var c = GUIUtility.GUIToScreenPoint(centre);
                    GlBegin(GL.LINES);
                    Circle(c, radius, new Color(1f, 1f, 1f, 0.5f), 2f);
                    for (int k = 0; k < 36; k++)
                    {
                        var d = HeadingDir(k * 10f);
                        float inner = k % 9 == 0 ? 0.72f : k % 3 == 0 ? 0.82f : 0.9f;
                        Line(c + d * radius * inner, c + d * radius, new Color(1f, 1f, 1f, k % 9 == 0 ? 0.9f : 0.45f), 1f);
                    }
                    var n = HeadingDir(heading);
                    Line(c, c + n * radius * 0.95f, ShellOptionsLook.Red, 3f);
                    GlEnd();
                    GlBegin(GL.TRIANGLES);
                    GL.Color(ShellOptionsLook.Red);
                    var side = new Vector2(-n.y, n.x);
                    V(c + n * radius * 1.02f);
                    V(c + n * radius * 0.78f + side * radius * 0.09f);
                    V(c + n * radius * 0.78f - side * radius * 0.09f);
                    GlEnd();
                    var small = new GUIStyle(_ui.GreyText) { alignment = TextAnchor.MiddleCenter };
                    float t = _ui.FontSize;
                    GUI.Label(new Rect(centre.x - t, rect.y - t * 0.15f, t * 2, t), "N", small);
                    GUI.Label(new Rect(centre.x - t, rect.yMax - t * 0.85f, t * 2, t), "S", small);
                    GUI.Label(new Rect(rect.xMax - t * 1.4f, centre.y - t * 0.5f, t * 2, t), "E", small);
                    GUI.Label(new Rect(rect.x - t * 0.6f, centre.y - t * 0.5f, t * 2, t), "W", small);
                    break;
                }
            }
            return heading;
        }

        static float DialAngle(Event e, Vector2 centre, float heading)
        {
            var d = e.mousePosition - centre;
            if (d.sqrMagnitude < 4f) return heading;
            // Screen up is north (+Z) and right is east (+X), as on the map.
            float a = Mathf.Repeat(Mathf.Atan2(d.x, -d.y) * Mathf.Rad2Deg, 360f);
            float stepDegrees = e.shift ? 1f : 5f;
            return Mathf.Repeat(Mathf.Round(a / stepDegrees) * stepDegrees, 360f);
        }

        void SaveAsDialog(float width)
        {
            GUILayout.Label(Mw2Lang.Tr("SAVE AS"), _ui.WhiteText);
            GUILayout.Space(_ui.FontSize * 0.4f);
            _nameEdit = TextRow("Name", _nameEdit, width * 0.55f);
            _descEdit = TextRow("Description", _descEdit, width * 0.55f);
            GUILayout.Label(Mw2Lang.Format("Saved in %s", ScenarioStore.EditorPath(_nameEdit)), _ui.GreyWrap);
            GUILayout.Space(_ui.FontSize * 0.6f);
            GUILayout.BeginHorizontal();
            if (_ui.Button(Mw2Lang.Tr("SAVE")) && !string.IsNullOrWhiteSpace(_nameEdit))
            {
                S.Name = _nameEdit.Trim();
                S.Description = _descEdit ?? "";
                _dialog = DialogKind.None;
                Save(true);
            }
            if (_ui.Button(Mw2Lang.Tr("CANCEL"))) _dialog = DialogKind.None;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        void ExitDialog()
        {
            GUILayout.Label(Mw2Lang.Tr("The scenario has changes that are not saved."), _ui.WhiteWrap);
            GUILayout.Space(_ui.FontSize * 0.6f);
            GUILayout.BeginHorizontal();
            if (_ui.Button(Mw2Lang.Tr("SAVE AND EXIT")))
            {
                _dialog = DialogKind.None;
                if (Save(false)) Exit();
            }
            if (_ui.Button(Mw2Lang.Tr("EXIT WITHOUT SAVING")))
            {
                _dialog = DialogKind.None;
                _state = null;
                Exit();
            }
            if (_ui.Button(Mw2Lang.Tr("CANCEL"))) _dialog = DialogKind.None;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        // ---- check, save, export, preview ----

        bool RunCheck(bool report)
        {
            _problems.Clear();
            _problems.AddRange(ScenarioRun.Check(_shell, S));
            if (report) _status = _problems.Count == 0 ? Mw2Lang.Tr("No problems: the scenario can be played.") : Mw2Lang.Format("%d problems to fix (left).", _problems.Count);
            return _problems.Count == 0;
        }

        /// <summary>SAVE: the scenario as it is (problems and all) in Scenarios/Editor under its name.</summary>
        bool Save(bool asNew)
        {
            string path = ScenarioStore.EditorPath(S.Name);
            if (!asNew && _state.Path != null && Path.GetFileNameWithoutExtension(_state.Path) == ScenarioStore.FileName(S.Name)) path = _state.Path;
            string error = ScenarioStore.Write(path, S);
            if (error != null) { _status = Mw2Lang.Format("Cannot save: %s", error); return false; }
            _state.Path = path;
            _state.Dirty = false;
            _status = Mw2Lang.Format("Saved: %s", path);
            Debug.Log("MW2 scenario editor: saved " + path);
            return true;
        }

        /// <summary>EXPORT: the checked scenario as Scenarios/&lt;name&gt;.mw2scenario, which Play Scenario lists.</summary>
        void Export()
        {
            if (!RunCheck(true)) return;
            string path = ScenarioStore.ExportPath(S.Name);
            string error = ScenarioStore.Write(path, S);
            _status = error != null ? Mw2Lang.Format("Cannot export: %s", error) : Mw2Lang.Format("Exported: %s (Mercenary -> Play Scenario)", path);
            if (error == null) Debug.Log("MW2 scenario editor: exported " + path);
        }

        /// <summary>PREVIEW: the scenario as it is now, through the normal mission; the editor comes back after it.</summary>
        void Preview()
        {
            if (!RunCheck(true)) return;
            _page = Page.Preview;
            _dialog = DialogKind.None;
            // The editor's copy of the map goes first, so the preview's floors are found on its own map only.
            DestroyMap();
            RestoreCamera();
            Debug.Log("MW2 scenario editor: preview of " + S.Name);
            StartCoroutine(ScenarioRun.Launch(_shell, S,
                problems =>
                {
                    _problems.Clear();
                    _problems.AddRange(problems);
                    StartCoroutine(BuildMap());
                },
                () =>
                {
                    _status = Mw2Lang.Format("Preview ended: %s", ScenarioRun.LastOutcome);
                    StartCoroutine(BuildMap());
                }));
        }

        // ---- for the automatic checks ----

        /// <summary>The live editor, for the checks that drive it (--scenario-editor-check).</summary>
        internal static ScenarioEditor Instance => _instance;
        internal bool Editing => _page == Page.Edit && _map != null;
        internal bool Previewing => _page == Page.Preview;
        internal Vector3 ViewCenter => _state.Center;
        internal float ViewSize => _state.Size;
        internal string SelectedGroup => _state.Group;
        internal string StatusLine => _status;
        internal IReadOnlyList<ScenarioProblem> Problems => _problems;
        internal void CheckNew(ScenarioMaps.Map map) => NewScenario(map);
        internal void CheckOpen(string path) => OpenFile(path);
        internal void CheckPreview() => Preview();
        internal bool CheckSave() => Save(false);
        internal void CheckExport() => Export();
        internal void CheckExit() => Exit();
        internal void CheckSelectGroup(string id) { _state.Group = id; _state.Mode = Mode.Routes; }
        internal void CheckView(Vector3 center, float size) { _state.Center = center; _state.Size = size; ApplyCamera(); }
        internal void CheckChanged() => Changed();
        internal void CheckUndo(bool redo) => Undo(redo);
        internal void CheckUnitDialog(string unitId) { if (S.Unit(unitId) is ScenarioUnit u) OpenUnitDialog(u, false); }
        internal void CheckObjectiveDialog(string id) { if (S.Objective(id) is ScenarioObjective o) OpenObjectiveDialog(o, false); }
        internal void CheckCloseDialog() => _dialog = DialogKind.None;

        // ---- for the recorded demonstration (--scenario-editor-demo) ----
        bool _demoOk;
        Rect _okRect;

        /// <summary>A dialog's OK button; the demonstration presses it with <see cref="DemoPressOk"/>.</summary>
        bool OkButton()
        {
            bool pressed = _ui.Button(Mw2Lang.Tr("OK"), _chrome.Primary);
            if (Event.current.type == EventType.Repaint) _okRect = GUILayoutUtility.GetLastRect();
            if (_demoOk && Event.current.type == EventType.Repaint) { _demoOk = false; return true; }
            return pressed;
        }

        internal void DemoPressOk() => _demoOk = true;
        internal Rect DemoOkRect => _okRect;
        internal bool DemoDialogOpen => _dialog != DialogKind.None;
        internal Vector2 DemoToGui(Vector3 w) => ToGui(w);
        internal void DemoAddAt(Mode mode, Vector3 w) { SetMode(mode); AddAt(w); }
        internal ScenarioUnit DemoUnit => _unitEdit;
        internal ScenarioObjective DemoObjective => _objectiveEdit;
        internal ScenarioTrigger DemoTrigger => _triggerEdit;
        internal ScenarioWaypoint DemoPoint => _pointEdit;
        internal void DemoVehicle(string model, string mek) { if (Vehicles.Find(model, mek) is ScenarioUnitCatalog.Entry v) PickVehicle(_unitEdit, v); }
        internal void DemoMech(string code)
        {
            int i = _mechs.Items.FindIndex(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase) && c.Variants.Count > 0);
            if (i >= 0) PickChassis(_unitEdit, i, _unitEdit.Name);
        }
        internal void DemoNewGroup(int side) => _newGroupSide = side;
        internal void DemoGroup(string id) { _newGroupSide = -1; if (_unitEdit != null) _unitEdit.Group = id; }
        internal void DemoGroupEdit(string name, string startAfter, string attackAfter, string attackGroup)
        {
            if (name != null) _nameEdit = name;
            if (startAfter != null) _startEdit = startAfter;
            if (attackAfter != null) _attackEdit = attackAfter;
            if (attackGroup != null) _attackGroupEdit = attackGroup;
        }
        internal void DemoStatus(string text) => _status = text;
        /// <summary>The open objective about the named structure nearest the place, as a double-click by its label makes it.</summary>
        internal void DemoSetStructure(Vector3 near)
        {
            var list = StructuresNear(near);
            if (list.Count > 0 && _objectiveEdit != null) SetStructure(_objectiveEdit, list[0]);
        }
        internal void CheckGroupDialog(string id) { if (S.Group(id) is ScenarioGroup g) OpenGroupDialog(g, false); }
        internal void CheckTriggerDialog(string id) { if (S.Trigger(id) is ScenarioTrigger t) OpenTriggerDialog(t, false); }
        /// <summary>A vehicle of the catalog added as the unit dialog makes it (PickVehicle), on the given floor.</summary>
        internal ScenarioUnit CheckAddVehicle(string model, string mek, Vector3 at, string group)
        {
            var v = Vehicles.Find(model, mek);
            if (v == null) return null;
            var u = new ScenarioUnit { Id = S.NewId("u"), Group = group, X = at.x, Y = at.y, Z = at.z };
            PickVehicle(u, v);
            S.Units.Add(u);
            return u;
        }
        /// <summary>A new required objective to destroy the named structure nearest to the point, as a double-click by its label makes.</summary>
        internal ScenarioObjective CheckStructureObjective(Vector3 near)
        {
            var list = StructuresNear(near);
            if (list.Count == 0) return null;
            var o = new ScenarioObjective { Id = S.NewId("o"), X = near.x, Z = near.z, Y = Floor(near.x, near.z) };
            SetStructure(o, list[0]);
            S.Objectives.Add(o);
            Changed();
            return o;
        }
        internal void CheckMode(Mode m) => SetMode(m);
        internal static float CheckFloor(float x, float z, float near = float.NaN) => Floor(x, z, near);
        internal static List<float> CheckFloors(float x, float z) => Floors(x, z);
    }
}

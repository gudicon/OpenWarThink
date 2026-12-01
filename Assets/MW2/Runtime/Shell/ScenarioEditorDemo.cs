using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using MW2.Formats;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace MW2.Shell
{
    /// <summary>
    /// A recorded demonstration of the scenario editor (--scenario-editor-demo OUT.mp4 --demo-ffmpeg FFMPEG [--demo-captions
    /// FILE.json]): BET1 made from an empty map through the editor's own dialogs (units, groups, routes, objectives, events,
    /// a radio trigger, the mission area), then played in the preview. A pointer moves to every place the author would
    /// click, captions explain each step, and every frame goes to ffmpeg at a fixed game step (Time.captureFramerate), so
    /// the video is smooth however slow the encoding. Captions are English unless a JSON file of {key: text} replaces them.
    /// Port addition with no counterpart in the original program.
    /// </summary>
    public sealed class ScenarioEditorDemo : MonoBehaviour
    {
        const int Fps = 30;
        string _out, _ffmpeg;
        Dictionary<string, object> _captions;
        Process _process;
        Stream _pipe;
        Texture2D _frame;
        int _width, _height, _written, _frameStep = 1;
        bool _fast;
        bool _recording;
        string _caption = "", _title = "";
        Vector2 _pointer, _pointerFrom, _pointerTo;
        float _pointerStart, _pointerEnd = -1;
        bool _pointerShown, _pressed;
        float _pressUntil;
        GUIStyle _captionStyle, _titleStyle;
        Texture2D _arrow;
        ScenarioEditor _editor;

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, name);
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void FromCommandLine()
        {
            string output = Arg("--scenario-editor-demo");
            if (output == null) return;
            var go = new GameObject("MW2 scenario editor demo");
            DontDestroyOnLoad(go);
            var demo = go.AddComponent<ScenarioEditorDemo>();
            demo._out = Path.GetFullPath(output);
            demo._ffmpeg = Arg("--demo-ffmpeg") ?? "ffmpeg";
            string captions = Arg("--demo-captions");
            if (captions != null && File.Exists(captions) && MiniJson.Parse(File.ReadAllText(captions), true) is Dictionary<string, object> c) demo._captions = c;
        }

        string T(string key, string english) => _captions != null && _captions.TryGetValue(key, out var v) && v is string s ? s : english;

        IEnumerator Start()
        {
            Application.runInBackground = true;
            Mw2Shell shell = null;
            float until = Time.realtimeSinceStartup + 60f;
            while ((shell == null || shell.Prj == null || shell.Career.Msg23C7 != 0xc02b) && Time.realtimeSinceStartup < until)
            {
                shell = FindAnyObjectByType<Mw2Shell>();
                yield return null;
            }
            if (shell == null || shell.Prj == null) { Debug.LogError("MW2 demo: no shell"); Quit(); yield break; }
            yield return new WaitForSecondsRealtime(1f);
            IEnumerator run = null;
            try { run = Run(shell); } catch (Exception e) { Debug.LogException(e); }
            if (run != null) yield return run;
            Stop();
            Quit();
        }

        void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit(0);
#endif
        }

        // ---- the steps ----

        IEnumerator Wait(float seconds) { yield return new WaitForSeconds(seconds); }

        IEnumerator Say(string key, string english, float seconds = 0f)
        {
            _caption = T(key, english);
            if (seconds > 0) yield return Wait(seconds);
        }

        /// <summary>The pointer to a place on the screen, then a click there.</summary>
        IEnumerator Point(Vector2 at, bool click = true, float travel = 0.7f)
        {
            _pointerShown = true;
            _pointerFrom = _pointer;
            _pointerTo = at;
            _pointerStart = Time.time;
            _pointerEnd = Time.time + travel;
            yield return Wait(travel + 0.15f);
            if (click)
            {
                _pressed = true;
                _pressUntil = Time.time + 0.25f;
                yield return Wait(0.3f);
            }
        }

        IEnumerator PointWorld(Vector3 w, bool click = true) => Point(_editor.DemoToGui(w), click);

        IEnumerator PressOk(float look = 1.6f)
        {
            yield return Wait(look);
            var r = _editor.DemoOkRect;
            yield return Point(r.center);
            _editor.DemoPressOk();
            yield return Wait(0.4f);
        }

        /// <summary>A double-click at a map place in the mode: the editor's own dialog opens.</summary>
        IEnumerator AddAt(ScenarioEditor.Mode mode, Vector3 w)
        {
            _editor.CheckMode(mode);
            yield return PointWorld(w, true);
            _editor.DemoAddAt(mode, w);
            yield return Wait(0.5f);
        }

        IEnumerator Run(Mw2Shell shell)
        {
            var tool = Mw2ModTools.Tools.FirstOrDefault(t => t.Id == "scenario-editor");
            if (tool == null) { Debug.LogError("MW2 demo: the Scenario Editor mod is not active"); yield break; }
            BeginRecording();
            _title = T("title", "SCENARIO EDITOR: BET1 FROM SCRATCH");
            yield return Say("intro", "MechWarrior 2: Mercenaries, the scenario editor. We make the campaign's first mission, BET1, on an empty map.", 4f);
            shell.MenuCommand(tool.Command);
            yield return null;
            _editor = ScenarioEditor.Instance;
            if (_editor == null) { Debug.LogError("MW2 demo: the editor did not open"); yield break; }
            yield return Say("start", "Mercenary -> Scenario Editor. The maps of the game: we take BET1, without its units and orders.", 4f);
            var maps = ScenarioRun.Maps(shell);
            var bet1 = maps.Find("BET1");
            _editor.CheckNew(bet1);
            float until = Time.realtimeSinceStartup + 120f;
            while (!_editor.Editing && Time.realtimeSinceStartup < until) yield return null;
            var s = ScenarioEditor.Current;
            var floor3 = FindObjectsByType<Mw2Destructible>(FindObjectsSortMode.None).FirstOrDefault(d => d.DisplayName != null && d.DisplayName.Contains("3rd Floor"));
            Vector3 bank = floor3 != null ? floor3.transform.position : Vector3.zero;
            Vector3 G(float x, float z) => new Vector3(x, ScenarioEditor.CheckFloor(x, z), z);
            _editor.CheckView(new Vector3(150f, 0f, 100f), 3400f);
            yield return Say("map", "The map from above: the city, the bank in its centre, open fields around.", 3.5f);

            // ---- units ----
            _title = T("t-units", "1  UNITS");
            yield return Say("player", "Double-click the ground in UNITS: a mech. Ours stands south of the city, in the player's lance.");
            yield return AddAt(ScenarioEditor.Mode.Units, G(100f, -809f));
            _editor.DemoUnit.Name = "Player";
            _editor.DemoUnit.Heading = 0f;
            _editor.DemoUnit.Player = true;
            yield return PressOk(2.2f);
            var mine = s.PlayerUnit?.Group;

            yield return Say("heli", "The enemy: a rebel helicopter. Kind - vehicle, aircraft or turret; the game's own units, with their AI.");
            yield return AddAt(ScenarioEditor.Mode.Units, G(1209f, 947f));
            _editor.DemoVehicle("aircrfta", "CHP00STD");
            _editor.DemoNewGroup(ScenarioGroup.Enemy);
            yield return PressOk(2.4f);
            string heli = s.Groups.Last().Id;

            yield return Say("scouts", "Two Armored Scouts and a Rebel Commando wait in the streets, each in its own group.");
            var others = new List<string>();
            foreach (var (x, z, model, mek, name) in new[] { (806f, 155f, "tankb", "LBT00STD", (string)null), (-531f, -175f, "tankb", "LBT00STD", null), (-315f, 832f, "", "CMD", "Rebel Commando") })
            {
                yield return AddAt(ScenarioEditor.Mode.Units, G(x, z));
                if (model.Length > 0) _editor.DemoVehicle(model, mek);
                else { _editor.DemoMech(mek); _editor.DemoUnit.Name = name; }
                _editor.DemoNewGroup(ScenarioGroup.Enemy);
                yield return PressOk(1.2f);
                others.Add(s.Groups.Last().Id);
            }

            yield return Say("allies", "Our employer's mechs, a Crab and a Sentinel, guard the landing zone.");
            yield return AddAt(ScenarioEditor.Mode.Units, G(150f, -900f));
            _editor.DemoMech("CRB");
            _editor.DemoNewGroup(ScenarioGroup.Friendly);
            yield return PressOk(1.2f);
            string allies = s.Groups.Last().Id;
            yield return AddAt(ScenarioEditor.Mode.Units, G(175f, -915f));
            _editor.DemoMech("SEN");
            _editor.DemoGroup(allies);
            _editor.DemoUnit.Player = false;
            yield return PressOk(1.2f);

            // ---- groups: names ----
            _title = T("t-groups", "2  GROUPS");
            yield return Say("names", "In GROUPS a double-click names the group and sets its side.");
            foreach (var (id, name) in new[] { (heli, "Helicopter"), (others[0], "Armored Scout"), (others[1], "Armored Scout 2"), (others[2], "Rebel Commando"), (allies, "DC Lance") })
            {
                var lead = s.Members(id).FirstOrDefault();
                _editor.CheckMode(ScenarioEditor.Mode.Groups);
                if (lead != null) yield return PointWorld(new Vector3(lead.X, 0, lead.Z));
                _editor.CheckGroupDialog(id);
                _editor.DemoGroupEdit(name, null, null, null);
                yield return PressOk(0.9f);
            }

            // ---- routes ----
            _title = T("t-routes", "3  ROUTES");
            yield return Say("route", "ROUTES: the helicopter patrols around the city, point by point, and holds at the last one.");
            _editor.CheckSelectGroup(heli);
            var patrol = new[] { (1180f, -707f), (-905f, -736f), (-848f, 1062f), (346f, 1105f) };
            for (int i = 0; i < patrol.Length; i++)
            {
                yield return AddAt(ScenarioEditor.Mode.Routes, G(patrol[i].Item1, patrol[i].Item2));
                if (i == patrol.Length - 1) { _editor.DemoPoint.Action = ScenarioWaypoint.Hold; _editor.DemoPoint.HoldSeconds = 0; }
                yield return PressOk(i == patrol.Length - 1 ? 1.8f : 0.6f);
            }
            yield return Say("nav", "Our lance gets a nav point in the city: Nav Alpha.");
            _editor.CheckSelectGroup(mine);
            yield return AddAt(ScenarioEditor.Mode.Routes, G(346f, 250f));
            _editor.DemoPoint.Name = "Nav Alpha";
            _editor.DemoPoint.Radius = 200f;
            yield return PressOk(1.4f);

            // ---- objectives ----
            _title = T("t-objectives", "4  OBJECTIVES");
            _editor.CheckView(bank, 900f);
            yield return Say("floor", "OBJECTIVES: a double-click by the label \"Target: 3rd Floor\" makes the target - destroy the bank's 3rd floor.");
            yield return AddAt(ScenarioEditor.Mode.Objectives, bank + new Vector3(4f, 0f, 4f));
            _editor.DemoSetStructure(bank + new Vector3(4f, 0f, 4f));
            _editor.DemoObjective.Text = "Destroy 3rd Floor of Bank";
            yield return PressOk(2.6f);
            var floorObj = s.Objectives.Last();

            yield return Say("keep", "A bonus: the other nine floors must stand. The zone around the bank finds them.");
            yield return AddAt(ScenarioEditor.Mode.Objectives, bank + new Vector3(-6f, 0f, -6f));
            _editor.DemoObjective.Type = ScenarioObjective.ProtectStructures;
            _editor.DemoObjective.Radius = 25f;
            _editor.DemoObjective.Required = false;
            _editor.DemoObjective.Text = "Destroy no other Floors";
            yield return PressOk(2.6f);

            _editor.CheckView(new Vector3(150f, 0f, 100f), 3400f);
            yield return Say("all", "A second bonus: destroy every enemy group.");
            yield return AddAt(ScenarioEditor.Mode.Objectives, G(-200f, 400f));
            _editor.DemoObjective.Type = ScenarioObjective.DestroyGroups;
            _editor.DemoObjective.Groups.Clear();
            _editor.DemoObjective.Groups.AddRange(new[] { heli, others[0], others[1], others[2] });
            _editor.DemoObjective.Required = false;
            _editor.DemoObjective.Text = "Destroy all enemy resistance";
            yield return PressOk(2.4f);

            yield return Say("beta", "The way out, Nav Beta: a Return objective that starts only once the 3rd floor is down.");
            yield return AddAt(ScenarioEditor.Mode.Objectives, G(100f, -1250f));
            var beta = _editor.DemoObjective;
            beta.Type = ScenarioObjective.ReachZone;
            beta.Radius = 100f;
            beta.Required = true;
            beta.Return = true;
            beta.Text = "Nav Beta";
            beta.After = ScenarioEvent.Make(ScenarioEvent.Done, floorObj.Id);
            yield return PressOk(2.8f);

            // ---- events ----
            _title = T("t-events", "5  EVENTS");
            yield return Say("attack", "Events: when the floor falls, the helicopter turns on us; the others attack then too, or as soon as any rebel group is destroyed.");
            string floorDone = ScenarioEvent.Make(ScenarioEvent.Done, floorObj.Id);
            foreach (var id in new[] { heli }.Concat(others))
            {
                var lead = s.Members(id).FirstOrDefault();
                _editor.CheckMode(ScenarioEditor.Mode.Groups);
                if (lead != null) yield return PointWorld(new Vector3(lead.X, 0, lead.Z));
                _editor.CheckGroupDialog(id);
                string when = id == heli ? floorDone
                    : ScenarioEvent.Join(new[] { floorDone }.Concat(new[] { heli }.Concat(others).Select(g => ScenarioEvent.Make(ScenarioEvent.Destroyed, g))));
                _editor.DemoGroupEdit(null, null, when, mine);
                yield return PressOk(id == heli ? 2.6f : 1.0f);
            }

            _title = T("t-triggers", "6  TRIGGERS AND RADIO");
            yield return Say("radio", "A trigger: 5 seconds after the floor, the employer's radio message - the game's own voice.");
            yield return AddAt(ScenarioEditor.Mode.Triggers, G(300f, -600f));
            var t = _editor.DemoTrigger;
            t.Name = "Radio";
            t.Condition = ScenarioTrigger.AfterEvent;
            t.Event = floorDone;
            t.Delay = 5;
            t.Sound = "bet1001S";
            t.Action = ScenarioTrigger.Nothing;
            yield return PressOk(2.8f);

            yield return Say("area", "The mission area, 2500 m: leaving it warns on the radio, 200 m further the mission is lost.");
            _editor.CheckView(new Vector3(0f, 0f, 0f), 7000f);
            s.AreaRadius = 2500f; s.AreaX = 0f; s.AreaZ = 0f;
            _editor.CheckChanged();
            yield return Wait(3.2f);

            s.Name = "BET1 from scratch";
            _editor.CheckChanged();
            _editor.CheckSave();
            yield return Say("saved", "Saved. Now PREVIEW: the scenario plays at once, in our cockpit.", 3f);

            // ---- the preview ----
            _title = T("t-play", "7  PREVIEW");
            _pointerShown = false;
            _editor.CheckPreview();
            until = Time.realtimeSinceStartup + 180f;
            ScenarioRun run = null;
            while (run == null && Time.realtimeSinceStartup < until) { run = FindAnyObjectByType<ScenarioRun>(); yield return null; }
            if (run == null) yield break;
            var director = run.GetComponent<Mw2MissionDirector>();
            var cockpit = director.Player.GetComponent<Mw2Cockpit>();
            yield return Wait(2f);
            if (cockpit != null) cockpit.ObjectivesShown = true;
            yield return Say("cockpit", "In the cockpit. The objectives screen (F12) lists our four objectives.", 5f);
            if (cockpit != null) cockpit.ObjectivesShown = false;
            yield return Play(director, cockpit);
            // The mission's own exit ("Exiting Mission Area...") takes its time; past 15 s of film the cut goes on.
            float stop = Time.time + 15f;
            while (FindAnyObjectByType<ScenarioRun>() != null && Time.time < stop) yield return null;
            _title = "";
            yield return Say("end", "Back in the editor. BET1, made from scratch in the scenario editor.", 4f);
        }

        /// <summary>
        /// The mission played to its end by the port's test pilot (MechAutopilot, tactic Balanced, which carries the
        /// mission's objectives: the 3rd floor, Nav Beta), filmed from the cockpit. Captions follow the mission's own
        /// events; the walks between fights run four times faster in the film (every fourth frame, marked x4).
        /// Past 8 minutes of game time the rest is played by moving the mech (as in a cut).
        /// </summary>
        IEnumerator Play(Mw2MissionDirector director, Mw2Cockpit cockpit)
        {
            var me = director.Player.GetComponent<Mw2MechCombat>();
            var pilot = director.Player.GetComponent<Autopilot.MechAutopilot>();
            var team0 = director.Teams.Find(x => x.Team == 0);
            int Entry(string text) => team0 == null ? -1 : team0.Orders.FindIndex(o => o.Text == text);
            int floorE = Entry("Destroy 3rd Floor of Bank"), betaE = Entry("Nav Beta"), allE = Entry("Destroy all enemy resistance");
            if (pilot != null) { pilot.Tactic = Autopilot.PilotTactic.Balanced; pilot.ObjectivesFirst = true; pilot.Begin(); }
            yield return Say("pilot", "The port's test pilot plays the mission to its end; the walks between fights run four times faster.", 4f);
            var enemies = Mw2MechCombat.All.Where(c => c != null && !c.IsPlayer && c.Side == 1).ToList();
            int destroyed = 0;
            bool floorSaid = false, betaSaid = false, allSaid = false;
            float end = Time.time + 480f, lastEvent = Time.time;
            while (director != null && director.MissionResult == Mw2MissionDirector.Result.Running && Time.time < end && !me.Destroyed)
            {
                int now = enemies.Count(c => c == null || c.Destroyed);
                if (now > destroyed)
                {
                    destroyed = now;
                    lastEvent = Time.time;
                    _caption = string.Format(T("kill", "Enemy destroyed: {0} of {1}."), destroyed, enemies.Count);
                }
                if (!floorSaid && floorE >= 0 && director.StateOf(0, floorE) == Mw2MissionDirector.State.Succeeded)
                {
                    floorSaid = true; lastEvent = Time.time;
                    _caption = T("floor-done", "The 3rd floor is down: the target is done, Nav Beta opens, the helicopter turns on us; the radio in 5 seconds.");
                    if (cockpit != null) cockpit.ObjectivesShown = true;
                    StartCoroutine(HideObjectives(cockpit, 6f));
                }
                if (!allSaid && allE >= 0 && director.StateOf(0, allE) == Mw2MissionDirector.State.Succeeded)
                {
                    allSaid = true; lastEvent = Time.time;
                    _caption = T("all-done", "Every rebel group is destroyed: the second bonus is complete.");
                }
                if (!betaSaid && floorSaid && betaE >= 0 && director.StateOf(0, betaE) == Mw2MissionDirector.State.Active && Time.time - lastEvent > 8f)
                {
                    betaSaid = true;
                    _caption = T("to-beta", "Now to Nav Beta, the way out.");
                }
                // Fast through the walks: no enemy within 450 m and nothing happened for 4 s.
                bool quiet = Time.time - lastEvent > 4f && !enemies.Any(c => c != null && !c.Destroyed &&
                    (c.transform.position - me.transform.position).sqrMagnitude < 450f * 450f);
                _frameStep = quiet ? 4 : 1;
                _fast = quiet;
                yield return null;
            }
            _frameStep = 1;
            _fast = false;
            Debug.Log($"MW2 demo: played {Time.time - (end - 480f):0} s, result {director?.MissionResult}, enemies destroyed {destroyed}/{enemies.Count}, player {(me.Destroyed ? "destroyed" : "alive")}");
            if (director != null && director.MissionResult == Mw2MissionDirector.Result.Running && !me.Destroyed)
            {
                // Not finished in time: the rest as a cut, the floor and Nav Beta by moving the mech.
                var floor = FindObjectsByType<Mw2Destructible>(FindObjectsSortMode.None)
                    .FirstOrDefault(d => floorE >= 0 && string.Equals(d.File, team0.Orders[floorE].Target, StringComparison.OrdinalIgnoreCase));
                if (floor != null && !floor.Destroyed) floor.ApplyDamage(1e6f, me);
                yield return Wait(2f);
                if (pilot != null) pilot.StopPilot();
                var exit = new Vector3(100f, 0f, -1250f);
                if (me.TryGetComponent<Mw2MechController>(out var legs))
                {
                    float k = PolyModel.UnitsToMeters;
                    legs.NetSetPose(Mathf.RoundToInt(exit.x / k), Mathf.RoundToInt(Mw2Ground.Height(exit) / k), Mathf.RoundToInt(exit.z / k), 180f);
                }
                yield return Wait(2f);
            }
            if (director != null && director.MissionResult == Mw2MissionDirector.Result.Success)
            {
                _caption = T("win", "At Nav Beta: Mission successful.");
                if (cockpit != null) cockpit.ObjectivesShown = true;
                yield return Wait(5f);
                if (cockpit != null) cockpit.ObjectivesShown = false;
            }
            else yield return Say("lost", "The mission is over.", 3f);
        }

        IEnumerator HideObjectives(Mw2Cockpit cockpit, float after)
        {
            yield return Wait(after);
            if (cockpit != null) cockpit.ObjectivesShown = false;
        }

        // ---- the overlay ----

        void Update()
        {
            if (_pointerEnd > 0)
            {
                float u = Mathf.Clamp01((Time.time - _pointerStart) / Mathf.Max(0.01f, _pointerEnd - _pointerStart));
                u = u * u * (3f - 2f * u);
                _pointer = Vector2.Lerp(_pointerFrom, _pointerTo, u);
            }
            if (_pressed && Time.time > _pressUntil) _pressed = false;
        }

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            GUI.depth = -3000;
            float k = Screen.height / 900f;
            if (_captionStyle == null)
            {
                var font = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial" }, 24);
                _captionStyle = new GUIStyle(GUI.skin.label) { font = font, fontSize = Mathf.RoundToInt(20 * k), wordWrap = true, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.white } };
                _titleStyle = new GUIStyle(_captionStyle) { fontSize = Mathf.RoundToInt(15 * k), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft, normal = { textColor = new Color32(244, 180, 78, 255) } };
                _arrow = Arrow();
            }
            if (!string.IsNullOrEmpty(_caption))
            {
                // While the editor is up, inside the map area (its left panel is drawn over anything to its left).
                bool editing = _editor != null && _editor.Editing && FindAnyObjectByType<ScenarioRun>() == null;
                float left = editing ? Mathf.Max(260f, Screen.width * 0.22f) + 20 * k : 40 * k;
                float w = Mathf.Min(Screen.width - left - 40 * k, 1000 * k), h = 76 * k;
                var r = new Rect(left + (Screen.width - left - 40 * k - w) / 2f, Screen.height - h - 60 * k, w, h);
                var old = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, 0.72f);
                GUI.DrawTexture(r, Texture2D.whiteTexture);
                GUI.color = new Color32(244, 180, 78, 255);
                GUI.DrawTexture(new Rect(r.x, r.y, 4 * k, r.height), Texture2D.whiteTexture);
                GUI.color = old;
                if (!string.IsNullOrEmpty(_title)) GUI.Label(new Rect(r.x + 16 * k, r.y - 26 * k, w, 24 * k), _title, _titleStyle);
                GUI.Label(new Rect(r.x + 16 * k, r.y, r.width - 32 * k, r.height), _caption, _captionStyle);
            }
            if (_fast)
            {
                var badge = new Rect(Screen.width - 110 * k, 24 * k, 80 * k, 36 * k);
                var old = GUI.color;
                GUI.color = new Color(0f, 0f, 0f, 0.6f);
                GUI.DrawTexture(badge, Texture2D.whiteTexture);
                GUI.color = old;
                GUI.Label(badge, "x4", new GUIStyle(_titleStyle) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(22 * k) });
            }
            if (_pointerShown && _arrow != null)
            {
                float size = 26 * k * (_pressed ? 0.85f : 1f);
                if (_pressed)
                {
                    var old = GUI.color;
                    GUI.color = new Color(1f, 0.72f, 0.3f, 0.5f);
                    GUI.DrawTexture(new Rect(_pointer.x - 14 * k, _pointer.y - 14 * k, 28 * k, 28 * k), Texture2D.whiteTexture);
                    GUI.color = old;
                }
                GUI.DrawTexture(new Rect(_pointer.x, _pointer.y, size, size * 1.4f), _arrow);
            }
        }

        /// <summary>A small white arrow with a dark edge, its tip at the top left.</summary>
        static Texture2D Arrow()
        {
            int w = 20, h = 28;
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            var clear = new Color(0, 0, 0, 0);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    // Texture rows go up; the tip is at the top left of the picture.
                    int row = h - 1 - y;
                    bool inside = x <= row * 0.62f && row <= 22 || (row > 18 && row < 27 && x > 4 && x < 9 + (row - 18) * 0.3f);
                    bool edge = inside && (x == 0 || x >= row * 0.62f - 1.2f || row == 22 && x < 14);
                    t.SetPixel(x, y, inside ? (edge ? new Color(0.05f, 0.05f, 0.05f, 1f) : Color.white) : clear);
                }
            t.Apply();
            return t;
        }

        // ---- frames into ffmpeg ----

        void BeginRecording()
        {
            _width = Screen.width & ~1;
            _height = Screen.height & ~1;
            _frame = new Texture2D(_width, _height, TextureFormat.RGB24, false);
            Directory.CreateDirectory(Path.GetDirectoryName(_out));
            var info = new ProcessStartInfo(_ffmpeg,
                $"-y -loglevel error -f rawvideo -pix_fmt rgb24 -s {_width}x{_height} -r {Fps} -i - -vf vflip,scale=1920:1080:flags=lanczos " +
                $"-c:v libx264 -preset medium -crf 20 -pix_fmt yuv420p \"{_out}\"")
            { UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true };
            _process = Process.Start(info);
            _pipe = _process.StandardInput.BaseStream;
            Time.captureFramerate = Fps;
            _recording = true;
            StartCoroutine(Grab());
            Debug.Log($"MW2 demo: recording {_width}x{_height} at {Fps} fps into {_out}");
        }

        IEnumerator Grab()
        {
            var end = new WaitForEndOfFrame();
            while (_recording)
            {
                yield return end;
                if (!_recording) break;
                if (_frameStep > 1 && Time.frameCount % _frameStep != 0) continue;
                _frame.ReadPixels(new Rect(0, 0, _width, _height), 0, 0, false);
                var bytes = _frame.GetRawTextureData<byte>();
                _pipe.Write(bytes.ToArray(), 0, bytes.Length);
                _written++;
            }
        }

        void Stop()
        {
            if (!_recording) return;
            _recording = false;
            Time.captureFramerate = 0;
            try { _pipe.Flush(); _pipe.Close(); _process.WaitForExit(); } catch (Exception e) { Debug.LogWarning("MW2 demo: " + e.Message); }
            Debug.Log($"MW2 demo: {_written} frames written to {_out}");
        }

        void OnApplicationQuit() => Stop();
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MW2.Formats;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// Where user scenarios live: the editor's own copies (Scenarios/Editor, opened again for editing) and the exported
    /// scenarios that the game plays without the editor (Scenarios/*.mw2scenario), both in the user-data folder.
    /// Port addition with no counterpart in the original program.
    /// </summary>
    public static class ScenarioStore
    {
        public const string Extension = ".mw2scenario";
        public static string Folder => Path.Combine(Application.persistentDataPath, "Scenarios");
        public static string EditorFolder => Path.Combine(Folder, "Editor");

        /// <summary>A file name for a scenario name: letters, digits, space, '-' and '_' kept.</summary>
        public static string FileName(string name)
        {
            var chars = (name ?? "").Trim().Select(c => char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_' ? c : '_').ToArray();
            string s = new string(chars).Trim();
            return s.Length == 0 ? "scenario" : s;
        }

        public static string EditorPath(string name) => Path.Combine(EditorFolder, FileName(name) + ".json");
        public static string ExportPath(string name) => Path.Combine(Folder, FileName(name) + Extension);

        public static List<string> List(string folder, string pattern)
        {
            try { return Directory.Exists(folder) ? Directory.GetFiles(folder, pattern).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList() : new List<string>(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return new List<string>(); }
        }

        public static List<string> Drafts() => List(EditorFolder, "*.json");
        public static List<string> Exported() => List(Folder, "*" + Extension);

        /// <summary>Reads a scenario file; the error in words when it cannot.</summary>
        public static Scenario Read(string path, out string error)
        {
            error = null;
            try { return Scenario.Parse(File.ReadAllText(path)); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is MiniJson.Error)
            {
                error = $"{Path.GetFileName(path)}: {e.Message}";
                return null;
            }
        }

        public static string Write(string path, Scenario s)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, s.Write());
                return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return e.Message; }
        }

        /// <summary>Deletes a scenario file; the error in words when it cannot.</summary>
        public static string Delete(string path)
        {
            try
            {
                File.Delete(path);
                return null;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return e.Message; }
        }
    }

    /// <summary>
    /// Plays a user scenario through the normal mission builder and simulation: the map's mission is loaded, its units,
    /// nav points and orders are replaced by the scenario's (ScenarioCompiler, through Mw2MissionBuilder.MissionOverride),
    /// every unit is then put on its exact place and floor (World_GroundHeight 0x100186b1 from the height the author
    /// placed it at), and this component checks the triggers each frame. Leaving the mission from the cockpit (or its
    /// end after a trigger decided it) calls the given return: the editor for a preview, the shell for an exported scenario.
    /// The scenario played is a copy, so nothing of the battle reaches the scenario being edited.
    /// Command line: --scenario FILE plays an exported scenario as soon as the game files are open.
    /// Port addition with no counterpart in the original program.
    /// </summary>
    public sealed class ScenarioRun : MonoBehaviour
    {
        public static bool Running { get; private set; }
        /// <summary>The last scenario started and how it ended (for the checks and the editor's status line).</summary>
        public static string LastOutcome = "";

        static ScenarioMaps _maps;
        static string _mapsFolder;

        Scenario _scenario;
        ScenarioCompiler.Result _compiled;
        Mw2Shell _shell;
        Action _back;
        Mw2MissionDirector _director;
        bool[] _was, _fired;
        float[] _due;
        readonly List<string> _log = new List<string>();

        public Scenario Scenario => _scenario;
        public IReadOnlyList<string> Log => _log;

        /// <summary>The maps of the game and of the active mods (read again when the game folder or the mods change).</summary>
        public static ScenarioMaps Maps(Mw2Shell shell)
        {
            var mods = Mw2Mods.Catalog.Active.Select(m => (m.Id, m.Folder)).ToList();
            string key = shell.GameFolder + "|" + string.Join(";", mods.Select(m => m.Id + "=" + m.Folder));
            if (_maps == null || _mapsFolder != key)
            {
                _maps = ScenarioMaps.Load(shell.Prj, shell.GameFolder, mods);
                _mapsFolder = key;
            }
            return _maps;
        }

        /// <summary>The checks of Scenario.Check with this copy of the game's maps and mechs.</summary>
        public static List<ScenarioProblem> Check(Mw2Shell shell, Scenario s)
        {
            var list = s.Check(Maps(shell).Problem, (model, mek) =>
                shell.Prj != null && shell.Prj.TryFind("BWD", NetMechTable.Model8(model ?? ""), out _) && shell.Prj.TryFind("MEK", mek ?? "", out _));
            // The player drives a mech of the mech table (the cockpit, the HUD and the controls are a mech's).
            var player = s.PlayerUnit;
            if (player != null && shell.Prj != null && new NetMechTable(shell.Prj).Find(player.Model) < 0)
                list.Add(new ScenarioProblem(player.Id, $"\"{player.Name}\" is the player but not a mech: choose a mech for the player."));
            return list;
        }

        /// <summary>
        /// Builds and starts the scenario. <paramref name="failed"/> gets the problems when it cannot start (the shell or
        /// editor stays as it was); <paramref name="back"/> runs after the mission was left.
        /// </summary>
        public static IEnumerator Launch(Mw2Shell shell, Scenario scenario, Action<List<ScenarioProblem>> failed, Action back)
        {
            if (Running) yield break;
            Running = true;
            var problems = Check(shell, scenario);
            if (problems.Count > 0)
            {
                Running = false;
                failed?.Invoke(problems);
                yield break;
            }
            var copy = scenario.Clone();
            yield return null;
            yield return null;
            GameObject root = null;
            ScenarioCompiler.Result compiled = null;
            string error = null;
            var player = copy.PlayerUnit;
            var map = Maps(shell).Find(copy.Map);
            try
            {
                Mw2MechCombat.NetGame = false;
                Mw2MissionDirector.PlayerTeam = 0;
                Mw2MissionBuilder.MissionOverride = m => compiled = ScenarioCompiler.Apply(m, copy);
                using (Maps(shell).Open(copy.Map, shell.Prj))
                    root = Mw2MissionBuilder.Build(shell.Prj, shell.GameFolder, map.Prefix, NetMechTable.Model8(player.Model).ToLowerInvariant(), 1, player.Mek);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                error = e.Message;
            }
            finally
            {
                Mw2MissionBuilder.MissionOverride = null;
            }
            Mw2MissionDirector director = null;
            if (error == null && (root == null || !root.TryGetComponent(out director) || director.Player == null))
                error = "the mission did not build";
            if (error != null)
            {
                if (root != null) Destroy(root);
                if (director != null && director.Player != null) Destroy(director.Player.gameObject);
                Running = false;
                failed?.Invoke(new List<ScenarioProblem> { new ScenarioProblem(null, "The scenario could not start: " + error) });
                yield break;
            }
            // Without required objectives only the triggers (and the time limit) end the scenario.
            var mine = director.Teams.Find(t => t.Team == Mw2MissionDirector.PlayerTeam);
            director.ObjectivesDecide = mine != null && mine.Orders.Any(o => o.Mandatory);
            var run = root.AddComponent<ScenarioRun>();
            run._scenario = copy;
            run._compiled = compiled;
            run._shell = shell;
            run._back = back;
            run._director = director;
            run._was = new bool[copy.Triggers.Count];
            run._fired = new bool[copy.Triggers.Count];
            run._due = Enumerable.Repeat(-1f, copy.Triggers.Count).ToArray();
            run.PlaceUnits();
            LastOutcome = $"running {copy.Name}";
            Debug.Log($"MW2 scenario: \"{copy.Name}\" on {map.Prefix}: {compiled.Units.Count} units in {compiled.TeamOf.Count} groups, " +
                      $"{copy.Triggers.Count} triggers, player {player.Model}/{player.Mek}");
            Mw2Cockpit.MissionLeft = run.Leave;
            shell.enabled = false;
        }

        /// <summary>
        /// Every unit on the author's place: the builder put the team leaders at their start points and the members in
        /// their formation slots, on the leader's height. Each unit is now set on the floor nearest the height the author
        /// placed it at (World_GroundHeight 0x100186b1: the walkable surface within 10 m of it, else the one below), so a
        /// mech placed in a hangar stands on the hangar floor and not on its roof.
        /// </summary>
        void PlaceUnits()
        {
            Physics.SyncTransforms();
            var units = Mw2MechCombat.All.Where(c => c != null).ToList();
            foreach (var placed in _compiled.Units)
            {
                var u = placed.Unit;
                var combat = u.Player
                    ? (_director.Player != null ? _director.Player.GetComponent<Mw2MechCombat>() : null)
                    : units.FirstOrDefault(c => !c.IsPlayer && c.GamepieceIndex == placed.Spawn);
                if (combat == null) { _log.Add($"{u.Name}: not built"); continue; }
                float y = Mw2Ground.Height(new Vector3(u.X, u.Y, u.Z));
                if (combat.TryGetComponent<Mw2MechController>(out var controller))
                {
                    float k = PolyModel.UnitsToMeters;
                    controller.NetSetPose(Mathf.RoundToInt(u.X / k), Mathf.RoundToInt(y / k), Mathf.RoundToInt(u.Z / k), u.Heading);
                }
                else
                {
                    combat.transform.position = new Vector3(u.X, y, u.Z);
                    combat.transform.rotation = Quaternion.Euler(0f, u.Heading, 0f);
                }
                _log.Add($"{u.Name}: ({u.X:0.0}, {y:0.00}, {u.Z:0.0}) heading {u.Heading:0}");
            }
            Debug.Log("MW2 scenario: placed " + string.Join("; ", _log));
        }

        /// <summary>The units built for a group (its team's GPS file), alive or not.</summary>
        IEnumerable<Mw2MechCombat> GroupUnits(string group)
        {
            if (!_compiled.GpsFile.TryGetValue(group, out var file)) return Enumerable.Empty<Mw2MechCombat>();
            return Mw2MechCombat.All.Where(c => c != null && string.Equals(c.SourceFile, file, StringComparison.OrdinalIgnoreCase));
        }

        bool Holds(ScenarioTrigger t)
        {
            var player = _director != null && _director.Player != null ? _director.Player.GetComponent<Mw2MechCombat>() : null;
            switch (t.Condition)
            {
                case ScenarioTrigger.PlayerInZone:
                    if (player == null || player.Destroyed) return false;
                    var p = player.transform.position;
                    float dx = p.x - t.X, dz = p.z - t.Z;
                    return dx * dx + dz * dz <= t.Radius * t.Radius;
                case ScenarioTrigger.GroupDestroyed:
                    var units = GroupUnits(t.Group).ToList();
                    return units.Count > 0 && units.All(u => u.Destroyed);
                case ScenarioTrigger.ObjectiveDone:
                case ScenarioTrigger.ObjectiveFailed:
                {
                    if (!_compiled.ObjectiveEntry.TryGetValue(t.Objective ?? "", out int entry)) return false;
                    var state = _director.StateOf(Mw2MissionDirector.PlayerTeam, entry);
                    return t.Condition == ScenarioTrigger.ObjectiveDone ? state == Mw2MissionDirector.State.Succeeded
                        : state == Mw2MissionDirector.State.Failed || state == Mw2MissionDirector.State.FailedOther;
                }
                case ScenarioTrigger.TimePassed:
                    return _director.MissionTime >= t.Seconds;
                case ScenarioTrigger.AfterEvent:
                    return ScenarioEvent.Split(t.Event).Any(Happened);
            }
            return false;
        }

        /// <summary>One event of a trigger's list: a trigger fired, an objective's entry done / failed, a group gone.</summary>
        bool Happened(string ev)
        {
            if (!ScenarioEvent.Parse(ev, out string kind, out string id)) return false;
            switch (kind)
            {
                case ScenarioEvent.Trigger:
                    int k = _scenario.Triggers.FindIndex(x => x.Id == id);
                    return k >= 0 && _fired[k];
                case ScenarioEvent.Done:
                case ScenarioEvent.Failed:
                    if (!_compiled.ObjectiveEntry.TryGetValue(id, out int entry)) return false;
                    var state = _director.StateOf(Mw2MissionDirector.PlayerTeam, entry);
                    return kind == ScenarioEvent.Done ? state == Mw2MissionDirector.State.Succeeded
                        : state == Mw2MissionDirector.State.Failed || state == Mw2MissionDirector.State.FailedOther;
                case ScenarioEvent.Destroyed:
                    var units = GroupUnits(id).ToList();
                    return units.Count > 0 && units.All(u => u.Destroyed);
            }
            return false;
        }

        void Update()
        {
            if (_scenario == null || _director == null) return;
            for (int i = 0; i < _scenario.Triggers.Count; i++)
            {
                var t = _scenario.Triggers[i];
                bool now = Holds(t);
                // A trigger fires when its condition becomes true (after its delay, as a hold entry's time limit);
                // one marked Once never fires again.
                if (now && !_was[i] && !(t.Once && _fired[i]) && _due[i] < 0f) _due[i] = _director.MissionTime + Mathf.Max(0, t.Delay);
                if (_due[i] >= 0f && _director.MissionTime >= _due[i])
                {
                    _due[i] = -1f;
                    Fire(t, i);
                }
                _was[i] = now;
            }
        }

        void Fire(ScenarioTrigger t, int index)
        {
            _fired[index] = true;
            string text = string.IsNullOrEmpty(t.Message) ? null : Mw2Lang.Tr(t.Message);
            _log.Add($"trigger {t.Name}: {t.Action}");
            Debug.Log($"MW2 scenario: trigger \"{t.Name}\" ({t.Condition}) -> {t.Action} at {_director.MissionTime:0.0} s");
            // What waits for this trigger (objectives, a group's route or attack) goes on through the game's own conditions.
            _director.SignalEvent(ScenarioCompiler.EventTeam, index);
            // With a voice the message goes out as the missions' radio does (FUN_10010b21 0x10010b21: sound and text in
            // the radio queue); without one it is a cockpit message, as before.
            if (!string.IsNullOrWhiteSpace(t.Sound) && Mw2Audio.Instance != null) Mw2Audio.Instance.PlayVoice(t.Sound, text);
            else if (text != null && _director.Player != null && _director.Player.TryGetComponent<Mw2Cockpit>(out var cockpit))
                cockpit.ShowMessage(text, (int)(6f * MechMotion.TicksPerSecond));
            if (t.Action == ScenarioTrigger.Victory) _director.Finish(Mw2MissionDirector.Result.Success);
            else if (t.Action == ScenarioTrigger.Defeat) _director.Finish(Mw2MissionDirector.Result.Failure);
            UpdateOutcome();
        }

        /// <summary>The outcome as the director decided it (a trigger, the objectives or the time limit).</summary>
        void UpdateOutcome()
        {
            if (_director == null) return;
            switch (_director.MissionResult)
            {
                case Mw2MissionDirector.Result.Success: LastOutcome = "victory"; break;
                case Mw2MissionDirector.Result.Failure: LastOutcome = "defeat"; break;
                case Mw2MissionDirector.Result.TimeExceeded: LastOutcome = "time exceeded"; break;
            }
        }

        /// <summary>Mw2Cockpit.MissionLeft: the mission objects go and the return given at the launch runs.</summary>
        void Leave(bool fled)
        {
            Mw2Cockpit.MissionLeft = null;
            Running = false;
            if (_director != null && _director.MissionResult == Mw2MissionDirector.Result.Running) LastOutcome = "left";
            else UpdateOutcome();
            Debug.Log($"MW2 scenario: \"{_scenario?.Name}\" left ({LastOutcome})");
            if (fled)
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
                return;
            }
            if (_director != null && _director.Player != null) Destroy(_director.Player.gameObject);
            Destroy(gameObject);
            ClearEffects();
            Mw2MissionDirector.PlayerTeam = 0;
            Mw2ImageEnhancement.Enabled = false;
            Mw2Pause.ResetForMissionExit();
            var cam = Camera.main;
            if (cam != null)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
            }
            var back = _back;
            var shell = _shell;
            if (back != null) back();
            else ReturnToShell(shell);
        }

        /// <summary>
        /// The effects of the mods and the cosmetic marks live beside the mission (their own timers, the scene root), so a
        /// burning wreck or a scorch of the battle would stay on the editor's map: they go with the mission.
        /// </summary>
        static void ClearEffects()
        {
            foreach (var p in FindObjectsByType<Mw2ModPrefab>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Destroy(p.gameObject);
            foreach (var l in FindObjectsByType<Mw2ModLight>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Destroy(l.gameObject);
            foreach (var l in FindObjectsByType<Mw2ModLaser>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Destroy(l.gameObject);
            foreach (var ps in FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None))
                if (ps.transform.parent == null && ps.name.StartsWith("mod ", StringComparison.Ordinal)) Destroy(ps.gameObject);
            Mw2RemasterEffects.Clear();
        }

        /// <summary>Back to the shell screen the scenario list was opened over.</summary>
        public static void ReturnToShell(Mw2Shell shell)
        {
            if (shell == null) return;
            shell.enabled = true;
            shell.FlushKeys();
            shell.Anims.Clear();
            uint screen = shell.Career.Msg23C7 != 0 ? shell.Career.Msg23C7 : 0xc02b;
            shell.Post(screen, shell.Career.Msg23C3);
        }

        // ---- --scenario FILE ----

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, name);
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void FromCommandLine()
        {
            if (Arg("--scenario") == null) return;
            var go = new GameObject("MW2 scenario start") { hideFlags = HideFlags.HideInHierarchy };
            go.AddComponent<Starter>();
        }

        /// <summary>Waits for the shell to open the game files and reach the title, then plays the file.</summary>
        sealed class Starter : MonoBehaviour
        {
            IEnumerator Start()
            {
                float until = Time.realtimeSinceStartup + 120f;
                Mw2Shell shell = null;
                while (Time.realtimeSinceStartup < until && (shell == null || shell.Prj == null || shell.FolderError != null ||
                       shell.FlicRunning || shell.Career.Msg23C7 != 0xc02b))
                {
                    shell = FindAnyObjectByType<Mw2Shell>();
                    yield return null;
                }
                yield return new WaitForSecondsRealtime(1f);
                string path = Arg("--scenario");
                var s = ScenarioStore.Read(path, out string error);
                if (shell == null || shell.Prj == null) Debug.LogWarning("MW2 scenario: the game files did not open");
                else if (s == null) Debug.LogWarning("MW2 scenario: " + error);
                else shell.StartCoroutine(Launch(shell, s,
                    problems => Debug.LogWarning("MW2 scenario: cannot start: " + string.Join(" | ", problems)), null));
                Destroy(gameObject);
            }
        }
    }
}

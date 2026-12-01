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
    /// The end-to-end check of the scenario editor in a built Player: --scenario-editor-check FOLDER. With the Scenario
    /// Editor mod active it opens Mercenary -> Scenario Editor through the menu command, looks for a map whose hangar has a
    /// floor under its roof (named structures "Hanger" / "Mech Bay"), makes the example scenario (the player in the hangar,
    /// an enemy lance with a two-point route, victory when the lance is destroyed, a message zone), previews it, follows
    /// the lance along its route, destroys it, comes back to the editor, moves a route point, previews again and follows
    /// the new route, saves, opens the saved file again, exports, and plays the exported scenario through Play Scenario.
    /// Pictures and report.txt go to FOLDER; the Player quits at the end. The authoring itself is done on the editor's
    /// data (as the dialogs do), not by clicking. Port addition with no counterpart in the original program.
    /// </summary>
    public sealed class ScenarioEditorCheck : MonoBehaviour
    {
        static readonly string[] Candidates = { "TRA2", "IVA2", "WOL2", "MCC2", "REC1", "WOL4", "TRA1" };
        string _folder;
        readonly List<string> _report = new List<string>();
        int _failures;

        static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, name);
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void FromCommandLine()
        {
            string folder = Arg("--scenario-editor-check");
            if (folder == null) return;
            var go = new GameObject("MW2 scenario editor check");
            DontDestroyOnLoad(go);
            go.AddComponent<ScenarioEditorCheck>()._folder = folder;
        }

        void Say(string line)
        {
            _report.Add(line);
            Debug.Log("MW2 scenario check: " + line);
            try { File.WriteAllLines(Path.Combine(_folder, "report.txt"), _report); } catch (IOException) { }
        }

        void Expect(bool ok, string what)
        {
            if (!ok) _failures++;
            Say((ok ? "ok   " : "FAIL ") + what);
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(_folder, name + ".png"));
            yield return null;
            yield return null;
        }

        static IEnumerator Until(Func<bool> done, float seconds)
        {
            float until = Time.realtimeSinceStartup + seconds;
            while (!done() && Time.realtimeSinceStartup < until) yield return null;
        }

        IEnumerator Start()
        {
            Directory.CreateDirectory(_folder);
            // Like the other Player checks: without it a window that loses focus stops the game, the mission clock
            // (unscaled) jumps on return while the units (scaled, capped steps) hardly move, and the waits time out.
            Application.runInBackground = true;
            Mw2Shell shell = null;
            yield return Until(() =>
            {
                shell = FindAnyObjectByType<Mw2Shell>();
                return shell != null && shell.Prj != null && shell.FolderError == null && !shell.FlicRunning && shell.Career.Msg23C7 == 0xc02b;
            }, 60f);
            // The check needs only the shell's menu: a start on another screen (left by an earlier run) is reported, not waited on.
            if (shell != null && shell.Career != null && shell.Career.Msg23C7 != 0xc02b) Say($"shell screen 0x{shell.Career.Msg23C7:x} at the start (not the main screen 0xc02b)");
            yield return new WaitForSecondsRealtime(1f);
            if (shell == null || shell.Prj == null) { Say("FAIL the game files did not open"); Quit(); yield break; }
            IEnumerator run = null;
            try { run = Run(shell); }
            catch (Exception e) { Say("FAIL " + e); }
            if (run != null) yield return run;
            Say(_failures == 0 ? "ALL CHECKS PASSED" : $"{_failures} CHECKS FAILED");
            Quit();
        }

        void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit(_failures == 0 ? 0 : 1);
#endif
        }

        IEnumerator Run(Mw2Shell shell)
        {
            // 1. The mod puts the editor in the menu.
            var tool = Mw2ModTools.Tools.FirstOrDefault(t => t.Id == "scenario-editor");
            Expect(tool != null, "Scenario Editor mod active: tool in the menu " + (tool != null ? $"({tool.Mod}, {tool.File}, \"{tool.Text}\")" : "missing"));
            if (tool == null) yield break;
            var item = shell.Menu.Find(tool.Command);
            Expect(item != null && shell.Menu.Popups[0].Items.Contains(item), "menu item under Mercenary: " + item?.Text);
            Expect(shell.Menu.Find(ShellMenu.PlayScenario) != null, "Mercenary -> Play Scenario is in the menu");
            shell.MenuCommand(tool.Command);
            yield return null;
            var editor = ScenarioEditor.Instance;
            Expect(editor != null, "Mercenary -> Scenario Editor opens the editor");
            if (editor == null) yield break;
            yield return Shot("01_start_page");

            // 2. A map with a hangar floor under a roof.
            var maps = ScenarioRun.Maps(shell);
            Say($"maps: {maps.Maps.Count} ({string.Join(" ", maps.Maps.Select(m => m.Prefix))})");
            ScenarioMaps.Map chosen = null;
            Vector3 hangar = default;
            float hangarFloor = 0f;
            List<float> floors = null;
            string hangarName = null;
            foreach (string prefix in Candidates)
            {
                var map = maps.Find(prefix);
                if (map == null) continue;
                editor.CheckNew(map);
                yield return Until(() => editor.Editing, 120f);
                if (!editor.Editing) { Say($"{prefix}: the map did not build"); continue; }
                var halls = FindObjectsByType<Mw2Destructible>(FindObjectsSortMode.None)
                    .Where(d => d.DisplayName != null && (d.DisplayName.IndexOf("hang", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                          d.DisplayName.IndexOf("mech bay", StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                foreach (var d in halls)
                {
                    var r = d.GetComponentsInChildren<Renderer>().Where(x => x.enabled).ToList();
                    if (r.Count == 0) continue;
                    var b = r[0].bounds;
                    foreach (var x in r) b.Encapsulate(x.bounds);
                    var f = ScenarioEditor.CheckFloors(b.center.x, b.center.z);
                    Say($"{prefix}: \"{d.DisplayName}\" centre ({b.center.x:0}, {b.center.z:0}) size ({b.size.x:0} x {b.size.y:0} x {b.size.z:0}) floors {string.Join(", ", f.Select(y => y.ToString("0.00")))}");
                    if (f.Count >= 2 && chosen == null)
                    {
                        chosen = map; hangar = b.center; floors = f; hangarFloor = f[0]; hangarName = d.DisplayName;
                    }
                }
                if (chosen != null) break;
            }
            Expect(chosen != null, chosen != null
                ? $"map {chosen.Prefix}: \"{hangarName}\" has a floor at {hangarFloor:0.00} m under its roof at {floors.Last():0.00} m"
                : "no candidate map has a hangar with a floor under the roof");
            if (chosen == null) yield break;

            // 3. The example scenario, made on the editor's data as its dialogs do.
            var s = ScenarioEditor.Current;
            s.Name = "Hangar breakout";
            s.Description = "The player starts in the hangar; an enemy lance patrols outside.";
            var playerGroup = s.Groups[0];
            var mechs = new NetMechTable(shell.Prj);
            var commando = mechs.Items[Math.Max(0, mechs.Find("commando"))];
            ScenarioUnit Mech(NetMechTable.Chassis c, string group, float x, float z, float heading, bool player, string name)
            {
                var u = new ScenarioUnit
                {
                    Id = s.NewId("u"), Name = name, Model = c.Model, Mek = NetMechTable.Mek(c.Code, c.Variants[0]), Group = group,
                    X = x, Z = z, Heading = heading, Player = player
                };
                u.Y = player ? hangarFloor : ScenarioEditor.CheckFloor(x, z);
                s.Units.Add(u);
                return u;
            }
            var me = Mech(commando, playerGroup.Id, hangar.x, hangar.z, 0f, true, "Player");
            // A wingman in the player's group, beside the player in the hangar.
            Mech(commando, playerGroup.Id, hangar.x + 18f, hangar.z - 10f, 0f, false, "Wingman");
            ScenarioEditor.Current.Unit(ScenarioEditor.Current.Units.Last().Id).Y = hangarFloor;
            var enemy = new ScenarioGroup { Id = s.NewId("g"), Name = "Enemy lance", Side = ScenarioGroup.Enemy };
            s.Groups.Add(enemy);
            // The lance starts 600 m east of the hangar and walks north, away from the player and the wingman: beyond the
            // pilots' detection range (GPS parameter 3, 250 m when zero), so nobody turns to fight while the route is checked.
            float ex = hangar.x + 600f, ez = hangar.z;
            var e1 = Mech(commando, enemy.Id, ex, ez, 0f, false, "Raider 1");
            var e2 = Mech(commando, enemy.Id, ex + 20f, ez - 15f, 0f, false, "Raider 2");
            var w1 = new ScenarioWaypoint { X = ex, Z = ez + 220f };
            w1.Y = ScenarioEditor.CheckFloor(w1.X, w1.Z);
            var w2 = new ScenarioWaypoint { X = ex + 160f, Z = ez + 260f };
            w2.Y = ScenarioEditor.CheckFloor(w2.X, w2.Z);
            enemy.Route.Add(w1);
            enemy.Route.Add(w2);
            s.Triggers.Add(new ScenarioTrigger
            {
                Id = s.NewId("t"), Name = "Lance destroyed", Condition = ScenarioTrigger.GroupDestroyed, Group = enemy.Id,
                Action = ScenarioTrigger.Victory, Message = "The enemy lance is destroyed!", X = ex, Z = ez
            });
            s.Triggers.Add(new ScenarioTrigger
            {
                Id = s.NewId("t"), Name = "Hangar door", Condition = ScenarioTrigger.PlayerInZone, Radius = 40f,
                X = hangar.x, Z = hangar.z, Action = ScenarioTrigger.ShowMessage, Message = "Leave the hangar and find the lance."
            });
            s.Objectives.Add(new ScenarioObjective
            {
                Id = s.NewId("o"), Text = "Destroy the enemy lance", Type = ScenarioObjective.DestroyGroup, Group = enemy.Id,
                X = ex - 30f, Z = ez + 30f, Required = true
            });
            s.Objectives.Add(new ScenarioObjective
            {
                Id = s.NewId("o"), Text = "Scout the airfield", Type = ScenarioObjective.ReachZone, X = hangar.x + 150f, Z = hangar.z + 300f,
                Radius = 60f, Required = false
            });
            s.TimeLimit = 1200;
            editor.CheckChanged();
            // The dialogs as the author sees them: the heading dial of the player's mech and an objective.
            me.Heading = 135f;
            editor.CheckView(new Vector3(hangar.x + 150f, 0f, hangar.z + 120f), 260f);
            editor.CheckUnitDialog(me.Id);
            yield return null;
            yield return Shot("02a_unit_heading_dial");
            editor.CheckCloseDialog();
            editor.CheckObjectiveDialog(s.Objectives[0].Id);
            yield return null;
            yield return Shot("02b_objective_dialog");
            editor.CheckCloseDialog();
            me.Heading = 0f;
            editor.CheckMode(ScenarioEditor.Mode.Objectives);
            yield return null;
            yield return Shot("02c_objectives_mode");
            editor.CheckSelectGroup(enemy.Id);
            editor.CheckView(new Vector3(hangar.x + 300f, 0f, hangar.z + 120f), 380f);
            yield return null;
            Expect(ScenarioRun.Check(shell, s).Count == 0, "the example scenario has no problems: " + string.Join(" | ", ScenarioRun.Check(shell, s)));
            yield return Shot("02_editor_scenario");
            string before = s.Write();
            var viewCenter = editor.ViewCenter;
            float viewSize = editor.ViewSize;

            // 4. Preview: the player on the hangar floor, the lance on its route.
            yield return Preview(editor, me, hangarFloor, floors, w1, "first");

            // 5. Back in the editor: same view, selection, and no trace of the battle.
            Expect(editor.Editing, "after the preview the editor is back");
            Expect(ScenarioEditor.Current == s, "the same scenario object is edited");
            Expect(s.Write() == before, "the preview changed nothing in the scenario (units, routes, triggers)");
            Expect((editor.ViewCenter - viewCenter).sqrMagnitude < 0.01f && Mathf.Abs(editor.ViewSize - viewSize) < 0.01f, "the view is the same as before");
            Expect(editor.SelectedGroup == enemy.Id, "the selection is the same (the enemy lance)");

            // 6. Move point 1 to the west of the lance and preview again.
            editor.CheckChanged();   // the history remembers the scenario as it is now
            w1.X = ex - 150f;
            w1.Z = ez + 120f;
            w1.Y = ScenarioEditor.CheckFloor(w1.X, w1.Z, w1.Y);
            // From here on without objectives: only the triggers may end the mission (a table without 'M' entries
            // would be won at once by Mission_CheckObjectives).
            s.Objectives.Clear();
            editor.CheckChanged();
            yield return null;
            yield return Shot("05_editor_moved_point");
            // Undo brings back the point and the objectives, redo the change again.
            string moved = s.Write();
            editor.CheckUndo(false);
            Expect(ScenarioEditor.Current.Write() == before, "Ctrl+Z: the point and the objectives are back as before the change");
            editor.CheckUndo(true);
            Expect(ScenarioEditor.Current.Write() == moved, "Ctrl+Y: the change is made again");
            s = ScenarioEditor.Current;
            w1 = s.Group(enemy.Id).Route[0];
            yield return Preview(editor, me, hangarFloor, floors, w1, "second");
            Expect(editor.Editing, "after the second preview the editor is back");

            // 6b. A box around the lance, copy, paste beside, turn by the heading handle; then all of it undone.
            string beforeCopy = s.Write();
            editor.CheckMode(ScenarioEditor.Mode.Units);
            var raiders = s.Members(enemy.Id).ToList();
            float minX = raiders.Min(u => u.X) - 25f, maxX = raiders.Max(u => u.X) + 25f;
            float minZ = raiders.Min(u => u.Z) - 25f, maxZ = raiders.Max(u => u.Z) + 25f;
            editor.CheckView(new Vector3((minX + maxX) * 0.5f, 0f, (minZ + maxZ) * 0.5f - 100f), 380f);
            yield return null;
            editor.CheckBox(new Vector3(minX, 0f, minZ), new Vector3(maxX, 0f, maxZ));
            var boxed = editor.CheckSelected;
            Expect(boxed.Count == raiders.Count && raiders.All(u => boxed.Contains(u.Id)), $"a box around the lance selects its {raiders.Count} mechs ({boxed.Count})");
            editor.CheckCopy();
            float avgZ = raiders.Average(u => u.Z), avgX = raiders.Average(u => u.X);
            var pasted = editor.CheckPaste(new Vector3(avgX, 0f, avgZ - 200f));
            var copyGroup = pasted.Count > 0 ? s.Group(pasted[0].Group) : null;
            var lanceRoute = s.Group(enemy.Id).Route;
            Expect(pasted.Count == raiders.Count && copyGroup != null && copyGroup.Id != enemy.Id && pasted.All(u => u.Group == copyGroup.Id) &&
                   copyGroup.Side == ScenarioGroup.Enemy && !pasted.Any(u => u.Player),
                   $"the whole lance pastes as a new enemy group \"{copyGroup?.Name}\" ({pasted.Count} mechs)");
            Expect(copyGroup != null && copyGroup.Route.Count == lanceRoute.Count &&
                   copyGroup.Route.Select((w, i) => Mathf.Abs(w.Z - (lanceRoute[i].Z - 200f)) < 0.01f && Mathf.Abs(w.X - lanceRoute[i].X) < 0.01f).All(ok => ok),
                   "its route moves along with it (200 m south)");
            Expect(s.Units.Select(u => u.Name).Distinct().Count() == s.Units.Count, "the pasted mechs get names of their own: " + string.Join(", ", pasted.Select(u => u.Name)));
            var headings = pasted.Select(u => u.Heading).ToList();
            editor.CheckTurn(90f);
            Expect(pasted.Count == 2 && Mathf.Abs(pasted[0].Heading - 90f) < 0.01f &&
                   Mathf.Abs(Mathf.DeltaAngle(headings[1], pasted[1].Heading) - Mathf.DeltaAngle(headings[0], pasted[0].Heading)) < 0.01f,
                   $"the heading handle turns the chosen mech to 90 and the other by the same angle ({pasted[0].Heading:0}, {pasted[1].Heading:0})");
            yield return Shot("05b_editor_copy_turn");
            editor.CheckUndo(false);
            editor.CheckUndo(false);
            s = ScenarioEditor.Current;
            Expect(s.Write() == beforeCopy, "two Ctrl+Z take back the turn and the paste");

            // 6c. ROUTES: a double click on the leader's segment inserts point 1 there; a right click deletes it.
            editor.CheckMode(ScenarioEditor.Mode.Routes);
            editor.CheckSelectGroup(enemy.Id);
            var lead = s.Members(enemy.Id).First();
            var firstPoint = s.Group(enemy.Id).Route[0];
            var mid = new Vector3((lead.X + firstPoint.X) * 0.5f, 0f, (lead.Z + firstPoint.Z) * 0.5f);
            yield return null;
            int insertAt = editor.CheckInsertIndex(enemy.Id, mid);
            editor.CheckInsertPoint(enemy.Id, mid);
            var route = s.Group(enemy.Id).Route;
            Expect(insertAt == 0 && route.Count == 3 && Mathf.Abs(route[0].X - mid.x) < 0.01f && route[1] == firstPoint,
                   $"a double click on the leader's segment inserts the new point 1 (index {insertAt}, {route.Count} points)");
            yield return Shot("05c_editor_inserted_point");
            Expect(editor.CheckRightClick(mid) && route.Count == 2 && route[0] == firstPoint, "a right click on it deletes it again");

            // 6d. Formations around Raider 1 (heading kept, Raider 2 at the spacing).
            editor.CheckMode(ScenarioEditor.Mode.Units);
            var two = s.Members(enemy.Id).ToList();
            editor.CheckSelect(two.Select(u => u.Id));
            var leadAt = new Vector2(two[0].X, two[0].Z);
            editor.CheckFormation(ScenarioEditor.Formation.Line, 40f);
            float h = two[0].Heading * Mathf.Deg2Rad;
            var side = new Vector2(Mathf.Cos(h), -Mathf.Sin(h));
            var offset = new Vector2(two[1].X, two[1].Z) - leadAt;
            Expect(new Vector2(two[0].X, two[0].Z) == leadAt && Mathf.Abs(offset.magnitude - 40f) < 0.05f && Mathf.Abs(Mathf.Abs(Vector2.Dot(offset, side)) - 40f) < 0.05f &&
                   Mathf.Abs(two[1].Heading - two[0].Heading) < 0.01f, $"LINE: Raider 2 40 m beside Raider 1, same heading ({offset.magnitude:0.0} m)");
            editor.CheckFormation(ScenarioEditor.Formation.Column, 40f);
            var fwd = new Vector2(Mathf.Sin(h), Mathf.Cos(h));
            offset = new Vector2(two[1].X, two[1].Z) - leadAt;
            Expect(Mathf.Abs(Vector2.Dot(offset, fwd) + 40f) < 0.05f && Mathf.Abs(Vector2.Dot(offset, side)) < 0.05f, "COLUMN: Raider 2 40 m behind Raider 1");
            editor.CheckFormation(ScenarioEditor.Formation.Wedge, 40f);
            offset = new Vector2(two[1].X, two[1].Z) - leadAt;
            Expect(Mathf.Abs(Vector2.Dot(offset, fwd) + 40f) < 0.05f && Mathf.Abs(Mathf.Abs(Vector2.Dot(offset, side)) - 40f) < 0.05f, "WEDGE: Raider 2 40 m back and 40 m aside");
            yield return Shot("05d_editor_formation");
            for (int k = 0; k < 5; k++) editor.CheckUndo(false);
            s = ScenarioEditor.Current;
            Expect(s.Write() == beforeCopy, "five Ctrl+Z take back the formations and the point edits");
            w1 = s.Group(enemy.Id).Route[0];

            // 7. Save, open again, export.
            Expect(editor.CheckSave(), "SAVE: " + editor.StatusLine);
            string saved = ScenarioStore.EditorPath(s.Name);
            Expect(File.Exists(saved), "the saved file exists: " + saved);
            string text = s.Write();
            editor.CheckOpen(saved);
            yield return Until(() => editor.Editing && ScenarioEditor.Current != s, 120f);
            var reopened = ScenarioEditor.Current;
            Expect(reopened != null && reopened != s && reopened.Write() == text, "the saved scenario opens again with the same contents");
            yield return Shot("07_editor_reopened");
            editor.CheckExport();
            string exported = ScenarioStore.ExportPath(reopened.Name);
            Expect(File.Exists(exported), "EXPORT: " + editor.StatusLine);
            string spare = ScenarioStore.EditorPath(reopened.Name + " spare");
            Expect(ScenarioStore.Write(spare, reopened) == null && ScenarioStore.Drafts().Contains(spare)
                && ScenarioStore.Delete(spare) == null && !File.Exists(spare) && !ScenarioStore.Drafts().Contains(spare),
                "DELETE removes a saved scenario from the list");
            editor.CheckExit();
            yield return Until(() => ScenarioEditor.Instance == null && shell.enabled, 10f);
            Expect(ScenarioEditor.Instance == null && shell.enabled, "EXIT returns to the shell");
            yield return new WaitForSecondsRealtime(1.5f);

            // 8. The exported scenario through Mercenary -> Play Scenario, without the editor.
            shell.MenuCommand(ShellMenu.PlayScenario);
            yield return null;
            Expect(ScenarioListScreen.IsOpen, "Mercenary -> Play Scenario opens the list");
            yield return Shot("08_play_scenario_list");
            var played = ScenarioStore.Read(exported, out string error);
            Expect(played != null, "the exported file reads: " + (error ?? played.Name));
            if (played == null) yield break;
            ScenarioListScreen.Play(shell, played);
            yield return Until(() => FindAnyObjectByType<ScenarioRun>() != null, 120f);
            var run = FindAnyObjectByType<ScenarioRun>();
            Expect(run != null && ScenarioEditor.Instance == null, "the exported scenario plays without the editor");
            if (run == null) yield break;
            yield return new WaitForSecondsRealtime(4f);
            yield return Shot("09_exported_cockpit");
            int units = Mw2MechCombat.All.Count(c => c != null);
            Expect(units == 4, $"four mechs in the exported game: player, wingman, two raiders ({units})");
            foreach (var c in Mw2MechCombat.All.Where(c => c != null && !c.IsPlayer && !c.Destroyed).ToList())
                c.Kill(Mw2MechCombat.All.FirstOrDefault(p => p != null && p.IsPlayer));
            yield return Until(() => ScenarioListScreen.IsOpen && shell.enabled && FindAnyObjectByType<ScenarioRun>() == null, 60f);
            Expect(ScenarioRun.LastOutcome == "victory", "destroying the lance wins the exported scenario: " + ScenarioRun.LastOutcome);
            Expect(ScenarioListScreen.IsOpen && shell.enabled, "after the mission the game is back on the Play Scenario list");
            yield return Shot("10_back_on_list");

            // 11. A structure to destroy: BET1, the bank's 3rd floor; destroying it wins the preview.
            ScenarioListScreen.Close();
            shell.MenuCommand(tool.Command);
            yield return null;
            editor = ScenarioEditor.Instance;
            var bet1 = maps.Find("BET1");
            Expect(editor != null && bet1 != null, "the editor opens again for BET1");
            if (editor == null || bet1 == null) yield break;
            editor.CheckNew(bet1);
            yield return Until(() => editor.Editing, 120f);
            var floor3 = FindObjectsByType<Mw2Destructible>(FindObjectsSortMode.None).FirstOrDefault(d => d.DisplayName != null && d.DisplayName.Contains("3rd Floor"));
            Expect(editor.Editing && floor3 != null, "BET1 builds with the 3rd floor");
            if (floor3 == null) yield break;
            var sc = ScenarioEditor.Current;
            var mine = sc.Groups.FirstOrDefault(g => g.Side == ScenarioGroup.Friendly);
            if (mine == null) { mine = new ScenarioGroup { Id = sc.NewId("g"), Name = "Player lance", Side = ScenarioGroup.Friendly }; sc.Groups.Add(mine); }
            if (sc.PlayerUnit == null)
            {
                var at = floor3.transform.position + new Vector3(150f, 0f, 0f);
                sc.Units.Add(new ScenarioUnit { Id = sc.NewId("u"), Name = "Player", Model = "commando", Mek = "CMD00STD", Group = mine.Id,
                                                X = at.x, Z = at.z, Y = ScenarioEditor.CheckFloor(at.x, at.z), Heading = 270f, Player = true });
                editor.CheckChanged();
            }
            var objective = editor.CheckStructureObjective(floor3.transform.position + new Vector3(5f, 0f, 5f));
            Expect(objective != null && objective.Type == ScenarioObjective.DestroyStructure && objective.Structure == floor3.Index && objective.Text == "Destroy 3rd Floor",
                   $"a double-click by its label: \"{objective?.Text}\" on structure {objective?.Structure} (3rd Floor is {floor3.Index})");
            Expect(ScenarioEditor.Current.Check(m => null).Count == 0, "the BET1 scenario has no problems");
            editor.CheckMode(ScenarioEditor.Mode.Objectives);
            editor.CheckView(floor3.transform.position, 400f);
            yield return Shot("11_editor_structure");
            editor.CheckPreview();
            yield return Until(() => FindAnyObjectByType<ScenarioRun>() != null, 120f);
            var bankRun = FindAnyObjectByType<ScenarioRun>();
            Expect(bankRun != null, "the BET1 preview starts");
            if (bankRun == null) yield break;
            yield return new WaitForSecondsRealtime(3f);
            var bank = bankRun.GetComponent<Mw2MissionDirector>();
            var targets = FindObjectsByType<Mw2Destructible>(FindObjectsSortMode.None).Where(d => d.File == ScenarioCompiler.StructureFile(0)).ToList();
            Expect(targets.Count == 1 && targets[0].DisplayName.Contains("3rd Floor") && bank.MissionResult == Mw2MissionDirector.Result.Running,
                   $"in the game the objective binds the 3rd floor alone ({targets.Count}), the mission runs ({bank.MissionResult})");
            if (targets.Count != 1) yield break;
            targets[0].ApplyDamage(1e6f, bank.Player != null ? bank.Player.GetComponent<Mw2MechCombat>() : null);
            yield return Until(() => FindAnyObjectByType<ScenarioRun>() == null && editor.Editing, 60f);
            Expect(ScenarioRun.LastOutcome == "victory" && editor.Editing, "destroying the 3rd floor wins the preview: " + ScenarioRun.LastOutcome);

            // 12. Events, as BET1: a patrol that stands until a trigger (4 s) and attacks the player's group once the
            // floor is down; a hidden bonus after the trigger; a Return zone after the floor that decides the victory.
            sc = ScenarioEditor.Current;
            var me12 = sc.PlayerUnit;
            Vector3 Ground(Vector3 p) => new Vector3(p.x, ScenarioEditor.CheckFloor(p.x, p.z), p.z);
            var patrolAt = Ground(new Vector3(me12.X - 120f, 0f, me12.Z + 200f));
            var patrol = new ScenarioGroup { Id = sc.NewId("g"), Name = "Patrol", Side = ScenarioGroup.Enemy };
            sc.Groups.Add(patrol);
            sc.Units.Add(new ScenarioUnit { Id = sc.NewId("u"), Name = "Patrol 1", Model = "commando", Mek = "CMD00STD", Group = patrol.Id,
                                            X = patrolAt.x, Y = patrolAt.y, Z = patrolAt.z, Heading = 0f, Skill = 6 });
            var patrolPoint = Ground(patrolAt + new Vector3(0f, 0f, 200f));
            patrol.Route.Add(new ScenarioWaypoint { X = patrolPoint.x, Y = patrolPoint.y, Z = patrolPoint.z });
            var go = new ScenarioTrigger { Id = sc.NewId("t"), Name = "Go", Condition = ScenarioTrigger.TimePassed, Seconds = 4, Action = ScenarioTrigger.Nothing,
                                           X = patrolAt.x, Z = patrolAt.z };
            sc.Triggers.Add(go);
            patrol.StartAfter = ScenarioEvent.Make(ScenarioEvent.Trigger, go.Id);
            patrol.AttackAfter = ScenarioEvent.Make(ScenarioEvent.Done, objective.Id);
            patrol.AttackGroup = mine.Id;
            var exitAt = Ground(new Vector3(me12.X + 150f, 0f, me12.Z));
            var exit = new ScenarioObjective { Id = sc.NewId("o"), Text = "Return to Nav Beta", Type = ScenarioObjective.ReachZone, X = exitAt.x, Y = exitAt.y, Z = exitAt.z,
                                               Radius = 40f, Return = true, After = ScenarioEvent.Make(ScenarioEvent.Done, objective.Id) };
            var bonus12 = new ScenarioObjective { Id = sc.NewId("o"), Text = "Destroy the patrol", Type = ScenarioObjective.DestroyGroup, Group = patrol.Id,
                                                  Required = false, After = ScenarioEvent.Make(ScenarioEvent.Trigger, go.Id), Hidden = true };
            sc.Objectives.Add(exit);
            sc.Objectives.Add(bonus12);
            // Stage 2 types: the bank's other floors to protect (a zone around the bank), the patrol to identify.
            // The editor's map was built again after the preview: the 3rd floor is a new object.
            floor3 = FindObjectsByType<Mw2Destructible>(FindObjectsSortMode.None).FirstOrDefault(d => d.DisplayName != null && d.DisplayName.Contains("3rd Floor"));
            Expect(floor3 != null, "the editor's map has the 3rd floor again after the preview");
            if (floor3 == null) yield break;
            var keep = new ScenarioObjective { Id = sc.NewId("o"), Text = "Destroy no other Floors", Type = ScenarioObjective.ProtectStructures,
                                               X = floor3.transform.position.x, Z = floor3.transform.position.z, Radius = 25f, Required = false };
            var spot = new ScenarioObjective { Id = sc.NewId("o"), Text = "Identify the patrol", Type = ScenarioObjective.IdentifyGroup, Group = patrol.Id,
                                               Required = false, Bounty = true, X = patrolAt.x, Z = patrolAt.z };
            sc.Objectives.Add(keep);
            sc.Objectives.Add(spot);
            editor.CheckChanged();
            Expect(keep.Structures.Count >= 1 && !keep.Structures.Contains(floor3.Index),
                   $"the protection's zone holds {keep.Structures.Count} structures of the bank, not the 3rd floor ({string.Join(",", keep.Structures)})");
            var problems12 = ScenarioEditor.Current.Check(m => null);
            Expect(problems12.Count == 0, "the BET1 scenario with events has no problems " + string.Join("; ", problems12));
            editor.CheckGroupDialog(patrol.Id);
            yield return Shot("12_group_events_dialog");
            editor.CheckCloseDialog();
            editor.CheckPreview();
            yield return Until(() => FindAnyObjectByType<ScenarioRun>() != null, 120f);
            var evRun = FindAnyObjectByType<ScenarioRun>();
            Expect(evRun != null, "the BET1 preview with events starts");
            if (evRun == null) yield break;
            var evDir = evRun.GetComponent<Mw2MissionDirector>();
            var team0 = evDir.Teams.Find(t => t.Team == 0);
            int Entry(string text) => team0.Orders.FindIndex(o => o.Text == text);
            int floorE = Entry("Destroy 3rd Floor"), exitE = Entry("Return to Nav Beta"), bonusE = Entry("Destroy the patrol");
            int keepE = Entry("Destroy no other Floors"), spotE = Entry("Identify the patrol");
            var patrolMech = Mw2MechCombat.All.FirstOrDefault(c => c != null && c.DisplayName == "Patrol 1");
            Expect(floorE >= 0 && exitE >= 0 && bonusE >= 0 && patrolMech != null, $"entries {floorE}/{exitE}/{bonusE}, patrol {(patrolMech != null ? "built" : "missing")}");
            if (patrolMech == null || floorE < 0 || exitE < 0 || bonusE < 0) yield break;
            int pt = patrolMech.Team;
            yield return new WaitForSecondsRealtime(1f);
            float t1 = evDir.MissionTime;
            Expect(evDir.MissionTime < 4f && evDir.CurrentOrder(pt) != 1 && !team0.Orders[bonusE].Vital
                   && evDir.StateOf(0, exitE) == Mw2MissionDirector.State.Waiting && evDir.StateOf(ScenarioCompiler.EventTeam, 0) == Mw2MissionDirector.State.Waiting,
                   $"before the trigger ({t1:0.0} s): the patrol waits (order {evDir.CurrentOrder(pt)}), the bonus is hidden, the Return waits ({evDir.StateOf(0, exitE)})");
            yield return Until(() => evDir.MissionTime > 6f, 30f);
            Expect(evDir.StateOf(ScenarioCompiler.EventTeam, 0) == Mw2MissionDirector.State.Succeeded && team0.Orders[bonusE].Vital
                   && evDir.CurrentOrder(pt) == 2 && evDir.StateOf(0, bonusE) == Mw2MissionDirector.State.Active,
                   $"after the trigger ({evDir.MissionTime:0.0} s): the event is set, the bonus is shown and active, the patrol's route runs (order {evDir.CurrentOrder(pt)})");
            yield return Shot("12_events_running");
            // Identify: the inspection flags (0x10067668 sets them when the player inspects with I).
            Expect(keepE >= 0 && spotE >= 0 && evDir.StateOf(0, spotE) == Mw2MissionDirector.State.Active && evDir.StateOf(0, keepE) == Mw2MissionDirector.State.Active
                   && team0.Orders[spotE].Kind == 4, $"identify ({spotE}, Bounty) and protect ({keepE}) run");
            patrolMech.IdentifiedTeams |= 1;
            yield return new WaitForSecondsRealtime(0.5f);
            Expect(spotE >= 0 && evDir.StateOf(0, spotE) == Mw2MissionDirector.State.Succeeded, "inspecting the patrol completes the identify objective");
            var floorTarget = FindObjectsByType<Mw2Destructible>(FindObjectsSortMode.None).FirstOrDefault(d => d.File == ScenarioCompiler.StructureFile(0));
            var meMech = evDir.Player.GetComponent<Mw2MechCombat>();
            floorTarget?.ApplyDamage(1e6f, meMech);
            yield return new WaitForSecondsRealtime(1.5f);
            Expect(evDir.StateOf(0, floorE) == Mw2MissionDirector.State.Succeeded && evDir.MissionResult == Mw2MissionDirector.Result.Running
                   && evDir.StateOf(0, exitE) == Mw2MissionDirector.State.Active && evDir.CurrentOrder(pt) == 1,
                   $"after the floor: the mission runs ({evDir.MissionResult}) until the Return ({evDir.StateOf(0, exitE)}); the patrol attacks (order {evDir.CurrentOrder(pt)})");
            // The player walks into the Return zone.
            if (meMech.TryGetComponent<Mw2MechController>(out var mc))
            {
                float k = PolyModel.UnitsToMeters;
                mc.NetSetPose(Mathf.RoundToInt(exitAt.x / k), Mathf.RoundToInt(Mw2Ground.Height(exitAt) / k), Mathf.RoundToInt(exitAt.z / k), 90f);
            }
            yield return Until(() => evDir == null || evDir.MissionResult != Mw2MissionDirector.Result.Running, 30f);
            yield return null;
            Expect(evDir != null && keepE >= 0 && evDir.StateOf(0, keepE) == Mw2MissionDirector.State.Succeeded,
                   $"the other floors stood: the protection is complete at the end ({(evDir != null && keepE >= 0 ? evDir.StateOf(0, keepE).ToString() : "?")})");
            yield return Until(() => FindAnyObjectByType<ScenarioRun>() == null && editor.Editing, 60f);
            Expect(ScenarioRun.LastOutcome == "victory", "reaching the Return zone wins: " + ScenarioRun.LastOutcome);

            // 13. Vehicles of the game: BET1's Armored Scout and Helicopter with a route, a DC Turret; the patrol's events stay.
            sc = ScenarioEditor.Current;
            var armor = new ScenarioGroup { Id = sc.NewId("g"), Name = "Armor", Side = ScenarioGroup.Enemy };
            sc.Groups.Add(armor);
            var me13 = sc.PlayerUnit;
            var tankAt = Ground(new Vector3(me13.X + 60f, 0f, me13.Z + 220f));
            var tankU = editor.CheckAddVehicle("tankb", "LBT00STD", tankAt, armor.Id);
            var heliU = editor.CheckAddVehicle("aircrfta", "CHP00STD", tankAt + new Vector3(30f, 0f, 0f), armor.Id);
            var gunU = editor.CheckAddVehicle("turretb", "CMD00STD", Ground(new Vector3(me13.X - 60f, 0f, me13.Z + 150f)), armor.Id);
            var armorPoint = Ground(tankAt + new Vector3(0f, 0f, 250f));
            armor.Route.Add(new ScenarioWaypoint { X = armorPoint.x, Y = armorPoint.y, Z = armorPoint.z });
            editor.CheckChanged();
            Expect(tankU != null && heliU != null && gunU != null && tankU.Name == "Armored Scout" && heliU.AiStyle == 4 && !tankU.Player,
                   $"the editor makes the game's vehicles: {tankU?.Name}, {heliU?.Name} (AI {heliU?.AiStyle}), {gunU?.Name}");
            var problems13 = ScenarioRun.Check(shell, ScenarioEditor.Current);
            Expect(problems13.Count == 0, "the scenario with vehicles has no problems " + string.Join("; ", problems13));
            editor.CheckUnitDialog(tankU?.Id);
            yield return Shot("13_vehicle_dialog");
            editor.CheckCloseDialog();
            // Stage 4: radio voices. The new BET1 scenario got the missions' usual end voices; the trigger gets one.
            sc.Triggers[0].Sound = "bet1001S";
            sc.Triggers[0].Message = "Armor moving in";
            editor.CheckChanged();
            editor.CheckTriggerDialog(sc.Triggers[0].Id);
            yield return Shot("13_trigger_voice_dialog");
            editor.CheckCloseDialog();
            editor.CheckPreview();
            yield return Until(() => FindAnyObjectByType<ScenarioRun>() != null, 120f);
            var vRun = FindAnyObjectByType<ScenarioRun>();
            Expect(vRun != null, "the preview with vehicles starts");
            if (vRun == null) yield break;
            yield return new WaitForSecondsRealtime(2f);
            Mw2MechCombat Built(string name) => Mw2MechCombat.All.FirstOrDefault(c => c != null && c.DisplayName == name);
            var tankC = Built("Armored Scout"); var heliC = Built("Helicopter"); var gunC = Built("DC Turret");
            Expect(tankC != null && heliC != null && gunC != null && tankC.GamepieceType == 4 && heliC.GamepieceType == 5 && gunC.GamepieceType == 3,
                   $"the vehicles are built with their gamepiece types ({tankC?.GamepieceType}, {heliC?.GamepieceType}, {gunC?.GamepieceType})");
            var vDir = vRun.GetComponent<Mw2MissionDirector>();
            var vTeam0 = vDir.Teams.Find(t => t.Team == 0);
            Expect(vTeam0 != null && vTeam0.SuccessSound == "gene001S" && vTeam0.FailureSound == "gene001F",
                   $"the mission's end voices are the missions' usual ones ({vTeam0?.SuccessSound} / {vTeam0?.FailureSound})");
            if (tankC == null || heliC == null) yield break;
            Vector3 tank0 = tankC.transform.position, heli0 = heliC.transform.position;
            yield return Shot("13_vehicles_cockpit");
            yield return new WaitForSecondsRealtime(20f);
            float tankMoved = Vector3.Distance(tank0, tankC.transform.position), heliMoved = Vector3.Distance(heli0, heliC.transform.position);
            Say($"vehicles after 20 s: tank moved {tankMoved:0} m, helicopter moved {heliMoved:0} m, height {heliC.transform.position.y - Mw2Ground.Height(heliC.transform.position):0} m above ground; " +
                $"orders {vRun.GetComponent<Mw2MissionDirector>().CurrentOrder(tankC.Team)}; AI tank {(tankC.GetComponent<Mw2MechAI>() != null)}, heli {(heliC.GetComponent<Mw2MechAI>() != null)}");
            Expect(tankMoved > 15f || heliMoved > 15f, $"the vehicle group drives its route as the game's AI does ({tankMoved:0} m, {heliMoved:0} m)");
            vRun.GetComponent<Mw2MissionDirector>().Finish(Mw2MissionDirector.Result.Success);
            yield return Until(() => FindAnyObjectByType<ScenarioRun>() == null && editor.Editing, 60f);

            // 14. The mission area (300 m around the player) and the night.
            sc = ScenarioEditor.Current;
            var me14 = sc.PlayerUnit;
            sc.AreaRadius = 300f; sc.AreaX = me14.X; sc.AreaZ = me14.Z; sc.Period = 3;
            editor.CheckChanged();
            Expect(sc.LeavingSound == "gene018S" && sc.LeftSound == "gene019S", $"the new scenario has the missions' leave-area voices ({sc.LeavingSound} / {sc.LeftSound})");
            editor.CheckView(new Vector3(me14.X, 0f, me14.Z), 1200f);
            yield return Shot("14_mission_area");
            editor.CheckPreview();
            yield return Until(() => FindAnyObjectByType<ScenarioRun>() != null, 120f);
            var aRun = FindAnyObjectByType<ScenarioRun>();
            Expect(aRun != null, "the preview with a mission area starts");
            if (aRun == null) yield break;
            yield return new WaitForSecondsRealtime(2f);
            var aDir = aRun.GetComponent<Mw2MissionDirector>();
            var aTeam = aDir.Teams.Find(t => t.Team == 0);
            int leaveE = aTeam.Orders.FindIndex(o => o.Text == "Leaving Mission Area"), leftE = aTeam.Orders.FindIndex(o => o.Text == "Left Mission Area");
            Expect(Mw2PaletteFade.Instance != null && Mw2PaletteFade.Instance.StartPeriod == 3, $"the mission starts at night (period {(Mw2PaletteFade.Instance != null ? Mw2PaletteFade.Instance.StartPeriod : -9)})");
            var aMe = aDir.Player.GetComponent<Mw2MechCombat>();
            void Put(Vector3 p)
            {
                if (!aMe.TryGetComponent<Mw2MechController>(out var c)) return;
                float k = PolyModel.UnitsToMeters;
                c.NetSetPose(Mathf.RoundToInt(p.x / k), Mathf.RoundToInt(Mw2Ground.Height(p) / k), Mathf.RoundToInt(p.z / k), 90f);
            }
            Expect(leaveE > 0 && leftE > 0 && aDir.StateOf(0, leaveE) == Mw2MissionDirector.State.Active, $"inside the area the warning waits ({(leaveE > 0 ? aDir.StateOf(0, leaveE).ToString() : "?")})");
            Put(Ground(new Vector3(me14.X + 350f, 0f, me14.Z)));
            yield return new WaitForSecondsRealtime(1.5f);
            Expect(leaveE > 0 && aDir.StateOf(0, leaveE) == Mw2MissionDirector.State.Succeeded && aDir.MissionResult == Mw2MissionDirector.Result.Running,
                   $"50 m out: the warning (Leaving Mission Area), the mission runs ({aDir.MissionResult})");
            Put(Ground(new Vector3(me14.X + 560f, 0f, me14.Z)));
            yield return Until(() => aDir == null || aDir.MissionResult != Mw2MissionDirector.Result.Running, 10f);
            Expect(aDir != null && aDir.MissionResult == Mw2MissionDirector.Result.Failure, $"260 m out: the mission is lost ({(aDir != null ? aDir.MissionResult.ToString() : "?")})");
            yield return Until(() => FindAnyObjectByType<ScenarioRun>() == null && editor.Editing, 60f);

            // 15. BET1 of the campaign imported as a scenario, played through.
            editor.CheckImport(bet1);
            yield return Until(() => editor.Editing && ScenarioEditor.Current != null && ScenarioEditor.Current.Units.Count == 7, 120f);
            var imp = ScenarioEditor.Current;
            var notes15 = editor.CheckImportNotes;
            Expect(imp != null && imp.Units.Count == 7 && imp.Groups.Count == 6 && imp.Objectives.Count == 4 && notes15.Count == 2,
                   $"BET1 imported: {imp?.Units.Count} units, {imp?.Groups.Count} groups, {imp?.Objectives.Count} objectives, {notes15.Count} notes ({string.Join("; ", notes15)})");
            var impProblems = ScenarioRun.Check(shell, imp);
            Expect(impProblems.Count == 0, "the imported BET1 has no problems " + string.Join("; ", impProblems));
            var keepImp = imp.Objectives.FirstOrDefault(o => o.Type == ScenarioObjective.ProtectStructures);
            editor.CheckChanged();
            Expect(keepImp != null && keepImp.Structures.Count == 9, $"the imported floors to protect stay nine after an edit ({keepImp?.Structures.Count})");
            editor.CheckMode(ScenarioEditor.Mode.Objectives);
            editor.CheckView(new Vector3(0f, 0f, 0f), 3000f);
            yield return Shot("15_imported_bet1");
            editor.CheckPreview();
            yield return Until(() => FindAnyObjectByType<ScenarioRun>() != null, 120f);
            var iRun = FindAnyObjectByType<ScenarioRun>();
            Expect(iRun != null, "the imported BET1 plays");
            if (iRun == null) yield break;
            yield return new WaitForSecondsRealtime(3f);
            var iDir = iRun.GetComponent<Mw2MissionDirector>();
            var iTeam = iDir.Teams.Find(t => t.Team == 0);
            var shown = iTeam.Orders.Where(o => o.Vital).Select(o => $"{o.Kind}:{o.Text}").ToList();
            Expect(shown.SequenceEqual(new[] { "1:Destroy 3rd Floor of Bank", "8:Nav Beta", "2:Destroy no other Floors", "2:Destroy all enemy resistance" }),
                   "F12 lists BET1's objectives: " + string.Join(" | ", shown));
            int built = Mw2MechCombat.All.Count(c => c != null);
            var heli15 = Mw2MechCombat.All.FirstOrDefault(c => c != null && c.DisplayName == "Helicopter");
            Expect(built == 7 && heli15 != null, $"the seven units of BET1 are built ({built})");
            yield return Shot("15_imported_cockpit");
            int floorI = iTeam.Orders.FindIndex(o => o.Text == "Destroy 3rd Floor of Bank"), betaI = iTeam.Orders.FindIndex(o => o.Text == "Nav Beta");
            int radioT = imp.Triggers.FindIndex(t => t.Sound == "bet1001S");
            var floor15 = FindObjectsByType<Mw2Destructible>(FindObjectsSortMode.None).FirstOrDefault(d => d.DisplayName != null && d.DisplayName.Contains("3rd Floor"));
            var me15 = iDir.Player.GetComponent<Mw2MechCombat>();
            floor15?.ApplyDamage(1e6f, me15);
            yield return new WaitForSecondsRealtime(2f);
            Expect(iDir.StateOf(0, floorI) == Mw2MissionDirector.State.Succeeded && iDir.StateOf(0, betaI) == Mw2MissionDirector.State.Active
                   && heli15 != null && iDir.CurrentOrder(heli15.Team) == 1 && iDir.MissionResult == Mw2MissionDirector.Result.Running,
                   $"after the floor: Nav Beta runs ({iDir.StateOf(0, betaI)}), the helicopter attacks (order {(heli15 != null ? iDir.CurrentOrder(heli15.Team) : -1)})");
            Expect(radioT >= 0 && iDir.StateOf(ScenarioCompiler.EventTeam, radioT) != Mw2MissionDirector.State.Succeeded, "the radio message waits its 5 s");
            yield return new WaitForSecondsRealtime(5f);
            Expect(radioT >= 0 && iDir.StateOf(ScenarioCompiler.EventTeam, radioT) == Mw2MissionDirector.State.Succeeded, "5 s after the floor the radio message (bet1001S) goes out");
            if (me15.TryGetComponent<Mw2MechController>(out var mc15) && iDir.TryGetNav(iTeam.Orders[betaI].Target, out var betaNav))
            {
                float k = PolyModel.UnitsToMeters;
                var bp = betaNav.Position;
                mc15.NetSetPose(Mathf.RoundToInt(bp.x / k), Mathf.RoundToInt(Mw2Ground.Height(bp) / k), Mathf.RoundToInt(bp.z / k), 0f);
            }
            yield return Until(() => iDir == null || iDir.MissionResult != Mw2MissionDirector.Result.Running, 20f);
            int keepI = iTeam.Orders.FindIndex(o => o.Text == "Destroy no other Floors");
            Expect(iDir != null && iDir.MissionResult == Mw2MissionDirector.Result.Success && iDir.StateOf(0, keepI) == Mw2MissionDirector.State.Succeeded,
                   $"at Nav Beta BET1 is won and \"Destroy no other Floors\" is complete ({(iDir != null ? iDir.MissionResult.ToString() : "?")})");
            yield return Until(() => FindAnyObjectByType<ScenarioRun>() == null && editor.Editing, 60f);
            editor.CheckExit();
            yield return Until(() => ScenarioEditor.Instance == null && shell.enabled, 10f);
        }

        /// <summary>One preview: checks the player's floor and that the lance walks to <paramref name="target"/>, then
        /// destroys the lance and waits for the victory to bring the editor back.</summary>
        IEnumerator Preview(ScenarioEditor editor, ScenarioUnit me, float hangarFloor, List<float> floors, ScenarioWaypoint target, string which)
        {
            editor.CheckPreview();
            yield return Until(() => FindAnyObjectByType<ScenarioRun>() != null, 120f);
            var run = FindAnyObjectByType<ScenarioRun>();
            Expect(run != null, $"{which} preview starts");
            if (run == null) yield break;
            var director = run.GetComponent<Mw2MissionDirector>();
            var player = director.Player.GetComponent<Mw2MechCombat>();
            yield return new WaitForSecondsRealtime(1f);
            float y = player.transform.position.y;
            Expect(Mathf.Abs(y - hangarFloor) < 0.6f && (floors.Count < 2 || Mathf.Abs(y - floors.Last()) > 1f),
                   $"{which} preview: the player stands on the hangar floor (y {y:0.00}, floor {hangarFloor:0.00}, roof {floors.Last():0.00})");
            Expect(director.MissionResult == Mw2MissionDirector.Result.Running, $"{which} preview: the mission is not decided at the start ({director.MissionResult})");
            var lance = Mw2MechCombat.All.Where(c => c != null && !c.IsPlayer && c.Team != 0).ToList();
            var wing = Mw2MechCombat.All.FirstOrDefault(c => c != null && !c.IsPlayer && c.Team == 0);
            Expect(lance.Count == 2, $"{which} preview: two enemy mechs ({lance.Count})");
            if (lance.Count == 0) yield break;
            var goal = new Vector3(target.X, 0, target.Z);
            float Flat(Vector3 a) => new Vector2(a.x - goal.x, a.z - goal.z).magnitude;
            float start = Flat(lance[0].transform.position);
            var startPos = lance[0].transform.position;
            yield return Shot(which == "first" ? "03_preview_cockpit" : "06_preview2_cockpit");
            // The mechs power up (6 to 8 seconds) and walk.
            float walked = 0f;
            float until = Time.realtimeSinceStartup + 45f;
            while (Time.realtimeSinceStartup < until)
            {
                walked = start - Flat(lance[0].transform.position);
                if (walked > 40f) break;
                yield return new WaitForSecondsRealtime(0.5f);
            }
            var ai = lance[0].GetComponent<Mw2MechAI>();
            Say($"{which} preview: leader from ({startPos.x:0}, {startPos.z:0}) to ({lance[0].transform.position.x:0}, {lance[0].transform.position.z:0}), " +
                $"{start:0} -> {Flat(lance[0].transform.position):0} m from point 1 ({target.X:0}, {target.Z:0}); AI {ai?.Status}; order {director.CurrentOrder(lance[0].Team)}; " +
                $"timeScale {Time.timeScale}, paused {Mw2Pause.Paused}, menu {Mw2Pause.MainMenuOpen}, window {Mw2Input.WindowOpen}; " +
                $"power up {lance[0].PoweringUp}, shut down {lance[0].ShutDown}, powered down {lance[0].PoweredDown}, AI state {ai?.PilotState}");
            Expect(walked > 40f, $"{which} preview: the lance walks to point 1 ({walked:0} m closer)");
            // The wingman: in the lance menu, powered up (else the radar and the map leave it out, flag 0x10), following
            // the player, and taking a lance command (B menu: Form on me = command 5).
            var wingAi = wing != null ? wing.GetComponent<Mw2MechAI>() : null;
            var lanceMenu = Mw2MechAI.LanceOf(0);
            Expect(wingAi != null && lanceMenu.Contains(wingAi) && wingAi.LancePosition == 1, $"{which} preview: the wingman is lance member 2 of the B menu ({lanceMenu.Count} members)");
            Expect(wing != null && !wing.PoweredDown && !wing.ShutDown && (wing.GamepieceFlags & 0x4816) == 0 && (wing.GamepieceFlags & 0x1400) != 0,
                   $"{which} preview: the wingman is powered up and drawn on the radar and map (flags 0x{(wing != null ? wing.GamepieceFlags : 0):x})");
            Expect(wingAi != null && wingAi.PilotState == AiState.Follow, $"{which} preview: the wingman follows the player ({wingAi?.PilotState}, order {director.CurrentOrder(0)})");
            Expect(wingAi != null && wingAi.LanceCommand(5, null), $"{which} preview: the wingman takes the lance command Form on me");
            if (which == "first")
            {
                // Outside view of the lance for the picture.
                var cockpit = player.GetComponent<Mw2Cockpit>();
                yield return Shot("04_preview_walking");
                _ = cockpit;
            }
            var mine = director.Teams.Find(t => t.Team == 0);
            int destroyIndex = mine != null ? mine.Orders.FindIndex(o => o.Mask == MissionOrder.Destroy && o.Vital) : -1;
            bool hasObjective = destroyIndex >= 0;
            if (hasObjective) Expect(director.StateOf(0, destroyIndex) == Mw2MissionDirector.State.Active,
                   $"{which} preview: the objective \"{(destroyIndex >= 0 ? mine.Orders[destroyIndex].Text : "?")}\" is in progress (F12 list), time limit {director.TimeLimit(0)} s");
            foreach (var c in lance) if (!c.Destroyed) c.Kill(player);
            yield return Until(() => director == null || director.MissionResult != Mw2MissionDirector.Result.Running, 10f);
            if (hasObjective) Expect(director != null && director.StateOf(0, destroyIndex) == Mw2MissionDirector.State.Succeeded,
                   $"{which} preview: the destroy objective is complete");
            Expect(director != null && director.MissionResult == Mw2MissionDirector.Result.Success, $"{which} preview: destroying the lance fires the victory trigger");
            yield return Until(() => editor.Editing, 90f);
            Expect(ScenarioRun.LastOutcome == "victory", $"{which} preview ended with {ScenarioRun.LastOutcome}");
            yield return new WaitForSecondsRealtime(0.5f);
        }
    }
}

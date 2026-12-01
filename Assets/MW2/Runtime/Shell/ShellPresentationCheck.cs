using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace MW2.Shell
{
    // Opt-in rendered integration check. Runs only with --command-ui-check <output directory>.
    public sealed class ShellPresentationCheck : MonoBehaviour
    {
        Mw2Shell _shell;
        string _folder;
        public void Begin(Mw2Shell shell, string folder)
        {
            Application.runInBackground = true;
            _shell = shell; _folder = Path.GetFullPath(folder); Directory.CreateDirectory(_folder);
            StartCoroutine(Run());
        }
        float _started = -1, _timeLimit = 65;
        void Update()
        {
            if (_started < 0) _started = Time.realtimeSinceStartup;
            if (Time.realtimeSinceStartup - _started > _timeLimit) { File.WriteAllText(Path.Combine(_folder, "failure.txt"), "Timed out on " + ScreenName); Application.Quit(2); }
        }
        string ScreenName => _shell.Hook?.Method.DeclaringType?.Name ?? _shell.Handler?.Method.DeclaringType?.Name ?? "";
        IEnumerator AwaitScreen(string name)
        {
            float end = Time.realtimeSinceStartup + 20;
            while (ScreenName != name && Time.realtimeSinceStartup < end) yield return null;
            if (ScreenName != name) { File.WriteAllText(Path.Combine(_folder, "failure.txt"), "Expected " + name + ", observed " + ScreenName); Application.Quit(2); yield break; }
            yield return new WaitForSecondsRealtime(1.1f);
        }
        IEnumerator Capture(string name)
        {
            yield return new WaitForEndOfFrame();
            var shot = ScreenCapture.CaptureScreenshotAsTexture();
            var pixels = shot.GetPixels32();
            int colored = 0;
            for (int i = 0; i < pixels.Length; i += 101) if (pixels[i].r + pixels[i].g + pixels[i].b > 30) colored++;
            File.WriteAllBytes(Path.Combine(_folder, name + ".png"), shot.EncodeToPNG());
            Destroy(shot);
            if (colored < 100) { File.WriteAllText(Path.Combine(_folder, "failure.txt"), "Blank render: " + name + ". Run with a visible game window."); Application.Quit(2); yield break; }
            yield return new WaitForSecondsRealtime(.35f);
        }
        IEnumerator DebriefCheck()
        {
            Mw2Shell.MoviesOn = 0;
            foreach (bool won in new[] { true, false })
            {
                _shell.Career = Career.New(0, _shell.Data);
                _shell.Career.Mission = "bet3scn1";
                _shell.Career.StepType = 2;
                _shell.Career.Byte23B7 = true;
                _shell.CombatCareerFile = new byte[0x50];
                _shell.MissionReportFile = new byte[ShellMissionReport.Size];
                System.Text.Encoding.ASCII.GetBytes("MW2M").CopyTo(_shell.MissionReportFile, 0);
                _shell.MissionReportFile[0x10] = (byte)(won ? 2 : 0);
                _shell.SendScreen(0xc00a);
                yield return AwaitScreen("DebriefScreen");
                if (!DebriefScreen.CanContinue || DebriefScreen.ShowingStatistics) throw new Exception("Debrief controls not initialized");
                _shell.PresentationClick(130, 445);
                yield return new WaitForSecondsRealtime(.25f);
                if (!DebriefScreen.ShowingStatistics) throw new Exception("Statistics button did not switch page");
                _shell.PresentationClick(130, 445);
                yield return new WaitForSecondsRealtime(.25f);
                if (DebriefScreen.ShowingStatistics) throw new Exception("Debriefing button did not switch back");
                if (DebriefScreen.ContinueLabel != (won ? "Continue" : "Replay")) throw new Exception("Incorrect continuation action");
                _shell.PresentationClick(DebriefScreen.ContinueClickX, 445);
                yield return AwaitScreen(won ? "MainMenuScreen" : "BriefingScreen");
            }
            File.WriteAllText(Path.Combine(_folder, "passed.txt"), "Debrief statistics/back, success continuation to hangar, failure replay to briefing: passed.");
            Application.Quit(0);
        }

        IEnumerator SaveLoadCheck()
        {
            SaveLoadScreen.CheckSaveFolder = Path.Combine(_folder, "saves");
            Directory.CreateDirectory(SaveLoadScreen.CheckSaveFolder);
            string path = SaveLoadScreen.WritePath(9);
            byte[] previous = File.Exists(path) ? File.ReadAllBytes(path) : null;
            try
            {
                if (File.Exists(path)) File.Delete(path);
                _shell.Career = Career.New(0, _shell.Data);
                _shell.SendScreen(0xc01c);
                yield return AwaitScreen("MainMenuScreen");
                _shell.MenuCommand(ShellMenu.SaveLoad);
                yield return AwaitScreen("SaveLoadScreen");
                if (!SaveLoadScreen.CanSave || SaveLoadScreen.SlotExists(9)) throw new Exception("Empty save slot unavailable");
                _shell.PresentationClick(100, 414);
                yield return new WaitForSecondsRealtime(.2f);
                SaveLoadScreen.SetSlotName("COMMAND CHECK");
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "--command-ui-save-capture") >= 0)
                    yield return Capture("save-slot-selected");
                _shell.PresentationClick(560, 407);
                yield return AwaitScreen("MainMenuScreen");
                var saved = Career.Load(File.ReadAllBytes(path));
                if (saved.SaveName != "COMMAND CHECK" || saved.Msg23C7 != 0xc01c) throw new Exception("Save contents or return screen incorrect");
                _shell.SendScreen(0xc02b);
                yield return AwaitScreen("TitleScreen");
                _shell.MenuCommand(ShellMenu.SaveLoad);
                yield return AwaitScreen("SaveLoadScreen");
                if (SaveLoadScreen.CanSave || !SaveLoadScreen.CanLoad || !SaveLoadScreen.SlotExists(9)) throw new Exception("Title load state incorrect");
                _shell.PresentationClick(100, 414);
                yield return new WaitForSecondsRealtime(.2f);
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "--command-ui-save-capture") >= 0)
                    yield return Capture("load-slot-selected");
                _shell.PresentationClick(450, 407);
                yield return AwaitScreen("MainMenuScreen");
                if (_shell.Career.SaveName != "COMMAND CHECK") throw new Exception("Saved career was not loaded");
                File.WriteAllText(Path.Combine(_folder, "passed.txt"), "Save to empty slot, serialized career and return screen, load from title: passed.");
            }
            finally
            {
                if (previous != null) File.WriteAllBytes(path, previous);
                else if (File.Exists(path)) File.Delete(path);
                SaveLoadScreen.CheckSaveFolder = null;
            }
            Application.Quit(0);
        }

        /// <summary>
        /// The models whose table name is nine characters (Centurion, Highlander, Trebuchet, Vindicator, Whitworth) in
        /// the preview; an Instant Action launch with the COMMAND loading display (its share from the builder's steps);
        /// the in-mission main menu in the COMMAND look, a click on a row opening its page.
        /// </summary>
        IEnumerator LaunchCheck()
        {
            _timeLimit = 300;
            var report = new System.Text.StringBuilder();
            void Fail(string why) { File.WriteAllText(Path.Combine(_folder, "failure.txt"), why + "\n" + report); Application.Quit(2); }
            _shell.PresentationClick(500, 290);
            yield return AwaitScreen("InstantActionScreen");
            foreach (string code in new[] { "cen", "hil", "tre", "vin", "whw" })
            {
                int chassis = _shell.Data.Tables.FindMech(code);
                InstantAction.Step(_shell.Data, 0, chassis - InstantAction.Chassis[0], 0);
                yield return new WaitForSecondsRealtime(.8f);
                int pixels = ShellModernPreview.VisiblePixels();
                report.AppendLine($"preview {code} ({_shell.Data.Tables.MechName(chassis)}, model {_shell.Data.Tables.MechModel(chassis)}): {pixels} pixels");
                yield return Capture("l-preview-" + code);
                if (pixels < 100) { Fail("No model in the preview of " + code); yield break; }
            }
            // Launch the Centurion.
            InstantAction.Step(_shell.Data, 0, _shell.Data.Tables.FindMech("cen") - InstantAction.Chassis[0], 0);
            yield return new WaitForSecondsRealtime(.5f);
            float clicked = Time.realtimeSinceStartup;
            _shell.PresentationClick(500, 405);
            Mw2LaunchScreen launch = null;
            float until = Time.realtimeSinceStartup + 10;
            while (launch == null && Time.realtimeSinceStartup < until) { launch = FindAnyObjectByType<Mw2LaunchScreen>(); yield return null; }
            if (launch == null) { Fail("The launch display did not appear"); yield break; }
            var seen = new List<string>();
            bool captured = false;
            while (launch != null)
            {
                string line = $"{Time.realtimeSinceStartup - clicked:0.00} s  {launch.Progress:P0}  {launch.Stage}";
                if (seen.Count == 0 || !seen[seen.Count - 1].EndsWith(launch.Stage)) seen.Add(line);
                if (!captured && launch.Progress > 0.2f) { captured = true; yield return Capture("l-loading"); }
                yield return null;
            }
            report.AppendLine("loading: " + seen.Count + " steps seen, title " + "\n  " + string.Join("\n  ", seen));
            if (seen.Count < 3) { Fail("The loading display showed fewer than three steps"); yield break; }
            Mw2Cockpit cockpit = null;
            until = Time.realtimeSinceStartup + 30;
            while (cockpit == null && Time.realtimeSinceStartup < until)
            {
                foreach (var c in FindObjectsByType<Mw2Cockpit>(FindObjectsSortMode.None)) if (c.IsPlayer) cockpit = c;
                yield return null;
            }
            if (cockpit == null) { Fail("No player cockpit after the launch"); yield break; }
            report.AppendLine($"mission ready {Time.realtimeSinceStartup - clicked:0.0} s after the click");
            yield return new WaitForSecondsRealtime(3f);
            cockpit.CheckOpenMainMenu();
            yield return new WaitForSecondsRealtime(.6f);
            if (!Mw2Cockpit.MainMenuOpen) { Fail("The main menu did not open"); yield break; }
            yield return Capture("l-menu");
            string before = cockpit.CheckMenuTitle;
            cockpit.CheckClickRow(1);
            yield return new WaitForSecondsRealtime(.5f);
            report.AppendLine($"menu: \"{before}\" -> click on row 2 -> \"{cockpit.CheckMenuTitle}\"");
            yield return Capture("l-menu-audio");
            if (cockpit.CheckMenuTitle != "SET AUDIO VOLUME") { Fail("A click on Audio Ctrl did not open its page"); yield break; }
            File.WriteAllText(Path.Combine(_folder, "passed.txt"), report.ToString());
            Application.Quit(0);
        }

        /// <summary>Repair bay HD layout: a damaged career mech, section and critical picks, repair all.</summary>
        IEnumerator RepairCheck()
        {
            _shell.Career = Career.New(1, _shell.Data);
            if (_shell.Career.UnitMechs.Count == 0) throw new Exception("Career has no mechs to repair");
            int lostSection = -1;
            foreach (var m in _shell.Career.UnitMechs)
            {
                // Right torso: one armour point left, half the internals, its first critical lost; right arm destroyed.
                int o = 0x8e0 + 1 * 0x12;
                m.SetI32(o + 8, 1);
                m.SetI32(o, Math.Max(1, m.I32(o) / 2));
                for (int s = 0; s < 8 && lostSection < 0; s++)
                    for (int j = 0; j < 12; j++)
                        if (m.Crit(s, j) > 0 && s != 4) { m.SetCrit(s, j, 0); lostSection = s; break; }
                int arm = 0x8e0 + 4 * 0x12;
                m.SetI32(arm, 0); m.SetI32(arm + 8, 0); m.SetI32(arm + 12, 0);
            }
            _shell.SendScreen(0xc028);
            yield return AwaitScreen("RepairScreen");
            if (!RepairScreen.PresentationMain) throw new Exception("Repair presentation not active");
            yield return Capture("07-repair");
            int section = lostSection >= 0 ? lostSection : 1;
            var target = RepairScreen.SectionTarget(section);
            _shell.PresentationClick(target.x, target.y);
            yield return new WaitForSecondsRealtime(.4f);
            if (RepairScreen.PresentationSection != section) throw new Exception("Repair section pick did not reach the native spot: " + RepairScreen.PresentationSection);
            ShellItemList.Entry lost = null;
            foreach (var e in RepairScreen.PresentationCriticals) if (RepairScreen.CriticalTone(e) > 0) { lost = e; break; }
            if (lost == null) throw new Exception("No lost critical shown in section " + section);
            _shell.PresentationClick(lost.X + 2, lost.Y + 2);
            yield return new WaitForSecondsRealtime(.4f);
            if (lost.State == 0) throw new Exception("Critical line pick did not reach the native list");
            yield return Capture("07a-repair-critical");
            int before = RepairScreen.PresentationPrice;
            _shell.PresentationClick(118, 406);
            yield return new WaitForSecondsRealtime(.5f);
            if (RepairScreen.PresentationPrice <= before) throw new Exception("Repair all did not add a price: " + RepairScreen.PresentationPrice);
            yield return Capture("07b-repair-all");
            File.WriteAllText(Path.Combine(_folder, "passed.txt"), "Repair bay: damaged mech shown, section pick, critical pick, repair all priced: passed.");
            Debug.Log("COMMAND_REPAIR_CHECK_PASSED " + _folder);
            Application.Quit(0);
        }

        /// <summary>Every campaign shell screen opened in turn and captured (layout review); missing screens are listed.</summary>
        readonly List<string> _errors = new List<string>();

        IEnumerator ScreensCapture()
        {
            Application.logMessageReceived += (message, stack, type) =>
            {
                if (type == LogType.Exception || type == LogType.Error)
                    lock (_errors) if (_errors.Count < 10) _errors.Add(message + " | " + stack.Replace('\n', ' '));
            };
            _timeLimit = 600;
            _shell.Career = Career.New(1, _shell.Data);
            _shell.Career.Register("COMMAND CHECK", "CHECK UNIT");
            var screens = new (uint msg, string name)[]
            {
                (0xc026, "NewsTerminalScreen"), (0xc022, "PersonnelScreen"), (0xc025, "DutyRosterScreen"), (0xc01d, "MechFactoryScreen"),
                (0xc030, "WeaponGroupingScreen"), (0xc01e, "ArmsDealerScreen"), (0xc024, "ContractsScreen"), (0xc020, "FinanceScreen"),
                (0xc01f, "InventoryScreen"), (0xc012, "BriefingScreen"), (0xc028, "RepairScreen"), (0xc02f, "CustomizingScreen")
            };
            var report = new System.Text.StringBuilder();
            // A second mech in the unit, so the inventory list has a row to switch to.
            if (_shell.Career.UnitMechs.Count == 1) _shell.Career.UnitMechs.Add(new MechRecord((byte[])_shell.Career.UnitMechs[0].Data.Clone()));
            foreach (var (msg, name) in screens)
            {
                if (_shell.DialogOpen) { report.AppendLine("dialog closed before " + name); _shell.AnswerDialog(0); }
                _shell.SendScreen(msg);
                float end = Time.realtimeSinceStartup + 15;
                while (ScreenName != name && Time.realtimeSinceStartup < end) yield return null;
                report.AppendLine(name + ": " + (ScreenName == name ? "opened" : "not opened, observed " + ScreenName));
                if (ScreenName != name) continue;
                // Contract and news pages type themselves in: wait for the whole page.
                yield return new WaitForSecondsRealtime(name == "ContractsScreen" || name == "NewsTerminalScreen" || name == "BriefingScreen" ? 6f : 1.2f);
                yield return Capture("s-" + name);
                File.WriteAllBytes(Path.Combine(_folder, "o-" + name + ".png"), _shell.ScreenPicture.EncodeToPNG());
                if (name == "BriefingScreen" && BriefingScreen.PresentationCanLaunch)
                {
                    // View (spot 3): the news animation of the step plays in the side panel. Some steps name "diz2",
                    // which no disc ships; the check then plays the first training briefing (tra1brf1) instead.
                    string flicFolder = Path.Combine(_shell.GameFolder, "SMK");
                    if (!File.Exists(Path.Combine(flicFolder, _shell.Career.NewsFlic + ".smk"))) _shell.Career.SetStr(0x176, "tra1brf1");
                    _shell.PresentationClick(497, 278);
                    yield return new WaitForSecondsRealtime(2.5f);
                    report.AppendLine("Briefing view: " + (BriefingScreen.PresentationNews ? "news playing" : "no news") + ", flic '" + _shell.Career.NewsFlic + "'");
                    yield return Capture("s-BriefingScreen-view");
                }
                if (name == "ContractsScreen")
                {
                    // Accept the first offer (spot 0), so the briefing later shows a mission instead of IN DOCK.
                    _shell.PresentationClick(450, 452);
                    float until = Time.realtimeSinceStartup + 4;
                    while (ScreenName == "ContractsScreen" && Time.realtimeSinceStartup < until) yield return null;
                    if (_shell.DialogOpen) _shell.AnswerDialog(0);
                    report.AppendLine("Contract accepted: " + (ScreenName != "ContractsScreen" ? "left to " + ScreenName : "still on contracts"));
                }
                if (name == "InventoryScreen")
                {
                    // A row press on the second mech as the HD table sends it (near the row's bottom, ClickBottom).
                    var rows = _shell.Surface.DisplayTexts.FindAll(t => t.X >= 70 && t.X < 200 && t.Y >= 122 && t.Y < 420 && t.Text.Trim().Length > 0);
                    rows.Sort((p, q) => p.Y.CompareTo(q.Y));
                    report.AppendLine("Inventory rows: " + rows.Count + " (" + string.Join(" | ", rows.ConvertAll(t => t.Text.Trim() + "@" + t.X + "," + t.Y)) + ")");
                    if (rows.Count >= 2)
                    {
                        _shell.PresentationClick(rows[1].X + 2, rows[1].Y + _shell.Font7.Height - 1);
                        yield return new WaitForSecondsRealtime(.6f);
                        var now = _shell.Surface.DisplayTexts.Find(t => t.Y == rows[1].Y && t.X == rows[1].X);
                        report.AppendLine("Inventory row click: " + (now != null && now.Ink == 0x11 ? "selected" : "NOT selected (ink " + (now?.Ink ?? -1) + ")"));
                        yield return Capture("s-InventoryScreen-row2");
                    }
                }
                if (name == "PersonnelScreen")
                {
                    // A row press as the HD list sends it: the first MechWarrior for hire gets selected and his dossier shown.
                    var first = PersonnelScreen.PresentationPeople().Find(p => p.ForHire);
                    if (first != null)
                    {
                        _shell.PresentationClick(first.Entry.X + 2, first.Entry.Y + 2);
                        yield return new WaitForSecondsRealtime(.6f);
                        var now = PersonnelScreen.PresentationPeople().Find(p => p.Name == first.Name && p.ForHire);
                        report.AppendLine("Personnel row click: " + (now != null && now.Selected ? "selected " + now.Name : "NOT selected") +
                                          " (screen " + ScreenName + ", open " + PersonnelScreen.PresentationOpen + ", hook " + (_shell.Hook != null) + ")");
                        lock (_errors) { foreach (var e in _errors) report.AppendLine("error: " + e); _errors.Clear(); }
                        yield return Capture("s-PersonnelScreen-selected");
                    }
                }
                if (name == "MechFactoryScreen")
                {
                    // A row click as the HD table sends it (the row's first text + 2): the second market mech gets selected.
                    var market = _shell.Surface.DisplayTexts.FindAll(t => t.X >= 250 && t.X < 452 && t.Y >= 90 && t.Y < 335 && t.Text.Trim().Length > 0);
                    market.Sort((p, q) => p.Y.CompareTo(q.Y));
                    if (market.Count < 2) throw new Exception("Market list not drawn");
                    var second = market[1];
                    _shell.PresentationClick(second.X + 2, second.Y + 2);
                    yield return new WaitForSecondsRealtime(.4f);
                    var now = _shell.Surface.DisplayTexts.Find(t => t.Y == second.Y && t.X == second.X);
                    report.AppendLine("MechFactory row click: " + (now != null && now.Ink == 0x11 ? "selected" : "NOT selected"));
                    yield return Capture("s-MechFactoryScreen-row2");
                }
            }
            // Options -> Mods over the last screen, as the menu opens it.
            if (_shell.DialogOpen) _shell.AnswerDialog(0);
            ModsScreen.Open(_shell);
            yield return new WaitForSecondsRealtime(1.2f);
            report.AppendLine("ModsScreen: " + (ModsScreen.IsOpen ? "opened, " + ModsScreen.Catalog.Mods.Count + " mods" : "not opened"));
            yield return Capture("s-ModsScreen");
            ModsScreen.Close(false);
            // Registration (0xc013), as a new career opens it; the screen waits for typing, so it is the last.
            _shell.SendScreen(0xc013);
            float regEnd = Time.realtimeSinceStartup + 15;
            while (ScreenName != "RegistrationScreen" && Time.realtimeSinceStartup < regEnd) yield return null;
            report.AppendLine("RegistrationScreen: " + (ScreenName == "RegistrationScreen" ? "opened" : "not opened, observed " + ScreenName));
            if (ScreenName == "RegistrationScreen")
            {
                yield return new WaitForSecondsRealtime(1.2f);
                yield return Capture("s-RegistrationScreen");
                File.WriteAllBytes(Path.Combine(_folder, "o-RegistrationScreen.png"), _shell.ScreenPicture.EncodeToPNG());
            }
            File.WriteAllText(Path.Combine(_folder, "passed.txt"), report.ToString());
            Application.Quit(0);
        }

        IEnumerator Run()
        {
            yield return AwaitScreen("TitleScreen");
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--command-ui-screens-capture") >= 0)
            {
                yield return ScreensCapture();
                yield break;
            }
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--command-ui-repair-check") >= 0)
            {
                yield return RepairCheck();
                yield break;
            }
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--command-ui-debrief-check") >= 0)
            {
                yield return DebriefCheck();
                yield break;
            }
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--command-ui-save-check") >= 0)
            {
                yield return SaveLoadCheck();
                yield break;
            }
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--command-ui-launch-check") >= 0)
            {
                yield return LaunchCheck();
                yield break;
            }
            yield return Capture("01-title");
            _shell.PresentationClick(500, 290);
            yield return AwaitScreen("InstantActionScreen");
            _shell.PresentationClick(565, 219);
            yield return new WaitForSecondsRealtime(.8f);
            int hornetPixels = ShellModernPreview.VisiblePixels();
            Debug.Log("COMMAND preview hornet pixels=" + hornetPixels);
            if (hornetPixels < 100) throw new Exception("Hornet preview contains no visible model pixels");
            yield return Capture("02-instant");
            int timber = _shell.Data.Tables.FindMech("tbr");
            InstantAction.Step(_shell.Data, 0, timber - InstantAction.Chassis[0], 0);
            yield return new WaitForSecondsRealtime(.5f);
            int timberPixels = ShellModernPreview.VisiblePixels();
            Debug.Log("COMMAND preview timber pixels=" + timberPixels);
            if (timberPixels < 100) throw new Exception("Timber Wolf preview contains no visible model pixels");
            yield return Capture("02b-timberwolf");
            float yaw = ShellModernPreview.InspectionYaw;
            ulong moving = ShellModernPreview.FrameHash();
            yield return new WaitForSecondsRealtime(.6f);
            float advanced = Mathf.Repeat(yaw - ShellModernPreview.InspectionYaw, 360);
            if (advanced < 4 || advanced > 12 || ShellModernPreview.FrameHash() == moving)
                throw new Exception("Automatic preview rotation did not advance steadily: " + advanced);
            Debug.Log("COMMAND_PREVIEW_AUTOROTATION_PASSED degrees=" + advanced);
            ShellModernPreview.AdjustInspection(0,0);
            ulong still = ShellModernPreview.FrameHash();
            yield return new WaitForSecondsRealtime(.6f);
            if (ShellModernPreview.FrameHash() != still) throw new Exception("Idle preview frame changed without input");
            ShellModernPreview.AdjustInspection(25,0);
            yield return new WaitForSecondsRealtime(.2f);
            ulong rotated = ShellModernPreview.FrameHash();
            if (rotated == still) throw new Exception("Inspection rotation did not redraw the model");
            ShellModernPreview.AdjustInspection(0,-.15f);
            yield return new WaitForSecondsRealtime(.2f);
            ulong zoomed = ShellModernPreview.FrameHash();
            if (zoomed == rotated) throw new Exception("Inspection zoom did not redraw the model");
            yield return new WaitForSecondsRealtime(.6f);
            if (ShellModernPreview.FrameHash() != zoomed) throw new Exception("Adjusted preview did not settle to a stable frame");
            Debug.Log("COMMAND_PREVIEW_STABILITY_PASSED idle, rotate, zoom, settle");

            int naga = _shell.Data.Tables.FindMech("nga");
            InstantAction.Step(_shell.Data, 0, naga - InstantAction.Chassis[0], 0);
            yield return new WaitForSecondsRealtime(.5f);
            int nagaPixels = ShellModernPreview.VisiblePixels();
            Debug.Log("COMMAND preview naga pixels=" + nagaPixels);
            if (nagaPixels < 100) throw new Exception("Naga preview contains no visible model pixels");
            yield return Capture("02c-naga");
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--command-ui-model-check") >= 0)
            {
                File.WriteAllText(Path.Combine(_folder, "passed.txt"), "Model visibility passed: Hornet, Timber Wolf, Naga (render target alpha coverage checked).");
                Debug.Log("COMMAND_MODEL_CHECK_PASSED " + _folder); Application.Quit(0); yield break;
            }
            InstantAction.Step(_shell.Data, 0, 1 - InstantAction.Chassis[0], 0);
            yield return new WaitForSecondsRealtime(.5f);
            _shell.PresentationClick(220, 450);
            yield return AwaitScreen("MissionSettingsScreen");
            _shell.PresentationClick(275, 62);
            yield return new WaitForSecondsRealtime(.25f);
            if (InstantAction.Params.Difficulty != 2) throw new Exception("Presentation difficulty action did not reach native handler");
            yield return Capture("03-mission");
            _shell.PresentationClick(550, 451);
            yield return AwaitScreen("InstantActionScreen");
            _shell.PresentationClick(65, 452);
            yield return AwaitScreen("CustomizingScreen");
            _shell.PresentationClick(88, 125);
            yield return new WaitForSecondsRealtime(.4f);
            if (CustomizingScreen.PresentationSection != 1) throw new Exception("Modern section selector did not reach native MechLab");
            yield return Capture("04-mechlab");
            CustomizingScreen.CatalogView first = null;
            foreach (var row in CustomizingScreen.PresentationCatalog) { first = row; break; }
            if (first == null) throw new Exception("MechLab catalog unexpectedly empty");
            ShellModernUI.FilterLabCatalog(first.Name.ToLowerInvariant());
            if (ShellModernUI.LabFilterMatches < 1) throw new Exception("MechLab case-insensitive search lost its matching item");
            _shell.PresentationClick(first.X, first.Y);
            yield return new WaitForSecondsRealtime(.35f);
            yield return Capture("04a-search-selection");
            ShellModernUI.FilterLabCatalog("");
            _shell.PresentationClick(318, 26);
            yield return new WaitForSecondsRealtime(.4f);
            if (CustomizingScreen.PresentationTab != 5) throw new Exception("Modern catalog tab did not reach native MechLab");
            yield return Capture("04b-equipment");
            _shell.MenuCommand(ShellMenu.CombatVariables);
            yield return AwaitScreen("CombatVariablesScreen");
            yield return Capture("05-settings");
            _shell.CloseHook();
            yield return new WaitForSecondsRealtime(.3f);
            _shell.Dialog("COMMAND UI|Rendered interface check#Ok", null);
            yield return Capture("06-modal");
            File.WriteAllText(Path.Combine(_folder, "passed.txt"), "Rendered UI checks passed: title -> instant action -> native chassis change -> mission difficulty -> mechlab -> settings -> modal.");
            Debug.Log("COMMAND_PRESENTATION_CHECK_PASSED " + _folder);
            Application.Quit(0);
        }
    }
}

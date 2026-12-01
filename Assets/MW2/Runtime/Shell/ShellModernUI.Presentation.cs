using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace MW2.Shell
{
    public static partial class ShellModernUI
    {
        static Texture2D _backdrop, _shade, _verticalShade, _glow;
        static float _entered;
        static string _presented;
        static int _titleFocus;
        static readonly Dictionary<int, float> Hover = new Dictionary<int, float>();
        static readonly Color Surface = new Color32(19, 26, 33, 245), Soft = new Color32(116, 136, 151, 255);
        static readonly string[] TitleNames = { "Campaign", "Free Lance", "Multiplayer", "Instant Action", "Settings" };
        static readonly string[] TitleNotes = { "Lead a unit. Take contracts. Build a reputation.", "Focus on the fighting — the economy is off.", "Take the field with other commanders.", "Assemble the lances, pick the conditions and fight.", "Sound, difficulty and combat simulation settings." };
        static readonly Vector2Int[] TitleTargets = { new Vector2Int(500, 60), new Vector2Int(500, 130), new Vector2Int(500, 210), new Vector2Int(500, 290), new Vector2Int(500, 360) };

        static string ActiveScreen(Mw2Shell s)
        {
            if (s == null) return "";
            var type = s.Hook?.Method.DeclaringType ?? s.Handler?.Method.DeclaringType;
            while (type?.DeclaringType != null && type.Name.StartsWith("<", StringComparison.Ordinal)) type = type.DeclaringType;
            return type?.Name ?? "";
        }

        static bool Hub(string name) => name == "MainMenuScreen" || name == "OfficeScreen" || name == "ComputerScreen" ||
            name == "MechBayScreen" || name == "MechOpsScreen" || name == "DropShipScreen" || name == "MissionCommandScreen";

        static bool OwnsPointer(Mw2Shell s)
        {
            if (s == null || s.FlicRunning || s.LowRes) return false;
            string name = ActiveScreen(s);
            return name == "BriefingScreen" && BriefingScreen.PresentationOpen || name == "ModsScreen" && ModsScreen.IsOpen || name == "RegistrationScreen" && RegistrationScreen.PresentationOpen || name == "CustomizingScreen" && CustomizingScreen.PresentationMain || name == "RepairScreen" && RepairScreen.PresentationMain || HasSpec(name) || name == "DebriefScreen" || name == "SaveLoadScreen" || name == "TitleScreen" || name == "InstantActionScreen" || name == "MissionSettingsScreen" || name == "CombatVariablesScreen" || Hub(name);
        }

        static void ReleasePresentation()
        {
            if (_backdrop != null) UnityEngine.Object.Destroy(_backdrop);
            _backdrop = null; Hover.Clear(); ReleaseEmblems(); ReleasePortraits();
        }

        static string NavigationTitle(int index, string original)
        {
            switch (index) { case 0: return "CAREER"; case 1: return "OPTIONS"; case 2: return "BASE"; case 3: return "HELP"; default: return original; }
        }

        /// <summary>
        /// The type scale of the COMMAND layouts: every requested size snaps to one of a few steps, so the same kind of
        /// text has the same size on every screen (captions 11, small 12, body 14, rows 15, subheads 17, then 20 / 24 / 28).
        /// Sizes above 30 (title and hub artwork) are kept.
        /// </summary>
        static float TypeStep(float size) =>
            size > 30 ? size : size <= 11 ? 11 : size < 12.5f ? 12 : size < 14.5f ? 14 : size < 16 ? 15 :
            size < 18.5f ? 17 : size < 22 ? 20 : size < 26 ? 24 : 28;

        static GUIStyle Type(float size, Color color, bool bold = false, TextAnchor anchor = TextAnchor.MiddleLeft)
            => new GUIStyle(_text) { fontSize = Mathf.RoundToInt(TypeStep(size) * Scale), fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                alignment = anchor, wordWrap = false, normal = { textColor = color } };

        static void Label(Rect r, string text, float size = 17, Color? color = null, bool bold = false, TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            var style = Type(size, color ?? Ink, bold, anchor);
            float measured = style.CalcSize(new GUIContent(text)).x;
            if (measured > r.width && r.width > 0) style.fontSize = Mathf.Max(Mathf.RoundToInt(11 * Scale), Mathf.FloorToInt(style.fontSize * r.width / measured));
            Text(r, text, style);
        }

        static void Line(Vector2 from, Vector2 to, Color color, float width = 1)
        {
            var matrix = GUI.matrix;
            Vector2 d = to - from;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, from);
            Fill(new Rect(from.x, from.y, d.magnitude, width), color);
            GUI.matrix = matrix;
        }

        static void Assets()
        {
            if (_shade == null)
            {
                _shade = new Texture2D(256, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                _verticalShade = new Texture2D(1, 256, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
                _glow = new Texture2D(128, 128, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
                for (int i = 0; i < 256; i++)
                {
                    float u = i / 255f;
                    _shade.SetPixel(i, 0, new Color(.025f, .04f, .05f, Mathf.Lerp(.98f, .05f, Mathf.SmoothStep(0, 1, u))));
                    _verticalShade.SetPixel(0, i, new Color(.02f, .03f, .04f, Mathf.Pow(Mathf.Abs(u - .5f) * 2, 2) * .92f));
                }
                for (int y = 0; y < 128; y++) for (int x = 0; x < 128; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(63.5f, 63.5f)) / 64;
                    _glow.SetPixel(x, y, new Color(.95f, .58f, .18f, Mathf.Pow(Mathf.Max(0, 1 - d), 3) * .22f));
                }
                _shade.Apply(); _verticalShade.Apply(); _glow.Apply();
            }
            if (_backdrop == null)
            {
                var path = Mw2Mods.Resolve("shell/art/hangar.png");
                if (path != null)
                {
                    try
                    {
                        _backdrop = new Texture2D(2, 2, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear };
                        _backdrop.LoadImage(File.ReadAllBytes(path), true);
                    }
                    catch (Exception e) { Debug.LogWarning("COMMAND artwork: " + e.Message); }
                }
            }
        }

        static void Backdrop(bool cinematic)
        {
            Assets();
            var full = new Rect(0, 0, Screen.width, Screen.height);
            Fill(full, Bg);
            if (_backdrop != null)
            {
                float overscan = 1.025f;
                var art = new Rect(-Screen.width * .0125f + Mathf.Sin(Time.unscaledTime * .07f) * 3 * Scale, -Screen.height * .0125f, Screen.width * overscan, Screen.height * overscan);
                var old = GUI.color;
                GUI.color = cinematic ? Color.white : new Color(.3f, .38f, .43f, .23f);
                GUI.DrawTexture(art, _backdrop, ScaleMode.ScaleAndCrop, false);
                GUI.color = old;
            }
            GUI.DrawTexture(full, _shade);
            GUI.DrawTexture(full, _verticalShade);
            if (!cinematic) Fill(full, new Color(.025f, .04f, .05f, .45f));
        }

        static void PanelBox(Rect box, bool accent = false)
        {
            Fill(new Rect(box.x + 3 * Scale, box.y + 5 * Scale, box.width, box.height), new Color(0, 0, 0, .2f));
            Fill(box, Surface);
            Frame(box, new Color(.24f, .31f, .36f, .48f));
            Fill(new Rect(box.x, box.y, box.width, 1), new Color(.5f, .6f, .65f, .12f));
            if (accent) Fill(new Rect(box.x, box.y, 3 * Scale, box.height), Amber);
        }

        static float HoverAmount(Rect box, int id, bool focused = false)
        {
            bool over = box.Contains(Event.current.mousePosition) || focused;
            Hover.TryGetValue(id, out float amount);
            if (Event.current.type == EventType.Repaint)
            {
                amount = Mathf.Lerp(amount, over ? 1 : 0, 1 - Mathf.Exp(-Time.unscaledDeltaTime * 16));
                Hover[id] = amount;
            }
            return amount;
        }

        static bool Action(Rect box, string label, int id, bool primary = false, bool selected = false, bool enabled = true, string note = null)
        {
            float k = Scale, h = HoverAmount(box, id, selected);
            var baseColor = !enabled ? new Color32(26, 33, 39, 255) : primary ? new Color32(211, 151, 63, 255) : new Color32(22, 31, 38, 238);
            if (!enabled) h = 0;
            Fill(new Rect(box.x + 2 * k, box.y + 3 * k, box.width, box.height), new Color(0, 0, 0, .18f));
            Fill(box, Color.Lerp(baseColor, primary ? Amber : new Color32(42, 52, 59, 255), h));
            Frame(box, primary && enabled ? Amber : Color.Lerp(new Color(.28f, .36f, .4f, .45f), Amber, h));
            if (h > .01f && !primary) Fill(new Rect(box.x, box.y, 3 * k, box.height), new Color(Amber.r, Amber.g, Amber.b, h));
            Color ink = !enabled ? Soft : primary ? new Color32(19, 23, 26, 255) : Ink;
            bool compact = box.width < 135 * k;
            if (label == "‹" || label == "›") Chevron(box.center, 6 * k, label == "›", ink, 2 * k);
            else Label(new Rect(box.x + (compact ? 4 : 20) * k, box.y + (note == null ? 0 : -box.height * .13f), box.width - (compact ? 8 : 53) * k, box.height), label, compact ? 14 : 17, ink, primary, compact ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft);
            if (note != null) Label(new Rect(box.x + 20 * k, box.y + box.height * .52f, box.width - 45 * k, box.height * .3f), note, 12, primary ? new Color(.12f, .14f, .16f, .8f) : Muted);
            if (!compact) Chevron(new Vector2(box.xMax - 25 * k, box.center.y), 5 * k, true, primary ? ink : Color.Lerp(Muted, Amber, h), 1.6f * k);
            bool old = GUI.enabled; GUI.enabled = old && enabled;
            bool clicked = GUI.Button(box, GUIContent.none, GUIStyle.none);
            GUI.enabled = old;
            return clicked;
        }

        static void Click(Mw2Shell s, int x, int y) => s.PresentationClick(x, y);

        static void DrawPresentation(Mw2Shell s, string name, Rect r)
        {
            if (_presented != name) { _entered = Time.unscaledTime; _presented = name; Hover.Clear(); _instantStatKey = null; _modScroll = _modDetailScroll = Vector2.zero; _modSelected = 0; }
            bool title = name == "TitleScreen", hub = Hub(name);
            Backdrop(title || hub);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && _popup < 0;
            if (title) { DrawTitle(s); GUI.enabled = enabled; Navigation(s); return; }
            Header(name, s, r);
            var oldColor = GUI.color;
            GUI.color = new Color(oldColor.r, oldColor.g, oldColor.b, Mathf.Clamp01((Time.unscaledTime - _entered) / .22f));
            if (hub) DrawHub(s, name, r);
            else if (name == "InstantActionScreen") DrawInstant(s, r);
            else if (name == "MissionSettingsScreen") DrawMission(s, r);
            else if (name == "CombatVariablesScreen") DrawCombat(s, r);
            else if (name == "SaveLoadScreen") DrawSaveLoad(s, r);
            else if (name == "DebriefScreen") DrawDebrief(s, r);
            else if (name == "ModsScreen" && ModsScreen.IsOpen) DrawMods(s, r);
            else if (name == "RegistrationScreen" && RegistrationScreen.PresentationOpen) DrawRegistration(s, r);
            else if (name == "PersonnelScreen" && PersonnelScreen.PresentationOpen && s.Hook == null) DrawPersonnel(s, r);
            else if (name == "BriefingScreen" && BriefingScreen.PresentationOpen && s.Hook == null) DrawBriefing(s, r);
            else if (name == "CustomizingScreen" && CustomizingScreen.PresentationMain) DrawLab(s, r);
            else if (name == "RepairScreen" && RepairScreen.PresentationMain && s.Hook == null) DrawRepair(s, r);
            else if (s.Hook == null && ScreenSpecs.TryGetValue(name, out var spec)) DrawSpec(s, name, spec, r);
            else
            {
                Workspace(name, r);
                Decorations(name, r);
                if (s.Hook == null) DrawRegions(s, r, false);
                if (s.Hook == null) ShellModernPreview.Draw(s, r);
                DrawTexts(s, r);
                if (s.Hook == null) DrawUncoveredButtons(s, r);
            }
            GUI.color = oldColor;
            Footer(s, false);
            GUI.enabled = enabled;
            Navigation(s);
        }

        static void DrawDebrief(Mw2Shell s, Rect r)
        {
            Workspace("DebriefScreen", r);
            DrawTexts(s, r);
            float k = Scale, y = r.yMax - 63 * k, width = Mathf.Min(260 * k, (r.width - 32 * k) / 3);
            if (Action(new Rect(r.x + 20 * k, y, width, 48 * k),
                ShellFont.Tr(DebriefScreen.ShowingStatistics ? "Debriefing" : "Statistics"), 620)) Click(s, 130, 445);
            if (DebriefScreen.CanSalvage && Action(new Rect(r.center.x - width / 2, y, width, 48 * k),
                ShellFont.Tr("Salvage"), 621)) Click(s, 330, 445);
            if (Action(new Rect(r.xMax - width - 20 * k, y, width, 48 * k),
                ShellFont.Tr(DebriefScreen.ContinueLabel), 622, true, false, DebriefScreen.CanContinue))
                Click(s, DebriefScreen.ContinueClickX, 445);
        }

        static void DrawSaveLoad(Mw2Shell s, Rect r)
        {
            float k = Scale, gap = 24 * k, width = (r.width - gap) * .55f;
            var slots = new Rect(r.x, r.y + 10 * k, width, r.height - 85 * k);
            var detail = new Rect(slots.xMax + gap, slots.y, r.width - width - gap, slots.height);
            PanelBox(slots); PanelBox(detail);
            float rowHeight = (slots.height - 24 * k) / 10;
            for (int i = 0; i < 10; i++)
            {
                bool exists = SaveLoadScreen.SlotExists(i);
                string name = SaveLoadScreen.SlotName(i);
                if (Action(new Rect(slots.x + 12 * k, slots.y + 12 * k + i * rowHeight, slots.width - 24 * k, rowHeight - 4 * k),
                    (i + 1).ToString("00") + "   " + (name.Length > 0 ? name : exists ? "Saved game" : "Empty slot"), 600 + i,
                    false, SaveLoadScreen.SelectedSlot == i, exists || SaveLoadScreen.CanSave))
                    Click(s, 100, 99 + i * 35);
            }
            int selected = SaveLoadScreen.SelectedSlot;
            Label(new Rect(detail.x + 20 * k, detail.y + 20 * k, detail.width - 40 * k, 35 * k), "SAVED GAME", 20, Ink, true);
            if (selected < 0)
                Label(new Rect(detail.x + 20 * k, detail.y + 70 * k, detail.width - 40 * k, 35 * k), "Select a slot", 16, Muted);
            else
            {
                string name = SaveLoadScreen.SlotName(selected);
                var field = new Rect(detail.x + 20 * k, detail.y + 75 * k, detail.width - 40 * k, 40 * k);
                if (SaveLoadScreen.CanSave)
                {
                    // The slot name in the layout's own type (Unity's default field style is a small system font).
                    Fill(field, new Color(0, 0, 0, .3f));
                    Frame(field, GUI.GetNameOfFocusedControl() == "command-save-name" ? Amber : Edge);
                    var fieldStyle = Type(17, Ink, true);
                    fieldStyle.padding = new RectOffset(Mathf.RoundToInt(14 * k), Mathf.RoundToInt(14 * k), 0, 0);
                    GUI.SetNextControlName("command-save-name");
                    string edited = GUI.TextField(field, name, 28, fieldStyle);
                    if (edited != name) SaveLoadScreen.SetSlotName(edited);
                }
                else Label(field, name, 17);
                if (Action(new Rect(detail.x + 20 * k, detail.y + 140 * k, detail.width - 40 * k, 48 * k), "LOAD GAME", 611, true,
                    false, SaveLoadScreen.CanLoad && SaveLoadScreen.SlotExists(selected))) Click(s, 450, 407);
                if (SaveLoadScreen.CanSave && Action(new Rect(detail.x + 20 * k, detail.y + 205 * k, detail.width - 40 * k, 48 * k),
                    "SAVE GAME", 612, false, false, SaveLoadScreen.SlotName(selected).Length > 0)) Click(s, 560, 407);
            }
            if (Action(new Rect(r.x, r.yMax - 63 * k, 180 * k, 48 * k), "Back", 613)) Click(s, 510, 455);
        }

        static void Header(string name, Mw2Shell s, Rect r)
        {
            float k = Scale;
            Fill(new Rect(0, 0, Screen.width, 72 * k), new Color(.025f, .035f, .045f, .85f));
            Fill(new Rect(0, 71 * k, Screen.width, 1), new Color(.4f, .5f, .55f, .22f));
            Fill(new Rect(32 * k, 25 * k, 3 * k, 22 * k), Amber);
            Label(new Rect(46 * k, 19 * k, 275 * k, 22 * k), "MECHWARRIOR 2", 15, Ink, true);
            Label(new Rect(46 * k, 39 * k, 275 * k, 16 * k), "M E R C E N A R I E S", 10, Muted);
            Label(new Rect(r.x, 79 * k, r.width * .7f, 25 * k), ScreenTitle(name).ToUpperInvariant(), 19, Ink, true);
            Label(new Rect(r.xMax - 250 * k, 80 * k, 250 * k, 22 * k), "COMMAND INTERFACE", 10, Muted, false, TextAnchor.MiddleRight);
        }

        static void Footer(Mw2Shell s, bool title)
        {
            float k = Scale, y = Screen.height - 35 * k;
            Fill(new Rect(32 * k, y - 7 * k, Screen.width - 64 * k, 1), new Color(.5f, .6f, .64f, .18f));
            Label(new Rect(34 * k, y, 540 * k, 24 * k), title ? "↑ ↓   SELECT       ENTER   CONFIRM" : "MERCENARIES   /   COMMAND", 11, Muted);
            Label(new Rect(Screen.width - 420 * k, y, 386 * k, 24 * k), "31ST CENTURY   /   MERCENARIES", 11, Muted, false, TextAnchor.MiddleRight);
        }

        static void DrawTitle(Mw2Shell s)
        {
            float k = Scale, x = 64 * k, w = Mathf.Min(440 * k, Screen.width * .4f);
            float enter = Mathf.SmoothStep(0, 1, Mathf.Clamp01((Time.unscaledTime - _entered) / .65f));
            float slide = (1 - enter) * 15 * k;
            Label(new Rect(x, 31 * k, 400 * k, 24 * k), "MW2  /  MERCENARY COMMAND", 11, Muted);
            Fill(new Rect(x, Screen.height * .15f, 38 * k, 3 * k), Amber);
            Label(new Rect(x, Screen.height * .18f, 570 * k, 30 * k), "M E C H W A R R I O R   2", 17, Ink, true);
            Label(new Rect(x - 3 * k + slide, Screen.height * .217f, Mathf.Min(660 * k, Screen.width * .53f), 85 * k), "MERCENARIES", 65, Ink, true);
            Label(new Rect(x, Screen.height * .32f, 570 * k, 30 * k), "WAR IS YOUR JOB.", 15, Amber);
            float y = Screen.height * .41f;
            float row = Mathf.Min(66 * k, (Screen.height - y - 135 * k) / 5);
            var ev = Event.current;
            if (ev.type == EventType.KeyDown && _popup < 0)
            {
                if (ev.keyCode == KeyCode.DownArrow) { _titleFocus = (_titleFocus + 1) % 5; ev.Use(); }
                else if (ev.keyCode == KeyCode.UpArrow) { _titleFocus = (_titleFocus + 4) % 5; ev.Use(); }
                else if (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter)
                { var target = TitleTargets[_titleFocus]; Click(s, target.x, target.y); ev.Use(); }
            }
            for (int i = 0; i < 5; i++)
            {
                var box = new Rect(x + slide, y + row * i, w, row - 6 * k);
                if (ev.type == EventType.MouseMove && box.Contains(ev.mousePosition)) _titleFocus = i;
                if (Action(box, TitleNames[i], 100 + i, i == 0, _titleFocus == i))
                { _titleFocus = i; var target = TitleTargets[i]; Click(s, target.x, target.y); }
            }
            var copy = new GUIStyle(Type(13, Muted)) { wordWrap = true };
            Text(new Rect(x, y + row * 5 + 14 * k, w + 20 * k, 49 * k), TitleNotes[_titleFocus], copy);
            float rx = Screen.width * .66f;
            Line(new Vector2(rx, Screen.height * .82f), new Vector2(rx + 40 * k, Screen.height * .82f), Amber, 2);
            Label(new Rect(rx, Screen.height * .84f, Screen.width * .3f, 25 * k), "ARMOR. FIREPOWER. REPUTATION.", 12, Ink);
            Label(new Rect(rx, Screen.height * .875f, Screen.width * .3f, 25 * k), "YOUR UNIT. YOUR RULES.", 10, Muted);
            var secondary = Type(11, Muted);
            if (GUI.Button(new Rect(x, Screen.height - 91 * k, 180 * k, 25 * k), "LOAD GAME", secondary)) s.MenuCommand(ShellMenu.SaveLoad);
            if (GUI.Button(new Rect(x + 205 * k, Screen.height - 91 * k, 175 * k, 25 * k), "QUIT GAME", secondary)) s.MenuCommand(ShellMenu.FleeToWindows);
            Footer(s, true);
        }

        static string HubLabel(string text)
        {
            switch (text)
            {
                case "BOARD DROP SHIP": return "Board Drop Ship";
                case "TERMINAL": return "Mercenary Terminal";
                case "OFFICE": return "Office";
                case "DUTY ROSTER": return "Duty Roster";
                case "MECH BAY": return "Mech Bay";
                case "STARPORT": return "Starport";
                case "COMPUTER": return "Computer";
                case "STAR CHART": return "Star Chart";
                case "MECH OPS": return "Mech Ops";
                case "MECH FACTORY": return "Mech Factory";
                case "CUSTOMIZE": return "Customize";
                case "ARMS DEALER": return "Arms Dealer";
                case "ABORT CAMPAIGN": return "Abort Campaign";
                case "MISSION COMMAND": return "Mission Command";
                default: return text;
            }
        }

        static void DrawHub(Mw2Shell s, string name, Rect r)
        {
            float k = Scale;
            string subtitle = name == "MainMenuScreen" ? "The next contract starts here." : "Run the unit and prepare for the operation.";
            Label(new Rect(r.x + 24 * k, r.y + 34 * k, r.width * .65f, 36 * k), subtitle, 25, Ink, true);
            Label(new Rect(r.x + 24 * k, r.y + 80 * k, r.width * .65f, 24 * k), "CHOOSE A DESTINATION", 11, Muted);
            var controls = new List<(ShellRegions.Entry entry, string label, bool enabled)>();
            foreach (var regions in s.Surface.DisplayRegions) foreach (var row in regions.DisplayEntries)
            {
                if (!row.enabled) continue;
                string label = ButtonAt(s, row.entry);
                if (string.IsNullOrWhiteSpace(label)) continue;
                bool duplicate = controls.Exists(c => c.entry.X0 == row.entry.X0 && c.entry.Y0 == row.entry.Y0);
                if (!duplicate) controls.Add((row.entry, HubLabel(label), true));
            }
            int columns = controls.Count > 4 ? 2 : 1;
            float width = Mathf.Min(r.width * .64f, 800 * k), gap = 14 * k;
            float cell = (width - gap * (columns - 1)) / columns;
            for (int i = 0; i < controls.Count; i++)
            {
                var c = controls[i];
                var box = new Rect(r.x + 24 * k + i % columns * (cell + gap), r.y + 126 * k + i / columns * 91 * k, cell, 76 * k);
                if (Action(box, c.label, 200 + i, i == 0, false, c.enabled, "Open section"))
                    Click(s, (c.entry.X0 + c.entry.X1) / 2, (c.entry.Y0 + c.entry.Y1) / 2);
            }
            if (!s.Career.Registered && name == "MainMenuScreen")
                Label(new Rect(r.x + 24 * k, r.yMax - 90 * k, r.width * .7f, 36 * k), "Register a pilot at the terminal first.", 14, Amber);
        }

        static void DrawInstant(Mw2Shell s, Rect r)
        {
            float k = Scale, gap = 22 * k, leftW = r.width * .39f;
            var left = new Rect(r.x, r.y + 10 * k, leftW, r.height - 92 * k);
            var right = new Rect(left.xMax + gap, left.y, r.width - leftW - gap, left.height);
            PanelBox(left); PanelBox(right);
            Label(new Rect(left.x + 24 * k, left.y + 18 * k, left.width - 48 * k, 32 * k), "LANCE ROSTER", 20, Ink, true);
            float rowH = Mathf.Min(72 * k, (left.height - 155 * k) / 6);
            for (int i = 0; i < 6; i++)
            {
                float y = left.y + 91 * k + i * rowH + (i >= 3 ? 31 * k : 0);
                if (i == 0 || i == 3) Label(new Rect(left.x + 24 * k, y - 29 * k, left.width - 48 * k, 20 * k), i == 0 ? "YOUR UNIT" : "ENEMY", 10, i == 0 ? Amber : Soft);
                int c = InstantAction.Chassis[i];
                string label = c == -1 ? "Empty slot" : c == -2 ? "Random mech" : s.Data.Tables.MechName(c);
                string note = c < 0 ? (i == 0 ? "Pick a BattleMech" : "Click to choose") : s.Data.Tables.Mech(c).Tons + " T  /  " + (i == 0 ? "Your mech" : i < 3 ? "Ally" : "Enemy lance");
                var box = new Rect(left.x + 14 * k, y, left.width - 28 * k, rowH - 8 * k);
                if (Action(box, (i + 1).ToString("00") + "   " + label, 300 + i, false, InstantAction.Selected == i, true, note))
                {
                    int ny = i < 3 ? 54 + i * 44 : 268 + (i - 3) * 44;
                    Click(s, 80, ny + 5);
                }
            }
            int selected = InstantAction.Chassis[InstantAction.Selected];
            string mech = selected < 0 ? "BATTLEMECH SELECTION" : s.Data.Tables.MechName(selected).ToUpperInvariant();
            Label(new Rect(right.x + 26 * k, right.y + 18 * k, right.width - 52 * k, 34 * k), mech, 24, Ink, true);
            Label(new Rect(right.x + 27 * k, right.y + 54 * k, right.width - 54 * k, 21 * k), selected < 0 ? "CHANGE THE CHASSIS WITH THE ARROWS BELOW" : s.Data.Tables.Mech(selected).Tons + " TONS   /   COMBAT PLATFORM", 11, Amber);
            InstantMetrics(s, new Rect(right.x + 28 * k, right.y + 89 * k, right.width - 56 * k, 49 * k));
            var stage = new Rect(right.x + 20 * k, right.y + 149 * k, right.width - 40 * k, Mathf.Max(100 * k, right.height - 313 * k));
            GUI.DrawTexture(new Rect(stage.center.x - stage.width * .4f, stage.y + stage.height * .1f, stage.width * .8f, stage.height), _glow);
            ModelStage(stage);
            ShellModernPreview.Showcase(s, stage);
            ShellModernPreview.Inspect(stage);
            if (selected < 0) Label(stage, selected == -2 ? "?" : "+", 100, new Color(.45f, .55f, .6f, .3f), false, TextAnchor.MiddleCenter);
            float cy = right.yMax - 148 * k, bw = 63 * k;
            Label(new Rect(right.x + 26 * k, cy, 150 * k, 20 * k), "CHASSIS", 10, Soft);
            if (Action(new Rect(right.x + 24 * k, cy + 27 * k, bw, 42 * k), "‹", 320)) Click(s, 470, 219);
            if (Action(new Rect(right.xMax - 24 * k - bw, cy + 27 * k, bw, 42 * k), "›", 321)) Click(s, 565, 219);
            Label(new Rect(right.x + 96 * k, cy + 27 * k, right.width - 192 * k, 42 * k), selected < 0 ? "Choose a mech" : s.Data.Tables.MechName(selected), 17, Ink, false, TextAnchor.MiddleCenter);
            cy += 82 * k;
            if (Action(new Rect(right.x + 24 * k, cy, bw, 40 * k), "‹", 322)) Click(s, 470, 289);
            if (Action(new Rect(right.xMax - 24 * k - bw, cy, bw, 40 * k), "›", 323)) Click(s, 565, 289);
            string variant = InstantAction.VariantOn[InstantAction.Selected] && InstantAction.Variants[InstantAction.Selected].Count > 0
                ? InstantAction.Variants[InstantAction.Selected][Mathf.Clamp(InstantAction.VariantIndex[InstantAction.Selected], 0, InstantAction.Variants[InstantAction.Selected].Count - 1)] : "Standard configuration";
            Label(new Rect(right.x + 96 * k, cy, right.width - 192 * k, 40 * k), variant, 13, Muted, false, TextAnchor.MiddleCenter);
            float bottom = r.yMax - 63 * k;
            if (Action(new Rect(r.x, bottom, 125 * k, 48 * k), "Back", 330)) Click(s, 550, 451);
            if (Action(new Rect(r.x + 139 * k, bottom, 148 * k, 48 * k), "Mech Lab", 331)) Click(s, 65, 452);
            if (Action(new Rect(r.x + 301 * k, bottom, 215 * k, 48 * k), "Mission conditions", 332)) Click(s, 220, 450);
            if (Action(new Rect(r.xMax - 265 * k, bottom, 265 * k, 48 * k), "LAUNCH OPERATION", 333, true)) Click(s, 500, 405);
        }

        static void DrawMission(Mw2Shell s, Rect r)
        {
            float k = Scale, width = Mathf.Min(r.width - 64 * k, 1050 * k), x = r.x + (r.width - width) / 2;
            var box = new Rect(x, r.y + 30 * k, width, r.height - 120 * k);
            PanelBox(box);
            Label(new Rect(x + 32 * k, box.y + 24 * k, width - 64 * k, 45 * k), "OPERATION CONDITIONS", 29, Ink, true);
            Label(new Rect(x + 33 * k, box.y + 77 * k, width - 66 * k, 30 * k), "Set up the battle before the drop.", 15, Muted);
            string[][] labels = { new[] { "Easy", "Medium", "Hard" }, new[] { "Destroy", "Defend", "Recon" } };
            for (int group = 0; group < 2; group++)
            {
                float y = box.y + 137 * k + group * 115 * k;
                Label(new Rect(x + 32 * k, y, width - 64 * k, 22 * k), group == 0 ? "DIFFICULTY" : "MISSION TYPE", 11, Soft);
                float cell = (width - 92 * k) / 3;
                for (int i = 0; i < 3; i++)
                {
                    bool selected = (group == 0 ? InstantAction.Params.Difficulty : InstantAction.Params.Type) == i + 1;
                    if (Action(new Rect(x + 32 * k + i * (cell + 14 * k), y + 34 * k, cell, 53 * k), labels[group][i], 400 + group * 3 + i, false, selected))
                        Click(s, group == 0 ? 210 + i * 65 : 220 + i * 89, group == 0 ? 62 : 105);
                }
            }
            float py = box.y + 369 * k;
            Label(new Rect(x + 32 * k, py, width - 64 * k, 22 * k), "PLANET", 11, Soft);
            string planet = InstantAction.Params.Planet;
            if (string.IsNullOrEmpty(planet)) planet = s.Data.Tables.Instant.Planets[0].Name;
            if (Action(new Rect(x + 32 * k, py + 34 * k, width - 64 * k, 56 * k), planet, 410, false, false, true, null)) Click(s, 232, 142);
            if (Action(new Rect(x, r.yMax - 63 * k, 240 * k, 48 * k), "Back to the lances", 411, true)) Click(s, 550, 451);
        }

        static void DrawCombat(Mw2Shell s, Rect r)
        {
            float k = Scale, gap = 24 * k, width = (r.width - gap) / 2;
            var left = new Rect(r.x, r.y + 16 * k, width, r.height - 94 * k);
            var right = new Rect(left.xMax + gap, left.y, width, left.height);
            PanelBox(left); PanelBox(right);
            Label(new Rect(left.x + 26 * k, left.y + 24 * k, width - 52 * k, 30 * k), "SOUND AND DIFFICULTY", 22, Ink, true);
            Label(new Rect(right.x + 26 * k, right.y + 24 * k, width - 52 * k, 30 * k), "GRAPHICS AND EFFECTS", 22, Ink, true);
            string[] volumes = { "Music", "Sound effects", "Voices" };
            int[] offsets = { 12, 4, 8 };
            for (int i = 0; i < 3; i++)
            {
                float y = left.y + 96 * k + i * 87 * k;
                int value = BitConverter.ToInt32(CombatVariablesScreen.Sound, offsets[i]);
                Label(new Rect(left.x + 27 * k, y, width - 110 * k, 25 * k), volumes[i], 16);
                Label(new Rect(left.xMax - 85 * k, y, 55 * k, 25 * k), Mathf.RoundToInt(value / 65536f * 100) + "%", 13, Amber, false, TextAnchor.MiddleRight);
                var track = new Rect(left.x + 28 * k, y + 38 * k, width - 56 * k, 18 * k);
                var railStyle = new GUIStyle { fixedHeight = 18 * k };
                var thumbStyle = new GUIStyle { fixedWidth = 14 * k, fixedHeight = 18 * k };
                float f = Mathf.Clamp01(GUI.HorizontalSlider(track, value / 65536f, 0, 1, railStyle, thumbStyle));
                Fill(new Rect(track.x, track.center.y - 2 * k, track.width, 4 * k), Edge);
                Fill(new Rect(track.x, track.center.y - 2 * k, track.width * f, 4 * k), Amber);
                var knob = new Rect(track.x + (track.width - 12 * k) * f, track.center.y - 6 * k, 12 * k, 12 * k);
                Fill(knob, Ink); Frame(knob, Amber);
                int changed = Mathf.RoundToInt(f * 65536);
                if (changed != value)
                {
                    Buffer.BlockCopy(BitConverter.GetBytes(changed), 0, CombatVariablesScreen.Sound, offsets[i], 4);
                    if (offsets[i] == 4) ShellSound.MasterVolume = changed;
                }
            }
            string[] levels = { "Easy", "Medium", "Hard" };
            float dy = left.y + 380 * k;
            Label(new Rect(left.x + 27 * k, dy, width - 54 * k, 22 * k), "DIFFICULTY", 11, Soft);
            if (Action(new Rect(left.x + 25 * k, dy + 33 * k, width - 50 * k, 48 * k), levels[Mathf.Clamp(CombatVariablesScreen.Difficulty[5], 0, 2)], 500)) Click(s, 423, 204);
            if (Action(new Rect(left.x + 25 * k, dy + 95 * k, width - 50 * k, 48 * k), "Mech heat: " + (CombatVariablesScreen.Difficulty[4] == 0 ? "off" : "on"), 501)) Click(s, 423, 228);
            string[] names = { "Object textures", "Terrain textures", "Detail", "Object density", "Volumetric explosions", "Particles", "Lights", "Shadows" };
            int[] word = { 20, 24, 28, 32, 36, 40, 44, 48 }, nativeY = { 240, 257, 274, 291, 308, 342, 359, 376 };
            float row = Mathf.Min(58 * k, (right.height - 105 * k) / 8);
            for (int i = 0; i < names.Length; i++)
            {
                var box = new Rect(right.x + 24 * k, right.y + 84 * k + i * row, width - 48 * k, row - 5 * k);
                bool on = BitConverter.ToInt32(CombatVariablesScreen.Sound, word[i]) != 0;
                Fill(box, i % 2 == 0 ? new Color(1, 1, 1, .025f) : Color.clear);
                Label(new Rect(box.x + 10 * k, box.y, box.width - 138 * k, box.height), names[i], 14);
                var button = new Rect(box.xMax - 120 * k, box.y + 5 * k, 110 * k, box.height - 10 * k);
                if (Action(button, i == 2 || i == 3 ? on ? "High" : "Low" : on ? "On" : "Off", 510 + i, false, on)) Click(s, 423, nativeY[i] + 5);
            }
            Label(new Rect(r.x + 255 * k, r.yMax - 61 * k, r.width - 255 * k, 48 * k), "Settings are saved on exit. Escape — go back.", 12, Muted);
            if (Action(new Rect(r.x, r.yMax - 63 * k, 232 * k, 48 * k), "SAVE AND EXIT", 520, true)) s.CloseHook();
        }

        static void ArmorRegion(Rect box, string label, bool enabled, bool hover, bool selected)
        {
            float k = Scale, cut = Mathf.Min(13 * k, box.width * .18f);
            Color stroke = selected || hover ? Amber : new Color(.36f, .46f, .52f, .7f);
            var corners = new[] { new Vector2(box.x + cut, box.y), new Vector2(box.xMax - cut, box.y),
                new Vector2(box.xMax, box.y + cut), new Vector2(box.xMax, box.yMax - cut),
                new Vector2(box.xMax - cut, box.yMax), new Vector2(box.x + cut, box.yMax),
                new Vector2(box.x, box.yMax - cut), new Vector2(box.x, box.y + cut) };
            Fill(new Rect(box.x + cut, box.y, box.width - 2 * cut, box.height), new Color(.13f, .18f, .21f, selected ? .9f : .6f));
            Fill(new Rect(box.x, box.y + cut, box.width, Mathf.Max(0, box.height - 2 * cut)), new Color(.13f, .18f, .21f, selected ? .9f : .6f));
            for (int i = 0; i < corners.Length; i++) Line(corners[i], corners[(i + 1) % corners.Length], stroke);
            if (box.height > 90 * k)
            {
                float yy = box.y + box.height * .27f;
                Line(new Vector2(box.x + 9 * k, yy), new Vector2(box.xMax - 9 * k, yy), new Color(.5f, .6f, .65f, .15f));
                Line(new Vector2(box.x + 9 * k, box.yMax - 18 * k), new Vector2(box.xMax - 9 * k, box.yMax - 18 * k), new Color(.5f, .6f, .65f, .15f));
                Fill(new Rect(box.x + 10 * k, box.y + 12 * k, 16 * k, 2 * k), selected ? Amber : Edge);
            }
            Label(new Rect(box.x + 5 * k, box.y + 5 * k, box.width - 10 * k, box.height - 10 * k), label, 13, enabled ? Ink : Soft, false, TextAnchor.MiddleCenter);
        }

        static void Workspace(string name, Rect r)
        {
            float k = Scale;
            PanelBox(new Rect(r.x, r.y + 3 * k, r.width, r.height - 7 * k));
            if (name == "CustomizingScreen" || name == "SalvageScreen")
            {
                Fill(Map(r, 3, 48, 240, 375), new Color(0, 0, 0, .15f));
                Fill(Map(r, 250, 82, 195, 285), new Color(0, 0, 0, .12f));
                Fill(Map(r, 450, 82, 183, 285), new Color(0, 0, 0, .12f));
                Fill(Map(r, 249, 85, .6f, 280), new Color(.6f, .7f, .75f, .15f));
                Fill(Map(r, 445, 85, .6f, 280), new Color(.6f, .7f, .75f, .15f));
            }
        }

        public static void Modal(string[] lines, bool yesNo, Action<int> close)
        {
            Styles(); Assets();
            float k = Scale, width = Mathf.Min(560 * k, Screen.width - 48 * k), height = 285 * k;
            var box = new Rect((Screen.width - width) / 2, (Screen.height - height) / 2, width, height);
            Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, .75f));
            PanelBox(box, true);
            Label(new Rect(box.x + 30 * k, box.y + 22 * k, width - 60 * k, 35 * k), yesNo ? "CONFIRMATION" : "NOTICE", 21, Ink, true);
            string content = string.Join("\n", Array.FindAll(lines, line => !string.IsNullOrEmpty(line)));
            var style = Type(17, Ink); style.wordWrap = true;
            Text(new Rect(box.x + 30 * k, box.y + 78 * k, width - 60 * k, 110 * k), content, style);
            float buttonW = yesNo ? (width - 74 * k) / 2 : width - 60 * k;
            if (Action(new Rect(box.x + 30 * k, box.yMax - 72 * k, buttonW, 45 * k), yesNo ? "CONFIRM" : "OK", 900, true)) close(0);
            if (yesNo && Action(new Rect(box.x + 44 * k + buttonW, box.yMax - 72 * k, buttonW, 45 * k), "CANCEL", 901)) close(1);
        }
    }
}

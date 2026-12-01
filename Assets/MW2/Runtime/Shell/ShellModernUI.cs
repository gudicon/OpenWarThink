using System;
using System.Collections.Generic;
using System.IO;
using MW2.Formats;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>Optional, resolution independent shell presentation, selected by shell/modern-ui.json.</summary>
    public static partial class ShellModernUI
    {
        static bool _loaded, _enabled;
        static readonly Dictionary<string, string> Buttons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static readonly Color Bg = new Color32(12, 17, 23, 255), Panel = new Color32(22, 29, 37, 255),
            Edge = new Color32(48, 59, 70, 255), Ink = new Color32(233, 237, 240, 255),
            Muted = new Color32(143, 158, 172, 255), Amber = new Color32(244, 180, 78, 255);
        static GUIStyle _text, _button, _small, _heading;
        static Font _font, _systemFont;
        /// <summary>The mod's own font ("font" of shell/modern-ui.json: a .ttf or .otf beside it), loaded from the file.</summary>
        static Font _modFont;
        static int _size, _popup = -1;
        static Rect _popupRect;
        static Vector2 _navigationScroll;
        static bool _navigationPointerHeld;
        static string _screenName;
        static float Scale => Mathf.Clamp(Mathf.Min(Screen.height / 900f, Screen.width / 1200f), 0.5f, 2.5f);

        public static bool Enabled
        {
            get
            {
                if (!_loaded)
                {
                    _loaded = true;
                    Mw2Mods.Changed -= Reload;
                    Mw2Mods.Changed += Reload;
                    var path = Mw2Mods.Resolve("shell/modern-ui.json");
                    try
                    {
                        if (path != null && MiniJson.Parse(File.ReadAllText(path), true) is Dictionary<string, object> root)
                        {
                            _enabled = !root.TryGetValue("enabled", out var enabled) || !(enabled is bool on) || on;
                            if (root.TryGetValue("buttons", out var labels) && labels is Dictionary<string, object> buttons)
                                // The mod's labels are English; a language mod translates them as the game's own texts.
                                foreach (var pair in buttons) if (pair.Value is string value) Buttons[pair.Key] = ShellFont.Tr(value);
                            if (root.TryGetValue("font", out var fontName) && fontName is string fontFile && fontFile.Length > 0)
                            {
                                string fontPath = Mw2Mods.Resolve("shell/" + fontFile.Replace('\\', '/'));
                                // A path makes Font read the file itself (a dynamic font of any size).
                                if (fontPath != null) _modFont = new Font(Path.GetFullPath(fontPath)) { name = Path.GetFileNameWithoutExtension(fontPath) };
                                Debug.Log("MW2 COMMAND UI: font " + (fontPath ?? fontFile + " not found"));
                            }
                            Debug.Log("MW2 COMMAND UI: " + (_enabled ? "active" : "disabled") + " (" + path + ")");
                        }
                    }
                    catch (Exception e) { Debug.LogWarning("COMMAND UI: " + e.Message); _enabled = false; }
                }
                return _enabled;
            }
        }

        static void Reload()
        {
            ReleasePresentation(); ShellModernPreview.Clear(); _loaded = false; _enabled = false; Buttons.Clear(); _popup = -1;
            if (_modFont != null) UnityEngine.Object.Destroy(_modFont);
            _modFont = null; _font = null; _text = null;
        }

        public static Rect ContentRect()
        {
            float k = Scale, margin = 32 * k;
            return new Rect(margin, 110 * k, Screen.width - 2 * margin, Screen.height - 150 * k);
        }

        public static bool HasMouse()
        {
            var m = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            // Keep the dismissing press captured until release; the shell polls input before OnGUI.
            if (!Input.GetMouseButton(0) && !Input.GetMouseButton(1)) _navigationPointerHeld = false;
            if (_popup >= 0 && (Input.GetMouseButton(0) || Input.GetMouseButton(1))) _navigationPointerHeld = true;
            return OwnsPointer(Mw2Shell.Instance) || m.y < 100 * Scale || _popup >= 0 || _navigationPointerHeld;
        }

        /// <summary>
        /// The font for the port's own IMGUI pages (Options, scenario editor) under COMMAND UI: the mod's font, or the
        /// system font when the mod has none or a language mod needs letters the mod's font lacks (whole pages cannot
        /// switch font per string the way <see cref="Text"/> does). Null without COMMAND UI: the pages keep their font.
        /// </summary>
        public static Font LookFont
        {
            get
            {
                if (!Enabled) return null;
                if (_systemFont == null) _systemFont = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial", "DejaVu Sans" }, 20);
                if (_modFont == null) return _systemFont;
                if (ShellFont.Translate != null && !(_modFont.HasCharacter((char)0x0416) && _modFont.HasCharacter((char)0x00e4))) return _systemFont;
                return _modFont;
            }
        }

        static void Styles()
        {
            int size = Mathf.RoundToInt(17 * Scale);
            if (_text != null && size == _size) return;
            _size = size;
            if (_systemFont == null) _systemFont = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial", "DejaVu Sans" }, 20);
            if (_font == null) _font = _modFont != null ? _modFont : _systemFont;
            _text = new GUIStyle(GUI.skin.label)
            {
                font = _font, fontSize = size, richText = false, alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(0, 0, 0, 0), clipping = TextClipping.Clip,
                normal = { textColor = Ink, background = null }
            };
            _small = new GUIStyle(_text) { fontSize = Mathf.RoundToInt(12 * Scale), normal = { textColor = Muted } };
            _heading = new GUIStyle(_text) { fontSize = Mathf.RoundToInt(30 * Scale), fontStyle = FontStyle.Bold };
            _button = new GUIStyle(_text) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _button.hover.textColor = Amber;
            _button.active.textColor = Amber;
            _button.onNormal.textColor = Amber;
        }

        static void Fill(Rect r, Color color)
        {
            var old = GUI.color;
            color.a *= old.a;
            GUI.color = color;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        static void Frame(Rect r, Color color)
        {
            Fill(new Rect(r.x, r.y, r.width, 1), color); Fill(new Rect(r.x, r.yMax - 1, r.width, 1), color);
            Fill(new Rect(r.x, r.y, 1, r.height), color); Fill(new Rect(r.xMax - 1, r.y, 1, r.height), color);
        }

        static Rect Map(Rect r, float x, float y, float w, float h) =>
            new Rect(r.x + x * r.width / 640, r.y + y * r.height / 480, w * r.width / 640, h * r.height / 480);

        static void Text(Rect r, string value, GUIStyle style = null)
        {
            style ??= _text;
            // A text with letters the mod's font lacks (Bank Gothic has no Cyrillic for a language mod) takes the system font.
            if (_modFont != null && style.font == _modFont && !string.IsNullOrEmpty(value))
                foreach (char c in value)
                    if (c > '~' && !_modFont.HasCharacter(c)) { style = new GUIStyle(style) { font = _systemFont }; break; }
            GUI.Label(r, value, style);
        }

        static string ScreenTitle(string name)
        {
            switch (name)
            {
                case "TitleScreen": return "Main Menu";
                case "CombatVariablesScreen": return "Game Settings";
                case "ComputerScreen": return "Computer";
                case "MechOpsScreen": return "Mech Ops";
                case "MissionSettingsScreen": return "Mission Settings";
                case "DutyRosterScreen": return "Duty Roster";
                case "MissionCommandScreen": return "Mission Command";
                case "SalvageScreen": return "Salvage";
                case "MainMenuScreen": return "Hangar";
                case "OfficeScreen": return "Office";
                case "InstantActionScreen": return "Instant Action";
                case "CustomizingScreen":
                case "MechLabScreen": return "Customize";
                case "MechBayScreen": return "Mech Bay";
                case "ContractsScreen": return "Contracts";
                case "PersonnelScreen": return "Personnel";
                case "InventoryScreen": return "Inventory";
                case "FinanceScreen":
                case "FinancialScreen": return "Financial";
                case "SaveLoadScreen": return "Save / Load";
                case "RegistrationScreen": return "Mercenary Registration";
                case "DropShipScreen":
                case "DropshipScreen": return "Drop Ship";
                case "BriefingScreen": return "Briefing";
                case "DebriefScreen": return "Debriefing";
                case "RepairScreen": return "Repair and Rearm";
                case "ArmsDealerScreen":
                case "ArmsMerchantScreen": return "Arms Dealer";
                case "MechFactoryScreen": return "Mech Factory";
                case "WeaponGroupingScreen":
                case "WeaponsGroupingScreen": return "Weapon Groups";
                case "NewsTerminalScreen":
                case "NewsScreen": return "News";
                default: return ShellFont.Tr(name.Replace("Screen", "").Replace("Tick", ""));
            }
        }

        public static void Draw(Mw2Shell s)
        {
            Styles();
            float k = Scale;
            var r = ContentRect();
            var screenType = s.Hook?.Method.DeclaringType ?? s.Handler?.Method.DeclaringType;
            while (screenType?.DeclaringType != null && screenType.Name.StartsWith("<", StringComparison.Ordinal)) screenType = screenType.DeclaringType;
            if (screenType == null)
            {
                // Between two screens no handler runs while the previous picture and its click regions are still up:
                // the backdrop and the last screen's frame only, never its regions as bare boxes.
                Backdrop(false);
                Header(_screenName ?? "MainMenuScreen", s, r);
                Footer(s, false);
                return;
            }
            string name = screenType.Name;
            if (name != _screenName) { _popup = -1; _screenName = name; }
            DrawPresentation(s, name, r);
        }

        static void Hero(Rect r)
        {
            float k = Scale;
            float width = r.width * .59f;
            var left = new Rect(r.x + 30 * k, r.y, width - 55 * k, r.height);
            Fill(new Rect(left.x, r.y + r.height * .19f, 40 * k, 3 * k), Amber);
            Text(new Rect(left.x, r.y + r.height * .24f, left.width, 28 * k), "THE UNIT AWAITS ORDERS", _small);
            var hero = new GUIStyle(_heading) { fontSize = Mathf.RoundToInt(54 * k), wordWrap = true };
            Text(new Rect(left.x, r.y + r.height * .31f, left.width, 150 * k), "Your unit.\nYour rules.", hero);
            var copy = new GUIStyle(_text) { wordWrap = true, normal = { textColor = Muted } };
            Text(new Rect(left.x, r.y + r.height * .65f, left.width * .9f, 84 * k),
                "Take contracts. Build your BattleMech.\nDecide what the next victory is worth.", copy);
            Text(new Rect(left.x, r.y + r.height * .89f, left.width, 25 * k), "01 / CAMPAIGN       02 / FREE LANCE       03 / COMBAT", _small);
        }

        static string ButtonAt(Mw2Shell s, ShellRegions.Entry e)
        {
            if (!string.IsNullOrWhiteSpace(e.Label)) return ShellFont.Tr(e.Label.TrimStart('<'));
            string label = null;
            float best = 0;
            foreach (var a in s.Anims.DisplayItems)
            {
                if (a.Has(ShellAnim.Hidden | ShellAnim.Dead) || !Buttons.TryGetValue(a.Name, out var text)) continue;
                float overlap = Mathf.Max(0, Mathf.Min(e.X1, a.X + a.W) - Mathf.Max(e.X0, a.X)) *
                    Mathf.Max(0, Mathf.Min(e.Y1, a.Y + a.H) - Mathf.Max(e.Y0, a.Y));
                if (overlap >= best && overlap > 0) { best = overlap; label = text; }
            }
            return label;
        }

        static void DrawRegions(Mw2Shell s, Rect r, bool title)
        {
            int index = 0;
            foreach (var regions in s.Surface.DisplayRegions)
                foreach (var row in regions.DisplayEntries)
                {
                    var e = row.entry;
                    var label = ButtonAt(s, e);
                    if (!row.enabled)
                    {
                        bool duplicate = false;
                        foreach (var other in regions.DisplayEntries)
                            if (other.enabled && other.entry.X0 == e.X0 && other.entry.Y0 == e.Y0 && other.entry.X1 == e.X1 && other.entry.Y1 == e.Y1) duplicate = true;
                        if (duplicate) continue;
                    }
                    if (string.IsNullOrWhiteSpace(label))
                    {
                        bool hasText = false;
                        foreach (var run in s.Surface.DisplayTexts)
                            if (run.X >= e.X0 && run.X <= e.X1 && run.Y >= e.Y0 && run.Y <= e.Y1) hasText = true;
                        if (!hasText) continue;
                        label = "";
                    }
                    var box = Map(r, e.X0, e.Y0, e.X1 - e.X0 + 1, e.Y1 - e.Y0 + 1);
                    box.x += 2; box.y += 2; box.width -= 4; box.height -= 4;
                    bool hover = row.enabled && box.Contains(Event.current.mousePosition);
                    // Disabled duplicate title regions share their rectangle with the five active regions.
                    if (title && !row.enabled) continue;
                    bool selected = false;
                    foreach (var a in s.Anims.DisplayItems)
                        if (!a.Has(ShellAnim.Hidden | ShellAnim.Dead) && a.Frame == 1 && Buttons.TryGetValue(a.Name, out var text) && text == label &&
                            a.X < e.X1 && a.X + a.W > e.X0 && a.Y < e.Y1 && a.Y + a.H > e.Y0) selected = true;
                    bool bodyPart = (ActiveScreen(s) == "CustomizingScreen" || ActiveScreen(s) == "SalvageScreen") && e.X0 < 240 && e.Y0 >= 100 && e.Y1 <= 355;
                    if (bodyPart) { ArmorRegion(box, label, row.enabled, hover, selected); continue; }
                    Fill(box, hover ? new Color32(40, 45, 49, 255) : Panel);
                    Frame(box, hover || selected ? Amber : Edge);
                    if (hover) Fill(new Rect(box.x, box.y, 3 * Scale, box.height), Amber);
                    var style = new GUIStyle(_button) { normal = { textColor = row.enabled ? Ink : Muted } };
                    if (title)
                    {
                        index++;
                        float pad = 18 * Scale;
                        Text(new Rect(box.x + pad, box.y, 32 * Scale, box.height), index.ToString("00"), _small);
                        style.alignment = TextAnchor.MiddleLeft;
                        style.fontSize = Mathf.RoundToInt(21 * Scale);
                        Text(new Rect(box.x + pad + 40 * Scale, box.y + box.height * .16f, box.width - pad - 55 * Scale, box.height * .4f), label, style);
                        string[] notes = { "Contracts, economy and the growth of your unit", "Service without managing the finances", "Battles against other commanders", "Pick a mech and drop at once", "Sound, difficulty and game settings" };
                        Text(new Rect(box.x + pad + 40 * Scale, box.y + box.height * .56f, box.width - pad - 52 * Scale, box.height * .25f), notes[Mathf.Min(index - 1, 4)], _small);
                    }
                    else
                    {
                        style.fontSize = Mathf.Clamp(Mathf.RoundToInt(box.height * .3f), Mathf.RoundToInt(10 * Scale), _size);
                        Text(new Rect(box.x + 5, box.y + 1, box.width - 10, box.height - 2), label, style);
                    }
                }
        }

        static void Decorations(string name, Rect r)
        {
            if (name == "RegistrationScreen")
            {
                Text(Map(r, 36, 36, 550, 42), "NEW COMMANDER", _heading);
                Text(Map(r, 36, 92, 550, 28), "Type the pilot name and press Enter, then name the unit.", _text);
                Text(Map(r, 35, 307, 270, 30), "Pilot name");
                Text(Map(r, 35, 345, 270, 30), "Unit name");
                Frame(Map(r, 320, 303, 285, 31), Edge);
                Frame(Map(r, 320, 341, 285, 31), Edge);
            }
            if (name == "InstantActionScreen")
            {
                Text(Map(r, 32, 15, 350, 26), "YOUR UNIT", _small);
                Text(Map(r, 32, 237, 350, 26), "ENEMY", _small);
                Text(Map(r, 428, 178, 190, 18), "CHASSIS  /  PREVIOUS — NEXT", _small);
                Text(Map(r, 428, 244, 190, 18), "CONFIGURATION VARIANT", _small);
            }
            if (name == "MissionSettingsScreen")
            {
                Text(Map(r, 28, 55, 145, 35), "Difficulty");
                Text(Map(r, 28, 92, 145, 35), "Objective");
                Text(Map(r, 28, 127, 145, 35), "Planet →");
                Frame(Map(r, 188, 127, 92, 35), Edge);
            }
            if (name == "MechFactoryScreen")
            {
                Text(Map(r, 250, 60, 190, 26), "MARKET", _small);
                Text(Map(r, 455, 60, 175, 26), "YOUR UNIT", _small);
            }
        }

        static void DrawSettings(Rect r)
        {
            Text(Map(r, 28, 18, 580, 35), "SOUND AND COMBAT CONDITIONS", _heading);
            Text(Map(r, 28, 58, 570, 26), "Click a value to change it. Escape — save and go back.", _small);
            string[] volumes = { "Music", "Effects", "Voice" };
            int[] offsets = { 12, 4, 8 };
            for (int i = 0; i < 3; i++)
            {
                float y = 113 + 24 * i;
                Text(Map(r, 28, y - 1, 250, 21), volumes[i]);
                var track = Map(r, 335, y + 8, 285, 4);
                Fill(track, Edge);
                float value = Mathf.Clamp01(BitConverter.ToInt32(CombatVariablesScreen.Sound, offsets[i]) / 65536f);
                Fill(new Rect(track.x, track.y, track.width * value, track.height), Amber);
                Fill(new Rect(track.x + value * track.width - 3 * Scale, track.y - 5 * Scale, 6 * Scale, 14 * Scale), Ink);
            }
            string[] labels = { "Difficulty", "Heat", "Object textures", "Terrain textures", "Detail", "Object density", "Volumetric explosions", "Original video mode", "Particles", "Lights", "Shadows", "Extra option 1", "Extra option 2" };
            int[] ys = {199,223,240,257,274,291,308,325,342,359,376,393,410};
            for (int i = 0; i < labels.Length; i++)
            {
                var row = Map(r, 26, ys[i] - 1, 590, 17);
                if (i % 2 == 0) Fill(row, Panel);
                Text(Map(r, 31, ys[i], 320, 17), labels[i], _small);
                Frame(Map(r, 373, ys[i], 100, 16), Edge);
            }
        }

        /// <summary>
        /// The text runs of the original screen as lines to draw: line breaks and other control characters the game's texts
        /// carry ("UrbanMech\n") left out, and the letters a screen draws one by one (the news terminal) joined into words
        /// and lines: single characters of one row, font and ink with at most a font height between them, a gap of two
        /// pixels or more as a space.
        /// </summary>
        static List<ShellSurface.DisplayText> TextLines(List<ShellSurface.DisplayText> runs)
        {
            var clean = new List<ShellSurface.DisplayText>();
            foreach (var run in runs)
            {
                var text = new System.Text.StringBuilder(run.Text.Length);
                foreach (char c in run.Text) if (c >= ' ') text.Append(c);
                if (text.ToString().Trim().Length == 0) continue;
                clean.Add(new ShellSurface.DisplayText { X = run.X, Y = run.Y, W = run.W, H = run.H, Ink = run.Ink, Text = text.ToString() });
            }
            clean.Sort((p, q) => p.Y != q.Y ? p.Y.CompareTo(q.Y) : p.X.CompareTo(q.X));
            var lines = new List<ShellSurface.DisplayText>();
            foreach (var run in clean)
            {
                var last = lines.Count > 0 ? lines[lines.Count - 1] : null;
                int gap = last != null ? run.X - (last.X + last.W) : -1;
                bool letters = last != null && (run.Text.Length == 1 || last.Text.Length == 1 || last.Joined);
                if (letters && last.Y == run.Y && last.H == run.H && last.Ink == run.Ink && gap >= 0 && gap <= run.H)
                {
                    last.Text += (gap >= 2 ? " " : "") + run.Text;
                    last.W = run.X + run.W - last.X;
                    last.Joined = true;
                }
                else lines.Add(run);
            }
            return lines;
        }

        static void DrawTexts(Mw2Shell s, Rect r)
        {
            foreach (var t in TextLines(s.Surface.DisplayTexts))
            {
                var box = Map(r, t.X, t.Y, t.W + 3, t.H + 2);
                var style = new GUIStyle(_text)
                {
                    fontSize = Mathf.Max(9, Mathf.RoundToInt(t.H * r.height / 480f * .85f)),
                    clipping = TextClipping.Overflow,
                    normal = { textColor = t.Ink == 0x11 ? Amber : Ink }
                };
                // Fit within the original measured run to keep adjacent columns distinct.
                var content = new GUIContent(t.Text);
                float measured = style.CalcSize(content).x;
                if (measured > box.width) style.fontSize = Mathf.Max(8, Mathf.FloorToInt(style.fontSize * box.width / measured));
                // Centred on the original row whatever the font's line height, so rows a list draws one under another
                // (a font height apart) stay evenly spaced and nothing is cut.
                float line = style.CalcHeight(content, 100000f);
                Text(new Rect(box.x, box.center.y - line / 2, box.width + line, line), t.Text, style);
            }
        }

        static void DrawUncoveredButtons(Mw2Shell s, Rect r)
        {
            foreach (var a in s.Anims.DisplayItems)
            {
                if (a.Has(ShellAnim.Hidden | ShellAnim.Dead) || !Buttons.TryGetValue(a.Name, out var label)) continue;
                bool covered = false;
                foreach (var regions in s.Surface.DisplayRegions)
                    foreach (var row in regions.DisplayEntries)
                    {
                        var e = row.entry;
                        if (Mathf.Min(e.X1, a.X + a.W) > Mathf.Max(e.X0, a.X) &&
                            Mathf.Min(e.Y1, a.Y + a.H) > Mathf.Max(e.Y0, a.Y) && ButtonAt(s, e) == label) covered = true;
                    }
                if (covered) continue;
                var box = Map(r, a.X, a.Y, a.W, a.H);
                Fill(box, Panel); Frame(box, a.Frame > 0 ? Amber : Edge);
                var style = new GUIStyle(_button) { fontSize = Mathf.Clamp(Mathf.RoundToInt(box.height * .3f), 9, _size) };
                Text(box, label, style);
            }
        }

        static string NavigationItem(int id, string original)
        {
            string title;
            switch (id)
            {
                case ShellMenu.NewMercenary: title = "Main Menu"; break;
                case ShellMenu.FleeToWindows: title = "Quit Game"; break;
                case ShellMenu.CockpitControls: title = "Controls"; break;
                case ShellMenu.CombatVariables: title = "Sound and Difficulty"; break;
                case ShellMenu.SaveLoad: title = "Save / Load"; break;
                case ShellMenu.Mods: title = "Mods"; break;
                case ShellMenu.PlayScenario: title = "Play Scenario"; break;
                case ShellMenu.Newsfeed: title = "News"; break;
                case ShellMenu.Contracts: title = "Contracts"; break;
                case ShellMenu.Personnel: title = "Personnel"; break;
                case ShellMenu.Inventory: title = "Inventory"; break;
                case ShellMenu.Financial: title = "Financial"; break;
                case ShellMenu.Repair: title = "Repair and Rearm"; break;
                case ShellMenu.ArmsMerchant: title = "Arms Dealer"; break;
                case ShellMenu.MechFactory: title = "Mech Factory"; break;
                case ShellMenu.Customization: title = "Mech Lab"; break;
                case ShellMenu.WeaponsGrouping: title = "Weapon Groups"; break;
                case ShellMenu.DutyRoster: title = "Duty Roster"; break;
                case ShellMenu.LaunchMission: title = "Launch Mission"; break;
                case ShellMenu.Dropship: title = "Drop Ship"; break;
                case ShellMenu.Retire: title = "Retire"; break;
                case ShellMenu.VideoOptions: title = "Video Options"; break;
                case ShellMenu.MoviePlayback: title = "Movie Playback"; break;
                case ShellMenu.TechnicalHelp: title = "Technical Help"; break;
                case ShellMenu.MercLords: title = "Merc Lords"; break;
                case ShellMenu.FirstCircuit: title = "First Circuit"; break;
                default: return ShellFont.Tr(original).Replace("&", "").Replace("\t", "    ");
            }
            int tab = original.IndexOf('\t');
            return tab < 0 ? title : title + "    " + original.Substring(tab + 1);
        }

        static void Navigation(Mw2Shell s)
        {
            float k = Scale, x = Mathf.Max(325 * k, Screen.width - 600 * k);
            for (int p = 0; p < s.Menu.Popups.Count; p++)
            {
                var pop = s.Menu.Popups[p];
                string label = NavigationTitle(p, ShellFont.Tr(pop.Text).Replace("&", ""));
                float w = Mathf.Max(96 * k, _text.CalcSize(new GUIContent(label)).x + 30 * k);
                var tab = new Rect(x, 20 * k, w, 38 * k);
                GUI.enabled = !pop.Grayed;
                if (_popup == p) Fill(new Rect(tab.x + 14 * k, tab.yMax + 4 * k, tab.width - 28 * k, 2 * k), Amber);
                if (GUI.Button(tab, label, _button))
                {
                    _popup = _popup == p ? -1 : p;
                    _navigationScroll = Vector2.zero;
                }
                GUI.enabled = true;
                if (_popup == p)
                {
                    float width = Mathf.Min(380 * k, Screen.width - 20 * k);
                    _popupRect = new Rect(Mathf.Min(x, Screen.width - width - 16 * k), 66 * k, width, Mathf.Min(pop.Items.Count * 34 * k + 12 * k, Screen.height - 82 * k));
                }
                x += w;
            }
            if (_popup >= 0 && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
            { _popup = -1; Event.current.Use(); }
            if (_popup < 0 || _popup >= s.Menu.Popups.Count) return;
            Fill(_popupRect, Panel); Frame(_popupRect, Edge);
            var viewport = new Rect(_popupRect.x + 6 * k, _popupRect.y + 6 * k, _popupRect.width - 12 * k, _popupRect.height - 12 * k);
            float contentHeight = s.Menu.Popups[_popup].Items.Count * 34 * k;
            bool scrolling = contentHeight > viewport.height;
            var content = new Rect(0, 0, viewport.width - (scrolling ? 20 * k : 0), contentHeight);
            _navigationScroll = GUI.BeginScrollView(viewport, _navigationScroll, content, false, scrolling);
            int command = -1;
            float y = 0;
            foreach (var item in s.Menu.Popups[_popup].Items)
            {
                var row = new Rect(6 * k, y, content.width - 12 * k, 34 * k);
                if (item.Separator) Fill(new Rect(row.x, row.center.y, row.width, 1), Edge);
                else
                {
                    GUI.enabled = !item.Grayed;
                    string label = NavigationItem(item.Id, item.Text);
                    var style = new GUIStyle(_button) { alignment = TextAnchor.MiddleLeft };
                    if (GUI.Button(row, label, style)) command = item.Id;
                    GUI.enabled = true;
                }
                y += 34 * k;
            }
            GUI.EndScrollView();
            if (command >= 0) { _popup = -1; s.MenuCommand(command); return; }
            if (Event.current.type == EventType.MouseDown && !_popupRect.Contains(Event.current.mousePosition) && Event.current.mousePosition.y > 66 * k)
            { _popup = -1; Event.current.Use(); }
        }
    }
}

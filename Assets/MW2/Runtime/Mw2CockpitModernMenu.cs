using System.Collections.Generic;
using MW2.Shell;
using UnityEngine;

namespace MW2
{
    /// <summary>
    /// The in-game main menu and the systems status window drawn in the COMMAND interface's look when its mod is active:
    /// the same pages, items, values and keys as the original window (Menu_DrawPage 0x1003cb59 runs them unchanged), in
    /// a centred panel with the interface's font and colours, plus the mouse: pointing at a row selects it, a click
    /// acts as Enter (a value steps up, the right button steps it down). Port addition with no counterpart in the
    /// original program.
    /// </summary>
    public partial class Mw2Cockpit
    {
        static bool ModernMenu => ShellModernUI.Enabled;
        readonly List<(Rect rect, int row)> _modernRows = new List<(Rect, int)>();
        int _pointerRow = -1, _pointerButton;

        /// <summary>Mouse events over the COMMAND menu (OnGUI's other passes): hover selects, a press is kept for the next key read.</summary>
        void ModernMenuInput()
        {
            if (!ModernMenu || (!MainMenuOpen && !SystemsStatusOpen) || _mainStack.Count == 0) return;
            var e = Event.current;
            if (e.type != EventType.MouseDown && e.type != EventType.MouseMove && e.type != EventType.MouseDrag) return;
            var page = _mainStack[_mainStack.Count - 1];
            foreach (var (rect, row) in _modernRows)
            {
                if (!rect.Contains(e.mousePosition) || row >= page.Items.Count || page.Items[row].Type == 3) continue;
                if (e.type == EventType.MouseDown) { _pointerRow = row; _pointerButton = e.button; e.Use(); }
                else if (page.Selected != row && !SystemsStatusOpen)
                {
                    page.Selected = row;
                    PlayMenuSound(MainSoundMove);
                }
                return;
            }
        }

        /// <summary>The key a click stands for (read with the frame's keys): Enter, or for a value space / left, or the row's digit in the systems window.</summary>
        int PointerKey()
        {
            if (_pointerRow < 0 || _mainStack.Count == 0) return 0;
            var page = _mainStack[_mainStack.Count - 1];
            int row = _pointerRow, button = _pointerButton;
            _pointerRow = -1;
            if (row >= page.Items.Count) return 0;
            var item = page.Items[row];
            if (SystemsStatusOpen)
            {
                // Window 5 takes digits and Esc only: the row's number (the exit row is 0).
                if (item.Type == 6) return 0x1b;
                int number = 0;
                for (int i = 0; i <= row; i++) if (page.Items[i].Type != 3) number++;
                return 0x30 + number;
            }
            page.Selected = row;
            if (item.Value != null && item.ValueParts == null && item.Confirm == null) return button == 1 ? 0xc9 : 0x20;
            return 0x0d;
        }

        void DrawModernMenu()
        {
            _modernRows.Clear();
            var page = _mainStack[_mainStack.Count - 1];
            float k = ShellModernUI.UiScale;
            var title = ShellModernUI.TextStyle(22, true);
            var text = ShellModernUI.TextStyle(16);
            var small = ShellModernUI.TextStyle(13);
            small.normal.textColor = ShellModernUI.MutedColor;
            bool systems = SystemsStatusOpen;
            float rowH = 40 * k, w = Mathf.Min(Screen.width - 60 * k, (systems ? 520 : 640) * k);
            bool hint = page.Hint != null;
            float h = 92 * k + (hint ? 26 * k : 0) + page.Items.Count * rowH + 24 * k;
            var panel = new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h);
            if (!systems) ShellModernUI.FillRect(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, 0.45f));
            var bg = ShellModernUI.BgColor; bg.a = 0.94f;
            ShellModernUI.FillRect(panel, bg);
            ShellModernUI.FrameRect(panel, ShellModernUI.EdgeColor);
            ShellModernUI.FillRect(new Rect(panel.x, panel.y, panel.width, 3 * k), ShellModernUI.AmberColor);
            float x = panel.x + 28 * k, iw = panel.width - 56 * k;
            GUI.Label(new Rect(x, panel.y + 22 * k, iw, 30 * k), ShellFont.Tr(page.Title ?? ""), title);
            GUI.Label(new Rect(x, panel.y + 52 * k, iw, 20 * k), ShellFont.Tr(systems ? "Digits switch, Esc closes" : "Mouse or arrows, Enter, Esc to go back"), small);
            float y = panel.y + 84 * k;
            if (hint)
            {
                string hintText = page.Hint() ?? "";
                bool warning = hintText.StartsWith("!");
                if (warning) hintText = hintText.Substring(1);
                var hs = new GUIStyle(small) { normal = { textColor = warning ? ShellModernUI.AmberColor : ShellModernUI.MutedColor } };
                GUI.Label(new Rect(x, y, iw, 22 * k), hintText, hs);
                y += 26 * k;
            }
            int number = 0;
            float valueX = x + iw * 0.55f, valueW = iw * 0.45f;
            for (int i = 0; i < page.Items.Count; i++)
            {
                var item = page.Items[i];
                var r = new Rect(panel.x + 10 * k, y + i * rowH, panel.width - 20 * k, rowH - 4 * k);
                bool label = item.Type == 3, exit = item.Type == 2 || item.Type == 6;
                bool selected = !systems && i == page.Selected && !label;
                if (exit) ShellModernUI.FillRect(new Rect(r.x, r.y - 2 * k, r.width, 1), ShellModernUI.EdgeColor);
                if (selected)
                {
                    var p = ShellModernUI.PanelColor; p.a = 1f;
                    ShellModernUI.FillRect(r, p);
                    ShellModernUI.FillRect(new Rect(r.x, r.y, 3 * k, r.height), ShellModernUI.AmberColor);
                }
                if (!label) _modernRows.Add((r, i));
                var ink = label ? ShellModernUI.MutedColor : selected ? ShellModernUI.AmberColor : ShellModernUI.TextColor;
                text.normal.textColor = ink;
                if (!label)
                {
                    number = exit ? 0 : number + 1;
                    small.normal.textColor = ShellModernUI.MutedColor;
                    GUI.Label(new Rect(x, r.y, 26 * k, r.height), number.ToString(), small);
                }
                string name = ShellFont.Tr(item.Text ?? "");
                float nameW = (item.Value != null || item.ValueParts != null ? valueX - x - 34 * k : iw - 34 * k);
                GUI.Label(new Rect(x + 30 * k, r.y, nameW, r.height), FitModern(name, text, nameW), text);
                if (item.ValueParts != null)
                {
                    string waiting = item.ValueText?.Invoke();
                    string keys = waiting ?? string.Join("  ", item.ValueParts());
                    GUI.Label(new Rect(valueX, r.y, valueW, r.height), FitModern(keys, text, valueW), text);
                    continue;
                }
                var v = item.Value;
                if (v == null) continue;
                if (v.Slider)
                {
                    var track = new Rect(valueX, r.y + r.height / 2f - 2 * k, valueW - 50 * k, 4 * k);
                    ShellModernUI.FillRect(track, ShellModernUI.EdgeColor);
                    float share = Mathf.Clamp01(v.Value / 65536f);
                    ShellModernUI.FillRect(new Rect(track.x, track.y, track.width * share, track.height), ShellModernUI.AmberColor);
                    ShellModernUI.FillRect(new Rect(track.x + track.width * share - 3 * k, track.y - 5 * k, 6 * k, 14 * k), ink);
                    GUI.Label(new Rect(track.xMax + 8 * k, r.y, 42 * k, r.height), Mathf.RoundToInt(share * 100) + "%", small);
                }
                else if (v.List != null && v.List.Length > 0)
                {
                    string value = ShellFont.Tr(v.List[v.Value % v.List.Length]);
                    GUI.Label(new Rect(valueX, r.y, valueW, r.height), "‹  " + value + "  ›", text);
                }
            }
        }

        // ---- for the COMMAND interface's launch check ----
        internal void CheckOpenMainMenu()
        {
            if (_mainRoot == null) _mainRoot = BuildMainMenu();
            Mw2Pause.MainMenuOpen = true;
            _mainStack.Clear();
            _mainStack.Add(_mainRoot);
            _menuClock = 0;
            Mw2Input.MenuMode = true;
            Mw2Input.WindowOpen = true;
            Mw2Input.WindowTakesArrows = true;
        }
        internal string CheckMenuTitle => _mainStack.Count > 0 ? _mainStack[_mainStack.Count - 1].Title : "";
        internal void CheckClickRow(int row) { _pointerRow = row; _pointerButton = 0; }

        static string FitModern(string s, GUIStyle style, float width)
        {
            if (string.IsNullOrEmpty(s) || style.CalcSize(new GUIContent(s)).x <= width) return s;
            int lo = 0, hi = s.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (style.CalcSize(new GUIContent(s.Substring(0, mid) + "…")).x <= width) lo = mid; else hi = mid - 1;
            }
            return s.Substring(0, lo).TrimEnd() + "…";
        }
    }
}

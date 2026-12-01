using System.Collections.Generic;
using System.IO;
using MW2.Formats;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// COMMAND layout of Options -> Mods (ModsScreen, a port addition): a folder strip, the load order as a list of rows
    /// with switches and order buttons, the chosen mod's details with the file conflicts it takes part in, and the
    /// screen's actions at the bottom. Every action is ModsScreen's own (switch, move, reload, accept...).
    /// </summary>
    public static partial class ShellModernUI
    {
        static int _modSelected;
        static Vector2 _modScroll, _modDetailScroll;
        static readonly Color ModOn = new Color32(116, 196, 132, 255), ModProblem = new Color32(226, 104, 84, 255);

        static GUIStyle Wrap(float size, Color color, bool bold = false)
        {
            var style = Type(size, color, bold);
            style.wordWrap = true;
            style.alignment = TextAnchor.UpperLeft;
            return style;
        }

        static string ModState(ModCatalog.Mod m) =>
            m.Problem != null ? "ERROR" : m.Incompatible != null && !m.Forced ? "INCOMPATIBLE" : m.Active ? "ON" : "OFF";

        static Color ModTone(ModCatalog.Mod m) =>
            m.Problem != null || m.Incompatible != null && !m.Forced ? ModProblem : m.Active ? ModOn : Soft;

        /// <summary>An ON / OFF switch: a pill with a knob, amber track when on. Returns true when pressed.</summary>
        static bool Switch(Rect box, bool on, bool enabled, int id)
        {
            float h = enabled ? HoverAmount(box, id) : 0;
            var track = new Rect(box.x, box.center.y - box.height * .5f, box.width, box.height);
            Fill(track, !enabled ? new Color(1, 1, 1, .04f) : on ? Color.Lerp(new Color32(176, 124, 52, 255), Amber, h) : Color.Lerp(new Color32(36, 46, 54, 255), new Color32(52, 64, 72, 255), h));
            Frame(track, on && enabled ? Amber : new Color(.4f, .5f, .55f, .45f));
            float knob = track.height - 6 * Scale;
            var k = new Rect(on ? track.xMax - knob - 3 * Scale : track.x + 3 * Scale, track.y + 3 * Scale, knob, knob);
            Fill(k, !enabled ? Soft : on ? new Color32(19, 23, 26, 255) : Ink);
            bool old = GUI.enabled; GUI.enabled = old && enabled;
            bool clicked = GUI.Button(box, GUIContent.none, GUIStyle.none);
            GUI.enabled = old;
            return clicked;
        }

        static void DrawMods(Mw2Shell s, Rect r)
        {
            var edit = ModsScreen.Catalog;
            if (edit == null) return;
            float k = Scale;
            var e = Event.current;
            var mods = edit.Mods;
            _modSelected = Mathf.Clamp(_modSelected, 0, Mathf.Max(0, mods.Count - 1));
            int active = 0;
            foreach (var m in mods) if (m.Active) active++;
            var conflicts = edit.Conflicts();

            // ---- folder strip ----
            float gap = 14 * k;
            var strip = new Rect(r.x, r.y + 4 * k, r.width, 62 * k);
            PanelBox(strip, true);
            Label(new Rect(strip.x + 20 * k, strip.y + 9 * k, 300 * k, 16 * k), "MODS FOLDER", 10, Soft);
            float buttons = 2 * 150 * k + gap;
            float stats = 270 * k;
            Label(new Rect(strip.x + 20 * k, strip.y + 27 * k, strip.width - buttons - stats - 60 * k, 24 * k), edit.Folder ?? "", 15, Ink);
            var statRect = new Rect(strip.xMax - buttons - stats - 30 * k, strip.y, stats, strip.height);
            Label(new Rect(statRect.x, strip.y + 9 * k, 120 * k, 16 * k), "INSTALLED", 10, Soft);
            Label(new Rect(statRect.x, strip.y + 25 * k, 120 * k, 28 * k), mods.Count.ToString(), 22, Ink, true);
            Label(new Rect(statRect.x + 130 * k, strip.y + 9 * k, 120 * k, 16 * k), "ACTIVE", 10, Soft);
            Label(new Rect(statRect.x + 130 * k, strip.y + 25 * k, 120 * k, 28 * k), active.ToString(), 22, active > 0 ? Amber : Ink, true);
            var b = new Rect(strip.xMax - buttons - 15 * k, strip.y + 10 * k, 150 * k, strip.height - 20 * k);
            if (Action(b, ShellFont.Tr("Open folder"), 900)) ModsScreen.OpenFolder();
            b.x += 150 * k + gap;
            if (Action(b, ShellFont.Tr("Reload"), 901)) ModsScreen.Reload();

            float y = strip.yMax + gap;
            // ---- messages: the result of the last action, macOS translocation ----
            string note = ModsScreen.Message != null ? Mw2Lang.Tr(ModsScreen.Message) : null;
            if (Mw2Mods.Translocated)
                note = Mw2Lang.Tr("macOS runs this app from a hidden copy, so it cannot see the Mods folder next to it. Quit, run " +
                                  "xattr -dr com.apple.quarantine MW2Mercs.app in Terminal and start the game again.") + (note != null ? "  " + note : "");
            if (note != null)
            {
                var style = Wrap(13, Ink);
                float h = Mathf.Min(90 * k, style.CalcHeight(new GUIContent(note), r.width - 44 * k) + 16 * k);
                var box = new Rect(r.x, y, r.width, h);
                Fill(box, new Color(.95f, .7f, .3f, .08f));
                Fill(new Rect(box.x, box.y, 3 * k, box.height), Amber);
                Text(new Rect(box.x + 20 * k, box.y + 8 * k, box.width - 40 * k, box.height - 16 * k), note, style);
                y += h + gap;
            }

            float bottomH = 52 * k;
            float bodyBottom = r.yMax - bottomH - gap - 10 * k;
            var list = new Rect(r.x, y, r.width * .58f - gap * .5f, bodyBottom - y);
            var detail = new Rect(list.xMax + gap, y, r.xMax - list.xMax - gap, bodyBottom - y);

            // ---- load order ----
            PanelBox(list);
            Label(new Rect(list.x + 20 * k, list.y + 12 * k, list.width - 40 * k, 24 * k), ShellFont.Tr("LOAD ORDER"), 16, Ink, true);
            Label(new Rect(list.x + 20 * k, list.y + 36 * k, list.width - 40 * k, 18 * k),
                  ShellFont.Tr("A mod lower in the list wins when two mods change the same file."), 12, Soft);
            var view = new Rect(list.x + 10 * k, list.y + 64 * k, list.width - 20 * k, list.height - 74 * k);
            float rowH = 78 * k, inner = view.width - 16 * k;
            ModCatalog.Mod moveUp = null, moveDown = null, toggle = null;
            if (mods.Count == 0)
            {
                string empty = !edit.FolderExists
                    ? "There is no Mods folder yet. OPEN MODS FOLDER creates it; unpack each mod into its own folder there."
                    : "No mods in the folder. Unpack each mod into its own folder there.";
                Text(new Rect(view.x + 10 * k, view.y + 10 * k, view.width - 20 * k, 80 * k), Mw2Lang.Tr(empty), Wrap(14, Muted));
            }
            _modScroll = GUI.BeginScrollView(view, _modScroll, new Rect(0, 0, inner, Mathf.Max(view.height, mods.Count * rowH)), false, false);
            for (int i = 0; i < mods.Count; i++)
            {
                var m = mods[i];
                var row = new Rect(0, i * rowH, inner, rowH - 6 * k);
                bool selected = i == _modSelected;
                float h = HoverAmount(row, 1000 + i, selected);
                Fill(row, selected ? new Color(.95f, .7f, .3f, .09f) : Color.Lerp(i % 2 == 0 ? new Color(1, 1, 1, .025f) : new Color(0, 0, 0, .08f), new Color(1, 1, 1, .05f), h));
                if (selected) Frame(row, Amber);
                Fill(new Rect(row.x, row.y, 3 * k, row.height), ModTone(m));
                // A row press selects it; the switch and order buttons drawn after it take their own presses first.
                var sw = new Rect(row.x + 50 * k, row.y + 16 * k, 46 * k, 24 * k);
                var up = new Rect(row.xMax - 132 * k, row.y + 12 * k, 60 * k, 30 * k);
                var down = new Rect(row.xMax - 66 * k, row.y + 12 * k, 60 * k, 30 * k);
                Label(new Rect(row.x + 12 * k, row.y + 14 * k, 34 * k, 28 * k), (i + 1).ToString("00"), 15, selected ? Amber : Soft, true);
                if (Switch(sw, m.Enabled, m.Problem == null, 1200 + i)) { toggle = m; _modSelected = i; }
                float textX = row.x + 112 * k, textW = up.x - textX - 12 * k;
                string author = m.Author.Length > 0 ? Mw2Lang.Format("   by %s", m.Author) : "";
                var titleStyle = Type(17, m.Active ? Ink : Muted, true);
                float titleW = Mathf.Min(textW * .7f, titleStyle.CalcSize(new GUIContent(m.Title)).x);
                Label(new Rect(textX, row.y + 8 * k, titleW, 26 * k), m.Title, 17, m.Active ? Ink : Muted, true);
                Label(new Rect(textX + titleW, row.y + 10 * k, textW - titleW, 24 * k), author, 13, Soft);
                string line = m.Problem != null ? Mw2Lang.Tr(m.Problem) : m.Description;
                var lineStyle = Type(13, m.Problem != null ? ModProblem : Muted);
                Text(new Rect(textX, row.y + 36 * k, textW, 20 * k), Fit(FirstSentence(line), lineStyle, textW), lineStyle);
                string files = m.Files.Count > 0 ? Mw2Lang.Format(m.Files.Count == 1 ? "%d file" : "%d files", m.Files.Count) : "";
                Label(new Rect(textX, row.y + 54 * k, textW, 16 * k), (ShellFont.Tr(ModState(m)) + (files.Length > 0 ? "   ·   " + files : "")).ToUpperInvariant(), 10, ModTone(m));
                if (i > 0 && Action(up, ShellFont.Tr("UP"), 1400 + i)) { moveUp = m; _modSelected = i - 1; }
                if (i + 1 < mods.Count && Action(down, ShellFont.Tr("DOWN"), 1600 + i)) { moveDown = m; _modSelected = i + 1; }
                if (GUI.Button(row, GUIContent.none, GUIStyle.none)) _modSelected = i;
            }
            GUI.EndScrollView();

            // ---- the chosen mod ----
            PanelBox(detail, true);
            if (mods.Count > 0)
            {
                var m = mods[_modSelected];
                float x = detail.x + 24 * k, w = detail.width - 48 * k, dy = detail.y + 16 * k;
                Label(new Rect(x, dy, w, 16 * k), Mw2Lang.Format("MOD %d OF %d", _modSelected + 1, mods.Count), 10, Soft);
                Label(new Rect(x, dy + 18 * k, w, 34 * k), m.Name, 26, Ink, true);
                dy += 56 * k;
                var facts = new List<(string, string)>
                {
                    ("VERSION", m.Version.Length > 0 ? m.Version : "—"),
                    ("AUTHOR", m.Author.Length > 0 ? m.Author : "—"),
                    ("FOLDER", Path.GetFileName(m.Folder ?? "")),
                    ("FILES", m.Files.Count.ToString()),
                };
                float fw = w / facts.Count;
                for (int i = 0; i < facts.Count; i++)
                {
                    Label(new Rect(x + i * fw, dy, fw - 8 * k, 14 * k), ShellFont.Tr(facts[i].Item1), 10, Soft);
                    Label(new Rect(x + i * fw, dy + 15 * k, fw - 8 * k, 22 * k), facts[i].Item2, 15, Ink);
                }
                dy += 48 * k;
                Fill(new Rect(x, dy, w, 1), new Color(.5f, .6f, .65f, .18f));
                dy += 12 * k;
                // Switch and order for the chosen mod, beside its state.
                var state = new Rect(x, dy, w, 36 * k);
                Fill(new Rect(state.x, state.y + 9 * k, 10 * k, 10 * k), ModTone(m));
                Label(new Rect(state.x + 18 * k, state.y + 2 * k, 200 * k, 24 * k), ShellFont.Tr(ModState(m)), 15, ModTone(m), true);
                var sw = new Rect(state.xMax - 60 * k, state.y + 2 * k, 56 * k, 26 * k);
                if (Switch(sw, m.Enabled, m.Problem == null, 1900)) toggle = m;
                dy += 44 * k;

                var body = new System.Text.StringBuilder();
                if (m.Description.Length > 0) body.Append(m.Description);
                if (m.Incompatible != null)
                    body.Append("\n\n").Append(Mw2Lang.Tr(m.Incompatible) + Mw2Lang.Tr(m.Forced ? " Turned on anyway: it may not work." : " Turned off; ON loads it anyway."));
                if (m.Problem != null) body.Append("\n\n").Append(Mw2Lang.Tr(m.Problem));
                var mine = new List<string>();
                foreach (var c in conflicts)
                {
                    if (c.Winner == m) mine.Add(Mw2Lang.Format("%s: this mod wins", c.Path));
                    else if (c.Losers.Contains(m)) mine.Add(Mw2Lang.Format("%s: %s wins", c.Path, c.Winner.Title));
                }
                var bodyStyle = Wrap(15, Muted);
                var confStyle = Wrap(12, ModProblem);
                string conf = mine.Count > 0 ? string.Join("\n", mine) : null;
                var dv = new Rect(x - 4 * k, dy, w + 8 * k, detail.yMax - dy - 12 * k);
                float bodyH = bodyStyle.CalcHeight(new GUIContent(body.ToString()), dv.width - 20 * k);
                float confH = conf != null ? 30 * k + confStyle.CalcHeight(new GUIContent(conf), dv.width - 20 * k) : 0;
                _modDetailScroll = GUI.BeginScrollView(dv, _modDetailScroll, new Rect(0, 0, dv.width - 16 * k, Mathf.Max(dv.height, bodyH + confH + 10 * k)), false, false);
                Text(new Rect(4 * k, 0, dv.width - 20 * k, bodyH), body.ToString(), bodyStyle);
                if (conf != null)
                {
                    Label(new Rect(4 * k, bodyH + 10 * k, dv.width - 20 * k, 18 * k), Mw2Lang.Format("FILE CONFLICTS: %d", mine.Count), 11, ModProblem, true);
                    Text(new Rect(4 * k, bodyH + 30 * k, dv.width - 20 * k, confH - 30 * k), conf, confStyle);
                }
                GUI.EndScrollView();
            }

            // Change the list only after it is drawn, so every pass of this frame sees the same rows.
            if (toggle != null) edit.SetEnabled(toggle, !toggle.Enabled);
            if (moveUp != null) edit.Move(moveUp, -1);
            if (moveDown != null) edit.Move(moveDown, +1);

            // ---- actions ----
            float by = r.yMax - bottomH - 8 * k;
            if (Action(new Rect(r.x, by, 180 * k, bottomH), ShellFont.Tr("Abort"), 950)) { ModsScreen.Close(false); return; }
            var mid = new Rect(r.x + 180 * k + gap, by, 230 * k, bottomH);
            if (Action(mid, ShellFont.Tr("Language template"), 951)) ModsScreen.LanguageTemplate();
            mid.x += 230 * k + gap;
            if (Action(mid, ShellFont.Tr("Test range"), 952, false, false, true, ShellFont.Tr("keeps the choice"))) { ModsScreen.TestRange(); return; }
            if (Action(new Rect(r.xMax - 220 * k, by, 220 * k, bottomH), ShellFont.Tr("Accept"), 953, true)) ModsScreen.Close(true);
            if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.UpArrow || e.keyCode == KeyCode.DownArrow) && mods.Count > 0)
            {
                _modSelected = Mathf.Clamp(_modSelected + (e.keyCode == KeyCode.UpArrow ? -1 : 1), 0, mods.Count - 1);
                float top = _modSelected * rowH;
                if (top < _modScroll.y) _modScroll.y = top;
                else if (top + rowH > _modScroll.y + view.height) _modScroll.y = top + rowH - view.height;
                e.Use();
            }
        }

        /// <summary>The text cut at a word with "..." so it fits the width at the style's own size.</summary>
        static string Fit(string text, GUIStyle style, float width)
        {
            if (string.IsNullOrEmpty(text) || style.CalcSize(new GUIContent(text)).x <= width) return text ?? "";
            string cut = text;
            while (cut.Length > 0)
            {
                int space = cut.LastIndexOf(' ');
                cut = space > 0 ? cut.Substring(0, space).TrimEnd(',', ';', ':', '.') : "";
                if (style.CalcSize(new GUIContent(cut + "...")).x <= width) return cut + "...";
            }
            return "";
        }

        /// <summary>The description up to its first full stop, for the one line a list row has.</summary>
        static string FirstSentence(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int dot = text.IndexOf(". ", System.StringComparison.Ordinal);
            return dot > 0 ? text.Substring(0, dot + 1) : text;
        }
    }
}

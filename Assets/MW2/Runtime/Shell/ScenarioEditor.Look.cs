using System.Collections.Generic;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// The editor's chrome on top of the shell's option look: dark panels with a thin frame, framed buttons that light
    /// up under the mouse, the shell's accent (red, or amber with the COMMAND interface) for the current choice and the
    /// main action, section captions with an accent tick, and map labels on plates that give way instead of piling up.
    /// Port addition with no counterpart in the original program.
    /// </summary>
    public sealed partial class ScenarioEditor
    {
        sealed class Chrome
        {
            public GUIStyle Panel, Bar, Primary, Section, Plate, RowGrey, RowWhite, RowValue, RowTitle;
            public Texture2D Accent, Dim;
            GUIStyle _source;
            Color _accent;

            static Texture2D Framed(Color fill, Color frame)
            {
                var t = new Texture2D(3, 3) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
                for (int y = 0; y < 3; y++)
                    for (int x = 0; x < 3; x++)
                        t.SetPixel(x, y, x == 1 && y == 1 ? fill : frame);
                t.Apply();
                return t;
            }

            static Texture2D Solid(Color c)
            {
                var t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                t.SetPixel(0, 0, c);
                t.Apply();
                return t;
            }

            static void Background(GUIStyleState s, Texture2D t, Color text) { s.background = t; s.textColor = text; }

            /// <summary>Re-dresses the look's buttons once after each rebuild of its styles (font size or COMMAND change).</summary>
            public void Apply(ShellOptionsLook look)
            {
                if (look.Option == _source && _accent == ShellOptionsLook.Red) return;
                _accent = ShellOptionsLook.Red;
                float f = look.FontSize;
                var accent = _accent;
                var white = ShellOptionsLook.White;
                var button = Framed(new Color(0.10f, 0.12f, 0.15f, 0.94f), new Color(1f, 1f, 1f, 0.13f));
                var hover = Framed(new Color(0.16f, 0.19f, 0.23f, 0.97f), new Color(accent.r, accent.g, accent.b, 0.7f));
                var on = Framed(new Color(accent.r * 0.25f, accent.g * 0.25f, accent.b * 0.25f, 0.96f), accent);
                var primary = Framed(new Color(accent.r * 0.85f, accent.g * 0.85f, accent.b * 0.85f, 1f), accent);
                var primaryHover = Framed(accent, Color.white);
                var padding = new RectOffset(Mathf.RoundToInt(f * 0.55f), Mathf.RoundToInt(f * 0.55f), Mathf.RoundToInt(f * 0.2f), Mathf.RoundToInt(f * 0.22f));
                // The same top and bottom margin for every button: rows of tiles and lists stay evenly spaced.
                var margin = new RectOffset(0, Mathf.RoundToInt(f * 0.3f), Mathf.RoundToInt(f * 0.15f), Mathf.RoundToInt(f * 0.15f));
                void Dress(GUIStyle s, Texture2D normal, Color text)
                {
                    s.border = new RectOffset(1, 1, 1, 1);
                    s.padding = padding;
                    s.margin = margin;
                    s.alignment = TextAnchor.MiddleLeft;
                    s.clipping = TextClipping.Clip;
                    Background(s.normal, normal, text);
                    Background(s.hover, hover, white);
                    Background(s.active, on, accent);
                    Background(s.focused, normal, text);
                }
                Dress(look.Option, button, white);
                Dress(look.OptionGrey, button, ShellOptionsLook.Grey);
                Dress(look.OptionOn, on, accent);
                look.OptionOn.hover.background = on;
                look.OptionOn.hover.textColor = accent;
                Primary = new GUIStyle(look.Option) { fontStyle = FontStyle.Bold };
                var dark = new Color(0.04f, 0.05f, 0.07f);
                Background(Primary.normal, primary, dark);
                Background(Primary.hover, primaryHover, dark);
                Background(Primary.active, primaryHover, dark);
                Panel = new GUIStyle { border = new RectOffset(1, 1, 1, 1), normal = { background = Framed(new Color(0.035f, 0.045f, 0.06f, 0.985f), new Color(1f, 1f, 1f, 0.09f)) } };
                Bar = new GUIStyle { normal = { background = Solid(new Color(0.025f, 0.03f, 0.04f, 0.94f)) } };
                Accent = Solid(accent);
                Dim = Solid(new Color(0f, 0f, 0f, 0.6f));
                Section = new GUIStyle(look.GreyText)
                {
                    fontStyle = FontStyle.Bold, fontSize = Mathf.Max(9, look.FontSize - 2),
                    padding = new RectOffset(Mathf.RoundToInt(f * 0.7f), 0, Mathf.RoundToInt(f * 0.5f), Mathf.RoundToInt(f * 0.2f)),
                };
                // Labels on a row of buttons sit on the buttons' text line.
                RowGrey = new GUIStyle(look.GreyText) { padding = new RectOffset(0, Mathf.RoundToInt(f * 0.4f), padding.top, padding.bottom), margin = new RectOffset(0, 0, margin.top, margin.bottom) };
                RowWhite = new GUIStyle(look.WhiteText) { padding = new RectOffset(Mathf.RoundToInt(f * 0.3f), Mathf.RoundToInt(f * 0.3f), padding.top, padding.bottom), margin = new RectOffset(0, 0, margin.top, margin.bottom) };
                RowValue = new GUIStyle(RowWhite) { alignment = TextAnchor.UpperCenter };
                RowTitle = new GUIStyle(RowWhite) { padding = new RectOffset(0, Mathf.RoundToInt(f * 0.9f), padding.top, padding.bottom), normal = { textColor = accent } };
                Plate = new GUIStyle { normal = { background = Solid(new Color(0.02f, 0.03f, 0.04f, 0.72f)) } };
                _source = look.Option;
            }

            /// <summary>A list caption: grey capitals behind an accent tick as tall as the capitals.</summary>
            public void Caption(string text)
            {
                var r = GUILayoutUtility.GetRect(new GUIContent(text), Section, GUILayout.ExpandWidth(true));
                if (Event.current.type != EventType.Repaint) return;
                Section.Draw(r, text, false, false, false, false);
                // The text sits at the top of the content (upper-left label); capitals run from about 0.2 to 0.92 of
                // the font size below the line's top, so the tick spans exactly that and stays level with the word.
                float fs = Section.fontSize;
                float w = Mathf.Max(2f, Mathf.Round(fs * 0.18f));
                float top = r.y + Section.padding.top + fs * 0.2f;
                GUI.DrawTexture(new Rect(r.x, top, w, fs * 0.74f), Accent);
            }
        }

        readonly Chrome _chrome = new Chrome(), _bigChrome = new Chrome();
        readonly List<Rect> _placedLabels = new List<Rect>();

        void DrawPanel(Rect r)
        {
            if (Event.current.type == EventType.Repaint) _chrome.Panel.Draw(r, false, false, false, false);
        }

        /// <summary>Text shown with rich text on: its angle brackets cannot open a tag.</summary>
        static string EscapeRich(string text) => (text ?? "").Replace("<", "‹").Replace(">", "›");

        /// <summary>The text cut to the width with an ellipsis.</summary>
        static string Fit(string text, GUIStyle style, float width)
        {
            if (string.IsNullOrEmpty(text) || style.CalcSize(new GUIContent(text)).x <= width) return text;
            int lo = 0, hi = text.Length;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (style.CalcSize(new GUIContent(text.Substring(0, mid) + "…")).x <= width) lo = mid; else hi = mid - 1;
            }
            return text.Substring(0, lo).TrimEnd() + "…";
        }

        /// <summary>
        /// A map label on a plate, centred under <paramref name="at"/>. Labels are placed in priority order; one that
        /// would cover a placed label (or a mech's icon) moves up to two lines down, else it is left out (the object's
        /// icon still shows).
        /// </summary>
        void Label(Vector2 at, string text, Color color, bool always = false)
        {
            if (string.IsNullOrEmpty(text)) return;
            var size = _label.CalcSize(new GUIContent(text));
            float padX = _label.fontSize * 0.3f;
            var r = new Rect(at.x - size.x * 0.5f - padX, at.y, size.x + padX * 2f, size.y);
            if (!always)
            {
                bool Covers(Rect x) { foreach (var p in _placedLabels) if (p.Overlaps(x)) return true; return false; }
                // Up to two lines lower, else left out.
                int shift = 0;
                while (Covers(r) && ++shift <= 2) r.y += size.y;
                if (shift > 2) return;
            }
            _placedLabels.Add(r);
            _chrome.Plate.Draw(r, false, false, false, false);
            var old = _label.normal.textColor;
            _label.normal.textColor = color;
            GUI.Label(new Rect(r.x + padX, r.y, size.x, size.y), text, _label);
            _label.normal.textColor = old;
        }
    }
}

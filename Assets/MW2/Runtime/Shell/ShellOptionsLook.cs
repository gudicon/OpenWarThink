using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// The look of the shell's Options screens (ControlsScreen, ModsScreen) for the port's own screens: black, a red title
    /// with a dark shadow, grey text, white options that turn red under the mouse, fields with a grey underline.
    /// The font size follows the given picture height; under COMMAND UI the font is the mod's. Port addition with no counterpart in the original program.
    /// </summary>
    public sealed class ShellOptionsLook
    {
        public static Color White => ShellModernUI.Enabled ? new Color32(233, 237, 240, 255) : new Color32(236, 236, 236, 255);
        public static Color Red => ShellModernUI.Enabled ? new Color32(244, 180, 78, 255) : new Color32(230, 32, 32, 255);
        public static Color Grey => ShellModernUI.Enabled ? new Color32(143, 158, 172, 255) : new Color32(140, 140, 140, 255);
        public static Color TitleShadow => ShellModernUI.Enabled ? Color.clear : new Color32(90, 0, 0, 255);

        public GUIStyle Title, TitleShadowStyle, GreyText, GreyWrap, WhiteText, WhiteWrap, RedWrap, Option, OptionGrey, OptionOn, Field;
        public int FontSize { get; private set; }
        public Texture2D Black, Line, Panel;
        readonly float _divisor;
        bool _modern;
        Font _font;

        /// <param name="divisor">Picture height / divisor = font size (42 for the Options screens).</param>
        public ShellOptionsLook(float divisor = 42f) { _divisor = divisor; }

        static Texture2D Solid(Texture2D t, Color c)
        {
            if (t != null) return t;
            t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c);
            t.Apply();
            return t;
        }

        public void Update(float pictureHeight)
        {
            int size = Mathf.Clamp(Mathf.RoundToInt(pictureHeight / _divisor), 11, 30);
            // COMMAND UI gives its font to these pages too; null keeps the skin's font.
            var font = ShellModernUI.LookFont;
            if (Title != null && size == FontSize && _modern == ShellModernUI.Enabled && font == _font) return;
            _modern = ShellModernUI.Enabled;
            _font = font;
            FontSize = size;
            Black = Solid(Black, Color.black);
            Black.SetPixel(0, 0, ShellModernUI.Enabled ? new Color32(12, 17, 23, 255) : Color.black); Black.Apply();
            Line = Solid(Line, Grey);
            Panel = Solid(Panel, new Color(0f, 0f, 0f, 0.82f));
            GUIStyle Text(Color c, int fontSize, FontStyle style = FontStyle.Normal) => new GUIStyle(GUI.skin.label)
            {
                font = _font, fontSize = fontSize, fontStyle = style, normal = { textColor = c, background = null },
                hover = { textColor = c }, active = { textColor = c }, padding = new RectOffset(0, 0, 1, 1),
                margin = new RectOffset(0, 0, 0, 0), wordWrap = false, richText = false
            };
            Title = Text(Red, size * 2, FontStyle.Bold);
            Title.alignment = TextAnchor.MiddleCenter;
            TitleShadowStyle = new GUIStyle(Title) { normal = { textColor = TitleShadow } };
            GreyText = Text(Grey, size);
            GreyWrap = new GUIStyle(GreyText) { wordWrap = true };
            WhiteText = Text(White, size, FontStyle.Bold);
            WhiteWrap = new GUIStyle(WhiteText) { wordWrap = true };
            RedWrap = Text(Red, size);
            RedWrap.wordWrap = true;
            Option = Text(White, size);
            Option.hover.textColor = Red;
            Option.active.textColor = Red;
            Option.margin = new RectOffset(0, size, 0, 0);
            OptionGrey = new GUIStyle(Option) { normal = { textColor = Grey } };
            OptionOn = new GUIStyle(Option) { normal = { textColor = Red }, fontStyle = FontStyle.Bold };
            Field = new GUIStyle(GUI.skin.textField)
            {
                font = _font, fontSize = size, border = new RectOffset(0, 0, 0, 0), padding = new RectOffset(2, 2, 2, 3),
                margin = new RectOffset(0, size, 0, 0), clipping = TextClipping.Clip,
            };
            foreach (var st in new[] { Field.normal, Field.hover, Field.focused, Field.active, Field.onNormal, Field.onHover, Field.onFocused, Field.onActive })
            {
                st.background = Black;
                st.textColor = White;
            }
            Field.focused.textColor = Red;
        }

        public bool Button(string text, GUIStyle style = null) => GUILayout.Button(text, style ?? Option, GUILayout.ExpandWidth(false));

        public void TitleLine(string text)
        {
            var r = GUILayoutUtility.GetRect(new GUIContent(text), Title, GUILayout.ExpandWidth(true));
            float shadow = Mathf.Max(2f, FontSize / 8f);
            GUI.Label(new Rect(r.x + shadow, r.y + shadow, r.width, r.height), text, TitleShadowStyle);
            GUI.Label(r, text, Title);
            GUILayout.Space(FontSize * 0.5f);
        }

        public string TextField(string value, float width, int maxLength = 0, string controlName = null)
        {
            if (controlName != null) GUI.SetNextControlName(controlName);
            var w = GUILayout.Width(width);
            value = maxLength > 0 ? GUILayout.TextField(value ?? "", maxLength, Field, w) : GUILayout.TextField(value ?? "", Field, w);
            var r = GUILayoutUtility.GetLastRect();
            if (Event.current.type == EventType.Repaint) GUI.DrawTexture(new Rect(r.x, r.yMax, r.width, 1), Line);
            return value;
        }

        /// <summary>The 4:3 picture of the shell centred on the screen.</summary>
        public static Rect Picture()
        {
            if (ShellModernUI.Enabled) return ShellModernUI.ContentRect();
            float sw = Screen.width, sh = Screen.height;
            float h = Mathf.Min(sh, sw * 0.75f), w = h / 0.75f;
            return new Rect((sw - w) * 0.5f, (sh - h) * 0.5f, w, h);
        }
    }
}

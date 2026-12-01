using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// The COMMAND interface's mission loading display: the mission's label (its first objective and the briefing's
    /// sender), what the builder does now and its real share done (Mw2MissionBuilder.BuildSteps), in place of the
    /// original SUPANM6 picture. Port addition with no counterpart in the original program.
    /// </summary>
    public static partial class ShellModernUI
    {
        static GUIStyle _loadTitle, _loadSub, _loadStage;
        static int _loadSize;

        // ---- for the cockpit's menus in the COMMAND look ----
        internal static Color BgColor => Bg;
        internal static Color PanelColor => Panel;
        internal static Color EdgeColor => Edge;
        internal static Color TextColor => Ink;
        internal static Color MutedColor => Muted;
        internal static Color AmberColor => Amber;
        internal static float UiScale => Scale;

        /// <summary>A text style in the interface's font at a size in 1080p-like units, scaled to the screen.</summary>
        internal static GUIStyle TextStyle(float size, bool bold = false)
        {
            Styles();
            return new GUIStyle(_text) { fontSize = Mathf.RoundToInt(size * Scale), fontStyle = bold ? FontStyle.Bold : FontStyle.Normal };
        }

        internal static void FillRect(Rect r, Color c) => Fill(r, c);
        internal static void FrameRect(Rect r, Color c) => Frame(r, c);

        public static void DrawLoading(string title, string subtitle, string stage, float progress, float seconds)
        {
            if (Event.current.type != EventType.Repaint) return;
            Styles();
            float k = Scale;
            int size = Mathf.RoundToInt(22 * k);
            if (_loadTitle == null || _loadSize != size)
            {
                _loadSize = size;
                _loadTitle = new GUIStyle(_text) { fontSize = size, fontStyle = FontStyle.Bold, wordWrap = true, alignment = TextAnchor.LowerLeft };
                _loadSub = new GUIStyle(_text) { fontSize = Mathf.RoundToInt(13 * k), wordWrap = true, normal = { textColor = Muted } };
                _loadStage = new GUIStyle(_text) { fontSize = Mathf.RoundToInt(12 * k), normal = { textColor = Muted } };
            }
            int oldDepth = GUI.depth;
            GUI.depth = -1000;
            Fill(new Rect(0, 0, Screen.width, Screen.height), Bg);
            // A panel in the lower third, as the other COMMAND pages lay out their headers.
            float w = Mathf.Min(Screen.width - 80 * k, 760 * k), x = (Screen.width - w) / 2f, y = Screen.height * 0.58f;
            Fill(new Rect(x, y - 2 * k, 4 * k, 120 * k), Amber);
            float tx = x + 22 * k, tw = w - 22 * k;
            GUI.Label(new Rect(tx, y - 4 * k, tw, 16 * k), ShellFont.Tr("DEPLOYING"), _loadStage);
            GUI.Label(new Rect(tx, y + 14 * k, tw, 34 * k), string.IsNullOrEmpty(title) ? "MISSION" : title.ToUpperInvariant(), _loadTitle);
            if (!string.IsNullOrEmpty(subtitle)) GUI.Label(new Rect(tx, y + 50 * k, tw, 20 * k), subtitle, _loadSub);
            // The bar: the builder's real share, never moving back.
            float bar = Mathf.Clamp01(progress);
            var track = new Rect(tx, y + 86 * k, tw, 4 * k);
            Fill(track, Edge);
            Fill(new Rect(track.x, track.y, track.width * bar, track.height), Amber);
            // A light running along the bar while a long step works (the display keeps drawing between steps only).
            float run = Mathf.Repeat(seconds * 0.6f, 1f);
            Fill(new Rect(track.x + track.width * bar * run, track.y, 2 * k, track.height), Ink);
            GUI.Label(new Rect(tx, y + 96 * k, tw - 60 * k, 18 * k), stage ?? "", _loadStage);
            GUI.Label(new Rect(tx + tw - 60 * k, y + 96 * k, 60 * k, 18 * k), Mathf.RoundToInt(bar * 100) + "%",
                      new GUIStyle(_loadStage) { alignment = TextAnchor.MiddleRight });
            GUI.depth = oldDepth;
        }
    }
}

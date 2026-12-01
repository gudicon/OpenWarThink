using System;
using System.Collections.Generic;

namespace MW2.Formats
{
    /// <summary>Optional presentation settings; no simulation or sensor values are supplied by this file.</summary>
    public sealed class FlightHudStyle
    {
        public bool Enabled = true;
        public float Scale = 1, PanelOpacity = .28f, Glow = .55f;
        public float Red = .35f, Green = 1, Blue = .52f;

        // Reserve enough space at the largest supported user scale for all seven windows.
        public float ScreenScale(int width, int height) => Math.Min(width / 1600f, height / 1000f) * Scale;

        public bool TryRect(int gauge, int width, int height, out (float x, float y, float w, float h) rect)
        {
            float k = ScreenScale(width, height), w = width / k, h = height / k;
            switch (gauge)
            {
                // Radar upper left; target view and its identity strip lower left.
                case 0: rect = (22, 44, 224, 184); break;
                case 2: rect = (w - 228, h - 216, 206, 184); break;
                case 17: rect = (22, h - 168, 240, 136); break;
                case 18: rect = (22, h - 212, 240, 40); break;
                case 22: rect = (w / 2 + 180, h / 2 - 16, 122, 98); break;
                case 26: rect = (w / 2 + 180, h / 2 + 92, 122, 70); break;
                case 31: rect = (w - 212, 94, 190, 100); break;
                case 32: rect = (w / 2 - 350, h / 2 - 16, 170, 98); break;
                case 33: rect = (w / 2 - 350, h / 2 + 92, 170, 88); break;
                case 28: rect = (w / 2 - 220, h / 2 - 280, 440, 58); break;
                default: rect = default; return false;
            }
            rect = (rect.x * k, rect.y * k, rect.w * k, rect.h * k);
            return true;
        }

        public static FlightHudStyle Parse(string json)
        {
            var root = MiniJson.Parse(json, true) as Dictionary<string, object>;
            if (root == null) throw new FormatException("HUD settings must be an object");
            var style = new FlightHudStyle();
            if (root.TryGetValue("enabled", out var enabled) && enabled is bool on) style.Enabled = on;
            float Number(string key, float fallback, float min, float max)
            {
                if (!root.TryGetValue(key, out var value) || !(value is double || value is long || value is int || value is float)) return fallback;
                float n = Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture);
                return float.IsNaN(n) || float.IsInfinity(n) ? fallback : Math.Max(min, Math.Min(max, n));
            }
            style.Scale = Number("scale", 1, .75f, 1.25f);
            style.Glow = Number("glow", .55f, 0, 1);
            style.PanelOpacity = Number("panelOpacity", .28f, 0, .85f);
            style.Red = Number("red", .35f, 0, 1);
            style.Green = Number("green", 1, 0, 1);
            style.Blue = Number("blue", .52f, 0, 1);
            return style;
        }
    }
}

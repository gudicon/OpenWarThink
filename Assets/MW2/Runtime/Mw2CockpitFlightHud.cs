using System;
using System.IO;
using MW2.Formats;
using UnityEngine;

namespace MW2
{
    /// <summary>Mod-selected flight-style presentation. All telemetry comes from the existing cockpit state.
    /// Port extension over Hud_UpdatePlayer (0x100176cb); original sensor and command logic is retained.</summary>
    public partial class Mw2Cockpit
    {
        static FlightHudStyle _flightStyle;
        static bool _flightLoaded;
        static GUIStyle _flightText;
        static Font _flightFont;
        static Font _flightFallbackFont;
        static bool _flightFontLoaded;

        static FlightHudStyle FlightStyle
        {
            get
            {
                if (_flightLoaded) return _flightStyle;
                _flightLoaded = true;
                Mw2Mods.Changed -= ReloadFlightHud;
                Mw2Mods.Changed += ReloadFlightHud;
                _flightStyle = new FlightHudStyle { Enabled = false };
                string path = Mw2Mods.Resolve("hud/flight-hud.json");
                if (path != null)
                {
                    try { _flightStyle = FlightHudStyle.Parse(File.ReadAllText(path)); }
                    catch (Exception e) { Debug.LogWarning("MW2 flight HUD: " + e.Message); }
                }
                return _flightStyle;
            }
        }

        static void ReloadFlightHud()
        {
            _flightLoaded = false;
            if (_flightFont != null) UnityEngine.Object.Destroy(_flightFont);
            _flightFont = null;
            _flightFontLoaded = false;
            _flightText = null;
        }
        bool FlightHudEnabled => FlightStyle.Enabled && _combat != null && _combat.PowerState == 2;
        float FlightScale => FlightStyle.ScreenScale(Screen.width, Screen.height);
        Color FlightInk => new Color(FlightStyle.Red, FlightStyle.Green, FlightStyle.Blue, 1);

        // These rectangles are used by both the GUI and the existing render-to-texture windows.
        bool FlightRect(int gauge, out Rect rect)
        {
            rect = default;
            if (!FlightHudEnabled) return false;
            if (!FlightStyle.TryRect(gauge, Screen.width, Screen.height, out var box)) return false;
            rect = new Rect(box.x, box.y, box.w, box.h);
            return true;
        }

        void FlightFill(Rect rect, Color color)
        {
            Color old = GUI.color; color.a *= old.a; GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture); GUI.color = old;
        }

        void FlightLabel(Rect rect, string value, float size = 15, Color? color = null, TextAnchor align = TextAnchor.MiddleLeft)
        {
            if (_flightFallbackFont == null) _flightFallbackFont = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial", "DejaVu Sans" }, 18);
            if (!_flightFontLoaded)
            {
                _flightFontLoaded = true;
                string path = Mw2Mods.Resolve("hud/fonts/bankgothicmdbt_medium.otf");
                if (path != null)
                {
                    try { _flightFont = new Font(Path.GetFullPath(path)) { name = "Flight HUD Bank Gothic" }; }
                    catch (Exception e) { Debug.LogWarning("MW2 flight HUD font: " + e.Message); }
                }
            }
            if (_flightText == null) _flightText = new GUIStyle(GUI.skin.label) { font = _flightFont, richText = false, padding = new RectOffset(), clipping = TextClipping.Clip };
            string translated = Mw2Lang.Tr(value);
            _flightText.font = _flightFont != null ? _flightFont : _flightFallbackFont;
            // Match COMMAND UI: use the system face for text Bank Gothic cannot render.
            if (_flightFont != null && !string.IsNullOrEmpty(translated))
                foreach (char c in translated)
                    if (c > '~' && !_flightFont.HasCharacter(c)) { _flightText.font = _flightFallbackFont; break; }
            _flightText.fontSize = Mathf.Max(9, Mathf.RoundToInt(size * FlightScale));
            // Bank Gothic is wider than the old monospace face; fit by measurement.
            var content = new GUIContent(translated);
            float measured = _flightText.CalcSize(content).x;
            if (measured > rect.width && measured > 0)
                _flightText.fontSize = Mathf.Max(8, Mathf.FloorToInt(_flightText.fontSize * rect.width / measured));
            _flightText.alignment = align;
            Color glow = color ?? FlightInk;
            glow.a *= FlightStyle.Glow * .18f;
            _flightText.normal.textColor = glow;
            if (FlightStyle.Glow > 0)
            {
                float spread = Mathf.Max(2, 2.5f * FlightScale);
                GUI.Label(new Rect(rect.x - spread, rect.y, rect.width, rect.height), translated, _flightText);
                GUI.Label(new Rect(rect.x + spread, rect.y, rect.width, rect.height), translated, _flightText);
                GUI.Label(new Rect(rect.x, rect.y - spread, rect.width, rect.height), translated, _flightText);
                GUI.Label(new Rect(rect.x, rect.y + spread, rect.width, rect.height), translated, _flightText);
            }
            _flightText.normal.textColor = new Color(0, .018f, .024f, .92f);
            float outline = Mathf.Max(1, FlightScale * .75f);
            GUI.Label(new Rect(rect.x - outline, rect.y, rect.width, rect.height), translated, _flightText);
            GUI.Label(new Rect(rect.x + outline, rect.y, rect.width, rect.height), translated, _flightText);
            GUI.Label(new Rect(rect.x, rect.y - outline, rect.width, rect.height), translated, _flightText);
            GUI.Label(new Rect(rect.x, rect.y + outline, rect.width, rect.height), translated, _flightText);
            _flightText.normal.textColor = color ?? FlightInk;
            GUI.Label(rect, translated, _flightText);
        }

        void FlightPanel(Rect rect, string title, bool frame = true)
        {
            float k = FlightScale;
            bool instrument = rect.y > Screen.height * .65f;
            if (frame) FlightFill(rect, new Color(.012f, .025f, .03f, Mathf.Max(FlightStyle.PanelOpacity, instrument ? .64f : .26f)));
            if (frame)
            {
                var edge = FlightInk; edge.a = .48f;
                FlightFill(new Rect(rect.x, rect.y, rect.width, 1), edge);
                FlightFill(new Rect(rect.x, rect.y, 1, 15 * k), edge);
                FlightFill(new Rect(rect.xMax - 1, rect.yMax - 15 * k, 1, 15 * k), edge);
                FlightFill(new Rect(rect.x, rect.yMax - 1, rect.width, 1), edge);
            }
            if (!string.IsNullOrEmpty(title)) FlightLabel(new Rect(rect.x + 8 * k, rect.y - 23 * k, rect.width - 16 * k, 20 * k), title, 12);
        }

        void FlightBar(Rect rect, float fraction, Color color)
        {
            var dim = color; dim.a = .15f; FlightFill(rect, dim);
            float gap = Mathf.Max(1, FlightScale * 2), width = rect.width / 20;
            for (int i = 0; i < 20; i++)
                if ((i + .5f) / 20 <= Mathf.Clamp01(fraction)) FlightFill(new Rect(rect.x + i * width, rect.y, Mathf.Max(1, width - gap), rect.height), color);
        }

        void DrawFlightStartup(float progress)
        {
            float k = FlightScale;
            var r = new Rect(Screen.width / 2f - 350 * k, Screen.height / 2f - 190 * k, 700 * k, 380 * k);
            // Fill the same clipped-corner silhouette as the outline, without a
            // rectangular quad protruding beyond its diagonal edges.
            float cut = 22 * k;
            Color glass = new Color(.005f, .018f, .008f, .67f);
            FlightFill(new Rect(r.x, r.y + cut, r.width, r.height - cut * 2), glass);
            int bands = Mathf.Max(1, Mathf.CeilToInt(cut));
            float band = cut / bands;
            for (int i = 0; i < bands; i++)
            {
                float inset = cut - i * band;
                FlightFill(new Rect(r.x + inset, r.y + i * band, r.width - inset * 2, band), glass);
                FlightFill(new Rect(r.x + inset, r.yMax - (i + 1) * band, r.width - inset * 2, band), glass);
            }
            Color ink = FlightInk;
            // Clipped corners suggest a projected combiner, leaving the cockpit visible.
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side < 0 ? r.x : r.xMax;
                float inward = -side * 22 * k;
                FlightLine(new Vector2(x, r.y + 22 * k), new Vector2(x + inward, r.y), ink);
                FlightLine(new Vector2(x + inward, r.y), new Vector2(x + inward * 2.5f, r.y), ink);
                FlightLine(new Vector2(x, r.y + 22 * k), new Vector2(x, r.y + 100 * k), ink);
                FlightLine(new Vector2(x, r.yMax - 22 * k), new Vector2(x + inward, r.yMax), ink);
                FlightLine(new Vector2(x + inward, r.yMax), new Vector2(x + inward * 2.5f, r.yMax), ink);
                FlightLine(new Vector2(x, r.yMax - 100 * k), new Vector2(x, r.yMax - 22 * k), ink);
            }
            FlightLabel(new Rect(r.x + 28 * k, r.y + 18 * k, r.width - 56 * k, 24 * k), "NEUROHELMET / SYSTEM INITIALIZATION", 15);
            FlightLabel(new Rect(r.x + 28 * k, r.y + 45 * k, r.width - 56 * k, 20 * k),
                string.IsNullOrEmpty(_combat.DisplayName) ? "MECH CONTROL INTERFACE" : _combat.DisplayName.ToUpperInvariant(), 12);
            if (progress < .42f)
            {
                string[] log = {
                    "POWER BUS ... INITIALIZING",
                    "REACTOR CONTROL ... LINK ESTABLISHED",
                    "NEUROHELMET ... SYNCHRONIZING",
                    "SENSOR INTERFACE ... ENUMERATING",
                    "WEAPON HARDPOINTS ... ENUMERATING",
                    "LOADING COMBAT DISPLAY"
                };
                float characters = progress / .42f * 6;
                for (int i = 0; i < log.Length; i++)
                {
                    int count = Mathf.Clamp(Mathf.FloorToInt((characters - i) * log[i].Length), 0, log[i].Length);
                    if (count == 0) continue;
                    FlightLabel(new Rect(r.x + 36 * k, r.y + (90 + i * 30) * k, r.width - 72 * k, 24 * k), log[i].Substring(0, count), 13);
                }
            }
            else
            {
                string[] titles = { "REACTOR", "SENSORS", "WEAPONS" };
                TryGetComponent<Mw2MechController>(out var controller);
                for (int column = 0; column < 3; column++)
                {
                    float x = r.x + (30 + column * 224) * k;
                    FlightLabel(new Rect(x, r.y + 88 * k, 200 * k, 24 * k), titles[column], 15);
                    float reveal = Mathf.Clamp01((progress - .42f - column * .1f) / .15f);
                    if (reveal <= 0) continue;
                    var tint = FlightInk; tint.a = reveal;
                    FlightLabel(new Rect(x, r.y + 118 * k, 200 * k, 22 * k), "SYNCHRONIZING", 11, tint);
                    if (column == 0)
                    {
                        FlightLabel(new Rect(x, r.y + 160 * k, 200 * k, 22 * k), "CORE TEMP  " + _combat.Heat.ToString("0"), 12, tint);
                        if (controller != null)
                        {
                            FlightLabel(new Rect(x, r.y + 191 * k, 200 * k, 22 * k), "WALK  " + (controller.MaxSpeedUnits / 105.49f * 10.74f).ToString("0") + " KM/H", 12, tint);
                            FlightLabel(new Rect(x, r.y + 222 * k, 200 * k, 22 * k), controller.HudJetFuel >= 0 ? "JUMP JETS FITTED" : "JUMP JETS NOT FITTED", 11, tint);
                        }
                    }
                    else if (column == 1)
                    {
                        FlightLabel(new Rect(x, r.y + 160 * k, 200 * k, 22 * k), RadarAvailable ? "RADAR AVAILABLE" : "RADAR UNAVAILABLE", 11, tint);
                        if (RadarAvailable) FlightLabel(new Rect(x, r.y + 191 * k, 200 * k, 22 * k), "RANGE  " + (RadarRange / 200000f).ToString("0.0") + " KM", 12, tint);
                        FlightLabel(new Rect(x, r.y + 222 * k, 200 * k, 22 * k), "ZOOM  X" + Zoom.ToString("0.0"), 12, tint);
                    }
                    else
                    {
                        int operational = 0, loaded = 0;
                        for (int i = 0; i < _combat.Weapons.Count; i++)
                        {
                            if (_combat.Works(i)) operational++;
                            if (_combat.Weapons[i].Ammo != 0) loaded++;
                        }
                        FlightLabel(new Rect(x, r.y + 160 * k, 200 * k, 22 * k), "MOUNTS  " + _combat.Weapons.Count, 12, tint);
                        FlightLabel(new Rect(x, r.y + 191 * k, 200 * k, 22 * k), "FUNCTIONAL  " + operational, 12, tint);
                        FlightLabel(new Rect(x, r.y + 222 * k, 200 * k, 22 * k), "LOADED / ENERGY  " + loaded, 11, tint);
                    }
                }
            }
            FlightLabel(new Rect(r.x + 28 * k, r.yMax - 65 * k, r.width - 56 * k, 22 * k),
                progress >= .94f ? "FINALIZING / AWAITING CONTROL RELEASE" : "STARTUP SEQUENCE  " + Mathf.FloorToInt(progress * 100) + "%", 12);
            FlightBar(new Rect(r.x + 28 * k, r.yMax - 28 * k, r.width - 56 * k, 4 * k), progress, ink);
        }

        void DrawFlightGauges()
        {
            float k = FlightScale;
            if (CompassShown && CockpitView && !MissileCamera) DrawFlightAttitude();
            if (RadarMode == 1 && RadarAvailable) FlightPanel(GaugeRect(0), null, false);
            if (RadarMode == 1 || RadarMode == 2) DrawRadar(RadarRect());
            for (int i = 0; i < WindowGauges.Length; i++)
            {
                int g = WindowGauges[i], mode = WindowModes[i];
                if (mode == 0 || (g == 17 ? !RadarAvailable : WindowHidden(g))) continue;
                var r = GaugeRect(g);
                bool custom = mode >= 9 && mode <= 13;
                if (!custom)
                {
                    // Original draw routines retain target blanking, damage colours, and camera/map modes.
                    // The target view shares one backing with its identity strip (gauge 18).
                    if (mode == 8 && g == 17)
                    {
                        var strip = GaugeRect(18);
                        FlightPanel(Rect.MinMaxRect(Mathf.Min(r.x, strip.x) - 6 * k, Mathf.Min(r.y, strip.y) - 6 * k,
                            Mathf.Max(r.xMax, strip.xMax) + 6 * k, Mathf.Max(r.yMax, strip.yMax) + 6 * k), null);
                    }
                    else FlightPanel(r, g == 2 ? "SYSTEMS / DIAGNOSTICS" : "SENSOR / VIEW");
                    DrawWindow(g, mode); continue;
                }
                if (!TryGetComponent<Mw2MechController>(out var mc)) continue;
                if (mode == 9)
                {
                    FlightLabel(new Rect(r.x, r.y, r.width, 28 * k), mc.HudSpeedKph + " KM/H", 22);
                    FlightLabel(new Rect(r.x, r.y + 32 * k, r.width, 20 * k), (mc.Reverse ? "REV " : "THR ") + Mathf.RoundToInt(mc.Throttle * 100) + "%", 13);
                    DrawFlightSegmentedArc(1, mc.Throttle, "THROTTLE", FlightInk);
                    if (mc.Autopilot) FlightLabel(new Rect(r.x, r.y + 75 * k, r.width, 20 * k), "AUTOPILOT", 12);
                }
                else if (mode == 10)
                {
                    FlightLabel(new Rect(r.x, r.y, r.width, 23 * k), (mc.AltitudeUnits * 1000f / 65536f).ToString("0.0") + " M", 18);
                    if (mc.HudJetFuel >= 0)
                    {
                        FlightLabel(new Rect(r.x, r.y + 28 * k, r.width, 20 * k), "JUMP JETS", 12);
                        FlightBar(new Rect(r.x, r.y + 55 * k, r.width, 4 * k), mc.HudJetFuel / 1810f, FlightInk);
                    }
                }
                else if (mode == 13)
                {
                    FlightLabel(new Rect(r.x, r.y, r.width, 20 * k), (_combat.HeatRate > 0 ? "RISING " : _combat.HeatRate < 0 ? "COOLING " : "STABLE ") + _combat.HeatRate.ToString("+0.0;-0.0;0.0"), 13);
                    FlightLabel(new Rect(r.x, r.y + 28 * k, r.width, 20 * k),
                        "AMBIENT " + _combat.PlanetTemperature.ToString("+0;-0;0") + " C", 12,
                        _combat.PlanetTemperature > 50 ? new Color(1, .74f, .3f) : FlightInk);
                }
                else
                {
                    Color ink = _combat.Heat >= 80 || _combat.ShutdownSequence ? new Color(1, .33f, .2f) : FlightInk;
                    FlightLabel(new Rect(r.x, r.y, r.width, 28 * k), "HEAT " + _combat.Heat.ToString("0"), 20, ink);
                    FlightLabel(new Rect(r.x, r.y + 32 * k, r.width, 20 * k), (_combat.ShutdownSequence ? HeatLabel.ToUpperInvariant() : _combat.Heat >= 80 ? "CRITICAL" : "THERMAL LOAD"), 12, ink);
                    DrawFlightSegmentedArc(-1, _combat.Heat / 100f, "HEAT", ink);
                }
            }
            DrawTargetText();
            if (ObjectivesShown) DrawObjectives();
            if (CompassShown) DrawFlightCompass();
            if (WeaponRowsShown) DrawFlightWeapons();
            DrawFlightWarning();
        }

        void DrawFlightTargetIntel(Mw2MechCombat target)
        {
            float k = FlightScale;
            var view = GaugeRect(17);
            float x = view.xMax + 20 * k, y = GaugeRect(18).y;
            float width = 194 * k;
            // Group identical installed weapons so a laser bank reads as one entry.
            var types = new System.Collections.Generic.List<int>();
            foreach (var weapon in target.Weapons) if (!types.Contains(weapon.Def.Type)) types.Add(weapon.Def.Type);
            int rows = types.Count;
            float available = Screen.height - 32 * k - (y + 51 * k);
            float rowHeight = Mathf.Min(18 * k, available / Mathf.Max(1, rows));
            float listHeight = rows == 0 ? 20 * k : rows * rowHeight;
            FlightPanel(new Rect(x - 8 * k, y - 6 * k, width + 16 * k, 51 * k + listHeight + 12 * k), null);
            string model = string.IsNullOrEmpty(target.ModelName) ? target.MekName : target.ModelName;
            FlightLabel(new Rect(x, y, width, 22 * k), string.IsNullOrEmpty(model) ? "TARGET ANALYSIS" : model.ToUpperInvariant(), 13);
            string weight = target.Tons > 0 ? target.Tons + " T" : "MASS UNKNOWN";
            FlightLabel(new Rect(x, y + 24 * k, width, 20 * k), weight + "  /  " + (target.PowerState == 2 ? "ONLINE" : "OFFLINE"), 11);
            for (int row = 0; row < rows; row++)
            {
                int count = 0, working = 0;
                WeaponDef definition = null;
                for (int i = 0; i < target.Weapons.Count; i++)
                {
                    var weapon = target.Weapons[i];
                    if (weapon.Def.Type != types[row]) continue;
                    definition = weapon.Def; count++;
                    if (target.Works(i)) working++;
                }
                float atY = y + 51 * k + row * rowHeight;
                Color ink = working == 0 ? new Color(.5f,.58f,.51f) : FlightInk;
                DrawFlightWeaponIcon(new Vector2(x + 11 * k, atY + rowHeight / 2), definition, ink, Mathf.Min(1, rowHeight / (16 * k)));
                FlightLabel(new Rect(x + 27 * k, atY, width - 27 * k, rowHeight),
                    count + "x " + definition.Name + (working < count ? " [" + working + " OK]" : ""), 10, ink);
            }
            if (rows == 0) FlightLabel(new Rect(x, y + 51 * k, width, 20 * k), "NO WEAPONS DETECTED", 10);
        }

        void DrawFlightWarning()
        {
            string warning = _combat.ShutdownSequence ? (_combat.ShutdownOverridden ? "SHUTDOWN OVERRIDE" : "SHUTDOWN IMMINENT")
                : _combat.Heat >= 80 ? "CRITICAL HEAT" : null;
            if (warning == null) return;
            float k = FlightScale;
            var r = new Rect(Screen.width / 2f - 146 * k, Screen.height / 2f - 216 * k, 292 * k, 30 * k);
            Color ink = new Color(1, .38f, .22f);
            FlightFill(r, new Color(.1f, .015f, .005f, .78f));
            FlightFill(new Rect(r.x, r.y, 3 * k, r.height), ink);
            FlightFill(new Rect(r.xMax - 3 * k, r.y, 3 * k, r.height), ink);
            FlightLabel(r, warning, 15, ink, TextAnchor.MiddleCenter);
        }

        void DrawFlightTargetCue(Vector2 centre, float depth, float radius, Camera cam, int side, float acquisition)
        {
            float k = FlightScale;
            Color ink = side == 0 ? FlightInk : side == 2 ? new Color(1, .78f, .35f) : new Color(1, .38f, .32f);
            var safe = new Rect(42 * k, 64 * k, Screen.width - 84 * k, Screen.height - 128 * k);
            if (depth <= 0 || !safe.Contains(centre))
            {
                var mid = new Vector2(Screen.width / 2f, Screen.height / 2f);
                Vector2 direction = centre - mid;
                if (depth <= 0) direction = -direction;
                if (direction.sqrMagnitude < .001f) direction = Vector2.down;
                direction.Normalize();
                float distance = Mathf.Min((safe.width / 2) / Mathf.Max(.0001f, Mathf.Abs(direction.x)),
                    (safe.height / 2) / Mathf.Max(.0001f, Mathf.Abs(direction.y)));
                var tip = mid + direction * distance;
                var normal = new Vector2(-direction.y, direction.x);
                FlightLine(tip - direction * 14 * k + normal * 7 * k, tip, ink);
                FlightLine(tip, tip - direction * 14 * k - normal * 7 * k, ink);
                var label = tip - direction * 36 * k;
                FlightLabel(new Rect(label.x - 20 * k, label.y - 10 * k, 40 * k, 20 * k), "TGT", 10, ink, TextAnchor.MiddleCenter);
                return;
            }
            float extent = Mathf.Clamp(cam.projectionMatrix[0, 0] * Screen.width * .5f * radius / depth, 20 * k, 90 * k);
            extent += Mathf.Clamp(acquisition, 0, 38 * k);
            // Keep all corners inside the safe area for very close / peripheral targets.
            extent = Mathf.Min(extent, centre.x - safe.x, safe.xMax - centre.x, centre.y - safe.y, safe.yMax - centre.y);
            float arm = Mathf.Min(11 * k, extent * .45f);
            for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            {
                var corner = centre + new Vector2(x, y) * extent;
                FlightLine(corner, corner - new Vector2(x * arm, 0), ink);
                FlightLine(corner, corner - new Vector2(0, y * arm), ink);
            }
        }

        void FlightLine(Vector2 a, Vector2 b, Color ink)
        {
            var matrix = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg, a);
            float thickness = Mathf.Max(1.2f, FlightScale);
            var underlay = new Color(0, .015f, .02f, ink.a * .7f);
            FlightFill(new Rect(a.x, a.y - 1, Vector2.Distance(a, b), thickness + 2), underlay);
            if (FlightStyle.Glow > 0)
            {
                var halo = ink; halo.a *= FlightStyle.Glow * .12f;
                float spread = Mathf.Max(2, 3 * FlightScale);
                FlightFill(new Rect(a.x - spread, a.y - spread, Vector2.Distance(a, b) + spread * 2, thickness + spread * 2), halo);
                halo.a *= 1.5f;
                FlightFill(new Rect(a.x - 1, a.y - 1, Vector2.Distance(a, b) + 2, thickness + 2), halo);
            }
            FlightFill(new Rect(a.x, a.y, Vector2.Distance(a, b), thickness), ink);
            GUI.matrix = matrix;
        }

        void DrawFlightSegmentedArc(int side, float fraction, string title, Color ink)
        {
            float k = FlightScale;
            var origin = new Vector2(Screen.width * .5f, Screen.height * .5f);
            // Curved reference rail with discrete transverse illuminated ticks.
            Vector2 Point(float t, float inset = 0) => origin + new Vector2(side * (398 - 23 * t * t - inset), t * 104) * k;
            var dim = ink; dim.a = .32f;
            for (int i = 0; i < 40; i++)
            {
                float a = -1 + i / 20f, b = -1 + (i + 1) / 20f;
                FlightLine(Point(a), Point(b), dim);
            }
            const int ticks = 32;
            int lit = Mathf.FloorToInt(Mathf.Clamp01(fraction) * ticks);
            for (int i = 0; i < ticks; i++)
            {
                float t = 1 - (i + .5f) * 2 / ticks;
                bool active = i < lit;
                Color tickInk = ink; tickInk.a *= active ? 1f : .12f;
                // Follow the local normal so every bar stays perpendicular to the arc.
                Vector2 tangent = (Point(t + .001f) - Point(t - .001f)).normalized;
                Vector2 normal = new Vector2(-tangent.y, tangent.x) * side;
                Vector2 basePoint = Point(t, 4);
                FlightLine(basePoint, basePoint + normal * (active ? 10 : 7) * k, tickInk);
            }
            for (int i = 0; i <= 4; i++)
            {
                float t = -1 + i * .5f;
                FlightLine(Point(t), Point(t, -8), dim);
            }
            float y = 1 - Mathf.Clamp01(fraction) * 2;
            var marker = Point(y, -13);
            FlightLine(marker, Point(y, -3), ink);
            FlightLabel(new Rect(origin.x + (side < 0 ? -473 : 414) * k, marker.y - 12 * k, 60 * k, 24 * k),
                Mathf.RoundToInt(Mathf.Clamp01(fraction) * 100) + "%", 16, ink, side < 0 ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft);
            FlightLabel(new Rect(origin.x + (side * 398 - 60) * k, origin.y + 122 * k, 120 * k, 22 * k), title, 12, ink, TextAnchor.MiddleCenter);
        }

        // Project world elevations through the actual cockpit camera: zoom, pitch and roll
        // move the ladder with the scene instead of displaying invented flight telemetry.
        void DrawFlightAttitude()
        {
            var cam = Camera.main;
            if (cam == null || cam.orthographic) return;
            float k = FlightScale;
            var centre = new Vector2(Screen.width * .5f, Screen.height * .5f);
            var clip = new Rect(centre.x - 164 * k, centre.y - 175 * k, 328 * k, 350 * k);
            float yaw = cam.transform.eulerAngles.y * Mathf.Deg2Rad;
            Vector3 forward = new Vector3(Mathf.Sin(yaw), 0, Mathf.Cos(yaw));
            Vector3 right = new Vector3(forward.z, 0, -forward.x);
            GUI.BeginGroup(clip);
            for (int pitch = -80; pitch <= 80; pitch += 5)
            {
                float angle = pitch * Mathf.Deg2Rad;
                Vector3 direction = forward * Mathf.Cos(angle) + Vector3.up * Mathf.Sin(angle);
                Vector3 point = cam.WorldToScreenPoint(cam.transform.position + direction * 100);
                if (point.z <= 0) continue;
                Vector3 side = cam.WorldToScreenPoint(cam.transform.position + (direction + right * .1f) * 100);
                var middle = new Vector2(point.x - clip.x, Screen.height - point.y - clip.y);
                var axis = new Vector2(side.x - point.x, point.y - side.y).normalized;
                var down = new Vector2(-axis.y, axis.x);
                Color ink = FlightInk; ink.a = pitch == 0 ? 1f : .8f;
                float span = (pitch == 0 ? 152 : 116) * k;
                float relativeY = Screen.height - point.y - centre.y;
                // Reserve the text zone below the pipper so ladder strokes cannot cross it.
                bool textZone = WeaponRowsShown && relativeY > 32 * k && relativeY < 106 * k;
                float gap = (textZone ? 104 : 26) * k;
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    var inner = middle + axis * gap * sign;
                    var outer = middle + axis * span * sign;
                    if (pitch < 0)
                    {
                        for (int dash = 0; dash < 4; dash++)
                            FlightLine(Vector2.Lerp(inner, outer, dash / 4f), Vector2.Lerp(inner, outer, (dash + .55f) / 4f), ink);
                    }
                    else FlightLine(inner, outer, ink);
                    FlightLine(outer, outer + down * (pitch < 0 ? -6 : 6) * k, ink);
                    if (pitch != 0) FlightLabel(new Rect(outer.x - 14 * k, outer.y - 23 * k, 28 * k, 18 * k), Mathf.Abs(pitch).ToString("00"), 10, ink, TextAnchor.MiddleCenter);
                }
            }
            GUI.EndGroup();
            Color datum = FlightInk; datum.a = .65f;
            FlightLine(centre + new Vector2(-38, 0) * k, centre + new Vector2(-17, 0) * k, datum);
            FlightLine(centre + new Vector2(-17, 0) * k, centre + new Vector2(0, 9) * k, datum);
            FlightLine(centre + new Vector2(0, 9) * k, centre + new Vector2(17, 0) * k, datum);
            FlightLine(centre + new Vector2(17, 0) * k, centre + new Vector2(38, 0) * k, datum);
        }

        void DrawFlightCompass()
        {
            float k = FlightScale;
            var r = GaugeRect(28);
            float heading = TryGetComponent<Mw2MechController>(out var mc) ? mc.HeadingDeg : transform.eulerAngles.y;
            heading = Mathf.Repeat(heading + (_twist != null ? _twist.Current : 0), 360);
            GUI.BeginGroup(r);
            for (int offset = -60; offset <= 60; offset++)
            {
                float degree = Mathf.Repeat(Mathf.Floor(heading) + offset, 360);
                if ((int)degree % 5 != 0) continue;
                float x = r.width / 2 + (Mathf.DeltaAngle(heading, degree) / 120f) * r.width;
                bool major = (int)degree % 30 == 0;
                FlightFill(new Rect(x, 20 * k, 1, (major ? 12 : 6) * k), FlightInk);
                if (major) FlightLabel(new Rect(x - 20 * k, 0, 40 * k, 18 * k), degree.ToString("000"), 11, null, TextAnchor.MiddleCenter);
            }
            FlightLine(new Vector2(r.width / 2 - 5 * k, 34 * k), new Vector2(r.width / 2, 26 * k), FlightInk);
            FlightLine(new Vector2(r.width / 2, 26 * k), new Vector2(r.width / 2 + 5 * k, 34 * k), FlightInk);
            FlightLabel(new Rect(r.width / 2 - 30 * k, 36 * k, 60 * k, 20 * k), heading.ToString("000") + "°", 13, null, TextAnchor.MiddleCenter);
            GUI.EndGroup();
            Vector3? where = null;
            if (_combat.Target != null && !_combat.Target.Destroyed) where = _combat.Target.transform.position;
            else if (_combat.TargetStructure != null && !_combat.TargetStructure.Destroyed) where = _combat.TargetStructure.Position;
            else if (_director != null && _combat.TargetNav >= 0 && _combat.TargetNav < _director.Navs.Count) where = _director.Navs[_combat.TargetNav].Position;
            if (where.HasValue)
            {
                var direction = where.Value - transform.position;
                float bearing = Mathf.DeltaAngle(heading, Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg);
                float x = r.center.x + Mathf.Clamp(bearing / 120f, -.5f, .5f) * r.width;
                FlightLabel(new Rect(x - 15 * k, r.y - 22 * k, 30 * k, 20 * k), bearing < -60 ? "<" : bearing > 60 ? ">" : "T", 13, new Color(1, .75f, .3f), TextAnchor.MiddleCenter);
            }
        }

        void DrawFlightWeapons()
        {
            float k = FlightScale;
            float leftY = Screen.height / 2f - 170 * k, rightY = leftY;
            // MEK section order: head, RT, CT, LT, RA, LA, RL, LL.
            int[] order = { 3, 5, 7, 1, 4, 6, 2, 0 };
            foreach (int section in order)
            {
                int count = 0;
                foreach (var w in _combat.Weapons)
                    if (w.Section == section && w.HudGauge >= 3 && w.HudGauge <= 16) count++;
                if (count == 0) continue;
                bool central = section == 0 || section == 2;
                int columns = central ? (section == 0 && count > 12 ? 4 : count > 8 ? 3 : count > 4 ? 2 : 1) : 1;
                int rows = (count + columns - 1) / columns;
                float cell = central && columns > 1 ? 204 : 224;
                float width = cell * columns * k, height = (26 + rows * 18) * k;
                bool left = section == 3 || section == 5 || section == 7;
                float x = central ? (Screen.width - width) / 2f : left ? 22 * k : Screen.width - 246 * k;
                float y = central ? section == 0 ? 12 * k : Screen.height - 32 * k - height : left ? leftY : rightY;
                if (!central) { if (left) leftY += height + 10 * k; else rightY += height + 10 * k; }
                var panel = new Rect(x, y, width, height);
                FlightPanel(panel, null);
                FlightLabel(new Rect(x + 8 * k, y + 2 * k, width - 16 * k, 20 * k),
                    MekLoadout.SectionNames[section].ToUpperInvariant(), 11);
                int row = 0;
                for (int i = 0; i < _combat.Weapons.Count; i++)
                {
                    var w = _combat.Weapons[i];
                    if (w.Section != section || w.HudGauge < 3 || w.HudGauge > 16) continue;
                    int col = row / rows, lineIndex = row++ % rows;
                    var line = new Rect(x + (col * cell + 5) * k, y + (24 + lineIndex * 18) * k, (cell - 10) * k, 17 * k);
                    bool works = _combat.Works(i) && w.Ammo != 0;
                    Color ink = !works ? new Color(.48f, .56f, .49f) : _combat.IsReady(i) ? FlightInk : new Color(1, .74f, .3f);
                    if (i == _combat.SelectedWeapon)
                    {
                        var fill = FlightInk; fill.a = .16f; FlightFill(line, fill);
                        FlightFill(new Rect(line.x, line.y, 2 * k, line.height), FlightInk);
                    }
                    DrawFlightWeaponIcon(new Vector2(line.x + 15 * k, line.center.y), w.Def, ink);
                    FlightLabel(new Rect(line.x + 30 * k, line.y, (cell - 119) * k, line.height), "G" + w.Group + " " + w.Def.Name, 10, ink);
                    FlightLabel(new Rect(line.x + (cell - 86) * k, line.y, 30 * k, line.height),
                        w.Ammo < 0 ? "--" : w.Ammo.ToString(), 10, ink, TextAnchor.MiddleRight);
                    FlightLabel(new Rect(line.x + (cell - 49) * k, line.y, 37 * k, line.height),
                        !works ? "OFF" : w.State == 2 ? "FIRE" : _combat.IsReady(i) ? "RDY" : "WAIT", 9, ink);
                }
            }
        }

        void DrawFlightWeaponIcon(Vector2 at, WeaponDef weapon, Color ink, float scale = 1)
        {
            float k = FlightScale * scale;
            void L(float x1, float y1, float x2, float y2) =>
                FlightLine(at + new Vector2(x1, y1) * k, at + new Vector2(x2, y2) * k, ink);
            if (weapon.IsAms)
            {
                L(-7, -5, 0, -7); L(0, -7, 7, -5); L(-7, -5, -5, 3);
                L(7, -5, 5, 3); L(-5, 3, 0, 7); L(0, 7, 5, 3);
            }
            else if (weapon.IsMissileType)
            {
                // Horizontal missile: pointed nose at right, large tail fins at left.
                L(-8, -2, 5, -2); L(5, -2, 10, 0); L(10, 0, 5, 2); L(5, 2, -8, 2);
                L(-8, -2, -8, 2);
                L(-6, -2, -9, -6); L(-9, -6, -9, 6); L(-9, 6, -6, 2);
                L(1, -2, -1, -5); L(-1, -5, -3, -2);
                L(1, 2, -1, 5); L(-1, 5, -3, 2);
                FlightFill(new Rect(at.x - 7 * k, at.y - k, 12 * k, 2 * k), ink);
            }
            else if (weapon.ProjectileType <= 2)
            {
                // Reference laser symbol: a long incoming beam and a radial flash.
                L(-11, 0, 3, 0);
                var flash = at + new Vector2(5, 0) * k;
                for (int ray = 0; ray < 8; ray++)
                {
                    float angle = ray * Mathf.PI / 4;
                    var direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    FlightLine(flash + direction * 2 * k, flash + direction * 6 * k, ink);
                }
                FlightFill(new Rect(flash.x - 2 * k, flash.y - 2 * k, 4 * k, 4 * k), ink);
            }
            else if (weapon.ProjectileType == 6)
            {
                L(-4, -6, 4, -6); L(4, -6, -2, 0); L(-2, 0, 4, 0);
                L(4, 0, -4, 7); L(-4, 7, -1, 1);
            }
            else
            {
                // Shell only, travelling left-to-right: flat base, driving band,
                // cylindrical body and a tapered ogive distinguish it from the finned missile.
                L(-10, -4, 2, -4); L(2, -4, 6, -3); L(6, -3, 10, 0);
                L(10, 0, 6, 3); L(6, 3, 2, 4); L(2, 4, -10, 4); L(-10, 4, -10, -4);
                L(-7, -4, -7, 4); L(-5, -4, -5, 4);
                FlightFill(new Rect(at.x - 9 * k, at.y - 2 * k, 11 * k, 4 * k), ink);
            }
        }

        // ChooseReticle (0x100333e1) remains the sole source of ready/locking/locked state.
        void DrawFlightReticle(Vector2 centre, HudSprite state)
        {
            float k = FlightScale;
            bool locked = state == ReticleLocked;
            bool waiting = state == ReticleNotReady || state == ReticleNoLock || state == ReticleLocking;
            Color ink = locked ? new Color(1, .78f, .3f) : waiting ? new Color(.9f, .85f, .4f) : FlightInk;
            // Compact winged pipper, visually separate from the fixed attitude datum.
            FlightLine(centre + new Vector2(-18, 0) * k, centre + new Vector2(-8, 0) * k, ink);
            FlightLine(centre + new Vector2(-8, 0) * k, centre + new Vector2(-4, 6) * k, ink);
            FlightLine(centre + new Vector2(4, 6) * k, centre + new Vector2(8, 0) * k, ink);
            FlightLine(centre + new Vector2(8, 0) * k, centre + new Vector2(18, 0) * k, ink);
            FlightFill(new Rect(centre.x - 1, centre.y - 1, 2, 2), ink);
            // Broken acquisition ring closes when the original weapon logic reports lock.
            float radius = (locked ? 23 : 28) * k;
            for (int segment = 0; segment < 48; segment++)
            {
                bool acquiring = state == ReticleLocking;
                if (acquiring && segment / 48f > _combat.HudLockProgress) continue;
                if (!locked && !acquiring && segment % 24 >= 7) continue;
                float a = segment * Mathf.PI / 24, b = (segment + 1) * Mathf.PI / 24;
                FlightLine(centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius,
                    centre + new Vector2(Mathf.Cos(b), Mathf.Sin(b)) * radius, ink);
            }
            string label = locked ? "LOCKED" : state == ReticleLocking ? "ACQUIRING" : state == ReticleNoLock ? "NO LOCK" : state == ReticleNotReady ? "NOT READY" : null;
            if (label != null) FlightLabel(new Rect(centre.x - 80 * k, centre.y - 65 * k, 160 * k, 20 * k), label, 12, ink, TextAnchor.MiddleCenter);

        }
        // Bottom of the objectives panel in the frame it was drawn, so the command computer can stack below it.
        float _flightObjectivesBottom;
        int _flightObjectivesFrame = -1;

        /// <summary>F12 summary of 0x10068a01 / 0x1006842b in the flight style: same entries, groups, states and time
        /// text, drawn on instrument glass with the HUD face instead of the original bitmap font.</summary>
        void DrawFlightObjectives(TeamOrders team)
        {
            float k = FlightScale;
            Color label = FlightInk; label.a = .7f;
            var rows = new System.Collections.Generic.List<(string label, string text, string status, Color color, bool indent)>();
            var gaps = new System.Collections.Generic.List<int>();
            if (Mw2MechCombat.NetGame && Mw2NetGame.Instance != null)
            {
                var net = Mw2NetGame.Instance;
                for (int i = 0; i < net.Units.Length; i++)
                    if (net.Units[i] != null && net.Units[i].gameObject.activeSelf)
                        rows.Add((null, $"{net.Net.PlayerName(net.Ids[i])} : {net.Scores[i]}", null, FlightInk, false));
                gaps.Add(rows.Count);
            }
            // Group order and half-line breaks of 0x10068a01: 1 | 2 | 4, 0 | 8.
            int[] groups = { 1, 2, 4, 0, 8 };
            foreach (int group in groups)
            {
                for (int i = 0; i < team.Orders.Count; i++)
                {
                    var o = team.Orders[i];
                    if (!o.Vital || o.Kind != group) continue;
                    string name = group == 1 ? "Target: " : group == 2 ? "Bonus: " : group == 8 ? "Return: " : "Bounty: ";
                    string text = o.Text ?? "";
                    var state = _director.StateOf(0, i);
                    bool done = state == Mw2MissionDirector.State.Succeeded;
                    bool failed = state == Mw2MissionDirector.State.Failed || state == Mw2MissionDirector.State.FailedOther;
                    Color color = done ? FlightInk : failed ? new Color(1, .38f, .32f) : new Color(.9f, .85f, .4f);
                    bool split = text.Length >= 0x20;
                    rows.Add((name, split ? text.Substring(0, 0x20) : text, done ? "Complete" : failed ? "InComplete" : "In progress", color, true));
                    if (split) rows.Add((null, text.Substring(0x20), null, color, true));
                }
                if (group != 4) gaps.Add(rows.Count);
            }
            float rowHeight = 22 * k, gap = 9 * k;
            int breaks = 0;
            foreach (int at in gaps) if (at > 0 && at < rows.Count) breaks++;
            float height = 46 * k + rows.Count * rowHeight + breaks * gap + 34 * k;
            var r = new Rect(Screen.width / 2f - 310 * k, Screen.height / 2f - 176 * k, 620 * k, height);
            FlightPanel(r, null);
            float pad = 14 * k;
            FlightLabel(new Rect(r.x + pad, r.y + 8 * k, r.width - pad * 2, 24 * k), "MISSION OBJECTIVES", 15);
            var rule = FlightInk; rule.a = .5f;
            FlightFill(new Rect(r.x + pad, r.y + 36 * k, r.width - pad * 2, 1), rule);
            float y = r.y + 46 * k, statusWidth = 120 * k, labelWidth = 92 * k;
            for (int i = 0; i < rows.Count; i++)
            {
                foreach (int at in gaps) if (at == i && i > 0) y += gap;
                var row = rows[i];
                float textX = r.x + pad + (row.indent ? labelWidth : 0);
                if (row.label != null) FlightLabel(new Rect(r.x + pad, y, labelWidth, rowHeight), row.label, 12, label);
                FlightLabel(new Rect(textX, y, r.xMax - pad - statusWidth - textX - 8 * k, rowHeight), row.text, 12);
                if (row.status != null)
                    FlightLabel(new Rect(r.xMax - pad - statusWidth, y, statusWidth, rowHeight), row.status, 12, row.color, TextAnchor.MiddleRight);
                y += rowHeight;
            }
            FlightFill(new Rect(r.x + pad, r.yMax - 32 * k, r.width - pad * 2, 1), rule);
            FlightLabel(new Rect(r.x + pad, r.yMax - 28 * k, r.width - pad * 2, 22 * k), MissionTimeText(), 12, label);
            _flightObjectivesBottom = r.yMax;
            _flightObjectivesFrame = Time.frameCount;
        }

        /// <summary>Command computer page (0x1003cb59) in the flight style: title, item numbers, texts and value
        /// column of the same page; below the objectives when both are open.</summary>
        void DrawFlightCommandMenu(MenuPage page)
        {
            float k = FlightScale;
            var numbers = ItemNumbers(page);
            float rowHeight = 24 * k, pad = 14 * k;
            float height = 46 * k + page.Items.Count * rowHeight + 10 * k;
            float y0 = Screen.height / 2f - 176 * k;
            if (ObjectivesShown && _flightObjectivesFrame == Time.frameCount) y0 = _flightObjectivesBottom + 14 * k;
            y0 = Mathf.Max(0, Mathf.Min(y0, Screen.height - height - 12 * k));
            var r = new Rect(Screen.width / 2f - 280 * k, y0, 560 * k, height);
            FlightPanel(r, null);
            FlightLabel(new Rect(r.x + pad, r.y + 8 * k, r.width - pad * 2, 24 * k), page.Title ?? "", 15);
            var rule = FlightInk; rule.a = .5f;
            FlightFill(new Rect(r.x + pad, r.y + 36 * k, r.width - pad * 2, 1), rule);
            Color dim = FlightInk; dim.a = .7f;
            float numberWidth = 28 * k, textX = r.x + pad + numberWidth + 8 * k, valueX = r.x + r.width * .52f;
            for (int i = 0; i < page.Items.Count; i++)
            {
                var item = page.Items[i];
                float y = r.y + 46 * k + i * rowHeight;
                if (numbers[i] >= 0)
                    FlightLabel(new Rect(r.x + pad, y, numberWidth, rowHeight), numbers[i].ToString(), 12, dim, TextAnchor.MiddleRight);
                float textWidth = (item.Value != null ? valueX - 8 * k : r.xMax - pad) - textX;
                FlightLabel(new Rect(textX, y, textWidth, rowHeight), item.Text ?? "", 12);
                if (item.Value != null)
                    FlightLabel(new Rect(valueX, y, r.xMax - pad - valueX, rowHeight), item.Value() ?? "", 12, dim);
            }
        }
    }
}

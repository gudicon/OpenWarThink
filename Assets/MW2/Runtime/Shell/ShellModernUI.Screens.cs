using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// HD layouts of the list screens of the shell (market, dealer, personnel, roster, weapon groups, inventory, finance,
    /// contracts, news). A screen is described by panels: rectangles of the original 640 x 480 picture whose text runs
    /// (ShellSurface.DisplayTexts, drawn by the original screen code) are laid out as table rows in an HD panel, and by
    /// actions: points of the original picture a click is sent to (PresentationClick). The screens' own code still draws,
    /// selects, prices and checks everything; this layer only places it.
    /// </summary>
    public static partial class ShellModernUI
    {
        sealed class SpecAction
        {
            public string Label; public int X, Y; public bool Primary;
            public SpecAction(string label, int x, int y, bool primary = false) { Label = label; X = x; Y = y; Primary = primary; }
        }

        sealed class SpecPanel
        {
            public string Title;
            public RectInt Source;             // original picture, x0 y0 x1 y1 as a rect
            public float Weight = 1;
            public int BodyTop, BodyBottom = 480;   // rows outside are headings / footers (not clickable)
            public bool Clickable, Model, ColonHeadings;
            public bool Page;                  // a text page: rows reflowed into headings, paragraphs and "key: value" lines
            public string Emblem;              // a picture panel instead of texts: "employer" (contract offer) or "comstar"
            public int ClickX = -1;            // original x a row click goes to (default: the row's first text)
            public bool ClickBottom;           // click a row at the last line of its hit zone (top + font 7 height - 1): the zone of the row above reaches into its top
            public SpecAction[] Actions = new SpecAction[0];
        }

        sealed class ScreenSpec
        {
            public SpecAction[] Tabs = new SpecAction[0];
            public SpecPanel[] Panels;
            public SpecAction[] Bottom = new SpecAction[0];
            public string Note;
        }

        static RectInt Src(int x0, int y0, int x1, int y1) => new RectInt(x0, y0, x1 - x0, y1 - y0);

        /// <summary>Spot coordinates are the centres of each screen's ShellRegions entries (see the screen classes).</summary>
        static readonly Dictionary<string, ScreenSpec> ScreenSpecs = new Dictionary<string, ScreenSpec>
        {
            // MechFactoryScreen (FUN_10038eb7): spots 0 exit, 1 sell, 2 buy, 3 figures, 4 / 5 next / previous.
            ["MechFactoryScreen"] = new ScreenSpec
            {
                Panels = new[]
                {
                    new SpecPanel { Title = "SELECTED MECH", Source = Src(20, 80, 245, 415), Model = true, Weight = .9f,
                        Actions = new[] { new SpecAction("Previous", 81, 442), new SpecAction("Specs", 127, 166), new SpecAction("Next", 177, 442) } },
                    new SpecPanel { Title = "MARKET", Source = Src(250, 85, 452, 335), BodyTop = 90, Clickable = true,
                        Actions = new[] { new SpecAction("Buy", 332, 398, true) } },
                    new SpecPanel { Title = "YOUR UNIT", Source = Src(455, 85, 640, 375), BodyTop = 90, BodyBottom = 335, Clickable = true,
                        Actions = new[] { new SpecAction("Sell", 535, 399) } }
                },
                Bottom = new[] { new SpecAction("Back", 550, 452) },
                Note = "DOUBLE CLICK A MECH TO BUY OR SELL"
            },
            // ArmsDealerScreen (FUN_10004455): spots 0 exit, 2..6 tabs, 7 sell, 8 buy, 9 repair.
            ["ArmsDealerScreen"] = new ScreenSpec
            {
                Tabs = new[] { new SpecAction("Missiles", 55, 25), new SpecAction("Energy", 147, 25), new SpecAction("Ballistic", 237, 25),
                    new SpecAction("Equipment", 326, 25), new SpecAction("Ammo", 416, 25) },
                Panels = new[]
                {
                    new SpecPanel { Title = "DETAILS", Source = Src(20, 280, 245, 400), Weight = .75f,
                        Actions = new[] { new SpecAction("Repair", 122, 442) } },
                    new SpecPanel { Source = Src(245, 85, 452, 335), BodyTop = 136, Clickable = true,
                        Actions = new[] { new SpecAction("Buy", 333, 396, true) } },
                    new SpecPanel { Source = Src(452, 85, 640, 375), BodyTop = 136, BodyBottom = 335, Clickable = true,
                        Actions = new[] { new SpecAction("Sell", 536, 396) } }
                },
                Bottom = new[] { new SpecAction("Back", 552, 452) },
                Note = "DOUBLE CLICK AN ITEM IN STOCK TO SELL IT"
            },
            // PersonnelScreen (FUN_1002ce0e): spots 0 hire, 1 fire, 2 exit.
            ["PersonnelScreen"] = new ScreenSpec
            {
                Panels = new[]
                {
                    new SpecPanel { Title = "BIOGRAPHY", Source = Src(30, 90, 185, 360), Weight = .8f },
                    new SpecPanel { Title = "YOUR UNIT", Source = Src(200, 85, 420, 360), Clickable = true, ColonHeadings = true,
                        Actions = new[] { new SpecAction("Fire", 313, 399) } },
                    new SpecPanel { Title = "AVAILABLE FOR HIRE", Source = Src(425, 85, 640, 360), Clickable = true, ColonHeadings = true,
                        Actions = new[] { new SpecAction("Hire", 530, 400, true) } }
                },
                Bottom = new[] { new SpecAction("Back", 551, 452) },
                Note = "DOUBLE CLICK A NAME TO HIRE OR FIRE"
            },
            // DutyRosterScreen (FUN_10025798): spots 0 exit, 2 / 3 previous / next mech.
            ["DutyRosterScreen"] = new ScreenSpec
            {
                Panels = new[]
                {
                    new SpecPanel { Source = Src(25, 95, 400, 420), BodyTop = 95, Clickable = true, ClickX = 160, Weight = 1.3f },
                    new SpecPanel { Title = "ASSIGNED MECH", Source = Src(420, 100, 640, 290), Model = true,
                        Actions = new[] { new SpecAction("Previous mech", 475, 314), new SpecAction("Next mech", 569, 314) } }
                },
                Bottom = new[] { new SpecAction("Back", 551, 452) },
                Note = "PICK A PILOT, THEN CHANGE THE MECH"
            },
            // WeaponGroupingScreen (FUN_1002ac31): spots 0 exit, 1 / 2 previous / next mech, 4 default.
            ["WeaponGroupingScreen"] = new ScreenSpec
            {
                Panels = new[]
                {
                    new SpecPanel { Title = "MECH", Source = Src(20, 70, 290, 345), Model = true,
                        Actions = new[] { new SpecAction("Previous mech", 106, 371), new SpecAction("Next mech", 200, 371) } },
                    new SpecPanel { Title = "WEAPONS", Source = Src(360, 80, 600, 420), BodyTop = 98, Clickable = true, Weight = 1.1f }
                },
                Bottom = new[] { new SpecAction("Default", 431, 452), new SpecAction("Back", 551, 452) },
                Note = "CLICK A WEAPON TO MOVE IT TO THE NEXT GROUP"
            },
            // InventoryScreen (FUN_100317e0): spots 0 exit, 1..6 tabs.
            ["InventoryScreen"] = new ScreenSpec
            {
                Tabs = new[] { new SpecAction("Mechs", 106, 58), new SpecAction("Missiles", 197, 58), new SpecAction("Energy", 286, 58),
                    new SpecAction("Ballistic", 376, 58), new SpecAction("Equipment", 466, 58), new SpecAction("Ammo", 557, 58) },
                Panels = new[]
                {
                    new SpecPanel { Title = "INVENTORY", Source = Src(70, 85, 360, 420), BodyTop = 122, Clickable = true, Weight = 1.25f,
                        // MechRowAt (InventoryScreen): row r is hit from its top for a font 7 height, taller than the font 11
                        // row step, so the top of a row still belongs to the row above.
                        ClickBottom = true },
                    new SpecPanel { Title = "PREVIEW", Source = Src(400, 100, 640, 330), Model = true }
                },
                Bottom = new[] { new SpecAction("Back", 551, 453) }
            },
            // FinanceScreen (FUN_1002941e): one text page, spot 0 exit.
            ["FinanceScreen"] = new ScreenSpec
            {
                Panels = new[] { new SpecPanel { Title = "MONTHLY STATEMENT", Source = Src(170, 100, 600, 410) } },
                Bottom = new[] { new SpecAction("Back", 551, 452) }
            },
            // ContractsScreen (FUN_1000b5e5): spots 0 accept, 1 exit, 2 / 3 previous / next offer.
            ["ContractsScreen"] = new ScreenSpec
            {
                Panels = new[]
                {
                    new SpecPanel { Title = "CONTRACT OFFER", Source = Src(40, 55, 600, 360), Page = true, Weight = 2.3f },
                    new SpecPanel { Title = "EMPLOYER", Emblem = "employer",
                        Actions = new[] { new SpecAction("Previous", 82, 402), new SpecAction("Next", 178, 402) } }
                },
                Bottom = new[] { new SpecAction("Back", 551, 452), new SpecAction("Accept", 450, 452, true) }
            },
            // NewsTerminalScreen (FUN_10051c0b): spots 0 exit, 2 / 3 scroll up / down.
            ["NewsTerminalScreen"] = new ScreenSpec
            {
                Panels = new[]
                {
                    new SpecPanel { Title = "COMSTAR TERMINAL", Source = Src(25, 60, 470, 450), Page = true, Weight = 2.3f },
                    new SpecPanel { Title = "COMSTAR", Emblem = "comstar",
                        Actions = new[] { new SpecAction("Page up", 412, 46), new SpecAction("Page down", 439, 46) } }
                },
                Bottom = new[] { new SpecAction("Back", 565, 448) }
            }
        };

        static bool HasSpec(string name) => ScreenSpecs.ContainsKey(name);

        static readonly Regex Numeric = new Regex(@"^[\s\d,\.\-+/:%()]*\d[\s\d,\.\-+/:%()]*$", RegexOptions.Compiled);

        static Color InkColor(int ink) =>
            ink == 0x11 ? Amber : ink == 0x22 ? new Color32(232, 199, 92, 255)
            : ink == 0x38 || ink == 0x3a || ink == 0x8f || ink == 0x9d ? new Color32(245, 109, 91, 255) : Ink;

        /// <summary>The frame of the button picture under an original point: 1 for a pressed or selected tab.</summary>
        static bool AnimDown(Mw2Shell s, int x, int y)
        {
            foreach (var a in s.Anims.DisplayItems)
                if (!a.Has(ShellAnim.Hidden | ShellAnim.Dead) && a.Frame == 1 && Buttons.ContainsKey(a.Name) &&
                    x >= a.X && x < a.X + a.W && y >= a.Y && y < a.Y + a.H) return true;
            return false;
        }

        static void DrawSpec(Mw2Shell s, string name, ScreenSpec spec, Rect r)
        {
            float k = Scale;
            var lines = TextLines(s.Surface.DisplayTexts);
            float top = r.y + 7 * k;

            var figures = FundsFigures(lines);
            if (spec.Tabs.Length > 0 || figures.Count > 0)
            {
                var strip = new Rect(r.x, top, r.width, 58 * k);
                PanelBox(strip);
                float fw = 175 * k, fx = strip.xMax - figures.Count * fw - 4 * k;
                float tabsW = (figures.Count > 0 ? fx : strip.xMax) - strip.x - 20 * k;
                if (spec.Tabs.Length > 0)
                {
                    float tw = Mathf.Min(170 * k, (tabsW - (spec.Tabs.Length - 1) * 8 * k) / spec.Tabs.Length);
                    for (int i = 0; i < spec.Tabs.Length; i++)
                    {
                        var t = spec.Tabs[i];
                        if (Action(new Rect(strip.x + 12 * k + i * (tw + 8 * k), strip.y + 9 * k, tw, 40 * k), t.Label, 1300 + i, false, AnimDown(s, t.X, t.Y)))
                            Click(s, t.X, t.Y);
                    }
                }
                for (int i = 0; i < figures.Count; i++)
                    LabMetric(new Rect(fx + i * fw, strip.y + 6 * k, fw - 14 * k, 46 * k), figures[i].caption, figures[i].value, figures[i].color.r > .9f && figures[i].color.g < .5f);
                top = strip.yMax + 14 * k;
            }

            float bottom = r.yMax - 63 * k, gap = 16 * k, total = 0;
            foreach (var p in spec.Panels) total += p.Weight;
            float x = r.x, width = r.width - gap * (spec.Panels.Length - 1);
            for (int i = 0; i < spec.Panels.Length; i++)
            {
                var p = spec.Panels[i];
                var box = new Rect(x, top, width * p.Weight / total, bottom - 20 * k - top);
                x = box.xMax + gap;
                DrawSpecPanel(s, p, box, lines, i);
            }

            float bx = r.x;
            for (int i = 0; i < spec.Bottom.Length; i++)
            {
                var a = spec.Bottom[i];
                float w = a.Primary ? 240 * k : 180 * k;
                var rect = a.Primary ? new Rect(r.xMax - w, bottom, w, 48 * k) : new Rect(bx, bottom, w, 48 * k);
                if (!a.Primary) bx += w + 14 * k;
                if (Action(rect, a.Label, 1350 + i, a.Primary)) Click(s, a.X, a.Y);
            }
            if (spec.Note != null)
                Label(new Rect(bx + 10 * k, bottom, r.xMax - bx - 270 * k, 48 * k), spec.Note, 10, Muted, false, TextAnchor.MiddleCenter);
        }

        /// <summary>Funds, price and balance of ShellFunds (font 7 at x 484..624, y 8..50) as captions and figures.</summary>
        static List<(string caption, string value, Color color)> FundsFigures(List<ShellSurface.DisplayText> lines)
        {
            var funds = lines.FindAll(t => t.X >= 470 && t.Y < 60);
            var figures = new List<(string caption, string value, Color color)>();
            foreach (var row in Rows(funds))
            {
                string caption = null, value = null;
                foreach (var t in row) { if (Numeric.IsMatch(t.Text)) value = t.Text.Trim(); else caption = t.Text.Trim().TrimEnd(':'); }
                if (caption == null || value == null) continue;
                string upper = caption.ToUpperInvariant();
                if (upper == "BAL") upper = "BALANCE";
                figures.Add((upper, value, value.StartsWith("-") ? new Color32(245, 109, 91, 255) : Ink));
            }
            return figures;
        }

        /// <summary>Text runs grouped into rows by their original y (a row's texts share it within two pixels).</summary>
        static List<List<ShellSurface.DisplayText>> Rows(List<ShellSurface.DisplayText> texts)
        {
            var sorted = new List<ShellSurface.DisplayText>(texts);
            sorted.Sort((p, q) => p.Y != q.Y ? p.Y.CompareTo(q.Y) : p.X.CompareTo(q.X));
            var rows = new List<List<ShellSurface.DisplayText>>();
            foreach (var t in sorted)
            {
                var last = rows.Count > 0 ? rows[rows.Count - 1] : null;
                if (last != null && Math.Abs(last[0].Y - t.Y) <= 2) last.Add(t);
                else rows.Add(new List<ShellSurface.DisplayText> { t });
            }
            foreach (var row in rows) row.Sort((p, q) => p.X.CompareTo(q.X));
            return rows;
        }

        static void DrawSpecPanel(Mw2Shell s, SpecPanel p, Rect box, List<ShellSurface.DisplayText> lines, int index)
        {
            float k = Scale;
            PanelBox(box);
            float head = p.Title != null ? 44 * k : 16 * k;
            if (p.Title != null) Label(new Rect(box.x + 18 * k, box.y + 12 * k, box.width - 36 * k, 25 * k), p.Title, 13, Ink, true);
            float actions = p.Actions.Length > 0 ? 62 * k : 0;
            var inner = new Rect(box.x + 16 * k, box.y + head, box.width - 32 * k, box.height - head - actions - 10 * k);

            var src = p.Source;
            var texts = lines.FindAll(t => t.X + t.W / 2 >= src.xMin && t.X + t.W / 2 < src.xMax && t.Y + t.H / 2 >= src.yMin && t.Y + t.H / 2 < src.yMax);
            var rows = Rows(texts);
            var tableArea = inner;
            if (p.Model)
            {
                // The name and any figures stay at the top; the mech's picture becomes the 3D model below them.
                float used = 0;
                if (rows.Count > 0) used = Mathf.Min(inner.height, (rows[rows.Count - 1][0].Y + 14 - rows[0][0].Y) * 2.3f * k + 10 * k);
                bool figuresShown = rows.Count > 3;
                var stage = new Rect(inner.x, inner.y + (figuresShown ? used : Mathf.Min(used, 40 * k)), inner.width, inner.height - (figuresShown ? used : Mathf.Min(used, 40 * k)));
                if (!figuresShown && stage.height > 80 * k)
                {
                    GUI.DrawTexture(stage, _glow);
                    ModelStage(stage);
                    if (ShellModernPreview.Picture(s, stage)) ShellModernPreview.Inspect(stage);
                }
                tableArea = new Rect(inner.x, inner.y, inner.width, figuresShown ? inner.height : Mathf.Min(used, 40 * k));
            }
            if (p.Emblem != null) DrawEmblemPanel(s, p, inner);
            else if (p.Page) DrawPage(rows, tableArea);
            else DrawTable(s, p, rows, tableArea, index);

            if (p.Actions.Length > 0)
            {
                float aw = (box.width - 28 * k - (p.Actions.Length - 1) * 8 * k) / p.Actions.Length;
                for (int i = 0; i < p.Actions.Length; i++)
                {
                    var a = p.Actions[i];
                    var rect = new Rect(box.x + 14 * k + i * (aw + 8 * k), box.yMax - 56 * k, aw, 42 * k);
                    if (Action(rect, a.Label, 1400 + index * 10 + i, a.Primary, AnimDown(s, a.X, a.Y))) Click(s, a.X, a.Y);
                }
            }
        }

        static void DrawTable(Mw2Shell s, SpecPanel p, List<List<ShellSurface.DisplayText>> rows, Rect area, int index)
        {
            if (rows.Count == 0 || area.height < 10) return;
            float k = Scale;
            var src = p.Source;
            float sx = area.width / Mathf.Max(1, src.width);
            int firstY = rows[0][0].Y;
            // A model panel keeps only its name rows above the stage: they take the full row height.
            float sy = p.Model && rows.Count <= 3 ? 2.55f * k : Mathf.Min(area.height / Mathf.Max(1, src.yMax - firstY), 2.55f * k);
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                int y0 = row[0].Y, h0 = 0;
                foreach (var t in row) h0 = Math.Max(h0, t.H);
                float y = area.y + (y0 - firstY) * sy;
                if (y + h0 * sy > area.yMax + 2) break;
                bool heading = y0 < p.BodyTop || y0 > p.BodyBottom ||
                    p.ColonHeadings && row.Count == 1 && row[0].Text.TrimEnd().EndsWith(":");
                bool clickable = p.Clickable && !heading;
                bool selected = false;
                foreach (var t in row) selected |= t.Ink == 0x11;
                selected &= clickable;
                var band = new Rect(area.x - 6 * k, y - 2 * k, area.width + 12 * k, Mathf.Max(h0 * sy, 16 * k) + 4 * k);
                if (clickable)
                {
                    float hv = HoverAmount(band, 1500 + index * 100 + i, selected);
                    Fill(band, selected ? new Color(.22f, .23f, .22f, .95f) : new Color(1, 1, 1, .025f + .05f * hv));
                    if (selected) { Frame(band, Amber); Fill(new Rect(band.x, band.y, 2 * k, band.height), Amber); }
                }
                for (int j = 0; j < row.Count; j++)
                {
                    var t = row[j];
                    // Rows at the scale's row size (titles of font 11 a step above) unless the panel is too dense for it.
                    float size = Mathf.Clamp(t.H * sy / k * .8f, 12, t.H >= 12 ? 17 : 15);
                    Color color = heading ? (t.H >= 12 ? Ink : Soft) : InkColor(t.Ink);
                    if (heading && t.H < 12) size = Mathf.Min(size, 12);
                    float tx = area.x + (t.X - src.xMin) * sx;
                    var text = t.Text.Trim();
                    if (Numeric.IsMatch(text) && j > 0)
                    {
                        float right = area.x + (t.X + t.W - src.xMin) * sx;
                        Label(new Rect(right - 220 * k, y, 220 * k, band.height - 4 * k), text, size, color, heading && t.H >= 12, TextAnchor.MiddleRight);
                    }
                    else
                    {
                        float limit = j + 1 < row.Count ? area.x + (row[j + 1].X - src.xMin) * sx - 10 * k : area.xMax;
                        Label(new Rect(tx, y, Mathf.Max(30 * k, limit - tx), band.height - 4 * k), text, size, color, heading && t.H >= 12);
                    }
                }
                if (clickable && GUI.Button(band, GUIContent.none, GUIStyle.none))
                    Click(s, p.ClickX >= 0 ? p.ClickX : row[0].X + 2, p.ClickBottom ? y0 + s.Font7.Height - 1 : y0 + 2);
            }
        }
    }
}

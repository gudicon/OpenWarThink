using System;
using System.Collections.Generic;
using UnityEngine;

namespace MW2.Shell
{
    public static partial class ShellModernUI
    {
        static string _labSearch = "";
        static Vector2 _labScroll;
        static int _labTab = -1;
        static MechRecord _labMech;
        static readonly string[] LabSections = { "Head", "Right torso", "Center torso", "Left torso", "Right arm", "Left arm", "Right leg", "Left leg" };
        static readonly Vector2Int[] LabSectionTargets = { new Vector2Int(119,139), new Vector2Int(88,125), new Vector2Int(119,190), new Vector2Int(149,125),
            new Vector2Int(42,180), new Vector2Int(190,180), new Vector2Int(55,280), new Vector2Int(187,280) };

        static string Tonnes(int hundredths) => (hundredths / 100f).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " T";

        static void LabMetric(Rect box, string caption, string value, bool warning = false)
        {
            Label(new Rect(box.x, box.y, box.width, box.height * .38f), caption, 10, Soft);
            Label(new Rect(box.x, box.y + box.height * .35f, box.width, box.height * .65f), value, 20, warning ? new Color32(245, 109, 91, 255) : Ink, true);
        }

        static string _instantStatKey;
        static MechRecord _instantStats;
        static MechRecord InstantStats(Mw2Shell s)
        {
            int slot = InstantAction.Selected, chassis = InstantAction.Chassis[slot];
            if (chassis < 0) return null;
            if (InstantAction.VariantOn[slot] && InstantAction.VariantMech[slot] != null) return InstantAction.VariantMech[slot];
            string name = InstantAction.SlotMek(slot < 3 ? 0 : 1, slot % 3);
            if (string.IsNullOrEmpty(name)) name = s.Data.Tables.MechCode(chassis) + "00std";
            string key = chassis + ":" + name;
            if (_instantStatKey != key)
            {
                _instantStatKey = key; _instantStats = null;
                try { _instantStats = MechRecord.FromMek(name, InstantAction.LoadMek(s.Data, name), s.Data.Tables, () => 0); }
                catch (Exception e) { Debug.LogWarning("COMMAND mech statistics: " + e.Message); }
            }
            return _instantStats;
        }

        static void InstantMetrics(Mw2Shell s, Rect box)
        {
            var m = InstantStats(s);
            if (m == null) return;
            float w = box.width / 4;
            string[] names = { "WALK / RUN", "ENGINE", "ARMOR", "HEAT SINKS" };
            string[] values = { m.I32(0x280) + " / " + m.I32(0x284) + " MP", m.I32(0x210).ToString(), m.I32(0x25c).ToString(), (10 + Math.Max(0, (m.I32(0x22c) + 50) / 100)).ToString() };
            for (int i = 0; i < 4; i++)
            {
                if (i > 0) Fill(new Rect(box.x + i * w - 10 * Scale, box.y + 5 * Scale, 1, box.height - 10 * Scale), Edge);
                LabMetric(new Rect(box.x + i * w, box.y, w - 13 * Scale, box.height), names[i], values[i]);
            }
        }

        static void ModelStage(Rect stage)
        {
            float k = Scale, cy = stage.y + stage.height * .87f;
            float rx = Mathf.Min(stage.width * .35f, stage.height * .46f), ry = rx * .17f;
            for (int ring = 0; ring < 2; ring++)
            {
                float f = ring == 0 ? 1 : .88f;
                for (int i = 0; i < 48; i++)
                {
                    float a = i * Mathf.PI * 2 / 48, b = (i+1) * Mathf.PI * 2 / 48;
                    var from = new Vector2(stage.center.x + Mathf.Cos(a)*rx*f, cy + Mathf.Sin(a)*ry*f);
                    var to = new Vector2(stage.center.x + Mathf.Cos(b)*rx*f, cy + Mathf.Sin(b)*ry*f);
                    Line(from,to,ring == 0 ? new Color(.36f,.46f,.51f,.4f) : new Color(Amber.r,Amber.g,Amber.b,.13f), Mathf.Max(1,k));
                }
            }
            for (int i = -1; i <= 1; i++)
            {
                float x = stage.center.x + i * rx;
                Fill(new Rect(x-1,cy+ry+5*k,2,5*k), new Color(.5f,.6f,.65f,.25f));
            }
        }

        static void DrawLab(Mw2Shell s, Rect r)
        {
            var mech = CustomizingScreen.PresentationMech;
            if (mech == null) return;
            float k = Scale;
            if (_labMech != mech) { _labMech = mech; _labSearch = ""; _labScroll = Vector2.zero; }
            if (_labTab != CustomizingScreen.PresentationTab) { _labTab = CustomizingScreen.PresentationTab; _labScroll = Vector2.zero; }
            int section = Mathf.Clamp(CustomizingScreen.PresentationSection, 0, 7);
            int used = mech.I32(0x204), max = mech.I32(0x200);
            var status = new Rect(r.x, r.y + 7 * k, r.width, 74 * k);
            PanelBox(status);
            int index = s.Data.Tables.FindMech(mech.Code);
            string chassis = index >= 0 ? s.Data.Tables.MechName(index) : mech.Name;
            string variant = mech.Str(0x100, 0x3a);
            bool cycling = s.Career.Mode != 2 && s.Career.UnitMechs.Count > 1;
            Label(new Rect(status.x + 20 * k, status.y + 9 * k, status.width * .34f - (cycling ? 90 * k : 0), 30 * k), chassis.ToUpperInvariant(), 25, Ink, true);
            if (cycling)
            {
                float cx = status.x + status.width * .34f - 70 * k;
                if (Action(new Rect(cx, status.y + 20 * k, 32 * k, 32 * k), "‹", 1070)) Click(s, 70, 400);
                if (Action(new Rect(cx + 40 * k, status.y + 20 * k, 32 * k, 32 * k), "›", 1071)) Click(s, 170, 400);
            }
            Label(new Rect(status.x + 21 * k, status.y + 42 * k, status.width * .34f, 20 * k), string.IsNullOrEmpty(variant) ? "BATTLEMECH CONFIGURATION" : variant, 11, Muted);
            float metricX = status.x + status.width * .41f, mw = status.width * .18f;
            LabMetric(new Rect(metricX, status.y + 11 * k, mw, 48 * k), "MASS / LIMIT", Tonnes(used) + " / " + Tonnes(max), used > max);
            LabMetric(new Rect(metricX + mw, status.y + 11 * k, mw, 48 * k), "FREE", Tonnes(max - used), used > max);
            LabMetric(new Rect(metricX + 2 * mw, status.y + 11 * k, mw, 48 * k), "ENGINE", mech.I32(0x210).ToString() + (mech.I32(0x20c) >= 10000 ? " XL" : " STD"));
            Fill(new Rect(status.x + 1, status.yMax - 3 * k, (status.width - 2) * Mathf.Clamp01((float)used / Math.Max(max, 1)), 2 * k), used > max ? new Color32(245,109,91,255) : Amber);

            string[] tabs = { "Missiles", "Energy", "Ballistic", "Equipment", "Ammo" };
            int[] tabIds = { 2, 3, 4, 5, 6 };
            float tabW = (r.width - 4 * 8 * k) / 5;
            for (int i = 0; i < 5; i++)
                if (Action(new Rect(r.x + i * (tabW + 8 * k), r.y + 93 * k, tabW, 42 * k), tabs[i], 1000 + i, false, _labTab == tabIds[i]))
                    Click(s, 54 + 90 * i, 26);

            float top = r.y + 148 * k, height = r.yMax - 83 * k - top, gap = 16 * k;
            float leftW = r.width * .275f, midW = r.width * .275f;
            var left = new Rect(r.x, top, leftW, height);
            var middle = new Rect(left.xMax + gap, top, midW, height);
            var right = new Rect(middle.xMax + gap, top, r.xMax - middle.xMax - gap, height);
            PanelBox(left); PanelBox(middle); PanelBox(right);
            Label(new Rect(left.x + 18 * k, left.y + 13 * k, left.width - 36 * k, 25 * k), "COMBAT PLATFORM", 13, Ink, true);
            var stage = new Rect(left.x + 10 * k, left.y + 41 * k, left.width - 20 * k, Mathf.Max(100 * k, left.height - 250 * k));
            GUI.DrawTexture(new Rect(stage.x, stage.y, stage.width, stage.height), _glow);
            ModelStage(stage);
            ShellModernPreview.Mech(s, mech, stage);
            ShellModernPreview.Inspect(stage);
            Label(new Rect(stage.x, stage.yMax - 18 * k, stage.width, 16 * k), "DRAG — ROTATE  /  WHEEL — ZOOM", 9, Muted, false, TextAnchor.MiddleCenter);
            float sy = left.yMax - 189 * k, sw = (left.width - 44 * k) / 2;
            for (int i = 0; i < 8; i++)
            {
                var box = new Rect(left.x + 16 * k + i % 2 * (sw + 12 * k), sy + i / 2 * 42 * k, sw, 35 * k);
                if (Action(box, LabSections[i], 1020 + i, false, i == section)) Click(s, LabSectionTargets[i].x, LabSectionTargets[i].y);
            }

            Label(new Rect(middle.x + 18 * k, middle.y + 13 * k, middle.width - 36 * k, 28 * k), LabSections[section].ToUpperInvariant(), 16, Ink, true);
            Label(new Rect(middle.x + 18 * k, middle.y + 44 * k, middle.width - 36 * k, 18 * k), "INSTALLED COMPONENTS", 10, Soft);
            var slots = new List<ShellItemList.Entry>(CustomizingScreen.PresentationSlots);
            float rowH = Mathf.Min(31 * k, (middle.height - 185 * k) / 12);
            bool removable = false;
            for (int i = 0; i < slots.Count; i++)
            {
                var entry = slots[i];
                bool selected = entry.State > 0;
                removable |= selected;
                var box = new Rect(middle.x + 14 * k, middle.y + 74 * k + i * rowH, middle.width - 28 * k, rowH - 3 * k);
                Fill(box, selected ? new Color(.22f,.23f,.22f,.95f) : i % 2 == 0 ? new Color(1,1,1,.035f) : new Color(0,0,0,.08f));
                if (selected) { Frame(box, Amber); Fill(new Rect(box.x, box.y, 2 * k, box.height), Amber); }
                Label(new Rect(box.x + 8 * k, box.y, 27 * k, box.height), (i + 1).ToString("00"), 10, Soft);
                string name = entry.Text?.Text ?? "";
                if (name == "-") name = "Empty slot";
                Label(new Rect(box.x + 39 * k, box.y, box.width - 46 * k, box.height), name, 13, name == "Empty slot" ? Soft : Ink);
                if (GUI.Button(box, GUIContent.none, GUIStyle.none)) Click(s, entry.X + 2, entry.Y + 2);
            }
            Label(new Rect(middle.x + 18 * k, middle.yMax - 89 * k, middle.width - 36 * k, 20 * k), slots.Count + " SLOTS IN SECTION", 10, Soft);
            if (Action(new Rect(middle.x + 14 * k, middle.yMax - 58 * k, middle.width - 28 * k, 42 * k), "Remove component", 1040, false, false, removable)) Click(s, 330, 398);

            DrawLabCatalog(s, right);
            float bottom = r.yMax - 63 * k;
            if (Action(new Rect(r.x, bottom, 125 * k, 48 * k), "Back", 1060)) Click(s, 550, 450);
            if (Action(new Rect(r.x + 139 * k, bottom, 155 * k, 48 * k), "Summary", 1061)) Click(s, 120, 450);
            if (Action(new Rect(r.x + 308 * k, bottom, 195 * k, 48 * k), "Variant name", 1062)) Click(s, 100, 65);
            int cost = CustomizingScreen.PresentationCost;
            string statusText = used > max ? "MASS LIMIT EXCEEDED" : s.Career.Mode == 1
                ? "WORK: " + cost.ToString("N0") + " CB  /  BALANCE: " + (s.Career.Funds-cost).ToString("N0") + " CB"
                : "CHANGES ARE CHECKED ON EXIT";
            Label(new Rect(r.xMax - 430 * k, bottom, 430 * k, 48 * k), statusText, 10, used > max || s.Career.Mode == 1 && cost > s.Career.Funds ? Amber : Muted, false, TextAnchor.MiddleRight);
        }

        internal static void FilterLabCatalog(string query) { _labSearch = query ?? ""; _labScroll = Vector2.zero; }
        static List<CustomizingScreen.CatalogView> FilterLabRows(List<CustomizingScreen.CatalogView> rows)
            => rows.FindAll(row => string.IsNullOrWhiteSpace(_labSearch) || row.Name.IndexOf(_labSearch.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
        internal static int LabFilterMatches => FilterLabRows(new List<CustomizingScreen.CatalogView>(CustomizingScreen.PresentationCatalog)).Count;

        static void DrawLabCatalog(Mw2Shell s, Rect panel)
        {
            float k = Scale;
            Label(new Rect(panel.x + 18 * k, panel.y + 13 * k, panel.width - 36 * k, 28 * k), "COMPONENT CATALOG", 16, Ink, true);
            var search = new Rect(panel.x + 15 * k, panel.y + 51 * k, panel.width - 30 * k, 34 * k);
            Fill(search, new Color(0,0,0,.25f)); Frame(search, Edge);
            var field = Type(14, Ink); field.padding = new RectOffset(10, 30, 0, 0);
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape && GUI.GetNameOfFocusedControl() == "command-lab-search")
            { FilterLabCatalog(""); GUI.FocusControl(null); Event.current.Use(); }
            GUI.SetNextControlName("command-lab-search");
            string value = GUI.TextField(search, _labSearch, field);
            if (value != _labSearch) FilterLabCatalog(value);
            if (string.IsNullOrEmpty(_labSearch) && GUI.GetNameOfFocusedControl() != "command-lab-search")
                Label(new Rect(search.x + 10 * k, search.y, search.width - 40 * k, search.height), "Search by name…", 13, Soft);
            if (_labSearch.Length > 0 && GUI.Button(new Rect(search.xMax - 30 * k, search.y, 30 * k, search.height), "×", Type(19, Soft))) FilterLabCatalog("");
            var all = new List<CustomizingScreen.CatalogView>(CustomizingScreen.PresentationCatalog);
            var filtered = FilterLabRows(all);
            Label(new Rect(panel.x + 19 * k, panel.y + 93 * k, panel.width - 38 * k, 19 * k), "FOUND: " + filtered.Count + " / " + all.Count, 10, Soft);
            var view = new Rect(panel.x + 14 * k, panel.y + 118 * k, panel.width - 28 * k, Mathf.Max(80 * k, panel.height - 250 * k));
            float rowH = 37 * k;
            _labScroll = GUI.BeginScrollView(view, _labScroll, new Rect(0, 0, view.width - Mathf.Max(24, 26 * k), Mathf.Max(view.height, filtered.Count * rowH)), false, false);
            for (int i = 0; i < filtered.Count; i++)
            {
                var row = filtered[i];
                var box = new Rect(0, i * rowH, view.width - Mathf.Max(27, 29 * k), rowH - 4 * k);
                Fill(box, row.Selected ? new Color(.22f,.23f,.22f,.95f) : i % 2 == 0 ? new Color(1,1,1,.035f) : new Color(0,0,0,.08f));
                if (row.Selected) Frame(box, Amber);
                Label(new Rect(9 * k, box.y, box.width - 95 * k, box.height), row.Name, 14);
                Label(new Rect(box.width - 82 * k, box.y, 73 * k, box.height), row.Slots < 0 ? "—" : row.Slots + " sl.", 11, Soft, false, TextAnchor.MiddleRight);
                if (GUI.Button(box, GUIContent.none, GUIStyle.none)) Click(s, row.X, row.Y);
            }
            GUI.EndScrollView();
            if (filtered.Count == 0) Label(view, "No matches. Change the search.", 13, Muted, false, TextAnchor.MiddleCenter);
            var selected = all.Find(row => row.Selected);
            var detail = new Rect(panel.x + 18 * k, panel.yMax - 120 * k, panel.width - 36 * k, 49 * k);
            if (selected == null) Label(detail, "Pick a component to install.", 12, Muted);
            else
            {
                Label(new Rect(detail.x, detail.y, detail.width, 22 * k), selected.Name, 14, Amber, true);
                string note = selected.Stock < 0 ? "Available to install" : "In stock: " + selected.Stock;
                if (selected.Kind == 0)
                {
                    var weapon = s.Data.Tables.Weapon(selected.Index);
                    note = Tonnes(weapon.Mass) + "   /   " + weapon.Slots + " sl.   /   heat " + weapon.Heat + (selected.Stock >= 0 ? "  /  In stock: " + selected.Stock : "");
                }
                Label(new Rect(detail.x, detail.y + 26 * k, detail.width, 20 * k), note, 11, Soft);
            }
            if (Action(new Rect(panel.x + 14 * k, panel.yMax - 58 * k, panel.width - 28 * k, 42 * k), "INSTALL IN SECTION", 1050, true, false, selected != null)) Click(s, 530, 398);
        }
    }
}

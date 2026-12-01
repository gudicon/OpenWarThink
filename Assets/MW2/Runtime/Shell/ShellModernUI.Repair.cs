using System;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// HD layout of the repair bay (RepairScreen, screen function FUN_1005f0c6 0x1005f0c6). It only shows the screen's
    /// state; every action is a click on the original spot or list line, so the checks, prices and dialogs stay the
    /// original's. Section colours follow FUN_1004ae6f states and the list colours 0x22 / 0x3a of FUN_1005d3b4.
    /// </summary>
    public static partial class ShellModernUI
    {
        static readonly string[] RepairSections = { "Head", "Right torso", "Center torso", "Left torso", "Right arm", "Left arm", "Right leg", "Left leg" };
        static readonly string[] RepairShort = { "HEAD", "R. TORSO", "C. TORSO", "L. TORSO", "R. ARM", "L. ARM", "R. LEG", "L. LEG" };
        /// <summary>The mech seen from the front (its right side on the left), in units of a 6 x 5 grid.</summary>
        static readonly Rect[] RepairDiagram =
        {
            new Rect(2.25f, 0f, 1.5f, .9f),
            new Rect(1.05f, 1f, 1.12f, 1.75f), new Rect(2.25f, 1f, 1.5f, 2f), new Rect(3.83f, 1f, 1.12f, 1.75f),
            new Rect(0f, 1f, .97f, 2.3f), new Rect(5.03f, 1f, .97f, 2.3f),
            new Rect(1.15f, 3.1f, 1.6f, 1.9f), new Rect(3.25f, 3.1f, 1.6f, 1.9f)
        };
        static readonly Color RepairGood = new Color32(118, 196, 160, 255), RepairLight = new Color32(232, 199, 92, 255),
            RepairHeavy = new Color32(245, 109, 91, 255), RepairLost = new Color32(150, 60, 55, 255);
        static MechRecord _repairValueMech;
        static int _repairValueKey = int.MinValue, _repairValue;

        static Color RepairTone(int state) => state == 0 ? RepairGood : state == 1 ? RepairLight : state == 2 ? RepairHeavy : RepairLost;
        static string RepairStateName(int state) => state == 0 ? "INTACT" : state == 1 ? "DAMAGED" : state == 2 ? "CRITICAL" : "DESTROYED";

        /// <summary>Internal structure plus armour against the pristine copy, 0..1 (offsets of FUN_1005cb91 / FUN_1005cd15).</summary>
        static float RepairIntegrity(MechRecord m, MechRecord p, int section)
        {
            int o = 0x8e0 + section * 0x12;
            int full = Math.Max(0, p.I32(o)) + Math.Max(0, p.I32(o + 8)) + Math.Max(0, p.I32(o + 12));
            int now = Math.Max(0, m.I32(o)) + Math.Max(0, m.I32(o + 8)) + Math.Max(0, m.I32(o + 12));
            return full > 0 ? Mathf.Clamp01((float)now / full) : 1;
        }

        static void RepairRow(Mw2Shell s, Rect box, ShellItemList.Entry e, string caption, string value, Color tone, int id)
        {
            float k = Scale;
            bool selected = e.State > 0;
            float h = HoverAmount(box, id, selected);
            Fill(box, selected ? new Color(.22f, .23f, .22f, .95f) : Color.Lerp(new Color(1, 1, 1, .035f), new Color(1, 1, 1, .07f), h));
            if (selected) { Frame(box, Amber); Fill(new Rect(box.x, box.y, 2 * k, box.height), Amber); }
            Fill(new Rect(box.xMax - 6 * k, box.y + 6 * k, 3 * k, box.height - 12 * k), tone);
            Label(new Rect(box.x + 12 * k, box.y, box.width * .42f, box.height), caption, 13, Soft);
            Label(new Rect(box.x + box.width * .42f, box.y, box.width * .58f - 16 * k, box.height), value, 14, selected ? Amber : Ink, false, TextAnchor.MiddleRight);
            if (GUI.Button(box, GUIContent.none, GUIStyle.none)) Click(s, e.X + 2, e.Y + 2);
        }

        static void DrawRepair(Mw2Shell s, Rect r)
        {
            var mech = RepairScreen.PresentationMech;
            var pristine = RepairScreen.PresentationPristine;
            if (mech == null || pristine == null) return;
            float k = Scale;
            var c = s.Career;
            int section = Mathf.Clamp(RepairScreen.PresentationSection, 0, 7);
            int price = RepairScreen.PresentationPrice;
            bool money = c.Mode != 0 && c.Mode != 2;    // ShellFunds hides the funds list in modes 0 and 2
            if (_repairValueMech != mech || _repairValueKey != price)
            {
                _repairValueMech = mech; _repairValueKey = price;
                _repairValue = ShellEconomy.MechPrice(mech, c.Year, s.Data.Tables);
            }

            // ---- status: the mech (FUN_1005d6ec name), tech year, value, funds / price / balance (DAT_100b89b8) ----
            var status = new Rect(r.x, r.y + 7 * k, r.width, 74 * k);
            PanelBox(status);
            int index = s.Data.Tables.FindMech(mech.Code);
            if (index < 0) index = s.Data.Tables.FindMech(mech.MekName);
            string chassis = index >= 0 ? s.Data.Tables.MechName(index) : mech.Name;
            string variant = mech.Str(0x100, 0x3a);
            bool cycling = c.UnitMechs.Count > 1;
            float nameW = status.width * .3f;
            Label(new Rect(status.x + 20 * k, status.y + 9 * k, nameW - (cycling ? 90 * k : 0), 30 * k), chassis.ToUpperInvariant(), 25, Ink, true);
            Label(new Rect(status.x + 21 * k, status.y + 42 * k, nameW, 20 * k), string.IsNullOrEmpty(variant) ? "BATTLEMECH" : variant, 11, Muted);
            if (cycling)
            {
                float cx = status.x + nameW - 70 * k;
                if (Action(new Rect(cx, status.y + 20 * k, 32 * k, 32 * k), "‹", 1170)) Click(s, 489, 343);    // spot 3
                if (Action(new Rect(cx + 40 * k, status.y + 20 * k, 32 * k, 32 * k), "›", 1171)) Click(s, 584, 343);   // spot 2
            }
            float mx = status.x + status.width * .34f, mw = (status.xMax - mx - 20 * k) / 5;
            LabMetric(new Rect(mx, status.y + 11 * k, mw - 12 * k, 48 * k), "TECH YEAR", mech.TechYear.ToString());
            LabMetric(new Rect(mx + mw, status.y + 11 * k, mw - 12 * k, 48 * k), "VALUE", Debriefing.Money(_repairValue));
            if (money)
            {
                LabMetric(new Rect(mx + 2 * mw, status.y + 11 * k, mw - 12 * k, 48 * k), "FUNDS", Debriefing.Money(c.Funds));
                LabMetric(new Rect(mx + 3 * mw, status.y + 11 * k, mw - 12 * k, 48 * k), "REPAIR COST", Debriefing.Money(price));
                LabMetric(new Rect(mx + 4 * mw, status.y + 11 * k, mw - 12 * k, 48 * k), "BALANCE", Debriefing.Money(c.Funds - price), c.Funds - price < 0);
            }

            float top = status.yMax + 14 * k, height = r.yMax - 83 * k - top, gap = 16 * k;
            var left = new Rect(r.x, top, r.width * .34f, height);
            var middle = new Rect(left.xMax + gap, top, r.width * .32f, height);
            var right = new Rect(middle.xMax + gap, top, r.xMax - middle.xMax - gap, height);
            PanelBox(left); PanelBox(middle); PanelBox(right);

            // ---- left: section diagram (spots 8..15) ----
            Label(new Rect(left.x + 18 * k, left.y + 13 * k, left.width - 36 * k, 25 * k), "SECTION STATUS", 13, Ink, true);
            var legend = new Rect(left.x + 18 * k, left.yMax - 38 * k, left.width - 36 * k, 22 * k);
            var area = new Rect(left.x + 22 * k, left.y + 52 * k, left.width - 44 * k, legend.y - left.y - 66 * k);
            float unit = Mathf.Min(area.width / 6, area.height / 5);
            var origin = new Vector2(area.center.x - unit * 3, area.center.y - unit * 2.5f);
            for (int i = 0; i < 8; i++)
            {
                var d = RepairDiagram[i];
                var box = new Rect(origin.x + d.x * unit, origin.y + d.y * unit, d.width * unit, d.height * unit);
                int state = mech.SectionState(i);
                bool selected = i == section;
                float h = HoverAmount(box, 1100 + i, selected);
                Color tone = RepairTone(state);
                Fill(box, new Color(tone.r, tone.g, tone.b, state == 3 ? .08f : .1f + .1f * h));
                Frame(box, selected ? Amber : Color.Lerp(new Color(tone.r, tone.g, tone.b, .55f), Amber, h));
                if (selected) Frame(new Rect(box.x - 2 * k, box.y - 2 * k, box.width + 4 * k, box.height + 4 * k), new Color(Amber.r, Amber.g, Amber.b, .45f));
                if (state == 3) Line(new Vector2(box.x + 4 * k, box.yMax - 4 * k), new Vector2(box.xMax - 4 * k, box.y + 4 * k), new Color(tone.r, tone.g, tone.b, .6f));
                float labelH = Mathf.Min(20 * k, box.height * .4f);
                Label(new Rect(box.x + 3 * k, box.center.y - labelH, box.width - 6 * k, labelH), RepairShort[i], 12, selected ? Amber : Ink, false, TextAnchor.MiddleCenter);
                int pct = Mathf.RoundToInt(RepairIntegrity(mech, pristine, i) * 100);
                Label(new Rect(box.x + 3 * k, box.center.y, box.width - 6 * k, labelH), state == 3 ? "LOST" : pct + "%", 11, tone, false, TextAnchor.MiddleCenter);
                if (GUI.Button(box, GUIContent.none, GUIStyle.none))
                {
                    var target = RepairScreen.SectionTarget(i);
                    Click(s, target.x, target.y);
                }
            }
            float lw = legend.width / 4;
            for (int i = 0; i < 4; i++)
            {
                Fill(new Rect(legend.x + i * lw, legend.center.y - 4 * k, 8 * k, 8 * k), RepairTone(i));
                Label(new Rect(legend.x + i * lw + 13 * k, legend.y, lw - 15 * k, legend.height), RepairStateName(i), 10, Soft);
            }

            // ---- middle: the selected section, armour / internals and criticals (list DAT_100b8d68) ----
            int st = mech.SectionState(section);
            Label(new Rect(middle.x + 18 * k, middle.y + 13 * k, middle.width - 140 * k, 28 * k), RepairSections[section].ToUpperInvariant(), 16, Ink, true);
            Label(new Rect(middle.xMax - 130 * k, middle.y + 13 * k, 112 * k, 28 * k), RepairStateName(st), 11, RepairTone(st), true, TextAnchor.MiddleRight);
            int o = 0x8e0 + section * 0x12;
            Color sectionTone = st == 1 ? RepairLight : st >= 2 ? RepairHeavy : Ink;
            float rowH = Mathf.Min(34 * k, (middle.height - 190 * k) / 14);
            float y = middle.y + 52 * k;
            var armor = RepairScreen.PresentationArmor;
            var internals = RepairScreen.PresentationInternals;
            if (armor != null)
            {
                string rear = pristine.I32(o + 12) < 0 ? "none" : mech.I32(o + 12) + " / " + pristine.I32(o + 12);
                RepairRow(s, new Rect(middle.x + 14 * k, y, middle.width - 28 * k, rowH - 3 * k), armor, "ARMOR",
                    "front " + mech.I32(o + 8) + " / " + pristine.I32(o + 8) + "    rear " + rear, sectionTone, 1130);
            }
            if (internals != null)
                RepairRow(s, new Rect(middle.x + 14 * k, y + rowH, middle.width - 28 * k, rowH - 3 * k), internals, "INTERNALS",
                    mech.I32(o) + " / " + pristine.I32(o), sectionTone, 1131);
            y += 2 * rowH + 14 * k;
            Label(new Rect(middle.x + 18 * k, y, middle.width - 36 * k, 18 * k), "CRITICAL STATUS", 10, Soft);
            y += 24 * k;
            int n = 0, slotCount = 0;
            foreach (var e in RepairScreen.PresentationCriticals)
            {
                int tone = RepairScreen.CriticalTone(e);
                if (tone < 0) continue;
                slotCount++;
                var box = new Rect(middle.x + 14 * k, y + n * rowH, middle.width - 28 * k, rowH - 3 * k);
                n++;
                bool selected = e.State > 0;
                string name = e.Text?.Text ?? "";
                bool empty = name == "-" || name.Length == 0;
                float h = empty ? 0 : HoverAmount(box, 1140 + e.Data, selected);
                Fill(box, selected ? new Color(.22f, .23f, .22f, .95f) : Color.Lerp(n % 2 == 1 ? new Color(1, 1, 1, .035f) : new Color(0, 0, 0, .08f), new Color(1, 1, 1, .07f), h));
                if (selected) { Frame(box, Amber); Fill(new Rect(box.x, box.y, 2 * k, box.height), Amber); }
                Label(new Rect(box.x + 8 * k, box.y, 27 * k, box.height), (e.Data + 1).ToString("00"), 10, Soft);
                Color ink = selected ? Amber : empty ? Soft : tone == 1 ? RepairLight : tone == 2 ? RepairHeavy : Ink;
                Label(new Rect(box.x + 39 * k, box.y, box.width - 130 * k, box.height), empty ? "Empty slot" : name, 13, ink);
                if (tone > 0)
                    Label(new Rect(box.xMax - 92 * k, box.y, 84 * k, box.height), tone == 1 ? "REPLACEABLE" : "NO SPARE", 9, ink, false, TextAnchor.MiddleRight);
                if (!empty && GUI.Button(box, GUIContent.none, GUIStyle.none)) Click(s, e.X + 2, e.Y + 2);
            }
            if (slotCount == 0) Label(new Rect(middle.x + 18 * k, y, middle.width - 36 * k, 24 * k), "No critical slots", 12, Muted);
            bool any = armor != null && armor.State > 0 || internals != null && internals.State > 0;
            foreach (var e in RepairScreen.PresentationCriticals) any |= e.State > 0;
            if (Action(new Rect(middle.x + 14 * k, middle.yMax - 58 * k, middle.width - 28 * k, 42 * k), "Repair selected", 1150, false, false, any))
                Click(s, 333, 397);    // spot 6

            // ---- right: the mech (the "a<code>" picture of FUN_1005ede4) ----
            Label(new Rect(right.x + 18 * k, right.y + 13 * k, right.width - 36 * k, 25 * k), "COMBAT PLATFORM", 13, Ink, true);
            var stage = new Rect(right.x + 10 * k, right.y + 41 * k, right.width - 20 * k, right.height - 51 * k);
            GUI.DrawTexture(stage, _glow);
            ModelStage(stage);
            ShellModernPreview.Mech(s, mech, stage);
            ShellModernPreview.Inspect(stage);
            Label(new Rect(stage.x, stage.yMax - 18 * k, stage.width, 16 * k), "DRAG — ROTATE  /  WHEEL — ZOOM", 9, Muted, false, TextAnchor.MiddleCenter);

            // ---- bottom: spots 4 repair all, 5 clear, 0 accept ----
            float bottom = r.yMax - 63 * k;
            if (Action(new Rect(r.x, bottom, 190 * k, 48 * k), "Repair all", 1160)) Click(s, 118, 406);
            if (Action(new Rect(r.x + 204 * k, bottom, 170 * k, 48 * k), "Clear all", 1161, false, false, mech.Data[0x9cc] != 0)) Click(s, 118, 442);
            string note = money && price > c.Funds ? "NOT ENOUGH FUNDS FOR THESE REPAIRS"
                : "SELECT A SECTION, THEN A LINE TO REPAIR";
            Label(new Rect(r.x + 390 * k, bottom, r.width - 650 * k, 48 * k), note, 10, money && price > c.Funds ? Amber : Muted, false, TextAnchor.MiddleCenter);
            if (Action(new Rect(r.xMax - 240 * k, bottom, 240 * k, 48 * k), "Accept", 1162, true)) Click(s, 551, 451);   // spot 0
        }
    }
}

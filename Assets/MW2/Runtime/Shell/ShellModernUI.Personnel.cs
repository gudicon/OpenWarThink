using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// COMMAND layout of the personnel screen (PersonnelScreen, FUN_1002ce0e): the selected person's dossier as a card
    /// (portrait, call sign, gunnery and piloting grades, profile and career history) beside the unit and hiring lists.
    /// Everything shown comes from the screen's lists and the person's dossier text (DSSR); a row press selects the
    /// original list entry, Hire / Fire / Back are the screen's spots. Portraits are the mod's own pictures,
    /// shell/portraits/&lt;name&gt;.jpg (or .png), looked up by the person's name in lower case with dashes; without one a monogram is drawn.
    /// </summary>
    public static partial class ShellModernUI
    {
        static readonly Dictionary<string, Texture2D> Portraits = new Dictionary<string, Texture2D>();
        static Vector2 _personScroll, _dossierScroll;
        static string _dossierName;

        sealed class Dossier
        {
            public string Callsign = "", Gunnery = "", Piloting = "";
            public readonly List<(string heading, string text)> Sections = new List<(string, string)>();
        }

        static readonly Regex DossierKey = new Regex(@"^\s*(Callsign|Gunnery Rating|Gunnery|Pilot Rating|Piloting)\s*:\s*(.*)$", RegexOptions.IgnoreCase);
        static readonly Regex DossierHeading = new Regex(@"^\s*(Psychological Profile|Profile|Career History|History)\s*:\s*(.*)$", RegexOptions.IgnoreCase);

        /// <summary>The dossier's leading "key: value" lines and its sections; lines of a section are joined into one text.</summary>
        static readonly Dictionary<string, Dossier> Dossiers = new Dictionary<string, Dossier>();

        static Dossier ParseDossier(string text)
        {
            text ??= "";
            if (Dossiers.TryGetValue(text, out var known)) return known;
            var d = new Dossier();
            Dossiers[text] = d;
            string heading = null;
            var body = new StringBuilder();
            void Flush()
            {
                string t = Regex.Replace(body.ToString(), @"\s+", " ").Trim();
                if (t.Length > 0 || heading != null) d.Sections.Add((heading ?? "", t));
                body.Clear();
            }
            // ShellTextPage escapes written as two characters: \n new line, \s next page, \t tab, \c centre.
            string plain = text.Replace("\\n", "\n").Replace("\\s", "\n").Replace("\\t", " ").Replace("\\c", "").Replace("\r", "");
            // The stock dossiers hold '?' where the source text had a typographic apostrophe ("doesn?t", "?Mech"):
            // a '?' directly followed by a letter is never a question mark there.
            plain = Regex.Replace(plain, @"\?(?=[A-Za-z])", "'");
            foreach (string raw in plain.Split('\n'))
            {
                if (raw.Trim().Length == 0 && body.ToString().Trim().Length == 0) continue;
                var key = DossierKey.Match(raw);
                if (key.Success && heading == null && body.ToString().Trim().Length == 0)
                {
                    string k = key.Groups[1].Value.ToLowerInvariant(), v = key.Groups[2].Value.Trim();
                    if (k == "callsign") d.Callsign = v;
                    else if (k.StartsWith("gunnery")) d.Gunnery = v;
                    else d.Piloting = v;
                    continue;
                }
                var h = DossierHeading.Match(raw);
                if (h.Success)
                {
                    if (heading != null || body.Length > 0) Flush();
                    heading = h.Groups[1].Value.ToUpperInvariant();
                    body.Append(h.Groups[2].Value).Append(' ');
                    continue;
                }
                body.Append(raw.Replace('\t', ' ')).Append(' ');
            }
            Flush();
            return d;
        }

        /// <summary>A letter grade as a share of the scale A+ (best) .. F, for the meter beside it.</summary>
        static float GradeShare(string grade)
        {
            if (string.IsNullOrEmpty(grade)) return 0;
            int letter = "FEDCBA".IndexOf(char.ToUpperInvariant(grade[0]));
            if (letter < 0) return 0;
            float v = letter + (grade.EndsWith("+") ? .33f : grade.EndsWith("-") ? -.33f : 0);
            return Mathf.Clamp01((v + 1) / 5.33f);
        }

        /// <summary>
        /// The dossier's letter grade, or with the pilot progress mod after a promotion the grade of the value the mission
        /// now uses (the dossier text is fixed and would keep the hiring grade).
        /// </summary>
        static string LiveGrade(PersonnelScreen.PresentationPerson p, string dossierGrade, int offset)
        {
            if (PilotProgress.Active == null || p.Pilot == null || PilotProgress.Promotions(p.Pilot) == 0) return dossierGrade;
            return PilotProgress.Grade(PilotProgress.Effective(p.Pilot, offset));
        }

        static string PortraitKey(string name)
        {
            var sb = new StringBuilder();
            foreach (char ch in (name ?? "").ToLowerInvariant())
                if (char.IsLetterOrDigit(ch)) sb.Append(ch);
                else if (sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
            return sb.ToString().Trim('-');
        }

        static Texture2D Portrait(string name)
        {
            string key = PortraitKey(name);
            if (Portraits.TryGetValue(key, out var cached)) return cached;
            Texture2D tex = null;
            string path = Mw2Mods.Resolve("shell/portraits/" + key + ".jpg") ?? Mw2Mods.Resolve("shell/portraits/" + key + ".png");
            if (path != null)
            {
                try
                {
                    tex = new Texture2D(2, 2, TextureFormat.RGB24, true) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Trilinear };
                    tex.LoadImage(File.ReadAllBytes(path), true);
                }
                catch (Exception e) { Debug.LogWarning("COMMAND portrait " + key + ": " + e.Message); tex = null; }
            }
            Portraits[key] = tex;
            return tex;
        }

        static void ReleasePortraits()
        {
            foreach (var t in Portraits.Values) if (t != null) UnityEngine.Object.Destroy(t);
            Portraits.Clear();
        }

        /// <summary>The portrait cropped to the box's shape, or the initials on a dark plate.</summary>
        static void PortraitBox(Rect box, string name, bool large)
        {
            Fill(box, new Color(.05f, .07f, .09f, 1));
            var tex = Portrait(name);
            if (tex != null)
            {
                float boxAspect = box.width / box.height, texAspect = (float)tex.width / tex.height;
                var uv = texAspect > boxAspect
                    ? new Rect((1 - boxAspect / texAspect) / 2, 0, boxAspect / texAspect, 1)
                    : new Rect(0, 1 - texAspect / boxAspect, 1, texAspect / boxAspect);   // keep the top (the face)
                GUI.DrawTextureWithTexCoords(box, tex, uv);
            }
            else
            {
                var initials = new StringBuilder();
                foreach (string part in (name ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                    if (char.IsLetter(part[0]) && initials.Length < 2) initials.Append(char.ToUpperInvariant(part[0]));
                Label(box, initials.ToString(), large ? 40 : 15, Soft, true, TextAnchor.MiddleCenter);
            }
            Frame(box, new Color(.4f, .5f, .55f, .35f));
        }

        static void GradeMeter(Rect box, string caption, string grade)
        {
            float k = Scale;
            Label(new Rect(box.x, box.y, box.width * .6f, 16 * k), caption, 10, Soft);
            Label(new Rect(box.x, box.y, box.width, 16 * k), grade.Length > 0 ? grade : "—", 15, Amber, true, TextAnchor.MiddleRight);
            var bar = new Rect(box.x, box.y + 22 * k, box.width, 6 * k);
            Fill(bar, new Color(1, 1, 1, .07f));
            float share = GradeShare(grade);
            Fill(new Rect(bar.x, bar.y, bar.width * share, bar.height), Color.Lerp(new Color32(226, 104, 84, 255), Amber, share));
            for (int i = 1; i < 5; i++) Fill(new Rect(bar.x + bar.width * i / 5.33f, bar.y, 1, bar.height), new Color(.05f, .07f, .09f, .9f));
        }

        static void DrawPersonnel(Mw2Shell s, Rect r)
        {
            float k = Scale, gap = 16 * k;
            var people = PersonnelScreen.PresentationPeople();
            PersonnelScreen.PresentationPerson chosen = null;
            foreach (var p in people) if (p.Selected) chosen = p;

            // ---- funds ----
            var figures = FundsFigures(TextLines(s.Surface.DisplayTexts));
            var strip = new Rect(r.x, r.y + 7 * k, r.width, 58 * k);
            PanelBox(strip);
            int unitCount = 0;
            foreach (var p in people) if (!p.ForHire) unitCount++;
            Label(new Rect(strip.x + 20 * k, strip.y + 8 * k, 300 * k, 16 * k), "HIRED PERSONNEL", 10, Soft);
            Label(new Rect(strip.x + 20 * k, strip.y + 24 * k, 400 * k, 26 * k), unitCount.ToString(), 20, Ink, true);
            float fw = 175 * k, fx = strip.xMax - figures.Count * fw - 4 * k;
            for (int i = 0; i < figures.Count; i++)
                LabMetric(new Rect(fx + i * fw, strip.y + 6 * k, fw - 14 * k, 46 * k), figures[i].caption, figures[i].value, figures[i].color.r > .9f && figures[i].color.g < .5f);

            float top = strip.yMax + 14 * k, bottom = r.yMax - 63 * k, height = bottom - 20 * k - top;
            var card = new Rect(r.x, top, r.width * .4f, height);
            float listW = (r.width - card.width - 2 * gap) / 2;
            var unit = new Rect(card.xMax + gap, top, listW, height);
            var hire = new Rect(unit.xMax + gap, top, listW, height);

            DrawDossierCard(card, chosen);
            DrawPersonList(s, unit, "YOUR UNIT", people, false, chosen != null && !chosen.ForHire, "Fire", 313, 399, false);
            DrawPersonList(s, hire, "AVAILABLE FOR HIRE", people, true, chosen != null && chosen.ForHire, "Hire", 530, 400, true);

            if (Action(new Rect(r.x, bottom, 180 * k, 48 * k), "Back", 1800)) Click(s, 551, 452);
            Label(new Rect(r.x + 200 * k, bottom, r.width - 400 * k, 48 * k), "DOUBLE CLICK A NAME TO HIRE OR FIRE", 10, Muted, false, TextAnchor.MiddleCenter);
        }

        static void DrawDossierCard(Rect card, PersonnelScreen.PresentationPerson p)
        {
            float k = Scale;
            PanelBox(card, true);
            if (p == null)
            {
                Label(new Rect(card.x + 30 * k, card.y + 24 * k, card.width - 60 * k, 20 * k), "DOSSIER", 13, Ink, true);
                Text(new Rect(card.x + 30 * k, card.y + 60 * k, card.width - 60 * k, 60 * k), "Select a MechWarrior or an AeroTech pilot to read the ComStar dossier.", Wrap(15, Muted));
                return;
            }
            var d = ParseDossier(p.Dossier);
            if (p.Name != _dossierName) { _dossierName = p.Name; _dossierScroll = Vector2.zero; }
            float pad = 26 * k;
            float pw = Mathf.Min(card.width * .42f, 230 * k), ph = pw * 1.25f;
            var portrait = new Rect(card.x + pad, card.y + pad, pw, ph);
            PortraitBox(portrait, p.Name, true);
            float x = portrait.xMax + 22 * k, w = card.xMax - pad - x, y = portrait.y;
            Label(new Rect(x, y, w, 16 * k), (p.AeroTech ? "AEROTECH PILOT" : "MECHWARRIOR") + "   /   " + (p.ForHire ? "FOR HIRE" : "IN YOUR UNIT"), 10, p.ForHire ? Amber : new Color32(116, 196, 132, 255), true);
            var nameStyle = Wrap(22, Ink, true);
            float nh = Mathf.Min(64 * k, nameStyle.CalcHeight(new GUIContent(p.Name), w));
            Text(new Rect(x, y + 20 * k, w, nh), p.Name, nameStyle);
            y += 24 * k + nh;
            if (d.Callsign.Length > 0) Label(new Rect(x, y, w, 24 * k), "\"" + d.Callsign + "\"", 17, Amber, true);
            y += 36 * k;
            GradeMeter(new Rect(x, y, w, 30 * k), "GUNNERY", LiveGrade(p, d.Gunnery, PilotProgress.GunneryOffset));
            GradeMeter(new Rect(x, y + 42 * k, w, 30 * k), "PILOTING", LiveGrade(p, d.Piloting, PilotProgress.SkillOffset));
            y += 90 * k;
            Label(new Rect(x, Mathf.Min(y, portrait.yMax - 40 * k), w, 14 * k), "MONTHLY SALARY", 10, Soft);
            Label(new Rect(x, Mathf.Min(y, portrait.yMax - 40 * k) + 15 * k, w, 24 * k), p.Salary.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " C-BILLS", 16, Ink, true);

            // Pilot progress mod: rank, experience, kills and the values the mission uses, under the portrait.
            float below = portrait.yMax;
            var progress = PilotProgress.Active;
            if (progress != null && p.Pilot != null)
            {
                var strip = new Rect(card.x + pad, portrait.yMax + 16 * k, card.width - 2 * pad, 50 * k);
                DrawProgressStrip(strip, progress, p.Pilot);
                below = strip.yMax;
            }

            // Profile and career history, scrolling under the portrait.
            var view = new Rect(card.x + pad - 4 * k, below + 22 * k, card.width - 2 * pad + 8 * k, card.yMax - below - 36 * k);
            float tw = view.width - 20 * k, th = 0;
            var head = Type(11, Amber, true);
            var body = Wrap(15, Muted);
            foreach (var (heading, text) in d.Sections)
                th += (heading.Length > 0 ? 22 * k : 0) + body.CalcHeight(new GUIContent(text), tw) + 16 * k;
            _dossierScroll = GUI.BeginScrollView(view, _dossierScroll, new Rect(0, 0, view.width - 16 * k, Mathf.Max(view.height, th)), false, false);
            float ty = 0;
            foreach (var (heading, text) in d.Sections)
            {
                if (heading.Length > 0)
                {
                    Fill(new Rect(4 * k, ty + 7 * k, 10 * k, 2 * k), Amber);
                    Text(new Rect(20 * k, ty, tw, 16 * k), heading, head);
                    ty += 22 * k;
                }
                float h = body.CalcHeight(new GUIContent(text), tw);
                Text(new Rect(4 * k, ty, tw, h), text, body);
                ty += h + 16 * k;
            }
            GUI.EndScrollView();
        }

        /// <summary>Pilot progress mod: RANK | EXPERIENCE (towards the next promotion) | KILLS | GUNNERY / PILOTING values.</summary>
        static void DrawProgressStrip(Rect strip, PilotProgress progress, PilotRecord pilot)
        {
            float k = Scale;
            Fill(strip, new Color(1, 1, 1, .035f));
            Fill(new Rect(strip.x, strip.y, 2 * k, strip.height), Amber);
            float x = strip.x + 14 * k, w = strip.width - 18 * k;
            float rankW = w * .27f, xpW = w * .37f, killW = w * .14f, valW = w - rankW - xpW - killW;
            float capY = strip.y + 7 * k, valY = strip.y + 22 * k;
            Label(new Rect(x, capY, rankW, 14 * k), "RANK", 10, Soft);
            Label(new Rect(x, valY, rankW - 8 * k, 22 * k), PilotProgress.Rank(pilot), 15, Amber, true);
            x += rankW;
            int xp = PilotProgress.Experience(pilot), cost = progress.NextCost(pilot);
            Label(new Rect(x, capY, xpW - 24 * k, 14 * k), "EXPERIENCE", 10, Soft);
            // The count sits after the bar on the value line, clear of the KILLS caption.
            float countW = 64 * k;
            Label(new Rect(x + xpW - 24 * k - countW, valY, countW, 22 * k), cost < 0 ? "MAX" : xp + " / " + cost, 12, Ink, true, TextAnchor.MiddleRight);
            var bar = new Rect(x, valY + 8 * k, xpW - 34 * k - countW, 6 * k);
            Fill(bar, new Color(1, 1, 1, .07f));
            float share = cost < 0 ? 1 : cost == 0 ? 0 : Mathf.Clamp01((float)xp / cost);
            Fill(new Rect(bar.x, bar.y, bar.width * share, bar.height), Amber);
            x += xpW;
            Label(new Rect(x, capY, killW, 14 * k), "KILLS", 10, Soft);
            Label(new Rect(x, valY, killW, 22 * k), PilotProgress.Kills(pilot).ToString(), 15, Ink, true);
            x += killW;
            Label(new Rect(x, capY, valW, 14 * k), "GUN / PILOT", 10, Soft, false, TextAnchor.MiddleRight);
            Label(new Rect(x, valY, valW, 22 * k),
                PilotProgress.Effective(pilot, PilotProgress.GunneryOffset) + " / " + PilotProgress.Effective(pilot, PilotProgress.SkillOffset),
                15, Ink, true, TextAnchor.MiddleRight);
        }

        static void DrawPersonList(Mw2Shell s, Rect box, string title, List<PersonnelScreen.PresentationPerson> people, bool forHire,
                                   bool actionEnabled, string action, int ax, int ay, bool primary)
        {
            float k = Scale;
            PanelBox(box);
            Label(new Rect(box.x + 18 * k, box.y + 12 * k, box.width - 36 * k, 25 * k), title, 13, Ink, true);
            var view = new Rect(box.x + 10 * k, box.y + 48 * k, box.width - 20 * k, box.height - 48 * k - 72 * k);
            float rowH = 64 * k, groupH = 30 * k, inner = view.width - 16 * k;
            var groups = new[] { (false, "MECHWARRIORS"), (true, "AEROTECH PILOTS") };
            float total = 0;
            foreach (var (tech, _) in groups)
            {
                total += groupH;
                int n = 0;
                foreach (var p in people) if (p.ForHire == forHire && p.AeroTech == tech) n++;
                total += Mathf.Max(1, n) * rowH + 8 * k;
            }
            var scroll = forHire ? _personScroll : Vector2.zero;
            var result = GUI.BeginScrollView(view, scroll, new Rect(0, 0, inner, Mathf.Max(view.height, total)), false, false);
            if (forHire) _personScroll = result;
            float y = 0;
            int id = forHire ? 1900 : 1850;
            foreach (var (tech, caption) in groups)
            {
                Label(new Rect(6 * k, y + 6 * k, inner, 18 * k), caption, 10, Soft, true);
                y += groupH;
                bool any = false;
                foreach (var p in people)
                {
                    if (p.ForHire != forHire || p.AeroTech != tech) continue;
                    any = true;
                    var row = new Rect(0, y, inner, rowH - 6 * k);
                    float h = HoverAmount(row, id++, p.Selected);
                    Fill(row, p.Selected ? new Color(.95f, .7f, .3f, .1f) : Color.Lerp(new Color(1, 1, 1, .03f), new Color(1, 1, 1, .07f), h));
                    if (p.Selected) Frame(row, Amber);
                    var face = new Rect(row.x + 6 * k, row.y + 5 * k, (row.height - 10 * k) * .8f, row.height - 10 * k);
                    PortraitBox(face, p.Name, false);
                    var d = ParseDossier(p.Dossier);
                    float tx = face.xMax + 12 * k, tw = row.xMax - tx - 12 * k;
                    Label(new Rect(tx, row.y + 7 * k, tw * .68f, 22 * k), p.Name, 15, p.Selected ? Amber : Ink, true);
                    string sub = d.Callsign.Length > 0 ? "\"" + d.Callsign + "\"" : "";
                    if (PilotProgress.Active != null && p.Pilot != null)
                        sub = PilotProgress.Rank(p.Pilot) + (sub.Length > 0 ? "  " + sub : "");
                    Label(new Rect(tx, row.y + 31 * k, tw * .5f, 18 * k), sub, 12, Muted);
                    Label(new Rect(tx + tw * .68f, row.y + 7 * k, tw * .32f, 22 * k), p.Salary.ToString("N0", System.Globalization.CultureInfo.InvariantCulture), 14, Ink, false, TextAnchor.MiddleRight);
                    string gun = LiveGrade(p, d.Gunnery, PilotProgress.GunneryOffset), pil = LiveGrade(p, d.Piloting, PilotProgress.SkillOffset);
                    Label(new Rect(tx + tw * .5f, row.y + 31 * k, tw * .5f, 18 * k),
                          "G " + (gun.Length > 0 ? gun : "-") + "   P " + (pil.Length > 0 ? pil : "-"), 12, Amber, true, TextAnchor.MiddleRight);
                    if (GUI.Button(row, GUIContent.none, GUIStyle.none)) Click(s, p.Entry.X + 2, p.Entry.Y + 2);
                    y += rowH;
                }
                if (!any) { Label(new Rect(6 * k, y, inner, rowH - 20 * k), "None", 13, Soft); y += rowH; }
                y += 8 * k;
            }
            GUI.EndScrollView();
            if (Action(new Rect(box.x + 14 * k, box.yMax - 60 * k, box.width - 28 * k, 46 * k), action, forHire ? 1990 : 1991, primary, false, actionEnabled))
                Click(s, ax, ay);
        }
    }
}

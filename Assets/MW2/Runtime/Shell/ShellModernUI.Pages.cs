using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MW2.Formats;
using UnityEngine;

namespace MW2.Shell
{
    /// <summary>
    /// COMMAND layouts for text pages (contract offers, ComStar news), the pictures beside them (the employer's mark of
    /// ContractsScreen, the rcomstar mark of RegistrationScreen) and the registration form. Texts are the screens' own
    /// (ShellSurface.DisplayTexts); pictures are the game's shapes drawn with their screen's palette.
    /// </summary>
    public static partial class ShellModernUI
    {
        static readonly Dictionary<string, Texture2D> Emblems = new Dictionary<string, Texture2D>();

        /// <summary>A chevron of two strokes centred on a point; drawn, so it sits in the middle whatever the font.</summary>
        static void Chevron(Vector2 c, float size, bool right, Color color, float width)
        {
            float dx = (right ? 1 : -1) * size * .55f;
            var tip = new Vector2(c.x + dx, c.y);
            Line(new Vector2(c.x - dx, c.y - size), tip, color, width);
            Line(new Vector2(c.x - dx, c.y + size), tip, color, width);
            Fill(new Rect(tip.x - width * .5f, tip.y - width * .5f, width, width), color);
        }

        static void ReleaseEmblems()
        {
            foreach (var t in Emblems.Values) if (t != null) UnityEngine.Object.Destroy(t);
            Emblems.Clear();
        }

        /// <summary>Frame 0 of a shell shape (a mod's replacement first) in the palette of the PCX record its screen loads.</summary>
        static Texture2D Emblem(Mw2Shell s, string shape, int pcxRecord)
        {
            string key = shape + "/" + pcxRecord;
            if (Emblems.TryGetValue(key, out var cached)) return cached;
            Texture2D tex = null;
            try
            {
                string path = ShellAnim.ResolveShape?.Invoke("shell/shapes/" + shape + ".shp") ?? Path.Combine(s.Anims.SmkFolder, shape + ".shp");
                if (File.Exists(path))
                {
                    var frames = Shape.DecodeFrames(File.ReadAllBytes(path));
                    var pal6 = ShellPcx.Decode(s.Db.Unpack(pcxRecord)).Palette6;
                    var pal = new Color32[256];
                    for (int i = 0; i < 256; i++) pal[i] = new Color32((byte)(pal6[i * 3] << 2), (byte)(pal6[i * 3 + 1] << 2), (byte)(pal6[i * 3 + 2] << 2), 255);
                    if (frames.Length > 0)
                    {
                        tex = frames[0].ToTexture(pal, shape);
                        tex.hideFlags = HideFlags.HideAndDontSave;
                        tex.filterMode = FilterMode.Bilinear;
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning("COMMAND emblem " + shape + ": " + e.Message); }
            Emblems[key] = tex;
            return tex;
        }

        /// <summary>The last frame of a shell Smacker animation (the rcomstar logo is one), in its own palette.</summary>
        static Texture2D SmackerEmblem(Mw2Shell s, string name)
        {
            string key = name + "/smk";
            if (Emblems.TryGetValue(key, out var cached)) return cached;
            Texture2D tex = null;
            try
            {
                string path = Path.Combine(s.Anims.SmkFolder, name + ".smk");
                if (File.Exists(path))
                {
                    var smk = new Smacker(File.ReadAllBytes(path));
                    while (smk.NextFrame()) { }
                    int w = smk.Width, h = smk.Height;
                    var px = new Color32[w * h];
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                        {
                            int c = smk.Pixels[y * w + x] * 3;
                            px[(h - 1 - y) * w + x] = new Color32(smk.Palette[c], smk.Palette[c + 1], smk.Palette[c + 2], 255);
                        }
                    tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                    tex.SetPixels32(px);
                    tex.Apply();
                }
            }
            catch (Exception e) { Debug.LogWarning("COMMAND emblem " + name + ": " + e.Message); }
            Emblems[key] = tex;
            return tex;
        }

        /// <summary>A picture fitted into a box with a soft glow behind it.</summary>
        static void EmblemPicture(Texture2D tex, Rect box)
        {
            if (tex == null || box.width < 8 || box.height < 8) return;
            float scale = Mathf.Min(box.width / tex.width, box.height / tex.height);
            var r = new Rect(box.center.x - tex.width * scale / 2, box.center.y - tex.height * scale / 2, tex.width * scale, tex.height * scale);
            var glow = new Rect(r.center.x - r.width * .8f, r.center.y - r.height * .8f, r.width * 1.6f, r.height * 1.6f);
            if (_glow != null) GUI.DrawTexture(glow, _glow);
            GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, true);
        }

        // ContractsScreen's employer shapes (palette of record 33) and their names.
        static string EmployerName(string shape) =>
            shape == "COMSTAR" ? "ComStar" : shape == "DRACONIS" ? "Draconis Combine" :
            shape == "FEDCOM" ? "Federated Commonwealth" : shape == "FREERASS" ? "Free Rasalhague Republic" : shape;

        static void DrawEmblemPanel(Mw2Shell s, SpecPanel p, Rect inner)
        {
            float k = Scale;
            if (p.Emblem == "employer")
            {
                string employer = ContractsScreen.PresentationEmployer;
                int count = ContractsScreen.PresentationCount;
                if (count > 0)
                    Label(new Rect(inner.x + 2 * k, inner.y, inner.width, 18 * k),
                          "OFFER " + (ContractsScreen.PresentationIndex + 1) + " OF " + count, 11, Amber, true);
                if (string.IsNullOrEmpty(employer)) return;
                var tex = Emblem(s, employer, 33);
                var pic = new Rect(inner.x, inner.y + 30 * k, inner.width, inner.height - 90 * k);
                EmblemPicture(tex, pic);
                Label(new Rect(inner.x, pic.yMax + 12 * k, inner.width, 30 * k), EmployerName(employer).ToUpperInvariant(), 17, Ink, true, TextAnchor.MiddleCenter);
            }
            else if (p.Emblem == "comstar")
            {
                var tex = SmackerEmblem(s, "rcomstar");
                var pic = new Rect(inner.x, inner.y + 10 * k, inner.width, inner.height - 70 * k);
                EmblemPicture(tex, pic);
                Label(new Rect(inner.x, pic.yMax + 12 * k, inner.width, 26 * k), "COMSTAR NEWSFEED", 15, Ink, true, TextAnchor.MiddleCenter);
            }
        }

        sealed class PageItem
        {
            public int Kind;                  // 0 paragraph, 1 heading, 2 key: value
            public string Text, Value;
            public int Ink, Y, LastY, H;
            public bool Title, GapBefore;
        }

        /// <summary>
        /// A text page laid out again for the panel: the page's rows (ShellTextPage lines, already wrapped for 640 x 480)
        /// become headings (a single row centred on the page), "key: value" rows (two runs, the first ending in ':')
        /// and paragraphs (indented first row, then rows at the margin), wrapped again at a readable size.
        /// </summary>
        static void DrawPage(List<List<ShellSurface.DisplayText>> rows, Rect area)
        {
            if (rows.Count == 0 || area.height < 10) return;
            float k = Scale;
            int margin = int.MaxValue, right = 0, lineH = 8;
            foreach (var row in rows)
            {
                margin = Math.Min(margin, row[0].X);
                var last = row[row.Count - 1];
                right = Math.Max(right, last.X + last.W);
                lineH = Math.Max(lineH, Math.Min(row[0].H, 12));
            }
            float centre = (margin + right) / 2f;
            var items = new List<PageItem>();
            PageItem para = null;
            int prevY = int.MinValue;
            for (int ri = 0; ri < rows.Count; ri++)
            {
                var row = rows[ri];
                var first = row[0];
                var end = row[row.Count - 1];
                bool gap = prevY != int.MinValue && first.Y - prevY > lineH * 1.8f;
                prevY = first.Y;
                if (row.Count == 2 && first.Text.TrimEnd().EndsWith(":"))
                {
                    items.Add(new PageItem { Kind = 2, Text = first.Text.Trim().TrimEnd(':'), Value = row[1].Text.Trim(), Ink = row[1].Ink, Y = first.Y, GapBefore = gap });
                    para = null;
                    continue;
                }
                // Runs of one row (a highlighted word is a run of its own) joined with a space only where the page had a gap.
                var sb = new StringBuilder();
                bool allLarge = true;
                for (int j = 0; j < row.Count; j++)
                {
                    var t = row[j];
                    allLarge &= t.H >= 12;
                    if (j > 0 && t.X - (row[j - 1].X + row[j - 1].W) > 2 && sb.Length > 0 && sb[sb.Length - 1] != ' ') sb.Append(' ');
                    sb.Append(j == 0 ? t.Text.TrimStart() : t.Text);
                }
                string text = sb.ToString().Trim();
                // A row followed at once by rows at the margin starts a paragraph, even when it looks centred.
                bool continued = false;
                if (ri + 1 < rows.Count)
                {
                    var next = rows[ri + 1][0];
                    continued = next.X <= margin + 8 && next.Y - first.Y <= lineH * 1.8f;
                }
                float mid = (first.X + end.X + end.W) / 2f;
                bool title = allLarge && !continued;
                bool centred = Math.Abs(mid - centre) < 14 && first.X > margin + 20 && !continued;
                if (title || centred)
                {
                    items.Add(new PageItem { Kind = 1, Text = text, Ink = first.Ink, Y = first.Y, Title = title, GapBefore = gap });
                    para = null;
                    continue;
                }
                bool indented = first.X > margin + 8;
                if (para != null && !indented && !gap && first.Y - para.LastY <= lineH * 1.8f)
                {
                    para.Text += " " + text;
                    para.LastY = first.Y;
                    continue;
                }
                para = new PageItem { Kind = 0, Text = text, Ink = first.Ink, Y = first.Y, LastY = first.Y, GapBefore = gap };
                items.Add(para);
            }

            // Body text at the scale's row size, smaller only when the page does not fit the panel.
            float size = 15;
            for (; size > 12; size -= 1)
                if (PageHeight(items, area.width, size) <= area.height) break;
            GUI.BeginGroup(area);
            float y = 0, keyW = Mathf.Min(area.width * .32f, 260 * k);
            foreach (var it in items)
            {
                if (it.GapBefore) y += size * .7f * k;
                Color color = InkColor(it.Ink);
                if (it.Kind == 1)
                {
                    var st = Wrap(it.Title ? size + 5 : size + 2, it.Title ? Amber : color, true);
                    st.alignment = TextAnchor.UpperCenter;
                    float h = st.CalcHeight(new GUIContent(it.Text), area.width);
                    Text(new Rect(0, y, area.width, h), it.Text, st);
                    y += h + size * .5f * k;
                }
                else if (it.Kind == 2)
                {
                    var ks = Wrap(size - 1, Soft);
                    var vs = Wrap(size, color == Ink ? Ink : color, true);
                    float h = Mathf.Max(ks.CalcHeight(new GUIContent(it.Text), keyW - 10 * k), vs.CalcHeight(new GUIContent(it.Value), area.width - keyW));
                    Fill(new Rect(0, y + h + 2 * k, area.width, 1), new Color(.5f, .6f, .65f, .1f));
                    Text(new Rect(0, y + 1 * k, keyW - 10 * k, h), it.Text.ToUpperInvariant(), ks);
                    Text(new Rect(keyW, y, area.width - keyW, h), it.Value, vs);
                    y += h + 6 * k;
                }
                else
                {
                    var st = Wrap(size, color);
                    float h = st.CalcHeight(new GUIContent(it.Text), area.width);
                    Text(new Rect(0, y, area.width, h), it.Text, st);
                    y += h + size * .55f * k;
                }
                if (y > area.height) break;
            }
            GUI.EndGroup();
        }

        static float PageHeight(List<PageItem> items, float width, float size)
        {
            float k = Scale, y = 0, keyW = Mathf.Min(width * .32f, 260 * k);
            foreach (var it in items)
            {
                if (it.GapBefore) y += size * .7f * k;
                if (it.Kind == 1) y += Wrap(it.Title ? size + 5 : size + 2, Ink, true).CalcHeight(new GUIContent(it.Text), width) + size * .5f * k;
                else if (it.Kind == 2) y += Mathf.Max(Wrap(size - 1, Soft).CalcHeight(new GUIContent(it.Text), keyW - 10 * k), Wrap(size, Ink, true).CalcHeight(new GUIContent(it.Value), width - keyW)) + 6 * k;
                else y += Wrap(size, Ink).CalcHeight(new GUIContent(it.Text), width) + size * .55f * k;
            }
            return y;
        }

        /// <summary>
        /// RegistrationScreen (FUN_1005b372): the rcomstar animation (cut live from the shown picture), the screen's
        /// heading and a form of two names. Typing, Enter and Esc are the screen's own (it reads the keyboard); Accept is
        /// its spot 1 (enabled once the pilot is named).
        /// </summary>
        static void DrawRegistration(Mw2Shell s, Rect r)
        {
            float k = Scale, gap = 16 * k;
            bool unitStage = RegistrationScreen.PresentationUnitStage;
            string pilot = RegistrationScreen.PresentationPilot ?? "", unit = RegistrationScreen.PresentationUnit ?? "";
            float bottom = r.yMax - 63 * k;

            var top = new Rect(r.x, r.y + 7 * k, r.width, (bottom - 20 * k - r.y - 7 * k) * .58f);
            PanelBox(top, true);
            // The logo animation as the original draws it at (51,84), cut from the 640 x 480 picture.
            ShellAnim logo = null;
            foreach (var a in s.Anims.DisplayItems) if (a.Name == "rcomstar" && !a.Has(ShellAnim.Hidden)) logo = a;
            var banner = new Rect(top.x + 24 * k, top.y + 24 * k, top.width * .56f, top.height - 48 * k);
            if (logo != null && s.ScreenPicture != null && logo.W > 0 && logo.H > 0)
            {
                float scale = Mathf.Min(banner.width / logo.W, banner.height / logo.H);
                var pic = new Rect(banner.x, banner.center.y - logo.H * scale / 2, logo.W * scale, logo.H * scale);
                Fill(new Rect(pic.x - 1, pic.y - 1, pic.width + 2, pic.height + 2), Edge);
                GUI.DrawTextureWithTexCoords(pic, s.ScreenPicture, new Rect(logo.X / 640f, 1 - (logo.Y + logo.H) / 480f, logo.W / 640f, logo.H / 480f));
                banner.width = pic.width;
            }
            else EmblemPicture(SmackerEmblem(s, "rcomstar"), banner);
            float tx = banner.xMax + 40 * k, tw = top.xMax - tx - 30 * k;
            Label(new Rect(tx, top.y + 40 * k, tw, 18 * k), "MERCENARY REVIEW AND BONDING COMMISSION", 12, Amber, true);
            Label(new Rect(tx, top.y + 64 * k, tw, 42 * k), "NEW COMMANDER", 30, Ink, true);
            Label(new Rect(tx, top.y + 118 * k, tw, 18 * k), unitStage ? "STEP 2 OF 2" : "STEP 1 OF 2", 11, Soft, true);
            var steps = new Rect(tx, top.y + 142 * k, tw, 4 * k);
            Fill(steps, new Color(1, 1, 1, .08f));
            Fill(new Rect(steps.x, steps.y, steps.width * (unitStage ? 1 : .5f), steps.height), Amber);
            var hint = Wrap(16, Muted);
            Text(new Rect(tx, top.y + 164 * k, tw, top.yMax - top.y - 180 * k),
                 unitStage ? "Name your unit and press Enter or Accept." : "Type your call sign and press Enter.", hint);

            var form = new Rect(r.x, top.yMax + gap, r.width, bottom - 20 * k - top.yMax - gap);
            PanelBox(form);
            float fw = (form.width - 72 * k - 24 * k) / 2, fy = form.y + 56 * k;
            Field(new Rect(form.x + 36 * k, fy, fw, 72 * k), "CALL SIGN", pilot, !unitStage, unitStage);
            Field(new Rect(form.x + 36 * k + fw + 24 * k, fy, fw, 72 * k), "UNIT NAME", unit, unitStage, false);
            Label(new Rect(form.x + 36 * k, fy + 84 * k, form.width - 72 * k, 20 * k), "ENTER CONFIRMS   /   BACKSPACE DELETES A LETTER   /   ESC CLEARS THE FIELD", 11, Soft);

            if (Action(new Rect(r.xMax - 240 * k, bottom, 240 * k, 48 * k), "Accept", 1700, true, false, unitStage)) Click(s, 552, 451);
        }

        /// <summary>
        /// BriefingScreen (FUN_1005a59a): the briefing page (34, 29, 301 x 370) laid out again, the step's picture or the
        /// news animation cut live from the 640 x 480 picture, the screen's notes (IN DOCK...), and its spots: 1 page,
        /// 3 view the news, 4 launch, 6 back.
        /// </summary>
        static void DrawBriefing(Mw2Shell s, Rect r)
        {
            float k = Scale, gap = 16 * k;
            float top = r.y + 7 * k, bottom = r.yMax - 63 * k, height = bottom - 20 * k - top;
            var pageBox = new Rect(r.x, top, r.width * .56f, height);
            var side = new Rect(pageBox.xMax + gap, top, r.xMax - pageBox.xMax - gap, height);
            var lines = TextLines(s.Surface.DisplayTexts);
            var src = Src(30, 25, 340, 405);
            var texts = lines.FindAll(t => t.X + t.W / 2 >= src.xMin && t.X + t.W / 2 < src.xMax && t.Y + t.H / 2 >= src.yMin && t.Y + t.H / 2 < src.yMax);

            PanelBox(pageBox);
            bool two = BriefingScreen.PresentationTwoPages;
            Label(new Rect(pageBox.x + 18 * k, pageBox.y + 12 * k, pageBox.width * .6f, 25 * k), "MISSION BRIEFING", 13, Ink, true);
            if (two) Label(new Rect(pageBox.xMax - 218 * k, pageBox.y + 12 * k, 200 * k, 25 * k),
                           "PAGE " + (BriefingScreen.PresentationSecondPage ? 2 : 1) + " OF 2", 11, Amber, true, TextAnchor.MiddleRight);
            var area = new Rect(pageBox.x + 18 * k, pageBox.y + 50 * k, pageBox.width - 36 * k, pageBox.height - 50 * k - (two ? 72 * k : 16 * k));
            DrawPage(Rows(texts), area);
            if (two && Action(new Rect(pageBox.x + 14 * k, pageBox.yMax - 58 * k, pageBox.width - 28 * k, 44 * k),
                              BriefingScreen.PresentationSecondPage ? "Previous page" : "Next page", 2001)) Click(s, 189, 443);

            PanelBox(side, true);
            var visual = BriefingScreen.PresentationVisual;
            Label(new Rect(side.x + 18 * k, side.y + 12 * k, side.width - 36 * k, 25 * k), BriefingScreen.PresentationNews ? "COMSTAR NEWS" : "OPERATION", 13, Ink, true);
            var stage = new Rect(side.x + 18 * k, side.y + 50 * k, side.width - 36 * k, side.height - 140 * k);
            Fill(stage, new Color(0, 0, 0, .35f));
            Frame(stage, Edge);
            if (visual != null && s.ScreenPicture != null && visual.W > 0 && visual.H > 0)
            {
                float scale = Mathf.Min(stage.width / visual.W, stage.height / visual.H);
                var pic = new Rect(stage.center.x - visual.W * scale / 2, stage.center.y - visual.H * scale / 2, visual.W * scale, visual.H * scale);
                GUI.DrawTextureWithTexCoords(pic, s.ScreenPicture, new Rect(visual.X / 640f, 1 - (visual.Y + visual.H) / 480f, visual.W / 640f, visual.H / 480f));
            }
            else if (BriefingScreen.PresentationCanLaunch)
                Label(stage, "VIEW NEWS PLAYS THE COMSTAR REPORT HERE", 12, Soft, false, TextAnchor.MiddleCenter);
            // The screen's own notes outside the page (IN DOCK and the like) over the stage.
            float ny = stage.y + 20 * k;
            foreach (var t in lines)
                if (t.X >= 345 && t.Y >= 25 && t.Y < 420 && t.Text.Trim().Length > 0)
                {
                    Label(new Rect(stage.x + 20 * k, ny, stage.width - 40 * k, 28 * k), t.Text.Trim(), 20, Amber, true, TextAnchor.MiddleCenter);
                    ny += 34 * k;
                }
            if (Action(new Rect(side.x + 14 * k, side.yMax - 72 * k, side.width - 28 * k, 56 * k), "View news", 2002, false, false,
                       BriefingScreen.PresentationCanLaunch, "PLAYS THE COMSTAR REPORT OF THIS STEP")) Click(s, 497, 278);

            if (Action(new Rect(r.x, bottom, 180 * k, 48 * k), "Back", 2003)) Click(s, 552, 450);
            if (Action(new Rect(r.xMax - 260 * k, bottom, 260 * k, 48 * k), "Launch mission", 2004, true, false, BriefingScreen.PresentationCanLaunch)) Click(s, 420, 447);
        }

        static void Field(Rect box, string caption, string value, bool editing, bool done)
        {
            float k = Scale;
            Label(new Rect(box.x, box.y - 22 * k, box.width, 18 * k), caption, 11, editing ? Amber : Soft, true);
            var field = new Rect(box.x, box.y, box.width, box.height - 14 * k);
            Fill(field, editing ? new Color(.95f, .7f, .3f, .07f) : new Color(0, 0, 0, .25f));
            Frame(field, editing ? Amber : Edge);
            if (editing) Fill(new Rect(field.x, field.y, 3 * k, field.height), Amber);
            bool blink = editing && Mathf.Repeat(Time.unscaledTime, 1f) < .55f;
            Label(new Rect(field.x + 18 * k, field.y, field.width - 36 * k, field.height), value + (blink ? "_" : ""), 20, done || editing ? Ink : Muted, true);
        }
    }
}

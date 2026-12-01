using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MW2.Formats
{
    /// <summary>
    /// The maps a scenario can use and how to load one. Original maps: every mission tree of MW2.PRJ (a BWD named
    /// "&lt;prefix&gt;SCN1", World_LoadChunks 0x10070e92 starts there) and every MISSIONS\*.MWM archive of MercNet
    /// (FUN_1001c850 lists those holding a "????scn1" file; their BWDs are read from the archive). A map published by a mod
    /// is named by <see cref="ScenarioMapRef.ModMap"/>; such maps are not read yet and are reported as missing.
    /// Port addition with no counterpart in the original program.
    /// </summary>
    public sealed class ScenarioMaps
    {
        public sealed class Map
        {
            public string Prefix, Title;
            /// <summary>A second line for the map list: the briefing's sender of a mission, "MercNet" for a MercNet map.</summary>
            public string Subtitle = "";
            /// <summary>The MWM archive of a MercNet map, null for a mission of MW2.PRJ.</summary>
            public NetMission Archive;
            public ScenarioMapRef Ref => new ScenarioMapRef { Source = ScenarioMapRef.Original, Mission = Prefix };
            public override string ToString() => Title == Prefix ? Prefix : $"{Prefix}  {Title}";
        }

        public readonly List<Map> Maps = new List<Map>();

        /// <summary>
        /// Lists the maps of the game. MercNet maps come first (they were made for free play), then the missions of the
        /// campaign and instant action; a prefix in both keeps the archive's map, as MercNet reads it.
        /// </summary>
        public static ScenarioMaps Load(PrjArchive prj, string gameFolder)
        {
            var maps = new ScenarioMaps();
            string folder = Path.Combine(gameFolder ?? "", "MISSIONS");
            if (Directory.Exists(folder))
                foreach (var file in Directory.GetFiles(folder, "*.mwm").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    NetMission m = null;
                    try { m = NetMission.Load(file); }
                    catch (Exception e) when (e is IOException || e is FormatException || e is ArgumentException || e is UnauthorizedAccessException) { }
                    if (m != null && maps.Find(m.Prefix) == null)
                        maps.Maps.Add(new Map { Prefix = m.Prefix.ToUpperInvariant(), Title = m.Name, Subtitle = "MercNet", Archive = m });
                }
            if (prj != null)
                foreach (var e in prj.Entries("BWD").OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
                {
                    if (e.Name.Length != 8 || !e.Name.EndsWith("SCN1", StringComparison.OrdinalIgnoreCase)) continue;
                    string prefix = e.Name.Substring(0, 4).ToUpperInvariant();
                    if (maps.Find(prefix) != null) continue;
                    var (title, subtitle) = MissionLabel(prj, prj.Read(e), prefix);
                    maps.Maps.Add(new Map { Prefix = prefix, Title = title ?? prefix, Subtitle = subtitle ?? "" });
                }
            return maps;
        }

        /// <summary>
        /// A label for a mission of MW2.PRJ, which has no title of its own in the game's data (the briefing <c>BRF1</c> /
        /// <c>ORDR</c> starts with its sender, the contract <c>CTNT</c> names the whole campaign): the first shown target
        /// of the player's team (MTBL team 0, entry 'V' with objectives-screen group 1, else the first 'V' entry with a
        /// text; Mtbl_Load 0x1003fca0, Hud_DrawObjectives 0x1006842b), or the arena of a Solaris briefing; the subtitle is
        /// the briefing's first line (its sender) without the text escapes.
        /// </summary>
        public static (string title, string subtitle) MissionLabel(PrjArchive prj, byte[] scn, string prefix)
        {
            string target = null, first = null;
            if (scn != null)
                foreach (var (tag, body, length) in BwdChunks.Enumerate(scn))
                {
                    if (tag != "MTBL" || length < 0x26 - 8) continue;
                    int c = body - 8;
                    if (BitConverter.ToInt32(scn, c + 8) != 0) continue;
                    for (int k = 0; k < (length + 8 - 0x26) / 0x97; k++)
                    {
                        int e = c + 0x26 + k * 0x97;
                        string text = Tidy(BwdChunks.ReadString(scn, e + 0x57, 0x97 - 0x57));
                        if (scn[e + 4] != 'V' || text.Length == 0) continue;
                        if (first == null) first = text;
                        if (target == null && scn[e + 0x2E] == 1) target = text;
                    }
                    break;
                }
            string sender = null, arena = null;
            if (prj != null && prj.TryFind("BWD", prefix + "BRF1", out var brf))
            {
                var d = prj.Read(brf);
                foreach (var (tag, body, length) in BwdChunks.Enumerate(d))
                {
                    if (tag != "ORDR") continue;
                    string orders = BwdChunks.ReadString(d, body, length);
                    int nl = orders.IndexOf("\\n", StringComparison.Ordinal);
                    sender = Tidy(Unescape(nl >= 0 ? orders.Substring(0, nl) : orders));
                    int a = orders.IndexOf("Arena:", StringComparison.Ordinal);
                    if (a >= 0)
                    {
                        string rest = Unescape(orders.Substring(a + 6));
                        int end = rest.IndexOfAny(new[] { '\n', '\\' });
                        arena = Tidy(end >= 0 ? rest.Substring(0, end) : rest);
                    }
                    break;
                }
            }
            string title = !string.IsNullOrEmpty(arena) ? "Arena " + arena : target ?? first;
            return (title, sender);
        }

        /// <summary>The page escapes of the shell's text (\c centre, \l, \t tab, \m and \p the mech and pilot) removed.</summary>
        static string Unescape(string s)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length && char.IsLetter(s[i + 1]))
                {
                    if (s[i + 1] == 'n') sb.Append('\n');
                    else if (s[i + 1] == 't') sb.Append(' ');
                    i++;
                    continue;
                }
                sb.Append(s[i]);
            }
            return sb.ToString();
        }

        /// <summary>Runs of spaces as one; a trailing "or" / "--OR--" (two objective lines joined on the screen) dropped.</summary>
        static string Tidy(string s)
        {
            s = System.Text.RegularExpressions.Regex.Replace(s ?? "", @"\s+", " ").Trim();
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s*(--\s*OR\s*--|\bor)$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
            return s;
        }

        public Map Find(string prefix) =>
            Maps.FirstOrDefault(m => string.Equals(m.Prefix, prefix, StringComparison.OrdinalIgnoreCase));

        public Map Find(ScenarioMapRef map) =>
            map != null && map.Source == ScenarioMapRef.Original ? Find(map.Mission) : null;

        /// <summary>Why the map cannot be used, or null.</summary>
        public string Problem(ScenarioMapRef map)
        {
            if (map == null || string.IsNullOrEmpty(map.Mission)) return "The scenario has no map: choose one with MAP.";
            if (map.Source == ScenarioMapRef.ModMap)
                return $"The map {map.Mission} of the mod {map.Mod} cannot be used: maps from mods are not supported yet.";
            if (map.Source != ScenarioMapRef.Original) return $"Unknown map source \"{map.Source}\".";
            return Find(map.Mission) == null ? $"The map {map.Mission} is not in this copy of the game." : null;
        }

        /// <summary>The loose BWDs of the map for Mission.LooseBwd (the MWM archive's files), or null.</summary>
        public Func<string, byte[]> LooseFiles(ScenarioMapRef map)
        {
            var found = Find(map);
            return found?.Archive != null ? found.Archive.Bwd : (Func<string, byte[]>)null;
        }
    }
}

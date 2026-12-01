using System;
using System.Collections.Generic;
using System.Linq;

namespace MW2.Formats
{
    /// <summary>
    /// The radio messages of the game's missions: every voice an MTBL table of MW2.PRJ names, as an objective's success /
    /// failure sound (entry +0x34 / +0x3F, played by FUN_10040fbe 0x10040fbe) or a team's mission success / failure
    /// sound (header +0x12 / +0x1D, Mission_Announce 0x1004127f), with where it is used, so an author can tell what it
    /// says. Port addition with no counterpart in the original program.
    /// </summary>
    public sealed class ScenarioRadioCatalog
    {
        public sealed class Entry
        {
            public string Sound;
            /// <summary>Where the missions use it: "BET1 Destroy 3rd Floor of Bank (success)".</summary>
            public readonly List<string> Uses = new List<string>();
        }

        public readonly List<Entry> Items = new List<Entry>();
        /// <summary>The mission success / failure pair the missions use most (MTBL header of team 0).</summary>
        public string VictorySound = "", DefeatSound = "";
        /// <summary>The success / failure pair the missions give their objectives most (team 0 entries with 'V').</summary>
        public string ObjectiveSuccess = "", ObjectiveFailure = "";
        /// <summary>The voices of the missions' first and second leave-area entries (0x2000), most used: the warning and the end.</summary>
        public string LeavingSound = "", LeftSound = "";

        public Entry Find(string sound) => Items.FirstOrDefault(e => string.Equals(e.Sound, sound, StringComparison.OrdinalIgnoreCase));

        /// <summary>What the sound is used for, in a few words (its first use), or "" when it is not one of the catalog.</summary>
        public string Hint(string sound) => Find(sound)?.Uses.FirstOrDefault() ?? "";

        public static ScenarioRadioCatalog Load(PrjArchive prj)
        {
            var catalog = new ScenarioRadioCatalog();
            var pairs = new Dictionary<(string, string), int>();
            var objectivePairs = new Dictionary<(string, string), int>();
            var leaving = new Dictionary<string, int>();
            var left = new Dictionary<string, int>();
            void Count(Dictionary<string, int> d, string k) => d[k] = d.TryGetValue(k, out int c) ? c + 1 : 1;
            void Use(string sound, string where)
            {
                if (string.IsNullOrWhiteSpace(sound)) return;
                sound = sound.Trim();
                var e = catalog.Find(sound);
                if (e == null)
                {
                    if (!prj.TryFind("SNDS", sound, out _)) return;
                    e = new Entry { Sound = sound };
                    catalog.Items.Add(e);
                }
                where = System.Text.RegularExpressions.Regex.Replace(where, @"\s+", " ");
                if (e.Uses.Count < 12 && !e.Uses.Contains(where)) e.Uses.Add(where);
            }
            foreach (var bwd in prj.Entries("BWD"))
            {
                byte[] d;
                try { d = prj.Read(bwd); } catch (Exception) { continue; }
                string mission = bwd.Name.Length >= 4 ? bwd.Name.Substring(0, 4).ToUpperInvariant() : bwd.Name;
                foreach (var (tag, b, len) in BwdChunks.Enumerate(d))
                {
                    if (tag != "MTBL" || len < 0x26 - 8) continue;
                    TeamOrders t;
                    try { t = Mission.ReadOrders(d, b - 8, len + 8); } catch (Exception) { continue; }
                    if (t.Team == 0 && !string.IsNullOrWhiteSpace(t.SuccessSound))
                    {
                        var key = (t.SuccessSound.Trim(), (t.FailureSound ?? "").Trim());
                        pairs[key] = pairs.TryGetValue(key, out int n) ? n + 1 : 1;
                    }
                    if (t.Team == 0)
                    {
                        var area = t.Orders.Where(o => o.Mask == MissionOrder.LeaveArea && !string.IsNullOrWhiteSpace(o.StartSound)).ToList();
                        if (area.Count >= 1) Count(leaving, area[0].StartSound.Trim());
                        if (area.Count >= 2) Count(left, area[1].StartSound.Trim());
                    }
                    Use(t.SuccessSound, $"{mission} mission successful");
                    Use(t.FailureSound, $"{mission} mission failed");
                    for (int k = 0; k < t.Orders.Count; k++)
                    {
                        var o = t.Orders[k];
                        if (t.Team == 0 && o.Vital && o.Kind != 0 && !string.IsNullOrWhiteSpace(o.StartSound))
                        {
                            var key = (o.StartSound.Trim(), (o.FinishSound ?? "").Trim());
                            objectivePairs[key] = objectivePairs.TryGetValue(key, out int n) ? n + 1 : 1;
                        }
                        string text = string.IsNullOrWhiteSpace(o.Text) ? $"team {t.Team} order {k}" : o.Text.Trim();
                        Use(o.StartSound, $"{mission} {text} (success)");
                        Use(o.FinishSound, $"{mission} {text} (failure)");
                    }
                }
            }
            if (pairs.Count > 0)
            {
                var best = pairs.OrderByDescending(p => p.Value).First().Key;
                catalog.VictorySound = best.Item1;
                catalog.DefeatSound = best.Item2;
            }
            if (objectivePairs.Count > 0)
            {
                var best = objectivePairs.OrderByDescending(p => p.Value).First().Key;
                catalog.ObjectiveSuccess = best.Item1;
                catalog.ObjectiveFailure = best.Item2;
            }
            if (leaving.Count > 0) catalog.LeavingSound = leaving.OrderByDescending(p => p.Value).First().Key;
            if (left.Count > 0) catalog.LeftSound = left.OrderByDescending(p => p.Value).First().Key;
            catalog.Items.Sort((a, b) => string.Compare(a.Sound, b.Sound, StringComparison.OrdinalIgnoreCase));
            return catalog;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace MW2.Formats
{
    /// <summary>
    /// The units of the game that are not in the MercNet mech table: every model / configuration pair a GPS record of
    /// MW2.PRJ places (tanks, hover trucks, helicopters, aircraft, drop ships, turrets, SAM sites, mines), with the name,
    /// AI style (GPS +0x14) and flags (+0x1A) the shipped missions give it most often, and the model's gamepiece type
    /// (GP chunk, World_LoadChunks 0x10070e92: 1 ground, 2 / 8 aircraft, 3 fixed, 4 tracked, 5 helicopter).
    /// Read from the game files, so the list is the game's own. Port addition with no counterpart in the original.
    /// </summary>
    public sealed class ScenarioUnitCatalog
    {
        public sealed class Entry
        {
            public string Model, Mek, Name;
            public int GpType, AiStyle, Flags, Uses;
            /// <summary>Missions (prefixes) that place it.</summary>
            public readonly List<string> Missions = new List<string>();
        }

        public readonly List<Entry> Items = new List<Entry>();

        /// <summary>The kind of a gamepiece type in words.</summary>
        public static string Kind(int gpType) => gpType switch
        {
            1 => "ground vehicle", 2 => "aircraft", 3 => "fixed (turret, SAM, building)", 4 => "tracked vehicle",
            5 => "helicopter", 8 => "aircraft", _ => "unit"
        };

        public Entry Find(string model, string mek) =>
            Items.FirstOrDefault(e => string.Equals(e.Model, model, StringComparison.OrdinalIgnoreCase) &&
                                      string.Equals(e.Mek, mek, StringComparison.OrdinalIgnoreCase));

        public bool Has(string model) => Items.Any(e => string.Equals(e.Model, model, StringComparison.OrdinalIgnoreCase));

        public static ScenarioUnitCatalog Load(PrjArchive prj, NetMechTable mechs)
        {
            var catalog = new ScenarioUnitCatalog();
            var styles = new Dictionary<Entry, Dictionary<(int, int), int>>();
            foreach (var e in prj.Entries("BWD"))
            {
                byte[] d;
                try { d = prj.Read(e); } catch (Exception) { continue; }
                foreach (var (tag, b, len) in BwdChunks.Enumerate(d))
                {
                    if (tag != "GPS" || len < 0x44) continue;
                    // GPS body: +0x14 AI style, +0x1A flags, +0x1C model, +0x25 MEK, +0x2E name (World_LoadChunks 0x10070e92).
                    string model = BwdChunks.ReadString(d, b + 0x1C, 9).ToLowerInvariant();
                    string mek = BwdChunks.ReadString(d, b + 0x25, 9).ToUpperInvariant();
                    if (string.IsNullOrEmpty(model) || mechs.Find(model) >= 0 || !prj.TryFind("MEK", mek, out _)) continue;
                    var item = catalog.Find(model, mek);
                    if (item == null)
                    {
                        if (!prj.TryFind("BWD", model, out var bwd)) continue;
                        item = new Entry
                        {
                            Model = model, Mek = mek, Name = BwdChunks.ReadString(d, b + 0x2E, 22),
                            GpType = BwdSkeleton.DecodeGamepieceType(prj.Read(bwd))
                        };
                        catalog.Items.Add(item);
                        styles[item] = new Dictionary<(int, int), int>();
                    }
                    item.Uses++;
                    string mission = e.Name.Length >= 4 ? e.Name.Substring(0, 4).ToUpperInvariant() : e.Name;
                    if (!item.Missions.Contains(mission)) item.Missions.Add(mission);
                    var key = (BitConverter.ToUInt16(d, b + 0x14), BitConverter.ToUInt16(d, b + 0x1A));
                    styles[item][key] = styles[item].TryGetValue(key, out int n) ? n + 1 : 1;
                }
            }
            foreach (var item in catalog.Items)
            {
                var (style, flags) = styles[item].OrderByDescending(p => p.Value).First().Key;
                item.AiStyle = style;
                item.Flags = flags;
            }
            catalog.Items.Sort((a, b) => a.GpType != b.GpType ? a.GpType.CompareTo(b.GpType)
                : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase) != 0 ? string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase)
                : string.Compare(a.Mek, b.Mek, StringComparison.OrdinalIgnoreCase));
            return catalog;
        }
    }
}

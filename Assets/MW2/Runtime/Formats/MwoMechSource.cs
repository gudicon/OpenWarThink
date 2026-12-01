using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;

namespace MW2.Formats
{
    /// <summary>
    /// The archives of an installed MechWarrior Online (Game\*.pak, Game\mechs\*.pak: plain zip files). Read only: the
    /// install is never changed. Port addition with no counterpart in the original program.
    /// </summary>
    public sealed class MwoArchive : IDisposable
    {
        public readonly string Folder;
        readonly string _game;
        readonly Dictionary<string, ZipArchiveEntry> _index = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, ZipArchive> _open = new Dictionary<string, ZipArchive>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _indexed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly object _lock = new object();

        /// <summary>The shared archives searched, in order, for a file a mech's own archive does not hold.</summary>
        static readonly string[] Shared = { "mechs/generic.pak", "Textures.pak", "Objects.pak", "GameData.pak", "Animations.pak" };

        public MwoArchive(string folder)
        {
            Folder = folder;
            _game = Path.Combine(folder, "Game");
            if (!IsInstall(folder)) throw new DirectoryNotFoundException("no Game" + Path.DirectorySeparatorChar + "mechs folder in " + folder);
        }

        /// <summary>A MechWarrior Online install: the folder holding Game\mechs\*.pak.</summary>
        public static bool IsInstall(string folder)
        {
            try
            {
                return !string.IsNullOrEmpty(folder) && Directory.Exists(Path.Combine(folder, "Game", "mechs")) &&
                       Directory.EnumerateFiles(Path.Combine(folder, "Game", "mechs"), "*.pak").Any();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return false; }
        }

        /// <summary>The mechs of the install: the names of Game\mechs\*.pak (lower case).</summary>
        public List<string> Mechs() =>
            Directory.EnumerateFiles(Path.Combine(_game, "mechs"), "*.pak")
                .Select(p => Path.GetFileNameWithoutExtension(p).ToLowerInvariant()).OrderBy(n => n, StringComparer.Ordinal).ToList();

        public bool HasMech(string mech) => File.Exists(Path.Combine(_game, "mechs", mech + ".pak"));

        /// <summary>Adds the entries of an archive (path relative to Game) to the index; the first archive holding a path wins.</summary>
        void Index(string relative)
        {
            if (!_indexed.Add(relative)) return;
            string path = Path.Combine(_game, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path)) return;
            var zip = new ZipArchive(File.OpenRead(path), ZipArchiveMode.Read);
            _open[relative] = zip;
            foreach (var e in zip.Entries)
            {
                string key = Normal(e.FullName);
                if (!_index.ContainsKey(key)) _index[key] = e;
            }
        }

        public static string Normal(string path)
        {
            path = path.Replace('\\', '/').Trim().ToLowerInvariant();
            while (path.StartsWith("./")) path = path.Substring(2);
            // Some characters join a folder and a full path ("objects/mechs/x/body/objects/mechs/x/body/x_body"); the
            // inner full path is the file.
            int inner = path.LastIndexOf("objects/", StringComparison.Ordinal);
            if (inner > 0) path = path.Substring(inner);
            return path.TrimStart('/');
        }

        /// <summary>A file of the mech's archive, then of the shared archives; null when none holds it.</summary>
        public byte[] Read(string mech, string path)
        {
            lock (_lock)
            {
                string key = Normal(path);
                if (mech != null) Index("mechs/" + mech + ".pak");
                // A part or material of another mech (the Mauler uses the Assassin's body material).
                if (key.StartsWith("objects/mechs/"))
                {
                    int end = key.IndexOf('/', 14);
                    if (end > 14) Index("mechs/" + key.Substring(14, end - 14) + ".pak");
                }
                ZipArchiveEntry e;
                int shared = 0;
                while (!_index.TryGetValue(key, out e))
                {
                    if (shared >= Shared.Length) return null;
                    Index(Shared[shared++]);
                }
                using (var s = e.Open())
                using (var m = new MemoryStream((int)Math.Max(0, e.Length)))
                {
                    s.CopyTo(m);
                    return m.ToArray();
                }
            }
        }

        /// <summary>Paths of the mech's own archive that match a predicate.</summary>
        public List<string> List(string mech, Func<string, bool> match)
        {
            lock (_lock)
            {
                string path = Path.Combine(_game, "mechs", mech + ".pak");
                if (!File.Exists(path)) return new List<string>();
                Index("mechs/" + mech + ".pak");
                var zip = _open["mechs/" + mech + ".pak"];
                return zip.Entries.Select(e => Normal(e.FullName)).Where(match).ToList();
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                foreach (var z in _open.Values) z.Dispose();
                _open.Clear();
                _index.Clear();
                _indexed.Clear();
            }
        }
    }

    /// <summary>
    /// The weapons of MechWarrior Online (Libs/Items/Weapons/Weapons.xml): per weapon its item id, name and hardpoint
    /// aliases, general to specific, which pick the part a hardpoint shows. Read once per install.
    /// </summary>
    public sealed class MwoWeapons
    {
        public sealed class Weapon
        {
            public string Id, Name, Kind;   // Kind: Energy, Ballistic, Missile or AMS
            public string[] Aliases;
        }

        readonly Dictionary<string, Weapon> _byName = new Dictionary<string, Weapon>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, Weapon> _byId = new Dictionary<string, Weapon>();
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MwoArchive, MwoWeapons> Cache =
            new System.Runtime.CompilerServices.ConditionalWeakTable<MwoArchive, MwoWeapons>();

        public int Count => _byName.Count;
        public Weapon Find(string name) => name != null && _byName.TryGetValue(name, out var w) ? w : null;
        public Weapon ById(string id) => id != null && _byId.TryGetValue(id, out var w) ? w : null;

        public static MwoWeapons Of(MwoArchive pak) => Cache.GetValue(pak, Read);

        static MwoWeapons Read(MwoArchive pak)
        {
            var r = new MwoWeapons();
            byte[] data = pak.Read(null, "libs/items/weapons/weapons.xml");
            if (data == null) return r;
            var doc = new XmlDocument { XmlResolver = null };
            using (var s = new MemoryStream(data))
            using (var x = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                doc.Load(x);
            foreach (XmlElement e in doc.SelectNodes("//Weapon"))
            {
                string aliases = e.GetAttribute("HardpointAliases");
                if (aliases.Length == 0) continue;
                var w = new Weapon
                {
                    Id = e.GetAttribute("id"), Name = e.GetAttribute("name"),
                    Aliases = aliases.Split(',').Select(a => a.Trim()).Where(a => a.Length > 0).ToArray()
                };
                w.Kind = w.Aliases.Contains("Energy") ? "Energy" : w.Aliases.Contains("Ballistic") ? "Ballistic" :
                         w.Aliases.Contains("Missile") ? "Missile" :
                         w.Aliases.Any(a => a.IndexOf("AntiMissileSystem", StringComparison.OrdinalIgnoreCase) >= 0) ? "AMS" : "?";
                if (!r._byName.ContainsKey(w.Name)) r._byName[w.Name] = w;
                if (!r._byId.ContainsKey(w.Id)) r._byId[w.Id] = w;
            }
            return r;
        }
    }

    /// <summary>
    /// One mech of MechWarrior Online assembled in its rest pose from its character (objects\mechs\&lt;m&gt;\&lt;m&gt;.cdf: the
    /// skeleton .chr and bone attachments of .cga parts), a variant (&lt;variant&gt;.mdf: the attachments each component
    /// shows, its hardpoints) and the hardpoint table (&lt;m&gt;-hardpoints.xml: per hardpoint the part of each weapon kind).
    /// Geometry is in model space (CryEngine axes, metres) and grouped by bone and material.
    /// </summary>
    public sealed class MwoMech
    {
        public sealed class Material
        {
            public string Key, Name, Shader;
            public string Diffuse, Specular, Normal, Mask;
            public bool Glass;
            /// <summary>A cockpit screen: its picture comes from the game's interface at run time (a ".ui" map).</summary>
            public bool Screen;
        }

        public sealed class Piece
        {
            public int Bone;
            public Material Material;
            public readonly List<float> Positions = new List<float>(), Normals = new List<float>(), Uvs = new List<float>();
            public readonly List<int> Indices = new List<int>();
            public int VertexCount => Positions.Count / 3;
        }

        public string Mech, Variant;
        public List<CryModel.Bone> Bones;
        public readonly List<Piece> Pieces = new List<Piece>();
        public readonly List<Material> Materials = new List<Material>();
        public readonly List<string> Notes = new List<string>();

        public int Bone(string name) => Bones.FindIndex(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));

        /// <summary>The variants of a mech (the .mdf files in its folder), the default first: shortest name, then by name.</summary>
        public static List<string> Variants(MwoArchive pak, string mech)
        {
            string folder = "objects/mechs/" + mech + "/";
            return pak.List(mech, p => p.StartsWith(folder) && p.EndsWith(".mdf") && p.IndexOf('/', folder.Length) < 0)
                .Select(p => Path.GetFileNameWithoutExtension(p))
                .OrderBy(v => v.Length).ThenBy(v => v, StringComparer.Ordinal).ToList();
        }

        /// <summary>An omnimech: its hardpoints come from pod sets (&lt;m&gt;-omnipods.xml), chosen per component.</summary>
        public bool Omni;
        /// <summary>The weapons shown: component, MWO weapon name, the variant (pod set) whose hardpoint holds it.</summary>
        public readonly List<(string component, string weapon, string variant)> Placed = new List<(string, string, string)>();
        /// <summary>Weapons of the loadout no hardpoint of their kind took.</summary>
        public int Unplaced;
        /// <summary>
        /// The muzzles of each weapon shown: its index in the loadout given to Load, the bone its part hangs on and the
        /// "fire" points of the part (x y z in model space; a missile launcher has one per tube).
        /// </summary>
        public readonly List<(int weapon, int bone, float[] points)> Muzzles = new List<(int, int, float[])>();
        /// <summary>The attachments drawn: name, bone and bounds in model space (min x y z, max x y z).</summary>
        public readonly List<(string name, string bone, float[] bounds)> Shown = new List<(string, string, float[])>();
        /// <summary>Clips of the character by their name in its .chrparams ("walk_fwd", "stand_turn_Left").</summary>
        public readonly Dictionary<string, CryAnimations.Clip> Clips = new Dictionary<string, CryAnimations.Clip>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The clips a mech walks with (names of the .chrparams).</summary>
        public static readonly string[] ClipNames =
            { "stand", "walk_fwd", "run_fwd", "walk_bwd", "run_bwd", "stand_turn_Left", "stand_turn_Right", "flight_idle" };

        /// <summary>Weapon kind of an mdf/omnipod Hardpoint Type: 0 ballistic, 1 energy, 2 missile, 3 ECM, 4 AMS.</summary>
        static string Kind(string type) => type switch
        {
            "0" => "Ballistic", "1" => "Energy", "2" => "Missile", "3" => "ECM", "4" => "AMS", _ => "?"
        };

        /// <summary>What one variant (or pod set) puts on one component.</summary>
        sealed class Option
        {
            public string Variant;
            public readonly List<string> Pieces = new List<string>();
            public readonly List<(string id, string kind, int slot)> Hardpoints = new List<(string, string, int)>();
            /// <summary>Weapons built into the component or pod (Fixed ItemID that is a weapon: the Naga's Arrow IV arms).</summary>
            public readonly List<string> Fixed = new List<string>();
        }

        /// <summary>
        /// The weapon of each hardpoint slot (its index in the list, -1 for none): the weapons in order, each on the first
        /// free slot of its kind.
        /// </summary>
        static int[] Assign(Option o, List<string> list, MwoWeapons weapons) => Assign(o, list, weapons, out _);

        /// <summary>
        /// As above; a built-in weapon first takes the first slot of its kind (<paramref name="fixedAt"/>), and only the
        /// same weapon of the list goes there.
        /// </summary>
        static int[] Assign(Option o, List<string> list, MwoWeapons weapons, out string[] fixedAt)
        {
            var placed = Enumerable.Repeat(-1, o.Hardpoints.Count).ToArray();
            fixedAt = new string[placed.Length];
            foreach (string f in o.Fixed)
            {
                string kind = weapons.Find(f)?.Kind;
                for (int h = 0; h < placed.Length; h++)
                    if (fixedAt[h] == null && o.Hardpoints[h].kind == kind) { fixedAt[h] = f; break; }
            }
            if (list == null) return placed;
            for (int i = 0; i < list.Count; i++)
            {
                string kind = weapons.Find(list[i])?.Kind;
                int at = -1;
                for (int h = 0; h < placed.Length && at < 0; h++)
                    if (placed[h] < 0 && string.Equals(fixedAt[h], list[i], StringComparison.OrdinalIgnoreCase)) at = h;
                for (int h = 0; h < placed.Length && at < 0; h++)
                    if (placed[h] < 0 && fixedAt[h] == null && o.Hardpoints[h].kind == kind) at = h;
                if (at >= 0) placed[at] = i;
            }
            return placed;
        }

        /// <summary>Ten for each weapon placed, minus one for each hardpoint left empty.</summary>
        static int Score(Option o, Dictionary<string, List<string>> wanted, MwoWeapons weapons, string component)
        {
            wanted.TryGetValue(component, out var list);
            var placed = Assign(o, list, weapons, out var fixedAt);
            int n = placed.Count(x => x >= 0);
            return n * 10 - placed.Where((x, h) => x < 0 && fixedAt[h] == null).Count();
        }

        /// <summary>
        /// The part a weapon slot of a hardpoint shows: the attachment searched by the weapon's most specific hardpoint
        /// alias (the aliases go from general to specific: Energy, Laser, ..., ISMediumLaser), else the slot's Default.
        /// </summary>
        static string Attachment(XmlElement slot, string[] aliases)
        {
            var list = slot.SelectNodes("Attachment").Cast<XmlElement>().ToList();
            if (aliases != null)
                for (int i = aliases.Length - 1; i >= 0; i--)
                {
                    var hit = list.Find(a => string.Equals(a.GetAttribute("search"), aliases[i], StringComparison.OrdinalIgnoreCase));
                    if (hit != null) return hit.GetAttribute("AName");
                }
            return list.Find(a => a.GetAttribute("search") == "Default")?.GetAttribute("AName");
        }

        /// <summary>The weapons of a variant's stock loadout (Libs/MechLoadout/&lt;variant&gt;.xml) by component.</summary>
        public static List<(string component, string weapon)> Stock(MwoArchive pak, string variant, MwoWeapons weapons)
        {
            var r = new List<(string, string)>();
            byte[] data = pak.Read(null, "libs/mechloadout/" + variant + ".xml");
            if (data == null) return r;
            foreach (XmlElement c in Xml(data, variant + ".xml").SelectNodes("//ComponentList/component"))
                foreach (XmlElement w in c.SelectNodes("Weapon"))
                {
                    var def = weapons.ById(w.GetAttribute("ItemID"));
                    if (def != null) r.Add((c.GetAttribute("Name"), def.Name));
                }
            return r;
        }

        /// <summary>
        /// The walking clips: the .chrparams beside the skeleton names the database ($TracksDatabase), the folder
        /// (#filepath) and each clip's .caf.
        /// </summary>
        void LoadClips(MwoArchive pak, string skeleton)
        {
            byte[] data = pak.Read(Mech, Path.ChangeExtension(skeleton, ".chrparams"));
            if (data == null) { Notes.Add("no .chrparams"); return; }
            string folder = "", database = null;
            var paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (XmlElement a in Xml(data, "chrparams").SelectNodes("//AnimationList/Animation"))
            {
                string name = a.GetAttribute("name"), path = a.GetAttribute("path").Replace('\\', '/');
                if (name == "#filepath") folder = path.TrimEnd('/') + "/";
                else if (name == "$TracksDatabase") database = path;
                else if (!paths.ContainsKey(name)) paths[name] = path;
            }
            if (database == null) { Notes.Add("no animation database"); return; }
            var want = new Dictionary<string, string>();
            foreach (string clip in ClipNames)
                if (paths.TryGetValue(clip, out string p)) want[clip] = MwoArchive.Normal(folder + p);
            byte[] dba = pak.Read(Mech, database);
            if (dba == null) { Notes.Add("missing " + database); return; }
            try
            {
                var set = new HashSet<string>(want.Values);
                var all = CryAnimations.Read(dba, set.Contains);
                Notes.AddRange(all.Notes.Take(3));
                foreach (var kv in want)
                {
                    var c = all.Find(kv.Value);
                    if (c != null && c.Tracks.Count > 0) Clips[kv.Key] = c;
                }
            }
            catch (Exception e) when (e is InvalidDataException || e is ArgumentException || e is IndexOutOfRangeException)
            {
                Notes.Add($"{database}: {e.Message}");
            }
        }

        public static MwoMech Load(MwoArchive pak, string mech, string variant = null,
                                   IList<(string component, string weapon)> loadout = null)
        {
            mech = mech.ToLowerInvariant();
            string folder = "objects/mechs/" + mech + "/";
            var m = new MwoMech { Mech = mech };
            var cdf = Xml(pak.Read(mech, folder + mech + ".cdf"), "character " + folder + mech + ".cdf");
            var model = cdf.SelectSingleNode("//Model") as XmlElement ?? throw new InvalidDataException("no Model in the character");
            byte[] skeleton = pak.Read(mech, model.GetAttribute("File")) ?? throw new FileNotFoundException(model.GetAttribute("File"));
            m.Bones = CryModel.Bones(skeleton);
            string defaultMaterial = model.GetAttribute("Material");

            var attachments = new Dictionary<string, XmlElement>(StringComparer.OrdinalIgnoreCase);
            foreach (XmlElement a in cdf.SelectNodes("//Attachment"))
                if (!attachments.ContainsKey(a.GetAttribute("AName"))) attachments[a.GetAttribute("AName")] = a;
            // Some attachments name a material the install lacks (the Dire Wolf's centre torso: direwolf_body2, many parts
            // "05 - Default"); they take the body material, the one most attachments of the character use among those present.
            string bodyMaterial = attachments.Values.Select(a => a.GetAttribute("Material")).Where(s => s.Length > 0)
                .GroupBy(s => MwoArchive.Normal(s)).OrderByDescending(g => g.Count()).Select(g => g.First())
                .FirstOrDefault(s => pak.Read(mech, MwoArchive.Normal(s).EndsWith(".mtl") ? s : s + ".mtl") != null);

            var variants = Variants(pak, mech);
            if (variants.Count == 0) throw new InvalidDataException("no variant (.mdf) for " + mech);
            string forced = variant?.ToLowerInvariant();
            if (forced != null && !variants.Contains(forced)) { m.Notes.Add($"variant {variant} not found"); forced = null; }
            XmlDocument hardpoints = null;
            byte[] hp = pak.Read(mech, folder + mech + "-hardpoints.xml");
            if (hp != null) hardpoints = Xml(hp, mech + "-hardpoints.xml");
            XmlDocument omnipods = null;
            byte[] op = pak.Read(mech, folder + mech + "-omnipods.xml");
            if (op != null) omnipods = Xml(op, mech + "-omnipods.xml");
            m.Omni = omnipods != null;

            // A hardpoint is a group of weapon slots (its WeaponSlot entries in the hardpoint table), one weapon each.
            void AddSlots(Option o, XmlElement h)
            {
                string id = h.GetAttribute("ID");
                int slots = Math.Max(1, hardpoints?.SelectNodes($"//Hardpoint[@id='{id}']/WeaponSlot").Count ?? 1);
                for (int k = 0; k < slots; k++) o.Hardpoints.Add((id, Kind(h.GetAttribute("Type")), k));
            }

            var weapons = MwoWeapons.Of(pak);
            void AddFixed(Option o, XmlElement e)
            {
                foreach (XmlElement f in e.SelectNodes("Fixed"))
                    if (weapons.ById(f.GetAttribute("ItemID")) is MwoWeapons.Weapon w) o.Fixed.Add(w.Name);
            }

            // What each variant puts on each component: its pieces and hardpoints, for an omnimech with those of the
            // pod set named as the variant.
            var options = new Dictionary<string, Dictionary<string, Option>>();
            foreach (string v in variants)
            {
                byte[] data = pak.Read(mech, folder + v + ".mdf");
                if (data == null) continue;
                XmlDocument mdf;
                try { mdf = Xml(data, v + ".mdf"); }
                catch (XmlException) { continue; }
                var set = omnipods?.SelectSingleNode($"//Set[@name='{v}']") as XmlElement;
                // An omnimech's variant without a pod set (the Naga's nga-primes) has bare components: no arms.
                if (omnipods != null && set == null) continue;
                var comps = new Dictionary<string, Option>(StringComparer.OrdinalIgnoreCase);
                foreach (XmlElement component in mdf.SelectNodes("//ComponentList/Component"))
                {
                    string name = component.GetAttribute("Name");
                    var o = new Option { Variant = v };
                    foreach (XmlElement a in component.SelectNodes("Piece/Attachment")) o.Pieces.Add(a.GetAttribute("AName"));
                    foreach (XmlElement h in component.SelectNodes("Hardpoint")) AddSlots(o, h);
                    AddFixed(o, component);
                    if (set?.SelectSingleNode($"component[@name='{name}']") is XmlElement pod)
                    {
                        foreach (XmlElement a in pod.SelectNodes("Piece/Attachment")) o.Pieces.Add(a.GetAttribute("AName"));
                        foreach (XmlElement h in pod.SelectNodes("Hardpoint")) AddSlots(o, h);
                        AddFixed(o, pod);
                    }
                    comps[name] = o;
                }
                // Components only the pod set describes (the Naga's arms are absent from its .mdf).
                if (set != null)
                    foreach (XmlElement pod in set.SelectNodes("component"))
                    {
                        string name = pod.GetAttribute("name");
                        if (name.Length == 0 || comps.ContainsKey(name)) continue;
                        var o = new Option { Variant = v };
                        foreach (XmlElement a in pod.SelectNodes("Piece/Attachment")) o.Pieces.Add(a.GetAttribute("AName"));
                        foreach (XmlElement h in pod.SelectNodes("Hardpoint")) AddSlots(o, h);
                        AddFixed(o, pod);
                        comps[name] = o;
                    }
                options[v] = comps;
            }
            if (options.Count == 0) throw new InvalidDataException("no readable variant for " + mech);
            m.Variant = forced != null && options.ContainsKey(forced) ? forced : variants.First(options.ContainsKey);

            if (loadout == null)
            {
                loadout = Stock(pak, m.Variant, weapons);
                m.Notes.Add(loadout.Count > 0 ? "stock loadout of " + m.Variant : "no stock loadout for " + m.Variant);
            }
            var wanted = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            var wantedAt = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < loadout.Count; i++)
            {
                var (component, weapon) = loadout[i];
                if (weapons.Find(weapon) == null) continue;
                if (!wanted.TryGetValue(component, out var list))
                {
                    wanted[component] = list = new List<string>();
                    wantedAt[component] = new List<int>();
                }
                list.Add(weapon);
                wantedAt[component].Add(i);
            }

            // A weapon MWO builds into another component (MW2 puts the Naga's Arrow IV in the side torsos, MWO in the arms)
            // moves there: to the components whose options have it built in, as many as each holds.
            var homes = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            foreach (var comps in options.Values)
                foreach (var kv in comps)
                    foreach (var g in kv.Value.Fixed.GroupBy(f => f, StringComparer.OrdinalIgnoreCase))
                    {
                        if (!homes.TryGetValue(g.Key, out var at)) homes[g.Key] = at = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                        at[kv.Key] = Math.Max(at.TryGetValue(kv.Key, out int c) ? c : 0, g.Count());
                    }
            if (forced == null)
            {
                var room = homes.ToDictionary(h => h.Key, h => new Dictionary<string, int>(h.Value, StringComparer.OrdinalIgnoreCase),
                                              StringComparer.OrdinalIgnoreCase);
                var moves = new List<(string from, int index, string to)>();
                foreach (var kv in wanted)
                    for (int i = 0; i < kv.Value.Count; i++)
                    {
                        if (!room.TryGetValue(kv.Value[i], out var at)) continue;
                        string to = at.TryGetValue(kv.Key, out int own) && own > 0 ? kv.Key : at.FirstOrDefault(x => x.Value > 0).Key;
                        if (to == null) continue;
                        at[to]--;
                        if (to != kv.Key) moves.Add((kv.Key, i, to));
                    }
                foreach (var (from, index, to) in moves.OrderByDescending(x => x.index))
                {
                    string w = wanted[from][index];
                    int source = wantedAt[from][index];
                    wanted[from].RemoveAt(index);
                    wantedAt[from].RemoveAt(index);
                    if (!wanted.TryGetValue(to, out var list))
                    {
                        wanted[to] = list = new List<string>();
                        wantedAt[to] = new List<int>();
                    }
                    list.Add(w);
                    wantedAt[to].Add(source);
                }
            }

            // The variant (an omnimech: the pod set of each component) whose hardpoints take the most weapons, then leave
            // the fewest hardpoints empty; ties keep the default variant.
            var chosen = new Dictionary<string, Option>(StringComparer.OrdinalIgnoreCase);
            var baseComps = options[m.Variant];
            if (forced == null && wanted.Count > 0)
            {
                if (m.Omni)
                {
                    foreach (string component in baseComps.Keys)
                    {
                        Option best = baseComps[component];
                        int bestScore = Score(best, wanted, weapons, component);
                        foreach (string v in variants)
                            if (options.TryGetValue(v, out var comps) && comps.TryGetValue(component, out var o))
                            {
                                int sc = Score(o, wanted, weapons, component);
                                if (sc > bestScore) { best = o; bestScore = sc; }
                            }
                        chosen[component] = best;
                    }
                }
                else
                {
                    int bestScore = int.MinValue;
                    foreach (string v in variants)
                    {
                        if (!options.TryGetValue(v, out var comps)) continue;
                        int sc = comps.Sum(kv => Score(kv.Value, wanted, weapons, kv.Key));
                        if (sc > bestScore) { bestScore = sc; m.Variant = v; }
                    }
                    baseComps = options[m.Variant];
                }
            }
            foreach (var kv in baseComps) if (!chosen.ContainsKey(kv.Key)) chosen[kv.Key] = kv.Value;

            var names = new List<string>();
            var fireOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in chosen)
            {
                names.AddRange(kv.Value.Pieces);
                wanted.TryGetValue(kv.Key, out var list);
                var placed = Assign(kv.Value, list, weapons, out var fixedAt);
                // A hardpoint left without any weapon shows its cover (NoWeaponAName) when it has one, not its slots.
                var empty = new HashSet<string>(kv.Value.Hardpoints.Select(x => x.id));
                for (int h = 0; h < placed.Length; h++)
                    if (placed[h] >= 0 || fixedAt[h] != null) empty.Remove(kv.Value.Hardpoints[h].id);
                foreach (string id in empty.ToList())
                    if (hardpoints?.SelectSingleNode($"//Hardpoint[@id='{id}']") is XmlElement cover && cover.GetAttribute("NoWeaponAName").Length > 0)
                        names.Add(cover.GetAttribute("NoWeaponAName"));
                    else empty.Remove(id);
                for (int h = 0; h < placed.Length; h++)
                {
                    string weapon = placed[h] >= 0 ? list[placed[h]] : fixedAt[h];
                    if (placed[h] >= 0) m.Placed.Add((kv.Key, weapon, kv.Value.Variant));
                    if (hardpoints == null || empty.Contains(kv.Value.Hardpoints[h].id)) continue;
                    var aliases = weapon != null ? weapons.Find(weapon).Aliases : null;
                    var (id, _, slot) = kv.Value.Hardpoints[h];
                    if (hardpoints.SelectNodes($"//Hardpoint[@id='{id}']/WeaponSlot") is XmlNodeList slots && slot < slots.Count)
                    {
                        string attachment = Attachment((XmlElement)slots[slot], aliases);
                        if (!string.IsNullOrEmpty(attachment)) names.Add(attachment);
                        if (!string.IsNullOrEmpty(attachment) && placed[h] >= 0) fireOf[attachment] = wantedAt[kv.Key][placed[h]];
                    }
                }
                if (list != null) m.Unplaced += list.Count - placed.Count(x => x >= 0);
            }

            m.LoadClips(pak, model.GetAttribute("File"));

            var pieces = new Dictionary<(int, string), Piece>();
            var parts = new Dictionary<string, List<CryModel.Part>>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in names.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!attachments.TryGetValue(name, out var a)) { m.Notes.Add("no attachment " + name); continue; }
                string binding = a.GetAttribute("Binding");
                if (a.GetAttribute("Type") != "CA_BONE" || !(binding.EndsWith(".cga", StringComparison.OrdinalIgnoreCase) ||
                    binding.EndsWith(".cgf", StringComparison.OrdinalIgnoreCase))) continue;
                int bone = m.Bone(a.GetAttribute("BoneName"));
                if (bone < 0) { m.Notes.Add($"{name}: no bone {a.GetAttribute("BoneName")}"); continue; }
                if (!parts.TryGetValue(binding, out var list))
                {
                    byte[] data = pak.Read(mech, binding);
                    if (data == null) { m.Notes.Add("missing " + binding); continue; }
                    try { list = CryModel.Parts(data); }
                    catch (InvalidDataException e) { m.Notes.Add($"{binding}: {e.Message}"); continue; }
                    parts[binding] = list;
                }
                float[] q = Numbers(a.GetAttribute("Rotation"), 4, new float[] { 1, 0, 0, 0 });
                float[] t = Numbers(a.GetAttribute("Position"), 3, new float[3]);
                var r = Rotation(q[0], q[1], q[2], q[3]);
                string mtl = a.HasAttribute("Material") ? a.GetAttribute("Material") : defaultMaterial;
                var bounds = new[] { float.MaxValue, float.MaxValue, float.MaxValue, float.MinValue, float.MinValue, float.MinValue };
                foreach (var part in list)
                    foreach (var sub in part.Subsets)
                    {
                        var material = m.MaterialOf(pak, mtl, sub.Material);
                        // The character's own material (Model Material) only holds untextured damage zones by component:
                        // a part left with one, or with none, takes the body material (its sub-material, else the first).
                        if (material == null || material.Diffuse == null && !material.Glass && SamePath(mtl, defaultMaterial))
                            material = m.MaterialOf(pak, bodyMaterial, sub.Material) is Material body && body.Diffuse != null ? body :
                                       m.MaterialOf(pak, bodyMaterial, 0) ?? material ?? m.MaterialOf(pak, defaultMaterial, sub.Material);
                        // A decal layer without its own texture is drawn by the engine from the decal map; left out.
                        if (material == null || material.Diffuse == null && string.Equals(material.Name, "decals", StringComparison.OrdinalIgnoreCase)) continue;
                        var key = (bone, material.Key);
                        if (!pieces.TryGetValue(key, out var piece)) pieces[key] = piece = new Piece { Bone = bone, Material = material };
                        int from = piece.Positions.Count;
                        Append(piece, part, sub, r, t);
                        for (int i = from; i < piece.Positions.Count; i++)
                        {
                            bounds[i % 3] = Math.Min(bounds[i % 3], piece.Positions[i]);
                            bounds[3 + i % 3] = Math.Max(bounds[3 + i % 3], piece.Positions[i]);
                        }
                    }
                m.Shown.Add((name, a.GetAttribute("BoneName"), bounds));
                if (fireOf.TryGetValue(name, out int fired))
                {
                    var points = new List<float>();
                    foreach (var (node, x, y, z) in CryModel.Helpers(pak.Read(mech, binding)))
                        if (node.IndexOf("fire", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            points.Add(r[0] * x + r[1] * y + r[2] * z + t[0]);
                            points.Add(r[3] * x + r[4] * y + r[5] * z + t[1]);
                            points.Add(r[6] * x + r[7] * y + r[8] * z + t[2]);
                        }
                    if (points.Count > 0) m.Muzzles.Add((fired, bone, points.ToArray()));
                }
            }
            m.Pieces.AddRange(pieces.Values.Where(p => p.Indices.Count > 0));
            if (m.Pieces.Count == 0) throw new InvalidDataException("no geometry for " + mech);
            return m;
        }

        /// <summary>
        /// The cockpit of a mech: the character its "cockpit" attachment binds (objects/mechs/&lt;m&gt;/cockpit_standard/
        /// &lt;m&gt;_a_cockpit_standard.cdf), its rigid parts (the cockpit, the stick and the throttle) in one piece per
        /// material, with the pilot's eyes at the origin (the attachment sits at the eyes of the mech). The pilot's body
        /// (the character's skinned model) and the canopy glass are left out.
        /// </summary>
        public static MwoMech LoadCockpit(MwoArchive pak, string mech)
        {
            mech = mech.ToLowerInvariant();
            string folder = "objects/mechs/" + mech + "/";
            var body = Xml(pak.Read(mech, folder + mech + ".cdf"), "character " + folder + mech + ".cdf");
            string path = body.SelectNodes("//Attachment").Cast<XmlElement>()
                .Where(a => string.Equals(a.GetAttribute("AName"), "cockpit", StringComparison.OrdinalIgnoreCase))
                .Select(a => a.GetAttribute("Binding")).FirstOrDefault(b => b.EndsWith(".cdf", StringComparison.OrdinalIgnoreCase))
                ?? pak.List(mech, p => p.StartsWith(folder + "cockpit_standard/") && p.EndsWith("_cockpit_standard.cdf")).FirstOrDefault()
                ?? throw new FileNotFoundException("no cockpit for " + mech);
            var cdf = Xml(pak.Read(mech, path), "cockpit " + path);
            var m = new MwoMech { Mech = mech, Variant = "cockpit", Bones = new List<CryModel.Bone> { new CryModel.Bone { Name = "cockpit" } } };
            var pieces = new Dictionary<string, Piece>();
            foreach (XmlElement a in cdf.SelectNodes("//AttachmentList/Attachment"))
            {
                string binding = a.GetAttribute("Binding");
                if (!(binding.EndsWith(".cga", StringComparison.OrdinalIgnoreCase) || binding.EndsWith(".cgf", StringComparison.OrdinalIgnoreCase))) continue;
                byte[] data = pak.Read(mech, binding);
                if (data == null) { m.Notes.Add("missing " + binding); continue; }
                List<CryModel.Part> parts;
                try { parts = CryModel.Parts(data); }
                catch (InvalidDataException e) { m.Notes.Add($"{binding}: {e.Message}"); continue; }
                float[] q = Numbers(a.GetAttribute("Rotation"), 4, new float[] { 1, 0, 0, 0 });
                float[] t = Numbers(a.GetAttribute("Position"), 3, new float[3]);
                var r = Rotation(q[0], q[1], q[2], q[3]);
                foreach (var part in parts)
                    foreach (var sub in part.Subsets)
                    {
                        var material = m.MaterialOf(pak, a.GetAttribute("Material"), sub.Material);
                        if (material == null || material.Glass) continue;
                        if (!pieces.TryGetValue(material.Key, out var piece)) pieces[material.Key] = piece = new Piece { Bone = 0, Material = material };
                        Append(piece, part, sub, r, t);
                    }
            }
            m.Pieces.AddRange(pieces.Values.Where(p => p.Indices.Count > 0));
            if (m.Pieces.Count == 0) throw new InvalidDataException("no cockpit geometry for " + mech);
            return m;
        }

        /// <summary>The vertices of a subset in model space: row vector * node matrix, then the attachment rotation and position.</summary>
        static void Append(Piece piece, CryModel.Part part, CryModel.Subset sub, float[] r, float[] t)
        {
            var map = new Dictionary<int, int>();
            var M = part.Matrix;
            for (int k = 0; k < sub.IndexCount; k++)
            {
                int i = part.Indices[sub.FirstIndex + k];
                if (!map.TryGetValue(i, out int to))
                {
                    to = piece.VertexCount;
                    map[i] = to;
                    float x = part.Positions[i * 3], y = part.Positions[i * 3 + 1], z = part.Positions[i * 3 + 2];
                    float nx = x * M[0] + y * M[4] + z * M[8] + M[12], ny = x * M[1] + y * M[5] + z * M[9] + M[13], nz = x * M[2] + y * M[6] + z * M[10] + M[14];
                    piece.Positions.Add(r[0] * nx + r[1] * ny + r[2] * nz + t[0]);
                    piece.Positions.Add(r[3] * nx + r[4] * ny + r[5] * nz + t[1]);
                    piece.Positions.Add(r[6] * nx + r[7] * ny + r[8] * nz + t[2]);
                    float a = 0, b = 0, c = 1;
                    if (part.Normals != null) { a = part.Normals[i * 3]; b = part.Normals[i * 3 + 1]; c = part.Normals[i * 3 + 2]; }
                    float ma = a * M[0] + b * M[4] + c * M[8], mb = a * M[1] + b * M[5] + c * M[9], mc = a * M[2] + b * M[6] + c * M[10];
                    piece.Normals.Add(r[0] * ma + r[1] * mb + r[2] * mc);
                    piece.Normals.Add(r[3] * ma + r[4] * mb + r[5] * mc);
                    piece.Normals.Add(r[6] * ma + r[7] * mb + r[8] * mc);
                    piece.Uvs.Add(part.Uvs[i * 2]);
                    piece.Uvs.Add(part.Uvs[i * 2 + 1]);
                }
                piece.Indices.Add(to);
            }
        }

        /// <summary>Rotation matrix (row-major, column vectors) of a quaternion w, x, y, z.</summary>
        public static float[] Rotation(float w, float x, float y, float z)
        {
            float n = (float)Math.Sqrt(w * w + x * x + y * y + z * z);
            if (n > 0) { w /= n; x /= n; y /= n; z /= n; }
            return new[]
            {
                1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w),
                2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w),
                2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)
            };
        }

        readonly Dictionary<string, XmlDocument> _mtl = new Dictionary<string, XmlDocument>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Sub-material <paramref name="index"/> of a .mtl file (the file itself when it has no sub-materials).</summary>
        Material MaterialOf(MwoArchive pak, string mtl, int index)
        {
            if (string.IsNullOrEmpty(mtl)) return null;
            string path = MwoArchive.Normal(mtl);
            if (!path.EndsWith(".mtl")) path += ".mtl";
            string key = path + "#" + index;
            var known = Materials.Find(x => x.Key == key);
            if (known != null) return known;
            if (!_mtl.TryGetValue(path, out var doc))
            {
                byte[] data = pak.Read(Mech, path);
                doc = data == null ? null : Xml(data, path);
                _mtl[path] = doc;
                if (doc == null) Notes.Add("missing material " + path);
            }
            if (doc == null) return null;
            var subs = doc.SelectNodes("/Material/SubMaterials/Material");
            var e = subs.Count == 0 ? doc.DocumentElement : index >= 0 && index < subs.Count ? (XmlElement)subs[index] : null;
            if (e == null) return null;
            var m = new Material { Key = key, Name = e.GetAttribute("Name"), Shader = e.GetAttribute("Shader") };
            // Proxies and helpers the engine never draws.
            if (string.Equals(m.Shader, "Nodraw", StringComparison.OrdinalIgnoreCase)) return null;
            foreach (XmlElement t in e.SelectNodes("Textures/Texture"))
            {
                string file = t.GetAttribute("File");
                if (string.IsNullOrEmpty(file)) continue;
                if (file.EndsWith(".ui", StringComparison.OrdinalIgnoreCase))
                {
                    if (t.GetAttribute("Map") == "Diffuse") m.Screen = true;
                    continue;
                }
                file = Path.ChangeExtension(MwoArchive.Normal(file), ".dds");
                switch (t.GetAttribute("Map"))
                {
                    case "Diffuse": m.Diffuse = file; break;
                    case "Specular": m.Specular = file; break;
                    case "Bumpmap": m.Normal = file; break;
                    case "SubSurface": m.Mask = file; break;
                }
            }
            m.Glass = string.Equals(m.Shader, "Glass", StringComparison.OrdinalIgnoreCase) ||
                      m.Name.IndexOf("window", StringComparison.OrdinalIgnoreCase) >= 0 ||
                      m.Name.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0;
            Materials.Add(m);
            return m;
        }

        static bool SamePath(string a, string b) =>
            !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && MwoArchive.Normal(a).Replace(".mtl", "") == MwoArchive.Normal(b).Replace(".mtl", "");

        static XmlDocument Xml(byte[] data, string what)
        {
            if (data == null) throw new FileNotFoundException(what);
            var doc = new XmlDocument { XmlResolver = null };
            using (var s = new MemoryStream(data))
            using (var r = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                doc.Load(r);
            return doc;
        }

        static float[] Numbers(string text, int count, float[] fallback)
        {
            var parts = (text ?? "").Split(',');
            if (parts.Length != count) return fallback;
            var r = new float[count];
            for (int i = 0; i < count; i++)
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out r[i])) return fallback;
            return r;
        }
    }
}

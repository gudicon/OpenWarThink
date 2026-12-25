using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MW2.Formats
{
    /// <summary>
    /// A map published by a mod: the folder <c>maps/&lt;ID&gt;/</c> of an active mod. Port addition with no counterpart in
    /// the original program; the files inside are in the game's own formats.
    ///
    /// <c>map.json</c>: <c>name</c> (shown in the map list) and <c>description</c>. The BWD files of the map lie beside
    /// it (<c>&lt;ID&gt;scn1.bwd</c>, which includes the world <c>&lt;ID&gt;wld1.bwd</c>, which includes the areas), read
    /// as World_LoadChunks 0x10070e92 reads those of MW2.PRJ; a name the archive has (a sky dome, a shared area) comes from
    /// the archive. <c>poly/&lt;id&gt;.poly</c>: the map's own POLY models (WTBO, Poly_ReadObject 0x10073d2f), with ids
    /// above every id of MW2.PRJ so that a map can only add models. <c>skygnd.par</c> (optional): the line
    /// "mission=&lt;ID&gt; ..." of SKYGND.PAR for the map's light, fog and ground (SkyGround_Load 0x100538a0); without it
    /// the map has the DLL defaults. Textures and palettes are the game's.
    /// </summary>
    public sealed class ModMap
    {
        /// <summary>The smallest id of a map's own POLY (MW2.PRJ ends at 9155).</summary>
        public const int FirstPolyId = 20000;

        public string Id, Name = "", Description = "", ModId, Folder;
        /// <summary>Why the map cannot be used, or null.</summary>
        public string Problem;

        static readonly Regex IdPattern = new Regex("^[A-Za-z][A-Za-z0-9]{0,7}$");

        /// <summary>The maps under <paramref name="modFolder"/>/maps of the mod <paramref name="modId"/>.</summary>
        public static List<ModMap> Scan(string modId, string modFolder)
        {
            var maps = new List<ModMap>();
            string root = Path.Combine(modFolder ?? "", "maps");
            if (!Directory.Exists(root)) return maps;
            foreach (var dir in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(Path.Combine(dir, "map.json"))) continue;
                var map = new ModMap { Id = Path.GetFileName(dir).ToUpperInvariant(), ModId = modId, Folder = dir };
                map.Name = map.Id;
                try
                {
                    if (MiniJson.Parse(File.ReadAllText(Path.Combine(dir, "map.json"))) is Dictionary<string, object> o)
                    {
                        map.Name = MiniJson.Text(o, "name") ?? map.Id;
                        map.Description = MiniJson.Text(o, "description") ?? "";
                    }
                    else map.Problem = "map.json is not a JSON object";
                }
                catch (Exception e) when (e is IOException || e is MiniJson.Error || e is UnauthorizedAccessException)
                {
                    map.Problem = "map.json cannot be read: " + e.Message;
                }
                if (map.Problem == null && !IdPattern.IsMatch(map.Id))
                    map.Problem = $"the map folder name {map.Id} must be 1-8 letters and digits, starting with a letter";
                if (map.Problem == null && !File.Exists(map.FilePath(map.Id + "SCN1")))
                    map.Problem = $"{map.Id}SCN1.bwd is missing";
                maps.Add(map);
            }
            return maps;
        }

        string FilePath(string name) => Path.Combine(Folder, name + ".bwd");

        /// <summary>A BWD of the map by name (without ".bwd", any case), or null; used as Mission.LooseBwd.</summary>
        public byte[] Bwd(string name)
        {
            if (string.IsNullOrEmpty(name) || name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || name.Contains("..")) return null;
            if (!Directory.Exists(Folder)) return null;
            var file = Directory.GetFiles(Folder, "*.bwd")
                .FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), name, StringComparison.OrdinalIgnoreCase));
            return file != null ? File.ReadAllBytes(file) : null;
        }

        /// <summary>
        /// The map's own POLY models: <c>poly/&lt;id&gt;.poly</c>, named after their first object (as the archive names a
        /// POLY), or an error for a file that is not a POLY or has an id below <see cref="FirstPolyId"/>.
        /// </summary>
        public List<(int id, string name, byte[] data)> Polys(out string error)
        {
            error = null;
            var list = new List<(int, string, byte[])>();
            string dir = Path.Combine(Folder, "poly");
            if (!Directory.Exists(dir)) return list;
            foreach (var file in Directory.GetFiles(dir, "*.poly").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                string stem = Path.GetFileNameWithoutExtension(file);
                if (!int.TryParse(stem, out int id) || id < FirstPolyId)
                {
                    error = $"poly/{Path.GetFileName(file)}: the file name must be a number from {FirstPolyId} up";
                    return list;
                }
                var data = File.ReadAllBytes(file);
                List<PolyObject> objects;
                try { objects = PolyModel.Decode(data); }
                catch (Exception e) when (e is InvalidDataException || e is ArgumentException || e is IndexOutOfRangeException || e is OverflowException)
                {
                    error = $"poly/{Path.GetFileName(file)} is not a POLY model: {e.Message}";
                    return list;
                }
                if (objects.Count == 0)
                {
                    error = $"poly/{Path.GetFileName(file)} has no objects";
                    return list;
                }
                // Each map names its models apart from the game's and other maps' (the archive's index is by name too).
                list.Add((id, $"{Id}_{id}", data));
            }
            return list;
        }

        /// <summary>
        /// Makes the map readable: its BWDs through Mission.LooseBwd and its POLY models in <paramref name="prj"/>, until
        /// disposed.
        /// </summary>
        public IDisposable Open(PrjArchive prj)
        {
            var polys = Polys(out var error);
            if (error != null) throw new InvalidDataException(error);
            var overlay = prj.Overlay("POLY", polys);
            var previous = Mission.LooseBwd;
            var previousSky = SkyGround.LoosePath;
            Mission.LooseBwd = Bwd;
            string sky = Path.Combine(Folder, "skygnd.par");
            SkyGround.LoosePath = File.Exists(sky) ? sky : null;
            return new Scope(() => { Mission.LooseBwd = previous; SkyGround.LoosePath = previousSky; overlay.Dispose(); });
        }

        sealed class Scope : IDisposable
        {
            Action _close;
            public Scope(Action close) => _close = close;
            public void Dispose() { _close?.Invoke(); _close = null; }
        }
    }
}

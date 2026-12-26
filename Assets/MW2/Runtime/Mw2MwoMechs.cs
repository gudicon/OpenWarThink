using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using MW2.Formats;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace MW2
{
    /// <summary>
    /// Mod feature: the mechs of an installed MechWarrior Online shown in place of the MW2 models. A mod switches it on
    /// with a file mwo/mechs.json; the MWO folder comes from the tool "mwo-mechs" (saved choice), the file's "folder",
    /// the command line --mwo-folder or a Steam library. The install is only read.
    ///
    /// Only the look changes: the MW2 model stays in place for collisions, hits, damage, the AI and the animation, and its
    /// parts are hidden by the shaders (_Mw2RemodelHide 2). Each MWO bone follows an MW2 part (MwoMechMap.Bones): it takes
    /// the part's rotation from the mech's rest pose and keeps its own pivot; bones without a part follow their parent.
    /// The MWO model is scaled to the MW2 hip height. A part that comes off or is hidden takes its MWO bones with it; the
    /// infrared view and the cockpit view of the player's own mech keep the original model.
    /// Port addition with no counterpart in the original program.
    /// </summary>
    public static class Mw2MwoMechs
    {
        public const string ConfigFile = "mwo/mechs.json";
        public const string FolderPref = "MW2.MwoFolder";

        sealed class Config
        {
            public string Path, Folder;
            public DateTime Stamp;
            public int TextureSize = 2048;
            public float PaintGain = 2.5f, Brightness = 1.6f;
            public readonly Dictionary<string, string> Mechs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> Off = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> Variants = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, float> Scale = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            public readonly List<Color[]> Paints = new List<Color[]>();
        }

        static Config _config;
        static MwoArchive _pak;
        static readonly Dictionary<string, Asset> _assets = new Dictionary<string, Asset>();
        static readonly HashSet<string> _failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static PrjArchive _tablePrj;
        static NetMechTable _table;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Init()
        {
            MechAssembler.Assembled -= Attach;
            MechAssembler.Assembled += Attach;
            Mw2Mods.Changed -= Forget;
            Mw2Mods.Changed += Forget;
        }

        static void Forget() { _config = null; _failed.Clear(); }

        /// <summary>The active mod's configuration, read again when the file changes; null while no mod asks for the feature.</summary>
        static Config Current
        {
            get
            {
                string path;
                try { path = Mw2Mods.Resolve(ConfigFile); }
                catch (Exception) { path = null; }
                if (path == null) { _config = null; return null; }
                DateTime stamp;
                try { stamp = File.GetLastWriteTimeUtc(path); }
                catch (Exception) { return _config; }
                if (_config != null && _config.Path == path && _config.Stamp == stamp) return _config;
                _config = Read(path, stamp);
                return _config;
            }
        }

        public static bool Enabled => Current != null;

        static Config Read(string path, DateTime stamp)
        {
            var c = new Config { Path = path, Stamp = stamp };
            try
            {
                if (!(MiniJson.Parse(File.ReadAllText(path)) is Dictionary<string, object> o)) throw new IOException("not a JSON object");
                c.Folder = MiniJson.Text(o, "folder");
                c.TextureSize = Mathf.Clamp((int)(MiniJson.Number(o, "textureSize") ?? 2048), 256, 8192);
                c.PaintGain = Mathf.Clamp((float)(MiniJson.Number(o, "paintBrightness") ?? 2.5), 0.25f, 8f);
                c.Brightness = Mathf.Clamp((float)(MiniJson.Number(o, "brightness") ?? 1.6), 0.25f, 6f);
                if (o.TryGetValue("mechs", out var m) && m is Dictionary<string, object> mechs)
                    foreach (var kv in mechs)
                        if (kv.Value is string s && s.Length > 0) c.Mechs[kv.Key] = s.ToLowerInvariant();
                        else if (kv.Value == null || kv.Value is bool b && !b) c.Off.Add(kv.Key);
                if (o.TryGetValue("variants", out var v) && v is Dictionary<string, object> variants)
                    foreach (var kv in variants) if (kv.Value is string s) c.Variants[kv.Key] = s;
                if (o.TryGetValue("scale", out var sc) && sc is Dictionary<string, object> scales)
                    foreach (var kv in scales) if (kv.Value is double d && d > 0.1 && d < 10) c.Scale[kv.Key] = (float)d;
                if (MiniJson.List(o, "paints") is List<object> paints)
                    foreach (var p in paints)
                        if (p is List<object> colours && colours.Count >= 3)
                        {
                            var set = new Color[3];
                            for (int i = 0; i < 3; i++)
                                if (!(colours[i] is string hex) || !ColorUtility.TryParseHtmlString(hex, out set[i])) set[i] = Color.grey;
                            c.Paints.Add(set);
                        }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is MiniJson.Error)
            {
                Debug.LogWarning($"MW2 MWO mechs: {path}: {e.Message}");
            }
            if (c.Paints.Count == 0) c.Paints.Add(new[] { new Color(.36f, .38f, .32f), new Color(.24f, .26f, .22f), new Color(.55f, .5f, .4f) });
            return c;
        }

        // ---- the MechWarrior Online folder ----

        /// <summary>The folder in use: the saved choice, the mod's "folder", --mwo-folder, else a Steam library that has it.</summary>
        public static string Folder
        {
            get
            {
                string saved = PlayerPrefs.GetString(FolderPref, "");
                if (MwoArchive.IsInstall(saved)) return saved;
                string configured = Current?.Folder;
                if (MwoArchive.IsInstall(configured)) return configured;
                var args = Environment.GetCommandLineArgs();
                int at = Array.IndexOf(args, "--mwo-folder");
                if (at >= 0 && at + 1 < args.Length && MwoArchive.IsInstall(args[at + 1])) return args[at + 1];
                return Detect();
            }
        }

        static string _detected;
        static bool _detectDone;

        /// <summary>MechWarrior Online in a Steam library (steamapps\libraryfolders.vdf) or in a SteamLibrary folder of a drive.</summary>
        public static string Detect()
        {
            if (_detectDone) return _detected;
            _detectDone = true;
            var libraries = new List<string>();
            foreach (var root in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
            {
                string steam = Path.Combine(Environment.GetFolderPath(root), "Steam");
                libraries.Add(steam);
                string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                try
                {
                    if (File.Exists(vdf))
                        foreach (string line in File.ReadAllLines(vdf))
                        {
                            var parts = line.Split('"');
                            if (parts.Length >= 4 && parts[1] == "path") libraries.Add(parts[3].Replace("\\\\", "\\"));
                        }
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
            try
            {
                foreach (var d in DriveInfo.GetDrives())
                    if (d.DriveType == DriveType.Fixed)
                        foreach (string name in new[] { "SteamLibrary", "Steam", "Games\\Steam" })
                            libraries.Add(Path.Combine(d.RootDirectory.FullName, name));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            foreach (string lib in libraries.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string folder = Path.Combine(lib, "steamapps", "common", "MechWarrior Online");
                if (MwoArchive.IsInstall(folder)) return _detected = folder;
            }
            return null;
        }

        static MwoArchive Archive(string folder)
        {
            if (folder == null) return null;
            if (_pak != null && string.Equals(_pak.Folder, folder, StringComparison.OrdinalIgnoreCase)) return _pak;
            _pak?.Dispose();
            _pak = null;
            foreach (var a in _assets.Values) a.Release(true);
            _assets.Clear();
            _failed.Clear();
            try { _pak = new MwoArchive(folder); }
            catch (Exception e) { Debug.LogWarning("MW2 MWO mechs: " + e.Message); }
            return _pak;
        }

        /// <summary>Called by the tool after the folder changed: the next mission reads the new one.</summary>
        public static void FolderChanged() { _detectDone = false; _failed.Clear(); }

        /// <summary>The MWO mech that shows an MW2 model (null when none: switched off, not in the install).</summary>
        public static string MechFor(PrjArchive prj, string model, MwoArchive pak)
        {
            var c = Current;
            if (c == null || pak == null || c.Off.Contains(model)) return null;
            if (c.Mechs.TryGetValue(model, out string named)) return pak.HasMech(named) ? named : null;
            string chassis = null;
            if (prj != null)
            {
                if (!ReferenceEquals(prj, _tablePrj))
                {
                    try { _table = new NetMechTable(prj); } catch (Exception) { _table = null; }
                    _tablePrj = prj;
                }
                int i = _table?.Find(model) ?? -1;
                if (i >= 0) chassis = _table.Items[i].Name;
            }
            return MwoMechMap.Default(model, chassis, pak.HasMech);
        }

        /// <summary>For the tool: the MWO mech of each MW2 chassis of the table, or null.</summary>
        public static List<(string model, string name, string mwo)> Matches(PrjArchive prj, string folder)
        {
            var r = new List<(string, string, string)>();
            if (prj == null) return r;
            MwoArchive pak = null;
            try
            {
                pak = MwoArchive.IsInstall(folder) ? new MwoArchive(folder) : null;
                var table = new NetMechTable(prj);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var c in table.Items)
                {
                    if (!seen.Add(c.Model) || !prj.TryFind("BWD", NetMechTable.Model8(c.Model), out _)) continue;
                    string mwo = pak == null ? null : Current != null && Current.Mechs.TryGetValue(c.Model, out var n) ? (pak.HasMech(n) ? n : null)
                        : Current != null && Current.Off.Contains(c.Model) ? null : MwoMechMap.Default(c.Model, c.Name, pak.HasMech);
                    r.Add((c.Model, c.Name, mwo));
                }
            }
            finally { pak?.Dispose(); }
            return r;
        }

        // ---- attaching ----

        static void Attach(GameObject root, PrjArchive prj, string model, int paint)
        {
            if (!Application.isPlaying || root == null || root.GetComponent<Mw2MechAnimator>() == null) return;
            var c = Current;
            if (c == null || _failed.Contains(model)) return;
            var pak = Archive(Folder);
            string mech = MechFor(prj, model, pak);
            if (mech == null) return;
            // The model is made in Start: the mission gives the mech its weapons after assembling it.
            root.AddComponent<Mw2MwoMech>().Prepare(model, mech, paint);
        }

        /// <summary>
        /// Makes the MWO model of a mech once its weapons are known (Mw2MechCombat.Weapons; without them the MWO
        /// variant's stock loadout): the variant, an omnimech's pod sets, and the barrels of each hardpoint follow them.
        /// </summary>
        internal static void Build(Mw2MwoMech shell, string model, string mech, int paint)
        {
            var c = Current;
            var pak = Archive(Folder);
            if (c == null || pak == null || _failed.Contains(model)) { UnityEngine.Object.Destroy(shell); return; }
            c.Variants.TryGetValue(mech, out string variant);
            List<(string component, string weapon, int source)> loadout = null;
            var sources = new List<Mw2MechCombat.MountedWeapon>();
            if (shell.TryGetComponent<Mw2MechCombat>(out var combat) && combat.Weapons.Count > 0)
            {
                loadout = MwoMechMap.Loadout(combat.Weapons
                    .Select(w => (w.Def?.Name, w.Def?.ProjectileType ?? -1, w.Def != null && w.Def.IsAms, w.Section)));
                sources.AddRange(loadout.Select(l => combat.Weapons[l.source]));
            }
            else if (shell.PreviewWeapons != null && shell.PreviewWeapons.Count > 0)
                loadout = MwoMechMap.Loadout(shell.PreviewWeapons);
            string weapons = loadout == null ? "stock" : string.Join(",", loadout.Select(l => l.component + ":" + l.weapon));
            string key = $"{mech}|{variant}|{c.TextureSize}|{weapons}";
            if (!_assets.TryGetValue(key, out var asset))
            {
                var watch = Stopwatch.StartNew();
                try { asset = Asset.Build(pak, mech, variant, loadout?.Select(l => (l.component, l.weapon)).ToList(), c.TextureSize); }
                catch (Exception e)
                {
                    _failed.Add(model);
                    Debug.LogWarning($"MW2 MWO mechs: {model} -> {mech}: {e.GetType().Name} {e.Message}");
                    UnityEngine.Object.Destroy(shell);
                    return;
                }
                _assets[key] = asset;
                asset.Key = key;
                Debug.Log($"MW2 MWO mechs: {model} -> {mech} ({asset.Variant}), {asset.Vertices} vertices, {asset.TextureCount} textures, " +
                          $"{asset.Clips.Count} clips, weapons {asset.Weapons}, {watch.ElapsedMilliseconds} ms" +
                          (asset.Notes.Count > 0 ? "; " + string.Join("; ", asset.Notes.Take(3)) : ""));
            }
            try
            {
                var colours = c.Paints[Mathf.Abs(paint + 1) % c.Paints.Count];
                shell.Setup(asset, model, c.Scale.TryGetValue(model, out float s) ? s : 1f, colours, c.PaintGain, c.Brightness, sources);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"MW2 MWO mechs: {model}: {e.Message}");
                UnityEngine.Object.Destroy(shell);
            }
        }

        /// <summary>The cockpit of an MWO mech, made once per mech and texture size; null when it cannot be read.</summary>
        internal static Asset Cockpit(string mech)
        {
            var c = Current;
            var pak = Archive(Folder);
            if (c == null || pak == null || mech == null) return null;
            string key = $"{mech}|cockpit|{c.TextureSize}";
            if (_assets.TryGetValue(key, out var asset)) return asset;
            if (_failed.Contains(key)) return null;
            var watch = Stopwatch.StartNew();
            try { asset = Asset.BuildCockpit(pak, mech, c.TextureSize); }
            catch (Exception e)
            {
                _failed.Add(key);
                Debug.LogWarning($"MW2 MWO mechs: cockpit of {mech}: {e.GetType().Name} {e.Message}");
                return null;
            }
            asset.Key = key;
            _assets[key] = asset;
            Debug.Log($"MW2 MWO mechs: cockpit of {mech}, {asset.Vertices} vertices, {asset.TextureCount} textures, {watch.ElapsedMilliseconds} ms" +
                      (asset.Notes.Count > 0 ? "; " + string.Join("; ", asset.Notes.Take(3)) : ""));
            return asset;
        }

        // Textures shared by the models of one mech (each loadout is a model of its own), destroyed with the last one.
        static readonly Dictionary<string, (Texture2D texture, int users)> _textures = new Dictionary<string, (Texture2D, int)>();

        static Texture2D SharedTexture(string key, Func<Texture2D> make)
        {
            if (_textures.TryGetValue(key, out var t) && t.texture != null)
            {
                _textures[key] = (t.texture, t.users + 1);
                return t.texture;
            }
            var made = make();
            if (made != null) _textures[key] = (made, 1);
            return made;
        }

        static void ReleaseTexture(string key)
        {
            if (!_textures.TryGetValue(key, out var t)) return;
            if (t.users > 1) { _textures[key] = (t.texture, t.users - 1); return; }
            _textures.Remove(key);
            if (t.texture != null) UnityEngine.Object.Destroy(t.texture);
        }

        internal static void Released(Asset asset)
        {
            if (asset.Users > 0) return;
            asset.Release(true);
            if (asset.Key != null) _assets.Remove(asset.Key);
        }

        // ---- the imported model in Unity ----

        /// <summary>One MWO mech made into Unity meshes (one per bone, a submesh per material) and materials.</summary>
        internal sealed class Asset
        {
            public string Key, Mech, Variant;
            public int Users, Vertices, TextureCount;
            public List<string> Notes;
            public string[] Names;
            public int[] Parent, Order;
            public Vector3[] Rest;            // Unity axes, metres
            public Mesh[] Meshes;             // per bone, null without geometry
            public Material[][] Materials;    // per bone
            /// <summary>Rest pose for the clips: model rotation of each bone, and its rotation and position in the parent.</summary>
            public Quaternion[] RestRotation, LocalRotation;
            public Vector3[] LocalPosition;
            public readonly Dictionary<string, Clip> Clips = new Dictionary<string, Clip>(StringComparer.OrdinalIgnoreCase);
            public string Weapons = "";
            /// <summary>The muzzles of each weapon shown: its loadout index, its bone, the points from the bone's pivot (Unity axes).</summary>
            public (int weapon, int bone, Vector3[] points)[] Muzzles = Array.Empty<(int, int, Vector3[])>();
            readonly List<UnityEngine.Object> _owned = new List<UnityEngine.Object>();
            readonly List<string> _textures = new List<string>();

            public int Bone(string name) => Array.FindIndex(Names, n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));

            static Vector3 U(float x, float y, float z) => new Vector3(x, z, y);

            /// <summary>A CryEngine rotation (x y z w, Z up) in Unity axes: the y/z swap mirrors, so the angle turns.</summary>
            static Quaternion UQ(float x, float y, float z, float w) => new Quaternion(-x, -z, -y, w);

            /// <summary>A clip's keys in Unity axes, per bone (null where the clip leaves the bone at rest).</summary>
            internal sealed class Clip
            {
                public float Start, Frames, Seconds, Speed, Stride, Turn;
                public float[][] PosTimes, RotTimes;
                public Vector3[][] Pos;
                public Quaternion[][] Rot;
            }

            public static Asset Build(MwoArchive pak, string mech, string variant, List<(string component, string weapon)> loadout, int textureSize) =>
                From(pak, MwoMech.Load(pak, mech, variant, loadout), textureSize);

            /// <summary>The mech's cockpit (MwoMech.LoadCockpit) as an asset of one bone at the pilot's eyes.</summary>
            public static Asset BuildCockpit(MwoArchive pak, string mech, int textureSize) =>
                From(pak, MwoMech.LoadCockpit(pak, mech), textureSize);

            static Asset From(MwoArchive pak, MwoMech m, int textureSize)
            {
                string mech = m.Mech;
                var a = new Asset { Mech = mech, Variant = m.Variant, Notes = m.Notes };
                a.Weapons = $"{m.Placed.Count} shown, {m.Unplaced} without a hardpoint, {m.Muzzles.Count} with a muzzle";
                int n = m.Bones.Count;
                a.Names = m.Bones.Select(b => b.Name).ToArray();
                a.Parent = m.Bones.Select(b => b.Parent).ToArray();
                a.Rest = m.Bones.Select(b => U(b.X, b.Y, b.Z)).ToArray();
                a.Muzzles = m.Muzzles.Select(f => (f.weapon, f.bone, Enumerable.Range(0, f.points.Length / 3)
                    .Select(i => U(f.points[i * 3], f.points[i * 3 + 1], f.points[i * 3 + 2]) - a.Rest[f.bone]).ToArray())).ToArray();
                a.MakeClips(m);
                // Parents before children.
                var order = new List<int>();
                var done = new bool[n];
                void Visit(int i, int depth)
                {
                    if (done[i] || depth > n) return;
                    if (a.Parent[i] >= 0) Visit(a.Parent[i], depth + 1);
                    if (!done[i]) { done[i] = true; order.Add(i); }
                }
                for (int i = 0; i < n; i++) Visit(i, 0);
                a.Order = order.ToArray();

                try
                {
                    var shader = Shader.Find("MW2/MwoMech");
                    if (shader == null || !shader.isSupported) throw new IOException("shader MW2/MwoMech unavailable");
                    var textures = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);
                    var materials = new Dictionary<MwoMech.Material, Material>();
                    Texture2D Tex(string path, bool linear)
                    {
                        if (path == null) return null;
                        if (textures.TryGetValue(path, out var t)) return t;
                        string key = $"{path}|{textureSize}|{linear}";
                        t = SharedTexture(key, () =>
                        {
                            byte[] data = pak.Read(mech, path);
                            if (data == null) { a.Notes.Add("missing " + path); return null; }
                            try { return Dds(DdsImage.Read(data), linear, textureSize, Path.GetFileNameWithoutExtension(path)); }
                            catch (Exception e) when (e is InvalidDataException || e is UnityException || e is ArgumentException)
                            {
                                a.Notes.Add($"{path}: {e.Message}");
                                return null;
                            }
                        });
                        if (t != null) a._textures.Add(key);
                        textures[path] = t;
                        return t;
                    }
                    Material Mat(MwoMech.Material source)
                    {
                        if (materials.TryGetValue(source, out var mat)) return mat;
                        mat = new Material(shader) { name = "MWO " + source.Name };
                        var dif = Tex(source.Diffuse, false);
                        var spc = Tex(source.Specular, false);
                        var nrm = Tex(source.Normal, true);
                        var mask = Tex(source.Mask, true);
                        if (dif != null) mat.SetTexture("_Diffuse", dif);
                        if (spc != null) mat.SetTexture("_Specular", spc);
                        if (nrm != null) mat.SetTexture("_Normal", nrm);
                        if (mask != null) mat.SetTexture("_Mask", mask);
                        mat.SetFloat("_HasNormal", nrm != null ? 1 : 0);
                        mat.SetFloat("_HasMask", mask != null ? 1 : 0);
                        mat.SetFloat("_Glass", source.Glass ? 1 : 0);
                        if (source.Screen)
                        {
                            // A cockpit screen shows the game's interface in MWO; here a dark, faintly lit panel.
                            var dark = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "MWO screen" };
                            dark.SetPixels(Enumerable.Repeat(new Color(.03f, .05f, .045f, 1f), 16).ToArray());
                            dark.Apply(false, true);
                            a._owned.Add(dark);
                            mat.SetTexture("_Diffuse", dark);
                        }
                        a._owned.Add(mat);
                        materials[source] = mat;
                        return mat;
                    }

                    a.Meshes = new Mesh[n];
                    a.Materials = new Material[n][];
                    foreach (var group in m.Pieces.GroupBy(p => p.Bone))
                    {
                        int bone = group.Key;
                        var pivot = a.Rest[bone];
                        var vertices = new List<Vector3>();
                        var normals = new List<Vector3>();
                        var uvs = new List<Vector2>();
                        var subs = new List<int[]>();
                        var mats = new List<Material>();
                        foreach (var p in group)
                        {
                            int baseIndex = vertices.Count;
                            for (int i = 0; i < p.VertexCount; i++)
                            {
                                vertices.Add(U(p.Positions[i * 3], p.Positions[i * 3 + 1], p.Positions[i * 3 + 2]) - pivot);
                                normals.Add(U(p.Normals[i * 3], p.Normals[i * 3 + 1], p.Normals[i * 3 + 2]).normalized);
                                uvs.Add(new Vector2(p.Uvs[i * 2], p.Uvs[i * 2 + 1]));
                            }
                            // The axis swap mirrors the model, so the triangles turn the other way round.
                            var tri = new int[p.Indices.Count - p.Indices.Count % 3];
                            for (int i = 0; i < tri.Length; i += 3)
                            {
                                tri[i] = baseIndex + p.Indices[i];
                                tri[i + 1] = baseIndex + p.Indices[i + 2];
                                tri[i + 2] = baseIndex + p.Indices[i + 1];
                            }
                            subs.Add(tri);
                            mats.Add(Mat(p.Material));
                        }
                        var mesh = new Mesh { name = $"MWO {mech} {a.Names[bone]}" };
                        if (vertices.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                        mesh.SetVertices(vertices);
                        mesh.SetNormals(normals);
                        mesh.SetUVs(0, uvs);
                        mesh.subMeshCount = subs.Count;
                        for (int s = 0; s < subs.Count; s++) mesh.SetTriangles(subs[s], s, false);
                        mesh.RecalculateBounds();
                        mesh.UploadMeshData(true);
                        a._owned.Add(mesh);
                        a.Meshes[bone] = mesh;
                        a.Materials[bone] = mats.ToArray();
                        a.Vertices += vertices.Count;
                    }
                    a.TextureCount = textures.Values.Count(t => t != null);
                }
                catch
                {
                    a.Release(true);
                    throw;
                }
                return a;
            }

            /// <summary>A DDS made into a texture as it is (no conversion), its larger mips left out above <paramref name="limit"/>.</summary>
            static Texture2D Dds(DdsImage d, bool linear, int limit, string name)
            {
                if (!d.Supported) throw new InvalidDataException("texture format " + d.Format);
                var format = d.Format == "DXT1" ? TextureFormat.DXT1 : d.Format == "DXT5" ? TextureFormat.DXT5 :
                             d.Format == "BC4" ? TextureFormat.BC4 : d.Format == "BC5" ? TextureFormat.BC5 : TextureFormat.BC7;
                if (!SystemInfo.SupportsTextureFormat(format)) throw new InvalidDataException("texture format not supported: " + d.Format);
                int first = 0;
                while (first < d.Mips - 1 && Math.Max(d.Width, d.Height) >> first > limit) first++;
                int w = Math.Max(1, d.Width >> first), h = Math.Max(1, d.Height >> first);
                // Block-compressed textures need sizes in whole blocks.
                if (w % 4 != 0 || h % 4 != 0) throw new InvalidDataException($"size {w}x{h}");
                int mips = d.Mips - first;
                // The smallest mips must still be whole blocks for Unity: stop at 4 pixels.
                while (mips > 1 && (Math.Max(1, w >> (mips - 1)) < 4 || Math.Max(1, h >> (mips - 1)) < 4)) mips--;
                var t = new Texture2D(w, h, format, mips, linear) { name = "MWO " + name, wrapMode = TextureWrapMode.Repeat, anisoLevel = 8, filterMode = FilterMode.Trilinear };
                byte[] all = d.Data(first);
                long size = 0;
                for (int m = 0; m < mips; m++) size += d.MipSize(first + m);
                if (size < all.Length) Array.Resize(ref all, (int)size);
                t.LoadRawTextureData(all);
                t.Apply(false, true);
                return t;
            }

            public void Release(bool destroy)
            {
                if (!destroy) return;
                foreach (var o in _owned) if (o != null) UnityEngine.Object.Destroy(o);
                _owned.Clear();
                foreach (string key in _textures) ReleaseTexture(key);
                _textures.Clear();
            }

            /// <summary>
            /// The rest pose and the walking clips in Unity axes. The clips animate the bones in their parents; the root
            /// bone's keys (the clip's own travel and turn) are left out, the MW2 mech moves and turns the model, and the
            /// root stands at the origin unturned, as the clips have it (their pelvis keys are the pelvis in the model).
            /// </summary>
            void MakeClips(MwoMech m)
            {
                int n = Names.Length;
                RestRotation = new Quaternion[n];
                LocalRotation = new Quaternion[n];
                LocalPosition = new Vector3[n];
                int[] swap = { 0, 2, 1 };
                for (int i = 0; i < n; i++)
                {
                    if (Parent[i] < 0) { RestRotation[i] = Quaternion.identity; continue; }
                    var b = m.Bones[i].BoneToModel;
                    var mat = Matrix4x4.identity;
                    for (int r = 0; r < 3; r++)
                        for (int c = 0; c < 3; c++) mat[r, c] = b[swap[r] * 4 + swap[c]];
                    var q = mat.rotation;
                    RestRotation[i] = Quaternion.Normalize(q);
                }
                for (int i = 0; i < n; i++)
                {
                    int p = Parent[i];
                    if (p < 0) { LocalRotation[i] = Quaternion.identity; LocalPosition[i] = Rest[i]; continue; }
                    var inv = Quaternion.Inverse(RestRotation[p]);
                    LocalRotation[i] = inv * RestRotation[i];
                    LocalPosition[i] = inv * (Rest[i] - Rest[p]);
                }
                foreach (var kv in m.Clips)
                {
                    var c = kv.Value;
                    var clip = new Clip
                    {
                        Start = c.Start, Frames = c.Frames, Seconds = c.Seconds, Stride = c.Distance,
                        Speed = c.MoveSpeed > 0.01f ? c.MoveSpeed : c.Distance / Math.Max(0.01f, c.Seconds),
                        PosTimes = new float[n][], RotTimes = new float[n][], Pos = new Vector3[n][], Rot = new Quaternion[n][]
                    };
                    for (int i = 0; i < n; i++)
                    {
                        uint id = m.Bones[i].Controller != 0 ? m.Bones[i].Controller : CryAnimations.Crc32(Names[i]);
                        if (!c.Tracks.TryGetValue(id, out var t)) continue;
                        Quaternion[] rot = null;
                        if (t.Rot != null)
                        {
                            rot = new Quaternion[t.Rot.Length / 4];
                            for (int k = 0; k < rot.Length; k++) rot[k] = UQ(t.Rot[k * 4], t.Rot[k * 4 + 1], t.Rot[k * 4 + 2], t.Rot[k * 4 + 3]);
                        }
                        if (Parent[i] < 0)
                        {
                            // The turn of a turning clip, from its root (degrees, + to the right).
                            if (rot != null && rot.Length > 1)
                                clip.Turn = Mathf.DeltaAngle(0, (Quaternion.Inverse(rot[0]) * rot[rot.Length - 1]).eulerAngles.y);
                            continue;
                        }
                        if (rot != null) { clip.Rot[i] = rot; clip.RotTimes[i] = t.RotTimes; }
                        if (t.Pos != null)
                        {
                            var pos = new Vector3[t.Pos.Length / 3];
                            for (int k = 0; k < pos.Length; k++) pos[k] = U(t.Pos[k * 3], t.Pos[k * 3 + 1], t.Pos[k * 3 + 2]);
                            clip.Pos[i] = pos;
                            clip.PosTimes[i] = t.PosTimes;
                        }
                    }
                    Clips[kv.Key] = clip;
                }
            }
        }
    }

    /// <summary>The MWO model over one MW2 mech (Mw2MwoMechs): follows the MW2 parts every frame.</summary>
    public sealed class Mw2MwoMech : MonoBehaviour
    {
        static readonly int HideId = Shader.PropertyToID("_Mw2RemodelHide");
        static readonly int FadeId = Shader.PropertyToID("_Mw2MwoFade");
        static int s_fadeFrame = -1;

        Mw2MwoMechs.Asset _asset;
        string _model;
        float _scale = 1f;
        GameObject _visual;
        Transform[] _drivers, _sources, _bones;
        MeshRenderer[] _renderers;
        Transform _hips;
        Vector3 _hipsRest;
        int _pelvis = -1;
        Quaternion[] _q;
        Vector3[] _p;
        Renderer[] _originals;
        readonly Dictionary<Transform, Renderer[]> _nodeRenderers = new Dictionary<Transform, Renderer[]>();
        Mw2LodGroup _lods;
        Mw2Cockpit _cockpit;
        readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
        int _frame = -1;
        bool _shown;
        string _pendingMech;
        int _pendingPaint;

        // The walking clips (Locomotion): which MW2 parts aim the torso and arms, the state of the cycle.
        Mw2MechController _controller;
        Mw2MechCombat _combat;
        int _pitch = -1, _leftArm = -1, _rightArm = -1;
        bool[] _inTorso, _inLeftArm, _inRightArm;
        Quaternion[] _w, _lq, _aq;
        Vector3[] _wp, _lp, _ap;
        float _phase, _turnPhase, _idle, _speed, _turn, _loco = -1f;
        Vector3 _lastPosition;
        float _lastYaw;
        bool _hasLast;
        int _advanced = -1;

        // The cockpit of the player's own mech (shown from inside instead of the original's cockpit shell).
        Mw2MwoMechs.Asset _cockpitAsset;
        GameObject _cockpitView;
        bool _cockpitTried, _shellHidden;
        float _brightness = 1f;

        readonly Dictionary<Mw2MechCombat.MountedWeapon, Transform[]> _muzzles = new Dictionary<Mw2MechCombat.MountedWeapon, Transform[]>();
        readonly Dictionary<Mw2MechCombat.MountedWeapon, int> _nextMuzzle = new Dictionary<Mw2MechCombat.MountedWeapon, int>();

        /// <summary>
        /// Where a shot of the weapon leaves while the MWO model is shown: the next "fire" point of its part (a launcher's
        /// tubes in turn); false while the original model shows or the weapon has no part.
        /// </summary>
        internal bool Muzzle(Mw2MechCombat.MountedWeapon weapon, out Transform muzzle)
        {
            muzzle = null;
            if (!_shown || weapon == null || !_muzzles.TryGetValue(weapon, out var list)) return false;
            _nextMuzzle.TryGetValue(weapon, out int k);
            _nextMuzzle[weapon] = (k + 1) % list.Length;
            muzzle = list[k % list.Length];
            return muzzle != null && muzzle.gameObject.activeInHierarchy;
        }

        /// <summary>The muzzle object at a point (within <paramref name="within"/>) while the model is shown, else null.</summary>
        internal Transform MuzzleAt(Vector3 point, float within)
        {
            if (!_shown) return null;
            Transform best = null;
            float nearest = within * within;
            foreach (var list in _muzzles.Values)
                foreach (var m in list)
                {
                    if (m == null) continue;
                    float d = (m.position - point).sqrMagnitude;
                    if (d <= nearest) { nearest = d; best = m; }
                }
            return best;
        }

        /// <summary>For checks: the bone objects shown and whether the model is on.</summary>
        internal bool Shown => _shown;
        internal string Mech => _asset?.Mech;
        internal Renderer[] Renderers => _renderers?.Where(r => r != null).ToArray() ?? Array.Empty<Renderer>();
        /// <summary>For checks: how much the MWO clips pose the model (0 the MW2 pose), the cycle phase and speed (MWO m/s).</summary>
        internal float ClipWeight => Mathf.Max(0, _loco);
        internal float Phase => _phase;
        internal float Speed => _speed;

        internal void Prepare(string model, string mech, int paint)
        {
            _model = model;
            _pendingMech = mech;
            _pendingPaint = paint;
        }

        void Start()
        {
            if (_asset != null || _pendingMech == null) return;
            string mech = _pendingMech;
            _pendingMech = null;
            Mw2MwoMechs.Build(this, _model, mech, _pendingPaint);
        }

        // The shell uses the same replacement builder, then freezes its visual for an isolated camera.
        // Keep ownership on this component so shared MWO assets are released normally with the preview.
        /// <summary>The weapons of the MEK a menu preview shows (no combat component there): name, projectile type, AMS, section.</summary>
        internal IList<(string name, int projectileType, bool ams, int section)> PreviewWeapons;

        internal bool PrepareMenuPreview(IList<(string, int, bool, int)> weapons = null)
        {
            PreviewWeapons = weapons;
            Start();
            if (_asset == null || _visual == null) return false;
            Follow(null);
            enabled = false;
            foreach (var r in _originals) if (r != null) r.enabled = false;
            _visual.transform.SetParent(transform, true);
            _visual.SetActive(true);
            return true;
        }

        internal void Setup(Mw2MwoMechs.Asset asset, string model, float scaleFactor, Color[] paint, float paintGain, float brightness,
                            IList<Mw2MechCombat.MountedWeapon> sources = null)
        {
            _asset = asset;
            _model = model;
            _brightness = brightness;
            asset.Users++;
            TryGetComponent(out _lods);
            TryGetComponent(out _cockpit);
            var shell = new HashSet<Renderer>(_lods != null && _lods.Shell != null ? _lods.Shell : new List<Renderer>());
            _originals = GetComponentsInChildren<Renderer>(true).Where(r => !shell.Contains(r)).ToArray();

            // The MW2 parts by name (the skeleton nodes, not their "LOD{n}" children).
            var parts = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t != transform && !Mw2LodGroup.IsLodChild(t) && !parts.ContainsKey(t.name)) parts[t.name] = t;
            var drivers = MwoMechMap.Drivers(parts.Keys);
            int n = asset.Names.Length;
            _drivers = new Transform[n];
            _sources = new Transform[n];
            foreach (var kv in drivers)
            {
                int bone = asset.Bone(kv.Key);
                if (bone >= 0) _drivers[bone] = parts[kv.Value];
            }
            foreach (int i in asset.Order)
                _sources[i] = _drivers[i] != null ? _drivers[i] : asset.Parent[i] >= 0 ? _sources[asset.Parent[i]] : null;
            foreach (var t in _drivers.Where(t => t != null).Distinct())
            {
                var list = new List<Renderer>();
                if (t.TryGetComponent<Renderer>(out var own)) list.Add(own);
                foreach (Transform child in t)
                    if (Mw2LodGroup.IsLodChild(child) && child.TryGetComponent<Renderer>(out var r)) list.Add(r);
                _nodeRenderers[t] = list.ToArray();
            }

            // Size: the MW2 hip height over the MWO pelvis height.
            _pelvis = asset.Bone("Bip01 Pelvis");
            _hips = _pelvis >= 0 ? _drivers[_pelvis] : null;
            float mw2 = _hips != null ? transform.InverseTransformPoint(_hips.position).y : 0f;
            float mwo = _pelvis >= 0 ? asset.Rest[_pelvis].y : 0f;
            _scale = (mw2 > 0.5f && mwo > 0.5f ? mw2 / mwo : 1f) * scaleFactor;
            if (_hips != null) _hipsRest = transform.InverseTransformPoint(_hips.position);

            _visual = new GameObject($"MWO {asset.Mech} ({model})");
            _bones = new Transform[n];
            _renderers = new MeshRenderer[n];
            _q = new Quaternion[n];
            _p = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                if (asset.Meshes[i] == null) continue;
                var go = new GameObject(asset.Names[i]);
                go.layer = gameObject.layer;
                go.transform.SetParent(_visual.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = asset.Meshes[i];
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterials = asset.Materials[i];
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;   // the graphics mod's sun map draws it
                r.receiveShadows = false;
                _block.Clear();
                _block.SetColor("_Primary", paint[0]);
                _block.SetColor("_Secondary", paint[1]);
                _block.SetColor("_Tertiary", paint[2]);
                _block.SetFloat("_PaintGain", paintGain);
                _block.SetFloat("_Brightness", brightness);
                r.SetPropertyBlock(_block);
                _block.Clear();
                _bones[i] = go.transform;
                _renderers[i] = r;
            }

            // The muzzles: objects on the weapons' bones at the "fire" points of their parts.
            foreach (var (weapon, bone, points) in asset.Muzzles)
            {
                if (sources == null || weapon < 0 || weapon >= sources.Count || _bones[bone] == null) continue;
                var list = new Transform[points.Length];
                for (int k = 0; k < points.Length; k++)
                {
                    list[k] = new GameObject("muzzle").transform;
                    list[k].SetParent(_bones[bone], false);
                    list[k].localPosition = points[k];
                }
                _muzzles[sources[weapon]] = list;
            }

            TryGetComponent(out _controller);
            TryGetComponent(out _combat);
            _pitch = asset.Bone("Bip01 Pitch");
            _leftArm = asset.Bone("Bip01 L UpperArm");
            _rightArm = asset.Bone("Bip01 R UpperArm");
            _inTorso = Subtree(_pitch);
            _inLeftArm = Subtree(_leftArm);
            _inRightArm = Subtree(_rightArm);
            _w = new Quaternion[n]; _lq = new Quaternion[n]; _aq = new Quaternion[n];
            _wp = new Vector3[n]; _lp = new Vector3[n]; _ap = new Vector3[n];
            Follow(null);
        }

        /// <summary>The bones at and under a bone.</summary>
        bool[] Subtree(int top)
        {
            var r = new bool[_asset.Names.Length];
            if (top < 0) return r;
            foreach (int i in _asset.Order) r[i] = i == top || _asset.Parent[i] >= 0 && r[_asset.Parent[i]];
            return r;
        }

        void OnEnable() { Camera.onPreCull += Follow; }
        void OnDisable()
        {
            Camera.onPreCull -= Follow;
            Show(false);
            if (_cockpitView != null) _cockpitView.SetActive(false);
            HideShell(false);
        }

        void LateUpdate() => Follow(null);

        void Follow(Camera camera)
        {
            if (camera != null && _cockpitView != null && _cockpitView.activeSelf && camera == Camera.main)
            {
                // The camera is placed now: the cockpit takes the eye of this frame, its near parts need a near plane.
                PlaceCockpit();
                camera.nearClipPlane = Mathf.Min(camera.nearClipPlane, .03f);
            }
            if (_asset == null || _visual == null || _frame == Time.frameCount && camera != null) return;
            _frame = Time.frameCount;
            if (s_fadeFrame != Time.frameCount)
            {
                s_fadeFrame = Time.frameCount;
                var fade = Mw2PaletteFade.Instance;
                Shader.SetGlobalFloat(FadeId, fade != null ? fade.FadeLevel : 1f);
            }
            bool on = Mw2MwoMechs.Enabled && isActiveAndEnabled && Shader.GetGlobalFloat("_Mw2Infrared") < .5f &&
                      !(_cockpit != null && _cockpit.InCockpit) && _originals.Any(r => r != null && r.enabled && r.transform.IsChildOf(transform));
            Advance();
            Show(on);
            UpdateCockpit(Mw2MwoMechs.Enabled && isActiveAndEnabled && Shader.GetGlobalFloat("_Mw2Infrared") < .5f &&
                          _cockpit != null && _cockpit.InCockpit && !_cockpit.MissileCamera);
            if (!on) return;
            Pose();
        }

        /// <summary>
        /// The meshes the HUD hologram draws for this mech while the MWO model replaces it (also for the player's own mech
        /// seen from the cockpit, where the model is hidden: it is posed for the call): each bone's mesh, its matrix and
        /// the MW2 part it follows (for the part's damage colour). False when the MW2 model shows.
        /// </summary>
        internal bool HologramParts(List<(Mesh mesh, Matrix4x4 matrix, Transform part)> into)
        {
            if (_asset == null || _visual == null || _bones == null || !Mw2MwoMechs.Enabled || !isActiveAndEnabled ||
                Shader.GetGlobalFloat("_Mw2Infrared") >= .5f) return false;
            if (!_shown) Pose();
            for (int i = 0; i < _bones.Length; i++)
                if (_bones[i] != null && _asset.Meshes[i] != null && Visible(_sources[i]))
                    into.Add((_asset.Meshes[i], _bones[i].localToWorldMatrix, _sources[i]));
            return true;
        }

        void Pose()
        {
            // The MW2 pose: each bone turns as its MW2 part turns from the rest pose, about its own pivot.
            var inverse = Quaternion.Inverse(transform.rotation);
            if (_loco < 1f)
                foreach (int i in _asset.Order)
                {
                    int parent = _asset.Parent[i];
                    var driver = _drivers[i];
                    _q[i] = driver != null && driver.IsChildOf(transform) ? inverse * driver.rotation : parent >= 0 ? _q[parent] : Quaternion.identity;
                    _p[i] = parent >= 0 ? _p[parent] + _q[parent] * (_asset.Rest[i] - _asset.Rest[parent]) : _asset.Rest[i];
                    if (i == _pelvis && _hips != null && _hips.IsChildOf(transform))
                        _p[i] += (transform.InverseTransformPoint(_hips.position) - _hipsRest) / _scale;
                }
            // The MWO clips, blended over the MW2 pose while the mech changes between walking and falling.
            if (_loco > 0f)
            {
                Locomotion(inverse);
                for (int i = 0; i < _q.Length; i++)
                {
                    var q = _w[i] * Quaternion.Inverse(_asset.RestRotation[i]);
                    if (_loco >= 1f) { _q[i] = q; _p[i] = _wp[i]; }
                    else { _q[i] = Quaternion.Slerp(_q[i], q, _loco); _p[i] = Vector3.Lerp(_p[i], _wp[i], _loco); }
                }
            }
            _visual.transform.SetPositionAndRotation(transform.position, transform.rotation);
            _visual.transform.localScale = Vector3.one * (_scale * transform.lossyScale.x);
            _visual.layer = gameObject.layer;
            for (int i = 0; i < _bones.Length; i++)
            {
                if (_bones[i] == null) continue;
                _bones[i].localPosition = _p[i];
                _bones[i].localRotation = _q[i];
                _renderers[i].enabled = Visible(_sources[i]);
                _bones[i].gameObject.layer = gameObject.layer;
            }
        }

        Mw2MwoMechs.Asset.Clip _walk, _run;
        float _runWeight;
        bool _reverse;

        /// <summary>
        /// Once a frame: how far the MW2 mech went along its heading and how it turned, in MWO metres; the walking cycle
        /// advances by the distance over its stride (walk and run blended by speed), so the feet keep to the ground; the
        /// turning step by the angle over the clip's turn. The clips pose the model while the mech stands up; falling over
        /// and the wreck go back to the MW2 pose.
        /// </summary>
        void Advance()
        {
            if (_advanced == Time.frameCount) return;
            _advanced = Time.frameCount;
            float dt = Time.deltaTime;
            var clips = _asset.Clips;
            bool can = clips.ContainsKey("stand") && clips.TryGetValue("walk_fwd", out _walk) && _pitch >= 0;
            bool upright = can && !(_combat != null && _combat.Destroyed) &&
                           !(_controller != null && (_controller.FallingOver || _controller.FallenOver));
            float target = upright ? 1f : 0f;
            _loco = _loco < 0 ? target : Mathf.MoveTowards(_loco, target, dt * 3f);
            if (!can) return;

            var position = transform.position;
            float yaw = transform.eulerAngles.y;
            if (!_hasLast || dt <= 0f)
            {
                _lastPosition = position;
                _lastYaw = yaw;
                _hasLast = true;
                return;
            }
            float unit = Mathf.Max(1e-4f, _scale * transform.lossyScale.x);   // world units per MWO metre
            var step = position - _lastPosition;
            float turn = Mathf.DeltaAngle(_lastYaw, yaw);
            _lastPosition = position;
            _lastYaw = yaw;
            var forward = transform.forward;
            forward.y = 0f;
            float distance = forward.sqrMagnitude > 1e-6f ? Vector3.Dot(step, forward.normalized) / unit : 0f;
            if (Mathf.Abs(distance) > 50f) distance = 0f;   // the mech was placed, not walked
            float k = 1f - Mathf.Exp(-dt / 0.25f);
            _speed += (distance / dt - _speed) * k;
            _turn += (turn / dt - _turn) * k;
            _idle += dt;
            if (_controller != null && _controller.LegsOffGround) return;

            _reverse = false;
            clips.TryGetValue("run_fwd", out _run);
            if (_speed < 0f)
            {
                if (clips.TryGetValue("walk_bwd", out var back)) { _walk = back; clips.TryGetValue("run_bwd", out _run); }
                else _reverse = true;
            }
            float s = Mathf.Abs(_speed);
            _runWeight = _run != null && _run.Speed > _walk.Speed + 0.1f ? Mathf.Clamp01((s - _walk.Speed) / (_run.Speed - _walk.Speed)) : 0f;
            float stride = Mathf.Lerp(_walk.Stride, _run != null ? _run.Stride : _walk.Stride, _runWeight);
            if (stride > 0.1f) _phase = Mathf.Repeat(_phase + Mathf.Abs(distance) / stride, 1f);
            if (clips.TryGetValue(_turn >= 0f ? "stand_turn_Right" : "stand_turn_Left", out var turning) && Mathf.Abs(turning.Turn) > 1f)
                _turnPhase = Mathf.Repeat(_turnPhase + Mathf.Abs(turn) / Mathf.Abs(turning.Turn), 1f);
        }

        readonly List<(Mw2MwoMechs.Asset.Clip clip, float at, float weight)> _blend = new List<(Mw2MwoMechs.Asset.Clip, float, float)>();

        /// <summary>
        /// The pose of the clips (stand, turn on the spot, walk and run, forward or back, in the air the flight clip),
        /// blended by speed and turn rate, in the model (_w, _wp); then the torso turns as the MW2 torso turns from the
        /// hips (twist and pitch) and each arm as the MW2 arm turns from the torso.
        /// </summary>
        void Locomotion(Quaternion inverse)
        {
            var clips = _asset.Clips;
            _blend.Clear();
            if (_walk == null) clips.TryGetValue("walk_fwd", out _walk);
            clips.TryGetValue("stand", out var stand);
            if (_controller != null && _controller.LegsOffGround)
            {
                var air = clips.TryGetValue("flight_idle", out var flight) ? flight : stand;
                if (air != null) _blend.Add((air, Mathf.Repeat(_idle / Mathf.Max(0.1f, air.Seconds), 1f), 1f));
            }
            else if (_walk != null && stand != null)
            {
                float s = Mathf.Abs(_speed), w = Mathf.Max(0.5f, _walk.Speed);
                float move = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.08f * w, 0.35f * w, s));
                clips.TryGetValue(_turn >= 0f ? "stand_turn_Right" : "stand_turn_Left", out var turning);
                float turn = turning != null ? (1f - move) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(3f, 15f, Mathf.Abs(_turn))) : 0f;
                float phase = _reverse ? 1f - _phase : _phase;
                _blend.Add((stand, Mathf.Repeat(_idle / Mathf.Max(0.1f, stand.Seconds), 1f), 1f - move - turn));
                if (turn > 0f) _blend.Add((turning, _turnPhase, turn));
                _blend.Add((_walk, phase, move * (1f - (_run != null ? _runWeight : 0f))));
                if (_run != null) _blend.Add((_run, phase, move * _runWeight));
            }

            int n = _w.Length;
            for (int i = 0; i < n; i++)
            {
                var restRot = _asset.LocalRotation[i];
                var restPos = _asset.LocalPosition[i];
                Vector4 sum = Vector4.zero;
                Vector3 pos = Vector3.zero;
                float total = 0f;
                foreach (var (clip, at, weight) in _blend)
                {
                    if (weight <= 1e-3f) continue;
                    float frame = clip.Start + at * clip.Frames;
                    var q = restRot;
                    if (clip.Rot[i] != null)
                    {
                        CryAnimations.Interval(clip.RotTimes[i], frame, out int a, out int b, out float u);
                        q = Quaternion.Slerp(clip.Rot[i][a], clip.Rot[i][b], u);
                    }
                    var p = restPos;
                    if (clip.Pos[i] != null)
                    {
                        CryAnimations.Interval(clip.PosTimes[i], frame, out int a, out int b, out float u);
                        p = Vector3.Lerp(clip.Pos[i][a], clip.Pos[i][b], u);
                    }
                    if (Quaternion.Dot(q, restRot) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                    sum += new Vector4(q.x, q.y, q.z, q.w) * weight;
                    pos += p * weight;
                    total += weight;
                }
                if (total > 1e-4f && sum.sqrMagnitude > 1e-8f)
                {
                    sum.Normalize();
                    _lq[i] = new Quaternion(sum.x, sum.y, sum.z, sum.w);
                    _lp[i] = pos / total;
                }
                else { _lq[i] = restRot; _lp[i] = restPos; }
            }
            foreach (int i in _asset.Order)
            {
                int p = _asset.Parent[i];
                if (p < 0) { _w[i] = Quaternion.identity; _wp[i] = _asset.LocalPosition[i]; continue; }
                _w[i] = _w[p] * _lq[i];
                _wp[i] = _wp[p] + _w[p] * _lp[i];
            }

            // The aim of the MW2 mech: torso twist and pitch, arm pitch.
            var head = _drivers[_pitch];
            if (head == null || !head.IsChildOf(transform)) return;
            var torso = inverse * head.rotation;
            var hips = _pelvis >= 0 ? _drivers[_pelvis] : null;
            var twist = hips != null && hips != head && hips.IsChildOf(transform) ? torso * Quaternion.Inverse(inverse * hips.rotation) : torso;
            Turn(_inTorso, _pitch, twist);
            foreach (var (bone, mask) in new[] { (_leftArm, _inLeftArm), (_rightArm, _inRightArm) })
            {
                var arm = bone >= 0 ? _drivers[bone] : null;
                if (arm == null || arm == head || !arm.IsChildOf(transform)) continue;
                Turn(mask, bone, (inverse * arm.rotation) * Quaternion.Inverse(torso));
            }
        }

        /// <summary>Turns the bones of a mask about the pivot of one bone, in the model.</summary>
        void Turn(bool[] mask, int pivot, Quaternion r)
        {
            if (pivot < 0) return;
            var at = _wp[pivot];
            for (int i = 0; i < mask.Length; i++)
            {
                if (!mask[i]) continue;
                _w[i] = r * _w[i];
                _wp[i] = at + r * (_wp[i] - at);
            }
        }

        /// <summary>A part shows while it is on the mech and not hidden as lost (a node without a model shows).</summary>
        bool Visible(Transform node)
        {
            if (node == null) return true;
            if (!node.IsChildOf(transform)) return false;
            if (!_nodeRenderers.TryGetValue(node, out var list) || list.Length == 0) return true;
            foreach (var r in list) if (r != null && (_lods == null ? r.enabled : !_lods.IsHidden(r))) return true;
            return false;
        }

        /// <summary>
        /// The MWO cockpit around the pilot's eye while the player looks out of their own mech: made on first use, set at the
        /// eye node turned as the cockpit view without the pilot's free look (Mw2Cockpit.ViewRotation), at the model's
        /// scale; the original's cockpit shell is hidden meanwhile.
        /// </summary>
        void UpdateCockpit(bool inside)
        {
            if (inside && !_cockpitTried)
            {
                _cockpitTried = true;
                _cockpitAsset = Mw2MwoMechs.Cockpit(_asset.Mech);
                if (_cockpitAsset != null && _cockpitAsset.Meshes.Length > 0 && _cockpitAsset.Meshes[0] != null)
                {
                    _cockpitAsset.Users++;
                    _cockpitView = new GameObject($"MWO cockpit {_asset.Mech}");
                    _cockpitView.AddComponent<MeshFilter>().sharedMesh = _cockpitAsset.Meshes[0];
                    var r = _cockpitView.AddComponent<MeshRenderer>();
                    r.sharedMaterials = _cockpitAsset.Materials[0];
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    _block.Clear();
                    _block.SetFloat("_PaintGain", 1f);
                    _block.SetFloat("_Brightness", _brightness);
                    r.SetPropertyBlock(_block);
                    _block.Clear();
                    _cockpitView.SetActive(false);
                }
            }
            bool show = inside && _cockpitView != null;
            if (_cockpitView != null)
            {
                if (_cockpitView.activeSelf != show) _cockpitView.SetActive(show);
                if (show) PlaceCockpit();
            }
            HideShell(show);
        }

        void PlaceCockpit()
        {
            if (_cockpit == null || _cockpit.Eye == null) return;
            _cockpitView.transform.SetPositionAndRotation(_cockpit.Eye.position, _cockpit.ViewRotation);
            _cockpitView.transform.localScale = Vector3.one * (_scale * transform.lossyScale.x);
            _cockpitView.layer = gameObject.layer;
        }

        /// <summary>Hides or shows the original's cockpit shell (the shader's remodel hide, as for the other parts).</summary>
        void HideShell(bool hide)
        {
            if (_shellHidden == hide || _lods == null || _lods.Shell == null) return;
            _shellHidden = hide;
            foreach (var r in _lods.Shell)
            {
                if (r == null) continue;
                r.GetPropertyBlock(_block);
                _block.SetFloat(HideId, hide ? 2f : 0f);
                r.SetPropertyBlock(_block);
                _block.Clear();
            }
        }

        /// <summary>Turns the MWO model on or off and hides or shows the MW2 parts (a part that came off stays MW2).</summary>
        void Show(bool on)
        {
            if (_visual != null && _visual.activeSelf != on) _visual.SetActive(on);
            if (_originals == null) return;
            foreach (var r in _originals)
            {
                if (r == null) continue;
                bool hide = on && r.transform.IsChildOf(transform);
                if (!hide && !_shown) continue;
                r.GetPropertyBlock(_block);
                _block.SetFloat(HideId, hide ? 2f : 0f);
                r.SetPropertyBlock(_block);
                _block.Clear();
            }
            _shown = on;
        }

        void OnDestroy()
        {
            Show(false);
            HideShell(false);
            if (_visual != null) Destroy(_visual);
            if (_cockpitView != null) Destroy(_cockpitView);
            if (_cockpitAsset != null)
            {
                _cockpitAsset.Users--;
                Mw2MwoMechs.Released(_cockpitAsset);
                _cockpitAsset = null;
            }
            if (_asset != null)
            {
                _asset.Users--;
                Mw2MwoMechs.Released(_asset);
                _asset = null;
            }
        }
    }
}

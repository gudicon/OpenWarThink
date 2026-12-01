using System;
using System.IO;
using UnityEngine;

namespace MW2
{
    /// <summary>Separate authored PBR channels; packed into one GPU surface array only after loading.
    /// Albedo is sRGB; normals, metallic, smoothness and AO are linear. Legacy RGBA surfaces remain supported.</summary>
    internal sealed class Mw2PbrTextureSet : IDisposable
    {
        internal Texture2DArray Albedo, Normal, Surface;

        internal static Mw2PbrTextureSet Load(string folder, int columns, int rows = 1)
        {
            var result = new Mw2PbrTextureSet();
            Texture2D a = null, n = null, m = null, s = null, o = null, packed = null;
            try
            {
                string path = Mw2Mods.Resolve(folder + "/albedo.png");
                if (path == null) throw new IOException("Missing " + folder + "/albedo.png");
                string directory = Path.GetDirectoryName(path);
                string Resolve(string name, bool required)
                {
                    string value = Mw2Mods.Resolve(folder + "/" + name + ".png");
                    if (value == null) { if (required) throw new IOException("Missing " + folder + "/" + name + ".png"); return null; }
                    if (!string.Equals(directory, Path.GetDirectoryName(value), StringComparison.OrdinalIgnoreCase))
                        throw new IOException("PBR channel set must come from one mod: " + folder);
                    return value;
                }
                a = Read(path, false); n = Read(Resolve("normal", true), true);
                string metallic = Resolve("metallic", false), smoothness = Resolve("smoothness", false), ao = Resolve("ao", false);
                if (metallic != null || smoothness != null || ao != null)
                {
                    if (metallic == null || smoothness == null || ao == null)
                        throw new IOException("Provide all three separate metallic, smoothness and ao maps: " + folder);
                    m = Read(metallic, true); s = Read(smoothness, true); o = Read(ao, true);
                    Match(a, m); Match(a, s); Match(a, o);
                    var mp = m.GetPixels32(); var sp = s.GetPixels32(); var op = o.GetPixels32();
                    var pixels = new Color32[mp.Length];
                    for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(mp[i].r, (byte)(255 - sp[i].r), op[i].r, 128);
                    packed = new Texture2D(a.width, a.height, TextureFormat.RGBA32, false, true);
                    packed.SetPixels32(pixels); packed.Apply(false);
                }
                else packed = Read(Resolve("surface", true), true);
                Match(a, n); Match(a, packed);
                int tile = rows > 0 ? a.height / rows : 0;
                if (columns < 1 || rows < 1 || columns * rows > 256 || a.height % rows != 0 || a.width != tile * columns || tile < 16 || tile > 2048)
                    throw new IOException("PBR atlas must contain a grid of square 16..2048 pixel tiles: " + folder);
                result.Albedo = Array(a, columns, rows, false);
                result.Normal = Array(n, columns, rows, true);
                result.Surface = Array(packed, columns, rows, true);
                return result;
            }
            catch { result.Dispose(); throw; }
            finally { Drop(a); Drop(n); Drop(m); Drop(s); Drop(o); Drop(packed); }
        }

        static Texture2D Read(string path, bool linear)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear);
            try
            {
                if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(path), false)) throw new IOException("Cannot decode " + path);
                texture.name = Path.GetFileName(path); return texture;
            }
            catch { Drop(texture); throw; }
        }
        static void Match(Texture2D first, Texture2D second)
        {
            if (first.width != second.width || first.height != second.height) throw new IOException("PBR channel dimensions differ");
        }
        static Texture2DArray Array(Texture2D source, int columns, int rows, bool linear)
        {
            int size = source.height / rows;
            var result = new Texture2DArray(size, size, columns * rows, TextureFormat.RGBA32, true, linear)
            { name = source.name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4,
                hideFlags = HideFlags.HideAndDontSave };
            try
            {
                for (int i = 0; i < columns * rows; i++)
                    result.SetPixels(source.GetPixels((i % columns) * size, (rows - 1 - i / columns) * size, size, size), i);
                result.Apply(true, true); return result;
            }
            catch { Drop(result); throw; }
        }
        static void Drop(UnityEngine.Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }
        public void Dispose() { Drop(Albedo); Drop(Normal); Drop(Surface); Albedo = Normal = Surface = null; }
    }
}

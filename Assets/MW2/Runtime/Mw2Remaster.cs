using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace MW2
{
    /// <summary>Opt-in rendering-only additions. Every global returns to zero when the owning mod is disabled.</summary>
    internal static class Mw2Remaster
    {
        internal static bool Enabled { get; private set; }
        internal static bool DamageMarks, FootDust;
        internal static bool PantherGeometry;
        internal static int MaxMarks = 48;
        internal static float MarkLife = 24;
        internal static int Biome = -1;
        internal static int ActiveBiome { get; private set; }
        static Mw2PbrTextureSet terrain;
        static Texture2D mountainDetail, mountainPanorama;
        static Vector4 ground = new Vector4(.5f, .5f, .5f, 1);

        static Dictionary<string, object> Section(Dictionary<string, object> root, string key) =>
            root.TryGetValue(key, out var value) && value is Dictionary<string, object> section ? section : new Dictionary<string, object>();
        static float Number(Dictionary<string, object> root, string key, float fallback, float min, float max) =>
            root.TryGetValue(key, out var value) && value is double n && !double.IsNaN(n) && !double.IsInfinity(n) ? Mathf.Clamp((float)n, min, max) : fallback;
        static bool Flag(Dictionary<string, object> root, string key, bool fallback) => root.TryGetValue(key, out var value) && value is bool b ? b : fallback;

        internal static void Apply()
        {
            Enabled = DamageMarks = FootDust = PantherGeometry = false;
            Shader.SetGlobalFloat("_Mw2HideMountains", 0);
            Shader.SetGlobalFloat("_Mw2RemodelEnabled",0);
            Shader.SetGlobalFloat("_Mw2MountainDetailEnabled", 0);
            if (mountainDetail != null) UnityEngine.Object.Destroy(mountainDetail);
            mountainDetail = null;
            Shader.SetGlobalFloat("_Mw2MountainPanoramaEnabled",0);
            if (mountainPanorama != null) UnityEngine.Object.Destroy(mountainPanorama);
            mountainPanorama = null;
            terrain?.Dispose(); terrain = null;
            Shader.SetGlobalVector("_Mw2RemasterGlass", Vector4.zero);
            Shader.SetGlobalVector("_Mw2RemasterTerrain", Vector4.zero);
            Shader.SetGlobalVector("_Mw2RemasterAtmosphere", Vector4.zero);
            Mw2RemasterEffects.Clear();
            string path = Mw2Mods.Resolve("graphics/remaster.json");
            if (path == null || !Mw2Graphics.Current.Lighting) return;
            try
            {
                if (!(Formats.MiniJson.Parse(File.ReadAllText(path)) is Dictionary<string, object> root))
                    throw new IOException("graphics/remaster.json must contain an object");
                Enabled = Flag(root, "enabled", true);
                if (!Enabled) return;
                Shader.SetGlobalFloat("_Mw2HideMountains", 1);
                PantherGeometry = Flag(Section(root,"models"),"panther",false);
                Shader.SetGlobalFloat("_Mw2RemodelEnabled",PantherGeometry ? 1 : 0);
                var skySettings = Section(root,"sky");
                Shader.SetGlobalVector("_Mw2SolarParams",new Vector4(Number(skySettings,"sunSize",3.5f,1,8),0,0,0));
                string panoramaPath = Mw2Mods.Resolve("graphics/sky/mountain-panorama.png");
                if (panoramaPath != null)
                {
                    mountainPanorama = new Texture2D(2,2,TextureFormat.RGBA32,true,false)
                        {name="HD mountain panorama",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=8};
                    if (ImageConversion.LoadImage(mountainPanorama,File.ReadAllBytes(panoramaPath)))
                    {
                        Shader.SetGlobalTexture("_Mw2MountainPanorama",mountainPanorama);
                        Shader.SetGlobalFloat("_Mw2MountainPanoramaEnabled",1);
                    }
                }
                string mountainPath = Mw2Mods.Resolve("graphics/sky/mountain-rock.png");
                if (mountainPath != null)
                {
                    mountainDetail = new Texture2D(2, 2, TextureFormat.RGBA32, true, false)
                        { name = "Remastered mountain geology", wrapMode = TextureWrapMode.Repeat,
                          filterMode = FilterMode.Trilinear, anisoLevel = 4 };
                    if (ImageConversion.LoadImage(mountainDetail, File.ReadAllBytes(mountainPath)))
                    {
                        Shader.SetGlobalTexture("_Mw2MountainDetail", mountainDetail);
                        Shader.SetGlobalFloat("_Mw2MountainDetailEnabled", 1);
                    }
                }
                var glass = Section(root, "glass");
                Shader.SetGlobalVector("_Mw2RemasterGlass", new Vector4(Flag(glass, "enabled", true) ? 1 : 0,
                    Number(glass, "smoothness", .84f, .5f, .96f), Number(glass, "reflections", .6f, 0, 1),
                    // "sky" 0..1: share of the sky's light and colour in the glass (Mw2ArmoredGlass); 0 = fixed tint.
                    Number(glass, "sky", 0f, 0, 1)));
                // Alpha: "brightness", a factor on the glass's own light (1 = the former dark glazing).
                Shader.SetGlobalColor("_Mw2RemasterGlassTint", new Color(.14f, .22f, .27f, Number(glass, "brightness", 1f, .25f, 6f)));
                var atmosphere = Section(root, "atmosphere");
                Shader.SetGlobalVector("_Mw2RemasterAtmosphere", new Vector4(
                    Number(atmosphere, "haze", .35f, 0, 1), Number(atmosphere, "skyDesaturation", .55f, 0, 1),
                    Number(atmosphere, "cloudCoverage", .5f, 0, 1), Flag(atmosphere, "enabled", true) ? 1 : 0));
                var land = Section(root, "terrain");
                if (Flag(land, "enabled", true))
                {
                    terrain = Mw2PbrTextureSet.Load("graphics/terrain", 4);
                    Shader.SetGlobalTexture("_Mw2TerrainAlbedo", terrain.Albedo);
                    Shader.SetGlobalTexture("_Mw2TerrainNormal", terrain.Normal);
                    Shader.SetGlobalTexture("_Mw2TerrainSurface", terrain.Surface);
                    Shader.SetGlobalVector("_Mw2RemasterTerrain", new Vector4(1,
                        Number(land, "nearMetres", 4, 1, 16), Number(land, "farMetres", 22, 8, 80), Number(land, "detailDistance", 100, 20, 400)));
                    Shader.SetGlobalVector("_Mw2TerrainStrength", new Vector4(Number(land, "colorBlend", .8f, 0, 1),
                        Number(land, "normalStrength", .45f, 0, 1), 0, 0));
                    string biome = land.TryGetValue("biome", out var value) ? value as string : "auto";
                    Biome = Array.IndexOf(new[] { "grass", "rock", "sand", "snow" }, (biome ?? "auto").ToLowerInvariant());
                    SetGround(ground);
                }
                var effects = Section(root, "effects");
                DamageMarks = Flag(effects, "damageMarks", true);
                FootDust = Flag(effects, "footstepDust", true);
                MaxMarks = (int)Number(effects, "maxMarks", 48, 8, 128);
                MarkLife = Number(effects, "markSeconds", 24, 4, 90);
                Debug.Log("MW2 remaster: loaded " + path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is Formats.MiniJson.Error)
            {
                Enabled = DamageMarks = FootDust = PantherGeometry = false;
                Shader.SetGlobalFloat("_Mw2HideMountains", 0);
                Shader.SetGlobalFloat("_Mw2RemodelEnabled",0);
                terrain?.Dispose(); terrain = null;
                Shader.SetGlobalVector("_Mw2RemasterGlass", Vector4.zero);
                Shader.SetGlobalVector("_Mw2RemasterTerrain", Vector4.zero);
                Shader.SetGlobalVector("_Mw2RemasterAtmosphere", Vector4.zero);
                Debug.LogWarning("MW2 remaster: " + e.Message);
            }
        }

        internal static void SetGround(Vector4 color)
        {
            ground = color;
            int biome = Biome;
            if (biome < 0)
                biome = color.y > color.x * 1.04f && color.y > color.z * 1.2f ? 0 :
                    Mathf.Min(color.x, Mathf.Min(color.y, color.z)) > .67f ? 3 :
                    color.x > color.z * 1.25f && color.y > color.z * 1.15f ? 2 : 1;
            Shader.SetGlobalVector("_Mw2TerrainTint", new Vector4(color.x, color.y, color.z, biome));
            ActiveBiome = biome;
        }

        internal static void GroundSource(Material material)
        {
            if (material == null || !(material.mainTexture is Texture2D texture) || !texture.isReadable) return;
            var palette = material.GetTexture("_Palette") as Texture2D;
            bool indexed = material.HasProperty("_Paletted") && material.GetFloat("_Paletted") > .5f && palette != null && palette.isReadable;
            Color sum = Color.black; int count = 0;
            for (int y = 0; y < texture.height; y += Mathf.Max(1, texture.height / 16))
                for (int x = 0; x < texture.width; x += Mathf.Max(1, texture.width / 16))
                {
                    Color c = texture.GetPixel(x, y);
                    if (indexed) c = palette.GetPixel(Mathf.RoundToInt(c.r * 255), 0);
                    sum += c; count++;
                }
            if (count > 0) SetGround((Vector4)(sum / count));
        }
    }
}

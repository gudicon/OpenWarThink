using System;
using System.IO;
using UnityEngine;

namespace MW2
{
    // Optional graphics mod atlases: four columns (paint, metal, mechanics, weapons).
    // Normal RGB is tangent-space XYZ; surface RGBA is metallic, roughness, AO, albedo factor.
    internal static class Mw2MechTextures
    {
        static Mw2PbrTextureSet maps;
        static Texture2D paintTints;
        static Texture2DArray paintMacros;
        static Texture2DArray originalNormals, originalSurface;
        internal static bool HasAuthoredProfile {get; private set;}

        internal static void SetOriginalPbrSources(System.Collections.Generic.Dictionary<int,Color[]> sources,
            System.Collections.Generic.Dictionary<int,string> textureNames)
        {
            if(originalNormals!=null) UnityEngine.Object.Destroy(originalNormals);
            if(originalSurface!=null) UnityEngine.Object.Destroy(originalSurface);
            var profile=Mw2MechMaterialProfile.Load(); HasAuthoredProfile=profile!=null;
            Texture2DArray Array(string name) => new Texture2DArray(128,128,profile!=null?512:256,TextureFormat.RGBA32,true,true)
            {name=name,wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Trilinear,anisoLevel=4,
                hideFlags=HideFlags.HideAndDontSave};
            originalNormals=Array("Original CEL normals"); originalSurface=Array("Original CEL roughness and cavities");
            var normals=new Color[128*128]; var surface=new Color[128*128];
            for(int layer=0;layer<256;layer++)
            {
                sources.TryGetValue(0x100+layer,out var pixels);
                for(int y=0;y<128;y++) for(int x=0;x<128;x++)
                {
                    int at=y*128+x;
                    if(pixels==null) { normals[at]=new Color(.5f,.5f,1,1); surface[at]=new Color(.5f,0,0,0); continue; }
                    float c=pixels[at].grayscale;
                    float l=pixels[y*128+(x+127)%128].grayscale, r=pixels[y*128+(x+1)%128].grayscale;
                    float d=pixels[((y+127)%128)*128+x].grayscale, u=pixels[((y+1)%128)*128+x].grayscale;
                    var n=new Vector3(-Mathf.Clamp(r-l,-.22f,.22f),-Mathf.Clamp(u-d,-.22f,.22f),1).normalized;
                    normals[at]=new Color(n.x*.5f+.5f,n.y*.5f+.5f,n.z*.5f+.5f,1);
                    float local=(l+r+d+u)*.25f-c;
                    surface[at]=new Color(.5f+local*.5f,Mathf.Max(0,local),0,0);
                }
                originalNormals.SetPixels(normals,layer); originalSurface.SetPixels(surface,layer);
                if(profile!=null)
                {
                    textureNames.TryGetValue(0x100+layer,out var name);
                    bool authored=profile.Maps(name,out var authoredNormals,out var authoredSurface);
                    originalNormals.SetPixels(authored?authoredNormals:normals,layer+256);
                    originalSurface.SetPixels(authored?authoredSurface:surface,layer+256);
                }
            }
            originalNormals.Apply(true,true); originalSurface.Apply(true,true);
            Shader.SetGlobalTexture("_Mw2OriginalMechNormals",originalNormals);
            Shader.SetGlobalTexture("_Mw2OriginalMechMaps",originalSurface);
        }

        internal static void SetPaintMacros(System.Collections.Generic.Dictionary<int, Color[]> macros)
        {
            if (paintMacros != null) UnityEngine.Object.Destroy(paintMacros);
            paintMacros = new Texture2DArray(128, 128, 256, TextureFormat.RGBA32, true, false)
            { name = "Original faction camouflage", wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear, hideFlags = HideFlags.HideAndDontSave };
            var empty = new Color[128 * 128];
            for (int i = 0; i < empty.Length; i++) empty[i] = new Color(.85f,.85f,.85f,1);
            for (int i = 0; i < 256; i++)
                paintMacros.SetPixels(macros != null && macros.TryGetValue(0x100+i, out var pixels) ? pixels : empty, i);
            paintMacros.Apply(true, true);
            Shader.SetGlobalTexture("_Mw2MechPaintMacros", paintMacros);
        }

        internal static void SetPaintTints(System.Collections.Generic.Dictionary<int, Color> tints)
        {
            if (paintTints == null)
                paintTints = new Texture2D(256, 1, TextureFormat.RGBA32, false, true)
                { name = "Mech faction tints", filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color[256];
            if (tints != null)
                foreach (var item in tints)
                    if (item.Key >= 0x100 && item.Key < 0x200) pixels[item.Key & 255] = item.Value;
            paintTints.SetPixels(pixels); paintTints.Apply(false);
            Shader.SetGlobalTexture("_Mw2MechPaintTints", paintTints);
        }

        internal static void Apply()
        {
            Shader.SetGlobalFloat("_Mw2MechRetexture", 0);
            Shader.SetGlobalFloat("_Mw2MechReplacePaint", 0);
            Shader.SetGlobalFloat("_Mw2MechReplaceMetal", 0);
            Shader.SetGlobalVector("_Mw2OriginalMechPbr", Vector4.zero);
            Shader.DisableKeyword("MW2_ORIGINAL_PBR");
            maps?.Dispose(); maps = null;
            try
            {
                string originalSettings = Mw2Mods.Resolve("graphics/mechs/original-pbr.json");
                if (originalSettings != null)
                {
                    if (!(Formats.MiniJson.Parse(File.ReadAllText(originalSettings)) is System.Collections.Generic.Dictionary<string, object> original))
                        throw new IOException("original-pbr.json must contain an object.");
                    if (!original.TryGetValue("enabled", out var enabled) || !(enabled is bool off) || off)
                    {
                        float Number(string key, float fallback, float max) => original.TryGetValue(key, out var value) &&
                            value is double number && !double.IsNaN(number) && !double.IsInfinity(number) ? Mathf.Clamp((float)number,0,max) : fallback;
                        Shader.SetGlobalVector("_Mw2OriginalMechPbr", new Vector4(
                            Number("normalStrength",.18f,.5f), Number("roughnessVariation",.10f,.3f),
                            Number("cavityStrength",.06f,.2f),1));
                        Shader.EnableKeyword("MW2_ORIGINAL_PBR");
                        Debug.Log("MW2 original mech PBR: " + originalSettings);
                    }
                }
                string a = Mw2Mods.Resolve("graphics/mechs/albedo.png");
                if (a == null) return;
                bool replacePaint = false;
                bool replaceMetal = false;
                float tileMetres = 1.25f;
                int columns = 4;
                float normalStrength = .85f;
                float hardSurfaceBlend = 0;
                bool preserveCamo = false;
                string settings = Mw2Mods.Resolve("graphics/mechs/material.json");
                if (settings != null && Path.GetDirectoryName(settings) == Path.GetDirectoryName(a))
                {
                    if (!(Formats.MiniJson.Parse(File.ReadAllText(settings)) is System.Collections.Generic.Dictionary<string, object> config))
                        throw new IOException("Mech material.json must contain an object.");
                    if (config.TryGetValue("columns", out var cols) && cols is double count) columns = Mathf.Clamp((int)count, 4, 5);
                    if (config.TryGetValue("normalStrength", out var strength) && strength is double ns) normalStrength = Mathf.Clamp((float)ns, 0, 2);
                    if (config.TryGetValue("hardSurfaceBlend", out var flat) && flat is double blend) hardSurfaceBlend = Mathf.Clamp01((float)blend);
                    preserveCamo = config.TryGetValue("preserveCamo", out var camo) && camo is bool keep && keep;
                    replacePaint = config.TryGetValue("replacePaint", out var enabled) && enabled is bool yes && yes;
                    replaceMetal = config.TryGetValue("replaceMetal", out var metal) && metal is bool bare && bare;
                    if (config.TryGetValue("tileMetres", out var metres) && metres is double size)
                        tileMetres = Mathf.Clamp((float)size, .25f, 16f);
                }
                maps = Mw2PbrTextureSet.Load("graphics/mechs", columns);
                Shader.SetGlobalTexture("_Mw2MechAlbedo", maps.Albedo);
                Shader.SetGlobalTexture("_Mw2MechNormal", maps.Normal);
                Shader.SetGlobalTexture("_Mw2MechSurface", maps.Surface);
                Shader.SetGlobalVector("_Mw2MechMaterial", new Vector4(columns, normalStrength, preserveCamo ? 1 : 0, hardSurfaceBlend));
                Shader.SetGlobalFloat("_Mw2MechScale", 1f / tileMetres);
                Shader.SetGlobalFloat("_Mw2MechReplacePaint", replacePaint ? 1 : 0);
                Shader.SetGlobalFloat("_Mw2MechReplaceMetal", replaceMetal ? 1 : 0);
                Shader.SetGlobalFloat("_Mw2MechRetexture", 1);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is Formats.MiniJson.Error)
            {
                maps?.Dispose(); maps = null;
                Debug.LogWarning("MW2 mech textures: " + e.Message);
            }
        }

    }
}

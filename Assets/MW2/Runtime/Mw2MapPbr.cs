using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace MW2
{
    // Independent map-only material pack. Called after the remaster resets terrain globals.
    internal static class Mw2MapPbr
    {
        static Mw2PbrTextureSet buildings, terrain, facades;
        static float Number(Dictionary<string, object> root, string key, float fallback, float min, float max) =>
            root.TryGetValue(key, out var value) && value is double n && !double.IsNaN(n) && !double.IsInfinity(n)
                ? Mathf.Clamp((float)n, min, max) : fallback;

        static readonly string[] FacadeNames = { "WINDOW1", "WINDOW2", "WINDOW3", "WINDOW4", "WINDOW5", "WINDOW6", "WINDOW7", "WINDOW8", "WINDOW9", "DOOR1", "DOOR2", "DOOR3", "DOOR4", "DOOR5", "DOOR6", "FLOOR1", "FLOOR2", "FLOOR3", "FLOOR4", "FLOOR5", "FLOOR6", "SIDEWAL0", "SLHORIC", "SLMESH", "SLMETSPC", "SLPLAINC", "SLVENTC", "SRVERTC", "SSMETSUC", "SSMETSUR", "SSVENTC", "SSVERTC" };
        sealed class Rule
        {
            internal int Layer, Terrain;
            internal bool Project, Preserve;
            internal float Frost, Metres, Variation, Contrast;
        }
        static readonly Dictionary<string,Rule> Rules = new Dictionary<string,Rule>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Unmapped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static string SourceName(string name)
        {
            int suffix = name.IndexOf(" (",StringComparison.Ordinal);
            if (suffix >= 0) name=name.Substring(0,suffix);
            suffix=name.IndexOf("_K",StringComparison.Ordinal);
            return suffix >= 0 ? name.Substring(0,suffix) : name;
        }
        internal static string Coverage(string name) => Rules.TryGetValue(SourceName(name),out var rule)
            ? rule.Preserve ? "preserved" : rule.Terrain > 0 ? "terrain" : "hd" : "unmapped";
        static void ReadRules(int layers)
        {
            string path=Mw2Mods.Resolve("graphics/map-materials.json");
            if(path==null) return; // Older packs keep their existing 32 material mapping.
            if(!(Formats.MiniJson.Parse(File.ReadAllText(path)) is Dictionary<string,object> root) ||
                !root.TryGetValue("materials",out var value) || !(value is Dictionary<string,object> materials)) throw new IOException("Invalid map material catalog");
            foreach(var pair in materials)
            {
                if(!(pair.Value is Dictionary<string,object> data)) throw new IOException("Invalid material: "+pair.Key);
                var rule=new Rule{Layer=(int)Number(data,"layer",0,0,layers+1),Terrain=(int)Number(data,"terrain",0,0,2),
                    Variation=Number(data,"variation",0,0,1),Contrast=Number(data,"contrast",1,0,1),
                    Frost=Number(data,"frost",0,0,1),Metres=Number(data,"metres",0,0,64),Project=data.TryGetValue("project",out var project) && project is bool flag && flag,
                    Preserve=data.TryGetValue("preserve",out var preserve) && preserve is string reason && reason.Length>0};
                if(rule.Layer>layers || rule.Layer==0 && rule.Terrain==0 && !rule.Preserve)
                    throw new IOException("Unresolved map material: "+pair.Key);
                Rules.Add(pair.Key,rule);
            }
        }
        internal static void ConfigureMaterial(Material material, bool warn = false)
        {
            string name=SourceName(material.name);
            int layer=FacadeLayer(name);
            material.SetFloat("_Mw2FacadeLayer",layer);
            if(Rules.TryGetValue(name,out var rule))
            {
                material.SetFloat("_Mw2FacadeProjection",rule.Project ? 1 : 0);
                material.SetFloat("_Mw2FacadeTerrain",rule.Terrain);
                material.SetFloat("_Mw2FacadePreserve",rule.Preserve ? 1 : 0);
                material.SetFloat("_Mw2FacadeFrost",rule.Frost);
                material.SetFloat("_Mw2FacadeMetres",rule.Metres);
                material.SetFloat("_Mw2FacadeVariation",rule.Variation);
                material.SetFloat("_Mw2FacadeContrast",rule.Contrast);
            }
            else
            {
                material.SetFloat("_Mw2FacadeProjection",layer>=23 ? 1 : 0);
                material.SetFloat("_Mw2FacadeTerrain",0);
                material.SetFloat("_Mw2FacadePreserve",0);
                material.SetFloat("_Mw2FacadeFrost",0);
                material.SetFloat("_Mw2FacadeVariation",0);
                material.SetFloat("_Mw2FacadeContrast",1);
                material.SetFloat("_Mw2FacadeMetres",name.StartsWith("PLATE",StringComparison.OrdinalIgnoreCase) ? 16 : 0);
                if(warn && Rules.Count>0 && material.HasProperty("_MainTex") && Unmapped.Add(name) && !name.StartsWith("MW2",StringComparison.OrdinalIgnoreCase))
                    Debug.LogWarning("MW2 map PBR: uncatalogued source material "+name);
            }
        }
        internal static int FacadeLayer(string name)
        {
            if(Rules.TryGetValue(SourceName(name),out var rule)) return rule.Layer;
            // Structures also borrow the old armour plates. The shader gates this HD
            // metal replacement by scenery ownership, so unit paint remains unchanged.
            if (name.StartsWith("PLATE",StringComparison.OrdinalIgnoreCase))
                return Array.IndexOf(FacadeNames,"SLPLAINC")+1;
            for (int i=0;i<FacadeNames.Length;i++)
                if (string.Equals(name,FacadeNames[i],StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith(FacadeNames[i]+"_",StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith(FacadeNames[i]+" (",StringComparison.OrdinalIgnoreCase)) return i+1;
            return 0;
        }

        internal static bool Natural(string name)
        {
            string upper = name.ToUpperInvariant();
            foreach (string token in new[] { "MESA", "MTN", "MNT", "MOUNT", "ROCK", "CLIFF", "HILL", "TERRAIN" })
                if (upper.Contains(token)) return true;
            return false;
        }

        internal static void ConfigureScenery(Renderer renderer)
        {
            var block = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(block);
            bool natural = Natural(renderer.name);
            block.SetFloat("_Mw2MapStructure", natural ? 0 : 1);
            block.SetFloat("_Mw2MapNatural", natural ? 1 : 0);
            block.SetFloat("_Mw2MapBase", renderer.bounds.min.y);
            // Dropship hulls share original PLATE CELs with other scenery, but have a
            // separate cladding profile. Keep this on the renderer, never the shared material.
            string model=renderer.name.ToUpperInvariant();
            if(model.Contains("DBODY") || model.Contains("MBODY"))
            {
                block.SetFloat("_Mw2FacadeLayer",Array.IndexOf(FacadeNames,"SLMETSPC")+1);
                block.SetFloat("_Mw2FacadeProjection",1);
                block.SetFloat("_Mw2FacadeMetres",24);
                block.SetFloat("_Mw2FacadeVariation",0);
                block.SetFloat("_Mw2FacadeContrast",1);
            }
            renderer.SetPropertyBlock(block);
            foreach (var material in renderer.sharedMaterials)
                if (material != null) ConfigureMaterial(material,true);
        }

        internal static void Apply()
        {
            Shader.SetGlobalVector("_Mw2MapPbr", Vector4.zero);
            Rules.Clear();Unmapped.Clear();
            Shader.SetGlobalFloat("_Mw2MapBlendMetres", 6);
            Shader.SetGlobalFloat("_Mw2FacadeEnabled", 0);
            buildings?.Dispose(); buildings = null;
            terrain?.Dispose(); terrain = null;
            facades?.Dispose(); facades = null;
            string path = Mw2Mods.Resolve("graphics/map-pbr.json");
            if (path == null || !Mw2Graphics.Current.Lighting) return;
            Mw2PbrTextureSet b = null, t = null;
            try
            {
                if (!(Formats.MiniJson.Parse(File.ReadAllText(path)) is Dictionary<string, object> root))
                    throw new IOException("map-pbr.json must contain an object");
                if (root.TryGetValue("enabled", out var enabled) && enabled is bool flag && !flag) return;
                // Load both sets before changing globals, so a bad pack preserves remaster terrain.
                b = Mw2PbrTextureSet.Load("graphics/map-buildings", 2);
                t = Mw2PbrTextureSet.Load("graphics/map-terrain", (int)Number(root,"terrainColumns",4,4,5));
                if (Mw2Mods.Resolve("graphics/map-facades/albedo.png") != null)
                {
                    int columns=(int)Number(root,"facadeColumns",9,1,64), rows=(int)Number(root,"facadeRows",1,1,32);
                    facades = Mw2PbrTextureSet.Load("graphics/map-facades",columns,rows);
                    ReadRules(columns*rows);
                    facades.Normal.anisoLevel = 16;
                    Shader.SetGlobalTexture("_Mw2FacadeAlbedo",facades.Albedo);
                    Shader.SetGlobalTexture("_Mw2FacadeNormal",facades.Normal);
                    Shader.SetGlobalTexture("_Mw2FacadeSurface",facades.Surface);
                    Shader.SetGlobalFloat("_Mw2FacadeEnabled",1);
                }
                buildings = b; terrain = t;
                Shader.SetGlobalTexture("_Mw2MapAlbedo", b.Albedo);
                Shader.SetGlobalTexture("_Mw2MapNormal", b.Normal);
                Shader.SetGlobalTexture("_Mw2MapSurface", b.Surface);
                Shader.SetGlobalVector("_Mw2MapPbr", new Vector4(1,
                    Number(root,"buildingMetres",6,1,32), Number(root,"normalStrength",.65f,0,1),
                    Number(root,"colorBlend",.2f,0,1)));
                Shader.SetGlobalTexture("_Mw2TerrainAlbedo", t.Albedo);
                Shader.SetGlobalTexture("_Mw2TerrainNormal", t.Normal);
                Shader.SetGlobalTexture("_Mw2TerrainSurface", t.Surface);
                Shader.SetGlobalFloat("_Mw2TerrainTextureSize",t.Normal.width);
                Shader.SetGlobalFloat("_Mw2MapCliffLayer",t.Normal.depth>4 ? 4 : 1);
                Shader.SetGlobalVector("_Mw2RemasterTerrain", new Vector4(1,
                    Number(root,"terrainMetres",4,1,16), Number(root,"terrainFarMetres",22,8,80),
                    Number(root,"detailDistance",140,20,400)));
                Shader.SetGlobalVector("_Mw2TerrainStrength", new Vector4(1, .55f, 0, 0));
                Shader.SetGlobalFloat("_Mw2MapBlendMetres", Number(root,"blendMetres",6,1,30));
                Shader.SetGlobalFloat("_Mw2MapRockMetres",Number(root,"rockMetres",48,2,128));
                Shader.SetGlobalFloat("_Mw2MapIndustrialMetres",Number(root,"industrialMetres",4,1,16));
                Mw2Remaster.Biome = -1;
                Debug.Log("MW2 map PBR: loaded " + path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is Formats.MiniJson.Error)
            {
                b?.Dispose(); t?.Dispose(); facades?.Dispose(); buildings = terrain = facades = null;
                Shader.SetGlobalFloat("_Mw2FacadeEnabled",0);
                Shader.SetGlobalVector("_Mw2MapPbr",Vector4.zero);
                Rules.Clear();
                Debug.LogWarning("MW2 map PBR: " + e.Message);
            }
        }
    }
}

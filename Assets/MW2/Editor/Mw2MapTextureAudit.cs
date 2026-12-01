using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MW2.Formats;
using UnityEditor;
using UnityEngine;

namespace MW2.EditorTools
{
    public static class Mw2MapTextureAudit
    {
        static bool allModels;
        public static void RunAllModels() { allModels=true; Run(); }
        [Serializable] public sealed class Row
        {
            public string name, primaryScene, primaryModel, coverage;
            public int id, width, height, currentLayer;
            public bool alpha, animated, sprite, natural, modelCase;
            public string[] missions, models;
        }
        [Serializable] public sealed class Report { public int scenes, nodes, renderedModels; public string[] skippedScenes; public Row[] textures, modelCases; }
        sealed class Use
        {
            public PrjArchive.Entry entry;
            public HashSet<string> missions = new HashSet<string>(), models = new HashSet<string>();
            public bool animated, sprite, natural;
            public Color32[] palette;
            public string scene, model;
        }
        static int RenderCatalog(PrjArchive archive,Report report,string output)
        {
            string renders=output+(allModels ? "/all-models" : "/models");
            Directory.CreateDirectory(renders);
            var camera=new GameObject("Catalog review camera").AddComponent<Camera>();
            camera.cullingMask=1<<30;camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(.3f,.35f,.4f);camera.fieldOfView=45;
            int width=allModels?512:960,height=allModels?384:720;
            var target=new RenderTexture(width,height,24);camera.targetTexture=target;
            Shader.SetGlobalFloat("_Mw2Modern",1);Shader.SetGlobalFloat("_Mw2Infrared",0);
            Shader.SetGlobalFloat("_Mw2MechAddressReview",0);Shader.SetGlobalFloat("_Mw2Enhanced",0);
            Shader.SetGlobalVector("_Mw2ModernFade",Vector4.one);
            Shader.SetGlobalVector("_Mw2LightParams",new Vector4(.4f,80,1,1));
            Shader.SetGlobalVector("_Mw2Ambient",new Vector4(.4f,.45f,.5f,1));
            Shader.SetGlobalVector("_Mw2LightAColor",new Vector4(1,.95f,.9f,1));
            Shader.SetGlobalVector("_Mw2LightAVector",new Vector4(.4f,-.8f,.6f,0));
            Shader.SetGlobalVector("_Mw2LightBColor",Vector4.zero);
            Shader.SetGlobalVector("_Mw2ModernParams",new Vector4(1,1,.3f,.25f));
            Shader.SetGlobalVector("_Mw2ModernStructures",new Vector4(0,.8f,1,1));
            Shader.SetGlobalVector("_Mw2ModernGround",new Vector4(0,.95f,1,1));
            Shader.SetGlobalVector("_Mw2TerrainTint",new Vector4(.45f,.5f,.28f,0));
            Shader.SetGlobalVector("_Mw2FogParams",Vector4.zero);
            Shader.SetGlobalVector("_Mw2SunShadowParams",Vector4.zero);
            var banks=new Dictionary<string,Mw2TextureBank>();
            var missions=new Dictionary<string,Mission>();
            var palettes=new Dictionary<string,Color32[]>();
            var sink=new Mw2AssetSink();int rendered=0;
            var configure=typeof(Mw2Graphics).Assembly.GetType("MW2.Mw2MapPbr")
                .GetMethod("ConfigureScenery",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            var settings=Shader.GetGlobalVector("_Mw2MapPbr");
            foreach(var row in allModels ? report.modelCases : report.textures.Where(t=>t.coverage=="hd" || t.coverage=="terrain" && t.natural))
            {
                if(!missions.TryGetValue(row.primaryScene,out var mission))
                {
                    missions[row.primaryScene]=mission=Mission.Load(archive,row.primaryScene);
                    var pal=Palette.Decode(archive.Read(archive.Entries("PAL").First(e=>e.Id==mission.StartPaletteId)));
                    palettes[row.primaryScene]=pal;
                    banks[row.primaryScene]=new Mw2TextureBank(archive,mission,pal,"",sink,Palette.ToTexture(pal,"review"));
                }
                var bank=banks[row.primaryScene];var palette=palettes[row.primaryScene];
                var entry=archive.Entries("POLY").First(e=>e.Name==row.primaryModel);
                var parts=PolyModel.Decode(archive.Read(entry));
                var part=parts.FirstOrDefault(o=>o.Polygons.Any(pg=>
                {
                    int key=PolyMeshBuilder.TextureKey(pg.material);
                    return key>=0 && mission.TextureKeys.TryGetValue(key,out var frames) && frames.Contains(row.id);
                }));
                if(part==null && !row.modelCase) throw new Exception("Representative mesh missing source "+row.name);
                var lod=PolyModel.LodChain(parts);
                var chosen=row.modelCase ? (lod==null ? parts : lod[0].objects.Select(i=>parts[i]).ToList()) : new List<PolyObject>{part};
                var obj=new GameObject(row.primaryModel);obj.layer=30;
                var meshes=new List<Mesh>(); Bounds? aggregate=null;
                foreach(var selected in chosen)
                {
                    var keys=new List<int>();var mesh=PolyMeshBuilder.Build(selected,palette,null,k=>bank.Get(k)?.info,keys);
                    meshes.Add(mesh);var vertices=mesh.vertices;var uvs=mesh.uv;
                    var child=new GameObject(row.primaryModel);child.layer=30;child.transform.SetParent(obj.transform,false);
                    child.AddComponent<MeshFilter>().sharedMesh=mesh;var renderer=child.AddComponent<MeshRenderer>();
                    renderer.sharedMaterials=keys.Select(k=>k<0 ? sink.PaletteMaterial(palette,"review") : bank.Get(k)?.material).ToArray();
                    configure.Invoke(null,new object[]{renderer});
                    if(!vertices.SequenceEqual(mesh.vertices) || !uvs.SequenceEqual(mesh.uv)) throw new Exception("Geometry or UV changed: "+row.primaryModel);
                    if(aggregate==null) aggregate=renderer.bounds;else {var merged=aggregate.Value;merged.Encapsulate(renderer.bounds);aggregate=merged;}
                }
                var bounds=aggregate.Value;float radius=Mathf.Max(.1f,Mathf.Max(bounds.size.x,Mathf.Max(bounds.size.y,bounds.size.z)));
                camera.transform.position=bounds.center+new Vector3(.65f,.22f,-1).normalized*radius*1.5f;
                camera.transform.LookAt(bounds.center);camera.nearClipPlane=.01f;camera.farClipPlane=Mathf.Max(2000,radius*10);
                Color32[] first=null;
                for(int pass=0;pass<3;pass++)
                {
                    Shader.SetGlobalVector("_Mw2MapPbr",pass==1?settings:Vector4.zero);
                    camera.Render();RenderTexture.active=target;
                    var image=new Texture2D(width,height,TextureFormat.RGB24,false);
                    image.ReadPixels(new Rect(0,0,width,height),0,0);image.Apply();
                    var pixels=image.GetPixels32();
                    if(pass==0) first=pixels;
                    else if(pass==2 && !first.SequenceEqual(pixels)) throw new Exception("Mod-off restoration changed pixels: "+row.name);
                    if(pass<2) File.WriteAllBytes(renders+"/"+row.name+(pass==1?"-hd":"-legacy")+".png",image.EncodeToPNG());
                    UnityEngine.Object.DestroyImmediate(image);
                }
                UnityEngine.Object.DestroyImmediate(obj);foreach(var mesh in meshes) UnityEngine.Object.DestroyImmediate(mesh);rendered++;
                if(rendered%100==0) Debug.Log("MAP MODEL CATALOG: rendered "+rendered);
            }
            Shader.SetGlobalVector("_Mw2MapPbr",settings);RenderTexture.active=null;camera.targetTexture=null;
            UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(camera.gameObject);
            Debug.Log("MAP CATALOG RENDER CHECK: models="+rendered+" unchangedGeometry=PASS modOffRestoration=PASS");
            return rendered;
        }

        public static void Run()
        {
            string game = UnityEditor.EditorPrefs.GetString("MW2.GamePath", Mw2GameFolder.Default);
            string output = "scratchpad/map-pbr/audit";
            Directory.CreateDirectory(output + "/sources");
            using var archive = new PrjArchive(Path.Combine(game,"MW2.PRJ"));
            var polys = archive.Entries("POLY").ToDictionary(e=>e.Id);
            var cels = archive.Entries("CEL").ToDictionary(e=>e.Id);
            var decoded = new Dictionary<int,List<PolyObject>>();
            var uses = new Dictionary<int,Use>();
            var report = new Report();
            var cases=new Dictionary<string,Row>();
            var skipped=new List<string>();
            var mapType = typeof(Mw2Graphics).Assembly.GetType("MW2.Mw2MapPbr");
            var natural = mapType.GetMethod("Natural",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            var layer = mapType.GetMethod("FacadeLayer",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            if(Mw2MapPbrVerify.CheckShaders()!=0) throw new Exception("Map shaders did not compile");
            Mw2MapPbrVerify.Preview();
            Mw2MapPbrVerify.TerrainPreview();
            var coverage=mapType.GetMethod("Coverage",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            foreach(var scene in archive.Entries("BWD").Where(e=>e.Name.EndsWith("SCN1",StringComparison.OrdinalIgnoreCase)))
            {
                string prefix = scene.Name.Substring(0,scene.Name.Length-4);
                var mission=Mission.Load(archive,prefix);
                if(mission.PaletteIds==null || mission.PaletteIds.Length==0) { skipped.Add(prefix+": no palette in original SCN1 tree"); continue; }
                report.scenes++;
                var palette=Palette.Decode(archive.Read(archive.Entries("PAL").First(e=>e.Id==mission.StartPaletteId)));
                foreach(var area in mission.Areas) foreach(var node in area.nodes)
                {
                    if(!polys.TryGetValue(node.PolyId,out var poly)) continue;
                    report.nodes++;
                    if(!decoded.TryGetValue(poly.Id,out var objects)) decoded[poly.Id]=objects=PolyModel.Decode(archive.Read(poly));
                    bool rock=(bool)natural.Invoke(null,new object[]{poly.Name});
                    var sourceIds=new HashSet<int>();
                    foreach(var obj in objects) foreach(var polygon in obj.Polygons)
                    {
                        int key=PolyMeshBuilder.TextureKey(polygon.material);
                        bool sprite=polygon.material>>12==3;
                        if(sprite) key=(polygon.material>>4)&255;
                        if(key<0 || !mission.TextureKeys.TryGetValue(key,out var frames)) continue;
                        foreach(int id in frames)
                        {
                            if(!cels.TryGetValue(id,out var entry)) continue;
                            sourceIds.Add(id);
                            if(!uses.TryGetValue(id,out var use)) uses[id]=use=new Use{entry=entry,palette=palette,scene=prefix,model=poly.Name};
                            use.missions.Add(prefix);use.models.Add(poly.Name);
                            use.natural|=rock;use.sprite|=sprite;use.animated|=frames.Count>1;
                        }
                    }
                    bool triangles=objects.Any(o=>o.Polygons.Any(pg=>pg.indices.Length>=3 && pg.material>>12!=3));
                    if(triangles)
                    {
                        string key=poly.Name+":"+string.Join(",",sourceIds.OrderBy(id=>id));
                        if(!cases.ContainsKey(key)) cases[key]=new Row{name=poly.Name+"--"+prefix,primaryScene=prefix,primaryModel=poly.Name,
                            id=sourceIds.FirstOrDefault(),modelCase=true};
                    }
                }
            }
            report.modelCases=cases.Values.OrderBy(c=>c.name).ToArray();
            report.textures=uses.Values.OrderBy(u=>u.entry.Name).Select(u=>
            {
                var cel=Cel.Decode(archive.Read(u.entry));
                var texture=cel.ToTexture(u.palette,u.entry.Name,transparentIndex:-1);
                File.WriteAllBytes(output+"/sources/"+u.entry.Name+".png",texture.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(texture);
                return new Row{name=u.entry.Name,primaryScene=u.scene,primaryModel=u.model,coverage=(string)coverage.Invoke(null,new object[]{u.entry.Name}),id=u.entry.Id,width=cel.Width,height=cel.Height,alpha=cel.HasTransparency,
                    animated=u.animated,sprite=u.sprite,natural=u.natural,currentLayer=(int)layer.Invoke(null,new object[]{u.entry.Name}),
                    missions=u.missions.OrderBy(x=>x).ToArray(),models=u.models.OrderBy(x=>x).ToArray()};
            }).ToArray();
            report.skippedScenes=skipped.ToArray();
            if(report.textures.Any(t=>t.coverage=="unmapped"))
                throw new Exception("Unresolved scenery textures: "+string.Join(",",report.textures.Where(t=>t.coverage=="unmapped").Select(t=>t.name)));
            report.renderedModels=RenderCatalog(archive,report,output);
            File.WriteAllText(output+"/catalog.json",JsonUtility.ToJson(report,true));
            Debug.Log("MAP TEXTURE AUDIT: scenes="+report.scenes+" nodes="+report.nodes+" textures="+report.textures.Length+
                " unresolved="+report.textures.Count(t=>t.coverage=="unmapped")+" rendered="+report.renderedModels);
            EditorApplication.Exit(0);
        }
    }
}


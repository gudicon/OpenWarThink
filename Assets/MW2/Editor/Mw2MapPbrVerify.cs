using System.Linq;
using MW2.Formats;
using UnityEditor;
using UnityEngine;
using UnityEditor.Rendering;

namespace MW2.EditorTools
{
    public static class Mw2MapPbrVerify
    {
        // Controlled production-shader render: two facade paths and a natural-ground contact.
        internal static void Preview()
        {
            Mw2Mods.Reload();
            Mw2Graphics.Current.Lighting = true;
            typeof(Mw2Graphics).Assembly.GetType("MW2.Mw2MapPbr")
                .GetMethod("Apply",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic).Invoke(null,null);
            Shader.SetGlobalVector("_Mw2TerrainTint",new Vector4(.35f,.43f,.2f,0));
            Shader.SetGlobalFloat("_Mw2TexSamples",4);
            Shader.SetGlobalFloat("_Mw2Modern",1);
            Shader.SetGlobalVector("_Mw2LightParams",new Vector4(0,0,0,1));
            Shader.SetGlobalVector("_Mw2ModernFade",Vector4.one);
            Shader.SetGlobalFloat("_Mw2MechAddressReview",1);
            Shader.SetGlobalFloat("_Mw2Infrared",0);
            Shader.SetGlobalFloat("_Mw2Enhanced",0);
            var cameraObject = new GameObject("Map PBR controlled review");
            var camera = cameraObject.AddComponent<Camera>();
            camera.transform.position = new Vector3(0,4,-20);
            camera.orthographic = true; camera.orthographicSize = 4.5f;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.gray;
            camera.cullingMask = 1 << 30;
            var target = new RenderTexture(1200,600,24);
            camera.targetTexture = target;
            var source = new Texture2D(64,64,TextureFormat.RGBA32,false);
            source.filterMode = FilterMode.Bilinear;
            var pixels = new Color[64*64];
            for (int y=0;y<64;y++) for (int x=0;x<64;x++)
            {
                bool window = x%16 > 3 && x%16 < 13 && y%16 > 3 && y%16 < 13;
                float c = (window ? .18f : .65f) + ((x+y)%2==0 ? .1f : -.1f);
                pixels[y*64+x] = new Color(c,c,c,1);
            }
            source.SetPixels(pixels); source.Apply();
            var objects = new System.Collections.Generic.List<GameObject>();
            var materials = new System.Collections.Generic.List<Material>();
            for (int panel=0;panel<4;panel++)
            {
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad); objects.Add(quad);
                quad.layer = 30; quad.transform.position = new Vector3(-6.3f+panel*4.2f,4,0);
                quad.transform.localScale = new Vector3(4,8,1);
                var material = new Material(Shader.Find(panel==1 ? "MW2/TexturedAlphaLit" : "MW2/TexturedLit"));
                materials.Add(material); material.mainTexture = source;
                if (panel < 2) material.SetFloat("_Mw2FacadeLayer",1);
                if (panel==1)
                {
                    var filter=quad.GetComponent<MeshFilter>();
                    var flipped=Object.Instantiate(filter.sharedMesh);
                    flipped.uv=flipped.uv.Select(uv=>new Vector2(uv.x,1-uv.y)).ToArray();
                    filter.sharedMesh=flipped;
                }
                if (panel==2) material.SetFloat("_Ground",1);
                var renderer = quad.GetComponent<Renderer>(); renderer.sharedMaterial = material;
                var block = new MaterialPropertyBlock();
                block.SetFloat("_Mw2MapStructure",panel<2 ? 1 : 0);
                block.SetFloat("_Mw2MapNatural",panel==3 ? 1 : 0);
                block.SetFloat("_Mw2MapBase",0);
                renderer.SetPropertyBlock(block);
            }
            camera.Render();
            RenderTexture.active = target;
            var image = new Texture2D(1200,600,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,1200,600),0,0); image.Apply();
            System.IO.Directory.CreateDirectory("scratchpad/map-pbr");
            System.IO.File.WriteAllBytes("scratchpad/map-pbr/facades-and-natural-contact.png",image.EncodeToPNG());
            float difference=0; int samples=0;
            for (int y=80;y<520;y+=13) for(int x=80;x<290;x+=13)
            {
                Color delta=image.GetPixel(x,y)-image.GetPixel(x+280,y);
                difference += Mathf.Abs(delta.r)+Mathf.Abs(delta.g)+Mathf.Abs(delta.b); samples+=3;
            }
            float orientationDifference=difference/samples;
            Debug.Log("MAP PBR UPRIGHT UV CHECK: mean difference="+orientationDifference);
            if (orientationDifference>.03f) throw new System.Exception("Reversed-V facade no longer matches upright facade");
            // The lower natural contact must converge towards the common terrain at y=0.
            Debug.Log("MAP PBR CONTROLLED PREVIEW: saved facades-and-natural-contact.png");
            RenderTexture.active = null; camera.targetTexture = null;
            foreach (var obj in objects) Object.DestroyImmediate(obj);
            foreach (var material in materials) Object.DestroyImmediate(material);
            Object.DestroyImmediate(source); Object.DestroyImmediate(image);
            Object.DestroyImmediate(target); Object.DestroyImmediate(cameraObject);
        }

        internal static void TerrainPreview()
        {
            var obj=GameObject.CreatePrimitive(PrimitiveType.Quad);obj.layer=30;
            obj.transform.rotation=Quaternion.Euler(90,0,0);obj.transform.localScale=new Vector3(200,200,1);
            var material=new Material(Shader.Find("MW2/TexturedLit"));material.SetFloat("_Ground",1);
            material.mainTexture=Texture2D.whiteTexture;obj.GetComponent<Renderer>().sharedMaterial=material;
            var camera=new GameObject("Terrain density review").AddComponent<Camera>();
            camera.cullingMask=1<<30;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.gray;
            var target=new RenderTexture(1024,1024,24);camera.targetTexture=target;
            camera.orthographic=true;camera.orthographicSize=40;
            camera.transform.position=new Vector3(0,60,0);camera.transform.rotation=Quaternion.Euler(90,0,0);
            Shader.SetGlobalFloat("_Mw2MechAddressReview",1);
            Shader.SetGlobalVector("_Mw2FogParams",Vector4.zero);
            foreach(int biome in new[]{0,1,2,3})
            {
                Shader.SetGlobalVector("_Mw2TerrainTint",new Vector4(.5f,.5f,.5f,biome));
                camera.Render();RenderTexture.active=target;
                var image=new Texture2D(1024,1024,TextureFormat.RGB24,false);
                image.ReadPixels(new Rect(0,0,1024,1024),0,0);image.Apply();
                System.IO.File.WriteAllBytes("scratchpad/map-pbr/terrain-density-"+biome+".png",image.EncodeToPNG());
                double difference=0,sum=0,squared=0;int count=0;
                for(int y=64;y<960;y+=3) for(int x=64;x<900;x+=3)
                {
                    double a=image.GetPixel(x,y).grayscale,b=image.GetPixel(x+51,y).grayscale;
                    difference+=System.Math.Abs(a-b);sum+=a;squared+=a*a;count++;
                }
                double deviation=System.Math.Sqrt(System.Math.Max(0,squared/count-(sum/count)*(sum/count)));
                double ratio=difference/count/System.Math.Max(deviation,.0001);
                Debug.Log("MAP TERRAIN TILE LAG: biome="+biome+" relativeDifference="+ratio);
                if(deviation<.002f || ratio<.45f) throw new System.Exception("Terrain review is blank or strongly periodic");
                Object.DestroyImmediate(image);
            }
            camera.orthographic=false;camera.fieldOfView=60;camera.transform.position=new Vector3(0,30,-30);camera.transform.LookAt(Vector3.zero);
            Shader.SetGlobalVector("_Mw2TerrainTint",new Vector4(.5f,.5f,.5f,1));
            camera.Render();RenderTexture.active=target;
            var tilted=new Texture2D(1024,1024,TextureFormat.RGB24,false);
            tilted.ReadPixels(new Rect(0,0,1024,1024),0,0);tilted.Apply();
            System.IO.File.WriteAllBytes("scratchpad/map-pbr/terrain-density-oblique.png",tilted.EncodeToPNG());
            RenderTexture.active=null;camera.targetTexture=null;
            Object.DestroyImmediate(tilted);Object.DestroyImmediate(target);Object.DestroyImmediate(camera.gameObject);
            Object.DestroyImmediate(obj);Object.DestroyImmediate(material);
        }

        static void OriginalModels()
        {
            // Real archive meshes and mission material keys, without changing geometry or UVs.
            string game = UnityEditor.EditorPrefs.GetString("MW2.GamePath", Mw2GameFolder.Default);
            using var prj = new PrjArchive(System.IO.Path.Combine(game,"MW2.PRJ"));
            var mission = Mission.Load(prj,"BET3");
            var entry = prj.Entries("PAL").First(e=>e.Id==mission.StartPaletteId);
            var palette = Palette.Decode(prj.Read(entry));
            var sink = new Mw2AssetSink();
            var bank = new Mw2TextureBank(prj,mission,palette,"",sink,Palette.ToTexture(palette,"review palette"));
            var root = new GameObject("Original model review");
            var camera = new GameObject("Original model camera").AddComponent<Camera>();
            camera.cullingMask = 1<<30; camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color(.3f,.35f,.4f);
            camera.fieldOfView=45;
            var target = new RenderTexture(1280,900,24); camera.targetTexture=target;
            var mapSettings=Shader.GetGlobalVector("_Mw2MapPbr");
            var selected=new System.Collections.Generic.List<string>{"TLBMNTNG","S_1HPGHQ","S_1POWRA"};
            var covered=new System.Collections.Generic.HashSet<string>();
            string[] wanted={"DOOR3","FLOOR3","SLPLAINC"};
            foreach(var candidate in prj.Entries("POLY").Where(e=>e.Name.StartsWith("S_1")))
            {
                var parts=PolyModel.Decode(prj.Read(candidate));
                var names=parts[0].Polygons.Select(pg=>PolyMeshBuilder.TextureKey(pg.material))
                    .Where(key=>key>=0).Select(key=>bank.Get(key)?.material.name).ToArray();
                if (wanted.Any(n=>names.Contains(n)&&covered.Add(n))) selected.Add(candidate.Name);
            }
            if(covered.Count!=wanted.Length) throw new System.Exception("Original model coverage missing: "+string.Join(",",wanted.Where(n=>!covered.Contains(n))));
            foreach (string name in selected)
            {
                var modelEntry=prj.Entries("POLY").First(e=>e.Name==name);
                var model=PolyModel.Decode(prj.Read(modelEntry))[0];
                var keys=new System.Collections.Generic.List<int>();
                var mesh=PolyMeshBuilder.Build(model,palette,null,key=>bank.Get(key)?.info,keys);
                var obj=new GameObject(name); obj.layer=30; obj.transform.SetParent(root.transform);
                obj.AddComponent<MeshFilter>().sharedMesh=mesh;
                var renderer=obj.AddComponent<MeshRenderer>();
                renderer.sharedMaterials=keys.Select(key=>key<0 ? sink.PaletteMaterial(palette,"review") : bank.Get(key)?.material).ToArray();
                typeof(Mw2Graphics).Assembly.GetType("MW2.Mw2MapPbr")
                    .GetMethod("ConfigureScenery",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)
                    .Invoke(null,new object[]{renderer});
                var bounds=renderer.bounds;
                float radius=Mathf.Max(bounds.size.x,Mathf.Max(bounds.size.y,bounds.size.z));
                camera.transform.position=bounds.center+new Vector3(.65f,.22f,-1).normalized*radius*1.7f;
                camera.transform.LookAt(bounds.center);
                camera.nearClipPlane=.05f; camera.farClipPlane=Mathf.Max(2000,radius*10);
                foreach (bool enabled in new[]{false,true})
                {
                    Shader.SetGlobalVector("_Mw2MapPbr",enabled?mapSettings:Vector4.zero);
                    camera.Render(); RenderTexture.active=target;
                    var image=new Texture2D(1280,900,TextureFormat.RGB24,false);
                    image.ReadPixels(new Rect(0,0,1280,900),0,0);image.Apply();
                    System.IO.File.WriteAllBytes("scratchpad/map-pbr/"+name+(enabled?"-hd":"-original")+".png",image.EncodeToPNG());
                    Object.DestroyImmediate(image);
                }
                Debug.Log("MAP PBR ORIGINAL MODEL: "+name+" vertices="+mesh.vertexCount+" materials="+
                    string.Join(",",renderer.sharedMaterials.Where(m=>m!=null).Select(m=>m.name)));
                Object.DestroyImmediate(obj);Object.DestroyImmediate(mesh);
            }
            Shader.SetGlobalVector("_Mw2MapPbr",mapSettings);
            RenderTexture.active=null;camera.targetTexture=null;
            Object.DestroyImmediate(target);Object.DestroyImmediate(camera.gameObject);Object.DestroyImmediate(root);
        }

        internal static int CheckShaders()
        {
            int errors = 0;
            foreach (string name in new[] { "MW2/TexturedLit", "MW2/TexturedAlphaLit", "MW2/VertexColorLit", "MW2/Depth" })
            {
                var shader = Shader.Find(name);
                if (shader == null) { Debug.LogError("Map PBR shader missing: " + name); errors++; continue; }
                var material = new Material(shader);
                foreach (bool originalPbr in new[] { false, true })
                {
                    if (originalPbr) material.EnableKeyword("MW2_ORIGINAL_PBR");
                    else material.DisableKeyword("MW2_ORIGINAL_PBR");
                    for (int pass = 0; pass < material.passCount; pass++)
                        if (!material.SetPass(pass)) { Debug.LogError("Map PBR pass failed: " + name + "/" + pass); errors++; }
                    foreach (var message in ShaderUtil.GetShaderMessages(shader))
                        if (message.severity == ShaderCompilerMessageSeverity.Error)
                        { Debug.LogError(name + ": " + message.message); errors++; }
                }
                Object.DestroyImmediate(material);
            }
            Debug.Log("MAP PBR SHADER CHECK: errors=" + errors);
            return errors;
        }
        public static void Run()
        {
            int errors=CheckShaders();
            if (errors == 0) { Preview(); OriginalModels(); }
            EditorApplication.Exit(errors == 0 ? 0 : 1);
        }
    }
}

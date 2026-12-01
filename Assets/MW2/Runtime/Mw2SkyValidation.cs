using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MW2.Formats;
using MW2.Shell;
using UnityEngine;

namespace MW2
{
    /// <summary>Opt-in regression of real generated RAN0 skies, not just the city range. Never writes generated game files.</summary>
    internal sealed class Mw2SkyValidation : MonoBehaviour
    {
        string folder;
        bool sunReview;
        bool sceneryReview;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args=Environment.GetCommandLineArgs(); int at=Array.IndexOf(args,"--sky-validation");
            int sceneryAt = Array.IndexOf(args,"--scenery-validation");
            if (sceneryAt >= 0) at = sceneryAt;
            bool solar = at < 0;
            if (solar) at = Array.IndexOf(args,"--sun-validation");
            if(at<0 || at+1>=args.Length) return;
            var tool=new GameObject("RAN0 sky regression").AddComponent<Mw2SkyValidation>();
            tool.sunReview = solar;
            tool.sceneryReview = sceneryAt >= 0;
            tool.folder=Path.GetFullPath(args[at+1]); Application.runInBackground=true;
        }
        IEnumerator Start()
        {
            if (sunReview) { yield return ReviewSun(); yield break; }
            Directory.CreateDirectory(folder); var lines=new List<string>(); bool valid=true;
            Mw2Shell shell=null; float until=Time.realtimeSinceStartup+120;
            while(Time.realtimeSinceStartup<until)
            {
                shell=FindAnyObjectByType<Mw2Shell>();
                if(shell!=null && shell.Prj!=null && shell.Data!=null) break;
                yield return null;
            }
            if(shell==null || shell.Prj==null) { Debug.LogError("SKY VALIDATION: shell missing"); Application.Quit(2);yield break; }
            if(shell.FlicRunning) shell.Handler?.Invoke(0xc02b);
            shell.enabled=false;
            var camera=new GameObject("Sky review camera").AddComponent<Camera>();
            camera.CopyFrom(Camera.main); camera.enabled=false; camera.fieldOfView=80; camera.aspect=1.5f;
            camera.nearClipPlane=.1f; camera.farClipPlane=10000; camera.cullingMask=1<<29;
            camera.transform.position=new Vector3(0,3,0);
            var target=new RenderTexture(1440,960,24,RenderTextureFormat.ARGBHalf); camera.targetTexture=target;
            camera.gameObject.AddComponent<Mw2GraphicsPost>();
            int worlds=0;
            foreach(uint seed in new uint[]{1,19,31,73,101,203})
            {
                var random=new ShellRandom(); random.Srand(seed);
                var gen=new RandomMissionGenerator(shell.Data.Tables,random.Rand,shell.Data.ReadRmg);
                int result=gen.Generate(new RandomMissionParams {Number=0,Date=-1,Type=1,Difficulty=2});
                if(result!=0) { lines.Add("seed="+seed+" generator="+result);continue; }
                byte[] Loose(string name)
                {
                    if(string.Equals(name,"randwld1",StringComparison.OrdinalIgnoreCase)) name="ran0wld1";
                    if(gen.Files.TryGetValue(name,out var data)||gen.Files.TryGetValue(name+".bwd",out data))return data;
                    return null;
                }
                GameObject root=null; string palette="unknown";
                Mission.LooseBwd=Loose;
                try
                {
                    var mission=Mission.Load(shell.Prj,"RAN0");
                    palette=shell.Prj.Entries("PAL").FirstOrDefault(p=>p.Id==mission.StartPaletteId).Name??"unknown";
                    root=Mw2MissionBuilder.Build(shell.Prj,shell.GameFolder,"RAN0","maddog",1,"mdg00std");
                }
                finally { Mission.LooseBwd=null; }
                if(root==null) { valid=false; lines.Add("seed="+seed+" build failed");continue; }
                worlds++;
                foreach(var controller in root.GetComponentsInChildren<Mw2MechController>())controller.enabled=false;
                foreach(var ai in root.GetComponentsInChildren<Mw2MechAI>())ai.enabled=false;
                foreach(var cockpit in root.GetComponentsInChildren<Mw2Cockpit>())cockpit.enabled=false;
                foreach(var director in root.GetComponentsInChildren<Mw2MissionDirector>())director.enabled=false;
                if (sceneryReview)
                {
                    ReviewWorldSurfaces(root,camera,target,seed,lines);
                    root.SetActive(false); Destroy(root); yield return null;
                    continue;
                }
                var skies=root.GetComponentsInChildren<Mw2FollowCameraXZ>();
                bool hasSky=skies.Length>0 && Mw2Remaster.Enabled;
                valid&=hasSky; lines.Add("seed="+seed+" sky-present-and-remaster-enabled="+hasSky);
                bool allUnlit=skies.SelectMany(s=>s.GetComponentsInChildren<Renderer>()).SelectMany(r=>r.sharedMaterials)
                    .Where(m=>m!=null).All(m=>m.HasProperty("_Unlit") && m.GetFloat("_Unlit")>.5f);
                valid&=allUnlit; lines.Add("seed="+seed+" textured-and-flat-sky-materials-unlit="+allUnlit);
                foreach(var sky in skies)
                {
                    sky.transform.position=Vector3.zero;
                    foreach(var renderer in sky.GetComponentsInChildren<Renderer>())renderer.gameObject.layer=29;
                    sky.enabled=false;
                }
                // Layer 30 belongs to mech hit parts. Explicitly isolate skies from all world/preview renderers.
                var skyRenderers=new HashSet<Renderer>(skies.SelectMany(s=>s.GetComponentsInChildren<Renderer>()));
                foreach(var renderer in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                    renderer.forceRenderingOff=!skyRenderers.Contains(renderer);
                yield return new WaitForSecondsRealtime(2);
                var atmosphere=root.GetComponent<Mw2Atmosphere>();
                camera.transform.rotation=Quaternion.Euler(0,0,0);
                atmosphere.ApplyView(camera,false); Mw2Graphics.Tick();
                Capture(camera,target,$"horizon-{seed}-{palette}-biome-{Mw2Remaster.ActiveBiome}");
                lines.Add("seed="+seed+" palette="+palette+" mountain-biome="+Mw2Remaster.ActiveBiome);
                foreach(int yaw in new[]{0,90,150,270})
                {
                    camera.transform.rotation=Quaternion.Euler(-70,yaw,0);
                    atmosphere.ApplyView(camera,false); Mw2Graphics.Tick();
                    var setting=Shader.GetGlobalVector("_Mw2RemasterAtmosphere");
                    Shader.SetGlobalVector("_Mw2RemasterAtmosphere",new Vector4(setting.x,0,0,setting.w));
                    var before=Capture(camera,target,$"ran0-{seed}-{palette}-{yaw}");
                    var lighting=Shader.GetGlobalVector("_Mw2ModernParams");
                    Shader.SetGlobalVector("_Mw2ModernParams",new Vector4(lighting.x*4+1,lighting.y,lighting.z,lighting.w));
                    Shader.SetGlobalVector("_Mw2RemasterAtmosphere",new Vector4(setting.x,1,1,setting.w));
                    var after=Capture(camera,target,null);
                    long difference=0;
                    for(int i=0;i<before.Length;i++)difference+=Math.Abs(before[i].r-after[i].r)+Math.Abs(before[i].g-after[i].g)+Math.Abs(before[i].b-after[i].b);
                    bool same=difference==0; valid&=same;
                    lines.Add($"seed={seed} palette={palette} yaw={yaw} world-light-and-legacy-cloud-controls-do-not-repaint-sky={same} difference={difference}");
                    Shader.SetGlobalVector("_Mw2RemasterAtmosphere",setting);
                    Shader.SetGlobalVector("_Mw2ModernParams",lighting);
                }
                root.SetActive(false); Destroy(root); yield return null;
            }
            valid&=worlds>=3;
            lines.Add("generated-worlds="+worlds+" original-files-written=0");
            File.WriteAllLines(Path.Combine(folder,"validation.txt"),lines);
            Debug.Log("SKY VALIDATION: "+(valid?"PASS":"FAIL")+"; "+string.Join("; ",lines));
            camera.targetTexture=null; target.Release(); Destroy(target); Destroy(camera.gameObject);
            Application.Quit(valid?0:2);
        }
        IEnumerator ReviewSun()
        {
            Directory.CreateDirectory(folder);
            Mw2Shell shell = null;
            float until = Time.realtimeSinceStartup + 120;
            while (Time.realtimeSinceStartup < until)
            {
                shell = FindAnyObjectByType<Mw2Shell>();
                if (shell != null && shell.Prj != null && shell.Data != null) break;
                yield return null;
            }
            if (shell == null || shell.Prj == null)
            { Debug.LogError("SUN VALIDATION: shell missing"); Application.Quit(2); yield break; }
            if (shell.FlicRunning) shell.Handler?.Invoke(0xc02b);
            shell.enabled = false;
            // Exercise the installed cloud renderer even when disabled in the user's menu.
            // This diagnostic changes only the in-memory catalog and never saves preferences.
            var cloudMod = Mw2Mods.Catalog.Mods.LastOrDefault(m =>
                m.Active && File.Exists(Path.Combine(m.Folder, Mw2VolumetricClouds.ConfigPath))) ??
                Mw2Mods.Catalog.Mods.LastOrDefault(m => File.Exists(Path.Combine(m.Folder, Mw2VolumetricClouds.ConfigPath)));
            if (cloudMod != null && !cloudMod.Active)
            {
                cloudMod.Enabled = true;
                Mw2Graphics.Apply();
            }
            var root = Mw2MissionBuilder.Build(shell.Prj, shell.GameFolder, "BET3", "maddog", 1, "mdg00std");
            foreach (var c in root.GetComponentsInChildren<Mw2MechController>()) c.enabled = false;
            foreach (var ai in root.GetComponentsInChildren<Mw2MechAI>()) ai.enabled = false;
            foreach (var cockpit in root.GetComponentsInChildren<Mw2Cockpit>()) cockpit.enabled = false;
            foreach (var director in root.GetComponentsInChildren<Mw2MissionDirector>()) director.enabled = false;
            var a = root.GetComponent<Mw2Atmosphere>();
            var pilot = root.GetComponentsInChildren<Mw2Cockpit>().FirstOrDefault(c => c.IsPlayer);
            if (pilot != null) { pilot.CockpitView = true; pilot.PlaceCamera(Camera.main); }
            yield return new WaitForSecondsRealtime(3);
            Shader.SetGlobalFloat("_Mw2Infrared", 0);
            var expected = new Vector3(990.58f,1745.64f,-1463.83f).normalized;
            bool ok = Mw2Remaster.Enabled && Vector3.Dot(a.VisibleSunDirection, expected) > .99999f;
            a.ApplyView(Camera.main, false);
            var shaderDirection = (Vector3)Shader.GetGlobalVector("_Mw2LightAVector");
            ok &= Vector3.Dot(-shaderDirection, expected) > .99999f;
            ok &= Mw2GraphicsDepth.SunVector(a, out var shadowDirection) && Vector3.Dot(-shadowDirection, expected) > .99999f;
            Shader.SetGlobalFloat("_Mw2Infrared", 1);
            a.ApplyView(Camera.main, false);
            var legacy = (Vector3)Shader.GetGlobalVector("_Mw2LightAVector");
            bool infraredUnchanged = (legacy-a.LightA.Vector.normalized).sqrMagnitude < 1e-8f;
            ok &= infraredUnchanged;
            Shader.SetGlobalFloat("_Mw2Infrared", 0);
            var review = new GameObject("BET3 solar review").AddComponent<Camera>();
            review.CopyFrom(Camera.main); review.enabled = false;
            review.transform.position = Camera.main.transform.position;
            review.transform.rotation = Quaternion.LookRotation(expected);
            review.fieldOfView = 80; review.aspect = 1.5f;
            var target = new RenderTexture(1440,960,24,RenderTextureFormat.ARGBHalf);
            review.targetTexture = target;
            review.gameObject.AddComponent<Mw2GraphicsPost>();
            a.ApplyView(review, false); Mw2Graphics.Tick(); Mw2GraphicsDepth.RenderFor(review);
            var shellRenderers = root.GetComponentsInChildren<Mw2LodGroup>()
                .Where(l => l.Shell != null).SelectMany(l => l.Shell).Where(r => r != null).Distinct().ToArray();
            var shellVisibility = shellRenderers.Select(r => r.enabled).ToArray();
            var unitRenderers = root.GetComponentsInChildren<Mw2MechCombat>()
                .SelectMany(u => u.GetComponentsInChildren<Renderer>()).Distinct().ToArray();
            var unitVisibility = unitRenderers.Select(r => r.enabled).ToArray();
            foreach (var r in unitRenderers) r.enabled = false;
            foreach (var r in shellRenderers) r.enabled = false;
            int reviewLayers = review.cullingMask;
            review.cullingMask = 0; // Cloud background only: the player body must not hide the star.
            Mw2VolumetricClouds.ReviewTime = 0;
            var cloudHost = Mw2VolumetricClouds.Host;
            if (cloudHost == null)
            {
                foreach (var sky in root.GetComponentsInChildren<Mw2FollowCameraXZ>())
                    foreach (var renderer in sky.GetComponentsInChildren<Renderer>()) renderer.gameObject.layer = 29;
                review.cullingMask = 1 << 29;
            }
            if (cloudHost != null)
            {
                cloudHost.InspectorOverrides = true;
                cloudHost.Settings = new Mw2CloudSettings { respectMissionClouds=false, weather="clear", coverage=0, temporal=false };
                cloudHost.InvalidateHistory();
            }
            var clearSun = Capture(review, target, "bet3-sun-aligned");
            int brightSolarPixels = 0;
            for (int y=target.height/2-45;y<target.height/2+45;y++)
                for (int x=target.width/2-45;x<target.width/2+45;x++)
                {
                    var pixel = clearSun[y*target.width+x];
                    if (pixel.r > 230 && pixel.g > 230 && pixel.b > 230) brightSolarPixels++;
                }
            ok &= brightSolarPixels > 150;
            File.WriteAllText(Path.Combine(folder,"sun-size.txt"),"angular-size-multiplier="+Shader.GetGlobalVector("_Mw2SolarParams").x+" bright-pixels="+brightSolarPixels);

            if (cloudHost != null)
            {
                cloudHost.Settings.weather = "overcast";
                cloudHost.Settings.coverage = 1; cloudHost.Settings.weatherVariation = 0;
                cloudHost.Settings.erosion = 0; cloudHost.Settings.density = .03f;
                cloudHost.InvalidateHistory();
                var obscuredSun = Capture(review, target, "bet3-sun-overcast");
                int centre = (target.height/2)*target.width+target.width/2;
                float clearLight = clearSun[centre].r+clearSun[centre].g+clearSun[centre].b;
                float cloudyLight = obscuredSun[centre].r+obscuredSun[centre].g+obscuredSun[centre].b;
                File.WriteAllText(Path.Combine(folder,"solar-clouds.txt"), "clear="+clearLight+" overcast="+cloudyLight);
                ok &= clearLight > cloudyLight + 30;
                cloudHost.InspectorOverrides = false;
                cloudHost.InvalidateHistory();
            }
            review.cullingMask = reviewLayers;
            for (int index = 0; index < unitRenderers.Length; index++) unitRenderers[index].enabled = unitVisibility[index];
            for (int index = 0; index < shellRenderers.Length; index++) shellRenderers[index].enabled = shellVisibility[index];
            review.transform.SetPositionAndRotation(Camera.main.transform.position, Camera.main.transform.rotation);
            a.ApplyView(review, false); Mw2GraphicsDepth.RenderFor(review);
            var withEffects = Capture(review, target, "bet3-cockpit");
            var surfaceTarget = Shader.GetGlobalTexture("_Mw2ViewSurface") as RenderTexture;
            var previousTarget = RenderTexture.active;
            RenderTexture.active = surfaceTarget;
            var surfaceImage = new Texture2D(surfaceTarget.width, surfaceTarget.height, TextureFormat.RGBAFloat, false, true);
            surfaceImage.ReadPixels(new Rect(0,0,surfaceTarget.width,surfaceTarget.height),0,0); surfaceImage.Apply();
            var mask = surfaceImage.GetPixels(); Destroy(surfaceImage); RenderTexture.active = previousTarget;
            var quality = Mw2Graphics.Current;
            float contact = quality.ContactShadows, rays = quality.RaysIntensity, ssr = quality.SsrIntensity;
            quality.ContactShadows = quality.RaysIntensity = quality.SsrIntensity = 0;
            var withoutEffects = Capture(review, target, null);
            quality.ContactShadows = contact; quality.RaysIntensity = rays; quality.SsrIntensity = ssr;
            int maskedPixels = 0; long cockpitDifference = 0;
            for (int pixel=0; pixel<mask.Length; pixel++)
                if (mask[pixel].a < -.5f)
                {
                    maskedPixels++;
                    cockpitDifference += Math.Abs(withEffects[pixel].r-withoutEffects[pixel].r) +
                        Math.Abs(withEffects[pixel].g-withoutEffects[pixel].g) + Math.Abs(withEffects[pixel].b-withoutEffects[pixel].b);
                }
            // Ignore a tiny bloom spill at the frame edge; world effects may affect adjacent sky pixels.
            float maskError = maskedPixels > 0 ? cockpitDifference / (maskedPixels*3f*255) : 1;
            ok &= maskedPixels > 100 && maskError < .002f;
            File.WriteAllText(Path.Combine(folder,"cockpit-mask.txt"), "pixels="+maskedPixels+" normalized-error="+maskError);

            var skies = root.GetComponentsInChildren<Mw2FollowCameraXZ>();
            foreach (var sky in skies)
                foreach (var renderer in sky.GetComponentsInChildren<Renderer>()) renderer.gameObject.layer = 29;
            review.cullingMask = 1 << 29;
            review.transform.rotation = Quaternion.Euler(0,0,0);
            a.ApplyView(review, false);
            float geology = Shader.GetGlobalFloat("_Mw2MountainDetailEnabled");
            float panorama = Shader.GetGlobalFloat("_Mw2MountainPanoramaEnabled");
            var detailedMountains = Capture(review,target,"bet3-mountains");
            Shader.SetGlobalFloat("_Mw2MountainDetailEnabled",0);
            Shader.SetGlobalFloat("_Mw2MountainPanoramaEnabled",0);
            var originalMountains = Capture(review,target,"bet3-mountains-original");
            Shader.SetGlobalFloat("_Mw2MountainDetailEnabled",geology);
            Shader.SetGlobalFloat("_Mw2MountainPanoramaEnabled",panorama);
            long mountainDifference = 0;
            for (int pixel=0;pixel<detailedMountains.Length;pixel++)
                mountainDifference += Math.Abs(detailedMountains[pixel].r-originalMountains[pixel].r) +
                    Math.Abs(detailedMountains[pixel].g-originalMountains[pixel].g) + Math.Abs(detailedMountains[pixel].b-originalMountains[pixel].b);
            bool mountainsHidden = Shader.GetGlobalFloat("_Mw2HideMountains") > .5f;
            ok &= mountainsHidden && mountainDifference == 0;
            File.WriteAllText(Path.Combine(folder,"mountain-detail.txt"),"hidden="+mountainsHidden+" difference="+mountainDifference);
            ok &= ReviewImpactMarks();
            ok &= ReviewSceneryMapping();
            string result = "SUN VALIDATION: " + (ok ? "PASS" : "FAIL") +
                " visible=" + a.VisibleSunDirection.ToString("F6") + " shader=" + shaderDirection.ToString("F6") +
                " shadow=" + shadowDirection.ToString("F6") + " infrared-preserved=" + infraredUnchanged;
            File.WriteAllText(Path.Combine(folder,"sun-validation.txt"), result);
            Debug.Log(result);
            review.targetTexture = null; target.Release(); Destroy(target); Destroy(review.gameObject);
            Application.Quit(ok ? 0 : 2);
        }

        bool ReviewImpactMarks()
        {
            Mw2RemasterEffects.Clear();
            var panel = new GameObject("Impact regression armor");
            var mesh = new Mesh { name="Thin armor fixture" };
            mesh.vertices = new[] { new Vector3(-.2f,-.2f,0),new Vector3(.2f,-.2f,0),
                new Vector3(.2f,.2f,0),new Vector3(-.2f,.2f,0) };
            mesh.triangles = new[] {0,2,1,0,3,2}; mesh.RecalculateBounds();
            var collider = panel.AddComponent<MeshCollider>(); collider.sharedMesh = mesh;
            panel.AddComponent<MeshFilter>().sharedMesh = mesh;
            var panelRenderer = panel.AddComponent<MeshRenderer>();
            panelRenderer.sharedMaterial = new Material(Shader.Find("MW2/VertexColorLit"));
            panel.transform.SetPositionAndRotation(new Vector3(1000,30,1000),Quaternion.Euler(10,37,0));
            Physics.SyncTransforms();
            int colliderCount = FindObjectsByType<Collider>(FindObjectsSortMode.None).Length;
            var random = UnityEngine.Random.state;
            Mw2RemasterEffects.Impact(panel.transform.TransformPoint(new Vector3(.4f,0,0)),-panel.transform.forward,collider,"MLAS");
            var rejected = !FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Any(r=>r.name=="Cosmetic scorch");
            Mw2RemasterEffects.Impact(panel.transform.TransformPoint(new Vector3(.18f,0,0)),-panel.transform.forward,collider,"MLAS");
            var scorch = FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).FirstOrDefault(r=>r.name=="Cosmetic scorch");
            bool clipped = scorch != null, follows = scorch != null;
            float maxError = 0;
            if (scorch != null)
            {
                var patch = scorch.GetComponent<MeshFilter>().sharedMesh;
                foreach (var vertex in patch.vertices)
                {
                    var local = panel.transform.InverseTransformPoint(scorch.transform.TransformPoint(vertex));
                    clipped &= Mathf.Abs(local.x)<=.2002f && Mathf.Abs(local.y)<=.2002f;
                }
                for (int frame=0;frame<8;frame++)
                {
                    panel.transform.SetPositionAndRotation(new Vector3(1000+frame*3,30+frame*2,1000-frame),Quaternion.Euler(frame*4,37+frame*23,frame*3));
                    Physics.SyncTransforms(); Camera.main.Render();
                    foreach (var vertex in patch.vertices)
                    {
                        var local=panel.transform.InverseTransformPoint(scorch.transform.TransformPoint(vertex));
                        float error=Mathf.Abs(local.z+.004f); maxError=Mathf.Max(maxError,error);
                        follows &= error<.0004f && Mathf.Abs(local.x)<=.2004f && Mathf.Abs(local.y)<=.2004f;
                    }
                }
                panelRenderer.enabled=false; Camera.main.Render(); follows &= !scorch.enabled;
                panelRenderer.enabled=true;
                collider.enabled=false; Camera.main.Render(); follows &= !scorch.enabled;
            }
            bool isolated = colliderCount==FindObjectsByType<Collider>(FindObjectsSortMode.None).Length && random.Equals(UnityEngine.Random.state);
            bool ok=rejected && clipped && follows && isolated;
            File.WriteAllText(Path.Combine(folder,"impact-marks.txt"),"PASS="+ok+" sphere-only-hit-rejected="+rejected+
                " clipped-to-armor="+clipped+" follows-jump-and-turn="+follows+" max-surface-error="+maxError+" collider-and-rng-invariants="+isolated);
            Mw2RemasterEffects.Clear(); Destroy(panelRenderer.sharedMaterial); Destroy(panel); Destroy(mesh);
            return ok;
        }

        void ReviewWorldSurfaces(GameObject root, Camera camera, RenderTexture target, uint seed, List<string> lines)
        {
            var candidates = new List<(float distortion, float span, Vector3 centre, Vector3 normal, string name)>();
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.name.IndexOf("MESA",StringComparison.OrdinalIgnoreCase)<0 &&
                    filter.name.IndexOf("MTN",StringComparison.OrdinalIgnoreCase)<0) continue;
                if (filter.GetComponentInParent<Mw2MechCombat>() != null ||
                    filter.GetComponentInParent<Mw2FollowCameraXZ>() != null || filter.name == "Ground") continue;
                var mesh=filter.sharedMesh;
                if(mesh==null || !mesh.isReadable) continue;
                var vertices=mesh.vertices; var uv=mesh.uv; var triangles=mesh.triangles;
                if(uv.Length!=vertices.Length) continue;
                for(int i=0;i<triangles.Length;i+=3)
                {
                    int ia=triangles[i],ib=triangles[i+1],ic=triangles[i+2];
                    Vector3 a=filter.transform.TransformPoint(vertices[ia]);
                    Vector3 dx=filter.transform.TransformPoint(vertices[ib])-a,dy=filter.transform.TransformPoint(vertices[ic])-a;
                    Vector3 face=Vector3.Cross(dx,dy); float area2=face.sqrMagnitude;
                    float span=Mathf.Max(dx.magnitude,dy.magnitude);
                    if(area2<1 || span<60 || Mathf.Abs(face.normalized.y)>.85f) continue;
                    var tx=Vector3.Cross(dy,face)/area2; var ty=Vector3.Cross(face,dx)/area2;
                    var ux=uv[ib]-uv[ia]; var uy=uv[ic]-uv[ia];
                    var gu=tx*ux.x+ty*uy.x; var gv=tx*ux.y+ty*uy.y;
                    float aa=gu.sqrMagnitude,bb=Vector3.Dot(gu,gv),cc=gv.sqrMagnitude;
                    float metric=Mathf.Max(0,aa*cc-bb*bb)/Mathf.Max((aa+cc)*(aa+cc),1e-20f);
                    candidates.Add((metric,span,a+(dx+dy)/3,face.normalized,filter.name));
                }
            }
            foreach(var candidate in candidates.OrderBy(x=>x.distortion).Take(12))
                lines.Add($"seed={seed} mesh={candidate.name} distortion={candidate.distortion:R} span={candidate.span}");
            camera.cullingMask=~0; camera.farClipPlane=30000; camera.fieldOfView=65;
            int shot=0;
            foreach(var candidate in candidates.OrderBy(x=>x.distortion).GroupBy(x=>x.name).Select(g=>g.First()).Take(3))
            {
                var renderer=root.GetComponentsInChildren<Renderer>().First(r=>r.name==candidate.name);
                var bounds=renderer.bounds;
                var outward=Vector3.Dot(candidate.normal,candidate.centre-bounds.center)<0 ? -candidate.normal : candidate.normal;
                camera.transform.position=candidate.centre+outward*candidate.span*1.5f;
                camera.transform.LookAt(bounds.center);
                root.GetComponent<Mw2Atmosphere>().ApplyView(camera,false);
                Mw2Graphics.Tick(); Mw2GraphicsDepth.RenderFor(camera);
                Capture(camera,target,$"scenery-{seed}-{shot++}-{candidate.name}");
            }
        }

        bool ReviewSceneryMapping()
        {
            var terrain = Shader.GetGlobalVector("_Mw2RemasterTerrain");
            var fog = Shader.GetGlobalVector("_Mw2FogParams");
            var lights = Shader.GetGlobalVector("_Mw2LightParams");
            float modern = Shader.GetGlobalFloat("_Mw2Modern");
            var panel = GameObject.CreatePrimitive(PrimitiveType.Quad);
            panel.layer = 28; panel.transform.position = new Vector3(10000,1000,10000);
            panel.transform.localScale = Vector3.one * 16;
            var mesh = Instantiate(panel.GetComponent<MeshFilter>().sharedMesh);
            panel.GetComponent<MeshFilter>().sharedMesh = mesh;
            mesh.uv = Enumerable.Repeat(new Vector2(.5f,.5f),mesh.vertexCount).ToArray();
            mesh.colors = Enumerable.Repeat(Color.white,mesh.vertexCount).ToArray();
            var texture = new Texture2D(32,32,TextureFormat.RGBA32,false);
            texture.wrapMode = TextureWrapMode.Repeat;
            for(int y=0;y<32;y++) for(int x=0;x<32;x++)
                texture.SetPixel(x,y,new Color(.2f+.7f*x/31f,.2f+.7f*y/31f,.3f,1));
            texture.Apply();
            var material = new Material(Shader.Find("MW2/TexturedLit"));
            material.mainTexture = texture; material.SetFloat("_Ambient",1);
            panel.GetComponent<Renderer>().sharedMaterial = material;
            var camera = new GameObject("Collapsed scenery UV review").AddComponent<Camera>();
            camera.enabled=false; camera.orthographic=true; camera.orthographicSize=8;
            camera.cullingMask=1<<28; camera.farClipPlane=40;
            camera.transform.position=panel.transform.position-Vector3.forward*20;
            var target = new RenderTexture(256,256,24); camera.targetTexture=target;
            Shader.SetGlobalVector("_Mw2FogParams",Vector4.zero);
            Shader.SetGlobalVector("_Mw2LightParams",Vector4.zero);
            Shader.SetGlobalFloat("_Mw2Modern",0);
            Shader.SetGlobalVector("_Mw2RemasterTerrain",Vector4.zero);
            var original=Capture(camera,target,"collapsed-uv-original");
            Shader.SetGlobalVector("_Mw2RemasterTerrain",new Vector4(1,4,22,100));
            var repaired=Capture(camera,target,"collapsed-uv-repaired");
            mesh.SetUVs(4,Enumerable.Repeat(new Vector2(0x5000,0x100),mesh.vertexCount).ToList());
            var unit=Capture(camera,target,null);
            bool untouched=original.SequenceEqual(unit);
            int changes=original.Zip(repaired,(a,b)=>a.Equals(b)?0:1).Sum();
            bool valid=untouched && changes>target.width*target.height/2;
            File.WriteAllText(Path.Combine(folder,"scenery-uv.txt"),"PASS="+valid+" repaired-pixels="+changes+" unit-uv-unchanged="+untouched);
            Shader.SetGlobalVector("_Mw2RemasterTerrain",terrain);
            Shader.SetGlobalVector("_Mw2FogParams",fog);
            Shader.SetGlobalVector("_Mw2LightParams",lights);
            Shader.SetGlobalFloat("_Mw2Modern",modern);
            camera.targetTexture=null; target.Release();
            Destroy(target); Destroy(camera.gameObject); Destroy(panel); Destroy(mesh); Destroy(material); Destroy(texture);
            return valid;
        }

        Color32[] Capture(Camera camera,RenderTexture target,string name)
        {
            if (sunReview) Mw2VolumetricClouds.PrepareFor(camera);
            camera.Render(); var previous=RenderTexture.active; RenderTexture.active=target;
            var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,target.width,target.height),0,0); image.Apply();
            if(name!=null) File.WriteAllBytes(Path.Combine(folder,name+".png"),image.EncodeToPNG());
            var pixels=image.GetPixels32(); Destroy(image); RenderTexture.active=previous; return pixels;
        }
    }
}

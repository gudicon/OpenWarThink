using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using MW2.Shell;

namespace MW2
{
    /// <summary>Opt-in production-path cloud review. Never runs or saves settings in ordinary play.</summary>
    internal sealed class Mw2CloudValidation : MonoBehaviour
    {
        string folder;
        Camera reviewCamera;
        RenderTexture target;
        readonly List<string> results=new List<string>();
        bool valid=true;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args=Environment.GetCommandLineArgs();
            if(Array.IndexOf(args,"--cloud-screen-review")>=0)
            {
                // An invisible test window has no focus. This flag affects automation only, never normal gameplay.
                Application.runInBackground=true;
                new GameObject("Cloud screen review startup").AddComponent<ScreenStarter>();
            }
            int at=Array.IndexOf(args,"--cloud-validation");
            if(at<0 || at+1>=args.Length) return;
            var c=new GameObject("Cloud validation").AddComponent<Mw2CloudValidation>();
            c.folder=Path.GetFullPath(args[at+1]);
        }
        sealed class ScreenStarter : MonoBehaviour
        {
            IEnumerator Start()
            {
                float until=Time.realtimeSinceStartup+120;
                while(Time.realtimeSinceStartup<until && !Mw2EffectsRange.Running)
                {
                    var shell=FindAnyObjectByType<Mw2Shell>();
                    if(shell!=null && shell.Prj!=null)
                    { if(shell.FlicRunning) shell.Handler?.Invoke(0xc02b); Mw2EffectsRange.Open(shell); }
                    yield return null;
                }
                Destroy(gameObject);
            }
        }
        IEnumerator Start()
        {
            Directory.CreateDirectory(folder);
            float until=Time.realtimeSinceStartup+120;
            while(Mw2MechCombat.All.Count<3 && Time.realtimeSinceStartup<until)
            {
                var shell=FindAnyObjectByType<Shell.Mw2Shell>();
                if(shell!=null && shell.Prj!=null && !Mw2EffectsRange.Running)
                { if(shell.FlicRunning) shell.Handler?.Invoke(0xc02b); Mw2EffectsRange.Open(shell); }
                yield return null;
            }
            yield return new WaitForSecondsRealtime(12);
            var atmosphere=Mw2Atmosphere.Instance;
            var owner=Mw2Mods.Catalog.Mods.LastOrDefault(m=>m.Active && File.Exists(Path.Combine(m.Folder,Mw2VolumetricClouds.ConfigPath)));
            if(atmosphere==null || owner==null || !Mw2VolumetricClouds.Enabled)
            { Debug.LogError("CLOUD VALIDATION: mod/range missing"); Application.Quit(2); yield break; }
            Mw2Input.UseMouse=false;
            var cockpit=FindObjectsByType<Mw2Cockpit>(FindObjectsSortMode.None).FirstOrDefault(x=>x.IsPlayer);
            if(cockpit!=null) cockpit.CockpitView=false;
            yield return new WaitForSecondsRealtime(1.2f);
            foreach(var c in FindObjectsByType<Mw2MechController>(FindObjectsSortMode.None)) c.enabled=false;
            foreach(var animator in FindObjectsByType<Mw2MechAnimator>(FindObjectsSortMode.None)) animator.enabled=false;
            foreach(var t in FindObjectsByType<Mw2TorsoTwist>(FindObjectsSortMode.None)) t.enabled=false;
            var unit=Mw2MechCombat.All.First(x=>x.name.IndexOf("panther",StringComparison.OrdinalIgnoreCase)>=0);
            Bounds b=unit.GetComponentsInChildren<Renderer>().First().bounds;
            foreach(var r in unit.GetComponentsInChildren<Renderer>()) b.Encapsulate(r.bounds);
            var health=Mw2MechCombat.All.ToDictionary(u=>u,u=>u.Front.Sum()+u.Rear.Sum()+u.Internal.Sum());
            int colliders=FindObjectsByType<Collider>(FindObjectsSortMode.None).Length;
            int renderers=unit.GetComponentsInChildren<Renderer>(true).Length;
            var rng=UnityEngine.Random.state;
            int generations=Mw2CloudNoise.Generations;
            var synthetic=Formats.MiniJson.Parse("{\"coverage\":0.4,\"missions\":{\"A\":{\"weather\":\"storm\",\"altitudeMetres\":2300},\"B\":{\"weather\":\"clear\",\"altitudeMetres\":700}}}") as Dictionary<string,object>;
            var missionA=Mw2CloudSettings.Read(synthetic,"A"); var missionB=Mw2CloudSettings.Read(synthetic,"B");
            Record("mission-overrides-independent",missionA.weather=="storm" && missionB.weather=="clear" && missionA.altitudeMetres==2300 && missionB.altitudeMetres==700 && missionB.coverage==.4f);
            float perlin=Mw2CloudNoise.Perlin(.37f,1.73f,2.19f,4);
            Record("gradient-perlin-periodic-and-zero-at-lattice",Mathf.Abs(perlin-Mw2CloudNoise.Perlin(4.37f,1.73f,2.19f,4))<.00001f && Mw2CloudNoise.Perlin(1,2,3,4)==0);
            reviewCamera=new GameObject("Cloud production review").AddComponent<Camera>();
            reviewCamera.CopyFrom(Camera.main); reviewCamera.enabled=false; reviewCamera.fieldOfView=62; reviewCamera.aspect=1.5f;
            reviewCamera.transform.position=b.center+unit.transform.forward*26+Vector3.up*2;
            reviewCamera.transform.LookAt(b.center+Vector3.up*8);
            target=new RenderTexture(1440,960,24,RenderTextureFormat.ARGBHalf);
            reviewCamera.targetTexture=target;
            reviewCamera.gameObject.AddComponent<Mw2GraphicsPost>();
            Mw2VolumetricClouds.ReviewTime=80;
            owner.Enabled=false; Mw2Graphics.Apply();
            var before=Capture("01-original-clouds");
            owner.Enabled=true; Mw2Graphics.Apply();
            var after=Capture("02-volumetric-clouds");
            Record("visible-sky-change",Error(before,after)>.01f,"error="+Error(before,after));
            Record("cloud-background-command-attached",reviewCamera.GetCommandBuffers(CameraEvent.BeforeForwardOpaque).Length==1);
            Record("active-cloud-layer-suppressed",Shader.GetGlobalFloat("_Mw2VolumeClouds")>.5f);
            // A background cloud draw must never pollute the replacement depth used for AO/contact shadows.
            var depth=Shader.GetGlobalTexture("_Mw2ViewDepth") as RenderTexture;
            if(depth!=null)
            {
                var previous=RenderTexture.active; RenderTexture.active=depth;
                var sample=new Texture2D(1,1,TextureFormat.RFloat,false,true);
                sample.ReadPixels(new Rect(depth.width/2,depth.height*.85f,1,1),0,0); sample.Apply();
                Record("sky-depth-remains-empty",sample.GetPixel(0,0).r>.999f,"depth="+sample.GetPixel(0,0).r);
                Destroy(sample); RenderTexture.active=previous;
            }
            var probe=Shader.GetGlobalTexture("_Mw2EnvCube") as RenderTexture;
            if(probe!=null)
            {
                var previous=RenderTexture.active;
                foreach(var face in new[]{CubemapFace.PositiveY,CubemapFace.PositiveZ})
                {
                    Graphics.SetRenderTarget(probe,0,face);
                    var image=new Texture2D(probe.width,probe.height,TextureFormat.RGB24,false);
                    image.ReadPixels(new Rect(0,0,probe.width,probe.height),0,0); image.Apply();
                    File.WriteAllBytes(Path.Combine(folder,"probe-"+face+".png"),image.EncodeToPNG()); Destroy(image);
                }
                RenderTexture.active=previous;
            }
            int cloudCopies=FindObjectsByType<Mw2FollowCameraXZ>(FindObjectsSortMode.None)
                .SelectMany(s=>s.GetComponentsInChildren<Renderer>()).SelectMany(r=>r.sharedMaterials)
                .Count(m=>m!=null && m.HasProperty("_Mw2CloudLayer") && m.GetFloat("_Mw2CloudLayer")>.5f);
            Record("original-cloud-materials-marked",cloudCopies>0,"slots="+cloudCopies+" source="+atmosphere.CloudMaterial.name);
            Record("unit-glass-not-marked",!unit.GetComponentsInChildren<Renderer>().SelectMany(r=>r.sharedMaterials)
                .Any(m=>m!=null && m.HasProperty("_Mw2CloudLayer") && m.GetFloat("_Mw2CloudLayer")>.5f));
            Mw2VolumetricClouds.ReviewTime=140; var wind=Capture("03-cloud-wind-later");
            Record("visible-cloud-density-moves-with-wind",Error(after,wind)>.0005f,"error="+Error(after,wind));
            Mw2VolumetricClouds.ReviewTime=80;
            var rotation=reviewCamera.transform.rotation;
            reviewCamera.transform.rotation=rotation*Quaternion.Euler(-38,0,0); Capture("04-clouds-overhead");
            reviewCamera.transform.rotation=rotation*Quaternion.Euler(0,85,0); Capture("05-clouds-other-direction");
            reviewCamera.transform.rotation=rotation;
            var host=Mw2VolumetricClouds.Host;
            string originalSettings=JsonUtility.ToJson(host.Settings);
            host.InspectorOverrides=true;
            host.Settings.temporal=false;
            var reference=Capture("11-no-temporal-reference");
            host.Settings.temporal=true; host.InvalidateHistory();
            var resolved=Capture("12-temporal-converged");
            Record("temporal-stays-near-current-density",Error(reference,resolved)<.035f,"error="+Error(reference,resolved));
            Vector3 originalPosition=reviewCamera.transform.position;
            reviewCamera.transform.position+=reviewCamera.transform.right*4;
            var motion=Capture("temporal-motion",1);
            host.Settings.temporal=false; var motionReference=Capture("temporal-motion-reference",1);
            Record("temporal-motion-does-not-leave-trails",Error(motion,motionReference)<.035f,"error="+Error(motion,motionReference));
            host.Settings.temporal=true; reviewCamera.transform.position=originalPosition;
            int resets=Mw2VolumetricClouds.HistoryResets;
            reviewCamera.transform.rotation=rotation*Quaternion.Euler(-20,45,0); Capture("13-camera-cut");
            Record("temporal-camera-cut-rejected",Mw2VolumetricClouds.HistoryResets>resets);
            reviewCamera.transform.rotation=rotation;
            foreach(string weather in new[]{"clear","broken","overcast","storm"})
            { host.Settings.weather=weather; host.InvalidateHistory(); Capture("weather-"+weather); }
            host.Settings.weather="overcast"; host.Settings.coverage=.8f; host.InvalidateHistory();
            host.Settings.shadows=false; var noShadow=Capture("14-cloud-shadows-off");
            host.Settings.shadows=true; var shadowed=Capture("15-cloud-shadows-on");
            Record("cloud-shadows-affect-surfaces",Error(noShadow,shadowed)>.00005f,"error="+Error(noShadow,shadowed));
            host.Settings.weather="broken"; host.Settings.coverage=.43f; host.InvalidateHistory(); Capture("16-broken-cloud-shadow-field");
            var map=Shader.GetGlobalTexture("_Mw2CloudShadowMap") as RenderTexture;
            if(map!=null)
            {
                var previous=RenderTexture.active; RenderTexture.active=map;
                var image=new Texture2D(map.width,map.height,TextureFormat.RGB24,false);
                var readback=AsyncGPUReadback.Request(map,0,TextureFormat.RFloat); readback.WaitForCompletion();
                var values=readback.GetData<float>(); var pixels=new Color[values.Length]; float min=1,max=0;
                for(int i=0;i<values.Length;i++) { float v=values[i]; min=Mathf.Min(min,v); max=Mathf.Max(max,v); pixels[i]=new Color(v,v,v,1); }
                image.SetPixels(pixels); image.Apply();
                File.WriteAllBytes(Path.Combine(folder,"cloud-shadow-transmittance.png"),image.EncodeToPNG());
                Record("cloud-shadow-map-has-structure",!readback.hasError && max-min>.02f,"range="+min+".."+max);
                Destroy(image); RenderTexture.active=previous;
            }
            host.Settings=JsonUtility.FromJson<Mw2CloudSettings>(originalSettings); host.InspectorOverrides=false; host.InvalidateHistory();
            host.InspectorOverrides=true;
            host.Settings.windMetresPerSecond=0; host.Settings.temporal=false; host.InvalidateHistory();
            Mw2VolumetricClouds.ReviewTime=80; var shapeA=Capture("evolution-still-wind-a");
            Mw2VolumetricClouds.ReviewTime=90; var shapeB=Capture("evolution-still-wind-b");
            Record("shape-evolves-without-advection",Error(shapeA,shapeB)>.00001f,"error="+Error(shapeA,shapeB));
            Mw2VolumetricClouds.ReviewTime=80;
            host.Settings=JsonUtility.FromJson<Mw2CloudSettings>(originalSettings); host.InvalidateHistory();
            var originalLight=atmosphere.LightA; var directed=originalLight;
            directed.IsDirection=true;
            var toward=reviewCamera.transform.forward; toward.y=.35f;
            directed.Vector=-toward.normalized; atmosphere.LightA=directed;
            var facingSun=Capture("light-facing-sun");
            int sunResets=Mw2VolumetricClouds.HistoryResets;
            toward=-reviewCamera.transform.forward; toward.y=.35f;
            directed.Vector=-toward.normalized; atmosphere.LightA=directed;
            var awaySun=Capture("light-sun-behind-camera");
            Record("sun-position-changes-scattering",Error(facingSun,awaySun)>.001f,"error="+Error(facingSun,awaySun));
            Record("sun-change-rejects-temporal-history",Mw2VolumetricClouds.HistoryResets>sunResets);
            atmosphere.LightA=originalLight;
            host.Settings.cloudTint=new Color(1,.8f,.65f,1);
            host.Settings.atmosphereTint=new Color(1,.65f,.4f,1);
            host.Settings.sunlightTint=new Color(1,.8f,.6f,1); host.InvalidateHistory(); Capture("planet-independent-tints");
            host.Settings=JsonUtility.FromJson<Mw2CloudSettings>(originalSettings); host.InspectorOverrides=false; host.InvalidateHistory();
            owner.Enabled=false; Mw2Graphics.Apply(); var restored=Capture("06-original-restored");
            Record("mod-off-pixels-restored",Error(before,restored)<.001f,"error="+Error(before,restored));
            Record("mod-off-command-removed",reviewCamera.GetCommandBuffers(CameraEvent.BeforeForwardOpaque).Length==0);
            owner.Enabled=true; Mw2Graphics.Apply();
            var savedA=atmosphere.LightA; var savedSky=atmosphere.SkyColor; var savedFog=atmosphere.FogColor;
            var a=savedA; a.Color=new Color32(10,14,22,255); atmosphere.LightA=a;
            atmosphere.SkyColor=new Color32(7,12,23,255); atmosphere.FogColor=new Color32(9,13,20,255);
            Capture("07-controlled-night");
            atmosphere.LightA=savedA; atmosphere.SkyColor=savedSky; atmosphere.FogColor=savedFog;
            // Standalone cloud mod must work with EVERY other graphics mod disabled, including Modern Light.
            var graphics=Mw2Mods.Catalog.Mods.Where(m=>m.Active && m!=owner &&
                (Directory.Exists(Path.Combine(m.Folder,"graphics")))).ToArray();
            foreach(var m in graphics) m.Enabled=false;
            Mw2Graphics.Apply(); Capture("08-cloud-mod-alone");
            Record("independent-of-remaster-and-modern-light",!Mw2Graphics.Current.Lighting && !Mw2Remaster.Enabled && Shader.GetGlobalFloat("_Mw2VolumeClouds")>.5f);
            foreach(var m in graphics) m.Enabled=true;
            Mw2Graphics.Apply();
            var palette=Mw2PaletteFade.Instance;
            if(palette!=null)
            {
                palette.SetInfrared(true); yield return new WaitForSecondsRealtime(1.5f);
                var ir=Capture("09-infrared-cloud-mod-on");
                owner.Enabled=false; Mw2Graphics.Apply(); var irOff=Capture("10-infrared-cloud-mod-off");
                Record("infrared-original-cloud-path",Error(ir,irOff)<.001f && Shader.GetGlobalFloat("_Mw2VolumeClouds")<.5f,"error="+Error(ir,irOff));
                palette.SetInfrared(false); owner.Enabled=true; Mw2Graphics.Apply();
                yield return new WaitForSecondsRealtime(1.5f); // palette transition must finish before the quality matrix
            }
            Record("health-unchanged",health.All(x=>x.Value==x.Key.Front.Sum()+x.Key.Rear.Sum()+x.Key.Internal.Sum()));
            Record("colliders-unchanged",colliders==FindObjectsByType<Collider>(FindObjectsSortMode.None).Length);
            Record("unit-renderer-count-unchanged",renderers==unit.GetComponentsInChildren<Renderer>(true).Length);
            Record("game-rng-unchanged",rng.Equals(UnityEngine.Random.state));
            Record("noise-generated-once-and-reused",generations==Mw2CloudNoise.Generations && generations==1,"generations="+Mw2CloudNoise.Generations);
            host.InspectorOverrides=true;
            foreach(string tier in new[]{"low","medium","high","ultra"})
            {
                string preset=Path.Combine(owner.Folder,"presets",tier+".json");
                if(!File.Exists(preset)) { Record("quality-"+tier+"-present",false); continue; }
                host.Settings=Mw2CloudSettings.Read(Formats.MiniJson.Parse(File.ReadAllText(preset)) as Dictionary<string,object>,atmosphere.MissionId);
                host.InvalidateHistory(); Capture("quality-"+tier);
                var size=host.HistorySize(reviewCamera);
                Record("quality-"+tier+"-resolution",size.x==Mathf.RoundToInt(target.width*host.Settings.resolutionScale) && size.y==Mathf.RoundToInt(target.height*host.Settings.resolutionScale),"size="+size);
            }
            host.InspectorOverrides=false; Mw2Graphics.Apply();
            File.WriteAllLines(Path.Combine(folder,"validation.txt"),results);
            Debug.Log("CLOUD VALIDATION: "+(valid?"PASS":"FAIL")+"; "+string.Join("; ",results));
            reviewCamera.targetTexture=null; target.Release(); Destroy(target); Destroy(reviewCamera.gameObject);
            Application.Quit(valid?0:2);
        }
        void Record(string label,bool pass,string detail="") { results.Add(label+"="+pass+" "+detail); valid&=pass; }
        Color32[] Capture(string name,int warmFrames=8)
        {
            var a=Mw2Atmosphere.Instance; a.ApplyView(reviewCamera,false); Mw2Graphics.Tick();
            foreach(var sky in FindObjectsByType<Mw2FollowCameraXZ>(FindObjectsSortMode.None))
                sky.transform.position=new Vector3(reviewCamera.transform.position.x,sky.transform.position.y,reviewCamera.transform.position.z);
            Mw2GraphicsDepth.PrepareReview(reviewCamera); Mw2VolumetricClouds.PrepareFor(reviewCamera);
            // Warm history through actual renders; no fake frame counters or history texture copies.
            int warm=Mw2VolumetricClouds.Enabled?warmFrames:1;
            var timer=System.Diagnostics.Stopwatch.StartNew();
            for(int i=0;i<warm;i++) { Mw2VolumetricClouds.PrepareFor(reviewCamera); reviewCamera.Render(); }
            var previous=RenderTexture.active; RenderTexture.active=target;
            var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,target.width,target.height),0,0); image.Apply();
            timer.Stop(); results.Add(name+" synchronizedRenderMsPerView="+(timer.Elapsed.TotalMilliseconds/warm).ToString("F3",System.Globalization.CultureInfo.InvariantCulture));
            File.WriteAllBytes(Path.Combine(folder,name+".png"),image.EncodeToPNG());
            var pixels=image.GetPixels32(); Destroy(image); RenderTexture.active=previous;
            return pixels;
        }
        static float Error(Color32[] a,Color32[] b)
        {
            long total=0;
            for(int i=0;i<a.Length;i++) total+=Math.Abs(a[i].r-b[i].r)+Math.Abs(a[i].g-b[i].g)+Math.Abs(a[i].b-b[i].b);
            return total/(a.Length*3f*255);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace MW2
{
    /// <summary>Standalone optional sky mod. A low-resolution world-space density integral, before original backdrops.
    /// No world depth, physics, weather or gameplay state is changed. No third-party asset code is used.</summary>
    public sealed class Mw2VolumetricClouds : MonoBehaviour
    {
        internal const string ConfigPath = "graphics/clouds.json";
        internal static Mw2VolumetricClouds Host;
        internal static bool Enabled { get; private set; }
        internal static float ReviewTime = -1; // CLI-only deterministic captures
        readonly Dictionary<Camera, CommandBuffer> buffers = new Dictionary<Camera, CommandBuffer>();
        readonly HashSet<Camera> registered = new HashSet<Camera>();
        readonly List<Camera> dead = new List<Camera>();
        Material material;
        Mesh quad;
        Mw2CloudNoise noise;
        [Tooltip("Runtime Inspector overrides; configuration files are used when disabled.")]
        public bool InspectorOverrides;
        [Tooltip("GPU timing overlay for the cloud passes (--cloud-timing adds its own).")]
        public bool ShowTiming;
        public Mw2CloudSettings Settings = new Mw2CloudSettings();
        Dictionary<string, object> configuration;
        string selectedMission;
        readonly Dictionary<Camera, History> histories = new Dictionary<Camera, History>();
        RenderTexture shadowMap;
        Vector2 shadowCenter;
        Vector3 shadowSun;
        float shadowTime = -1000;
        bool shadowReady;
        internal static int HistoryResets { get; private set; }
        sealed class History
        {
            internal RenderTexture Read, Write;
            internal bool Valid, Pending, PendingShadow;
            internal Vector3 Position, NextPosition, Sun, NextSun;
            internal Quaternion Rotation, NextRotation;
            internal Matrix4x4 VP, NextVP;
            internal Vector2 Wind, NextWind;
            internal Color Lighting, NextLighting;
            internal float Fov, NextFov, Time, NextTime, Fade, NextFade;
            internal int Frames;
            internal void Dispose() { if(Read!=null){Read.Release();Destroy(Read);} if(Write!=null){Write.Release();Destroy(Write);} }
        }
        void OnValidate() { Settings?.Clamp(); if(!InspectorOverrides) selectedMission=null; InvalidateHistory(); }
        internal void InvalidateHistory() { foreach(var h in histories.Values) h.Valid=false; shadowReady=false; HistoryResets++; }
        internal Vector2Int HistorySize(Camera c)=>histories.TryGetValue(c,out var h)?new Vector2Int(h.Read.width,h.Read.height):Vector2Int.zero;
        void SelectMission()
        {
            string id=Mw2Atmosphere.Instance!=null?Mw2Atmosphere.Instance.MissionId:"";
            if(InspectorOverrides) return; // Inspector changes are clamped by OnValidate, not reflected every frame.
            if(selectedMission==id) return;
            Settings=Mw2CloudSettings.Read(configuration,id);
            selectedMission=id; InvalidateHistory();
        }
        static readonly int LowId = Shader.PropertyToID("_Mw2CloudLow");
        static readonly Vector3[] CubeDirections = { Vector3.right,Vector3.left,Vector3.up,Vector3.down,Vector3.forward,Vector3.back };
        static readonly Vector3[] CubeUps = { Vector3.up,Vector3.up,Vector3.back,Vector3.forward,Vector3.up,Vector3.up };

        static bool Flag(Dictionary<string, object> d, string key, bool fallback) =>
            d.TryGetValue(key, out var v) && v is bool b ? b : fallback;

        internal static void Apply()
        {
            Enabled = false;
            Shader.SetGlobalFloat("_Mw2VolumeClouds", 0);
            if (Host != null) Host.DropBuffers();
            string path = Mw2Mods.Resolve(ConfigPath);
            if (path == null) return;
            try
            {
                var d = Formats.MiniJson.Parse(File.ReadAllText(path)) as Dictionary<string, object>;
                if (d == null) throw new IOException("graphics/clouds.json must contain an object");
                if (!Flag(d, "enabled", true)) return;
                var shader = Shader.Find("MW2/VolumetricClouds");
                if (shader == null || !shader.isSupported || !SystemInfo.supports3DTextures)
                    throw new IOException("volumetric clouds are unsupported on this graphics device; original sky retained");
                if (Host == null)
                {
                    var go = new GameObject("MW2 optional volumetric clouds") { hideFlags = HideFlags.DontSave };
                    DontDestroyOnLoad(go);
                    Host = go.AddComponent<Mw2VolumetricClouds>();
                }
                var h = Host;
                h.configuration=d; h.selectedMission=null; h.SelectMission();
                if (h.material == null) h.material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                if (h.noise == null) h.noise = new Mw2CloudNoise();
                h.material.SetTexture("_CloudNoise", h.noise.Shape);
                h.material.SetTexture("_CloudDetail", h.noise.Detail);
                h.material.SetTexture("_CloudCurl", h.noise.Curl);
                h.material.SetTexture("_CloudWeather", h.noise.Weather);
                if (h.quad == null)
                {
                    h.quad = new Mesh { name = "Cloud fullscreen quad", hideFlags = HideFlags.HideAndDontSave };
                    h.quad.vertices = new[] { new Vector3(-1,-1,0),new Vector3(1,-1,0),new Vector3(1,1,0),new Vector3(-1,1,0) };
                    h.quad.triangles = new[] {0,1,2,0,2,3};
                }
                Enabled = true;
                Debug.Log("MW2 clouds: standalone volumetric sky loaded from " + path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is Formats.MiniJson.Error)
            { Debug.LogWarning("MW2 clouds: " + e.Message); }
        }

        void OnEnable() { Camera.onPreCull += BeforeCamera; Camera.onPostRender += AfterCamera; }
        void OnDisable() { Camera.onPreCull -= BeforeCamera; Camera.onPostRender -= AfterCamera; DropBuffers(); Shader.SetGlobalFloat("_Mw2VolumeClouds", 0); Shader.SetGlobalVector("_Mw2CloudShadowParams",Vector4.zero); }
        void OnDestroy()
        {
            if (material != null) Destroy(material);
            if (quad != null) Destroy(quad);
            noise?.Dispose();
            if(shadowMap!=null) { shadowMap.Release(); Destroy(shadowMap); }
            if (Host == this) Host = null;
        }
        void Update()
        {
            bool has = TryGetComponent<Mw2CloudTiming>(out var timing);
            if (ShowTiming && !has) gameObject.AddComponent<Mw2CloudTiming>();
            else if (!ShowTiming && has) Destroy(timing);
        }
        void BeforeCamera(Camera c)
        {
            if (c == Camera.main || registered.Contains(c)) Prepare(c);
        }

        internal static void PrepareFor(Camera camera)
        {
            if (Host == null || camera == null) return;
            Host.registered.Add(camera);
            Host.Prepare(camera);
        }

        /// <summary>Explicit face cameras keep cloud rays and scene geometry in the same projection.
        /// RenderToCubemap does not expose each internal face pose to our CPU-recorded cloud commands.</summary>
        internal static bool RenderProbe(Camera camera, RenderTexture cube, int mask)
        {
            if (!Enabled || Host == null || Shader.GetGlobalFloat("_Mw2VolumeClouds") < .5f) return false;
            var originalTarget=camera.targetTexture;
            var rotation=camera.transform.rotation;
            var projection=camera.projectionMatrix;
            var oldFov=camera.fieldOfView; var oldAspect=camera.aspect;
            var face=RenderTexture.GetTemporary(cube.width,cube.height,24,RenderTextureFormat.ARGBHalf);
            try
            {
                camera.fieldOfView=90; camera.aspect=1; camera.ResetProjectionMatrix(); camera.targetTexture=face;
                for(int i=0;i<6;i++)
                {
                    if((mask & (1<<i))==0) continue;
                    camera.transform.rotation=Quaternion.LookRotation(CubeDirections[i],CubeUps[i]);
                    PrepareFor(camera); camera.Render();
                    Graphics.CopyTexture(face,0,0,cube,i,0);
                }
            }
            finally
            {
                camera.targetTexture=originalTarget; camera.transform.rotation=rotation;
                camera.fieldOfView=oldFov; camera.aspect=oldAspect; camera.projectionMatrix=projection;
                RenderTexture.ReleaseTemporary(face);
            }
            return true;
        }

        void Prepare(Camera c)
        {
            SelectMission(); var settings=Settings;
            var a = Mw2Atmosphere.Instance;
            bool on = Enabled && settings.enabled && a != null && a.isActiveAndEnabled && Shader.GetGlobalFloat("_Mw2Infrared") < .5f;
            if (on && settings.respectMissionClouds)
                on = a.CloudMaterial != null && a.CloudMaterial.name.IndexOf("CLOU", StringComparison.OrdinalIgnoreCase) >= 0;
            Shader.SetGlobalFloat("_Mw2VolumeClouds", on ? 1 : 0);
            if (!on) { Shader.SetGlobalVector("_Mw2CloudShadowParams",Vector4.zero); Remove(c); return; }
            dead.Clear();
            foreach (var pair in buffers) if (pair.Key == null) { pair.Value.Release(); dead.Add(pair.Key); }
            foreach (var key in dead) { buffers.Remove(key); registered.Remove(key); if(histories.TryGetValue(key,out var old)) { old.Dispose(); histories.Remove(key); } }
            if (!buffers.TryGetValue(c, out var cmd))
            {
                cmd = new CommandBuffer { name = "Optional volumetric cloud background" };
                buffers.Add(c, cmd);
                c.AddCommandBuffer(CameraEvent.BeforeForwardOpaque, cmd);
            }
            cmd.Clear();
            cmd.BeginSample(Mw2CloudTiming.Total);
            Color sky = a.SkyColor;
            float grey = sky.r*.2126f + sky.g*.7152f + sky.b*.0722f;
            sky = Color.Lerp(sky, new Color(grey,grey,grey,1), settings.skyDesaturation)*settings.atmosphereTint;
            var light = (Color)a.LightA.Color*settings.sunlightTint;
            if(!a.LightsSet) light=new Color(.8f,.8f,.8f,1)*settings.sunlightTint;
            float strength = a.LightsSet ? Mathf.Max(light.r,Mathf.Max(light.g,light.b)) : .8f;
            var solarLight = a.RenderingLightA;
            Vector3 sun = solarLight.IsDirection ? -solarLight.Vector.normalized :
                (solarLight.Vector*Formats.PolyModel.UnitsToMeters-c.transform.position).normalized;
            if (sun.sqrMagnitude < .1f) sun = new Vector3(.5f,.7f,.3f).normalized;
            float fade = Mw2PaletteFade.Instance != null ? Mw2PaletteFade.Instance.FadeLevel : 1;
            float time = ReviewTime >= 0 ? ReviewTime : Time.time;
            float angle=settings.windDirectionDegrees*Mathf.Deg2Rad;
            Vector2 wind=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*time*settings.windMetresPerSecond;
            cmd.SetGlobalVector("_CloudLayer", new Vector4(settings.altitudeMetres,settings.thicknessMetres,settings.scaleMetres,settings.density));
            cmd.SetGlobalVector("_CloudQuality", new Vector4(settings.coverage,settings.steps,settings.lightSteps,fade));
            cmd.SetGlobalVector("_CloudWind", new Vector4(wind.x,wind.y,0,0));
            cmd.SetGlobalVector("_CloudSun", new Vector4(sun.x,sun.y,sun.z,strength));
            cmd.SetGlobalVector("_CloudShapeParams",new Vector4(settings.erosion,settings.curlMetres,settings.turbulence,time*settings.evolution));
            int mode=settings.weather=="clear"?0:settings.weather=="overcast"?2:settings.weather=="storm"?3:1;
            cmd.SetGlobalVector("_CloudWeatherParams",new Vector4(settings.weatherScaleMetres,settings.weatherVariation,settings.cloudType,mode));
            cmd.SetGlobalVector("_CloudPlanet",new Vector4(settings.planetRadiusMetres,settings.maxDistanceMetres,settings.atmosphericDensity,settings.detailDistanceMetres));
            cmd.SetGlobalVector("_CloudScattering",new Vector4(settings.forwardScattering,settings.multiScattering,settings.silverLining,settings.temporalBlend));
            cmd.SetGlobalColor("_CloudSky",sky); cmd.SetGlobalColor("_CloudFog",(Color)a.FogColor*settings.atmosphereTint);
            // The same atmospheric air colour closes both the cloud and terrain horizons.
            // Mission fog avoids carrying saturated clear-sky blue through overcast weather.
            Color horizon = (Color)a.FogColor * settings.atmosphereTint;
            cmd.SetGlobalColor("_CloudHorizon", horizon);
            cmd.SetGlobalColor("_Mw2HorizonFogColor", horizon * fade);
            cmd.SetGlobalColor("_CloudSunColor", light); cmd.SetGlobalColor("_CloudTint",settings.cloudTint);
            // Explicit camera rays survive low-resolution render-target changes and nested probe rendering.
            cmd.SetGlobalVector("_CloudRayBL",c.ViewportPointToRay(new Vector3(0,0,0)).direction);
            cmd.SetGlobalVector("_CloudRayBR",c.ViewportPointToRay(new Vector3(1,0,0)).direction);
            cmd.SetGlobalVector("_CloudRayTL",c.ViewportPointToRay(new Vector3(0,1,0)).direction);
            cmd.SetGlobalVector("_CloudRayTR",c.ViewportPointToRay(new Vector3(1,1,0)).direction);
            cmd.SetGlobalVector("_CloudOrigin",c.transform.position);
            int w = Mathf.Max(64,Mathf.RoundToInt(c.pixelWidth*settings.resolutionScale));
            int h = Mathf.Max(64,Mathf.RoundToInt(c.pixelHeight*settings.resolutionScale));
            // Probe faces need no screen-sized intermediate (RenderToCubemap has no targetTexture here).
            if (Shader.GetGlobalFloat("_Mw2EnvPass") > .5f) { w = h = Mathf.Min(256,Mw2Graphics.Current.ProbeResolution); }
            var history=GetHistory(c,w,h);
            bool probe=Shader.GetGlobalFloat("_Mw2EnvPass")>.5f;
            bool valid=history.Valid && settings.temporal && !probe &&
                Vector3.Distance(c.transform.position,history.Position)<Mathf.Max(20,settings.altitudeMetres*.04f) &&
                Quaternion.Angle(c.transform.rotation,history.Rotation)<12 && Mathf.Abs(c.fieldOfView-history.Fov)<.5f &&
                Vector3.Dot(sun,history.Sun)>.995f && Mathf.Abs(fade-history.Fade)<.03f &&
                Mathf.Abs(time-history.Time)<1 && time>=history.Time && ColorDifference(light,history.Lighting)<.05f;
            if(history.Valid && !valid && !probe && settings.temporal) HistoryResets++;
            history.NextPosition=c.transform.position; history.NextRotation=c.transform.rotation;
            history.NextVP=c.projectionMatrix*c.worldToCameraMatrix; history.NextWind=wind; history.NextSun=sun;
            history.NextFov=c.fieldOfView; history.NextTime=time; history.NextFade=fade; history.NextLighting=light; history.Pending=true;
            float jitter=probe || !settings.temporal || settings.temporalBlend<=0 ? 0:Halton((history.Frames%16)+1,2);
            cmd.SetGlobalVector("_CloudMotion",new Vector4(settings.windShear,2*Mathf.Tan(c.fieldOfView*Mathf.Deg2Rad*.5f)/h,settings.reconstructionSharpness,jitter));
            cmd.SetGlobalVector("_CloudLowTexel",new Vector4(1f/w,1f/h,w,h));
            cmd.SetGlobalVector("_CloudTemporal",new Vector4(settings.temporalBlend,valid?1:0,0,0));
            cmd.SetGlobalMatrix("_CloudPreviousVP",history.VP);
            cmd.SetGlobalVector("_CloudPreviousOrigin",history.Position);
            cmd.SetGlobalVector("_CloudPreviousWind",new Vector4(history.Wind.x,history.Wind.y,0,0));
            cmd.SetGlobalTexture("_CloudHistory",history.Read);
            history.PendingShadow=!probe && PrepareShadow(cmd,c,sun,time,settings);
            cmd.GetTemporaryRT(LowId,w,h,0,FilterMode.Bilinear,RenderTextureFormat.ARGBHalf);
            cmd.SetRenderTarget(LowId);
            cmd.BeginSample(Mw2CloudTiming.March);
            cmd.DrawMesh(quad,Matrix4x4.identity,material,0,0);
            cmd.EndSample(Mw2CloudTiming.March);
            cmd.BeginSample(Mw2CloudTiming.Resolve);
            cmd.SetRenderTarget(history.Write);
            cmd.DrawMesh(quad,Matrix4x4.identity,material,0,1);
            cmd.SetGlobalTexture("_CloudHistory",history.Write);
            cmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            cmd.SetViewport(c.pixelRect);
            cmd.DrawMesh(quad,Matrix4x4.identity,material,0,2);
            cmd.EndSample(Mw2CloudTiming.Resolve);
            cmd.ReleaseTemporaryRT(LowId);
            cmd.EndSample(Mw2CloudTiming.Total);
        }
        static float ColorDifference(Color a,Color b)=>Mathf.Abs(a.r-b.r)+Mathf.Abs(a.g-b.g)+Mathf.Abs(a.b-b.b);
        static float Halton(int index,int radix) { float f=1,r=0; while(index>0){f/=radix;r+=f*(index%radix);index/=radix;}return r; }
        History GetHistory(Camera c,int w,int h)
        {
            if(histories.TryGetValue(c,out var old) && old.Read.width==w && old.Read.height==h) return old;
            old?.Dispose();
            RenderTexture Make(string suffix)
            {
                var t=new RenderTexture(w,h,0,RenderTextureFormat.ARGBHalf){name="Cloud history "+suffix,filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
                t.Create(); return t;
            }
            var history=new History {Read=Make("A"),Write=Make("B")}; histories[c]=history; return history;
        }
        void AfterCamera(Camera c)
        {
            if(!histories.TryGetValue(c,out var h) || !h.Pending) return;
            var t=h.Read; h.Read=h.Write; h.Write=t;
            h.Position=h.NextPosition; h.Rotation=h.NextRotation; h.VP=h.NextVP; h.Wind=h.NextWind; h.Sun=h.NextSun;
            h.Fov=h.NextFov; h.Time=h.NextTime; h.Fade=h.NextFade; h.Lighting=h.NextLighting;
            h.Pending=false; h.Valid=true; h.Frames++;
            if(h.PendingShadow) { shadowReady=true; h.PendingShadow=false; }
        }
        bool PrepareShadow(CommandBuffer cmd,Camera c,Vector3 sun,float time,Mw2CloudSettings s)
        {
            if(!s.shadows || sun.y<.05f) { Shader.SetGlobalVector("_Mw2CloudShadowParams",Vector4.zero); cmd.SetGlobalVector("_Mw2CloudShadowParams",Vector4.zero); return false; }
            if(shadowMap==null || shadowMap.width!=s.shadowResolution)
            {
                if(shadowMap!=null){shadowMap.Release();Destroy(shadowMap);}
                shadowMap=new RenderTexture(s.shadowResolution,s.shadowResolution,0,RenderTextureFormat.RHalf)
                {name="World cloud transmittance",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp}; shadowMap.Create(); shadowReady=false;
            }
            float texel=s.shadowDistanceMetres/s.shadowResolution;
            var center=new Vector2(Mathf.Floor(c.transform.position.x/texel)*texel,Mathf.Floor(c.transform.position.z/texel)*texel);
            bool generated=!shadowReady || Mathf.Abs(time-shadowTime)>=s.shadowInterval || center!=shadowCenter || Vector3.Dot(sun,shadowSun)<.999f;
            if(generated)
            {
                // PrepareFor + onPreCull may record twice. A recorded command is not a completed GPU update.
                shadowReady=false;
                cmd.BeginSample(Mw2CloudTiming.Shadow);
                cmd.SetGlobalVector("_CloudShadowArea",new Vector4(center.x,center.y,s.shadowDistanceMetres,0));
                int raw=Shader.PropertyToID("_CloudShadowRaw"),blur=Shader.PropertyToID("_CloudShadowBlur");
                cmd.GetTemporaryRT(raw,s.shadowResolution,s.shadowResolution,0,FilterMode.Bilinear,RenderTextureFormat.RHalf);
                cmd.GetTemporaryRT(blur,s.shadowResolution,s.shadowResolution,0,FilterMode.Bilinear,RenderTextureFormat.RHalf);
                cmd.SetRenderTarget(raw); cmd.DrawMesh(quad,Matrix4x4.identity,material,0,3);
                cmd.SetGlobalTexture("_CloudShadowSource",raw);
                float radius=s.shadowSoftnessMetres/s.shadowDistanceMetres*.5f;
                cmd.SetGlobalVector("_CloudShadowBlurStep",new Vector4(radius,0,0,0));
                cmd.SetRenderTarget(blur); cmd.DrawMesh(quad,Matrix4x4.identity,material,0,4);
                cmd.SetGlobalTexture("_CloudShadowSource",blur);
                cmd.SetGlobalVector("_CloudShadowBlurStep",new Vector4(0,radius,0,0));
                cmd.SetRenderTarget(shadowMap); cmd.DrawMesh(quad,Matrix4x4.identity,material,0,4);
                cmd.ReleaseTemporaryRT(raw); cmd.ReleaseTemporaryRT(blur);
                cmd.EndSample(Mw2CloudTiming.Shadow);
                shadowCenter=center; shadowSun=sun; shadowTime=time;
            }
            cmd.SetGlobalTexture("_Mw2CloudShadowMap",shadowMap);
            cmd.SetGlobalVector("_Mw2CloudShadowTexel",new Vector4(1f/shadowMap.width,1f/shadowMap.height,shadowMap.width,shadowMap.height));
            cmd.SetGlobalVector("_Mw2CloudShadowParams",new Vector4(shadowCenter.x,shadowCenter.y,1/s.shadowDistanceMetres,s.shadowStrength));
            cmd.SetGlobalVector("_Mw2CloudShadowSun",new Vector4(sun.x,sun.y,sun.z,0));
            return generated;
        }

        void Remove(Camera c)
        {
            if (!buffers.TryGetValue(c,out var cmd)) return;
            if (c != null) c.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque,cmd);
            cmd.Release(); buffers.Remove(c);
            if(histories.TryGetValue(c,out var h)){ h.Dispose(); histories.Remove(c); }
        }
        void DropBuffers()
        {
            foreach (var pair in buffers)
            { if (pair.Key != null) pair.Key.RemoveCommandBuffer(CameraEvent.BeforeForwardOpaque,pair.Value); pair.Value.Release(); }
            buffers.Clear(); registered.Clear();
            foreach(var h in histories.Values) h.Dispose(); histories.Clear(); shadowReady=false;
            Shader.SetGlobalVector("_Mw2CloudShadowParams",Vector4.zero);
        }

    }
}

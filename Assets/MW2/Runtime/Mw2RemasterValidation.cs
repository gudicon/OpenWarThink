using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MW2.Shell;
using UnityEngine;

namespace MW2
{
    /// <summary>Explicit CLI-only review of the production render path. Does not save settings or gameplay state.</summary>
    internal sealed class Mw2RemasterValidation : MonoBehaviour
    {
        string folder;
        Camera review;
        Mw2GraphicsPost post;
        RenderTexture target;
        Mw2Atmosphere atmosphere;
        bool valid = true;
        readonly List<string> measurements = new List<string>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, "--remaster-validation");
            if (at < 0 || at+1 >= args.Length) return;
            var tool = new GameObject("Remaster validation").AddComponent<Mw2RemasterValidation>();
            tool.folder = Path.GetFullPath(args[at+1]);
        }

        IEnumerator Start()
        {
            Directory.CreateDirectory(folder);
            float until = Time.realtimeSinceStartup+120;
            while (Mw2MechCombat.All.Count < 3 && Time.realtimeSinceStartup < until)
            {
                var shell = FindAnyObjectByType<Mw2Shell>();
                if (shell != null && shell.Prj != null && !Mw2EffectsRange.Running)
                { if (shell.FlicRunning) shell.Handler?.Invoke(0xc02b); Mw2EffectsRange.Open(shell); }
                yield return null;
            }
            yield return new WaitForSecondsRealtime(12);
            atmosphere = Mw2Atmosphere.Instance;
            if (atmosphere == null || !Mw2Remaster.Enabled)
            { Debug.LogError("REMASTER VALIDATION: mod/range missing"); Application.Quit(2); yield break; }
            Mw2Input.UseMouse = false;
            var player = FindObjectsByType<Mw2Cockpit>(FindObjectsSortMode.None).FirstOrDefault(x => x.IsPlayer);
            if (player != null) player.CockpitView = false;
            yield return new WaitForSecondsRealtime(1.2f);
            foreach (var c in FindObjectsByType<Mw2MechController>(FindObjectsSortMode.None)) c.enabled = false;
            foreach (var a in FindObjectsByType<Mw2MechAnimator>(FindObjectsSortMode.None)) a.enabled = false;
            foreach (var t in FindObjectsByType<Mw2TorsoTwist>(FindObjectsSortMode.None)) t.enabled = false;
            var units = Mw2MechCombat.All.Where(x => x != null && !x.Destroyed && x.GetComponent<Mw2MechController>() != null
                && x.name.IndexOf("Carrier", StringComparison.OrdinalIgnoreCase)<0)
                .OrderByDescending(x => x.name.IndexOf("panther",StringComparison.OrdinalIgnoreCase)>=0).Take(4).ToArray();
            if (units.Length < 3) { Debug.LogError("REMASTER VALIDATION: too few mech models"); Application.Quit(2); yield break; }
            var meshes = units.SelectMany(u => u.GetComponentsInChildren<MeshFilter>(true)).Select(m=>m.sharedMesh)
                .Where(m=>m!=null && m.isReadable).Distinct().ToArray();
            ulong geometry = Fingerprint(meshes);
            review = new GameObject("Remaster production review camera").AddComponent<Camera>();
            review.CopyFrom(Camera.main); review.enabled = false;
            review.fieldOfView = 35; review.nearClipPlane = .1f; review.aspect = 1.5f;
            target = new RenderTexture(1440,960,24,RenderTextureFormat.ARGBHalf);
            review.targetTexture = target;
            post = review.gameObject.AddComponent<Mw2GraphicsPost>();
            var originalA = atmosphere.LightA; var originalB = atmosphere.LightB;
            Color32 originalAmbient = atmosphere.Ambient, originalSky = atmosphere.SkyColor, originalFog = atmosphere.FogColor;
            Vector3 spot = units[0].transform.position;
            var renderStates = units.SelectMany(u=>u.GetComponentsInChildren<Renderer>(true)).Distinct().ToDictionary(r=>r,r=>r.enabled);
            var mod = Mw2Mods.Catalog.Mods.LastOrDefault(m=>m.Active && File.Exists(Path.Combine(m.Folder,"graphics","remaster.json")));
            if (mod == null) { Debug.LogError("REMASTER VALIDATION: owning mod missing"); Application.Quit(2); yield break; }
            var panther=units.FirstOrDefault(u=>u.name.IndexOf("panther",StringComparison.OrdinalIgnoreCase)>=0);
            var remodel=panther!=null ? panther.GetComponent<Mw2PantherRemodel>() : null;
            if(Mw2Remaster.PantherGeometry)
            {
                bool shell=remodel!=null && remodel.VisualParts>=10 && remodel.VisualVertices>10000;
                bool uv=true,follow=true,visibility=true,sourceGeometry=true;
                if(remodel!=null)
                {
                    foreach(var pair in remodel.Pairs)
                    {
                        var coordinates=new List<Vector2>();pair.Mesh.GetUVs(5,coordinates);
                        uv &= coordinates.Count==pair.Mesh.vertexCount && coordinates.All(v=>v.x>=0 && v.x<=1 && v.y>=0 && v.y<=1);
                        var collider=pair.Source.GetComponent<MeshCollider>();
                        if(collider!=null) sourceGeometry &= collider.sharedMesh!=pair.Mesh;
                    }
                    var moving=remodel.Pairs.First(p=>p.Source.enabled && p.Source.name.IndexOf("ULEG",StringComparison.OrdinalIgnoreCase)>=0);
                    var pose=moving.Source.transform;var position=pose.localPosition;var rotation=pose.localRotation;
                    pose.localPosition+=new Vector3(.13f,.6f,.08f);pose.localRotation*=Quaternion.Euler(12,27,4);
                    review.Render();
                    follow=Vector3.Distance(pose.position,moving.Visual.transform.position)<.0001f && Quaternion.Angle(pose.rotation,moving.Visual.transform.rotation)<.01f;
                    pose.localPosition=position;pose.localRotation=rotation;
                    moving.Source.enabled=false;review.Render();visibility &= !moving.Visual.enabled;
                    moving.Source.enabled=true;review.Render();visibility &= moving.Visual.enabled;
                    moving.Source.SetPropertyBlock(null);review.Render();
                    var propertyBlock=new MaterialPropertyBlock();moving.Source.GetPropertyBlock(propertyBlock);
                    visibility &= propertyBlock.GetFloat("_Mw2RemodelHide")>.5f;
                    remodel.enabled=false;review.Render();visibility &= remodel.VisualRenderers.All(r=>!r.enabled);
                    moving.Source.GetPropertyBlock(propertyBlock);visibility &= propertyBlock.GetFloat("_Mw2RemodelHide")<.5f;
                    remodel.enabled=true;review.Render();visibility &= moving.Visual.enabled;
                    var foot=remodel.Pairs.First(p=>p.Source.enabled && p.Source.name.IndexOf("LFTOE",StringComparison.OrdinalIgnoreCase)>=0);
                    var footCollider=foot.Source.GetComponent<Collider>();Physics.SyncTransforms();bool gap=false;
                    foreach(float height in new[]{-.2f,-.35f,-.5f})
                    {
                        var ray=new Ray(foot.Source.transform.TransformPoint(new Vector3(.1883333f,height,2.55f)),foot.Source.transform.TransformDirection(Vector3.back));
                        if(!footCollider.Raycast(ray,out var oldHit,5))continue;
                        if(Mw2PantherRemodel.VisualSurface(footCollider,ray,5,out _,out _,out _,out _))continue;
                        int scars=FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Count(r=>r.name=="Cosmetic scorch");
                        Mw2RemasterEffects.Impact(oldHit.point,-ray.direction,footCollider,"MLAS");
                        gap=FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Count(r=>r.name=="Cosmetic scorch")==scars;break;
                    }
                    measurements.Add("panther-real-toe-gap-rejects-old-surface-scorch="+gap);valid &= gap;
                    if(panther.TryGetComponent<Mw2LodGroup>(out var lods))
                    {
                        int originalLod=lods.Current;lods.Show(2);review.Render();visibility &= remodel.VisualRenderers.All(r=>!r.enabled);
                        lods.Show(originalLod);review.Render();visibility &= remodel.VisualRenderers.Any(r=>r.enabled);
                    }
                }
                measurements.Add("panther-volumetric-shell="+shell+" individual-uv-atlas="+uv+" follows-articulation="+follow+" lod-and-detached-visibility="+visibility+" original-collider-meshes="+sourceGeometry);
                valid &= shell && uv && follow && visibility && sourceGeometry;
            }
            for (int model=0; model<units.Length; model++)
            {
                var unit = units[model];
                foreach (var item in renderStates) if(item.Key!=null) item.Key.enabled = item.Value && item.Key.transform.IsChildOf(unit.transform);
                unit.transform.position = spot;
                var renderers=unit.GetComponentsInChildren<MeshRenderer>().Where(r=>r.enabled && r.gameObject.activeInHierarchy).ToArray();
                if(renderers.Length==0) { valid=false; continue; }
                Bounds bounds=renderers[0].bounds; foreach(var r in renderers) bounds.Encapsulate(r.bounds);
                string name=model+"-"+string.Concat(unit.name.Select(c=>char.IsLetterOrDigit(c)?c:'-'));
                bool authoredExpected=Mw2MechTextures.HasAuthoredProfile && unit.name.IndexOf("panther",StringComparison.OrdinalIgnoreCase)>=0;
                if(Mw2MechTextures.HasAuthoredProfile)
                {
                    bool isolated=true;
                    foreach(var r in renderers)
                    {
                        var profileBlock=new MaterialPropertyBlock(); r.GetPropertyBlock(profileBlock);
                        isolated &= (profileBlock.GetFloat("_Mw2OriginalMechProfile")>.5f)==authoredExpected;
                    }
                    measurements.Add(name+" authored-profile-isolated="+isolated+" expected="+authoredExpected);
                    valid &= isolated;
                }
                foreach(int angle in new[]{0,45,135})
                {
                    Pose(unit,bounds,angle,2.1f);
                    Capture(name+"-day-"+angle);
                }
                var originalPbr = Shader.GetGlobalVector("_Mw2OriginalMechPbr");
                if(authoredExpected)
                {
                    Pose(unit,bounds,45,1.25f);
                    var authored=Capture(name+"-authored-profile");
                    foreach(var r in renderers)
                    {var b=new MaterialPropertyBlock();r.GetPropertyBlock(b);b.SetFloat("_Mw2OriginalMechProfile",0);r.SetPropertyBlock(b);}
                    var automatic=Capture(name+"-automatic-profile");
                    foreach(var r in renderers)
                    {var b=new MaterialPropertyBlock();r.GetPropertyBlock(b);b.SetFloat("_Mw2OriginalMechProfile",1);r.SetPropertyBlock(b);}
                    long difference=0;
                    for(int pixel=0;pixel<authored.Length;pixel++)
                        difference+=Math.Abs(authored[pixel].r-automatic[pixel].r)+Math.Abs(authored[pixel].g-automatic[pixel].g)+Math.Abs(authored[pixel].b-automatic[pixel].b);
                    var masks=Mw2MechMaterialProfile.Load();
                    bool camouflageIndependent=masks.Maps("PLATEA1",out var na,out var sa) && masks.Maps("PLATEC1",out var nc,out var sc) &&
                        na.SequenceEqual(nc) && sa.SequenceEqual(sc);
                    measurements.Add("panther-authored-shading-difference="+difference+" masks-independent-of-camouflage="+camouflageIndependent);
                    valid &= difference>100 && camouflageIndependent;
                }
                if (originalPbr.w > .5f)
                {
                    Pose(unit,bounds,45,1.25f);
                    var litPbr = Capture(name+"-original-pbr-on");
                    Shader.SetGlobalVector("_Mw2OriginalMechPbr",Vector4.zero);
                    var litOriginal = Capture(name+"-original-pbr-off");
                    Shader.SetGlobalFloat("_Mw2MechAddressReview",1);
                    var albedoOriginal = Capture(name+"-original-albedo");
                    Shader.SetGlobalVector("_Mw2OriginalMechPbr",originalPbr);
                    var albedoPbr = Capture(name+"-pbr-albedo");
                    Shader.SetGlobalFloat("_Mw2MechAddressReview",0);
                    long albedoDifference=0,litDifference=0;
                    for(int pixel=0;pixel<albedoPbr.Length;pixel++)
                    {
                        albedoDifference+=Math.Abs(albedoPbr[pixel].r-albedoOriginal[pixel].r)+Math.Abs(albedoPbr[pixel].g-albedoOriginal[pixel].g)+Math.Abs(albedoPbr[pixel].b-albedoOriginal[pixel].b);
                        litDifference+=Math.Abs(litPbr[pixel].r-litOriginal[pixel].r)+Math.Abs(litPbr[pixel].g-litOriginal[pixel].g)+Math.Abs(litPbr[pixel].b-litOriginal[pixel].b);
                    }
                    bool preserved=albedoDifference==0 && litDifference>100;
                    measurements.Add(name+" original-pbr-albedo-preserved="+preserved+" albedo-difference="+albedoDifference+" shading-difference="+litDifference);
                    valid &= preserved;
                }
                if(model==0)
                {
                    if(Mw2Remaster.PantherGeometry)
                    {
                        var front=Quaternion.AngleAxis(45,Vector3.up)*unit.transform.forward;
                        review.transform.position=bounds.center+front*bounds.size.y+Vector3.up*bounds.size.y*.16f;
                        review.transform.LookAt(bounds.center+Vector3.up*bounds.size.y*.18f);Capture("panther-upper-body-close");
                        review.transform.position=bounds.center+front*bounds.size.y*.8f-Vector3.up*bounds.size.y*.22f;
                        review.transform.LookAt(bounds.center-Vector3.up*bounds.size.y*.28f);Capture("panther-leg-mechanics-close");
                    }
                    foreach(float distance in new[]{4.5f,8f}) { Pose(unit,bounds,45,distance); Capture(name+"-distance-"+distance); }
                    Pose(unit,bounds,45,2.1f);
                    mod.Enabled=false; Mw2Graphics.Apply();
                    Vector2 cloudOffset=atmosphere.CloudMaterial!=null?atmosphere.CloudMaterial.mainTextureOffset:Vector2.zero;
                    var before=Capture("panther-mod-off-before");
                    mod.Enabled=true; Mw2Graphics.Apply(); Capture("panther-remaster-on");
                    mod.Enabled=false; Mw2Graphics.Apply();
                    if(atmosphere.CloudMaterial!=null) atmosphere.CloudMaterial.mainTextureOffset=cloudOffset;
                    var after=Capture("panther-mod-off-after");
                    long difference=0; for(int i=0;i<before.Length;i++) difference+=Math.Abs(before[i].r-after[i].r)+Math.Abs(before[i].g-after[i].g)+Math.Abs(before[i].b-after[i].b);
                    float error=difference/(before.Length*3f*255);
                    bool restored=error<.001f && !Mw2Remaster.Enabled && Shader.GetGlobalFloat("_Mw2MechRetexture")<.5;
                    measurements.Add("mod-off-restoration="+restored+" error="+error);
                    valid &= restored;
                    mod.Enabled=true; Mw2Graphics.Apply();
                    var a=originalA; var b=originalB;
                    a.Color=new Color32(90,96,105,255); b.Color=new Color32(55,60,68,255);
                    atmosphere.LightA=a; atmosphere.LightB=b; atmosphere.Ambient=new Color32(55,61,69,255);
                    atmosphere.SkyColor=new Color32(102,116,132,255); atmosphere.FogColor=new Color32(137,145,151,255);
                    Capture(name+"-controlled-overcast");
                    a.Color=new Color32(12,15,23,255); b.Color=new Color32(3,5,8,255);
                    atmosphere.LightA=a; atmosphere.LightB=b; atmosphere.Ambient=new Color32(4,7,12,255);
                    atmosphere.SkyColor=new Color32(7,12,23,255); atmosphere.FogColor=new Color32(9,13,20,255);
                    Capture(name+"-controlled-night");
                    atmosphere.LightA=originalA; atmosphere.LightB=originalB; atmosphere.Ambient=originalAmbient;
                    atmosphere.SkyColor=originalSky; atmosphere.FogColor=originalFog;
                    int health=unit.Front.Sum()+unit.Rear.Sum()+unit.Internal.Sum();
                    int unitRenderersBefore=unit.GetComponentsInChildren<Renderer>(true).Length;
                    int collidersBefore=FindObjectsByType<Collider>(FindObjectsSortMode.None).Count(c=>c.enabled && c.gameObject.activeInHierarchy);
                    var random=UnityEngine.Random.state;
                    var ray=new Ray(review.transform.position,(bounds.center-review.transform.position).normalized);
                    foreach(var collider in unit.GetComponentsInChildren<Collider>())
                        if(collider.enabled && collider.Raycast(ray,out var hit,100))
                        { Mw2RemasterEffects.Impact(hit.point,-ray.direction,collider,"MLAS"); break; }
                    Mw2RemasterEffects.Step(unit.transform);
                    bool rng=UnityEngine.Random.state.Equals(random);
                    Capture("panther-cosmetic-impact-hot");
                    yield return new WaitForSecondsRealtime(1.5f);
                    Capture("panther-cosmetic-impact-cooling");
                    bool unchanged=health==unit.Front.Sum()+unit.Rear.Sum()+unit.Internal.Sum();
                    bool collidersUnchanged=collidersBefore==FindObjectsByType<Collider>(FindObjectsSortMode.None).Count(c=>c.enabled && c.gameObject.activeInHierarchy);
                    bool rendererBoundsUnchanged=unitRenderersBefore==unit.GetComponentsInChildren<Renderer>(true).Length;
                    measurements.Add("cosmetic-health-unchanged="+unchanged+" game-rng-unchanged="+rng+" active-colliders-unchanged="+collidersUnchanged+" unit-renderer-bounds-sources-unchanged="+rendererBoundsUnchanged);
                    valid &= unchanged && rng && collidersUnchanged && rendererBoundsUnchanged;
                    Mw2RemasterEffects.Clear();
                    var palette = Mw2PaletteFade.Instance;
                    if (palette != null)
                    {
                        palette.SetInfrared(true);
                        yield return new WaitForSecondsRealtime(1.5f);
                        // Compare mech rendering independently of intentional remaster sky changes.
                        var irObjects=unit.GetComponentsInChildren<Renderer>(true).Select(r=>r.gameObject).Distinct().ToArray();
                        var irLayers=irObjects.Select(o=>o.layer).ToArray();
                        int irMask=review.cullingMask;
                        foreach(var obj in irObjects) obj.layer=28;
                        review.cullingMask=1<<28;
                        var irOn=Capture("panther-infrared-remaster-on");
                        mod.Enabled=false; Mw2Graphics.Apply();
                        var irOff=Capture("panther-infrared-remaster-off");
                        long irDifference=0;
                        for(int i=0;i<irOn.Length;i++) irDifference+=Math.Abs(irOn[i].r-irOff[i].r)+Math.Abs(irOn[i].g-irOff[i].g)+Math.Abs(irOn[i].b-irOff[i].b);
                        float irError=irDifference/(irOn.Length*3f*255);
                        bool irPreserved=palette.InfraredOn && irError<.001f;
                        measurements.Add("infrared-mech-original-path-preserved="+irPreserved+" error="+irError);
                        valid &= irPreserved;
                        mod.Enabled=true; Mw2Graphics.Apply(); palette.SetInfrared(false);
                        for(int i=0;i<irObjects.Length;i++) irObjects[i].layer=irLayers[i];
                        review.cullingMask=irMask;
                        yield return new WaitForSecondsRealtime(1.5f);
                    }
                    Vector4 originalGround=Shader.GetGlobalVector("_Mw2TerrainTint");
                    Vector3 viewPosition=review.transform.position; Quaternion viewRotation=review.transform.rotation;
                    review.transform.position=spot+new Vector3(4,2.4f,4);
                    review.transform.LookAt(spot+new Vector3(1,.1f,1));
                    var biomeColors=new[]{new Vector4(.35f,.5f,.2f,1),new Vector4(.4f,.4f,.42f,1),new Vector4(.6f,.5f,.3f,1),new Vector4(.85f,.88f,.9f,1)};
                    var biomeNames=new[]{"grass","rock","sand","snow"};
                    for(int biome=0;biome<4;biome++)
                    { Mw2Remaster.SetGround(biomeColors[biome]); Capture("controlled-terrain-"+biomeNames[biome]); }
                    Mw2Remaster.SetGround(originalGround);
                    review.transform.SetPositionAndRotation(viewPosition,viewRotation);
                }
                yield return null;
            }
            foreach(var item in renderStates) if(item.Key!=null) item.Key.enabled=item.Value;
            bool stable=geometry==Fingerprint(meshes); valid &= stable;
            measurements.Add("original-mesh-vertices-topology-uv-normal-unchanged="+stable);
            File.WriteAllLines(Path.Combine(folder,"validation.txt"),measurements);
            Debug.Log("REMASTER VALIDATION: "+(valid?"PASS":"FAIL")+"; "+string.Join("; ",measurements));
            review.targetTexture=null; target.Release(); Destroy(target); Destroy(review.gameObject);
            Application.Quit(valid?0:2);
        }

        void Pose(Mw2MechCombat unit,Bounds bounds,int angle,float distance)
        {
            Vector3 direction=Quaternion.AngleAxis(angle,Vector3.up)*unit.transform.forward;
            review.transform.position=bounds.center+direction*bounds.size.y*distance+Vector3.up*bounds.size.y*.08f;
            review.transform.LookAt(bounds.center);
        }

        Color32[] Capture(string name)
        {
            atmosphere.ApplyView(review,false);
            Shader.SetGlobalColor("_Mw2RemasterSkyTint",atmosphere.SkyColor);
            review.allowHDR=Mw2Graphics.Current.Hdr;
            post.enabled=Mw2Graphics.Current.NeedsPost;
            // Complete a coherent probe cycle at this pose before reviewing the surface.
            Mw2GraphicsDepth.PrepareReview(review);
            var watch=System.Diagnostics.Stopwatch.StartNew();
            review.Render();
            watch.Stop();
            var previous=RenderTexture.active; RenderTexture.active=target;
            var image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,target.width,target.height),0,0); image.Apply();
            File.WriteAllBytes(Path.Combine(folder,name+".png"),image.EncodeToPNG());
            var pixels=image.GetPixels32(); Destroy(image); RenderTexture.active=previous;
            measurements.Add(name+" renderCpuMs="+watch.Elapsed.TotalMilliseconds.ToString("F2",System.Globalization.CultureInfo.InvariantCulture));
            return pixels;
        }

        static ulong Fingerprint(Mesh[] meshes)
        {
            ulong hash=1469598103934665603;
            void Add(int value) { unchecked { hash=(hash^(uint)value)*1099511628211; } }
            foreach(var mesh in meshes)
            {
                Add(mesh.vertexCount); Add(mesh.subMeshCount);
                foreach(var v in mesh.vertices) { Add(BitConverter.SingleToInt32Bits(v.x));Add(BitConverter.SingleToInt32Bits(v.y));Add(BitConverter.SingleToInt32Bits(v.z)); }
                foreach(var n in mesh.normals) { Add(BitConverter.SingleToInt32Bits(n.x));Add(BitConverter.SingleToInt32Bits(n.y));Add(BitConverter.SingleToInt32Bits(n.z)); }
                foreach(var uv in mesh.uv) { Add(BitConverter.SingleToInt32Bits(uv.x));Add(BitConverter.SingleToInt32Bits(uv.y)); }
                for(int s=0;s<mesh.subMeshCount;s++) foreach(int index in mesh.GetIndices(s)) Add(index);
            }
            return hash;
        }
    }
}

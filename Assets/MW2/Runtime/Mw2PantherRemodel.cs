using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MW2.Formats;
using UnityEngine;

namespace MW2
{
    /// <summary>Panther-only visual replacement. Source renderers, colliders, bounds and animation nodes stay intact.</summary>
    public sealed class Mw2PantherRemodel : MonoBehaviour
    {
        sealed class Binding
        {
            internal Renderer Source, Visual;
            internal Mw2PantherRemodel Owner;
            internal MeshFilter Filter;
            internal Material[] Materials;
            internal Collider Collider;
        }
        readonly List<Binding> parts = new List<Binding>();
        static readonly Dictionary<Collider, Binding> surfaces = new Dictionary<Collider, Binding>();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        static readonly Dictionary<string,List<Texture2D>> sharedAtlases = new Dictionary<string,List<Texture2D>>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string,int> atlasOwners = new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        string atlasKey;
        readonly List<Texture2D> atlases = new List<Texture2D>();
        GameObject visualRoot;
        static readonly int HideId = Shader.PropertyToID("_Mw2RemodelHide");
        internal int VisualParts => parts.Count;
        internal int VisualVertices => parts.Sum(p=>p.Filter.sharedMesh.vertexCount);
        internal IEnumerable<Renderer> VisualRenderers => parts.Select(p=>p.Visual);
        internal IEnumerable<(Renderer Source,Renderer Visual,Mesh Mesh)> Pairs => parts.Select(p=>(p.Source,p.Visual,p.Filter.sharedMesh));

        internal static void Attach(GameObject owner, string model, Dictionary<Renderer,PolyObject> source,
            Color32[] palette, Material flat, Func<int,(PolyMeshBuilder.TextureInfo info,Material material)?> textureFor, int paint)
        {
            if (!Application.isPlaying || textureFor==null || !string.Equals(model,"panther",StringComparison.OrdinalIgnoreCase)) return;
            string path = Mw2Mods.Resolve("graphics/models/panther/model.json");
            if (path == null) return;
            var component=owner.AddComponent<Mw2PantherRemodel>();
            try { component.Build(path,source,palette,flat,textureFor,paint); }
            catch(Exception e) { Debug.LogWarning("Panther visual replacement disabled: "+e.Message); Destroy(component); }
        }
        void Build(string path, Dictionary<Renderer,PolyObject> source, Color32[] palette, Material flat,
            Func<int,(PolyMeshBuilder.TextureInfo info,Material material)?> textureFor, int paint)
        {
            var data=MiniJson.Parse(File.ReadAllText(path)) as Dictionary<string,object>;
            if(data==null || !(data["parts"] is List<object> definitions)) throw new IOException("Invalid Panther model.json");
            var shader=Shader.Find("MW2/PantherRemodel");
            if(shader==null || !shader.isSupported) throw new IOException("Panther shader unavailable");
            sharedAtlases.TryGetValue(path,out var cachedAtlases);
            int atlasIndex=0;
            Texture2D Load(string name,bool linear)
            {
                if(cachedAtlases!=null) return cachedAtlases[atlasIndex++];
                string file=Mw2Mods.Resolve("graphics/models/panther/"+name+".png");
                if(file==null || Path.GetDirectoryName(file)!=Path.GetDirectoryName(path)) throw new IOException("Atlas set must come from the model mod");
                var t=new Texture2D(2,2,TextureFormat.RGBA32,name!="material-types",linear)
                    {name="Panther "+name,wrapMode=TextureWrapMode.Clamp,filterMode=name=="material-types" ? FilterMode.Point : FilterMode.Trilinear,anisoLevel=8};
                atlases.Add(t);
                if(!ImageConversion.LoadImage(t,File.ReadAllBytes(file),true)) throw new IOException("Cannot load "+file);
                return t;
            }
            var color=Load("albedo",false);var normal=Load("normal",true);var surface=Load("surface",true);var types=Load("material-types",true);
            if(cachedAtlases!=null) { atlases.AddRange(cachedAtlases);atlasOwners[path]++; }
            else { sharedAtlases[path]=new List<Texture2D>(atlases);atlasOwners[path]=1; }
            atlasKey=path;
            var byName=definitions.Cast<Dictionary<string,object>>().ToDictionary(d=>(string)d["name"],StringComparer.OrdinalIgnoreCase);
            visualRoot=new GameObject("Panther detailed visual shell");
            foreach(var pair in source)
            {
                var renderer=pair.Key;
                if(renderer==null || !pair.Value.Name.StartsWith("pr1",StringComparison.OrdinalIgnoreCase) ||
                    !byName.TryGetValue(pair.Value.Name,out var d)) continue;
                var values=(List<object>)d["vertices"];var a=(List<object>)d["a"];var b=(List<object>)d["b"];var uv=(List<object>)d["atlasUv"];
                var obj=new PolyObject {Name=pair.Value.Name+" detailed",Vertices=new Vector3[values.Count/3],VertexA=new short[a.Count],VertexB=new short[b.Count]};
                var atlasUv=new List<Vector2>();
                for(int i=0;i<obj.Vertices.Length;i++)
                {
                    obj.Vertices[i]=new Vector3((float)(double)values[i*3],(float)(double)values[i*3+1],(float)(double)values[i*3+2]);
                    obj.VertexA[i]=(short)(double)a[i];obj.VertexB[i]=(short)(double)b[i];
                    atlasUv.Add(new Vector2((float)(double)uv[i*2],(float)(double)uv[i*2+1]));
                }
                foreach(Dictionary<string,object> polygon in (List<object>)d["polygons"])
                    obj.Polygons.Add(((ushort)(double)polygon["material"],((List<object>)polygon["indices"]).Select(v=>(int)(double)v).ToArray()));
                var keys=new List<int>();
                var mesh=PolyMeshBuilder.Build(obj,palette,null,key=>textureFor(key)?.info,keys,paint,imageFlags:0x100);
                if(mesh.vertexCount!=atlasUv.Count) { Destroy(mesh); continue; }
                mesh.SetUVs(5,atlasUv);
                if(d.TryGetValue("normals",out var normalData) && normalData is List<object> normalValues && normalValues.Count==mesh.vertexCount*3)
                {
                    var normals=new Vector3[mesh.vertexCount];
                    for(int index=0;index<normals.Length;index++)normals[index]=new Vector3((float)(double)normalValues[index*3],(float)(double)normalValues[index*3+1],(float)(double)normalValues[index*3+2]);
                    mesh.normals=normals;
                }
                var go=new GameObject(pair.Value.Name+" volumetric");go.transform.SetParent(visualRoot.transform,false);go.layer=renderer.gameObject.layer;
                var filter=go.AddComponent<MeshFilter>();filter.sharedMesh=mesh;
                var visual=go.AddComponent<MeshRenderer>();
                var materials=keys.Select(key=>
                {
                    var original=key<0 ? flat : textureFor(key)?.material ?? flat;
                    var material=new Material(shader) {name="Panther "+original.name};
                    foreach(string property in new[]{"_MainTex","_Palette"})
                        if(original.HasProperty(property)) material.SetTexture(property,original.GetTexture(property));
                    if(original.HasProperty("_Paletted")) material.SetFloat("_Paletted",original.GetFloat("_Paletted"));
                    material.SetTexture("_PantherAlbedo",color);material.SetTexture("_PantherNormal",normal);
                    material.SetTexture("_PantherSurface",surface);material.SetTexture("_PantherTypes",types);
                    material.SetFloat("_Mw2RemodelVisual",1);
                    return material;
                }).ToArray();
                visual.sharedMaterials=materials;
                visual.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off; // custom depth path owns the sun map
                var binding=new Binding {Owner=this,Source=renderer,Visual=visual,Filter=filter,Materials=materials,Collider=renderer.GetComponent<Collider>()};
                parts.Add(binding);if(binding.Collider!=null)surfaces[binding.Collider]=binding;
                renderer.GetPropertyBlock(block);block.SetFloat(HideId,1);renderer.SetPropertyBlock(block);block.Clear();
            }
            Follow(null);
            Debug.Log("Panther visual shell: "+VisualParts+" parts, "+VisualVertices+" vertices; no gameplay colliders added");
        }
        void OnEnable() { Camera.onPreCull+=Follow; Follow(null); }
        void OnDisable()
        {
            Camera.onPreCull-=Follow;
            foreach(var p in parts)
            {
                if(p.Visual!=null)p.Visual.enabled=false;
                if(p.Source!=null) {p.Source.GetPropertyBlock(block);block.SetFloat(HideId,0);p.Source.SetPropertyBlock(block);block.Clear();}
            }
        }
        void LateUpdate() => Follow(null);

        /// <summary>The detailed mesh the HUD hologram draws in place of a source part (in the source's space), or null
        /// while the original part shows.</summary>
        internal Mesh HologramMesh(Renderer source)
        {
            if (!(Mw2Remaster.Enabled && Mw2Remaster.PantherGeometry && Shader.GetGlobalFloat("_Mw2Modern")>.5f && Shader.GetGlobalFloat("_Mw2Infrared")<.5f)) return null;
            foreach(var p in parts) if(p.Source==source && p.Filter!=null) return p.Filter.sharedMesh;
            return null;
        }
        void Follow(Camera camera)
        {
            bool on=Mw2Remaster.Enabled && Mw2Remaster.PantherGeometry && Shader.GetGlobalFloat("_Mw2Modern")>.5f && Shader.GetGlobalFloat("_Mw2Infrared")<.5f;
            foreach(var p in parts)
            {
                if(p.Visual==null)continue;
                bool visible=on && p.Source!=null && p.Source.enabled && !p.Source.forceRenderingOff && p.Source.gameObject.activeInHierarchy;
                p.Visual.enabled=visible;
                if(p.Source==null)continue;
                // Target-window rendering and damage effects may reset property blocks.
                p.Source.GetPropertyBlock(block);block.SetFloat(HideId,1);p.Source.SetPropertyBlock(block);block.Clear();
                p.Visual.transform.SetPositionAndRotation(p.Source.transform.position,p.Source.transform.rotation);
                p.Visual.transform.localScale=p.Source.transform.lossyScale;
                p.Visual.gameObject.layer=p.Source.gameObject.layer;
            }
        }
        internal static bool HasVisualSurface(Collider source) => source!=null && Mw2Remaster.Enabled && Mw2Remaster.PantherGeometry &&
            surfaces.TryGetValue(source,out var binding) && binding.Owner!=null && binding.Owner.isActiveAndEnabled &&
            binding.Source!=null && binding.Source.enabled && binding.Source.gameObject.activeInHierarchy;
        internal static bool VisualSurface(Collider source,Ray ray,float length,out Mesh mesh,out Transform pose,out Vector3 point,out Vector3 normal)
        {
            mesh=null;pose=null;point=normal=Vector3.zero;
            if(!HasVisualSurface(source) || !surfaces.TryGetValue(source,out var b) || b.Visual==null) return false;
            pose=b.Visual.transform;pose.SetPositionAndRotation(b.Source.transform.position,b.Source.transform.rotation);pose.localScale=b.Source.transform.lossyScale;
            mesh=b.Filter.sharedMesh;var vertices=mesh.vertices;var triangles=mesh.triangles;
            var inverse=pose.worldToLocalMatrix;Vector3 origin=inverse.MultiplyPoint3x4(ray.origin),direction=inverse.MultiplyVector(ray.direction);
            float best=length;bool found=false;Vector3 localNormal=Vector3.zero;
            for(int i=0;i<triangles.Length;i+=3)
            {
                var v0=vertices[triangles[i]];var e1=vertices[triangles[i+1]]-v0;var e2=vertices[triangles[i+2]]-v0;
                var h=Vector3.Cross(direction,e2);float det=Vector3.Dot(e1,h);if(Mathf.Abs(det)<1e-8f)continue;
                float r=1/det;var s=origin-v0;float u=r*Vector3.Dot(s,h);if(u<0 || u>1)continue;
                var q=Vector3.Cross(s,e1);float v=r*Vector3.Dot(direction,q);if(v<0 || u+v>1)continue;
                float t=r*Vector3.Dot(e2,q);if(t<0 || t>=best)continue;
                best=t;localNormal=Vector3.Cross(e1,e2).normalized;found=true;
            }
            if(!found)return false;
            point=ray.GetPoint(best);normal=inverse.transpose.MultiplyVector(localNormal).normalized;
            if(Vector3.Dot(normal,ray.direction)>0)normal=-normal;
            return true;
        }
        void OnDestroy()
        {
            foreach(var p in parts)
            {
                if(!ReferenceEquals(p.Collider,null))surfaces.Remove(p.Collider);
                if(p.Source!=null) {p.Source.GetPropertyBlock(block);block.SetFloat(HideId,0);p.Source.SetPropertyBlock(block);block.Clear();}
                if(p.Filter!=null)Destroy(p.Filter.sharedMesh);
                foreach(var material in p.Materials)if(material!=null)Destroy(material);
            }
            if(atlasKey==null || --atlasOwners[atlasKey]==0)
            {
                foreach(var texture in atlases)if(texture!=null)Destroy(texture);
                if(atlasKey!=null) {atlasOwners.Remove(atlasKey);sharedAtlases.Remove(atlasKey);}
            }
            if(visualRoot!=null)Destroy(visualRoot);
        }
    }
}

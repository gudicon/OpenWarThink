using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace MW2
{
    // Authored masks in original 64-pixel CEL coordinates. No colour samples are used.
    internal sealed class Mw2MechMaterialProfile
    {
        Dictionary<string,object> patterns, templates;
        readonly Dictionary<string,(Color[] normal,Color[] surface)> cache = new();

        internal static Mw2MechMaterialProfile Load()
        {
            string path=Mw2Mods.Resolve("graphics/mechs/profiles/panther.json");
            if(path==null) return null;
            try
            {
                var root=Formats.MiniJson.Parse(File.ReadAllText(path)) as Dictionary<string,object>;
                if(root==null || (root.TryGetValue("enabled",out var on) && on is bool enabled && !enabled)) return null;
                return new Mw2MechMaterialProfile {patterns=(Dictionary<string,object>)root["patterns"],
                    templates=(Dictionary<string,object>)root["templates"]};
            }
            catch(Exception e) when(e is IOException || e is Formats.MiniJson.Error || e is InvalidCastException || e is KeyNotFoundException)
            { Debug.LogWarning("MW2 mech profile: "+e.Message); return null; }
        }

        internal bool Maps(string texture, out Color[] normals, out Color[] surfaces)
        {
            normals=surfaces=null;
            if(string.IsNullOrEmpty(texture)) return false;
            string template=null;
            foreach(var pattern in patterns)
            {
                int star=pattern.Key.IndexOf('*');
                bool match=star<0 ? string.Equals(texture,pattern.Key,StringComparison.OrdinalIgnoreCase) :
                    texture.StartsWith(pattern.Key.Substring(0,star),StringComparison.OrdinalIgnoreCase) &&
                    texture.EndsWith(pattern.Key.Substring(star+1),StringComparison.OrdinalIgnoreCase);
                if(match) { template=pattern.Value as string; break; }
            }
            if(template==null || !templates.TryGetValue(template,out var value) || !(value is Dictionary<string,object> data)) return false;
            if(!cache.TryGetValue(template,out var maps))
            { maps=Build(data); cache.Add(template,maps); }
            normals=maps.normal; surfaces=maps.surface; return true;
        }

        static float Number(Dictionary<string,object> d,string key,float fallback) =>
            d.TryGetValue(key,out var value) && value is double n ? (float)n : fallback;
        static List<object> List(Dictionary<string,object> d,string key) =>
            d.TryGetValue(key,out var value) && value is List<object> list ? list : new List<object>();
        static float F(object value)=>(float)(double)value;
        static Vector2 Point(object value) {var a=(List<object>)value; return new Vector2(F(a[0]),F(a[1]));}
        static float Segment(Vector2 p,Vector2 a,Vector2 b)
        {var v=b-a; return (p-a-v*Mathf.Clamp01(Vector2.Dot(p-a,v)/Mathf.Max(v.sqrMagnitude,.0001f))).magnitude;}
        static float Gaussian(float distance,float width)=>Mathf.Exp(-distance*distance/(width*width));

        static (Color[] normal,Color[] surface) Build(Dictionary<string,object> data)
        {
            const int size=128;
            var heights=new float[size*size]; var normals=new Color[heights.Length]; var surfaces=new Color[heights.Length];
            var grooves=List(data,"grooves"); var bolts=List(data,"bolts"); var slots=List(data,"slots"); var rings=List(data,"rings");
            float roughness=Number(data,"roughness",.68f), metallic=Number(data,"metallic",.025f);
            for(int y=0;y<size;y++) for(int x=0;x<size;x++)
            {
                var p=new Vector2((x+.5f)*.5f,(size-y-.5f)*.5f);
                float groove=0,bolt=0,cavity=0,ring=0;
                foreach(List<object> path in grooves)
                    for(int i=1;i<path.Count;i++) groove=Mathf.Max(groove,Gaussian(Segment(p,Point(path[i-1]),Point(path[i])),.55f));
                foreach(List<object> b in bolts)
                    bolt=Mathf.Max(bolt,Gaussian(Vector2.Distance(p,new Vector2(F(b[0]),F(b[1]))),F(b[2])));
                foreach(List<object> slot in slots)
                {
                    var delta=p-new Vector2(F(slot[0]),F(slot[1]));
                    float q=new Vector2(delta.x/F(slot[2]),delta.y/F(slot[3])).magnitude;
                    cavity=Mathf.Max(cavity,1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.8f,1.1f,q)));
                }
                foreach(List<object> r in rings)
                    ring=Mathf.Max(ring,Gaussian(Mathf.Abs(Vector2.Distance(p,new Vector2(F(r[0]),F(r[1])))-F(r[2])),F(r[3])));
                int at=y*size+x;
                heights[at]=bolt*.12f+ring*.08f-groove*.16f-cavity*.10f;
                float exposed=Mathf.Max(bolt,ring);
                float rough=Mathf.Clamp(roughness+groove*.12f+cavity*.18f-exposed*.20f,.22f,.94f);
                float metal=Mathf.Lerp(metallic,.72f,exposed)*(1-cavity*.85f);
                float ao=1-groove*.12f-cavity*.22f;
                surfaces[at]=new Color(rough,ao,metal,1);
            }
            for(int y=0;y<size;y++) for(int x=0;x<size;x++)
            {
                // Clamp at original CEL edges: a tile boundary is not a physical panel seam.
                float dx=heights[y*size+Mathf.Min(x+1,size-1)]-heights[y*size+Mathf.Max(x-1,0)];
                float dy=heights[Mathf.Min(y+1,size-1)*size+x]-heights[Mathf.Max(y-1,0)*size+x];
                var n=new Vector3(-dx,-dy,1).normalized;
                normals[y*size+x]=new Color(n.x*.5f+.5f,n.y*.5f+.5f,n.z*.5f+.5f,1);
            }
            return (normals,surfaces);
        }
    }
}

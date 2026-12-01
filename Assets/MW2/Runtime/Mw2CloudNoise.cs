using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace MW2
{
    /// <summary>Deterministic periodic gradient Perlin FBM, cellular F1 and divergence-free curl of a vector potential.
    /// Generated once per host lifetime; never samples UnityEngine.Random or loads photography.</summary>
    internal sealed class Mw2CloudNoise
    {
        internal Texture3D Shape, Detail, Curl;
        internal Texture2D Weather;
        internal static int Generations;
        static uint Hash(int x,int y,int z,int period)
        {
            unchecked
            {
                x=(x%period+period)%period; y=(y%period+period)%period; z=(z%period+period)%period;
                uint h=(uint)x*1597334677u^(uint)y*3812015801u^(uint)z*2798796415u;
                h=(h^(h>>16))*2246822519u; h=(h^(h>>13))*3266489917u; return h^(h>>16);
            }
        }
        static float Unit(uint h) => (h&0xffffff)/16777215f;
        static float Fade(float t)=>t*t*t*(t*(t*6-15)+10);
        static float Gradient(uint h,float x,float y,float z)
        {
            int k=(int)(h&15); float u=k<8?x:y, v=k<4?y:k==12||k==14?x:z;
            return ((k&1)==0?u:-u)+((k&2)==0?v:-v);
        }
        internal static float Perlin(float x,float y,float z,int period)
        {
            int ix=Mathf.FloorToInt(x),iy=Mathf.FloorToInt(y),iz=Mathf.FloorToInt(z);
            x-=ix; y-=iy; z-=iz;
            float u=Fade(x),v=Fade(y),w=Fade(z);
            return Mathf.Lerp(Mathf.Lerp(Mathf.Lerp(Gradient(Hash(ix,iy,iz,period),x,y,z),Gradient(Hash(ix+1,iy,iz,period),x-1,y,z),u),
                Mathf.Lerp(Gradient(Hash(ix,iy+1,iz,period),x,y-1,z),Gradient(Hash(ix+1,iy+1,iz,period),x-1,y-1,z),u),v),
                Mathf.Lerp(Mathf.Lerp(Gradient(Hash(ix,iy,iz+1,period),x,y,z-1),Gradient(Hash(ix+1,iy,iz+1,period),x-1,y,z-1),u),
                Mathf.Lerp(Gradient(Hash(ix,iy+1,iz+1,period),x,y-1,z-1),Gradient(Hash(ix+1,iy+1,iz+1,period),x-1,y-1,z-1),u),v),w);
        }
        static float Fbm(float x,float y,float z,int frequency,int octaves)
        {
            float sum=0,weight=0,amplitude=1;
            for(int i=0;i<octaves;i++) { sum+=Perlin(x*frequency,y*frequency,z*frequency,frequency)*amplitude; weight+=amplitude; amplitude*=.5f; frequency*=2; }
            return Mathf.Clamp01(.5f+sum/weight*.85f);
        }
        static float Worley(float x,float y,float z,int n)
        {
            x*=n; y*=n; z*=n; int ix=Mathf.FloorToInt(x),iy=Mathf.FloorToInt(y),iz=Mathf.FloorToInt(z); float nearest=4;
            for(int dz=-1;dz<=1;dz++) for(int dy=-1;dy<=1;dy++) for(int dx=-1;dx<=1;dx++)
            {
                int cx=ix+dx,cy=iy+dy,cz=iz+dz; uint h=Hash(cx,cy,cz,n);
                float fx=cx+Unit(h)-x,fy=cy+Unit(h*1664525u+1013904223u)-y,fz=cz+Unit(h*22695477u+1)-z;
                nearest=Mathf.Min(nearest,fx*fx+fy*fy+fz*fz);
            }
            return Mathf.Clamp01(1-Mathf.Sqrt(nearest));
        }
        static Vector3 Potential(Vector3 p)=>new Vector3(Perlin(p.x,p.y,p.z,4),Perlin(p.x+17.3f,p.y+9.2f,p.z+3.7f,4),Perlin(p.x+5.1f,p.y+13.8f,p.z+21.6f,4));
        static Vector3 CurlAt(Vector3 p)
        {
            const float e=.025f;
            Vector3 dx=(Potential(p+Vector3.right*e)-Potential(p-Vector3.right*e))/(2*e);
            Vector3 dy=(Potential(p+Vector3.up*e)-Potential(p-Vector3.up*e))/(2*e);
            Vector3 dz=(Potential(p+Vector3.forward*e)-Potential(p-Vector3.forward*e))/(2*e);
            return new Vector3(dy.z-dz.y,dz.x-dx.z,dx.y-dy.x)*.2f;
        }
        static Texture3D Volume(int size,string name,System.Func<float,float,float,Color> sample)
        {
            var pixels=new Color32[size*size*size];
            // Texture CPU generation can run in parallel: no Unity object API is touched inside the workers.
            System.Threading.Tasks.Parallel.For(0,size,z=>
            { for(int y=0;y<size;y++) for(int x=0;x<size;x++) pixels[x+size*(y+size*z)]=sample((x+.5f)/size,(y+.5f)/size,(z+.5f)/size); });
            var t=new Texture3D(size,size,size,GraphicsFormat.R8G8B8A8_UNorm,TextureCreationFlags.MipChain)
            { name=name,filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Repeat,hideFlags=HideFlags.DontSave };
            t.SetPixels32(pixels); t.Apply(true,true); return t;
        }
        internal Mw2CloudNoise()
        {
            Shape=Volume(128,"Cloud Perlin-Worley RGBA",(x,y,z)=>new Color(Fbm(x,y,z,4,4),Worley(x,y,z,4),Worley(x,y,z,8),Worley(x,y,z,16)));
            Detail=Volume(64,"Cloud cellular erosion FBM",(x,y,z)=>new Color(Worley(x,y,z,4),Worley(x,y,z,8),Worley(x,y,z,16),1));
            Curl=Volume(32,"Cloud curl vector potential",(x,y,z)=>{var c=CurlAt(new Vector3(x,y,z)*4);return new Color(c.x*.5f+.5f,c.y*.5f+.5f,c.z*.5f+.5f,1);});
            const int size=256; var pixels=new Color32[size*size];
            for(int y=0;y<size;y++) for(int x=0;x<size;x++)
            {
                float u=(x+.5f)/size,v=(y+.5f)/size;
                pixels[x+size*y]=new Color(Fbm(u,.137f,v,2,5),Fbm(u+.31f,.617f,v+.27f,4,3),Fbm(u+.71f,.827f,v+.43f,4,4),Fbm(u+.23f,.371f,v+.79f,2,4));
            }
            Weather=new Texture2D(size,size,TextureFormat.RGBA32,true,true)
            { name="Cloud coverage-type-front-depth weather map",filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Repeat,hideFlags=HideFlags.DontSave };
            Weather.SetPixels32(pixels); Weather.Apply(true,true); Generations++;
        }
        internal void Dispose()
        { Object.Destroy(Shape); Object.Destroy(Detail); Object.Destroy(Curl); Object.Destroy(Weather); }
    }
}

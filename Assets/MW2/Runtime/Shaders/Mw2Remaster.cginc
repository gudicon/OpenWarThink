#ifndef MW2_REMASTER_INCLUDED
#define MW2_REMASTER_INCLUDED
float _Mw2HideMountains;
sampler2D _Mw2MountainPanorama;
float _Mw2MountainPanoramaEnabled;
float4 _Mw2RemasterTerrain, _Mw2TerrainTint, _Mw2TerrainStrength;
float _Mw2SceneryProjection;
float4 _Mw2MapPbr;
float _Mw2MapStructure, _Mw2MapNatural, _Mw2MapBase, _Mw2MapBlendMetres;
float _Mw2MapRockMetres, _Mw2FacadeEnabled, _Mw2FacadeLayer, _Mw2MapIndustrialMetres;
float _Mw2FacadeProjection, _Mw2FacadeTerrain, _Mw2FacadePreserve, _Mw2FacadeFrost, _Mw2FacadeMetres;
float _Mw2FacadeVariation, _Mw2FacadeContrast;
UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_Mw2FacadeAlbedo);
UNITY_DECLARE_TEX2DARRAY(_Mw2FacadeNormal);
UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_Mw2FacadeSurface);

float2 Mw2FacadeUv(float2 uv,float3 position,float3 normal)
{
    float3 dx=ddx(position),dy=ddy(position),face=cross(dx,dy);
    float2 ux=ddx(uv),uy=ddy(uv);
    float area=max(dot(face,face),1e-12);
    float3 uGradient=(cross(dy,face)*ux.x+cross(face,dx)*uy.x)/area;
    float3 vGradient=(cross(dy,face)*ux.y+cross(face,dx)*uy.y)/area;
    float a=dot(uGradient,uGradient),b=dot(uGradient,vGradient),c=dot(vGradient,vGradient);
    float distortion=max(0,a*c-b*b)/max((a+c)*(a+c),1e-20);
    if (_Mw2FacadeProjection > .5 || distortion < .000024)
    {
        // Choose the geometric face axis, not the interpolated shading normal:
        // a smoothed corner must not twist the texture projection across a flat polygon.
        float3 axis=abs(normalize(face));
        uv=axis.y>=max(axis.x,axis.z) ? position.xz : axis.x>=axis.z ? position.zy : position.xy;
        uv/=max(_Mw2FacadeMetres>0 ? _Mw2FacadeMetres : _Mw2MapIndustrialMetres,1);
        return _Mw2FacadeVariation>.5 ? uv : 1-abs(frac(uv*.5)*2-1);
    }
    // Original CEL faces frequently run V down the wall. Keep the new authored image upright.
    if (vGradient.y < -length(vGradient)*.1) uv.y=-uv.y;
    return uv;
}

// Plain steel uses two offset scales in every PBR channel. Their combined pattern
// does not repeat on the small square lattice of the original mirrored tile.
float3 Mw2FacadeRead(float2 uv,float layer,int channel)
{
    float2 other=uv*.371+float2(7.13,2.71);
    float2 signA=-sign(frac(uv*.5)*2-1),signB=-sign(frac(other*.5)*2-1);
    if(_Mw2FacadeVariation>.5)
    {
        uv=1-abs(frac(uv*.5)*2-1);
        other=1-abs(frac(other*.5)*2-1);
    }
    float3 a,b;
    if(channel==0)
    {
        a=UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_Mw2FacadeAlbedo,_Mw2FacadeNormal,float3(uv,layer)).rgb;
        if(_Mw2FacadeVariation<.5) return a;
        b=UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_Mw2FacadeAlbedo,_Mw2FacadeNormal,float3(other,layer)).rgb;
    }
    else if(channel==1)
    {
        a=UNITY_SAMPLE_TEX2DARRAY(_Mw2FacadeNormal,float3(uv,layer)).rgb;
        if(_Mw2FacadeVariation<.5) return a;
        b=UNITY_SAMPLE_TEX2DARRAY(_Mw2FacadeNormal,float3(other,layer)).rgb;
        a.xy=.5+(a.xy-.5)*signA;
        b.xy=.5+(b.xy-.5)*signB*.371;
    }
    else
    {
        a=UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_Mw2FacadeSurface,_Mw2FacadeNormal,float3(uv,layer)).rgb;
        if(_Mw2FacadeVariation<.5) return a;
        b=UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_Mw2FacadeSurface,_Mw2FacadeNormal,float3(other,layer)).rgb;
    }
    return (a+b)*.5;
}

// Some original scenery faces collapse one UV axis. Recover a surface mapping
// only for those faces; units and the original renderer keep their authored UVs.
#ifdef MW2_PALETTE_INCLUDED
float2 Mw2SceneryOffset(float2 cell)
{
    return frac(sin(float2(dot(cell,float2(127.1,311.7)),
        dot(cell,float2(269.5,183.3)))) * 43758.5453);
}

float2 Mw2SceneryUv(float2 uv)
{
    // Original CEL edges are not seamless. Mirroring keeps sample coordinates
    // continuous instead of exposing a border each time a coordinate wraps.
    return 1 - abs(frac(uv * .5) * 2 - 1);
}

float4 Mw2ScenerySample(sampler2D source, float4 texel, float2 uv, float2 footprintX, float2 footprintY)
{
    // Filter after mirroring each sample; filtering a wrapped coordinate can
    // otherwise pull the opposite CEL edge into a thin grid line.
    float2 lo = texel.xy * .5, hi = 1 - lo;
    if (_Mw2TexSamples < 1.5)
        return Mw2SampleBilinear(source,texel,clamp(Mw2SceneryUv(uv),lo,hi));
    float2 dx = footprintX * .25, dy = footprintY * .25;
    return (Mw2SampleBilinear(source,texel,clamp(Mw2SceneryUv(uv-dx-dy),lo,hi))
          + Mw2SampleBilinear(source,texel,clamp(Mw2SceneryUv(uv+dx-dy),lo,hi))
          + Mw2SampleBilinear(source,texel,clamp(Mw2SceneryUv(uv-dx+dy),lo,hi))
          + Mw2SampleBilinear(source,texel,clamp(Mw2SceneryUv(uv+dx+dy),lo,hi))) * .25;
}

float4 Mw2SceneryPatch(sampler2D source, float4 texel, float2 uv)
{
    float2 footprintX = ddx(uv), footprintY = ddy(uv);
    // Blend independently offset samples on a triangular lattice. Shared lattice
    // vertices use the same offset, so adjacent patches meet without square seams.
    float2 skew = float2(uv.x - uv.y * .57735027, uv.y * 1.15470054);
    float2 cell = floor(skew), f = frac(skew);
    float2 a, b, c;
    float3 weights;
    if (f.x + f.y < 1)
    {
        a = cell; b = cell + float2(1,0); c = cell + float2(0,1);
        weights = float3(1-f.x-f.y, f.x, f.y);
    }
    else
    {
        a = cell + 1; b = cell + float2(0,1); c = cell + float2(1,0);
        weights = float3(f.x+f.y-1, 1-f.x, 1-f.y);
    }
    weights *= weights;
    weights /= max(dot(weights,1),.0001);
    float4 detail = Mw2ScenerySample(source,texel,uv + Mw2SceneryOffset(a),footprintX,footprintY) * weights.x
                  + Mw2ScenerySample(source,texel,uv + Mw2SceneryOffset(b),footprintX,footprintY) * weights.y
                  + Mw2ScenerySample(source,texel,uv + Mw2SceneryOffset(c),footprintX,footprintY) * weights.z;
    // A larger, rotated layer breaks up the remaining repeated small-scale motif.
    float2 macro = float2(uv.x*.137-uv.y*.109, uv.x*.109+uv.y*.137) + float2(.37,.61);
    return lerp(detail,Mw2ScenerySample(source,texel,macro,ddx(macro),ddy(macro)),.22);
}

float4 Mw2SceneryTexture(sampler2D source, float4 texel, float2 uv,
    float3 worldPos, float3 normal, float2 enhanced, float unlit, float shadeFull)
{
    float4 original = Mw2SampleMain(source, texel, uv);
    if (_Mw2MapPbr.x > .5 && _Mw2MapStructure > .5 && _Mw2Infrared < .5 && unlit < .5 && shadeFull < .5)
    {
        if (_Mw2FacadePreserve > .5) return original;
        if (_Mw2FacadeEnabled > .5 && _Mw2FacadeLayer > .5)
        {
            float3 color=Mw2FacadeRead(Mw2FacadeUv(uv,worldPos,normal),_Mw2FacadeLayer-1,0);
            if(_Mw2FacadeVariation>.5) color=lerp(float3(.25,.26,.27),color,_Mw2FacadeContrast);
            color=lerp(color,color*.35+float3(.55,.65,.78),_Mw2FacadeFrost);
            return float4(color*_Mw2ModernFade.x,original.a);
        }
        // Average a 2x2 source footprint to remove palette checkerboard dither.
        // Keep the original UVs and opacity: windows, floors and cutouts retain their layout.
        float2 d = texel.xy * .5;
        float3 clean = (Mw2SampleBilinear(source,texel,uv-d).rgb +
            Mw2SampleBilinear(source,texel,uv+d).rgb +
            Mw2SampleBilinear(source,texel,uv+float2(d.x,-d.y)).rgb +
            Mw2SampleBilinear(source,texel,uv+float2(-d.x,d.y)).rgb) * .25;
        return float4(clean,original.a);
    }
    if (_Mw2RemasterTerrain.x < .5 || _Mw2Infrared > .5 || unlit > .5 || shadeFull > .5 ||
        (((int)(enhanced.y + .5)) & 0x100) != 0) return original;
    float3 dx = ddx(worldPos), dy = ddy(worldPos);
    float2 ux = ddx(uv), uy = ddy(uv);
    float3 face = cross(dx, dy);
    float area2 = dot(face, face);
    if (area2 < 1e-16) return original;
    float3 tangentX = cross(dy, face) / area2;
    float3 tangentY = cross(face, dx) / area2;
    float3 gradientU = tangentX * ux.x + tangentY * uy.x;
    float3 gradientV = tangentX * ux.y + tangentY * uy.y;
    float a = dot(gradientU, gradientU), b = dot(gradientU, gradientV), c = dot(gradientV, gradientV);
    float distortion = max(0, a * c - b * b) / max((a + c) * (a + c), 1e-20);
    if (_Mw2SceneryProjection < .5 && distortion > .00024) return original; // unmarked scenery: about 64:1 UV stretch
    float3 weights = pow(abs(normalize(normal)), 4);
    weights /= max(dot(weights, 1), .0001);
    float3 p = worldPos / 16;
    float4 projected = 0;
    if (weights.x > .0001) projected += Mw2SceneryPatch(source, texel, p.zy) * weights.x;
    if (weights.y > .0001) projected += Mw2SceneryPatch(source, texel, p.xz) * weights.y;
    if (weights.z > .0001) projected += Mw2SceneryPatch(source, texel, p.xy) * weights.z;
    return projected;
}
#endif
float4 Mw2MountainBackdrop(float3 worldPos)
{
    float3 ray = normalize(worldPos - _WorldSpaceCameraPos);
    // The panorama ends at the horizon. Sampling its clamped bottom row below
    // that line creates a vertically streaked wall, especially in elevated views.
    // Let the ground backdrop already drawn underneath cover those directions.
    clip(ray.y);
    // Cylindrical angular coordinates bypass the original 128px UV artwork and its jagged cutout.
    float u = frac(atan2(ray.x,ray.z) / 3.14159265 + .5);
    float v = saturate(atan2(ray.y,length(ray.xz)) / .24);
    float4 mountain = tex2D(_Mw2MountainPanorama,float2(u,v));
    // Distant ranges occupy a low angular band. Compress contrast through air, strongest at the horizon.
    float desert = step(1.5,_Mw2TerrainTint.w) * (1-step(2.5,_Mw2TerrainTint.w));
    float luminance = dot(mountain.rgb,float3(.2126,.7152,.0722));
    float3 desertRock = lerp(float3(.28,.145,.075),float3(.69,.47,.29),saturate(luminance));
    mountain.rgb = lerp(mountain.rgb,desertRock,desert);
    float haze = lerp(.72,.47,saturate(ray.y/.17));
    float3 air = lerp(_Mw2FogColor.rgb,float3(.64,.53,.43),desert*.45);
    mountain.rgb = lerp(mountain.rgb,air,haze) * _Mw2ModernFade.x;
    return mountain;
}
float4 _Mw2RemasterGlass, _Mw2RemasterGlassTint;
UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_Mw2TerrainAlbedo);
UNITY_DECLARE_TEX2DARRAY(_Mw2TerrainNormal);
UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_Mw2TerrainSurface);

// Map-only PBR; scenery renderers opt in through a property block.
UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_Mw2MapAlbedo);
UNITY_DECLARE_TEX2DARRAY(_Mw2MapNormal);
UNITY_DECLARE_TEX2DARRAY_NOSAMPLER(_Mw2MapSurface);
void Mw2MapMaterial(float3 position, float2 sourceUv, float shadeFull, inout float3 albedo, inout float3 n, inout float4 surface)
{
    if (_Mw2MapPbr.x < .5 || _Mw2MapStructure < .5 || shadeFull > .5 || _Mw2Infrared > .5) return;
    if (_Mw2FacadePreserve > .5 || _Mw2FacadeTerrain > .5) return;
    if (_Mw2FacadeEnabled > .5 && _Mw2FacadeLayer > .5)
    {
        sourceUv=Mw2FacadeUv(sourceUv,position,n);
        float3 coords = float3(sourceUv,_Mw2FacadeLayer-1);
        float3 map = Mw2FacadeRead(sourceUv,coords.z,1)*2-1;
        float3 dp1=ddx(position), dp2=ddy(position);
        float2 duv1=ddx(sourceUv), duv2=ddy(sourceUv);
        float3 p2=cross(dp2,n), p1=cross(n,dp1);
        float3 t=p2*duv1.x+p1*duv2.x, b=p2*duv1.y+p1*duv2.y;
        float scale=rsqrt(max(max(dot(t,t),dot(b,b)),1e-12));
        float reliefScale=_Mw2FacadeMetres>0 ? min(1,4/_Mw2FacadeMetres) : 1;
        n=normalize(n*map.z+(t*map.x+b*map.y)*scale*.6*reliefScale);
        float3 maps=Mw2FacadeRead(sourceUv,coords.z,2);
        surface=float4(maps.r,maps.g,1,maps.b);
        return;
    }
    // Dominant-axis surface mapping has a consistent physical scale, including collapsed UV faces.
    float3 a = abs(n);
    float3 tangent, bitangent;
    float2 uv;
    float layer = 0;
    if (a.y >= max(a.x,a.z))
    {
        tangent = float3(1,0,0); bitangent = float3(0,0,-sign(n.y));
        uv = float2(position.x,-position.z*sign(n.y)); layer = step(.5,n.y);
    }
    else if (a.x >= a.z)
    {
        tangent = float3(0,0,-sign(n.x)); bitangent = float3(0,1,0);
        uv = float2(-position.z*sign(n.x),position.y);
    }
    else
    {
        tangent = float3(sign(n.z),0,0); bitangent = float3(0,1,0);
        uv = float2(position.x*sign(n.z),position.y);
    }
    uv /= _Mw2MapPbr.y;
    float3 color = UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_Mw2MapAlbedo,_Mw2MapNormal,float3(uv,layer)).rgb;
    // Preserve facade artwork. Only neutral microdetail modulates the original colour.
    float detail = dot(color,float3(.2126,.7152,.0722));
    albedo *= lerp(1,clamp(detail / (layer > .5 ? .31 : .47),.65,1.35),_Mw2MapPbr.w);
    float3 map = UNITY_SAMPLE_TEX2DARRAY(_Mw2MapNormal,float3(uv,layer)).xyz*2-1;
    n = normalize(n*max(map.z,.2)+(tangent*map.x+bitangent*map.y)*_Mw2MapPbr.z);
    float3 pbr = UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_Mw2MapSurface,_Mw2MapNormal,float3(uv,layer)).rgb;
    // Facade glass stays dark in albedo and smoother than masonry. This luminance
    // estimate preserves existing windows without claiming an authored window mask.
    float window = 0; // Untextured palette geometry is masonry/metal, not a glass mask.
    surface = float4(lerp(pbr.r,0,window),lerp(pbr.g,.22,window*.8),1,pbr.b);
}

float Mw2MaterialNoise(float2 p)
{
    float2 cell = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
    float4 h = frac(sin(float4(dot(cell, float2(127.1,311.7)), dot(cell+float2(1,0),float2(127.1,311.7)),
        dot(cell+float2(0,1),float2(127.1,311.7)), dot(cell+1,float2(127.1,311.7)))) * 43758.5453);
    return lerp(lerp(h.x,h.y,f.x),lerp(h.z,h.w,f.x),f.y);
}

float _Mw2TerrainTextureSize, _Mw2MapCliffLayer;
float3 Mw2TerrainTap(float2 uv,float layer,int channel,float lod)
{
    float2 mirrorSign=-sign(frac(uv*.5)*2-1);
    uv=clamp(1-abs(frac(uv*.5)*2-1),.0005,.9995);
    if(channel==0) return UNITY_SAMPLE_TEX2DARRAY_SAMPLER_LOD(_Mw2TerrainAlbedo,_Mw2TerrainNormal,float3(uv,layer),lod).rgb;
    if(channel==2) return UNITY_SAMPLE_TEX2DARRAY_SAMPLER_LOD(_Mw2TerrainSurface,_Mw2TerrainNormal,float3(uv,layer),lod).rgb;
    float3 map=UNITY_SAMPLE_TEX2DARRAY_LOD(_Mw2TerrainNormal,float3(uv,layer),lod).rgb;
    map.xy=.5+(map.xy-.5)*mirrorSign;
    return map;
}
float3 Mw2TerrainRead(float2 uv,float layer,int channel)
{
    // Derivatives come from the continuous mapping, never the randomized offsets.
    float size=max(_Mw2TerrainTextureSize,512);
    float2 dx=ddx(uv)*size,dy=ddy(uv)*size;
    float lod=max(0,.5*log2(max(max(dot(dx,dx),dot(dy,dy)),1)));
    float2 skew=float2(uv.x-uv.y*.57735027,uv.y*1.15470054);
    float2 cell=floor(skew),f=frac(skew),a,b,c;float3 w;
    if(f.x+f.y<1) {a=cell;b=cell+float2(1,0);c=cell+float2(0,1);w=float3(1-f.x-f.y,f.x,f.y);}
    else {a=cell+1;b=cell+float2(0,1);c=cell+float2(1,0);w=float3(f.x+f.y-1,1-f.x,1-f.y);}
    w*=w;w/=max(dot(w,1),.0001);
    float2 oa=frac(sin(float2(dot(a,float2(127.1,311.7)),dot(a,float2(269.5,183.3))))*43758.5453)*5;
    float2 ob=frac(sin(float2(dot(b,float2(127.1,311.7)),dot(b,float2(269.5,183.3))))*43758.5453)*5;
    float2 oc=frac(sin(float2(dot(c,float2(127.1,311.7)),dot(c,float2(269.5,183.3))))*43758.5453)*5;
    return Mw2TerrainTap(uv+oa,layer,channel,lod)*w.x+Mw2TerrainTap(uv+ob,layer,channel,lod)*w.y+Mw2TerrainTap(uv+oc,layer,channel,lod)*w.z;
}

void Mw2TerrainMaterial(float3 worldPos, float distance, inout float3 albedo, inout float3 n, inout float4 surface)
{
    if (_Mw2RemasterTerrain.x < .5) return;
    float2 uv = worldPos.xz / _Mw2RemasterTerrain.y;
    float2 alternate = float2(uv.x*.358-uv.y*.736, uv.x*.736+uv.y*.358) + float2(.37,.19);
    float weight = .25 + .5 * Mw2MaterialNoise(worldPos.xz / 17);
    float layer = _Mw2TerrainTint.w;
    float farBlend = smoothstep(_Mw2RemasterTerrain.w * .35, _Mw2RemasterTerrain.w * 1.8, distance);
    float3 nearColor,farColor,pbr,map;
    if(_Mw2MapPbr.x>.5)
    {
        nearColor=Mw2TerrainRead(uv,layer,0);
        farColor=Mw2TerrainRead(worldPos.xz/_Mw2RemasterTerrain.z,layer,0);
        pbr=Mw2TerrainRead(uv,layer,2);
        map=Mw2TerrainRead(uv,layer,1)*2-1;
    }
    else
    {
        nearColor=lerp(UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_Mw2TerrainAlbedo,_Mw2TerrainNormal,float3(uv,layer)).rgb,
            UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_Mw2TerrainAlbedo,_Mw2TerrainNormal,float3(alternate,layer)).rgb,weight);
        farColor=UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_Mw2TerrainAlbedo,_Mw2TerrainNormal,float3(worldPos.xz/_Mw2RemasterTerrain.z,layer)).rgb;
        pbr=UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_Mw2TerrainSurface,_Mw2TerrainNormal,float3(uv,layer)).rgb;
        map=UNITY_SAMPLE_TEX2DARRAY(_Mw2TerrainNormal,float3(uv,layer)).rgb*2-1;
    }
    float3 paint = lerp(nearColor, farColor, farBlend);
    // Keep the original biome's broad hue; avoid propagating its blurred baked surface pattern.
    float3 tint = lerp(1, _Mw2TerrainTint.rgb / max(max(_Mw2TerrainTint.r,_Mw2TerrainTint.g),max(_Mw2TerrainTint.b,.05)), .2);
    albedo = lerp(albedo, paint * tint * _Mw2ModernFade.x, _Mw2TerrainStrength.x);
    surface = float4(pbr.r, pbr.g, 1, pbr.b);
    n = normalize(n + float3(map.x,0,map.y) * _Mw2TerrainStrength.y * (1-farBlend*.85));
}

void Mw2NaturalMaterial(float3 position, float distance, float shadeFull,
    inout float3 albedo, inout float3 n, inout float4 surface)
{
    if (_Mw2MapPbr.x < .5 || shadeFull > .5 || _Mw2Infrared > .5 || _Mw2FacadePreserve > .5) return;
    if (_Mw2MapNatural < .5 && _Mw2FacadeTerrain > .5 && _Mw2FacadeTerrain < 1.5 && _Mw2MapStructure > .5)
    { Mw2TerrainMaterial(position,distance,albedo,n,surface); return; }
    if (_Mw2MapNatural < .5 && _Mw2FacadeTerrain < 1.5) return;
    float3 groundColor = albedo, groundNormal = float3(0,1,0);
    float4 groundSurface = surface;
    Mw2TerrainMaterial(position,distance,groundColor,groundNormal,groundSurface);
    float h = max(0,position.y-_Mw2MapBase);
    float breakup = lerp(.65,1.35,Mw2MaterialNoise(position.xz/3));
    float rockWeight = smoothstep(0,_Mw2MapBlendMetres,h*breakup);
    float3 face = normalize(n);
    float3 weights = pow(abs(face),4); weights /= max(dot(weights,1),.0001);
    float3 rockColor = 0, rockNormal = 0, rockSurface = 0;
    // World-space triplanar rock avoids stretched cliff UVs.
    for (int axis=0; axis<3; axis++)
    {
        float2 uv = axis==0 ? position.zy : axis==1 ? position.xz : position.xy;
        uv /= max(_Mw2MapRockMetres,2);
        float2 secondary = float2(uv.x*.689-uv.y*.724,uv.x*.724+uv.y*.689)+float2(.31,.67);
        // Mirrored coordinates make non-periodic authored rock scans continuous at tile edges.
        float2 normalSign = -sign(frac(uv*.5)*2-1);
        secondary = 1-abs(frac(secondary*.5)*2-1);
        uv = 1-abs(frac(uv*.5)*2-1);
        float weight = axis==0 ? weights.x : axis==1 ? weights.y : weights.z;
        rockColor += lerp(UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_Mw2TerrainAlbedo,_Mw2TerrainNormal,float3(uv,_Mw2MapCliffLayer)).rgb,
            UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_Mw2TerrainAlbedo,_Mw2TerrainNormal,float3(secondary,_Mw2MapCliffLayer)).rgb,.35) * weight;
        rockSurface += UNITY_SAMPLE_TEX2DARRAY_SAMPLER(_Mw2TerrainSurface,_Mw2TerrainNormal,float3(uv,_Mw2MapCliffLayer)).rgb * weight;
        float3 map = UNITY_SAMPLE_TEX2DARRAY(_Mw2TerrainNormal,float3(uv,_Mw2MapCliffLayer)).xyz*2-1;
        map.xy *= normalSign;
        float3 mapped = axis==0 ? float3(0,map.y,map.x) : axis==1 ? float3(map.x,0,map.y) : float3(map.x,map.y,0);
        rockNormal += mapped * weight;
    }
    float3 cliffNormal = normalize(face + rockNormal * _Mw2TerrainStrength.y);
    albedo = lerp(groundColor,rockColor*_Mw2ModernFade.x,rockWeight);
    n = normalize(lerp(groundNormal,cliffNormal,rockWeight));
    surface = lerp(groundSurface,float4(rockSurface.r,rockSurface.g,1,rockSurface.b),rockWeight);
}

float3 Mw2ArmoredGlass(float3 n, float3 worldPos, float cloudShadow)
{
    float fade = saturate(_Mw2ModernFade.x);
    float rough = max(.06, 1-_Mw2RemasterGlass.y);
    float3 V = normalize(_WorldSpaceCameraPos-worldPos), r = reflect(-V,n);
    // IOR ~1.52, restrained grazing reflection. Solid tinted glazing preserves window silhouette.
    float fresnel = .043 + .55 * pow(1-saturate(dot(n,V)),5);
    float3 env = _Mw2EnvParams.x>.5 && _Mw2EnvPass<.5
        ? texCUBElod(_Mw2EnvCube,float4(r,rough*(1.7-.7*rough)*_Mw2EnvParams.y)).rgb
        : lerp(_Mw2Ambient.rgb,_Mw2FogColor.rgb,saturate(r.y*.5+.5))*fade;
    bool linearMaterial = _Mw2RemasterLighting.z > .5;
    // glass.sky (w): the glass takes the light of the sky (Mw2ModernSkyLight: the mission's ambient slot and the fog
    // colour lit by the sun, the light of the other surfaces). Its colour is that light's hue at the fixed tint's
    // brightness, it is lit by the same sky/ground hemisphere, and without the probe it reflects the same sky gradient.
    // SKYGND.PAR sky= is not used: it is the original's flat fill behind the sky dome, often a strong blue the visible
    // sky does not show. 0 keeps the fixed tint and light.
    float skyShare = saturate(_Mw2RemasterGlass.w);
    float3 below, skyLight = Mw2ModernSkyLight(below);
    float3 fixedTint = _Mw2RemasterGlassTint.rgb;
    float3 skyTint = skyLight * (dot(fixedTint,float3(.2126,.7152,.0722)) / max(dot(skyLight,float3(.2126,.7152,.0722)),.05));
    float3 tintSource = lerp(fixedTint, skyTint, skyShare);
    float3 tint = (linearMaterial ? GammaToLinearSpace(tintSource) : tintSource) * fade;
    if (!(_Mw2EnvParams.x>.5 && _Mw2EnvPass<.5))
        env = lerp(env, lerp(below,_Mw2FogColor.rgb,smoothstep(-.2,.4,r.y))*fade, skyShare);
    if (linearMaterial) env = GammaToLinearSpace(max(env,0));
    float3 fixedLight = (.4 + .6 * saturate(n.y*.5+.5)) * max(_Mw2Ambient.rgb*_Mw2ModernParams.y, .08*(_Mw2LightAColor.rgb+_Mw2LightBColor.rgb));
    float3 skyLit = lerp(below, skyLight, saturate(n.y*.5+.5));
    // glass.brightness (tint alpha): a factor on the glass's own light; reflections and highlights keep theirs.
    float3 body = tint * lerp(fixedLight, skyLit, skyShare) * max(_Mw2RemasterGlassTint.a, 0);
    float3 highlight = Mw2ModernDirect(_Mw2LightAColor.rgb*_Mw2ModernParams.x,
        Mw2ModernToLight(_Mw2LightAColor,_Mw2LightAVector,worldPos),n,V,0,.043,rough,fade)*Mw2SunShadow(worldPos,n)*cloudShadow;
    float3 result = body + env * fresnel * _Mw2RemasterGlass.z + highlight*.65;
    return linearMaterial ? LinearToGammaSpace(max(result,0)) : result;
}

#endif

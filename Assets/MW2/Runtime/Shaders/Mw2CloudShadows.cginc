#ifndef MW2_CLOUD_SHADOWS_INCLUDED
#define MW2_CLOUD_SHADOWS_INCLUDED
UNITY_DECLARE_TEX2D_NOSAMPLER(_Mw2CloudShadowMap);
float4 _Mw2CloudShadowTexel;
float Mw2CloudTransmission(float2 uv)
{
#if defined(SHADER_API_D3D11) || defined(UNITY_COMPILER_HLSLCC) || defined(SHADER_API_PSSL)
    // Integer loads avoid adding a sampler to the already texture-heavy legacy palette/PBR pass.
    float2 texel=uv*_Mw2CloudShadowTexel.zw-.5;
    int2 p=(int2)floor(texel); float2 f=frac(texel); int2 hi=(int2)_Mw2CloudShadowTexel.zw-1;
    float a=_Mw2CloudShadowMap.Load(int3(clamp(p,int2(0,0),hi),0)).r;
    float b=_Mw2CloudShadowMap.Load(int3(clamp(p+int2(1,0),int2(0,0),hi),0)).r;
    float c=_Mw2CloudShadowMap.Load(int3(clamp(p+int2(0,1),int2(0,0),hi),0)).r;
    float d=_Mw2CloudShadowMap.Load(int3(clamp(p+1,int2(0,0),hi),0)).r;
    return lerp(lerp(a,b,f.x),lerp(c,d,f.x),f.y);
#else
    return tex2Dlod(_Mw2CloudShadowMap,float4(uv,0,0)).r;
#endif
}
float4 _Mw2CloudShadowParams; // centre x,z, inverse extent, strength
float4 _Mw2CloudShadowSun; // xyz toward sun, w ground height
float Mw2CloudShadow(float3 p)
{
    if(_Mw2CloudShadowParams.w<=0 || _Mw2CloudShadowSun.y<.05 || _Mw2Infrared>.5) return 1;
    float2 ground=p.xz-_Mw2CloudShadowSun.xz*(p.y-_Mw2CloudShadowSun.w)/max(.05,_Mw2CloudShadowSun.y);
    float2 uv=(ground-_Mw2CloudShadowParams.xy)*_Mw2CloudShadowParams.z+.5;
    float edge=saturate((.5-max(abs(uv.x-.5),abs(uv.y-.5)))*15);
    if(edge<=0) return 1;
    float t=Mw2CloudTransmission(uv);
    return 1-(1-t)*edge*_Mw2CloudShadowParams.w;
}
#endif

#ifndef MW2_MECH_TEXTURES_INCLUDED
#define MW2_MECH_TEXTURES_INCLUDED
float4 _Mw2MechMaterial; // layer count, normal strength
float _Mw2MechRetexture, _Mw2MechScale, _Mw2MechAddressReview;
sampler2D _Mw2MechPaintTints;
float _Mw2MechPaintFade, _Mw2MechReplacePaint, _Mw2MechReplaceMetal;
UNITY_DECLARE_TEX2DARRAY(_Mw2MechPaintMacros);
UNITY_DECLARE_TEX2DARRAY(_Mw2MechAlbedo);
UNITY_DECLARE_TEX2DARRAY(_Mw2MechNormal);
UNITY_DECLARE_TEX2DARRAY(_Mw2MechSurface);
float4 _Mw2OriginalMechPbr; // normal relief, roughness variation, indirect cavity, enabled
float _Mw2OriginalMechProfile;

UNITY_DECLARE_TEX2DARRAY(_Mw2OriginalMechNormals);
UNITY_DECLARE_TEX2DARRAY(_Mw2OriginalMechMaps);
void Mw2OriginalMechSurface(float2 uv, float4 worldTangent,
    float2 enhanced, float shadeFull, inout float3 n, inout float4 surface)
{
    int material=(int)(enhanced.x+.5), type=material>>12;
    if(_Mw2OriginalMechPbr.w<.5 || _Mw2Infrared>.5 || shadeFull>.5 ||
        (((int)(enhanced.y+.5))&0x100)==0 || type<5 || type>7 || Mw2UnitGlass(enhanced)) return;
    float layer=(material&255)+(_Mw2OriginalMechProfile>.5?256:0);
    float3 map=UNITY_SAMPLE_TEX2DARRAY(_Mw2OriginalMechNormals,float3(uv,layer)).xyz*2-1;
    float4 detail=UNITY_SAMPLE_TEX2DARRAY(_Mw2OriginalMechMaps,float3(uv,layer));
    float3 tangent=worldTangent.xyz-n*dot(n,worldTangent.xyz);
    tangent*=rsqrt(max(dot(tangent,tangent),1e-12));
    float3 bitangent=cross(n,tangent)*worldTangent.w;
    n=normalize(n+(tangent*map.x+bitangent*map.y)*_Mw2OriginalMechPbr.x*(1+detail.a*.8));
    if(detail.a>.5)
    {
        surface.xy=float2(detail.b,detail.r); // Authored metallic and roughness, independent of camouflage colour.
        surface.w*=detail.g;
    }
    else
    {
        surface.y=clamp(surface.y+(detail.r*2-1)*_Mw2OriginalMechPbr.y,.12,.98);
        surface.w*=1-detail.g*_Mw2OriginalMechPbr.z;
    }
}

// Local-space triplanar mapping follows articulated parts with metre-based detail.
void Mw2RetextureMech(float2 enhanced, float2 legacyUv, float3 objectPos, float3 objectNormal, float shadeFull,
    inout float3 albedo, inout float3 n, inout float4 surface)
{
    if (_Mw2MechRetexture < 0.5 || shadeFull > 0.5 ||
        (((int)(enhanced.y + 0.5)) & 0x100) == 0) return;
    int material = (int)(enhanced.x + 0.5);
    int type = material >> 12;
    bool paletteArmor = type == 1 || type == 4;
    if ((!paletteArmor && (type < 5 || type > 7)) || Mw2UnitGlass(enhanced)) return;
    int cls = paletteArmor ? (max(albedo.r,max(albedo.g,albedo.b)) < .14 ? 3 : 1) : (int)(tex2Dlod(_Mw2ModernClassMap,
        float4(((material & 255) + 0.5) / 256, 0.5, 0, 0)).r * 255 + 0.5);
    if (cls < 1 || cls == 5 || cls > 6 || (cls == 6 && _Mw2MechMaterial.x < 5)) return;
    float layer = cls == 6 ? 4 : cls - 1;
    float3 on = normalize(objectNormal);
    if ((cls == 1 || cls == 2 || cls == 4) && _Mw2MechMaterial.w > 0)
    {
        float3 face = cross(ddx(objectPos),ddy(objectPos));
        if (dot(face,face)>1e-12)
        {
            face = normalize(face) * (dot(face,on)<0 ? -1 : 1);
            on = normalize(lerp(on,face,_Mw2MechMaterial.w));
        }
    }
    float3 weights = pow(abs(on), 8);
    weights /= max(weights.x + weights.y + weights.z, 1e-5);
    float3 p = objectPos * _Mw2MechScale;
    float3 ux = float3(p.zy, layer);
    float3 uy = float3(p.xz, layer);
    float3 uz = float3(p.xy, layer);
    float3 detail = UNITY_SAMPLE_TEX2DARRAY(_Mw2MechAlbedo, ux).rgb * weights.x
                  + UNITY_SAMPLE_TEX2DARRAY(_Mw2MechAlbedo, uy).rgb * weights.y
                  + UNITY_SAMPLE_TEX2DARRAY(_Mw2MechAlbedo, uz).rgb * weights.z;
    float4 pbr = UNITY_SAMPLE_TEX2DARRAY(_Mw2MechSurface, ux) * weights.x
               + UNITY_SAMPLE_TEX2DARRAY(_Mw2MechSurface, uy) * weights.y
               + UNITY_SAMPLE_TEX2DARRAY(_Mw2MechSurface, uz) * weights.z;
    float4 tint = tex2Dlod(_Mw2MechPaintTints, float4(((material & 255) + 0.5) / 256, 0.5, 0, 0));
    if (paletteArmor) albedo *= detail; // Preserve the authored palette color and its live fade.
    else if (_Mw2MechReplacePaint > 0.5 && cls == 1 && tint.a > 0.5)
    {
        float3 faction = _Mw2MechMaterial.z > .5
            ? UNITY_SAMPLE_TEX2DARRAY(_Mw2MechPaintMacros,float3(legacyUv,material & 255)).rgb : tint.rgb;
        albedo = detail * faction * _Mw2MechPaintFade;
    }
    else if (_Mw2MechReplacePaint > 0.5 && cls == 1) return; // insignia keep their authored image
    else if (_Mw2MechReplaceMetal > .5 && cls == 2) albedo = detail * _Mw2MechPaintFade;
    else albedo *= detail * (pbr.a * 2);
    surface.xy = pbr.rg;
    surface.w = pbr.b; // material AO affects indirect light, not sunlight or albedo
    float3 nx = UNITY_SAMPLE_TEX2DARRAY(_Mw2MechNormal, ux).xyz * 2 - 1;
    float3 ny = UNITY_SAMPLE_TEX2DARRAY(_Mw2MechNormal, uy).xyz * 2 - 1;
    float3 nz = UNITY_SAMPLE_TEX2DARRAY(_Mw2MechNormal, uz).xyz * 2 - 1;
    // Surface gradients avoid flipped or doubled base normals at projection blends.
    float3 gradient = float3(0, nx.y, nx.x) * weights.x
                    + float3(ny.x, 0, ny.y) * weights.y
                    + float3(nz.x, nz.y, 0) * weights.z;
    gradient -= on * dot(on, gradient);
    n = UnityObjectToWorldNormal(normalize(on + gradient * _Mw2MechMaterial.y));
}
#endif

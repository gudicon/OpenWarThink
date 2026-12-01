// Replacement shader of a graphics mod's lighting (Mw2Graphics, never drawn without such a mod). Target 0: the distance
// from the camera along its view divided by its far plane, for the sun's shadow map, the ambient occlusion, the sun rays
// and the screen-space reflections. Target 1 (bound only for the view, Mw2GraphicsDepth.DrawView): the normal in view
// space with z towards the view (x, y, -z of Unity's view space, 0..1 packed) and how strongly the surface mirrors,
// from the surfaces of Mw2Surface.cginc (unit parts by class, structures, the ground). It replaces the world shaders
// by their "Mw2Depth" tag. The sky (_Unlit), the backdrop without depth (_ZWrite 0) and the cockpit shell (_ShadeFull)
// are left out; textures with their own colours are cut where they are see-through.
// Port addition with no counterpart in the original program.
Shader "MW2/Depth"
{
    Properties { _MainTex ("Texture", 2D) = "white" {} }
    CGINCLUDE
    #include "UnityCG.cginc"
    sampler2D _MainTex,_PantherSurface,_PantherTypes;
    float _Mw2RemodelVisual;
    float4 _MainTex_ST;
    float _Mw2DepthViewPass;
    float _Paletted, _Unlit, _ZWrite, _ShadeFull, _Ground, _Mw2OpaqueUnitGlass;
    #include "Mw2Fog.cginc"
    #include "Mw2Light.cginc"
    #include "Mw2Modern.cginc"
    #include "Mw2MechTextures.cginc"
    #include "Mw2Remaster.cginc"

    struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; float2 enhanced : TEXCOORD4; float2 atlas : TEXCOORD5; };
    struct v2f { float4 pos : SV_POSITION; float depth : TEXCOORD0; float2 uv : TEXCOORD1; float3 normal : TEXCOORD2; float mirror : TEXCOORD3; float solid : TEXCOORD4; float3 objectPos : TEXCOORD5; float3 objectNormal : TEXCOORD6; float2 enhanced : TEXCOORD7; float2 atlas : TEXCOORD8; };
    struct Out { float4 depth : SV_Target0; float4 surface : SV_Target1; };

    v2f vert(appdata v)
    {
        v2f o;
        o.pos = UnityObjectToClipPos(v.vertex);
        o.atlas = v.atlas;
        o.objectPos = v.vertex.xyz; o.objectNormal = v.normal; o.enhanced = v.enhanced;
        o.depth = -UnityObjectToViewPos(v.vertex.xyz).z * _ProjectionParams.w;
        o.uv = TRANSFORM_TEX(v.uv, _MainTex);
        o.normal = mul((float3x3)UNITY_MATRIX_V, UnityObjectToWorldNormal(v.normal));
        float4 s = Mw2ModernSurface(v.enhanced, _Ground);
        float smooth = 1 - saturate(s.y);
        o.mirror = lerp(0.04, 1, saturate(s.x)) * smooth * smooth;
        o.solid = (_Mw2OpaqueUnitGlass > 0.5 || _Mw2RemasterGlass.x > .5) && Mw2UnitGlass(v.enhanced) ? 1 : 0;   // graphics/detail.json "opaqueGlass"
        return o;
    }

    Out Write(v2f i, float facing)
    {
        Out o;
        float3 n = normalize(i.normal) * (facing > 0 ? 1 : -1);
        float mirror = i.mirror;
        if (_Mw2MechRetexture > 0.5 || _Mw2MapPbr.x > .5 || _Mw2RemasterTerrain.x > .5)
        {
            float3 worldNormal = UnityObjectToWorldNormal(i.objectNormal * (facing > 0 ? 1 : -1));
            float3 unusedAlbedo = 1;
            float4 surface = Mw2ModernSurface(i.enhanced, _Ground);
            Mw2RetextureMech(i.enhanced, i.uv, i.objectPos, i.objectNormal * (facing > 0 ? 1 : -1), _ShadeFull,
                unusedAlbedo, worldNormal, surface);
            Mw2MapMaterial(mul(unity_ObjectToWorld,float4(i.objectPos,1)).xyz, i.uv, _ShadeFull, unusedAlbedo, worldNormal, surface);
            Mw2NaturalMaterial(mul(unity_ObjectToWorld,float4(i.objectPos,1)).xyz, i.depth*_ProjectionParams.z, _ShadeFull, unusedAlbedo, worldNormal, surface);
            n = normalize(mul((float3x3)UNITY_MATRIX_V, worldNormal));
            if (_Ground > .5)
            {
                float3 position = mul(unity_ObjectToWorld,float4(i.objectPos,1)).xyz;
                Mw2TerrainMaterial(position,i.depth*_ProjectionParams.z,unusedAlbedo,worldNormal,surface);
                n = normalize(mul((float3x3)UNITY_MATRIX_V,worldNormal));
            }
            if (_Mw2RemasterGlass.x>.5 && Mw2UnitGlass(i.enhanced)) surface = float4(0,1-_Mw2RemasterGlass.y,1,1);
            float smooth = 1 - saturate(surface.y);
            mirror = lerp(0.04, 1, saturate(surface.x)) * smooth * smooth;
        }
        if (_Mw2RemodelVisual>.5)
        {
            float4 packed=tex2D(_PantherSurface,i.atlas);
            float smooth=1-saturate(packed.g);
            mirror=lerp(.04,1,packed.r)*smooth*smooth;
            float3 types=tex2D(_PantherTypes,i.atlas).rgb;
            if(types.r>.5 && types.g>.5) clip(tex2D(_MainTex,i.uv).a-.01);
        }
        n.z = -n.z;
        o.depth = float4(i.depth, 0, 0, 1);
        o.surface = float4(n * 0.5 + 0.5, _ShadeFull > .5 ? -1 : mirror);
        return o;
    }

    Out fragOpaque(v2f i, float facing : VFACE)
    {
        if (Mw2SourceHidden()) discard;
        if (_Unlit > 0.5 || _ZWrite < 0.5 || (_ShadeFull > 0.5 && _Mw2DepthViewPass < .5)) discard;
        return Write(i, facing);
    }

    Out fragAlpha(v2f i, float facing : VFACE)
    {
        if (Mw2SourceHidden()) discard;
        if (_Unlit > 0.5 || _ZWrite < 0.5 || (_ShadeFull > 0.5 && _Mw2DepthViewPass < .5)) discard;
        if (_Paletted < 0.5 && i.solid < 0.5 && tex2D(_MainTex, i.uv).a < 0.5) discard;
        return Write(i, facing);
    }
    ENDCG
    SubShader
    {
        Tags { "Mw2Depth" = "Opaque" "DisableBatching" = "True" }
        Pass { Cull Off ZWrite On ZTest LEqual
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragOpaque
            #pragma target 3.5
            ENDCG }
    }
    SubShader
    {
        Tags { "Mw2Depth" = "Alpha" "DisableBatching" = "True" }
        Pass { Cull Off ZWrite On ZTest LEqual
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment fragAlpha
            #pragma target 3.5
            ENDCG }
    }
}

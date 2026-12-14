// CEL palette alpha for mech windows, insignia and other translucent surfaces.
Shader "MW2/TexturedAlphaLit"
{
    Properties
    {
        [HideInInspector] _Mw2FacadeLayer ("HD facade tile",Float)=0
        [HideInInspector] _Mw2FacadeProjection ("Physical surface projection",Float)=0
        [HideInInspector] _Mw2FacadeTerrain ("Terrain material role",Float)=0
        [HideInInspector] _Mw2FacadePreserve ("Preserved semantic artwork",Float)=0
        [HideInInspector] _Mw2FacadeFrost ("Ice variant",Float)=0
        [HideInInspector] _Mw2FacadeMetres ("Material tile size in metres",Float)=0
        [HideInInspector] _Mw2FacadeVariation ("Non-periodic plain surface",Float)=0
        [HideInInspector] _Mw2FacadeContrast ("Plain surface contrast",Float)=1
        [HideInInspector] _Mw2RemodelHide ("Replaced by detailed visual shell",Float)=0
        [HideInInspector] _ZWrite ("ZWrite", Float) = 1   // 0 for the sky backdrop (Mw2FollowCameraXZ)
        [HideInInspector] _Unlit ("Unlit", Float) = 0     // 1 for the sky object: Material_Shade 0x1001afb0 gives it white
        [HideInInspector] _Mw2CloudLayer ("Original sky clouds only", Float) = 0
        [HideInInspector] _Mw2SolarLayer ("Backdrop solar disc", Float) = 0
        [HideInInspector] _Mw2MountainLayer ("Backdrop mountains", Float) = 0
        [HideInInspector] _Mw2SceneryProjection ("Cliff surface projection", Float) = 0
        [HideInInspector] _Mw2OriginalMechProfile ("Authored original texture profile", Float) = 0
        _MainTex ("Texture", 2D) = "white" {}
        [NoScaleOffset] _Palette ("Palette (256x1)", 2D) = "black" {}
        [HideInInspector] _Paletted ("Texture holds palette indices", Float) = 0
        _Ambient ("Ambient", Range(0, 1)) = 0.45
    }
    SubShader
    {
        // Triplanar paint needs genuine limb-local POSITION/NORMAL; dynamic batching bakes them into world space.
        Tags { "DisableBatching" = "True" "Mw2Depth" = "Alpha" "Queue" = "AlphaTest" "RenderType" = "Transparent" }
        Cull Back   // one-sided POLY faces, as Render_Polygon 0x10056eb6 culls back faces
        ZWrite [_ZWrite]
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            Tags { "LightMode" = "ForwardBase" }
            CGPROGRAM
            #pragma target 3.5
            // Unity 6000.3 FXC crashes optimizing the combined palette/original-CEL PBR pass; Metal goes through FXC too.
            #pragma skip_optimizations d3d11 metal
            #pragma multi_compile __ MW2_ORIGINAL_PBR
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "Mw2Fog.cginc"
            #include "Mw2Light.cginc"
            #include "Mw2Palette.cginc"
            #include "Mw2Enhanced.cginc"
            #include "Mw2ExtraLight.cginc"
            #include "Mw2Modern.cginc"
            #include "Mw2MechTextures.cginc"
            #include "Mw2Remaster.cginc"
            #include "Mw2Solar.cginc"
            float _Mw2SolarLayer, _Mw2MountainLayer;
            sampler2D _Mw2MountainDetail;
            float _Mw2MountainDetailEnabled;

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float4 _MainTex_TexelSize;
            float _Ambient;
            float _Unlit;
            float _Mw2CloudLayer, _Mw2VolumeClouds;
            float _ShadeFull;     // 1 on the cockpit shell: drawn at full light
            float _Mw2OpaqueUnitGlass;   // graphics/detail.json "opaqueGlass": unit windshields drawn solid
            float4 _Mw2GlassColor;       // their colour (Mw2TextureBank.GlassColor)

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float4 tangent : TANGENT; float4 color : COLOR; float2 uv : TEXCOORD0; float2 enhanced : TEXCOORD4; };
            struct v2f { float4 pos : SV_POSITION; float3 normal : TEXCOORD0; float2 uv : TEXCOORD1; float4 color : COLOR; float2 enhanced : TEXCOORD4; float fogDepth : TEXCOORD5; float3 worldPos : TEXCOORD6; float3 objectPos : TEXCOORD7; float3 objectNormal : TEXCOORD8; float4 worldTangent : TEXCOORD2; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.fogDepth = Mw2FogDepth(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.objectPos = v.vertex.xyz;
                o.objectNormal = v.normal;
                o.worldTangent = float4(UnityObjectToWorldDir(v.tangent.xyz),v.tangent.w*unity_WorldTransformParams.w);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = v.color;
                o.enhanced = v.enhanced;
                return o;
            }

            fixed4 frag (v2f i, fixed facing : VFACE) : SV_Target
            {
                if (Mw2SourceHidden()) discard;
                if (_Unlit > .5 && _Mw2MountainLayer > .5 && _Mw2HideMountains > .5) discard;
                if (_Mw2VolumeClouds > .5 && _Mw2CloudLayer > .5 && _Mw2Infrared < .5) discard;
                if (_Mw2EnvPass > 0.5 && _ShadeFull > 0.5) discard;   // graphics mods only: the cockpit is not in the probe
                if (_Mw2Enhanced > 0.5)
                {
                    float2 data = i.enhanced;
                    if (_ShadeFull > 0.5) data.y = 1024;
                    float mode = Mw2EnhancedBoundary(data);
                    if (mode == 0) discard;
                    if (mode > 0) return fixed4(Mw2PaletteColor(0), 1);
                }
                float cloudShadow = _Unlit > .5 || _ShadeFull > .5 ? 1 : Mw2CloudShadow(i.worldPos);
                float3 n = normalize(i.normal) * (facing > 0 ? 1 : -1);
                float diffuse = saturate(dot(n, normalize(_WorldSpaceLightPos0.xyz)));
                float3 light = _Ambient + (1 - _Ambient) * diffuse;
                if (_Mw2LightParams.w > 0.5) light = Mw2TextureLight(n, i.worldPos, cloudShadow);
                if (_Unlit > 0.5) light = _Mw2Infrared > 0.5 ? float3(1, 170.0 / 255.0, 0) : 1;   // the sky dome, Material_Shade 0x1001afb0
                if (_ShadeFull > 0.5) light = 1;
                if (_Unlit > .5 && _Mw2SolarLayer > .5 && _Mw2VisibleSun.w > .5)
                {
                    if (_Mw2VolumeClouds > .5) discard; // The star is integrated behind cloud optical extinction.
                    float2 solar = Mw2SolarShape(i.worldPos - _WorldSpaceCameraPos);
                    float opacity = saturate(solar.x + solar.y);
                    return float4(float3(1,.91,.73)*(1+solar.x*3), opacity);
                }
                if (_Unlit > .5 && _Mw2MountainLayer > .5 && _Mw2MountainPanoramaEnabled > .5 && _Mw2Infrared < .5)
                {
                    float4 mountains = Mw2MountainBackdrop(i.worldPos);
                    clip(mountains.a - .0039);
                    return mountains;
                }
                fixed4 tex = Mw2SceneryTexture(_MainTex, _MainTex_TexelSize, i.uv,
                    i.worldPos, i.normal, i.enhanced, _Unlit, _ShadeFull);
                float mountainCoverage = 0;
                if (_Unlit > .5 && _Mw2MountainLayer > .5 && _Mw2MountainDetailEnabled > .5 && _Mw2Infrared < .5)
                {
                    // The source includes a sky gradient as well as rock. Recover its row color so
                    // geological detail and the bounded haze never spill across the sky portion.
                    float3 skyReference = tex2D(_MainTex, float2(.01,i.uv.y)).rgb;
                    [unroll] for (int sampleIndex=1; sampleIndex<5; sampleIndex++)
                    {
                        float3 candidate = tex2D(_MainTex,float2(sampleIndex*.245,i.uv.y)).rgb;
                        if (dot(candidate,float3(.2126,.7152,.0722)) > dot(skyReference,float3(.2126,.7152,.0722))) skyReference = candidate;
                    }
                    mountainCoverage = smoothstep(.045,.18,length(tex.rgb-skyReference));
                    float3 rock = tex2D(_Mw2MountainDetail, i.uv * float2(2,1.25)).rgb;
                    float relief = dot(rock,float3(.2126,.7152,.0722));
                    float3 biome = tex2Dlod(_MainTex,float4(i.uv,0,2)).rgb;
                    tex.rgb = lerp(tex.rgb, biome * (.20 + relief*1.25), .9 * mountainCoverage);
                }

                float alpha = tex.a * i.color.a;
                // Port addition: a mod may draw the windshields of external units solid in one colour (the glass key
                // also carries the sky's scrolling clouds, which would run over it); the cockpit shell and the sky keep
                // the original picture and palette alpha.
                if ((_Mw2OpaqueUnitGlass > 0.5 || (_Mw2RemasterGlass.x > .5 && Mw2ModernOn())) && _ShadeFull < 0.5 && _Unlit < 0.5 && Mw2UnitGlass(i.enhanced))
                {
                    alpha = 1;
                    tex.rgb = _Mw2GlassColor.rgb;
                }
                else clip(tex.a - 1.0 / 255.0);
                float3 extraLight = _Unlit > 0.5 || _ShadeFull > 0.5 ? 0 : Mw2ExtraLight(n, i.worldPos);   // port extensions only (0 without them)
                if (Mw2ModernFor(_ShadeFull) && _Unlit < 0.5)   // graphics mods only
                {
                    if (_Mw2RemasterGlass.x > .5 && _ShadeFull < .5 && Mw2UnitGlass(i.enhanced))
                        return float4(Mw2Fog(Mw2ArmoredGlass(n,i.worldPos,cloudShadow),i.fogDepth),1);
                    float3 albedo = tex.rgb * i.color.rgb;
                    float4 surface = Mw2ModernSurfaceFor(i.enhanced, 0, _ShadeFull);
                    Mw2MapMaterial(i.worldPos, i.uv, _ShadeFull, albedo, n, surface);
                    Mw2NaturalMaterial(i.worldPos, i.fogDepth, _ShadeFull, albedo, n, surface);
                    #if defined(MW2_ORIGINAL_PBR)
                    Mw2OriginalMechSurface(i.uv,i.worldTangent,
                        i.enhanced,_ShadeFull,n,surface);
                    #else
                    Mw2RetextureMech(i.enhanced, i.uv, i.objectPos, i.objectNormal * (facing > 0 ? 1 : -1), _ShadeFull, albedo, n, surface);
                    #endif
                    if (_Mw2MechAddressReview > 0.5) return fixed4(albedo, 1); // opt-in motion regression, no lighting changes
                    extraLight = _ShadeFull > 0.5 ? 0 : Mw2ExtraLight(n, i.worldPos);
                    float3 lit = Mw2ModernLightFor(albedo, n, i.worldPos, surface, _ShadeFull > 0.5 ? 1 : Mw2SunShadow(i.worldPos, n)*cloudShadow, _ShadeFull);
                    return fixed4(Mw2Fog(lit + albedo * extraLight, i.fogDepth), alpha);
                }
                float backdropDepth = i.fogDepth;
                if (_Unlit > .5 && _Mw2MountainLayer > .5 && _Mw2MountainDetailEnabled > .5 && _Mw2Infrared < .5 && _Mw2FogParams.x > 0)
                    backdropDepth = lerp(backdropDepth, min(backdropDepth, .72 / _Mw2FogParams.x), mountainCoverage);
                return fixed4(Mw2Fog(tex.rgb * i.color.rgb * (light + extraLight), backdropDepth, 1 - _Unlit), alpha);
            }
            ENDCG
        }
    }
}

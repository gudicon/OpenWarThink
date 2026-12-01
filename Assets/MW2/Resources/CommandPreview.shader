Shader "MW2/CommandPreview"
{
    Properties
    {
        _UseTextures("Use replacement textures", Float) = 0
        _Diffuse("Diffuse", 2D) = "white" {}
        _Mask("Paint mask", 2D) = "black" {}
        _HasMask("Has paint mask", Float) = 0
        _Primary("Primary", Color) = (.35,.38,.3,1)
        _Secondary("Secondary", Color) = (.25,.27,.22,1)
        _Tertiary("Tertiary", Color) = (.5,.45,.35,1)
        _PaintGain("Paint brightness", Float) = 2.5
        _BaseColor("Steel", Color) = (.25,.28,.30,1)
        _AccentAmount("Armor accent", Float) = 0
        _PartSeed("Part variation", Float) = 0
        _ModelCenter("Model centre", Vector) = (0,0,0,0)
        _ModelScale("Model height", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _Diffuse, _Mask;
            float _UseTextures, _HasMask, _PaintGain;
            float4 _Primary, _Secondary, _Tertiary;
            float4 _BaseColor, _ModelCenter;
            float _AccentAmount, _PartSeed, _ModelScale;
            struct input { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
            struct output { float4 pos : SV_POSITION; float3 normal : TEXCOORD0; float3 view : TEXCOORD1; float3 surfacePos : TEXCOORD2; float2 uv : TEXCOORD3; };
            output vert(input v)
            {
                output o;
                float3 world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.uv = v.uv;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.view = _WorldSpaceCameraPos - world;
                o.surfacePos = (world - _ModelCenter.xyz) / max(_ModelScale, .01);
                return o;
            }
            float hash(float3 p) { return frac(sin(dot(p,float3(127.1,311.7,74.7))) * 43758.5453); }
            float3 studio(float3 n, float3 v, float3 l, float3 tint, float roughness)
            {
                float3 h = normalize(v+l);
                float nl = saturate(dot(n,l)), nv = max(.04,saturate(dot(n,v))), nh = saturate(dot(n,h));
                float a = roughness*roughness, a2 = a*a;
                float d = a2 / max(.002, 3.14159*pow(nh*nh*(a2-1)+1,2));
                float k = pow(roughness+1,2)/8;
                float g = nl/(nl*(1-k)+k) * nv/(nv*(1-k)+k);
                float3 f = lerp(float3(.13,.15,.17),float3(.8,.83,.85),pow(1-saturate(dot(h,v)),5));
                return tint * (nl * .45 + d*g*f*.65/max(.08,4*nl*nv));
            }
            fixed4 frag(output i) : SV_Target
            {
                float3 n = normalize(i.normal), v = normalize(i.view);
                float grain = hash(floor(i.surfacePos*1400 + _PartSeed*17));
                float3 paint = lerp(_BaseColor.rgb, float3(.43,.28,.10), _AccentAmount);
                paint *= .9 + _PartSeed*.15 + grain*.055;
                if (_UseTextures > .5)
                {
                    paint = tex2D(_Diffuse, i.uv).rgb;
                    if (_HasMask > .5)
                    {
                        float3 mask = tex2D(_Mask, i.uv).rgb;
                        float cover = saturate(mask.r + mask.g + mask.b);
                        float3 tint = (_Primary.rgb*mask.r + _Secondary.rgb*mask.g + _Tertiary.rgb*mask.b) / max(cover, .001);
                        paint = lerp(paint, tint * saturate(dot(paint,float3(.2126,.7152,.0722))*_PaintGain),cover);
                    }
                }
                float upper = saturate(i.surfacePos.y + .6);
                float3 color = paint * (.56 + .32*saturate(n.y)) * lerp(.72,1.0,upper);
                color += studio(n,v,normalize(float3(-.7,.9,-.65)),float3(.78,.86,.94), .38 + _PartSeed*.12) * paint * 1.9;
                color += studio(n,v,normalize(float3(.8,.5,.55)),float3(.95,.60,.27), .5) * paint * 1.3;
                float rim = pow(1-saturate(dot(n,v)),3.5);
                color += rim * float3(.17,.29,.36) * (.35+saturate(n.y)*.65);
                return fixed4(pow(max(color,0),.87)*1.08,1);
            }
            ENDCG
        }
    }
}

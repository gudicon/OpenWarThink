// A mech imported from MechWarrior Online (Mw2MwoMechs). Port addition with no counterpart in the original program.
// The textures are MWO's: diffuse (dif), specular colour with gloss in alpha (spc), a two-channel normal map (ddn) and the
// paint mask (rgb: primary, secondary, tertiary colour of the scheme). The light is the mission's: the modern lighting
// of a graphics mod when it is on, else the original's light slots (Mw2Light.cginc); the fog and the palette fades too.
Shader "MW2/MwoMech"
{
    Properties
    {
        _Diffuse ("Diffuse", 2D) = "grey" {}
        _Specular ("Specular, gloss in alpha", 2D) = "black" {}
        _Normal ("Normal (two channels)", 2D) = "grey" {}
        _Mask ("Paint mask", 2D) = "black" {}
        _Primary ("Primary colour", Color) = (.35,.38,.3,1)
        _Secondary ("Secondary colour", Color) = (.25,.27,.22,1)
        _Tertiary ("Tertiary colour", Color) = (.5,.45,.35,1)
        _PaintGain ("Paint brightness", Float) = 2.5
        _Brightness ("Brightness under the original light", Float) = 1.6
        _HasNormal ("Normal map present", Float) = 1
        _HasMask ("Paint mask present", Float) = 1
        _Glass ("Canopy glass", Float) = 0
        // Read by the graphics mods' depth pass (MW2/Depth replaces this shader by its "Mw2Depth" tag): without them it
        // takes the model for the backdrop and leaves it out of the sun's shadow map, the occlusion and the reflections.
        [HideInInspector] _ZWrite ("Depth writes", Float) = 1
        [HideInInspector] _Unlit ("Unlit", Float) = 0
    }
    SubShader
    {
        // RenderType of its own: the cockpit's target window renders with a replacement shader by RenderType and shows the
        // original model there; "Mw2Depth" puts the mech in the sun's shadow map of a graphics mod.
        Tags { "Queue"="Geometry" "RenderType"="Mw2Mwo" "Mw2Depth"="Opaque" "DisableBatching"="True" }
        Cull Back ZWrite On
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "Mw2Fog.cginc"
            #include "Mw2Light.cginc"
            #include "Mw2Palette.cginc"
            #include "Mw2Modern.cginc"
            #include "Mw2MechTextures.cginc"
            sampler2D _Diffuse, _Specular, _Normal, _Mask;
            float4 _Primary, _Secondary, _Tertiary;
            float _PaintGain, _Brightness, _HasNormal, _HasMask, _Glass;
            float _Mw2MwoFade;   // fade level of the live palette (Mw2MwoMechs), 1 when none runs

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; };
            struct v2f { float4 pos : SV_POSITION; float3 world : TEXCOORD0; float3 normal : TEXCOORD1; float2 uv : TEXCOORD2; float depth : TEXCOORD3; };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.uv = v.uv;
                o.depth = Mw2FogDepth(v.vertex);
                return o;
            }

            float4 frag(v2f i, fixed facing : VFACE) : SV_Target
            {
                float3 n = normalize(i.normal) * (facing > 0 ? 1 : -1);
                float4 dif = tex2D(_Diffuse, i.uv);
                float4 spc = tex2D(_Specular, i.uv);
                float3 albedo = dif.rgb;
                if (_HasMask > .5)
                {
                    float3 mask = tex2D(_Mask, i.uv).rgb;
                    float cover = saturate(mask.r + mask.g + mask.b);
                    float3 paint = (_Primary.rgb * mask.r + _Secondary.rgb * mask.g + _Tertiary.rgb * mask.b) / max(cover, 1e-3);
                    float shade = dot(dif.rgb, float3(.2126, .7152, .0722));
                    albedo = lerp(albedo, paint * saturate(shade * _PaintGain), cover);
                }
                if (_HasNormal > .5)
                {
                    // Tangent frame from the screen derivatives: u and v grow along the texture as stored (DirectX rows).
                    float2 xy = tex2D(_Normal, i.uv).rg * 2 - 1;
                    float3 map = float3(xy, sqrt(saturate(1 - dot(xy, xy))));
                    float3 dx = ddx(i.world), dy = ddy(i.world);
                    float2 ux = ddx(i.uv), uy = ddy(i.uv);
                    float det = ux.x * uy.y - ux.y * uy.x;
                    if (abs(det) > 1e-12)
                    {
                        float3 t = (dx * uy.y - dy * ux.y) / det, b = (dy * ux.x - dx * uy.x) / det;
                        t = normalize(t - n * dot(n, t));
                        b = normalize(b - n * dot(n, b));
                        n = normalize(t * map.x + b * map.y + n * map.z);
                    }
                }
                float fade = _Mw2MwoFade;
                float gloss = spc.a;
                float3 lit;
                if (Mw2ModernOn())
                {
                    float metal = saturate((dot(spc.rgb, float3(.333, .333, .333)) - .08) * 1.6);
                    float rough = _Glass > .5 ? .08 : saturate(1 - gloss * .9);
                    float shadow = Mw2SunShadow(i.world, n) * Mw2CloudShadow(i.world);
                    lit = Mw2ModernLight(albedo * fade, n, i.world, float4(metal, rough, 1, 1), shadow);
                }
                else
                {
                    float diffuse = saturate(dot(n, normalize(_WorldSpaceLightPos0.xyz)));
                    float3 light = .35 + .65 * diffuse;
                    if (_Mw2LightParams.w > .5) light = Mw2TextureLight(n, i.world, Mw2CloudShadow(i.world));
                    // A highlight of the light slot A, which the original's flat shading does not have.
                    float3 v = normalize(_WorldSpaceCameraPos - i.world);
                    float3 l = Mw2ModernToLight(_Mw2LightAColor, _Mw2LightAVector, i.world);
                    float spec = pow(saturate(dot(n, normalize(l + v))), 8 + gloss * 120) * gloss;
                    lit = (albedo * _Brightness * light + spc.rgb * spec * _Mw2LightAColor.rgb) * fade;
                }
                return float4(Mw2Fog(lit, i.depth), 1);
            }
            ENDCG
        }
    }
}

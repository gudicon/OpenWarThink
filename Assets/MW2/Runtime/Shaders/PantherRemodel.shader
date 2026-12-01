Shader "MW2/PantherRemodel"
{
    Properties
    {
        [HideInInspector] _ZWrite ("Depth writes",Float)=1
        [HideInInspector] _Unlit ("Unlit",Float)=0
        [HideInInspector] _ShadeFull ("Cockpit",Float)=0
        _MainTex ("Original decal",2D)="white" {}
        _Palette ("Palette",2D)="black" {}
        _Paletted ("Indexed decal",Float)=0
        _PantherAlbedo ("Model atlas albedo",2D)="white" {}
        _PantherNormal ("Model atlas normal",2D)="bump" {}
        _PantherSurface ("Metal roughness AO",2D)="white" {}
        _PantherTypes ("Red coating green machinery blue cavity yellow insignia",2D)="black" {}
        [HideInInspector] _Mw2RemodelVisual ("Visual shell",Float)=1
    }
    SubShader
    {
        Tags {"Queue"="Geometry" "RenderType"="Opaque" "Mw2Depth"="Opaque" "DisableBatching"="True"}
        Cull Back ZWrite On
        Pass
        {
            Tags {"LightMode"="ForwardBase"}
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
            sampler2D _MainTex;float4 _MainTex_TexelSize;
            sampler2D _PantherAlbedo,_PantherNormal,_PantherSurface,_PantherTypes;
            struct appdata {float4 vertex:POSITION;float3 normal:NORMAL;float2 uv:TEXCOORD0;float4 color:COLOR;float2 enhanced:TEXCOORD4;float2 atlas:TEXCOORD5;};
            struct v2f {float4 pos:SV_POSITION;float3 world:TEXCOORD0;float3 normal:TEXCOORD1;float2 uv:TEXCOORD2;float2 atlas:TEXCOORD3;float4 color:COLOR;float2 enhanced:TEXCOORD4;float depth:TEXCOORD5;};
            v2f vert(appdata v)
            {
                v2f o;o.pos=UnityObjectToClipPos(v.vertex);o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
                o.normal=UnityObjectToWorldNormal(v.normal);o.uv=v.uv;o.atlas=v.atlas;o.color=v.color;o.enhanced=v.enhanced;o.depth=Mw2FogDepth(v.vertex);return o;
            }
            float4 frag(v2f i):SV_Target
            {
                float3 types=tex2D(_PantherTypes,i.atlas).rgb;
                bool decal=types.r>.5 && types.g>.5;
                bool paint=types.r>.5 && !decal;
                float4 packed=tex2D(_PantherSurface,i.atlas);
                float3 albedo=tex2D(_PantherAlbedo,i.atlas).rgb;
                if(decal)
                {
                    float4 original=Mw2SampleMain(_MainTex,_MainTex_TexelSize,i.uv);
                    clip(original.a-.01);albedo=original.rgb;
                    packed=float4(.025,.65,1,1);
                }
                else if(paint)
                {
                    int material=(int)(i.enhanced.x+.5);
                    float4 tint=tex2Dlod(_Mw2MechPaintTints,float4(((material&255)+.5)/256,.5,0,0));
                    float3 faction=tint.a>.5 ? tint.rgb : max(i.color.rgb,.08);
                    float coating=1-saturate((packed.r-.03)/.65);
                    albedo*=lerp(float3(1,1,1),faction,coating);
                }
                float3 n=normalize(i.normal);
                float3 map=tex2D(_PantherNormal,i.atlas).xyz*2-1;
                float3 dx=ddx(i.world),dy=ddy(i.world);float2 ux=ddx(i.atlas),uy=ddy(i.atlas);
                float determinant=ux.x*uy.y-ux.y*uy.x;
                if(abs(determinant)>1e-10)
                {
                    float3 tangent=normalize((dx*uy.y-dy*ux.y)/determinant);
                    float3 bitangent=normalize((dy*ux.x-dx*uy.x)/determinant);
                    n=normalize(n*max(map.z,.1)+.45*(tangent*map.x+bitangent*map.y));
                }
                float shadow=Mw2SunShadow(i.world,n)*Mw2CloudShadow(i.world);
                float3 lit=Mw2ModernLight(albedo,n,i.world,float4(packed.r,packed.g,1,packed.b),shadow);
                return float4(Mw2Fog(lit,i.depth),1);
            }
            ENDCG
        }
    }
}

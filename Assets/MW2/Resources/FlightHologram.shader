Shader "MW2/FlightHologram"
{
    Properties { _Mw2HoloTint ("Tint", Color) = (0.05,1,0.02,1) }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull Back ZWrite On ZTest LEqual
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            float4 _Mw2HoloTint, _Mw2HoloBounds;
            struct input { float4 vertex:POSITION; float3 normal:NORMAL; };
            struct output { float4 pos:SV_POSITION; float3 normal:TEXCOORD0; float3 view:TEXCOORD1; float height:TEXCOORD2; };
            output vert(input v)
            {
                output o;
                o.pos=UnityObjectToClipPos(v.vertex);
                o.normal=UnityObjectToWorldNormal(v.normal);
                o.view=WorldSpaceViewDir(v.vertex);
                o.height=(mul(unity_ObjectToWorld,v.vertex).y-_Mw2HoloBounds.x)*_Mw2HoloBounds.y;
                return o;
            }
            fixed4 frag(output i):SV_Target
            {
                float facing=abs(dot(normalize(i.normal),normalize(i.view)));
                float rim=pow(1-facing,2);
                float lines=smoothstep(.58,.77,frac(i.height*48-_Time.y*1.2));
                float sweep=pow(saturate(1-abs(i.height-frac(_Time.y*.18))*15),3);
                float light=.15+rim*.85+lines*.23+sweep*.45;
                return float4(_Mw2HoloTint.rgb*light,saturate(.28+rim*.65+lines*.22+sweep*.3));
            }
            ENDCG
        }
    }
}

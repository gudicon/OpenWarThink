Shader "MW2/SurfaceMark"
{
    Properties { _Color ("Tint", Color) = (1,1,1,1) _Heat ("Heat", Float) = 0 }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" }
        ZWrite Off Cull Off Offset -1,-1 Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            #include "Mw2Fog.cginc"
            float4 _Color; float _Heat, _Mw2Modern;
            struct appdata { float4 vertex:POSITION; float2 uv:TEXCOORD0; float4 color:COLOR; };
            struct v2f { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float fog:TEXCOORD1; float4 color:COLOR; };
            v2f vert(appdata v) { v2f o; o.pos=UnityObjectToClipPos(v.vertex); o.uv=v.uv; o.fog=Mw2FogDepth(v.vertex); o.color=v.color; return o; }
            fixed4 frag(v2f i):SV_Target
            {
                if (_Mw2Modern<.5 || _Mw2Infrared>.5) discard;
                float r=length((i.uv-.5)*2);
                float alpha=smoothstep(1,.15,r)*_Color.a*i.color.a;
                float3 c=_Color.rgb*i.color.rgb + float3(1.8,.32,.035)*_Heat*smoothstep(.65,0,r);
                return float4(Mw2Fog(c,i.fog),alpha);
            }
            ENDCG
        }
    }
}

// Built-in procedural cloud upgrade. Existing background/cubemap integration is retained.
Shader "MW2/VolumetricClouds"
{
    CGINCLUDE
    #include "UnityCG.cginc"
    #include "Mw2CloudVolume.cginc"
    #include "Mw2Solar.cginc"
    sampler2D _Mw2CloudLow, _CloudHistory, _CloudShadowSource;
    float4 _CloudShadowBlurStep;
    float4 _CloudLowTexel, _CloudTemporal;
    float4x4 _CloudPreviousVP;
    float3 _CloudPreviousOrigin;
    float2 _CloudPreviousWind;
    float4 _CloudShadowArea;
    float4 _CloudHorizon;
    struct v2f { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float3 ray:TEXCOORD1; };
    v2f vert(float4 vertex:POSITION)
    {
        v2f o; o.pos=float4(vertex.xy,0,1); o.uv=vertex.xy*.5+.5;
        o.ray=lerp(lerp(_CloudRayBL,_CloudRayBR,o.uv.x),lerp(_CloudRayTL,_CloudRayTR,o.uv.x),o.uv.y);
        return o;
    }
    float3 Sky(float3 ray)
    {
        float horizon=pow(1-saturate(ray.y),3);
        return lerp(GammaToLinearSpace(_CloudSky.rgb),GammaToLinearSpace(_CloudFog.rgb),horizon*.48) + Mw2SolarRadiance(ray);
    }
    float4 March(v2f i):SV_Target
    {
        float3 ray=normalize(i.ray),sky=Sky(ray);
        float2 interval=CloudInterval(_CloudOrigin,ray);
        if(interval.y<=interval.x || interval.y<=0) return float4(sky,1);
        float baseStep=clamp((interval.y-interval.x)/_CloudQuality.y*1.35,10,220);
        float jitter=frac(52.9829189*frac(dot(i.pos.xy,float2(.06711056,.00583715)))+_CloudMotion.w);
        float t=interval.x+jitter*baseStep;
        float trans=1,depthSum=0,opacitySum=0;
        float3 sum=0;
        float cosine=dot(ray,_CloudSun.xyz);
        float phase=min(6,12.5663706*(.85*CloudHG(cosine,_CloudScattering.x)+.15*CloudHG(cosine,-.25)));
        float sunElevation=smoothstep(-.06,.12,_CloudSun.y);
        float3 solar=GammaToLinearSpace(_CloudSunColor.rgb)*sunElevation;
        float3 tint=GammaToLinearSpace(_CloudTint.rgb);
        float3 air=lerp(sky,GammaToLinearSpace(_CloudFog.rgb),.45);
        [loop] for(int k=0;k<192;k++)
        {
            if(k>=(int)_CloudQuality.y || t>=interval.y || trans<.008) break;
            float3 p=_CloudOrigin+ray*t;
            float lod=clamp(log2(max(1,t*_CloudMotion.y/_CloudLayer.z*128)),0,3);
            float coarse=CloudDensity(p,lod,false);
            if(coarse<.002) { t+=baseStep*1.6; continue; }
            float ds=min(max(baseStep*lerp(1.0,.65,saturate(coarse*3)),(interval.y-t)/max(1,_CloudQuality.y-k)),interval.y-t);
            float d=CloudDensity(p,lod,true);
            if(d>.001)
            {
                float extinction=d*_CloudLayer.w;
                float absorb=1-exp(-extinction*ds);
                float optical=CloudOpticalDepth(p,_CloudSun.xyz,(int)_CloudQuality.z,80);
                float direct=exp(-optical)*phase;
                // Three diminishing scattering orders: lower extinction and less directional phase each order.
                float multi=0,amplitude=.5,attenuation=.5;
                [unroll] for(int order=0;order<3;order++)
                { multi+=amplitude*exp(-optical*attenuation); amplitude*=.5; attenuation*=.5; }
                multi*=_CloudScattering.y;
                float powder=1-exp(-d*3);
                float silver=_CloudScattering.z*min(3,phase)*exp(-optical*.6)*(1-exp(-optical*2))*(1-saturate(d));
                float h=saturate((CloudHeight(p)-_CloudLayer.x)/_CloudLayer.y);
                float ambientEnergy=max(.006,dot(GammaToLinearSpace(_CloudSunColor.rgb),float3(.2126,.7152,.0722)));
                float3 ambient=lerp(float3(.055,.075,.1),float3(.24,.3,.39),sqrt(h))*ambientEnergy;
                float3 source=(ambient+solar*(direct*(.55+.45*powder)+multi*.65+silver))*tint;
                float airT=exp(-t*_CloudPlanet.z);
                source=lerp(air,source,airT);
                float weight=trans*absorb;
                sum+=weight*source; depthSum+=weight*t; opacitySum+=weight;
                trans*=1-absorb;
            }
            t+=ds;
        }
        // Normalized cloud distance keeps ARGBHalf history finite even beyond 65.5 km.
        return float4(sum+trans*sky,opacitySum>.015?saturate(depthSum/max(opacitySum,.001)/_CloudPlanet.y):1);
    }
    float4 Temporal(v2f i):SV_Target
    {
        float2 currentUv=float2(i.uv.x,1-i.uv.y);
        float4 current=tex2D(_Mw2CloudLow,currentUv);
        if(_CloudTemporal.y<.5) return current;
        float3 p=_CloudOrigin+normalize(i.ray)*current.a*_CloudPlanet.y;
        float h=saturate((CloudHeight(p)-_CloudLayer.x)/_CloudLayer.y);
        p.xz+=(_CloudWind.xy-_CloudPreviousWind)*(1+h*_CloudMotion.x);
        float4 clip=mul(_CloudPreviousVP,float4(p,1));
        float2 uv=clip.xy/max(clip.w,.001)*.5+.5;
        if(clip.w<=0 || any(uv<0) || any(uv>1)) return current;
        float4 previous=tex2D(_CloudHistory,float2(uv.x,1-uv.y));
        float expected=distance(p,_CloudPreviousOrigin);
        float disagreement=abs(previous.a*_CloudPlanet.y-expected)/max(80,expected*.065);
        float3 lo=current.rgb,hi=current.rgb;
        [unroll] for(int y=-1;y<=1;y++) [unroll] for(int x=-1;x<=1;x++)
        {
            float3 c=tex2D(_Mw2CloudLow,currentUv+float2(x,y)*_CloudLowTexel.xy).rgb;
            lo=min(lo,c); hi=max(hi,c);
        }
        float motion=length((uv-i.uv)/_CloudLowTexel.xy);
        float blend=_CloudTemporal.x*saturate(1-disagreement)*exp(-motion*.045);
        previous.rgb=clamp(previous.rgb,lo-.008,hi+.008);
        return float4(lerp(current.rgb,previous.rgb,blend),current.a);
    }
    float4 Composite(v2f i):SV_Target
    {
        float3 c=tex2D(_CloudHistory,i.uv).rgb;
        float3 a=tex2D(_CloudHistory,i.uv+float2(_CloudLowTexel.x,0)).rgb;
        float3 b=tex2D(_CloudHistory,i.uv-float2(_CloudLowTexel.x,0)).rgb;
        float3 d=tex2D(_CloudHistory,i.uv+float2(0,_CloudLowTexel.y)).rgb;
        float3 e=tex2D(_CloudHistory,i.uv-float2(0,_CloudLowTexel.y)).rgb;
        float3 lo=min(c,min(min(a,b),min(d,e))),hi=max(c,max(max(a,b),max(d,e)));
        c=clamp(c+(c*4-a-b-d-e)*_CloudMotion.z,lo,hi);
        // Aerial perspective also obscures the distant cloud layer. Apply after
        // temporal reconstruction so its finite march distance cannot leave a hard band.
        // History is vertically inverted relative to the camera rays (as in Temporal).
        float elevation = CloudRay(float2(i.uv.x, 1 - i.uv.y)).y;
        float horizonTransmission = smoothstep(0, .18, elevation);
        c = lerp(GammaToLinearSpace(_CloudHorizon.rgb), c, horizonTransmission);
        return float4(LinearToGammaSpace(max(c,0))*_CloudQuality.w,1);
    }
    float4 Shadow(v2f i):SV_Target
    {
        if(_CloudSun.y<.05) return 1;
        #if UNITY_UV_STARTS_AT_TOP
            i.uv.y=1-i.uv.y;
        #endif
        float3 p=float3(_CloudShadowArea.x+(i.uv.x-.5)*_CloudShadowArea.z,_CloudShadowArea.w,
                       _CloudShadowArea.y+(i.uv.y-.5)*_CloudShadowArea.z);
        float2 interval=CloudInterval(p,_CloudSun.xyz);
        if(interval.y<=interval.x) return 1;
        float ds=(interval.y-interval.x)/8;
        float optical=0;
        [unroll] for(int j=0;j<8;j++)
        {
            float3 sample=p+_CloudSun.xyz*(interval.x+(j+.5)*ds);
            optical+=CloudDensity(sample,1,true)*ds*_CloudLayer.w;
        }
        float visibility=exp(-optical*.8);
        return float4(visibility,visibility,visibility,1);
    }
    float4 ShadowBlur(v2f i):SV_Target
    {
        float value=tex2D(_CloudShadowSource,i.uv).r*.38774;
        value+=(tex2D(_CloudShadowSource,i.uv+_CloudShadowBlurStep.xy).r+tex2D(_CloudShadowSource,i.uv-_CloudShadowBlurStep.xy).r)*.24477;
        value+=(tex2D(_CloudShadowSource,i.uv+_CloudShadowBlurStep.xy*2).r+tex2D(_CloudShadowSource,i.uv-_CloudShadowBlurStep.xy*2).r)*.06136;
        return float4(value,value,value,1);
    }
    ENDCG
    SubShader
    {
        Tags { "RenderType"="Background" }
        Cull Off ZWrite Off ZTest Always
        Pass { CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment March
            ENDCG }
        Pass { CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment Temporal
            ENDCG }
        Pass { CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment Composite
            ENDCG }
        Pass { CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment Shadow
            ENDCG }
        Pass { CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment ShadowBlur
            ENDCG }
    }
}

#ifndef MW2_CLOUD_VOLUME_INCLUDED
#define MW2_CLOUD_VOLUME_INCLUDED
sampler3D _CloudNoise, _CloudDetail, _CloudCurl;
sampler2D _CloudWeather;
float4 _CloudLayer, _CloudQuality, _CloudWind, _CloudSun;
float4 _CloudShapeParams; // erosion, curl metres, turbulence, evolution offset
float4 _CloudWeatherParams; // scale, variation, type, weather mode
float4 _CloudPlanet; // radius, max distance, atmosphere extinction, detail distance
float4 _CloudMotion; // shear, pixel cone, reconstruction sharpness, frame jitter
float4 _CloudScattering; // forward g, multiple scattering, silver, temporal blend
float4 _CloudSky, _CloudFog, _CloudSunColor, _CloudTint;
float3 _CloudRayBL,_CloudRayBR,_CloudRayTL,_CloudRayTR,_CloudOrigin;

float3 CloudRay(float2 uv) { return normalize(lerp(lerp(_CloudRayBL,_CloudRayBR,uv.x),lerp(_CloudRayTL,_CloudRayTR,uv.x),uv.y)); }
float CloudHeight(float3 p)
{
    // Rationalized exact radial altitude: stable even for small configurable planets and long view distances.
    float a=dot(p,p)+2*_CloudPlanet.x*p.y;
    return a/(sqrt(max(1,_CloudPlanet.x*_CloudPlanet.x+a))+_CloudPlanet.x);
}
float2 CloudSphere(float3 p,float3 ray,float altitude)
{
    float R=_CloudPlanet.x;
    float b=dot(p,ray)+R*ray.y;
    float c=(p.y-altitude)*(p.y+2*R+altitude)+dot(p.xz,p.xz);
    float disc=b*b-c;
    if(disc<0) return float2(-1,-1);
    float q=-b-(b>=0?1:-1)*sqrt(disc);
    float other=c/(abs(q)>.001?q:.001);
    return float2(min(q,other),max(q,other));
}
float2 CloudInterval(float3 p,float3 ray)
{
    float2 outer=CloudSphere(p,ray,_CloudLayer.x+_CloudLayer.y*1.3);
    float2 inner=CloudSphere(p,ray,_CloudLayer.x);
    float h=CloudHeight(p);
    float start=max(0,outer.x),end=outer.y;
    if(h<_CloudLayer.x) start=max(0,inner.y);
    else if(inner.x>0) end=min(end,inner.x);
    return float2(start,min(end,_CloudPlanet.y));
}

float CloudDensity(float3 p,float lod,bool fine)
{
    float h=(CloudHeight(p)-_CloudLayer.x)/_CloudLayer.y;
    if(h<0 || h>1.3) return 0;
    float2 wind=_CloudWind.xy*(1+h*_CloudMotion.x);
    float2 wx=(p.xz+_CloudWind.xy*.32)/_CloudWeatherParams.x;
    float4 weather=tex2Dlod(_CloudWeather,float4(wx,0,0));
    // Domain rotation on a second weather scale prevents identical repeated islands in the visible region.
    float2 rotated=float2(wx.x*.673-wx.y*.417,wx.x*.417+wx.y*.673)+float2(.317,.719);
    weather=lerp(weather,tex2Dlod(_CloudWeather,float4(rotated,0,0)),.35);
    float coverage=saturate(_CloudQuality.x+(weather.r-.5)*_CloudWeatherParams.y*2.6);
    if(_CloudWeatherParams.w<.5) coverage*=.12; // clear
    if(_CloudWeatherParams.w>1.5) coverage=lerp(coverage,.95,.62); // overcast / fronts
    if(_CloudWeatherParams.w>2.5)
        coverage*=smoothstep(.22,.7,weather.b+sin(wx.x*5+wx.y*3)*.14);
    if(coverage<.035) return 0;
    float type=saturate(_CloudWeatherParams.z+(weather.g-.5)*1.8);
    if(_CloudWeatherParams.w>1.5 && _CloudWeatherParams.w<2.5) type*=.5;
    if(_CloudWeatherParams.w>2.5) type=saturate(type+.35);
    // Distinct low stratus, cumulus towers, and taller storm anvils; regional bases/tops are not parallel sheets.
    float base=(weather.a-.5)*.16;
    float top=min(1.25,lerp(.26,1.12,type)*lerp(.55,1.25,smoothstep(.18,.82,weather.a)));
    float profile=smoothstep(base,base+.07,h)*(1-smoothstep(top*.58,top,h));
    if(profile<=0) return 0;
    float3 uv=float3((p.x+wind.x)/_CloudLayer.z,(p.y+wind.x*.065)/_CloudLayer.z,(p.z+wind.y)/_CloudLayer.z);
    float3 curl=tex3Dlod(_CloudCurl,float4(uv*.61+_CloudShapeParams.w*.09, min(lod,2))).rgb*2-1;
    uv+=curl*_CloudShapeParams.y/_CloudLayer.z*_CloudShapeParams.z*(.25+h);
    float4 n=tex3Dlod(_CloudNoise,float4(uv, lod));
    float cellular=dot(n.gba,float3(.625,.25,.125));
    float shape=saturate((n.r*.75+cellular*.25-.5)*1.5+.5);
    float threshold=1-coverage;
    float body=saturate((shape-threshold)/max(coverage,.05))*profile*2.2;
    if(!fine || body<=0) return body;
    float3 detailUv=uv*5.37+curl*.14*_CloudShapeParams.z+float3(_CloudShapeParams.w*.17,0,-_CloudShapeParams.w*.11);
    float erosion=dot(tex3Dlod(_CloudDetail,float4(detailUv,max(0,lod-.5))).rgb,float3(.625,.25,.125));
    // Cellular inversion varies through the column: wisps below, broken lobes and anvils above.
    erosion=lerp(1-erosion,erosion,smoothstep(.12,.6,h));
    float detailFade=1-smoothstep(_CloudPlanet.w*.5,_CloudPlanet.w,distance(p,_CloudOrigin));
    float carved=saturate((body-_CloudShapeParams.x*erosion*detailFade*(1-saturate(body)*.55)) /
        max(.1,1-_CloudShapeParams.x*detailFade));
    return carved;
}
float CloudOpticalDepth(float3 p,float3 direction,int count,float cone)
{
    float optical=0;
    float total=max(_CloudLayer.y*.9,600);
    float previous=0;
    float3 tangent=abs(direction.y)<.95?normalize(cross(direction,float3(0,1,0))):float3(1,0,0);
    float3 bitangent=cross(direction,tangent);
    [loop] for(int k=0;k<8;k++)
    {
        if(k>=count) break;
        float f=(k+1.0)/count;
        float t=f*f*total;
        float3 offset=(tangent*sin(k*2.4)+bitangent*cos(k*2.4))*cone*t/total;
        optical+=CloudDensity(p+direction*(t+previous)*.5+offset,1,false)*(t-previous);
        previous=t;
    }
    return optical*_CloudLayer.w;
}
float CloudHG(float cosine,float g)
{
    float g2=g*g;
    return (1-g2)/(12.5663706*pow(max(.001,1+g2-2*g*cosine),1.5));
}
#endif

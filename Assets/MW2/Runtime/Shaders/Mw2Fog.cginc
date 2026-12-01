// Linear distance fog of the original renderer, driven by Mw2Atmosphere (SKYGND.PAR).
// visibility = (1 - min(depth / distance, 1)) * strength (mercsw.dll Plugin_DrawPolygon 0x10053040, 0x100019c1);
// Glide (zglide.dll grFogMode(1)) blends the colour towards the fog colour by 1 - visibility.
// _Mw2FogParams: x = 1 / distance in metres (0 = no distance fog), y = strength, z = 1 when a mission sets fog.
#ifndef MW2_FOG_INCLUDED
#define MW2_FOG_INCLUDED

float4 _Mw2FogColor;
float4 _Mw2HorizonFogColor;
float4 _Mw2FogParams;
float4 _Mw2RemasterAtmosphere; // haze blend, sky desaturation, cloud coverage, enabled
#ifndef MW2_INFRARED_DECLARED
#define MW2_INFRARED_DECLARED
float _Mw2Infrared;
#endif

float Mw2FogDepth(float4 vertex)
{
    return -UnityObjectToViewPos(vertex.xyz).z;
}

float3 Mw2Fog(float3 color, float depth, float atmosphericSurface)
{
    if (_Mw2FogParams.z < 0.5) return color;
    float visibility = (1 - min(depth * _Mw2FogParams.x, 1)) * _Mw2FogParams.y;
    float3 fogColor = _Mw2FogColor.rgb;
    if (atmosphericSurface > .5 && _Mw2RemasterAtmosphere.w > .5 && _Mw2Infrared < .5)
    {
        // Normalize the exponential curve to zero at the native mission fog limit.
        // A graphics mod must not reveal targets beyond the original visibility distance.
        float t = saturate(max(depth,0)*_Mw2FogParams.x);
        // Camera-altitude attenuation, inspired by:
        // https://godotshaders.com/shader/atmospheric-fog/
        // Unity already supplies linear view depth per fragment, so no extra depth pass is needed.
        float altitudeFactor = rcp(1 + max(_WorldSpaceCameraPos.y, 0) / 2000);
        float extinction = max(.01, .85 * altitudeFactor);
        float endTransmission = exp(-extinction);
        float atmospheric = saturate((exp(-t * extinction) - endTransmission) /
            (1 - endTransmission)) * _Mw2FogParams.y;
        visibility = lerp(visibility, atmospheric, _Mw2RemasterAtmosphere.x);
        // Match the actual mission sky clear colour at the fully obscured horizon.
        fogColor = lerp(fogColor, _Mw2HorizonFogColor.rgb, smoothstep(0, 1, t));
    }
    return lerp(fogColor, color, saturate(visibility));
}

float3 Mw2Fog(float3 color, float depth)
{
    return Mw2Fog(color, depth, 1);
}

#endif

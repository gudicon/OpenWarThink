#ifndef MW2_SOLAR_INCLUDED
#define MW2_SOLAR_INCLUDED
float4 _Mw2VisibleSun; // direction to the authored disc; w enables the remaster solar model
float4 _Mw2SolarParams; // x = artistic angular size multiplier
float2 Mw2SolarShape(float3 ray)
{
    // Angular radius of a distant star. Derivative antialiasing keeps the limb stable as the camera moves.
    float angle = length(normalize(ray) - _Mw2VisibleSun.xyz);
    float edge = max(fwidth(angle), .00012);
    float radius = .00465 * max(_Mw2SolarParams.x,1);
    float disc = 1 - smoothstep(radius-edge, radius+edge, angle);
    float haloAngle = angle / sqrt(max(_Mw2SolarParams.x,1));
    float halo = exp(-haloAngle*haloAngle/0.00018)*.34 + exp(-haloAngle*35)*.035;
    return float2(disc, halo) * _Mw2VisibleSun.w;
}
float3 Mw2SolarRadiance(float3 ray)
{
    float2 shape = Mw2SolarShape(ray);
    return float3(1,.91,.73)*(shape.x*9 + shape.y);
}
#endif

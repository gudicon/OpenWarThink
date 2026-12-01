using System;
using UnityEngine;

namespace MW2
{
    /// <summary>Serializable mod/Inspector settings. Mission overrides reuse exactly the same schema.</summary>
    [Serializable]
    public sealed class Mw2CloudSettings
    {
        public bool enabled = true, respectMissionClouds = true, temporal = true, shadows = true;
        public string weather = "broken";
        [Range(0,1)] public float coverage = .43f;
        [Range(.001f,.03f)] public float density = .0065f;
        public float altitudeMetres = 1600, thicknessMetres = 1800, scaleMetres = 4200;
        public float planetRadiusMetres = 6000000, maxDistanceMetres = 55000;
        public float weatherScaleMetres = 70000, weatherVariation = .9f;
        [Range(0,1)] public float cloudType = .75f;
        public float windMetresPerSecond = 12, windDirectionDegrees = 18, windShear = .45f;
        public float evolution = .018f, turbulence = .6f, curlMetres = 140;
        public float erosion = .32f, detailDistanceMetres = 14000;
        [Range(.25f,1)] public float resolutionScale = .5f;
        [Range(24,192)] public int steps = 112;
        [Range(2,8)] public int lightSteps = 6;
        [Range(0,.95f)] public float temporalBlend = .88f;
        [Range(0,.4f)] public float reconstructionSharpness = .18f;
        [Range(0,.9f)] public float forwardScattering = .68f;
        [Range(0,1)] public float multiScattering = .45f, silverLining = .3f;
        public float atmosphericDensity = .000025f;
        [Range(0,1)] public float skyDesaturation = .55f, shadowStrength = .5f;
        public float shadowDistanceMetres = 10000, shadowSoftnessMetres = 100, shadowInterval = .1f;
        public int shadowResolution = 256;
        public Color cloudTint = Color.white, atmosphereTint = Color.white, sunlightTint = Color.white;

        internal static Mw2CloudSettings Read(System.Collections.Generic.Dictionary<string,object> root,string mission)
        {
            var settings=new Mw2CloudSettings();
            if(root!=null)
            {
                JsonUtility.FromJsonOverwrite(Formats.MiniJson.Write(root),settings);
                if(root.TryGetValue("missions",out var raw) && raw is System.Collections.Generic.Dictionary<string,object> missions &&
                    missions.TryGetValue(mission??"",out var entry) && entry is System.Collections.Generic.Dictionary<string,object> overrides)
                    JsonUtility.FromJsonOverwrite(Formats.MiniJson.Write(overrides),settings);
            }
            settings.Clamp(); return settings;
        }

        internal void Clamp()
        {
            // JsonUtility accepts floats; explicitly reject NaN/Infinity before sending anything to a shader.
            foreach(var field in typeof(Mw2CloudSettings).GetFields())
                if(field.FieldType==typeof(float))
                { float f=(float)field.GetValue(this); if(float.IsNaN(f)||float.IsInfinity(f)) field.SetValue(this,field.GetValue(new Mw2CloudSettings())); }
            coverage=Mathf.Clamp01(coverage); density=Mathf.Clamp(density,.001f,.03f);
            altitudeMetres=Mathf.Clamp(altitudeMetres,200,10000); thicknessMetres=Mathf.Clamp(thicknessMetres,200,5000);
            scaleMetres=Mathf.Clamp(scaleMetres,1800,20000); planetRadiusMetres=Mathf.Clamp(planetRadiusMetres,100000,20000000);
            maxDistanceMetres=Mathf.Clamp(maxDistanceMetres,12000,120000); weatherScaleMetres=Mathf.Clamp(weatherScaleMetres,20000,200000);
            weatherVariation=Mathf.Clamp01(weatherVariation); cloudType=Mathf.Clamp01(cloudType);
            windMetresPerSecond=Mathf.Clamp(windMetresPerSecond,0,100); windShear=Mathf.Clamp(windShear,-1,2);
            evolution=Mathf.Clamp(evolution,0,.1f); turbulence=Mathf.Clamp(turbulence,0,2); curlMetres=Mathf.Clamp(curlMetres,0,400);
            erosion=Mathf.Clamp(erosion,0,.8f); detailDistanceMetres=Mathf.Clamp(detailDistanceMetres,2000,40000);
            resolutionScale=Mathf.Clamp(resolutionScale,.25f,1); steps=Mathf.Clamp(steps,24,192); lightSteps=Mathf.Clamp(lightSteps,2,8);
            temporalBlend=Mathf.Clamp(temporalBlend,0,.95f); reconstructionSharpness=Mathf.Clamp(reconstructionSharpness,0,.4f);
            forwardScattering=Mathf.Clamp(forwardScattering,0,.9f); multiScattering=Mathf.Clamp01(multiScattering); silverLining=Mathf.Clamp01(silverLining);
            atmosphericDensity=Mathf.Clamp(atmosphericDensity,0,.0002f); skyDesaturation=Mathf.Clamp01(skyDesaturation);
            shadowStrength=Mathf.Clamp01(shadowStrength); shadowResolution=shadowResolution>=512?512:shadowResolution>=256?256:128;
            shadowDistanceMetres=Mathf.Clamp(shadowDistanceMetres,2000,20000); shadowSoftnessMetres=Mathf.Clamp(shadowSoftnessMetres,0,500);
            shadowInterval=Mathf.Clamp(shadowInterval,.03f,1);
            cloudTint=SafeColor(cloudTint); atmosphereTint=SafeColor(atmosphereTint); sunlightTint=SafeColor(sunlightTint);
            weather=(weather??"broken").ToLowerInvariant();
            if(weather!="clear" && weather!="broken" && weather!="overcast" && weather!="storm") weather="broken";
        }
        static Color SafeColor(Color c)
        {
            for(int i=0;i<3;i++) c[i]=float.IsNaN(c[i])||float.IsInfinity(c[i])?1:Mathf.Clamp(c[i],0,4);
            c.a=1; return c;
        }
    }
}

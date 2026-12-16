#ifndef NAVAL_SUNLIGHT_INCLUDED
#define NAVAL_SUNLIGHT_INCLUDED
float3 _NavalSunDirection;
float4 _NavalSunColor;
float3 _NavalMoonDirection;
float4 _NavalMoonColor;
float4 _NavalMoonDisk; // illuminated fraction, visible disk brightness
float4 _NavalAmbient;
float _NavalDaylight;
float _NavalFogRange;
float NavalMist()
{
    return unity_OrthoParams.w>.5 || _NavalFogRange<=0 ? 0 : saturate(1-_NavalFogRange/8500);
}
float3 NavalHorizon()
{
    float3 day=lerp(float3(.48,.62,.72),float3(.54,.59,.61),NavalMist());
    return lerp(float3(.008,.012,.025),day,_NavalDaylight);
}
float NavalTransmission(float3 world)
{
    if(unity_OrthoParams.w>.5 || _NavalFogRange<=0)return 1;
    // A high tactical camera sees through a shorter section of the marine haze layer.
    float path=distance(_WorldSpaceCameraPos,world)*350/max(350,_WorldSpaceCameraPos.y);
    float d=path/_NavalFogRange;
    return exp(-3*d*d/(.45+d));
}
float3 NavalFog(float3 color,float3 world)
{
    return lerp(NavalHorizon(),color,NavalTransmission(world));
}
float NavalMoonDisk(float3 ray)
{
    // Project a sphere with an angular radius of about 0.26 degrees onto the sky.
    float alignment=dot(ray,_NavalMoonDirection);
    float3 offset=(ray-alignment*_NavalMoonDirection)/.00455;
    float radius=length(offset);
    float edge=max(fwidth(radius),.001);
    float coverage=1-smoothstep(1-edge,1+edge,radius);
    float3 towardsSun=_NavalSunDirection-dot(_NavalSunDirection,_NavalMoonDirection)*_NavalMoonDirection;
    towardsSun*=rsqrt(max(dot(towardsSun,towardsSun),1e-8));
    float phaseCos=2*_NavalMoonDisk.x-1;
    float incidence=dot(offset,towardsSun)*sqrt(saturate(1-phaseCos*phaseCos))
                    +sqrt(saturate(1-radius*radius))*phaseCos;
    float lit=smoothstep(0,max(.015,fwidth(incidence)),incidence);
    return alignment>0 ? coverage*lit*(.55+.45*saturate(incidence))*_NavalMoonDisk.y : 0;
}
float3 NavalSky(float3 direction, bool disk)
{
    direction=normalize(direction);
    float height=saturate(direction.y);
    float3 zenith=lerp(float3(.0015,.003,.009),float3(.075,.24,.49),_NavalDaylight);
    float3 horizon=NavalHorizon();
    float3 color=lerp(horizon,zenith,pow(height,.45));
    float alignment=dot(direction,_NavalSunDirection);
    float twilight=(1-smoothstep(.02,.3,abs(_NavalSunDirection.y)))*_NavalDaylight;
    color+=float3(.6,.16,.035)*twilight*pow(saturate(alignment),8)*pow(1-height,4);
    color+=_NavalSunColor.rgb*.12*pow(saturate(alignment),128);
    if(disk)
    {
        float edge=max(fwidth(alignment),.000002);
        float solarDisk=smoothstep(.9999892-edge,.9999892+edge,alignment);
        color+=_NavalSunColor.rgb*solarDisk*3;
        color+=float3(.74,.81,.90)*NavalMoonDisk(direction);
    }
    return lerp(horizon,color,smoothstep(0,.035,height)*(1-.92*NavalMist()));
}
float3 NavalWaterBody()
{
    return float3(.029,.085,.124)*(_NavalAmbient.rgb+.5*(_NavalSunColor.rgb+_NavalMoonColor.rgb));
}
float3 NavalSurfaceLight(float3 normal)
{
    float3 n=normalize(normal);
    return _NavalAmbient.rgb+.85*(_NavalSunColor.rgb*saturate(dot(n,_NavalSunDirection))
        +_NavalMoonColor.rgb*saturate(dot(n,_NavalMoonDirection)));
}
#endif

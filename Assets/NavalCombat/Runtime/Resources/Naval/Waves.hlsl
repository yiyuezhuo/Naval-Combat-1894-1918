#ifndef NAVAL_WAVES_INCLUDED
#define NAVAL_WAVES_INCLUDED
float _WaveTime, _SeaState, _WaveHeight;
static const float2 NavalSwellDirection=float2(.86,.51);
float NavalWaveNumber(){return 6.283185/(24+7*_SeaState);}

// Height and its two spatial derivatives. World-space phase stays fixed
// when the grid recentres, and is shared with the wake ribbons.
float3 Swell(float2 p, float2 dir, float k, float offset)
{
    float phase=dot(p,dir)*k-sqrt(9.81*k)*_WaveTime+offset;
    float s,c;
    sincos(phase,s,c);
    return float3(s,dir*k*c);
}
float3 NavalWaves(float2 p)
{
    float fade=1-smoothstep(400,720,distance(_WorldSpaceCameraPos,float3(p.x,0,p.y)));
    if(fade<=0 || unity_OrthoParams.w>.5 || _WaveHeight==0)return 0;
    float k=NavalWaveNumber();
    float3 waves=.33*Swell(p,NavalSwellDirection,k,0)
                +.18*Swell(p,float2(.32,.95),k*1.31,2.3)
                +.12*Swell(p,float2(.96,-.28),k*1.72,4.1)
                +.08*Swell(p,float2(-.54,.84),k*2.06,1.7);
    return waves*(_WaveHeight*fade);
}
#endif

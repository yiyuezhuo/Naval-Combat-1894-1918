Shader "Naval/Ocean"
{
    Properties { _WaveTime("Wave time",Float)=0 _SeaState("Sea state",Float)=3 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Sunlight.hlsl"
            #include "Waves.hlsl"
            struct Attributes { float4 positionOS:POSITION; };
            struct Varyings { float4 positionCS:SV_POSITION; float3 world:TEXCOORD0; float2 slope:TEXCOORD1; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                float2 p=v.positionOS.xz+floor(_WorldSpaceCameraPos.xz/8)*8;
                float3 wave=NavalWaves(p);
                o.world=float3(p.x,wave.x,p.y);
                o.slope=wave.yz;
                o.positionCS=TransformWorldToHClip(o.world);
                return o;
            }
            // Independent wave directions/wavelengths avoid the visible square cells of
            // differentiated value noise. Filter each wave before lighting, not afterwards.
            float2 OceanSlope(float2 p,float nearWeight)
            {
                float2 slope=0;
                float warp=1.7*sin(dot(p,float2(.013,.009))-_WaveTime*.19)
                    +1.2*sin(dot(p,float2(-.007,.017))+_WaveTime*.13);
                float wind=smoothstep(2,6,_SeaState)*(1-unity_OrthoParams.w);
                // Short wave trains bunch and fan out within the dominant swell.
                p+=wind*float2(3.1*sin(dot(p,float2(.069,.045))-_WaveTime*.63+warp),
                               2.4*sin(dot(p,float2(-.046,.087))+_WaveTime*.52));
                float3 dx=ddx(float3(p,warp)),dy=ddy(float3(p,warp));
                if(nearWeight<=0)return 0;
                [unroll] for(int k=0;k<16;k++)
                {
                    float angle=k*2.39996323+.37;
                    float2 direction=float2(cos(angle),sin(angle));
                    float2 across=float2(-NavalSwellDirection.y,NavalSwellDirection.x);
                    direction-=wind*.58*dot(direction,across)*across;
                    float frequency=.48*pow(1.235,(float)k);
                    float phase=dot(p,direction)*frequency+warp+ k*7.131
                        -_WaveTime*sqrt(9.81*frequency);
                    float3 phaseGradient=float3(direction*frequency,1);
                    float footprint=abs(dot(dx,phaseGradient))+abs(dot(dy,phaseGradient));
                    float visible=1-smoothstep(.35,1.5,footprint);
                    slope+=direction*cos(phase)*(.043*visible);
                }
                return slope;
            }
            // Gradient of a compact wavelet around a triangular lattice point.
            // Integer hashing keeps neighbouring cells consistent far from the origin.
            float2 Wavelet(int2 cell,float2 d)
            {
                uint h=asuint(cell.x)*0x9e3779b9u+asuint(cell.y)*0x85ebca6bu;
                h=(h^(h>>16))*0x7feb352du;
                h=(h^(h>>15))*0x846ca68bu;
                h^=h>>16;
                float2 g=float2(h&65535u,h>>16)/32767.5-1;
                float w=max(.5-dot(d,d),0);
                return 16*w*w*w*(w*g-8*dot(g,d)*d);
            }
            float2 WaveBand(float2 q)
            {
                const float skew=.3660254,unskew=.2113249;
                int2 cell=(int2)floor(q+(q.x+q.y)*skew);
                float2 d=q-cell+(cell.x+cell.y)*unskew;
                int2 mid=d.x>d.y?int2(1,0):int2(0,1);
                return Wavelet(cell,d)+Wavelet(cell+mid,d-mid+unskew)
                       +Wavelet(cell+1,d-1+2*unskew);
            }
            // When only a few sine waves survive pixel filtering they form parallel
            // stripes. Blend to irregular wave packets, filtering whole bands
            // using the longer pixel footprint to account for grazing viewpoints.
            float2 DistantSlope(float2 p,float footprint)
            {
                float2 slope=0;
                float2 axis=NavalSwellDirection;
                float freq=.011, speed=6.5;
                [unroll] for(int j=0;j<5;j++)
                {
                    float keep=1-smoothstep(.14,.54,footprint*freq);
                    if(keep>0)
                    {
                        float2 crossAxis=float2(-axis.y,axis.x);
                        float2 drift=p-NavalSwellDirection*(speed*_WaveTime);
                        float2 q=float2(dot(drift,axis),.68*dot(drift,crossAxis));
                        float2 g=WaveBand(q*freq+j*37.15);
                        slope+=keep*(j==0?.036:.078)*(axis*g.x+crossAxis*(.68*g.y));
                    }
                    axis=float2(.8*axis.x-.6*axis.y,.6*axis.x+.8*axis.y);
                    freq*=2.48; speed*=.635;
                }
                return slope;
            }
            // Smooth, signed noise in world metres. Average out unresolved scales
            // so foam flecks don't sparkle as the viewpoint moves.
            float FoamNoise(float2 p)
            {
                float2 cell=floor(p),t=frac(p);
                t=t*t*(3-2*t);
                float4 v=frac(sin(dot(cell,float2(37,83))+float4(0,37,83,120))*13918.5);
                float noise=lerp(lerp(v.x,v.y,t.x),lerp(v.z,v.w,t.x),t.y);
                return (noise*2-1)*(1-smoothstep(.4,1.6,length(fwidth(p))));
            }
            float Whitecaps(Varyings i,float2 ripple)
            {
                float wind=smoothstep(2,7,_SeaState);
                if(wind<=0 || unity_OrthoParams.w>.5)return 0;
                float invHeight=rcp(max(.1,_WaveHeight));
                float crest=i.world.y*invHeight;
                float2 p=i.world.xz-NavalSwellDirection*(_WaveTime*1.2);
                float gust=FoamNoise(p*.014);
                float patchiness=FoamNoise(p*.053);
                float2 q=float2(dot(p,NavalSwellDirection),dot(p,float2(-.51,.86)));
                float clump=FoamNoise(q*float2(.34,.22)+patchiness*.5);
                float grain=FoamNoise(p*.93)+.48*FoamNoise(q*2.7);
                // Break only parts of the high crests. Distort and erode their
                // edges at several scales, instead of tracing a contour line.
                float threshold=lerp(.52,.37,wind);
                float breaking=smoothstep(threshold-.07,threshold+.13,crest+.19*patchiness+.075*clump);
                breaking*=smoothstep(-.46,.28,.65*gust+.6*patchiness+.2*clump);
                float along=dot(i.slope,NavalSwellDirection)*invHeight/NavalWaveNumber();
                float edge=along+.05*clump+.026*grain+.18*dot(ripple,NavalSwellDirection);
                float width=lerp(.045,.11,wind);
                float filtered=max(width,fwidth(along));
                float lip=(1-smoothstep(0,filtered,abs(edge+.025)))*width/filtered;
                float froth=smoothstep(-.07,.035,edge)*(1-smoothstep(.035,.24,edge));
                float density=saturate(.42+.55*clump+.55*grain);
                return wind*breaking*(lip*.8+froth*.32)*density*lerp(.38,1,_NavalDaylight);
            }
            half4 frag(Varyings i):SV_Target
            {
                float2 p=i.world.xz;
                float rough=.035+.135*_SeaState;
                float range=distance(_WorldSpaceCameraPos,i.world);
                float detailFade=1-smoothstep(1200,6500,range);
                float chart=unity_OrthoParams.w;
                float footprint=max(length(ddx(p)),length(ddy(p)));
                // Choose the blend on the mean sea plane, so neighbouring wave
                // triangles agree even when seen almost edge-on. Filter the
                // individual bands with the true footprint above.
                float pixelAngle=2/(abs(UNITY_MATRIX_P._m11)*_ScaledScreenParams.y);
                float meanFootprint=range*pixelAngle*min(8,range/max(1,abs(_WorldSpaceCameraPos.y)));
                float farBlend=(1-chart)*smoothstep(180,490,range);
                float distant=max(farBlend,(1-chart)*smoothstep(.32,1.25,meanFootprint));
                float3 view=GetWorldSpaceNormalizeViewDir(i.world);
                float overhead=smoothstep(.24,.73,view.y);
                // Bend both ripple bands in world space so the pattern stays
                // on the water as the camera orbits or crosses the blend range.
                float2 waveP=p*lerp(1,.15,chart);
                waveP+=2.2*WaveBand(waveP*.027-NavalSwellDirection*(_WaveTime*.026));
                float2 ripple=OceanSlope(waveP,(1-distant)*detailFade)*lerp(1,.42,chart);
                if(distant>0 && detailFade>0)
                    ripple=lerp(ripple,DistantSlope(waveP,footprint),distant);
                ripple*=detailFade;
                float swellDetail=1-.74*farBlend;
                float2 slope=i.slope*swellDetail+ripple*rough;
                float3 n=normalize(float3(-slope.x,1,-slope.y));
                float facing=saturate(dot(n,view));float fresnel=.025+.975*pow(1-facing,5);
                float3 deep=NavalWaterBody();
                // Give the face, trough and thin crest different water tones even
                // from above, where there is very little sky reflection.
                float wind=smoothstep(1,6,_SeaState)*(1-chart);
                float crest=i.world.y/max(.1,_WaveHeight)*swellDetail;
                float face=dot(n.xz,_NavalSunDirection.xz);
                float relief=clamp(.36*crest+1.7*face+1.45*dot(ripple,NavalSwellDirection),-.48,.58);
                deep*=1+wind*relief;
                // Near overhead the reflected sky contributes little. Retain
                // soft ripple contrast using the already pixel-filtered slopes.
                float breeze=smoothstep(0,2,_SeaState);
                float facets=dot(ripple,NavalSwellDirection);
                deep*=1+overhead*(1-.83*wind)*(.38+.62*breeze)*clamp(1.55*facets,-.30,.30);
                deep+=float3(.003,.022,.021)*_NavalDaylight*wind*smoothstep(.08,.58,crest);
                float3 reflection=NavalSky(reflect(-view,n),false);
                float3 sun=_NavalSunDirection;float3 h=normalize(view+sun);
                float highlight=pow(saturate(dot(n,h)),160)*.48;
                float shimmer=pow(saturate(dot(n,h)),18)*.07;
                float3 color=lerp(deep,reflection,fresnel)+_NavalSunColor.rgb*(highlight+shimmer);
                float3 moonHalf=view+_NavalMoonDirection;
                moonHalf*=rsqrt(max(dot(moonHalf,moonHalf),1e-8));
                float moonGlint=saturate(dot(n,moonHalf));
                color+=_NavalMoonColor.rgb*(2.8*pow(moonGlint,320)+.22*pow(moonGlint,48));
                float foam=Whitecaps(i,ripple);
                color=lerp(color,NavalSurfaceLight(float3(0,1,0))*.86,foam*.78);
                return half4(NavalFog(color,i.world),1);
            }
            ENDHLSL
        }
    }
}

Shader "Naval/FunnelSmoke"
{
    Properties
    {
        _WaveTime("Presentation time",Float)=0
        _SeaState("Sea state",Float)=0
        _WaveHeight("Wave height",Float)=0
        _ShipSpeed("Ship speed in knots",Float)=0
        _SteamDemand("Extra steam demand",Float)=0
        [NoScaleOffset] _FunnelNoise("Density and slopes",2D)="gray"{}
        _SmokePhase("Ship phase",Float)=0
        _TailLifetime("Tail lifetime",Float)=48
        _SampleSeconds("Mean seconds per plume sample",Float)=1.2
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" "DisableBatching"="True" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            Cull Off
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Sunlight.hlsl"
            #include "Waves.hlsl"
            TEXTURE2D(_FunnelNoise);
            SAMPLER(sampler_FunnelNoise);
            float _ShipSpeed, _SteamDemand, _SmokePhase, _TailLifetime, _SampleSeconds;
            struct Attributes { float3 outlet:POSITION; float4 puff:TEXCOORD0; };
            struct Varyings
            {
                float4 position:SV_POSITION;
                float4 uv:TEXCOORD0;
                half4 color:COLOR;
                half3 lightAndErosion:TEXCOORD1;
            };

            Varyings vert(Attributes v)
            {
                float load=saturate(abs(_ShipSpeed)/20);
                // Sample a continuous plume more densely near its narrow mouth.
                // dt is the represented time interval (the derivative of age).
                float u=v.puff.z;
                float age=u*(.20+.80*u);
                float t=age*_TailLifetime;
                float dt=_SampleSeconds*(.20+1.60*u);
                float outletRadius=v.puff.w;
                float seed=_SmokePhase*47+dot(v.outlet,float3(.37,.23,.51));
                float emissionPhase=_WaveTime-t+seed;
                // Sample at emission time so a dense patch travels down the plume.
                float pulse=SAMPLE_TEXTURE2D_LOD(_FunnelNoise,sampler_FunnelNoise,
                    float2(emissionPhase*.045,seed+emissionPhase*.016),3).r*2-1;
                float stoking=_SteamDemand*exp(-t*.32);
                float scale=length(TransformObjectToWorldDir(float3(0,1,0),false));
                float3 forward=TransformObjectToWorldDir(float3(0,0,1));
                float2 drift=NavalSwellDirection*(min(_SeaState,12)*.65)
                            -forward.xz*(clamp(_ShipSpeed,-30,30)*.5144);
                float3 center=TransformObjectToWorld(v.outlet);
                float entrained=1-exp(-t/.8);
                float spread=1-exp(-t/9);
                float rise=2.6+load*1.8;
                float buoyancy=1/(1+.06*t);
                float2 eddy=float2(sin(emissionPhase*1.31),cos(emissionPhase*1.09));
                center.xz+=scale*(drift*(t-.8*entrained)+spread*(1+outletRadius)*eddy);
                center.y+=scale*rise*t*buoyancy;
                float radius=outletRadius*(1.18+1.5*spread)+(.49*t)+(2+load*2)*spread;
                radius*=1+(.12*entrained+.22*spread)*pulse;
                // Broad eddies break up the silhouette of the older, wider smoke.
                center+=scale*radius*(.38*entrained+.62*spread)*float3(.35*sin(emissionPhase*.47),
                    .33*sin(emissionPhase*.53)+.15*eddy.x,.35*cos(emissionPhase*.42));
                float3 viewPos=TransformWorldToView(center);
                Varyings o;
                float3 velocity=float3(drift.x*entrained,rise*buoyancy*buoyancy,drift.y*entrained);
                float3 stepVS=mul((float3x3)UNITY_MATRIX_V,velocity)*dt;
                float3 sight=unity_OrthoParams.w>.5 ? float3(0,0,-1) : viewPos/max(length(viewPos),.001);
                float3 projectedStep=stepVS-sight*dot(stepVS,sight);
                float stepLength=length(projectedStep);
                float axisLength=length(projectedStep.xy);
                float2 axis=axisLength>.001 ? projectedStep.xy/axisLength : float2(0,1);
                float2 across=float2(-axis.y,axis.x);
                // Keep neighbouring samples connected even on a narrow, fast-moving plume.
                float axialRadius=max(radius,1.7*stepLength);
                viewPos.xy+=scale*(axis*v.puff.x*axialRadius+across*v.puff.y*radius);
                o.position=TransformWViewToHClip(viewPos);
                // Match the scroll speed between neighbours, with a minimum
                // frequency on elongated quads so they don't smear into streaks.
                float stretch=axialRadius/radius;
                float along=max(.135*dt*axialRadius/max(.01,stepLength),.21*stretch);
                along=min(along,.40+.15*saturate(stretch-1));
                o.uv.xy=v.puff.xy;
                o.uv.zw=v.puff.xy*float2(along,.24+.10*spread)
                    +float2(-.135*emissionPhase,seed+.036*eddy.y);
                float soot=lerp(.102,.036,load)+.085*spread;
                o.color.rgb=soot*(1-.27*stoking)*float3(1,.97,.93)*NavalSurfaceLight(float3(0,1,0));
                float2 sun=mul((float3x3)UNITY_MATRIX_V,_NavalSunDirection).xy*_NavalSunColor.r;
                // The projected flow direction can reverse when viewed end-on.
                // Soften the rotating details there, retaining the radial core.
                float facing=saturate(4*stepLength/max(.001,length(stepVS)));
                o.lightAndErosion=half3(dot(sun,axis),dot(sun,across),.57+.43*spread)*facing;
                // Weight each sample by the length it covers. Overlapping, wider
                // billboards then dilute steadily instead of building a second dense band.
                float dilution=exp(-t/26)/(1+t*.10);
                // End-on, many samples cover the same pixels. Use their projected
                // spacing, retaining a small depth contribution on the plume axis.
                float coverage=max(stepLength,.08*length(stepVS));
                float opticalDepth=lerp(1.35,2.7,load)*dilution*coverage/axialRadius;
                opticalDepth*=1+.65*pulse+.65*stoking;
                float opacity=(1-exp(-opticalDepth))*(1-smoothstep(.65,1,age));
                opacity*=NavalTransmission(center)*smoothstep(.12,1,-viewPos.z/(scale*axialRadius));
                // The largest tail quads often contribute less than one alpha
                // level, especially end-on or in fog. Cull before rasterization.
                o.color.a=opacity*saturate((opacity-.002)*400);
                if(opacity<=.002)o.position=float4(2,2,0,1);
                return o;
            }
            half4 frag(Varyings i):SV_Target
            {
                // One mip-filtered fetch: warped multi-scale density (R) and
                // its signed slopes (GB) for the sunlit folds of the smoke.
                half3 noise=SAMPLE_TEXTURE2D(_FunnelNoise,sampler_FunnelNoise,i.uv.zw).rgb*2-1;
                half2 p=i.uv.xy;
                half radial=saturate(1-dot(p,p));
                half density=radial*saturate(radial*1.12h+noise.r*i.lightAndErosion.z*1.55h);
                half light=1+dot(.50h*p+.45h*noise.gb,i.lightAndErosion.xy);
                return half4(i.color.rgb*light,i.color.a*density);
            }
            ENDHLSL
        }
    }
}

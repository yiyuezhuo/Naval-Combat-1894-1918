Shader "Naval/Wake"
{
    Properties { _WaveTime("Wave time",Float)=0 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            // Bias against the sea at distance, with a slope term for grazing views.
            Offset -0.5, -2
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Sunlight.hlsl"
            #include "Waves.hlsl"
            struct Attributes { float4 positionOS:POSITION; float2 uv:TEXCOORD0; float4 color:COLOR; };
            struct Varyings { float4 positionCS:SV_POSITION;float2 uv:TEXCOORD0;float2 world:TEXCOORD1;float4 color:COLOR; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 w=TransformObjectToWorld(v.positionOS.xyz);
                w.y=NavalWaves(w.xz).x+lerp(.09,.35,saturate(_WaveHeight/4));
                o.positionCS=TransformWorldToHClip(w);
                o.world=w.xz;o.uv=v.uv;o.color=v.color;
                o.color.a*=NavalTransmission(w);
                return o;
            }
            float Hash(float2 p){return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453);}
            float Noise(float2 p)
            {
                float2 cell=floor(p),f=frac(p);f=f*f*(3-2*f);
                return lerp(lerp(Hash(cell),Hash(cell+float2(1,0)),f.x),lerp(Hash(cell+float2(0,1)),Hash(cell+1),f.x),f.y);
            }
            half4 frag(Varyings i):SV_Target
            {
                // Distance behind the first row in hull lengths. It starts under
                // the shell, about .04 lengths ahead of the tip of the stern.
                float aft=i.uv.y;
                float spread=1-.83*exp(-9*aft);
                float across=abs(2*i.uv.x-1)/spread;
                float origin=smoothstep(0,.026,aft);

                // Sample the water, not mirrored ribbon UVs, so foam on the
                // two flanks breaks up independently and stays behind on turns.
                float2 p=i.world;
                float pixel=max(length(ddx(p)),length(ddy(p)));
                float2 drift=float2(.12,-.08)*_WaveTime;
                float eddy=lerp(Noise(p*.13+drift*.27),.5,smoothstep(2,8,pixel));
                float clump=lerp(Noise(p*.47-drift+eddy*2.2),.5,smoothstep(.6,2,pixel));
                float swirl=lerp(Noise(p*1.36+drift*1.4+clump*2),.5,smoothstep(.2,.75,pixel));
                float grain=lerp(Noise(p*4.7-drift+swirl),.5,smoothstep(.06,.24,pixel));
                float turbulence=.28*eddy+.30*clump+.26*swirl+.16*grain;
                float r=max(0,across+.32*(.5-eddy)+.19*(.5-clump)+.10*(.5-swirl));
                float core=exp(-3.9*r*r);
                float streak=(r-.61)*7;
                float flank=exp(-streak*streak)*smoothstep(.45,.67,turbulence);
                float rim=1-smoothstep(.78,1,across);
                float density=saturate(.58+1.85*(turbulence-.5));
                float foam=core*(.24+.78*density)+.36*flank;
                float3 tint=lerp(float3(.20,.50,.53),float3(.94,.98,.95),density);
                return half4(tint*NavalSurfaceLight(float3(0,1,0)),saturate(foam)*rim*origin*i.color.a);
            }
            ENDHLSL
        }
    }
}

Shader "Naval/BowWave"
{
    Properties { _BowSpeed("Speed in knots", Float)=0 }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Waves.hlsl"
            #include "Sunlight.hlsl"

            float _BowSpeed, _BowPhase;
            struct Attributes { float3 pos:POSITION; float3 band:TEXCOORD0; float4 flare:TEXCOORD1; };
            struct Varyings
            {
                float4 pos:SV_POSITION;
                float3 world:TEXCOORD0;
                float2 flow:TEXCOORD1;
                float4 band:TEXCOORD2;
            };

            float Hash(float2 p)
            {
                float3 q=frac(float3(p.xyx)*float3(.1031,.1030,.0973));
                q+=dot(q,q.yzx+33.33);
                return frac((q.x+q.y)*q.z);
            }
            float Noise(float2 p)
            {
                float2 c=floor(p),f=frac(p);
                f=f*f*(3-2*f);
                return lerp(lerp(Hash(c),Hash(c+float2(1,0)),f.x),
                    lerp(Hash(c+float2(0,1)),Hash(c+1),f.x),f.y);
            }
            float Strength(){return saturate(_BowSpeed/18);}
            float Bow(float t){return (.55+.45*smoothstep(0,.06,t))*(1-smoothstep(.09,.43,t));}
            float Stern(float t){return smoothstep(.72,.94,t)*(1-.54*smoothstep(.956,1,t));}
            Varyings vert(Attributes v)
            {
                Varyings o;
                float t=v.band.x,u=v.band.y;
                float scale=length(mul((float3x3)unity_ObjectToWorld,float3(0,1,0)));
                float3 w=TransformObjectToWorld(v.pos);
                float swell=NavalWaves(w.xz).x/max(.01,scale);
                float2 shift=swell>=0 ? v.flare.xy*swell : v.flare.zw*(-swell);
                w=TransformObjectToWorld(v.pos+float3(shift.x,0,shift.y));
                float sea=NavalWaves(w.xz).x;
                float encounter=smoothstep(.05,1.25,sea);
                o.flow=v.pos.xz*float2(1,.67)+float2(_BowPhase,_WaveTime*2);
                float aft=smoothstep(.28,.92,t);
                float lip=.055+min(.32,t*.98)-.21*aft+.09*(Noise(o.flow*.36)-.5);
                float d=u-lip;
                float ridge=exp(-lerp(8,18,aft)*d*d);
                float side=smoothstep(.16,.38,t);
                float height=v.band.z*.27*Strength()*(Bow(t)+.16*side+.29*Stern(t))*ridge;
                height*=.70+.44*Noise(o.flow*.31)+.14*Noise(o.flow*.74)+.48*encounter;
                w.y=sea+lerp(.04,.26,saturate(_WaveHeight/4))+height*scale;
                o.pos=TransformWorldToHClip(w);
                o.world=w;o.band=float4(t,u,lip,encounter);
                return o;
            }

            half4 frag(Varyings i):SV_Target
            {
                float t=i.band.x,u=i.band.y;
                float2 p=i.flow;
                float footprint=max(length(ddx(p)),length(ddy(p)));
                float cloud=Noise(p*.46);
                float churn=lerp(Noise(p*1.5+cloud*2),.5,smoothstep(.22,.85,footprint));
                float bubbles=lerp(Noise(p*5.8+churn),.5,smoothstep(.06,.32,footprint));
                float grain=.38*cloud+.34*churn+.28*bubbles;
                float d=u-i.band.z+.22*(.5-grain);
                float crest=exp(-13*d*d);
                float shoulder=smoothstep(.006,.056,t)*(1-smoothstep(.10,.41,t));
                // A low wet ridge at the stem, with aerated water peeling away aft.
                float breaking=smoothstep(3,15,_BowSpeed+3*i.band.w);
                float froth=saturate(crest*(.13+.84*shoulder)+1.65*(grain-.48)-.16);
                froth*=Bow(t)*breaking*smoothstep(.02,.32,crest);
                // A shallow dark trough at the hull, with flecks on the outer lip.
                // Bring the crest back in as the hull narrows into the stern wash.
                float side=smoothstep(.14,.32,t);
                float stern=Stern(t);
                float patchiness=Noise(p*float2(.42,.16)+churn*.6);
                float flecks=smoothstep(.51,.73,.67*grain+.33*patchiness+.06*stern);
                froth+=side*breaking*crest*(.045*stern+(.38+.25*stern)*flecks);
                float3 n=normalize(cross(ddy(i.world),ddx(i.world)));
                n*=n.y<0?-1:1;
                float3 view=GetWorldSpaceNormalizeViewDir(i.world);
                float fresnel=.035+.965*pow(1-saturate(dot(view,n)),5);
                float trough=exp(-35*u*u)*side*(1-.8*stern);
                float3 deep=NavalWaterBody()*(1-.54*trough);
                deep+=float3(.014,.058,.064)*_NavalDaylight*side*crest*(.48+grain);
                float3 water=lerp(deep,NavalSky(reflect(-view,n),false),fresnel);
                float3 white=NavalSurfaceLight(float3(0,1,0))*float3(.88,.96,.95);
                float wet=Strength()*saturate((.90*Bow(t)+.63*side)*exp(-5*d*d)+.48*trough);
                float alpha=wet+(1-wet)*froth;
                float3 color=lerp(water,white,froth/max(.001,alpha));
                alpha*=(1-smoothstep(.68,1,u))*smoothstep(-.5,-.28,u);
                return half4(color,alpha*NavalTransmission(i.world));
            }
            ENDHLSL
        }
    }
}

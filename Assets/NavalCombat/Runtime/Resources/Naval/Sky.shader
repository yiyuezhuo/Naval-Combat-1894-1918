Shader "Naval/Sky"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Pass
        {
            Cull Off ZWrite Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Sunlight.hlsl"
            struct Attributes { float4 positionOS:POSITION; };
            struct Varyings { float4 positionCS:SV_POSITION; float3 direction:TEXCOORD0; };
            Varyings vert(Attributes v){Varyings o;o.positionCS=TransformObjectToHClip(v.positionOS.xyz);o.direction=v.positionOS.xyz;return o;}
            float CloudNoise(float2 p)
            {
                float2 cell=floor(p),t=frac(p);
                t=t*t*(3-2*t);
                // Integer offsets keep shared corner hashes identical across cells.
                float4 h=frac(sin(dot(cell,float2(37,83))+float4(0,37,83,120))*13918.5);
                return lerp(lerp(h.x,h.y,t.x),lerp(h.z,h.w,t.x),t.y);
            }
            half4 frag(Varyings i):SV_Target
            {
                float3 dir=normalize(i.direction);
                float3 sky=NavalSky(dir,true);
                float2 p=dir.xz*(2.8/(.17+max(dir.y,0)));
                float cover=.52*CloudNoise(p)+.26*CloudNoise(p*2.17)
                           +.14*CloudNoise(p*4.41)+.08*CloudNoise(p*8.85);
                float alpha=smoothstep(.49,.76,cover)*smoothstep(.017,.12,dir.y)
                           * (1-NavalMist())*.63;
                float3 clouds=_NavalAmbient.rgb+(_NavalSunColor.rgb+_NavalMoonColor.rgb)*(.48+.18*cover);
                return half4(lerp(sky,clouds,alpha),1);
            }
            ENDHLSL
        }
    }
}

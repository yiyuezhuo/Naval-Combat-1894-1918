Shader "Naval/ShipVertexColor"
{
    Properties { _Style ("Style",Float)=0 }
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
            #include "DeckPlanks.hlsl"
            float _Style;
            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; float4 color:COLOR; float3 bary:TEXCOORD0; };
            float _ShadeCount,_Freeboard;
            float4 _ShadeBase[24],_ShadeExtent[24];
            // Pairs of (half width, longitudinal station) in local metres.
            float4 _ShadeStrips[128];
            struct Varyings { float4 positionCS:SV_POSITION; float3 normal:TEXCOORD0; float4 color:COLOR; float3 bary:TEXCOORD1; float3 local:TEXCOORD2; float3 world:TEXCOORD3; };
            Varyings vert(Attributes v)
            {
                Varyings o;o.local=v.positionOS.xyz;o.world=TransformObjectToWorld(o.local);
                o.positionCS=TransformWorldToHClip(o.world);o.normal=TransformObjectToWorldNormal(v.normalOS);
                o.color=v.color;o.bary=v.bary;return o;
            }
            float Footprint(float2 p,float3 size)
            {
                if(size.z>.5)return (length(p/size.xy)-1)*min(size.x,size.y);
                float2 q=abs(p)-size.xy;
                return max(q.x,q.y);
            }
            // Outside distances to the footprint and to its projection on the deck.
            // Sweep each trapezoid from base to roof along -ray. The silhouette
            // keeps its four edge normals and gains two edges parallel to the ray.
            float2 OutlineDistances(float2 q,float4 extent,float2 ray,float gap,float roof)
            {
                float2 shift=ray*((gap+roof)*.5);
                float2 span=ray*((roof-gap)*.5);
                float2 across=float2(-ray.y,ray.x)*rsqrt(max(dot(ray,ray),1e-12));
                float2 nearest=1e6;
                int first=(int)extent.w;
                [loop] for(int j=0;j<(int)(-extent.z);j++)
                {
                    float4 strip=_ShadeStrips[first+j];
                    float2 a=strip.xy,b=strip.zw;
                    float2 n=float2(b.y-a.y,a.x-b.x);
                    n*=rsqrt(max(dot(n,n),1e-12));
                    float2 signs=float2(1,-1);
                    float2 sides=(signs*q.x-a.x)*n.x+(q.y-a.y)*n.y;
                    float2 ends=float2(q.y-b.y,a.y-q.y);
                    float contact=max(max(sides.x,sides.y),max(ends.x,ends.y));

                    sides+=signs*n.x*shift.x+n.y*shift.y-abs(signs*n.x*span.x+n.y*span.y);
                    ends+=signs*shift.y-abs(span.y);
                    float projected=max(max(sides.x,sides.y),max(ends.x,ends.y));
                    // Extrema perpendicular to the sweep are unchanged by projection.
                    float2 edge=max(abs(across.x)*a.x+signs*across.y*a.y,
                                    abs(across.x)*b.x+signs*across.y*b.y);
                    float2 crossDistance=signs*dot(across,q)-edge;
                    projected=max(projected,max(crossDistance.x,crossDistance.y));
                    // Bound the soft halo at acute corners (almost transverse edges).
                    float2 lateral=abs(float2(q.x,q.x+shift.x))-max(a.x,b.x)-float2(0,abs(span.x));
                    nearest=min(nearest,max(lateral,float2(contact,projected)));
                }
                return max(0,nearest);
            }
            float2 DeckLight(float3 p,float3 sun,float pixel)
            {
                float ao=1,lit=1;
                float2 ray=sun.xz/max(.12,sun.y);
                [loop] for(int k=0;k<(int)_ShadeCount;k++)
                {
                    float4 bounds=_ShadeBase[k];
                    if(p.y>=bounds.w-.04)continue;
                    float4 extent=_ShadeExtent[k];
                    float3 size=extent.xyz;
                    float2 q=p.xz-bounds.xy;
                    float gap=max(0,bounds.z-p.y);
                    if(size.z<0)
                    {
                        float roof=bounds.w-p.y;
                        float feather=max(.08+.045*roof,pixel*.6);
                        // Include the entire sweep and the short-range contact halo.
                        float2 sweep=ray*(roof*.5);
                        if(any(abs(q+sweep)>size.xy+abs(sweep)+max(5,feather)))continue;
                        float2 distances=OutlineDistances(q,extent,ray,gap,roof);
                        ao=min(ao,1-.48*exp2(-1.65*distances.x-.65*gap));
                        // Feather only outside the union so shared edges never leak light.
                        lit=min(lit,smoothstep(0,feather,distances.y));
                        continue;
                    }
                    float contact=max(0,Footprint(q,size));
                    ao=min(ao,1-.48*exp2(-1.65*contact-.65*gap));
                    // Closest approach to the footprint between the base and roof.
                    float2 scaledRay=ray/size.xy;
                    float z=clamp(-dot(q/size.xy,scaledRay)/max(.00001,dot(scaledRay,scaledRay)),gap,bounds.w-p.y);
                    float d=Footprint(q+ray*z,size);
                    float blur=max(.08+.045*z,pixel*.6);
                    lit=min(lit,smoothstep(-blur,blur,d));
                }
                return float2(ao,lit);
            }
            float3 PaintedShip(Varyings i)
            {
                float3 n=normalize(i.normal),p=i.local,paint=i.color.rgb;
                float pixel=max(.01,length(fwidth(p)));
                float detail=1-smoothstep(.16,.55,pixel);
                float2 shade=1;
                if(n.y>.72 && _ShadeCount>0 && pixel<3)
                    shade=lerp(DeckLight(p,TransformWorldToObjectDir(_NavalSunDirection),pixel),1,smoothstep(1,3,pixel));
                if(_Freeboard>0 && abs(n.y)<.72)
                {
                    if(p.y<_Freeboard && paint.b>paint.r)
                    {
                        paint*=lerp(.47,1,smoothstep(.15,.36,p.y));
                        paint*=.85+.25*saturate(p.y/_Freeboard);
                        float2 port=float2((frac(p.z/3.7)-.5)*3.7,p.y-_Freeboard*.77);
                        paint*=1-.72*detail*(1-smoothstep(.12,.15+pixel*.5,length(port)));
                        paint*=1-.1*detail*exp(-15*abs(port.x)-1.6*abs(port.y+.36));
                    }
                    else paint*=lerp(.68,1,smoothstep(0,1.1,p.y-_Freeboard));
                }
                // Reddish linoleum sheets have transverse retaining strips, not plank seams.
                if(n.y>.9 && all(abs(paint-float3(.31,.082,.049))<.003))
                {
                    float dist=abs(frac(p.z/2.0+.5)-.5)*2.0;
                    float seam=1-smoothstep(.012,.024+pixel*.5,dist);
                    paint=lerp(paint,float3(.39,.24,.09),.55*seam*(1-smoothstep(.04,.18,pixel)));
                }
                paint=NavalDeckPlanks(paint,n.y,p.x,pixel);
                float3 ambient=_NavalAmbient.rgb*shade.x*(.98+.12*n.y);
                float3 direct=_NavalSunColor.rgb*saturate(dot(n,_NavalSunDirection))*.85*lerp(.06,1,shade.y);
                direct+=_NavalMoonColor.rgb*saturate(dot(n,_NavalMoonDirection))*.85;
                return paint*(ambient+direct)*lerp(.68,1,shade.x);
            }
            half4 frag(Varyings i):SV_Target
            {
                if(_Style>3.5)return half4(i.color.rgb,1);
                float3 illumination=NavalSurfaceLight(i.normal);
                float lighting=dot(illumination,float3(.2126,.7152,.0722));
                if(_Style<.5)return half4(NavalFog(PaintedShip(i),i.world),1);
                float3 edge=smoothstep(0,fwidth(i.bary)*1.2,i.bary);float inside=min(edge.x,min(edge.y,edge.z));
                if(_Style<1.5){clip(.95-inside);return half4(float3(.1,.12,.15)*illumination,1);}
                if(_Style>2.5)return half4(lerp(.08,1,inside).xxx*illumination,1);
                float hatch=step(.35,frac((i.positionCS.x+i.positionCS.y)*.22));
                float gray=lighting*lerp(.75,1,hatch);return half4(lerp(.12*lighting,gray,inside).xxx,1);
            }
            ENDHLSL
        }
    }
}

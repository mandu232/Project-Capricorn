// GEKKOU's smoke ribbon, rebuilt from the Blender setup:
//  - material "smoke": grey Principled BSDF, alpha = noise ramp x gradient fade (baked to T_GekkouSmoke by
//    Tools/Characters/bake_gekkou_smoke.py, R channel = alpha)
//  - Wave modifier: height 0.1, width 1.5, narrowness 1.5, speed 0.0625 m/frame, cyclic, along the normal.
//    Here the wave runs along the ribbon (uv.x) instead of from the world origin, so it keeps rippling while the
//    character moves around the level.
Shader "CyberCity/CharacterSmoke"
{
    Properties
    {
        _AlphaTex ("Alpha (R, baked from Blender)", 2D) = "black" {}
        _Color ("Colour", Color) = (0.8, 0.8, 0.8, 1)
        _ShadowColor ("Shadow Colour", Color) = (0.25, 0.26, 0.33, 1)
        _Opacity ("Opacity", Range(0, 4)) = 1
        _RibbonLength ("Ribbon Length (m)", Float) = 0.55
        _WaveHeight ("Wave Height (m)", Float) = 0.1
        _WaveWidth ("Wave Width (m)", Float) = 1.5
        _WaveNarrowness ("Wave Narrowness", Float) = 1.5
        _WaveSpeed ("Wave Speed (m/s)", Float) = 1.875
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Smoke"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_AlphaTex);
            SAMPLER(sampler_AlphaTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _AlphaTex_ST;
                half4 _Color;
                half4 _ShadowColor;
                half _Opacity;
                float _RibbonLength;
                float _WaveHeight;
                float _WaveWidth;
                float _WaveNarrowness;
                float _WaveSpeed;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 normalWS : TEXCOORD1; half fog : TEXCOORD2; };

            // Blender MOD_wave: a gaussian bump travelling outward, repeated every 2*width when cyclic
            float Wave(float d)
            {
                float a = d - _Time.y * _WaveSpeed;
                a = fmod(fmod(a - _WaveWidth, 2 * _WaveWidth) + 2 * _WaveWidth, 2 * _WaveWidth) - _WaveWidth;
                float minfac = exp(-pow(_WaveWidth * _WaveNarrowness, 2));
                float x = a * _WaveNarrowness;
                return exp(-x * x) - minfac;
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 posWS = TransformObjectToWorld(v.positionOS.xyz);
                float3 nWS = normalize(TransformObjectToWorldNormal(v.normalOS));
                posWS += nWS * (_WaveHeight * Wave(v.uv.x * _RibbonLength));
                o.positionCS = TransformWorldToHClip(posWS);
                o.uv = v.uv;
                o.normalWS = nWS;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i, half facing : VFACE) : SV_Target
            {
                half a = SAMPLE_TEXTURE2D(_AlphaTex, sampler_AlphaTex, i.uv).r * _Opacity;
                float3 n = normalize(i.normalWS) * (facing > 0 ? 1 : -1);
                Light l = GetMainLight();
                half ndl = saturate(dot(n, l.direction) * 0.5 + 0.5); // soft wrap: smoke has no hard terminator
                half3 col = lerp(_ShadowColor.rgb, _Color.rgb, ndl) * (l.color * 0.6 + SampleSH(n) * 2.0);
                col = MixFog(col, i.fog);
                return half4(col, saturate(a));
            }
            ENDHLSL
        }
    }
}

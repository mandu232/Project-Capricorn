// Additive glow for VFX cards: neon halos, light pools on the floor, lamp light cones, haze sheets,
// rain and steam particles. Soft-fades where it meets geometry and fades into the scene fog.
// (Solid surfaces use the project's toon shader; this is only for light effects.)
Shader "CyberCity/Glow"
{
    Properties
    {
        _MainTex ("Texture (alpha = mask)", 2D) = "white" {}
        [HDR] _Color ("Color", Color) = (1, 1, 1, 1)
        _EdgeFade ("Fresnel Edge Fade", Range(0, 4)) = 0
        _VerticalFade ("Fade Toward UV v=0", Range(0, 1)) = 0
        _SoftFade ("Soft Depth Fade (m)", Float) = 0.5
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Glow"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half _EdgeFade;
                half _VerticalFade;
                float _SoftFade;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewWS : TEXCOORD2;
                float4 screenPos : TEXCOORD3;
                half fog : TEXCOORD4;
                half4 color : COLOR;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = GetWorldSpaceViewDir(p.positionWS);
                o.screenPos = ComputeScreenPos(p.positionCS);
                o.fog = ComputeFogFactor(p.positionCS.z);
                o.color = v.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                half a = tex.a * i.color.a;
                if (_EdgeFade > 0)
                {
                    half facing = abs(dot(normalize(i.normalWS), normalize(i.viewWS)));
                    a *= pow(facing, _EdgeFade);
                }
                a *= lerp(1.0, saturate(i.uv.y), _VerticalFade);
                if (_SoftFade > 0)
                {
                    float2 suv = i.screenPos.xy / i.screenPos.w;
                    float sceneZ = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                    float selfZ = LinearEyeDepth(i.positionCS.z, _ZBufferParams);
                    a *= saturate((sceneZ - selfZ) / _SoftFade);
                    a *= saturate((selfZ - _ProjectionParams.y) / 0.5);
                }
                half3 c = tex.rgb * _Color.rgb * i.color.rgb * a;
                c = MixFogColor(c, half3(0, 0, 0), i.fog);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}

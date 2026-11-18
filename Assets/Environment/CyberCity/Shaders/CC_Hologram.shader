// Hologram projection: additive, world-space scanlines that scroll upward, flicker,
// a brighter band sweeping through, and a fresnel rim. Panels use a mask texture; text uses plain white.
Shader "CyberCity/Hologram"
{
    Properties
    {
        _MainTex ("Mask (alpha)", 2D) = "white" {}
        [HDR] _Color ("Color", Color) = (0.3, 1.6, 2.0, 1)
        _Opacity ("Opacity", Range(0, 2)) = 0.6
        _ScanDensity ("Scanlines per metre", Float) = 9
        _ScanStrength ("Scanline Strength", Range(0, 1)) = 0.45
        _ScanSpeed ("Scanline Speed", Float) = 0.6
        _SweepSpeed ("Sweep Band Speed", Float) = 0.12
        _Flicker ("Flicker", Range(0, 1)) = 0.12
        _Rim ("Fresnel Rim", Range(0, 4)) = 1.2
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Hologram"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half _Opacity, _ScanStrength, _Flicker, _Rim;
                float _ScanDensity, _ScanSpeed, _SweepSpeed;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                half fog : TEXCOORD3;
                float objY : TEXCOORD4;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.fog = ComputeFogFactor(p.positionCS.z);
                o.objY = v.positionOS.y;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half mask = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).a;
                float t = _Time.y;
                float y = i.positionWS.y;
                half scan = 1.0 - _ScanStrength * (0.5 + 0.5 * sin((y * _ScanDensity - t * _ScanSpeed) * 6.2831853));
                half sweep = 1.0 + 1.5 * exp(-pow(frac(y * 0.05 - t * _SweepSpeed) - 0.5, 2) * 600.0);
                half flick = 1.0 - _Flicker * step(0.93, frac(sin(floor(t * 14.0) * 12.9898) * 43758.5453));
                float3 V = normalize(GetWorldSpaceViewDir(i.positionWS));
                half rim = 1.0 + _Rim * pow(1.0 - abs(dot(normalize(i.normalWS), V)), 3);
                half3 c = _Color.rgb * mask * scan * sweep * flick * rim * _Opacity;
                c = MixFogColor(c, half3(0, 0, 0), i.fog);
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}

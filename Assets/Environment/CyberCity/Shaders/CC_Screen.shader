// Self-lit billboard screen: shows its texture at HDR brightness with scanlines.
// The toon shader's emission is a flat colour, so animated/printed ad images need this instead.
Shader "CyberCity/Screen"
{
    Properties
    {
        _MainTex ("Image", 2D) = "white" {}
        [HDR] _Color ("Tint", Color) = (2, 2, 2, 1)
        _ScanlineCount ("Scanline Count", Float) = 220
        _ScanlineStrength ("Scanline Strength", Range(0, 1)) = 0.25
        _Mono ("Monochrome (image brightness x tint)", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        TEXTURE2D(_MainTex);
        SAMPLER(sampler_MainTex);
        CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_ST;
            half4 _Color;
            float _ScanlineCount;
            half _ScanlineStrength;
            half _Mono;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "Screen"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half fog : TEXCOORD1; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 img = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb;
                img = lerp(img, dot(img, half3(0.3, 0.59, 0.11)).xxx * 1.6, _Mono);
                half3 c = img * _Color.rgb;
                half scan = 1.0 - _ScanlineStrength * (0.5 + 0.5 * sin(i.uv.y * _ScanlineCount * 6.2831853 + _Time.y * 2.0));
                c *= scan;
                c = MixFog(c, i.fog);
                return half4(c, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float4 vert(float4 positionOS : POSITION) : SV_POSITION { return TransformObjectToHClip(positionOS.xyz); }
            half frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { return half4(NormalizeNormalPerPixel(i.normalWS), 0); }
            ENDHLSL
        }
    }
}

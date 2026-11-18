// Fullscreen rain-haze pass (used by a Full Screen Pass renderer feature after post-processing):
// a soft overall blur with a short vertical smear, stronger toward the screen edges.
Shader "CyberCity/RainLens"
{
    Properties
    {
        _Intensity ("Intensity", Range(0, 1)) = 1
        _Blur ("Rain Blur (px)", Float) = 0.45
        _EdgeBlur ("Extra Edge Blur (px)", Float) = 2.2
        _Streak ("Vertical Smear (px)", Float) = 1.2
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always
        ZWrite Off
        Cull Off

        Pass
        {
            Name "RainLens"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _Intensity, _Blur, _EdgeBlur, _Streak;

            half3 Tap(float2 uv) { return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0).rgb; }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float2 px = 1.0 / _ScreenParams.xy;
                float edge = smoothstep(0.3, 0.8, length((uv - 0.5) * float2(1.2, 1.0)));
                float radius = (_Blur + _EdgeBlur * edge) * _Intensity;
                half3 acc = 0;
                float wsum = 0;
                [unroll] for (int y = -2; y <= 2; y++)
                [unroll] for (int x = -1; x <= 1; x++)
                {
                    float w = exp(-(x * x + y * y * 0.35) * 0.6);
                    acc += Tap(uv + float2(x * radius, y * (radius + _Streak * _Intensity * 0.5)) * px) * w;
                    wsum += w;
                }
                return half4(acc / wsum, 1.0);
            }
            ENDHLSL
        }
    }
}

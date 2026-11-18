// Exponential height fog for the CyberCity scene. Drawn on an inverted box parented to the camera:
// it reconstructs each pixel's world position from the depth texture and fogs it by how much
// low, dense air the view ray passes through, so the streets below the platform sink into black.
Shader "CyberCity/HeightFog"
{
    Properties
    {
        _Color ("Deep Fog Color", Color) = (0.004, 0.006, 0.012, 1)
        _ColorTop ("Upper Fog Color", Color) = (0.035, 0.055, 0.095, 1)
        _ColorDepth ("Color Blend Depth (m)", Float) = 25
        _Density ("Density at Base Height", Float) = 0.012
        _Falloff ("Height Falloff (1/m)", Float) = 0.11
        _BaseHeight ("Base Height", Float) = 0
        _MaxDistance ("Max Distance", Float) = 450
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-50" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "HeightFog"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Front

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _ColorTop;
                float _ColorDepth;
                float _Density;
                float _Falloff;
                float _BaseHeight;
                float _MaxDistance;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uv = i.positionCS.xy / _ScaledScreenParams.xy;
                float rawDepth = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                    float depth = rawDepth;
                    bool isSky = rawDepth <= 0.000001;
                #else
                    float depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, rawDepth);
                    bool isSky = rawDepth >= 0.999999;
                #endif
                float3 worldPos = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
                float3 cam = _WorldSpaceCameraPos;
                float3 ray = worldPos - cam;
                float dist = length(ray);
                float3 dir = ray / max(dist, 1e-4);
                dist = isSky ? _MaxDistance : min(dist, _MaxDistance);

                // Integral of density(y) = D * exp(-f * (y - base)) along the ray.
                float f = _Falloff;
                float k = clamp(f * dir.y * dist, -60.0, 60.0);
                float startDensity = _Density * exp(clamp(-f * (cam.y - _BaseHeight), -60.0, 60.0));
                float integral = abs(k) > 1e-3 ? startDensity * dist * (1.0 - exp(-k)) / k : startDensity * dist;
                float fog = 1.0 - exp(-max(integral, 0.0));

                float endY = cam.y + dir.y * dist;
                half t = saturate((_BaseHeight - endY) / _ColorDepth);
                half3 col = lerp(_ColorTop.rgb, _Color.rgb, t);
                return half4(col, saturate(fog) * _Color.a);
            }
            ENDHLSL
        }
    }
}

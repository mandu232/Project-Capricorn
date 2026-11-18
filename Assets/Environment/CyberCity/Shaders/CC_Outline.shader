// Anime-style ink lines, drawn on an inverted box parented to the camera (like the height fog).
// Reconstructs world positions from the depth texture and inks:
//  - silhouettes: a neighbour pixel is much farther away than this one (line stays on the near side)
//  - creases: this pixel is off the straight line through its opposite neighbours (planes stay clean)
// Thresholds are measured in pixel footprints, so line weight stays even at any distance.
// Bright pixels (neon, lit windows) are left un-inked so glows keep a clean edge.
Shader "CyberCity/Outline"
{
    Properties
    {
        _Color ("Line Color", Color) = (0.015, 0.015, 0.04, 0.92)
        _Thickness ("Thickness (px)", Float) = 1.25
        _SilhouetteThreshold ("Silhouette Threshold (relative depth)", Float) = 0.05
        _CreaseThreshold ("Crease Threshold (pixel footprints)", Float) = 0.18
        _CreaseSoftness ("Crease Softness", Float) = 0.25
        _FadeStart ("Fade Start (m)", Float) = 45
        _FadeEnd ("Fade End (m)", Float) = 220
        _BrightCutoff ("Skip Lines Brighter Than", Float) = 0.9
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-60" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "Outline"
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
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Thickness;
                float _SilhouetteThreshold;
                float _CreaseThreshold;
                float _CreaseSoftness;
                float _FadeStart;
                float _FadeEnd;
                float _BrightCutoff;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }

            bool IsSky(float raw)
            {
                #if UNITY_REVERSED_Z
                    return raw <= 0.000001;
                #else
                    return raw >= 0.999999;
                #endif
            }

            float3 WorldAt(float2 uv, out bool sky)
            {
                float raw = SampleSceneDepth(uv);
                sky = IsSky(raw);
                #if !UNITY_REVERSED_Z
                    raw = lerp(UNITY_NEAR_CLIP_VALUE, 1, raw);
                #endif
                return ComputeWorldSpacePosition(uv, raw, UNITY_MATRIX_I_VP);
            }

            float OffLine(float3 p0, float3 a, float3 b)
            {
                float3 d = b - a;
                float len = length(d);
                if (len < 1e-5) return 0;
                return length(cross(p0 - a, d / len));
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uv = i.positionCS.xy / _ScaledScreenParams.xy;
                float2 px = _Thickness / _ScaledScreenParams.xy;
                bool s0, sL, sR, sU, sD;
                float3 p0 = WorldAt(uv, s0);
                if (s0) return 0;
                float3 pL = WorldAt(uv - float2(px.x, 0), sL);
                float3 pR = WorldAt(uv + float2(px.x, 0), sR);
                float3 pD = WorldAt(uv - float2(0, px.y), sD);
                float3 pU = WorldAt(uv + float2(0, px.y), sU);

                float3 cam = _WorldSpaceCameraPos;
                float d0 = distance(p0, cam);
                float dL = sL ? 1e6 : distance(pL, cam);
                float dR = sR ? 1e6 : distance(pR, cam);
                float dD = sD ? 1e6 : distance(pD, cam);
                float dU = sU ? 1e6 : distance(pU, cam);

                // silhouette on the near side only
                float farther = max(max(dL, dR), max(dD, dU)) - d0;
                float nearer = d0 - min(min(dL, dR), min(dD, dU));
                float sil = step(_SilhouetteThreshold, farther / d0);
                bool farSide = nearer / d0 > _SilhouetteThreshold;

                // crease: deviation from collinearity, in units of the pixel footprint
                float footprint = d0 * 2.0 * _Thickness / (unity_CameraProjection._m11 * _ScaledScreenParams.y);
                float crease = 0;
                if (!farSide && !(sL || sR || sU || sD))
                {
                    float c = max(OffLine(p0, pL, pR), OffLine(p0, pD, pU)) / footprint;
                    crease = smoothstep(_CreaseThreshold, _CreaseThreshold + _CreaseSoftness, c);
                }

                float edge = max(sil, crease);
                edge *= 1.0 - smoothstep(_FadeStart, _FadeEnd, d0);
                half3 scene = SampleSceneColor(uv);
                half lum = max(scene.r, max(scene.g, scene.b)); // saturated neon has low luminance but a hot channel
                edge *= 1.0 - smoothstep(_BrightCutoff * 0.6, _BrightCutoff, lum);
                return half4(_Color.rgb, edge * _Color.a);
            }
            ENDHLSL
        }
    }
}

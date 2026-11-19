// Wet film over the street: screen-space ray-marched reflections of the opaque scene
// (neon, windows, lamps, screens), masked into puddles and damp patches, rippled by rain and
// smeared vertically like painted anime street reflections. Also darkens the ground where wet.
// Needs the camera depth + opaque textures. Things off-screen or transparent are not reflected.
Shader "CyberCity/WetFloor"
{
    Properties
    {
        _Mask ("Wetness Mask (R)", 2D) = "white" {}
        _TileSize ("Mask Tile Size (m)", Float) = 7
        _Reflectivity ("Puddle Reflectivity", Range(0, 2)) = 1.0
        _DampReflectivity ("Damp Reflectivity", Range(0, 1)) = 0.3
        _Darken ("Puddle Darkening", Range(0, 1)) = 0.45
        _Tint ("Reflection Tint", Color) = (0.85, 0.9, 1, 1)
        _MinFresnel ("Minimum Fresnel", Range(0, 1)) = 0.12
        _Streak ("Vertical Streak (screen uv)", Float) = 0.01
        _Ripple ("Ripple Strength", Float) = 0.06
        _RippleScale ("Ripple Scale", Float) = 3.0
        _StepStart ("Ray Step Start (m)", Float) = 0.15
        _StepGrowth ("Ray Step Growth", Float) = 1.09
        [Toggle] _Debug ("Debug: show raw reflection", Float) = 0
        _RainRings ("Raindrop Ring Strength", Float) = 0.6
        _PuddleMin ("Puddle Mask Low (matte below)", Range(0, 1)) = 0.35
        _PuddleMax ("Puddle Mask High (full puddle)", Range(0, 1)) = 0.6
        _DampDarken ("Damp Darkening", Range(0, 1)) = 0.12
        _RainCover ("Rain Cover Heightmap (R = top surface y)", 2D) = "black" {}
        _RainCoverRect ("Rain Cover Rect (minX, minZ, 1/sizeX, 1/sizeZ)", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-70" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }

        Pass
        {
            Name "WetFloor"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            TEXTURE2D(_Mask);
            SAMPLER(sampler_Mask);
            TEXTURE2D(_RainCover);
            SAMPLER(sampler_RainCover);

            CBUFFER_START(UnityPerMaterial)
                float4 _Mask_ST;
                float _TileSize;
                half _Reflectivity;
                half _DampReflectivity;
                half _Darken;
                half4 _Tint;
                half _MinFresnel;
                float _Streak;
                float _Ripple;
                float _RippleScale;
                float _StepStart;
                float _StepGrowth;
                float _Debug;
                float _RainRings;
                half _PuddleMin;
                half _PuddleMax;
                half _DampDarken;
                float4 _RainCoverRect;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half fog : TEXCOORD1; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + 1), f.x), f.y);
            }

            // Expanding raindrop rings: one drop per ~0.35 m cell per layer, each at its own phase.
            // xy = outward normal tilt, z = ring brightness.
            float3 RainRings(float2 p, float t)
            {
                float3 sum = 0;
                [unroll] for (int layer = 0; layer < 3; layer++)
                {
                    float2 q = p * 2.9 + layer * 7.31;
                    float2 id = floor(q);
                    float2 d = frac(q) - (float2(Hash(id + 1.3), Hash(id + 5.9)) * 0.6 + 0.2);
                    float age = frac(t * (0.8 + 0.3 * layer) + Hash(id + layer * 3.7));
                    float dist = length(d);
                    float w = exp(-pow((dist - age * 0.42) / 0.025, 2)) * (1 - age) * (1 - age);
                    sum += float3(d / max(dist, 1e-3) * w, w);
                }
                return sum;
            }

            // 1 under a roof / canopy / deck above, 0 in the open. The builder bakes the y of the topmost
            // surface seen from the sky into _RainCover; a floor well below that surface gets no rain.
            half RainCover(float3 wp)
            {
                float2 cuv = (wp.xz - _RainCoverRect.xy) * _RainCoverRect.zw;
                if (any(cuv < 0) || any(cuv > 1)) return 0;
                float top = SAMPLE_TEXTURE2D_LOD(_RainCover, sampler_RainCover, cuv, 0).r;
                return smoothstep(0.4, 1.0, top - wp.y);
            }

            float2 ToScreen(float3 wp, out float eyeZ)
            {
                float4 cs = TransformWorldToHClip(wp);
                eyeZ = cs.w;
                float4 sp = ComputeScreenPos(cs);
                return sp.xy / sp.w;
            }

            float SceneEyeDepth(float2 uv)
            {
                float raw = SAMPLE_TEXTURE2D_X_LOD(_CameraDepthTexture, sampler_CameraDepthTexture, UnityStereoTransformScreenSpaceTex(uv), 0).r;
                return LinearEyeDepth(raw, _ZBufferParams);
            }

            half3 SceneColorLod(float2 uv)
            {
                return SAMPLE_TEXTURE2D_X_LOD(_CameraOpaqueTexture, sampler_CameraOpaqueTexture, UnityStereoTransformScreenSpaceTex(saturate(uv)), 0).rgb;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 W = i.positionWS;
                // mask: distinct puddles (~1) over damp concrete (~0.15); only the puddles stay glossy
                half m = smoothstep(_PuddleMin, _PuddleMax, SAMPLE_TEXTURE2D(_Mask, sampler_Mask, W.xz / _TileSize).r);
                half rain = 1 - RainCover(W);
                m *= lerp(0.2, 1.0, rain);                       // sheltered floor is mostly dry
                half wet = lerp(_DampReflectivity, _Reflectivity, m) * lerp(0.3, 1.0, rain);

                // rain ripples: flatter in deep puddles, rougher on damp concrete; still water under cover
                float2 q = W.xz * _RippleScale;
                float t = _Time.y;
                float2 rn = float2(Noise(q + t * 0.9) - Noise(q * 2.3 - t * 1.3), Noise(q.yx * 1.7 - t * 0.8) - Noise(q * 3.1 + t));
                float rough = _Ripple * lerp(1.6, 0.6, m) * lerp(0.1, 1.0, rain);
                float3 N = normalize(float3(rn.x * rough, 1, rn.y * rough));
                float3 rings = RainRings(W.xz, t) * _RainRings * m * rain; // drop rings only where rain reaches pooled water
                N = normalize(N + float3(rings.x, 0, rings.y));

                float3 V = normalize(W - _WorldSpaceCameraPos);
                float3 R = reflect(V, N);
                half fres = max(_MinFresnel, 0.04 + 0.96 * pow(1 - saturate(dot(-V, N)), 5));

                // ray march the reflected ray against the depth buffer
                float3 p = W + R * 0.03;
                float stepLen = _StepStart;
                bool hit = false;
                float2 huv = 0;
                [loop]
                for (int k = 0; k < 56; k++)
                {
                    float3 prev = p;
                    p += R * stepLen;
                    stepLen *= _StepGrowth;
                    float rz;
                    float2 uv = ToScreen(p, rz);
                    if (rz <= 0 || uv.x < 0 || uv.x > 1 || uv.y < 0 || uv.y > 1) break;
                    float diff = rz - SceneEyeDepth(uv);
                    if (diff > 0 && diff < stepLen * 2.0 + 0.4)
                    {
                        float3 a = prev, b = p;
                        [unroll]
                        for (int j = 0; j < 5; j++)
                        {
                            float3 mid = (a + b) * 0.5;
                            float mz;
                            float2 mu = ToScreen(mid, mz);
                            if (mz > SceneEyeDepth(mu)) b = mid; else a = mid;
                        }
                        float bz;
                        huv = ToScreen(b, bz);
                        hit = true;
                        break;
                    }
                }

                half3 refl = 0;
                if (hit)
                {
                    half3 acc = 0;
                    half wsum = 0;
                    [unroll]
                    for (int s = -4; s <= 4; s++)
                    {
                        half w = exp(-abs(s) * 0.4);
                        acc += SceneColorLod(huv + float2(0, s * _Streak)) * w;
                        wsum += w;
                    }
                    refl = acc / wsum;
                    float2 e = smoothstep(0, 0.06, huv) * smoothstep(1, 0.94, huv);
                    refl *= e.x * e.y;
                }

                if (_Debug > 0.5) return half4(hit ? refl : half3(1, 0, 1) * 0.2, 1);
                // puddles act as near-mirrors (replace the ground), damp patches only add a sheen
                half mirror = saturate(wet * lerp(fres, 1.0, 0.5 * m));
                half3 col = refl * _Tint.rgb * mirror + rings.z * 0.06 * _Tint.rgb; // rings catch a little light
                col = MixFogColor(col, half3(0, 0, 0), i.fog);
                return half4(col, max(saturate(_DampDarken * rain + _Darken * m), mirror)); // wet ground is darker, puddles most
            }
            ENDHLSL
        }
    }
}

// Anime-style night sky: purple-blue gradient, a dull city glow on the horizon, a big soft moon
// with a halo, and cel-shaded clouds (hard-edged bands) whose edges catch the moonlight.
Shader "CyberCity/AnimeSky"
{
    Properties
    {
        _TopColor ("Top", Color) = (0.02, 0.015, 0.07, 1)
        _HorizonColor ("Horizon", Color) = (0.12, 0.08, 0.26, 1)
        [HDR] _CityGlow ("City Glow", Color) = (0.2, 0.1, 0.4, 1)
        _CloudDark ("Cloud Shadow", Color) = (0.03, 0.025, 0.08, 1)
        _CloudMid ("Cloud Body", Color) = (0.08, 0.06, 0.18, 1)
        _CloudLit ("Cloud Moonlit Edge", Color) = (0.35, 0.3, 0.6, 1)
        _CloudScale ("Cloud Scale", Float) = 1.6
        _CloudCover ("Cloud Cover", Range(0, 1)) = 0.52
        _CloudEdge ("Cloud Edge Sharpness", Range(0.001, 0.2)) = 0.015
        _Drift ("Drift Speed", Float) = 0.004
        _MoonDir ("Moon Direction", Vector) = (-0.3, 0.8, 0.5, 0)
        _MoonSize ("Moon Angular Radius (rad)", Range(0.01, 0.2)) = 0.075
        [HDR] _MoonColor ("Moon Color", Color) = (2.2, 2.0, 2.8, 1)
        [HDR] _MoonHalo ("Moon Halo", Color) = (0.35, 0.3, 0.7, 1)
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _TopColor, _HorizonColor, _CityGlow, _CloudDark, _CloudMid, _CloudLit, _MoonColor, _MoonHalo;
                float4 _MoonDir;
                float _CloudScale, _CloudCover, _CloudEdge, _Drift, _MoonSize;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.dir = v.positionOS.xyz;
                return o;
            }

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + 1), f.x), f.y);
            }

            float Fbm(float2 p)
            {
                float s = 0, a = 0.5;
                for (int k = 0; k < 5; k++) { s += Noise(p) * a; p = p * 2.03 + 17.1; a *= 0.5; }
                return s;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float up = saturate(d.y);
                half3 col = lerp(_HorizonColor.rgb, _TopColor.rgb, pow(up, 0.45));
                col += _CityGlow.rgb * exp(-abs(d.y) * 7.0);

                // moon: flat cel disc with soft crater blotches + two-step halo
                float3 md = normalize(_MoonDir.xyz);
                float ang = acos(clamp(dot(d, md), -1.0, 1.0));
                float moonMask = 1.0 - smoothstep(_MoonSize - 0.002, _MoonSize, ang);
                float3 mx = normalize(cross(md, float3(0, 1, 0)));
                float3 my = cross(mx, md);
                float2 mp = float2(dot(d, mx), dot(d, my)) / _MoonSize;
                float crater = smoothstep(0.55, 0.62, Fbm(mp * 2.2 + 3.0));
                half3 moon = _MoonColor.rgb * (1.0 - 0.22 * crater) * (0.92 + 0.08 * saturate(1 - length(mp)));
                col += _MoonHalo.rgb * (exp(-ang * 9.0) * 0.6 + exp(-ang * 30.0) * 0.8);
                col = lerp(col, moon, moonMask);

                if (d.y > 0.0)
                {
                    float2 uv = d.xz / (d.y + 0.12) * _CloudScale + _Time.y * _Drift;
                    float n = Fbm(uv);
                    float body = smoothstep(_CloudCover, _CloudCover + _CloudEdge, n);
                    float core = smoothstep(_CloudCover + 0.1, _CloudCover + 0.1 + _CloudEdge, n);
                    // thin rim along every cloud edge; it brightens toward the moon (moon-lit edges)
                    float rim = body * (1 - smoothstep(_CloudCover + 0.025, _CloudCover + 0.025 + _CloudEdge, n));
                    float nearMoon = exp(-ang * 2.2);
                    half3 cloud = lerp(_CloudMid.rgb, _CloudDark.rgb, core);
                    cloud = lerp(cloud, _CloudLit.rgb, rim * (0.25 + 0.75 * nearMoon));
                    cloud += _MoonHalo.rgb * nearMoon * 0.25 * (1 - core);
                    // underside glow from the city near the horizon
                    cloud += _CityGlow.rgb * 0.35 * smoothstep(0.5, 0.05, up) * (1 - core);
                    float fade = smoothstep(0.02, 0.18, d.y);
                    col = lerp(col, cloud, body * fade);
                }
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}

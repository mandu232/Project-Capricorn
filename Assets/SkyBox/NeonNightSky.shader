// Purple night sky for neon scenes: vertical gradient, glowing horizon band, stars and a moon.
Shader "Skybox/NeonNight"
{
    Properties
    {
        _TopColor ("Top Color", Color) = (0.03, 0.01, 0.10, 1)
        _HorizonColor ("Horizon Color", Color) = (0.45, 0.10, 0.55, 1)
        _BottomColor ("Bottom Color", Color) = (0.02, 0.01, 0.05, 1)
        _TopExponent ("Top Gradient Exponent", Range(0.1, 4)) = 0.6
        [HDR] _GlowColor ("Horizon Glow Color", Color) = (1.2, 0.25, 1.0, 1)
        _GlowSharpness ("Horizon Glow Sharpness", Range(1, 60)) = 14

        _StarScale ("Star Grid Scale", Range(20, 400)) = 160
        _StarDensity ("Star Density", Range(0, 0.3)) = 0.06
        _StarBrightness ("Star Brightness", Range(0, 4)) = 1.4

        _MoonDirection ("Moon Direction", Vector) = (-0.4, 0.45, 0.8, 0)
        _MoonSize ("Moon Size", Range(0.001, 0.1)) = 0.025
        [HDR] _MoonColor ("Moon Color", Color) = (2.0, 1.4, 2.4, 1)
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            half4 _TopColor, _HorizonColor, _BottomColor, _GlowColor, _MoonColor;
            float _TopExponent, _GlowSharpness;
            float _StarScale, _StarDensity, _StarBrightness;
            float4 _MoonDirection;
            float _MoonSize;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 dir : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float Hash(float3 p)
            {
                return frac(sin(dot(p, float3(127.1, 311.7, 74.7))) * 43758.5453);
            }

            float3 Hash3(float3 p)
            {
                return float3(Hash(p), Hash(p + 17.31), Hash(p + 41.73));
            }

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float up = saturate(d.y);
                float down = saturate(-d.y);

                // Base gradient: horizon -> top, and horizon -> bottom below the horizon line.
                float3 col = lerp(_HorizonColor.rgb, _TopColor.rgb, pow(up, _TopExponent));
                col = lerp(col, _BottomColor.rgb, saturate(down * 6.0));

                // Neon haze glowing along the horizon.
                col += _GlowColor.rgb * exp(-abs(d.y) * _GlowSharpness);

                // Stars: one candidate per grid cell, jittered inside the cell, fading near the horizon.
                float3 p = d * _StarScale;
                float3 cell = floor(p);
                float3 offset = frac(p) - 0.5 - (Hash3(cell) - 0.5) * 0.6;
                float isStar = step(1.0 - _StarDensity, Hash(cell));
                float star = isStar * (1.0 - smoothstep(0.0, 0.12, length(offset)));
                col += star * _StarBrightness * saturate(d.y * 4.0) * (0.5 + Hash(cell + 3.1));

                // Moon disk with a soft halo.
                float3 moonDir = normalize(_MoonDirection.xyz);
                float moonDist = distance(d, moonDir);
                float disk = 1.0 - smoothstep(_MoonSize * 0.85, _MoonSize, moonDist);
                float halo = exp(-moonDist / (_MoonSize * 3.0)) * 0.35;
                col += _MoonColor.rgb * (disk + halo);

                return half4(col, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}

Shader "Hidden/FullScreenBlur"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off
        ZTest Always
        Cull Off

        // ── Pass 0: Bokeh disc blur ───────────────────────────────────────
        // 25-tap Poisson disc — more samples = smoother, rounder bokeh discs.
        // _BlurStrength is now in pixels (screen-space radius), not raw UV,
        // so strength 10 = 10px blur radius regardless of resolution.
        Pass
        {
            Name "FullScreenBokehBlur"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _BlurStrength;

            // 25-tap Poisson disc sampled across a unit circle.
            // More taps = smoother bokeh edges, less banding.
            static const float2 poissonDisk[25] =
            {
                float2( 0.000,  0.000),

                // Ring 1 — tight inner samples
                float2( 0.357,  0.000),
                float2( 0.220,  0.285),
                float2(-0.110,  0.339),
                float2(-0.332,  0.117),
                float2(-0.332, -0.117),
                float2(-0.110, -0.339),
                float2( 0.220, -0.285),

                // Ring 2 — mid samples
                float2( 0.714,  0.000),
                float2( 0.572,  0.440),
                float2( 0.152,  0.700),
                float2(-0.285,  0.637),
                float2(-0.639,  0.330),
                float2(-0.714,  0.000),
                float2(-0.639, -0.330),
                float2(-0.285, -0.637),
                float2( 0.152, -0.700),
                float2( 0.572, -0.440),

                // Ring 3 — outer edge samples define the bokeh shape
                float2( 1.000,  0.000),
                float2( 0.809,  0.588),
                float2( 0.309,  0.951),
                float2(-0.309,  0.951),
                float2(-0.809,  0.588),
                float2(-1.000,  0.000),
                float2(-0.809, -0.588),
            };

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;

                // Convert strength from pixels to UV space so the blur radius
                // is resolution-independent — strength 10 = 10px at any res.
                float2 spread = (_BlurStrength * 0.5) * _BlitTexture_TexelSize.xy;

                half4 col = 0;

                UNITY_UNROLL
                for (int i = 0; i < 25; i++)
                    col += SAMPLE_TEXTURE2D(_BlitTexture, sampler_LinearClamp,
                                           uv + poissonDisk[i] * spread);

                return col / 25.0;
            }
            ENDHLSL
        }
    }
}

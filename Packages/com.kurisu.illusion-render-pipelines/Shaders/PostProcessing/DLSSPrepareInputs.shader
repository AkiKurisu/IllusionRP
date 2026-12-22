Shader "Hidden/IllusionRP/DLSS/PrepareInputs"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZTest Always
        ZWrite Off
        Cull Off

        Pass
        {
            Name "PrepareInputs"

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _USE_DRAW_PROCEDURAL
            #pragma multi_compile _ _DLSS_COLOR_ARRAY
            #pragma multi_compile _ _DLSS_DEPTH_ARRAY
            #pragma multi_compile _ _DLSS_MOTION_ARRAY

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            #if defined(_DLSS_COLOR_ARRAY)
            TEXTURE2D_ARRAY(_DlssInputColor);
            #else
            TEXTURE2D(_DlssInputColor);
            #endif
            #if defined(_DLSS_DEPTH_ARRAY)
            TEXTURE2D_ARRAY(_DlssInputDepth);
            #else
            TEXTURE2D(_DlssInputDepth);
            #endif
            #if defined(_DLSS_MOTION_ARRAY)
            TEXTURE2D_ARRAY(_DlssInputMotion);
            #else
            TEXTURE2D(_DlssInputMotion);
            #endif
            float _DlssEyeSlice;

            struct Attributes
            {
                uint vertexID : SV_VertexID;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Outputs
            {
                float4 color : SV_Target0;
                float2 motion : SV_Target1;
                float depth : SV_Target2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.positionCS = GetFullScreenTriangleVertexPosition(input.vertexID);
                output.uv = GetFullScreenTriangleTexCoord(input.vertexID);
                return output;
            }

            Outputs Frag(Varyings input)
            {
                Outputs output;
                float slice = _DlssEyeSlice;
                #if defined(_DLSS_COLOR_ARRAY)
                output.color = SAMPLE_TEXTURE2D_ARRAY(_DlssInputColor,
                    sampler_LinearClamp, input.uv, slice);
                #else
                output.color = SAMPLE_TEXTURE2D(_DlssInputColor,
                    sampler_LinearClamp, input.uv);
                #endif
                #if defined(_DLSS_DEPTH_ARRAY)
                output.depth = SAMPLE_TEXTURE2D_ARRAY(_DlssInputDepth,
                    sampler_PointClamp, input.uv, slice).r;
                #else
                output.depth = SAMPLE_TEXTURE2D(_DlssInputDepth,
                    sampler_PointClamp, input.uv).r;
                #endif
                #if defined(_DLSS_MOTION_ARRAY)
                output.motion = SAMPLE_TEXTURE2D_ARRAY(_DlssInputMotion,
                    sampler_PointClamp, input.uv, slice).xy;
                #else
                output.motion = SAMPLE_TEXTURE2D(_DlssInputMotion,
                    sampler_PointClamp, input.uv).xy;
                #endif
                return output;
            }
            ENDHLSL
        }

        Pass
        {
            Name "CopyToSlice"

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex VertCopy
            #pragma fragment FragCopy
            #pragma multi_compile _ _USE_DRAW_PROCEDURAL

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_DlssCopySource);

            struct CopyAttributes
            {
                uint vertexID : SV_VertexID;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct CopyVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            CopyVaryings VertCopy(CopyAttributes input)
            {
                CopyVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.positionCS = GetFullScreenTriangleVertexPosition(input.vertexID);
                output.uv = GetFullScreenTriangleTexCoord(input.vertexID);
                return output;
            }

            float4 FragCopy(CopyVaryings input) : SV_Target
            {
                return SAMPLE_TEXTURE2D(_DlssCopySource, sampler_LinearClamp, input.uv);
            }
            ENDHLSL
        }
    }
    Fallback Off
}

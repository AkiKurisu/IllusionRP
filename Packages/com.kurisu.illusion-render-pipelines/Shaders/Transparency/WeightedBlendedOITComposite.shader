Shader "Hidden/WeightedBlendedOITComposite"
{
	SubShader
	{
		Tags { "RenderPipeline"="UniversalPipeline" }

		Pass
		{
			Name "Blend Color"
			
			Blend OneMinusSrcAlpha SrcAlpha
			ZTest Off
			ZWrite Off
			ZClip Off
			Cull Off
			
			HLSLPROGRAM
			#pragma exclude_renderers gles gles3 glcore
            #pragma target 4.5
			
			#pragma vertex Vert
			#pragma fragment Frag

			#pragma multi_compile_local_fragment _ _ILLUSION_OIT_MSAA
			
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
			#include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
			#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/ShaderVariables.hlsl"

#if defined(_ILLUSION_OIT_MSAA)
			FRAMEBUFFER_INPUT_FLOAT_MS(0);
			FRAMEBUFFER_INPUT_FLOAT_MS(1);

			float4 Frag(Varyings input, uint sampleIndex : SV_SampleIndex) : SV_Target
#else
			FRAMEBUFFER_INPUT_FLOAT(0);
			FRAMEBUFFER_INPUT_FLOAT(1);

			float4 Frag(Varyings input) : SV_Target
#endif
			{
				UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
#if defined(_ILLUSION_OIT_MSAA)
				float4 accum = LOAD_FRAMEBUFFER_INPUT_MS(0, sampleIndex, input.positionCS.xy);
				float reveal = LOAD_FRAMEBUFFER_INPUT_MS(1, sampleIndex, input.positionCS.xy).x;
#else
				float4 accum = LOAD_FRAMEBUFFER_INPUT(0, input.positionCS.xy);
				float reveal = LOAD_FRAMEBUFFER_INPUT(1, input.positionCS.xy).x;
#endif
				
				// Blend Func: GL_ONE_MINUS_SRC_ALPHA, GL_SRC_ALPHA
				float3 finalColor = accum.rgb * (GetCurrentExposureMultiplier() / clamp(accum.a, float(1e-4), float(5e4)));
				return half4(finalColor, reveal);
			}
			ENDHLSL
		}
	} 
}

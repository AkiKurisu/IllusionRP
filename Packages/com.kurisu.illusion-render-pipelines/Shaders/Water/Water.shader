// Made with Amplify Shader Editor v1.9.9.16
// Available at the Unity Asset Store - http://u3d.as/y3X 
Shader "Universal Render Pipeline/Water"
{
	Properties
	{
		_Metallic( "Metallic", Range( 0, 1 ) ) = 0
		[NoScaleOffset][Normal] _Normal_Map( "Normal Map", 2D ) = "bump" {}
		_NormalTiling1( "NormalTiling1", Float ) = 0.0025
		_NormalTiling2( "NormalTiling2", Float ) = 0.01
		_NormalMapStrength( "NormalMapStrength", Range( 0, 1 ) ) = 0
		_OffsetSpeed( "OffsetSpeed", Float ) = 0
		[NoScaleOffset] _Blend_Map( "Blend Map", 2D ) = "white" {}
		_BlendTiling( "BlendTiling", Float ) = 0
		_RefractionFade( "RefractionFade", Vector ) = ( 2.3, 17.78, 0, 0 )
		_RefractIntensity( "RefractIntensity", Range( 0, 5 ) ) = 1
		_EdgeFade( "EdgeFade", Range( 0, 1 ) ) = 0.2
		_EdgeColor( "EdgeColor", Color ) = ( 0, 0.7647059, 1, 0 )
		_WaterDepthRange( "WaterDepthRange", Vector ) = ( 0, 0, 0, 0 )
		_ColorBright( "ColorBright", Color ) = ( 0.1137255, 0.4784314, 0.6235294, 0 )
		_ColorDeep( "ColorDeep", Color ) = ( 0.09411765, 0.3098039, 0.254902, 0 )
		_ColorAlpha( "ColorAlpha", Range( 0, 1 ) ) = 0
		_BlendOffsetSpeed( "BlendOffsetSpeed", Vector ) = ( 0, 0, 0, 0 )


		//_TransmissionShadow( "Transmission Shadow", Range( 0, 1 ) ) = 0.5
		//_TransStrength( "Trans Strength", Range( 0, 50 ) ) = 1
		//_TransNormal( "Trans Normal Distortion", Range( 0, 1 ) ) = 0.5
		//_TransScattering( "Trans Scattering", Range( 1, 50 ) ) = 2
		//_TransDirect( "Trans Direct", Range( 0, 1 ) ) = 0.9
		//_TransAmbient( "Trans Ambient", Range( 0, 1 ) ) = 0.1
		//_TransShadow( "Trans Shadow", Range( 0, 1 ) ) = 0.5

		//_TessPhongStrength( "Tess Phong Strength", Range( 0, 1 ) ) = 0.5
		//_TessValue( "Tess Max Tessellation", Range( 1, 32 ) ) = 16
		//_TessMin( "Tess Min Distance", Float ) = 10
		//_TessMax( "Tess Max Distance", Float ) = 25
		//_TessEdgeLength ( "Tess Edge length", Range( 2, 50 ) ) = 16
		//_TessMaxDisp( "Tess Max Displacement", Float ) = 25

		//_InstancedTerrainNormals("Instanced Terrain Normals", Float) = 1.0

		[ToggleOff(_SPECULARHIGHLIGHTS_OFF)] _SpecularHighlights("Specular Highlights", Float) = 1.0
		[ToggleOff] _EnvironmentReflections("Environment Reflections", Float) = 1.0
		//[ToggleUI] _ReceiveShadows("Receive Shadows", Float) = 1.0
		[WaterReflectionMode] _WaterReflectionMode("Water Reflection Mode", Float) = 0
		[Header(Path Tracing)]
		_Ior("IOR", Range(1, 2)) = 1.333
		_PathTracingSmoothness("Smoothness", Range(0, 1)) = 0.95
		_TransmittanceColor("Absorption Color", Color) = (0.67, 0.94, 0.98, 1)
		_TransmittanceDistance("Absorption Distance", Float) = 2

        // Depth passes
        [HideInInspector] _StencilRefDepth("_StencilRefDepth", Int) = 4 // IllusionStencilUsage.TraceReflectionRay
		[HideInInspector] _StencilWriteMaskDepth("_StencilWriteMaskDepth", Int) = 5 // IllusionStencilUsage.ForwardGBufferWriteMask

		[HideInInspector] _QueueOffset("_QueueOffset", Float) = 0
        [HideInInspector] _QueueControl("_QueueControl", Float) = -1

        [HideInInspector][NoScaleOffset] unity_Lightmaps("unity_Lightmaps", 2DArray) = "" {}
        [HideInInspector][NoScaleOffset] unity_LightmapsInd("unity_LightmapsInd", 2DArray) = "" {}
        [HideInInspector][NoScaleOffset] unity_ShadowMasks("unity_ShadowMasks", 2DArray) = "" {}

		//[HideInInspector][ToggleUI] _AddPrecomputedVelocity("Add Precomputed Velocity", Float) = 1

		//[HideInInspector] _XRMotionVectorsPass("_XRMotionVectorsPass", Float) = 1
	}

	SubShader
	{
		LOD 0

		

		

		Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" "UniversalMaterialType"="Lit" }

		Cull Back
		ZWrite Off
		ZTest LEqual
		Offset 0 , 0
		AlphaToMask Off

		

		HLSLINCLUDE
		#pragma target 3.5
		#pragma prefer_hlslcc gles
		// ensure rendering platforms toggle list is visible

		#if ( SHADER_TARGET > 35 ) && defined( SHADER_API_GLES3 )
			#error For WebGL2/GLES3, please set your shader target to 3.5 via SubShader options. URP shaders in ASE use target 4.5 by default.
		#endif

		#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/Common.hlsl"
		#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Filtering.hlsl"

		#ifndef ASE_TESS_FUNCS
		#define ASE_TESS_FUNCS
		float4 FixedTess( float tessValue )
		{
			return tessValue;
		}

		float CalcDistanceTessFactor (float4 vertex, float minDist, float maxDist, float tess, float4x4 o2w, float3 cameraPos )
		{
			float3 wpos = mul(o2w,vertex).xyz;
			float dist = distance (wpos, cameraPos);
			float f = clamp(1.0 - (dist - minDist) / (maxDist - minDist), 0.01, 1.0) * tess;
			return f;
		}

		float4 CalcTriEdgeTessFactors (float3 triVertexFactors)
		{
			float4 tess;
			tess.x = 0.5 * (triVertexFactors.y + triVertexFactors.z);
			tess.y = 0.5 * (triVertexFactors.x + triVertexFactors.z);
			tess.z = 0.5 * (triVertexFactors.x + triVertexFactors.y);
			tess.w = (triVertexFactors.x + triVertexFactors.y + triVertexFactors.z) / 3.0f;
			return tess;
		}

		float CalcEdgeTessFactor (float3 wpos0, float3 wpos1, float edgeLen, float3 cameraPos, float4 scParams )
		{
			float dist = distance (0.5 * (wpos0+wpos1), cameraPos);
			float len = distance(wpos0, wpos1);
			float f = max(len * scParams.y / (edgeLen * dist), 1.0);
			return f;
		}

		float DistanceFromPlane (float3 pos, float4 plane)
		{
			float d = dot (float4(pos,1.0f), plane);
			return d;
		}

		bool WorldViewFrustumCull (float3 wpos0, float3 wpos1, float3 wpos2, float cullEps, float4 planes[6] )
		{
			float4 planeTest;
			planeTest.x = (( DistanceFromPlane(wpos0, planes[0]) > -cullEps) ? 1.0f : 0.0f ) +
							(( DistanceFromPlane(wpos1, planes[0]) > -cullEps) ? 1.0f : 0.0f ) +
							(( DistanceFromPlane(wpos2, planes[0]) > -cullEps) ? 1.0f : 0.0f );
			planeTest.y = (( DistanceFromPlane(wpos0, planes[1]) > -cullEps) ? 1.0f : 0.0f ) +
							(( DistanceFromPlane(wpos1, planes[1]) > -cullEps) ? 1.0f : 0.0f ) +
							(( DistanceFromPlane(wpos2, planes[1]) > -cullEps) ? 1.0f : 0.0f );
			planeTest.z = (( DistanceFromPlane(wpos0, planes[2]) > -cullEps) ? 1.0f : 0.0f ) +
							(( DistanceFromPlane(wpos1, planes[2]) > -cullEps) ? 1.0f : 0.0f ) +
							(( DistanceFromPlane(wpos2, planes[2]) > -cullEps) ? 1.0f : 0.0f );
			planeTest.w = (( DistanceFromPlane(wpos0, planes[3]) > -cullEps) ? 1.0f : 0.0f ) +
							(( DistanceFromPlane(wpos1, planes[3]) > -cullEps) ? 1.0f : 0.0f ) +
							(( DistanceFromPlane(wpos2, planes[3]) > -cullEps) ? 1.0f : 0.0f );
			return !all (planeTest);
		}

		float4 DistanceBasedTess( float4 v0, float4 v1, float4 v2, float tess, float minDist, float maxDist, float4x4 o2w, float3 cameraPos )
		{
			float3 f;
			f.x = CalcDistanceTessFactor (v0,minDist,maxDist,tess,o2w,cameraPos);
			f.y = CalcDistanceTessFactor (v1,minDist,maxDist,tess,o2w,cameraPos);
			f.z = CalcDistanceTessFactor (v2,minDist,maxDist,tess,o2w,cameraPos);

			return CalcTriEdgeTessFactors (f);
		}

		float4 EdgeLengthBasedTess( float4 v0, float4 v1, float4 v2, float edgeLength, float4x4 o2w, float3 cameraPos, float4 scParams )
		{
			float3 pos0 = mul(o2w,v0).xyz;
			float3 pos1 = mul(o2w,v1).xyz;
			float3 pos2 = mul(o2w,v2).xyz;
			float4 tess;
			tess.x = CalcEdgeTessFactor (pos1, pos2, edgeLength, cameraPos, scParams);
			tess.y = CalcEdgeTessFactor (pos2, pos0, edgeLength, cameraPos, scParams);
			tess.z = CalcEdgeTessFactor (pos0, pos1, edgeLength, cameraPos, scParams);
			tess.w = (tess.x + tess.y + tess.z) / 3.0f;
			return tess;
		}

		float4 EdgeLengthBasedTessCull( float4 v0, float4 v1, float4 v2, float edgeLength, float maxDisplacement, float4x4 o2w, float3 cameraPos, float4 scParams, float4 planes[6] )
		{
			float3 pos0 = mul(o2w,v0).xyz;
			float3 pos1 = mul(o2w,v1).xyz;
			float3 pos2 = mul(o2w,v2).xyz;
			float4 tess;

			if (WorldViewFrustumCull(pos0, pos1, pos2, maxDisplacement, planes))
			{
				tess = 0.0f;
			}
			else
			{
				tess.x = CalcEdgeTessFactor (pos1, pos2, edgeLength, cameraPos, scParams);
				tess.y = CalcEdgeTessFactor (pos2, pos0, edgeLength, cameraPos, scParams);
				tess.z = CalcEdgeTessFactor (pos0, pos1, edgeLength, cameraPos, scParams);
				tess.w = (tess.x + tess.y + tess.z) / 3.0f;
			}
			return tess;
		}
		#endif //ASE_TESS_FUNCS
		ENDHLSL

		
		Pass
		{
			
			Name "Forward"
			Tags { "LightMode"="UniversalForwardOnly" }

			Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
			ZWrite On
			ZTest LEqual
			Offset 0 , 0
			ColorMask RGBA

			

			HLSLPROGRAM

			#define ASE_GEOMETRY
			#define ASE_BLEND_MODE 0
			#define _ALPHATEST_ON
			#define _NORMAL_DROPOFF_TS 1
			#pragma shader_feature_local_fragment _SPECULARHIGHLIGHTS_OFF
			#pragma shader_feature_local_fragment _ENVIRONMENTREFLECTIONS_OFF
			#pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
			#pragma multi_compile_instancing
			#pragma instancing_options renderinglayer
			#pragma multi_compile _ LOD_FADE_CROSSFADE
			#define ASE_FOG 1
			#define _SURFACE_TYPE_TRANSPARENT 1
			#define _EMISSION
			#define _NORMALMAP 1
			#define ASE_VERSION 19916
			#define ASE_SRP_VERSION 170700
			#define REQUIRE_DEPTH_TEXTURE 1
			#define REQUIRE_OPAQUE_TEXTURE 1
			#define ASE_USING_SAMPLING_MACROS 1


			#pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
			#pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
			#pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
			#pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
			#pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
			#pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
			#pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
			#pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
			#pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
			#pragma multi_compile _ _LIGHT_LAYERS
			// #pragma multi_compile_fragment _ _LIGHT_COOKIES
			#pragma multi_compile _ _CLUSTER_LIGHT_LOOP

			// @IllusionRP Start
			#pragma multi_compile_fragment _ _PRT_GLOBAL_ILLUMINATION
			#pragma multi_compile_fragment _ _ILLUSION_SCREEN_SPACE_REFLECTION
			#pragma multi_compile_fragment _ _SCREEN_SPACE_GLOBAL_ILLUMINATION
			#pragma multi_compile_fragment _ _SHADOW_BIAS_FRAGMENT
			#pragma multi_compile_fragment _ AREA_SHADOW_MEDIUM AREA_SHADOW_HIGH
			#pragma multi_compile_fragment _ _ILLUSION_VOLUMETRIC_FOG
			#pragma shader_feature_local_fragment _ _WATER_REFLECTION_LEGACY
			// @IllusionRP End

			#pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
			#pragma multi_compile _ SHADOWS_SHADOWMASK
			#pragma multi_compile _ DIRLIGHTMAP_COMBINED
			#pragma multi_compile _ LIGHTMAP_ON
			#pragma multi_compile_fragment _ LIGHTMAP_BICUBIC_SAMPLING
			#pragma multi_compile_fragment _ REFLECTION_PROBE_ROTATION
			#pragma multi_compile _ DYNAMICLIGHTMAP_ON
			#pragma multi_compile _ USE_LEGACY_LIGHTMAPS

			#pragma vertex vert
			#pragma fragment frag

			#if defined( _SPECULAR_SETUP ) && defined( ASE_LIGHTING_SIMPLE )
				#if defined( _SPECULARHIGHLIGHTS_OFF )
					#undef _SPECULAR_COLOR
				#else
					#define _SPECULAR_COLOR
				#endif
			#endif

			#define SHADERPASS SHADERPASS_FORWARD
			#define ILLUSION_WATER_FORWARD_PASS 1

			#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
			#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
			#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
			#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"
			#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
			#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
			#include "Packages/com.kurisu.illusion-render-pipelines/Shaders/Lit/Lighting.hlsl"
			#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/VolumetricFog.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Input.hlsl"
			#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/TextureStack.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"
			#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
			#include "Packages/com.kurisu.illusion-render-pipelines/Shaders/Water/WaterShaderGraphFunctions.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/ShaderPass.hlsl"

			#if defined(LOD_FADE_CROSSFADE)
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
            #endif

			#if defined( UNITY_INSTANCING_ENABLED ) && defined( ASE_INSTANCED_TERRAIN ) && ( defined(_TERRAIN_INSTANCED_PERPIXEL_NORMAL) || defined(_INSTANCEDTERRAINNORMALS_PIXEL) )
				#define ENABLE_TERRAIN_PERPIXEL_NORMAL
			#endif

			#include "Packages/com.kurisu.illusion-render-pipelines/Shaders/Water/Water.hlsl"
			#define ASE_NEEDS_WORLD_POSITION
			#define ASE_NEEDS_FRAG_WORLD_POSITION
			#define ASE_NEEDS_FRAG_SCREEN_POSITION_NORMALIZED
			#define ASE_NEEDS_FRAG_SCREEN_POSITION
			#define ASE_NEEDS_FRAG_WORLD_VIEW_DIR
			#define ASE_NEEDS_WORLD_TANGENT
			#define ASE_NEEDS_FRAG_WORLD_TANGENT
			#define ASE_NEEDS_WORLD_NORMAL
			#define ASE_NEEDS_FRAG_WORLD_NORMAL
			#define ASE_NEEDS_FRAG_WORLD_BITANGENT
			#if UNITY_VERSION < 60010000
			#pragma multi_compile _ _FORWARD_PLUS
			#endif
			#if (UNITY_VERSION >= 60070000)
			#pragma multi_compile_fragment _ _CLUSTER_LIGHT_LOOP
			#endif


			#if defined(ASE_EARLY_Z_DEPTH_OPTIMIZE) && (SHADER_TARGET >= 45)
				#define ASE_SV_DEPTH SV_DepthLessEqual
				#define ASE_SV_POSITION_QUALIFIERS linear noperspective centroid
			#else
				#define ASE_SV_DEPTH SV_Depth
				#define ASE_SV_POSITION_QUALIFIERS
			#endif

			struct Attributes
			{
				float4 positionOS : POSITION;
				half3 normalOS : NORMAL;
				half4 tangentOS : TANGENT;
				float4 texcoord : TEXCOORD0;
				#if defined(LIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES1)
					float4 texcoord1 : TEXCOORD1;
				#endif
				#if defined(DYNAMICLIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES2)
					float4 texcoord2 : TEXCOORD2;
				#endif
				
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct PackedVaryings
			{
				ASE_SV_POSITION_QUALIFIERS float4 positionCS : SV_POSITION;
				float3 positionWS : TEXCOORD0;
				half3 normalWS : TEXCOORD1;
				float4 tangentWS : TEXCOORD2; // holds terrainUV ifdef ENABLE_TERRAIN_PERPIXEL_NORMAL
				float4 lightmapUVOrVertexSH : TEXCOORD3;
				#if defined(ASE_FOG) || defined(_ADDITIONAL_LIGHTS_VERTEX)
					half4 fogFactorAndVertexLight : TEXCOORD4;
				#endif
				#if defined(DYNAMICLIGHTMAP_ON)
					float2 dynamicLightmapUV : TEXCOORD5;
				#endif
				#if defined(USE_APV_PROBE_OCCLUSION)
					float4 probeOcclusion : TEXCOORD6;
				#endif
				
				UNITY_VERTEX_INPUT_INSTANCE_ID
				UNITY_VERTEX_OUTPUT_STEREO
			};

			CBUFFER_START(UnityPerMaterial)
				float4 _ColorBright;
				float4 _ColorDeep;
				float4 _EdgeColor;
				float2 _BlendOffsetSpeed;
				float2 _RefractionFade;
				float2 _WaterDepthRange;
				float _NormalTiling1;
				float _OffsetSpeed;
				float _NormalTiling2;
				float _BlendTiling;
				float _NormalMapStrength;
				float _Metallic;
				float _EdgeFade;
				float _RefractIntensity;
				float _ColorAlpha;
				float _Ior;
				float _PathTracingSmoothness;
				float4 _TransmittanceColor;
				float _TransmittanceDistance;
			#ifdef ASE_TRANSMISSION
				float _TransmissionShadow;
			#endif
			#ifdef ASE_TRANSLUCENCY
				float _TransStrength;
				float _TransNormal;
				float _TransScattering;
				float _TransDirect;
				float _TransAmbient;
				float _TransShadow;
			#endif
			#ifdef ASE_TESSELLATION
				float _TessPhongStrength;
				float _TessValue;
				float _TessMin;
				float _TessMax;
				float _TessEdgeLength;
				float _TessMaxDisp;
			#endif
			CBUFFER_END

			#ifdef SCENEPICKINGPASS
				float4 _SelectionID;
			#endif

			#ifdef SCENESELECTIONPASS
				int _ObjectId;
				int _PassValue;
			#endif

			TEXTURE2D(_Normal_Map);
			SAMPLER(sampler_Normal_Map);
			TEXTURE2D(_Blend_Map);
			SAMPLER(sampler_Blend_Map);


			
			PackedVaryings VertexFunction( Attributes input  )
			{
				PackedVaryings output = (PackedVaryings)0;
				UNITY_SETUP_INSTANCE_ID(input);
				UNITY_TRANSFER_INSTANCE_ID(input, output);
				UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

				

				#ifdef ASE_ABSOLUTE_VERTEX_POS
					float3 defaultVertexValue = input.positionOS.xyz;
				#else
					float3 defaultVertexValue = float3(0, 0, 0);
				#endif

				float3 vertexValue = defaultVertexValue;

				#ifdef ASE_ABSOLUTE_VERTEX_POS
					input.positionOS.xyz = vertexValue;
				#else
					input.positionOS.xyz += vertexValue;
				#endif
				input.normalOS = input.normalOS;
				input.tangentOS = input.tangentOS;

				VertexPositionInputs vertexInput = GetVertexPositionInputs( input.positionOS.xyz );
				VertexNormalInputs normalInput = GetVertexNormalInputs( input.normalOS, input.tangentOS );

				OUTPUT_LIGHTMAP_UV(input.texcoord1, unity_LightmapST, output.lightmapUVOrVertexSH.xy);
				#if defined(DYNAMICLIGHTMAP_ON)
					output.dynamicLightmapUV.xy = input.texcoord2.xy * unity_DynamicLightmapST.xy + unity_DynamicLightmapST.zw;
				#endif
				OUTPUT_SH4(vertexInput.positionWS, normalInput.normalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS), output.lightmapUVOrVertexSH.xyz, output.probeOcclusion);

				#if defined(ASE_FOG) || defined(_ADDITIONAL_LIGHTS_VERTEX)
					output.fogFactorAndVertexLight = 0;
					#if defined(ASE_FOG) && !defined(_FOG_FRAGMENT)
						output.fogFactorAndVertexLight.x = ComputeFogFactor(vertexInput.positionCS.z);
					#endif
					#ifdef _ADDITIONAL_LIGHTS_VERTEX
						half3 vertexLight = VertexLighting( vertexInput.positionWS, normalInput.normalWS );
						output.fogFactorAndVertexLight.yzw = vertexLight;
					#endif
				#endif

				output.positionCS = vertexInput.positionCS;
				output.positionWS = vertexInput.positionWS;
				output.normalWS = normalInput.normalWS;
				output.tangentWS = float4( normalInput.tangentWS, ( input.tangentOS.w > 0.0 ? 1.0 : -1.0 ) * GetOddNegativeScale() );

				#if defined( ENABLE_TERRAIN_PERPIXEL_NORMAL )
					output.tangentWS.zw = input.texcoord.xy;
					output.tangentWS.xy = input.texcoord.xy * unity_LightmapST.xy + unity_LightmapST.zw;
				#endif
				return output;
			}

			#if defined(ASE_TESSELLATION)
			struct VertexControl
			{
				float4 positionOS : INTERNALTESSPOS;
				half3 normalOS : NORMAL;
				half4 tangentOS : TANGENT;
				float4 texcoord : TEXCOORD0;
				#if defined(LIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES1)
					float4 texcoord1 : TEXCOORD1;
				#endif
				#if defined(DYNAMICLIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES2)
					float4 texcoord2 : TEXCOORD2;
				#endif
				
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct TessellationFactors
			{
				float edge[3] : SV_TessFactor;
				float inside : SV_InsideTessFactor;
			};

			VertexControl vert ( Attributes input )
			{
				VertexControl output;
				UNITY_SETUP_INSTANCE_ID(input);
				UNITY_TRANSFER_INSTANCE_ID(input, output);
				output.positionOS = input.positionOS;
				output.normalOS = input.normalOS;
				output.tangentOS = input.tangentOS;
				output.texcoord = input.texcoord;
				#if defined(LIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES1)
					output.texcoord1 = input.texcoord1;
				#endif
				#if defined(DYNAMICLIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES2)
					output.texcoord2 = input.texcoord2;
				#endif
				
				return output;
			}

			TessellationFactors TessellationFunction (InputPatch<VertexControl,3> input)
			{
				TessellationFactors output;
				float4 tf = 1;
				float tessValue = _TessValue; float tessMin = _TessMin; float tessMax = _TessMax;
				float edgeLength = _TessEdgeLength; float tessMaxDisp = _TessMaxDisp;
				#if defined(ASE_FIXED_TESSELLATION)
				tf = FixedTess( tessValue );
				#elif defined(ASE_DISTANCE_TESSELLATION)
				tf = DistanceBasedTess(input[0].positionOS, input[1].positionOS, input[2].positionOS, tessValue, tessMin, tessMax, GetObjectToWorldMatrix(), _WorldSpaceCameraPos );
				#elif defined(ASE_LENGTH_TESSELLATION)
				tf = EdgeLengthBasedTess(input[0].positionOS, input[1].positionOS, input[2].positionOS, edgeLength, GetObjectToWorldMatrix(), _WorldSpaceCameraPos, _ScreenParams );
				#elif defined(ASE_LENGTH_CULL_TESSELLATION)
				tf = EdgeLengthBasedTessCull(input[0].positionOS, input[1].positionOS, input[2].positionOS, edgeLength, tessMaxDisp, GetObjectToWorldMatrix(), _WorldSpaceCameraPos, _ScreenParams, unity_CameraWorldClipPlanes );
				#endif
				output.edge[0] = tf.x; output.edge[1] = tf.y; output.edge[2] = tf.z; output.inside = tf.w;
				return output;
			}

			[domain("tri")]
			[partitioning("fractional_odd")]
			[outputtopology("triangle_cw")]
			[patchconstantfunc("TessellationFunction")]
			[outputcontrolpoints(3)]
			VertexControl HullFunction(InputPatch<VertexControl, 3> patch, uint id : SV_OutputControlPointID)
			{
				return patch[id];
			}

			[domain("tri")]
			PackedVaryings DomainFunction(TessellationFactors factors, OutputPatch<VertexControl, 3> patch, float3 bary : SV_DomainLocation)
			{
				Attributes output = (Attributes) 0;
				output.positionOS = patch[0].positionOS * bary.x + patch[1].positionOS * bary.y + patch[2].positionOS * bary.z;
				output.normalOS = patch[0].normalOS * bary.x + patch[1].normalOS * bary.y + patch[2].normalOS * bary.z;
				output.tangentOS = patch[0].tangentOS * bary.x + patch[1].tangentOS * bary.y + patch[2].tangentOS * bary.z;
				output.texcoord = patch[0].texcoord * bary.x + patch[1].texcoord * bary.y + patch[2].texcoord * bary.z;
				#if defined(LIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES1)
					output.texcoord1 = patch[0].texcoord1 * bary.x + patch[1].texcoord1 * bary.y + patch[2].texcoord1 * bary.z;
				#endif
				#if defined(DYNAMICLIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES2)
					output.texcoord2 = patch[0].texcoord2 * bary.x + patch[1].texcoord2 * bary.y + patch[2].texcoord2 * bary.z;
				#endif
				
				#if defined(ASE_PHONG_TESSELLATION)
				float3 pp[3];
				for (int i = 0; i < 3; ++i)
					pp[i] = output.positionOS.xyz - patch[i].normalOS * (dot(output.positionOS.xyz, patch[i].normalOS) - dot(patch[i].positionOS.xyz, patch[i].normalOS));
				float phongStrength = _TessPhongStrength;
				output.positionOS.xyz = phongStrength * (pp[0]*bary.x + pp[1]*bary.y + pp[2]*bary.z) + (1.0f-phongStrength) * output.positionOS.xyz;
				#endif
				UNITY_TRANSFER_INSTANCE_ID(patch[0], output);
				return VertexFunction(output);
			}
			#else
			PackedVaryings vert ( Attributes input )
			{
				return VertexFunction( input );
			}
			#endif

			half4 frag ( PackedVaryings input
						#if defined( ASE_DEPTH_WRITE_ON )
						,out float outputDepth : ASE_SV_DEPTH
						#endif
						#ifdef _WRITE_RENDERING_LAYERS
						, out uint outRenderingLayers : SV_Target1
						#endif
						 ) : SV_Target
			{
				UNITY_SETUP_INSTANCE_ID(input);
				UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

				#if defined( _SURFACE_TYPE_TRANSPARENT )
					const bool isTransparent = true;
				#else
					const bool isTransparent = false;
				#endif

				#if defined(LOD_FADE_CROSSFADE)
					LODFadeCrossFade( input.positionCS );
				#endif

				#if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
					float4 shadowCoord = TransformWorldToShadowCoord( input.positionWS );
				#else
					float4 shadowCoord = float4(0, 0, 0, 0);
				#endif

				// @diogo: mikktspace compliant
				float renormFactor = 1.0 / max( FLT_MIN, length( input.normalWS ) );

				float3 PositionWS = input.positionWS;
				float3 PositionRWS = GetCameraRelativePositionWS( PositionWS );
				float3 ViewDirWS = GetWorldSpaceNormalizeViewDir( PositionWS );
				float4 ShadowCoord = shadowCoord;
				float4 ScreenPosNorm = float4( GetNormalizedScreenSpaceUV( input.positionCS ), input.positionCS.zw );
				float4 ClipPos = ComputeClipSpacePosition( ScreenPosNorm.xy, input.positionCS.z ) * input.positionCS.w;
				float4 ScreenPos = ComputeScreenPos( ClipPos );
				float3 TangentWS = input.tangentWS.xyz * renormFactor;
				float3 BitangentWS = cross( input.normalWS, input.tangentWS.xyz ) * input.tangentWS.w * renormFactor;
				float3 NormalWS = input.normalWS * renormFactor;

				#if defined( ENABLE_TERRAIN_PERPIXEL_NORMAL )
					float2 sampleCoords = (input.tangentWS.zw / _TerrainHeightmapRecipSize.zw + 0.5f) * _TerrainHeightmapRecipSize.xy;
					NormalWS = TransformObjectToWorldNormal(normalize(SAMPLE_TEXTURE2D(_TerrainNormalmapTexture, sampler_TerrainNormalmapTexture, sampleCoords).rgb * 2 - 1));
					TangentWS = -cross(GetObjectToWorldMatrix()._13_23_33, NormalWS);
					BitangentWS = cross(NormalWS, -TangentWS);
				#endif

				float4 color52 = IsGammaSpace() ? float4( 0, 0, 0, 0 ) : float4( 0, 0, 0, 0 );
				
				float2 temp_output_113_0 = (PositionWS).xz;
				float2 temp_cast_1 = (_NormalTiling1).xx;
				float temp_output_100_0 = ( _OffsetSpeed * _TimeParameters.x );
				float2 appendResult107 = (float2(( temp_output_100_0 * -0.5 ) , 0.0));
				float2 temp_cast_2 = (_NormalTiling2).xx;
				float2 appendResult108 = (float2(temp_output_100_0 , 0.0));
				float2 temp_output_116_0 = ( temp_output_113_0 * _BlendTiling );
				float3 lerpResult119 = lerp( UnpackNormalScale( SAMPLE_TEXTURE2D( _Normal_Map, sampler_Normal_Map, ( ( temp_output_113_0 * temp_cast_1 ) + appendResult107 ) ), 1.0f ) , UnpackNormalScale( SAMPLE_TEXTURE2D( _Normal_Map, sampler_Normal_Map, ( ( temp_output_113_0 * temp_cast_2 ) + appendResult108 ) ), 1.0f ) , SAMPLE_TEXTURE2D( _Blend_Map, sampler_Blend_Map, ( temp_output_116_0 + ( temp_output_116_0 + ( _TimeParameters.y * _BlendOffsetSpeed ) ) ) ).r);
				float3 normalizeResult125 = normalize( lerpResult119 );
				float3 temp_output_1_0_g8 = normalizeResult125;
				float temp_output_2_0_g8 = _NormalMapStrength;
				float lerpResult5_g8 = lerp( 1.0 , (temp_output_1_0_g8).z , saturate( temp_output_2_0_g8 ));
				float3 appendResult8_g8 = (float3(( (temp_output_1_0_g8).xy * temp_output_2_0_g8 ) , lerpResult5_g8));
				float3 NormalFinal131 = appendResult8_g8;
				
				float depthLinearEye243 = LinearEyeDepth( SHADERGRAPH_SAMPLE_SCENE_DEPTH( ScreenPosNorm.xy ), _ZBufferParams );
				float3 worldToView250 = mul( UNITY_MATRIX_V, float4( PositionWS, 1 ) ).xyz;
				float AlphaFinal195 = saturate(  (0.0 + ( ( depthLinearEye243 - ( worldToView250.z * -1.0 ) ) - 0.0 ) * ( 1.0 - 0.0 ) / ( _EdgeFade - 0.0 ) ) );
				
				float depthLinearEye240 = LinearEyeDepth( SHADERGRAPH_SAMPLE_SCENE_DEPTH( ScreenPosNorm.xy ), _ZBufferParams );
				float2 temp_output_18_0 = ( ( ( 1.0 - saturate(  (0.0 + ( depthLinearEye240 - _RefractionFade.x ) * ( 1.0 - 0.0 ) / ( _RefractionFade.y - _RefractionFade.x ) ) ) ) * ( (normalizeResult125).xy * _RefractIntensity ) ) + (ScreenPosNorm).xy );
				float4 fetchOpaqueVal238 = float4( SHADERGRAPH_SAMPLE_SCENE_COLOR( temp_output_18_0.xy ), 1.0 );
				float depthLinearEye242 = LinearEyeDepth( SHADERGRAPH_SAMPLE_SCENE_DEPTH( float4( temp_output_18_0, 0.0 , 0.0 ).xy ), _ZBufferParams );
				float3 lerpResult150 = lerp( (_ColorBright).rgb , (_ColorDeep).rgb , saturate(  (0.0 + ( max( ( depthLinearEye242 - (ScreenPos).w ), 0.0 ) - _WaterDepthRange.x ) * ( 1.0 - 0.0 ) / ( _WaterDepthRange.y - _WaterDepthRange.x ) ) ));
				float4 lerpResult156 = lerp( ( fetchOpaqueVal238 * float4( lerpResult150 , 0.0 ) ) , float4( lerpResult150 , 0.0 ) , _ColorAlpha);
				float depthLinearEye237 = LinearEyeDepth( SHADERGRAPH_SAMPLE_SCENE_DEPTH( float4( temp_output_18_0, 0.0 , 0.0 ).xy ), _ZBufferParams );
				float4 lerpResult172 = lerp( float4( 1, 1, 1, 0 ) , _EdgeColor , pow( max( ( depthLinearEye237 - (ScreenPos).w ), 0.0 ) , 0.5 ));
				half localReflection50 = ( 0.0 );
				float3x3 ase_tangentToWorldFast = float3x3( TangentWS.x, BitangentWS.x, NormalWS.x, TangentWS.y, BitangentWS.y, NormalWS.y, TangentWS.z, BitangentWS.z, NormalWS.z );
				float3 tangentToWorld126 = mul( ase_tangentToWorldFast, NormalFinal131 );
				half3 reflectVector50 = reflect( -ViewDirWS , tangentToWorld126 );
				half3 positionWS50 = PositionWS;
				half perceptualRoughness50 = 0.0;
				half occlusion50 = 1.0;
				half2 normalizedScreenSpaceUV50 = ScreenPosNorm.xy;
				half3 output50 = float3( 0,0,0 );
				Reflection_half( reflectVector50 , positionWS50 , perceptualRoughness50 , occlusion50 , normalizedScreenSpaceUV50 , output50 );
				float3 temp_output_48_0 = SHADERGRAPH_REFLECTION_PROBE(ViewDirWS,tangentToWorld126,0.0);
				half localRaymarch49 = ( 0.0 );
				float3 worldToView45 = mul( UNITY_MATRIX_V, float4( PositionWS, 1 ) ).xyz;
				half3 origin49 = worldToView45;
				float3 worldToViewDir244 = mul( UNITY_MATRIX_V, float4( tangentToWorld126, 0.0 ) ).xyz;
				half3 direction49 = reflect( worldToView45 , worldToViewDir244 );
				half steps49 = 12.0;
				half stepSize49 = 0.2;
				half thickness49 = 1.0;
				half2 sampleUV49 = float2( 0,0 );
				half valid49 = 0.0;
				half outOfBounds49 = 0.0;
				half debug49 = 0.0;
				Raymarch_half( origin49 , direction49 , steps49 , stepSize49 , thickness49 , sampleUV49 , valid49 , outOfBounds49 , debug49 );
				half2 screenUV253 = sampleUV49;
				half4 localSampleSceneColor253 = SampleSceneColor_half( screenUV253 );
				float4 lerpResult43 = lerp( float4( temp_output_48_0 , 0.0 ) , localSampleSceneColor253 , valid49);
				float smoothstepResult30 = smoothstep( 0.0 , 0.3 , outOfBounds49);
				float4 lerpResult40 = lerp( float4( output50 , 0.0 ) , lerpResult43 , smoothstepResult30);
				float fresnelNdotV21 = dot( tangentToWorld126, ViewDirWS );
				float fresnelNode21 = ( 0.0 + 1.0 * pow( 1.0 - fresnelNdotV21, 5.0 ) );
				float4 lerpResult27 = lerp( saturate( ( lerpResult156 + ( fetchOpaqueVal238 * saturate( lerpResult172 ) ) ) ) , lerpResult40 ,  (0.01 + ( fresnelNode21 - 0.0 ) * ( 1.0 - 0.01 ) / ( 1.0 - 0.0 ) ));
				float4 ColorFinal148 = lerpResult27;
				

				float3 BaseColor = color52.rgb;
				float3 Normal = NormalFinal131;
				float3 Specular = 0.5;
				float Metallic = _Metallic;
				float Smoothness = AlphaFinal195;
				float Occlusion = 0.0;
				float3 Emission = ColorFinal148.xyz;
				float Alpha = AlphaFinal195;
				float AlphaClipThreshold = 0.5;
				float AlphaClipThresholdShadow = 0.5;
				float3 BakedGI = 0;
				float3 RefractionColor = 1;
				float RefractionIndex = 1;
				float3 Transmission = 1;
				float3 Translucency = 1;

				#if defined( ASE_DEPTH_WRITE_ON )
					float DeviceDepth = ClipPos.z;
				#endif

				#ifdef _CLEARCOAT
					float CoatMask = 0;
					float CoatSmoothness = 0;
				#endif

				#if defined( _ALPHATEST_ON )
					AlphaDiscard( Alpha, AlphaClipThreshold );
				#endif

				#if defined(MAIN_LIGHT_CALCULATE_SHADOWS) && defined(ASE_CHANGES_WORLD_POS)
					ShadowCoord = TransformWorldToShadowCoord( PositionWS );
				#endif

				InputData inputData = (InputData)0;
				inputData.positionWS = PositionWS;
				inputData.positionCS = float4( input.positionCS.xy, ClipPos.zw / ClipPos.w );
				inputData.normalizedScreenSpaceUV = ScreenPosNorm.xy;
				inputData.viewDirectionWS = ViewDirWS;
				inputData.shadowCoord = ShadowCoord;

				#ifdef _NORMALMAP
						#if _NORMAL_DROPOFF_TS
							inputData.normalWS = TransformTangentToWorld(Normal, half3x3(TangentWS, BitangentWS, NormalWS));
						#elif _NORMAL_DROPOFF_OS
							inputData.normalWS = TransformObjectToWorldNormal(Normal);
						#elif _NORMAL_DROPOFF_WS
							inputData.normalWS = Normal;
						#endif
					inputData.normalWS = NormalizeNormalPerPixel(inputData.normalWS);
				#else
					inputData.normalWS = NormalWS;
				#endif

				#ifdef ASE_FOG
					inputData.fogCoord = InitializeInputDataFog(float4(inputData.positionWS, 1.0), input.fogFactorAndVertexLight.x);
				#endif
				#ifdef _ADDITIONAL_LIGHTS_VERTEX
					inputData.vertexLighting = input.fogFactorAndVertexLight.yzw;
				#endif

				#if defined( ENABLE_TERRAIN_PERPIXEL_NORMAL )
					float3 SH = SampleSH(inputData.normalWS.xyz);
				#else
					float3 SH = input.lightmapUVOrVertexSH.xyz;
				#endif

				#if defined(_SCREEN_SPACE_IRRADIANCE)
					inputData.bakedGI = SAMPLE_GI(_ScreenSpaceIrradiance, input.positionCS.xy);
				#elif defined(DYNAMICLIGHTMAP_ON)
					inputData.bakedGI = SAMPLE_GI(input.lightmapUVOrVertexSH.xy, input.dynamicLightmapUV.xy, SH, inputData.normalWS);
					inputData.shadowMask = SAMPLE_SHADOWMASK(input.lightmapUVOrVertexSH.xy);
				#elif !defined(LIGHTMAP_ON) && (defined(PROBE_VOLUMES_L1) || defined(PROBE_VOLUMES_L2))
					inputData.bakedGI = SAMPLE_GI( SH, GetAbsolutePositionWS(inputData.positionWS),
						inputData.normalWS,
						inputData.viewDirectionWS,
						input.positionCS.xy,
						input.probeOcclusion,
						inputData.shadowMask );
				#else
					inputData.bakedGI = SAMPLE_GI(input.lightmapUVOrVertexSH.xy, SH, inputData.normalWS);
					inputData.shadowMask = SAMPLE_SHADOWMASK(input.lightmapUVOrVertexSH.xy);
				#endif

				#ifdef ASE_BAKEDGI
					inputData.bakedGI = BakedGI;
				#endif

				#if defined(DEBUG_DISPLAY)
					#if defined(DYNAMICLIGHTMAP_ON)
						inputData.dynamicLightmapUV = input.dynamicLightmapUV.xy;
					#endif
					#if defined(LIGHTMAP_ON)
						inputData.staticLightmapUV = input.lightmapUVOrVertexSH.xy;
					#else
						inputData.vertexSH = SH;
					#endif
					#if defined(USE_APV_PROBE_OCCLUSION)
						inputData.probeOcclusion = input.probeOcclusion;
					#endif
				#endif

				SurfaceData surfaceData;
				surfaceData.albedo              = BaseColor;
				surfaceData.metallic            = saturate(Metallic);
				surfaceData.specular            = Specular;
				surfaceData.smoothness          = saturate(Smoothness),
				surfaceData.occlusion           = Occlusion,
				surfaceData.emission            = Emission,
				surfaceData.alpha               = saturate(Alpha);
				surfaceData.normalTS            = Normal;
				surfaceData.clearCoatMask       = 0;
				surfaceData.clearCoatSmoothness = 1;

				#ifdef _CLEARCOAT
					surfaceData.clearCoatMask       = saturate(CoatMask);
					surfaceData.clearCoatSmoothness = saturate(CoatSmoothness);
				#endif

				#if defined(_DBUFFER)
					ApplyDecalToSurfaceData(input.positionCS, surfaceData, inputData);
				#endif

				#ifdef ASE_LIGHTING_SIMPLE
					half4 color = UniversalFragmentBlinnPhong( inputData, surfaceData);
				#else
					half4 color = UniversalFragmentPBR( inputData, surfaceData);
				#endif

				#ifdef ASE_TRANSMISSION
				{
					float shadow = _TransmissionShadow;

					#define SUM_LIGHT_TRANSMISSION(Light)\
						float3 atten = Light.color * Light.distanceAttenuation;\
						atten = lerp( atten, atten * Light.shadowAttenuation, shadow );\
						half3 transmission = max( 0, -dot( inputData.normalWS, Light.direction ) ) * atten * Transmission;\
						color.rgb += BaseColor * transmission;

					SUM_LIGHT_TRANSMISSION( IllusionGetMainLight( MAIN_LIGHT_SHADOW_COORD(inputData.shadowCoord) ) );

					#if defined(_ADDITIONAL_LIGHTS)
						uint meshRenderingLayers = GetMeshRenderingLayer();
						uint pixelLightCount = GetAdditionalLightsCount();
						#if USE_CLUSTER_LIGHT_LOOP
							[loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
							{
								CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK

								Light light = GetAdditionalLight(lightIndex, inputData.positionWS, inputData.shadowMask);
								#ifdef _LIGHT_LAYERS
								if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers))
								#endif
								{
									SUM_LIGHT_TRANSMISSION( light );
								}
							}
						#endif
						LIGHT_LOOP_BEGIN( pixelLightCount )
							Light light = GetAdditionalLight(lightIndex, inputData.positionWS, inputData.shadowMask);
							#ifdef _LIGHT_LAYERS
							if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers))
							#endif
							{
								SUM_LIGHT_TRANSMISSION( light );
							}
						LIGHT_LOOP_END
					#endif
				}
				#endif

				#ifdef ASE_TRANSLUCENCY
				{
					float shadow = _TransShadow;
					float normal = _TransNormal;
					float scattering = _TransScattering;
					float direct = _TransDirect;
					float ambient = _TransAmbient;
					float strength = _TransStrength;

					#define SUM_LIGHT_TRANSLUCENCY(Light)\
						float3 atten = Light.color * Light.distanceAttenuation;\
						atten = lerp( atten, atten * Light.shadowAttenuation, shadow );\
						half3 lightDir = Light.direction + inputData.normalWS * normal;\
						half VdotL = pow( saturate( dot( inputData.viewDirectionWS, -lightDir ) ), scattering );\
						half3 translucency = atten * ( VdotL * direct + inputData.bakedGI * ambient ) * Translucency;\
						color.rgb += BaseColor * translucency * strength;

					SUM_LIGHT_TRANSLUCENCY( IllusionGetMainLight( MAIN_LIGHT_SHADOW_COORD(inputData.shadowCoord) ) );

					#if defined(_ADDITIONAL_LIGHTS)
						uint meshRenderingLayers = GetMeshRenderingLayer();
						uint pixelLightCount = GetAdditionalLightsCount();
						#if USE_CLUSTER_LIGHT_LOOP
							[loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
							{
								CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK

								Light light = GetAdditionalLight(lightIndex, inputData.positionWS, inputData.shadowMask);
								#ifdef _LIGHT_LAYERS
								if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers))
								#endif
								{
									SUM_LIGHT_TRANSLUCENCY( light );
								}
							}
						#endif
						LIGHT_LOOP_BEGIN( pixelLightCount )
							Light light = GetAdditionalLight(lightIndex, inputData.positionWS, inputData.shadowMask);
							#ifdef _LIGHT_LAYERS
							if (IsMatchingLightLayer(light.layerMask, meshRenderingLayers))
							#endif
							{
								SUM_LIGHT_TRANSLUCENCY( light );
							}
						LIGHT_LOOP_END
					#endif
				}
				#endif

				#ifdef ASE_REFRACTION
					float4 projScreenPos = ScreenPos / ScreenPos.w;
					float3 refractionOffset = ( RefractionIndex - 1.0 ) * mul( UNITY_MATRIX_V, float4( NormalWS,0 ) ).xyz * ( 1.0 - dot( NormalWS, ViewDirWS ) );
					projScreenPos.xy += refractionOffset.xy;
					float3 refraction = SHADERGRAPH_SAMPLE_SCENE_COLOR( projScreenPos.xy ) * RefractionColor;
					color.rgb = lerp( refraction, color.rgb, color.a );
					color.a = 1;
				#endif

				#ifdef ASE_FINAL_COLOR_ALPHA_MULTIPLY
					color.rgb *= color.a;
				#endif

				#ifdef ASE_FOG
					#ifdef TERRAIN_SPLAT_ADDPASS
						color.rgb = MixFogColor(color.rgb, half3(0,0,0), inputData.fogCoord);
					#else
						color.rgb = MixFog(color.rgb, inputData.fogCoord);
					#endif
				#endif

				#ifdef _SURFACE_TYPE_TRANSPARENT
					color.rgb = lerp(SamplePreRefractionColor(ScreenPosNorm.xy), color.rgb, saturate(color.a));
					color.a = 1.0;
					#if defined( _ILLUSION_VOLUMETRIC_FOG )
						color.rgb = IllusionMixVolumetricFog( color.rgb, color.a, 0.0, false, input.positionCS, inputData.positionWS );
					#endif
				#endif

				#if defined( ASE_DEPTH_WRITE_ON )
					outputDepth = DeviceDepth;
				#endif

				#ifdef _WRITE_RENDERING_LAYERS
					outRenderingLayers = EncodeMeshRenderingLayer();
				#endif

				#if defined( ASE_OPAQUE_KEEP_ALPHA )
					return half4( color.rgb, color.a );
				#else
					return half4( color.rgb, OutputAlpha( color.a, isTransparent ) );
				#endif
			}
			ENDHLSL
		}

		
		Pass
		{
			
			Name "MotionVectors"
			Tags { "LightMode"="MotionVectors" }

			ColorMask RG

			HLSLPROGRAM

			#define ASE_GEOMETRY
			#define ASE_BLEND_MODE 0
			#define _ALPHATEST_ON
			#define _NORMAL_DROPOFF_TS 1
			#pragma multi_compile _ LOD_FADE_CROSSFADE
			#define ASE_FOG 1
			#define _SURFACE_TYPE_TRANSPARENT 1
			#define _EMISSION
			#define _NORMALMAP 1
			#define ASE_VERSION 19916
			#define ASE_SRP_VERSION 170700
			#define REQUIRE_DEPTH_TEXTURE 1
			#define ASE_USING_SAMPLING_MACROS 1


			#pragma vertex vert
			#pragma fragment frag

			#if defined( _SPECULAR_SETUP ) && defined( ASE_LIGHTING_SIMPLE )
				#if defined( _SPECULARHIGHLIGHTS_OFF )
					#undef _SPECULAR_COLOR
				#else
					#define _SPECULAR_COLOR
				#endif
			#endif

            #define SHADERPASS SHADERPASS_MOTION_VECTORS

            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
			#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
		    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
		    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
		    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
		    #include "Packages/com.kurisu.illusion-render-pipelines/Shaders/Lit/Lighting.hlsl"
		    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Input.hlsl"
		    #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/TextureStack.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
		    #include "Packages/com.kurisu.illusion-render-pipelines/Shaders/Water/WaterShaderGraphFunctions.hlsl"
		    #include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/ShaderPass.hlsl"

			#if defined(LOD_FADE_CROSSFADE)
				#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
			#endif

			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/MotionVectorsCommon.hlsl"

			#define ASE_NEEDS_FRAG_SCREEN_POSITION_NORMALIZED
			#define ASE_NEEDS_FRAG_WORLD_POSITION


			#if defined(ASE_EARLY_Z_DEPTH_OPTIMIZE) && (SHADER_TARGET >= 45)
				#define ASE_SV_DEPTH SV_DepthLessEqual
				#define ASE_SV_POSITION_QUALIFIERS linear noperspective centroid
			#else
				#define ASE_SV_DEPTH SV_Depth
				#define ASE_SV_POSITION_QUALIFIERS
			#endif

			struct Attributes
			{
				float4 positionOS : POSITION;
				float3 positionOld : TEXCOORD4;
				#if _ADD_PRECOMPUTED_VELOCITY
					float3 alembicMotionVector : TEXCOORD5;
				#endif
				half3 normalOS : NORMAL;
				half4 tangentOS : TANGENT;
				
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct PackedVaryings
			{
				float4 positionCS : SV_POSITION;
				float4 positionCSNoJitter : TEXCOORD0;
				float4 previousPositionCSNoJitter : TEXCOORD1;
				float3 positionWS : TEXCOORD2;
				
				UNITY_VERTEX_INPUT_INSTANCE_ID
				UNITY_VERTEX_OUTPUT_STEREO
			};

			CBUFFER_START(UnityPerMaterial)
				float4 _ColorBright;
				float4 _ColorDeep;
				float4 _EdgeColor;
				float2 _BlendOffsetSpeed;
				float2 _RefractionFade;
				float2 _WaterDepthRange;
				float _NormalTiling1;
				float _OffsetSpeed;
				float _NormalTiling2;
				float _BlendTiling;
				float _NormalMapStrength;
				float _Metallic;
				float _EdgeFade;
				float _RefractIntensity;
				float _ColorAlpha;
				float _Ior;
				float _PathTracingSmoothness;
				float4 _TransmittanceColor;
				float _TransmittanceDistance;
			#ifdef ASE_TRANSMISSION
				float _TransmissionShadow;
			#endif
			#ifdef ASE_TRANSLUCENCY
				float _TransStrength;
				float _TransNormal;
				float _TransScattering;
				float _TransDirect;
				float _TransAmbient;
				float _TransShadow;
			#endif
			#ifdef ASE_TESSELLATION
				float _TessPhongStrength;
				float _TessValue;
				float _TessMin;
				float _TessMax;
				float _TessEdgeLength;
				float _TessMaxDisp;
			#endif
			CBUFFER_END

			#ifdef SCENEPICKINGPASS
				float4 _SelectionID;
			#endif

			#ifdef SCENESELECTIONPASS
				int _ObjectId;
				int _PassValue;
			#endif

			

			
			PackedVaryings VertexFunction( Attributes input  )
			{
				PackedVaryings output = (PackedVaryings)0;
				UNITY_SETUP_INSTANCE_ID(input);
				UNITY_TRANSFER_INSTANCE_ID(input, output);
				UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

				

				#ifdef ASE_ABSOLUTE_VERTEX_POS
					float3 defaultVertexValue = input.positionOS.xyz;
				#else
					float3 defaultVertexValue = float3(0, 0, 0);
				#endif

				float3 vertexValue = defaultVertexValue;

				#ifdef ASE_ABSOLUTE_VERTEX_POS
					input.positionOS.xyz = vertexValue;
				#else
					input.positionOS.xyz += vertexValue;
				#endif

				VertexPositionInputs vertexInput = GetVertexPositionInputs( input.positionOS.xyz );

				#if defined(APPLICATION_SPACE_WARP_MOTION)
					output.positionCSNoJitter = mul(_NonJitteredViewProjMatrix, mul(UNITY_MATRIX_M, input.positionOS));
					output.positionCS = output.positionCSNoJitter;
				#else
					output.positionCS = vertexInput.positionCS;
					output.positionCSNoJitter = mul(_NonJitteredViewProjMatrix, mul(UNITY_MATRIX_M, input.positionOS));
				#endif

				float4 prevPos = ( unity_MotionVectorsParams.x == 1 ) ? float4( input.positionOld, 1 ) : input.positionOS;

				#if _ADD_PRECOMPUTED_VELOCITY
					prevPos = prevPos - float4(input.alembicMotionVector, 0);
				#endif

				output.previousPositionCSNoJitter = mul( _PrevViewProjMatrix, mul( UNITY_PREV_MATRIX_M, prevPos ) );

				output.positionWS = vertexInput.positionWS;

				// removed in ObjectMotionVectors.hlsl found in unity 6000.0.23 and higher
				//ApplyMotionVectorZBias( output.positionCS );
				return output;
			}

			PackedVaryings vert ( Attributes input )
			{
				return VertexFunction( input );
			}

			half4 frag(	PackedVaryings input
				#if defined( ASE_DEPTH_WRITE_ON )
				,out float outputDepth : ASE_SV_DEPTH
				#endif
				 ) : SV_Target
			{
				UNITY_SETUP_INSTANCE_ID(input);
				UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX( input );

				float3 PositionWS = input.positionWS;
				float3 PositionRWS = GetCameraRelativePositionWS( PositionWS );
				float4 ScreenPosNorm = float4( GetNormalizedScreenSpaceUV( input.positionCS ), input.positionCS.zw );
				float4 ClipPos = ComputeClipSpacePosition( ScreenPosNorm.xy, input.positionCS.z ) * input.positionCS.w;

				float depthLinearEye243 = LinearEyeDepth( SHADERGRAPH_SAMPLE_SCENE_DEPTH( ScreenPosNorm.xy ), _ZBufferParams );
				float3 worldToView250 = mul( UNITY_MATRIX_V, float4( PositionWS, 1 ) ).xyz;
				float AlphaFinal195 = saturate(  (0.0 + ( ( depthLinearEye243 - ( worldToView250.z * -1.0 ) ) - 0.0 ) * ( 1.0 - 0.0 ) / ( _EdgeFade - 0.0 ) ) );
				

				float Alpha = AlphaFinal195;
				float AlphaClipThreshold = 0.5;

				#if defined( ASE_DEPTH_WRITE_ON )
					float DeviceDepth = input.positionCS.z;
				#endif

				#ifdef _ALPHATEST_ON
					clip(Alpha - AlphaClipThreshold);
				#endif

				#if defined(ASE_CHANGES_WORLD_POS)
					float3 positionOS = mul( GetWorldToObjectMatrix(),  float4( PositionWS, 1.0 ) ).xyz;
					float3 previousPositionWS = mul( GetPrevObjectToWorldMatrix(),  float4( positionOS, 1.0 ) ).xyz;
					input.positionCSNoJitter = mul( _NonJitteredViewProjMatrix, float4( PositionWS, 1.0 ) );
					input.previousPositionCSNoJitter = mul( _PrevViewProjMatrix, float4( previousPositionWS, 1.0 ) );
				#endif

				#if defined(LOD_FADE_CROSSFADE)
					LODFadeCrossFade( input.positionCS );
				#endif

				#if defined( ASE_DEPTH_WRITE_ON )
					outputDepth = DeviceDepth;
				#endif

				#if defined(APPLICATION_SPACE_WARP_MOTION)
					return float4( CalcAswNdcMotionVectorFromCsPositions( input.positionCSNoJitter, input.previousPositionCSNoJitter ), 1 );
				#else
					return float4( CalcNdcMotionVectorFromCsPositions( input.positionCSNoJitter, input.previousPositionCSNoJitter ), 0, 0 );
				#endif
			}
			ENDHLSL
		}

		
		
		Pass
		{
			Name "WaterSSRData"
            Tags { "LightMode"="WaterSSRData" }

			ZWrite On
            Cull[_Cull]
            ZTest LEqual

			HLSLPROGRAM

			#define ASE_GEOMETRY
			#define ASE_BLEND_MODE 0
			#define _ALPHATEST_ON
			#define _NORMAL_DROPOFF_TS 1
			#pragma multi_compile_instancing
			#pragma instancing_options renderinglayer
			#pragma multi_compile _ LOD_FADE_CROSSFADE
			#define ASE_FOG 1
			#define _SURFACE_TYPE_TRANSPARENT 1
			#define _EMISSION
			#define _NORMALMAP 1
			#define ASE_VERSION 19916
			#define ASE_SRP_VERSION 170700
			#define REQUIRE_DEPTH_TEXTURE 1
			#define ASE_USING_SAMPLING_MACROS 1


			// Deferred Rendering Path does not support the OpenGL-based graphics API:
			// Desktop OpenGL, OpenGL ES 3.0, WebGL 2.0.
			#pragma exclude_renderers glcore gles3 

			#pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
			#pragma shader_feature_local_fragment _ _WATER_REFLECTION_LEGACY

			#pragma vertex vert
			#pragma fragment frag

			#if defined( _SPECULAR_SETUP ) && defined( ASE_LIGHTING_SIMPLE )
				#if defined( _SPECULARHIGHLIGHTS_OFF )
					#undef _SPECULAR_COLOR
				#else
					#define _SPECULAR_COLOR
				#endif
			#endif

			#define SHADERPASS SHADERPASS_GBUFFER

			#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DOTS.hlsl"
			#include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
			#include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"
			#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
			#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
			#include "Packages/com.kurisu.illusion-render-pipelines/Shaders/Lit/Lighting.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Input.hlsl"
			#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/TextureStack.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRendering.hlsl"
			#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
			#include "Packages/com.kurisu.illusion-render-pipelines/Shaders/Water/WaterShaderGraphFunctions.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/Editor/ShaderGraph/Includes/ShaderPass.hlsl"

			#if defined(LOD_FADE_CROSSFADE)
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
            #endif

			#if defined( UNITY_INSTANCING_ENABLED ) && defined( ASE_INSTANCED_TERRAIN ) && ( defined(_TERRAIN_INSTANCED_PERPIXEL_NORMAL) || defined(_INSTANCEDTERRAINNORMALS_PIXEL) )
				#define ENABLE_TERRAIN_PERPIXEL_NORMAL
			#endif

			#define ASE_NEEDS_WORLD_POSITION
			#define ASE_NEEDS_FRAG_WORLD_POSITION
			#define ASE_NEEDS_FRAG_SCREEN_POSITION_NORMALIZED


			#if defined(ASE_EARLY_Z_DEPTH_OPTIMIZE) && (SHADER_TARGET >= 45)
				#define ASE_SV_DEPTH SV_DepthLessEqual
				#define ASE_SV_POSITION_QUALIFIERS linear noperspective centroid
			#else
				#define ASE_SV_DEPTH SV_Depth
				#define ASE_SV_POSITION_QUALIFIERS
			#endif

			struct Attributes
			{
				float4 positionOS : POSITION;
				half3 normalOS : NORMAL;
				half4 tangentOS : TANGENT;
				float4 texcoord : TEXCOORD0;
				#if defined(LIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES1)
					float4 texcoord1 : TEXCOORD1;
				#endif
				#if defined(DYNAMICLIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES2)
					float4 texcoord2 : TEXCOORD2;
				#endif
				
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct PackedVaryings
			{
				ASE_SV_POSITION_QUALIFIERS float4 positionCS : SV_POSITION;
				float3 positionWS : TEXCOORD0;
				half3 normalWS : TEXCOORD1;
				float4 tangentWS : TEXCOORD2; // holds terrainUV ifdef ENABLE_TERRAIN_PERPIXEL_NORMAL
				float4 lightmapUVOrVertexSH : TEXCOORD3;
				#if defined(ASE_FOG) || defined(_ADDITIONAL_LIGHTS_VERTEX)
					half4 fogFactorAndVertexLight : TEXCOORD4;
				#endif
				#if defined(DYNAMICLIGHTMAP_ON)
					float2 dynamicLightmapUV : TEXCOORD5;
				#endif
				#if defined(USE_APV_PROBE_OCCLUSION)
					float4 probeOcclusion : TEXCOORD6;
				#endif
				
				UNITY_VERTEX_INPUT_INSTANCE_ID
				UNITY_VERTEX_OUTPUT_STEREO
			};

			CBUFFER_START(UnityPerMaterial)
				float4 _ColorBright;
				float4 _ColorDeep;
				float4 _EdgeColor;
				float2 _BlendOffsetSpeed;
				float2 _RefractionFade;
				float2 _WaterDepthRange;
				float _NormalTiling1;
				float _OffsetSpeed;
				float _NormalTiling2;
				float _BlendTiling;
				float _NormalMapStrength;
				float _Metallic;
				float _EdgeFade;
				float _RefractIntensity;
				float _ColorAlpha;
				float _Ior;
				float _PathTracingSmoothness;
				float4 _TransmittanceColor;
				float _TransmittanceDistance;
			#ifdef ASE_TRANSMISSION
				float _TransmissionShadow;
			#endif
			#ifdef ASE_TRANSLUCENCY
				float _TransStrength;
				float _TransNormal;
				float _TransScattering;
				float _TransDirect;
				float _TransAmbient;
				float _TransShadow;
			#endif
			#ifdef ASE_TESSELLATION
				float _TessPhongStrength;
				float _TessValue;
				float _TessMin;
				float _TessMax;
				float _TessEdgeLength;
				float _TessMaxDisp;
			#endif
			CBUFFER_END

			#ifdef SCENEPICKINGPASS
				float4 _SelectionID;
			#endif

			#ifdef SCENESELECTIONPASS
				int _ObjectId;
				int _PassValue;
			#endif

			TEXTURE2D(_Normal_Map);
			SAMPLER(sampler_Normal_Map);
			TEXTURE2D(_Blend_Map);
			SAMPLER(sampler_Blend_Map);


			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/GBufferOutput.hlsl"

			
			PackedVaryings VertexFunction( Attributes input  )
			{
				PackedVaryings output = (PackedVaryings)0;
				UNITY_SETUP_INSTANCE_ID(input);
				UNITY_TRANSFER_INSTANCE_ID(input, output);
				UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

				
				#ifdef ASE_ABSOLUTE_VERTEX_POS
					float3 defaultVertexValue = input.positionOS.xyz;
				#else
					float3 defaultVertexValue = float3(0, 0, 0);
				#endif

				float3 vertexValue = defaultVertexValue;

				#ifdef ASE_ABSOLUTE_VERTEX_POS
					input.positionOS.xyz = vertexValue;
				#else
					input.positionOS.xyz += vertexValue;
				#endif

				input.normalOS = input.normalOS;
				input.tangentOS = input.tangentOS;

				VertexPositionInputs vertexInput = GetVertexPositionInputs( input.positionOS.xyz );
				VertexNormalInputs normalInput = GetVertexNormalInputs( input.normalOS, input.tangentOS );

				OUTPUT_LIGHTMAP_UV(input.texcoord1, unity_LightmapST, output.lightmapUVOrVertexSH.xy);
				#if defined(DYNAMICLIGHTMAP_ON)
					output.dynamicLightmapUV.xy = input.texcoord2.xy * unity_DynamicLightmapST.xy + unity_DynamicLightmapST.zw;
				#endif
				OUTPUT_SH4(vertexInput.positionWS, normalInput.normalWS.xyz, GetWorldSpaceNormalizeViewDir(vertexInput.positionWS), output.lightmapUVOrVertexSH.xyz, output.probeOcclusion);

				#if defined(ASE_FOG) || defined(_ADDITIONAL_LIGHTS_VERTEX)
					output.fogFactorAndVertexLight = 0;
					#if defined(ASE_FOG) && !defined(_FOG_FRAGMENT)
						// @diogo: no fog applied in GBuffer
					#endif
					#ifdef _ADDITIONAL_LIGHTS_VERTEX
						half3 vertexLight = VertexLighting( vertexInput.positionWS, normalInput.normalWS );
						output.fogFactorAndVertexLight.yzw = vertexLight;
					#endif
				#endif

				output.positionCS = vertexInput.positionCS;
				output.positionWS = vertexInput.positionWS;
				output.normalWS = normalInput.normalWS;
				output.tangentWS = float4( normalInput.tangentWS, ( input.tangentOS.w > 0.0 ? 1.0 : -1.0 ) * GetOddNegativeScale() );

				#if defined( ENABLE_TERRAIN_PERPIXEL_NORMAL )
					output.tangentWS.zw = input.texcoord.xy;
					output.tangentWS.xy = input.texcoord.xy * unity_LightmapST.xy + unity_LightmapST.zw;
				#endif
				return output;
			}

			#if defined(ASE_TESSELLATION)
			struct VertexControl
			{
				float4 positionOS : INTERNALTESSPOS;
				half3 normalOS : NORMAL;
				half4 tangentOS : TANGENT;
				float4 texcoord : TEXCOORD0;
				#if defined(LIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES1)
					float4 texcoord1 : TEXCOORD1;
				#endif
				#if defined(DYNAMICLIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES2)
					float4 texcoord2 : TEXCOORD2;
				#endif
				
				UNITY_VERTEX_INPUT_INSTANCE_ID
			};

			struct TessellationFactors
			{
				float edge[3] : SV_TessFactor;
				float inside : SV_InsideTessFactor;
			};

			VertexControl vert ( Attributes input )
			{
				VertexControl output;
				UNITY_SETUP_INSTANCE_ID(input);
				UNITY_TRANSFER_INSTANCE_ID(input, output);
				output.positionOS = input.positionOS;
				output.normalOS = input.normalOS;
				output.tangentOS = input.tangentOS;
				output.texcoord = input.texcoord;
				#if defined(LIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES1)
					output.texcoord1 = input.texcoord1;
				#endif
				#if defined(DYNAMICLIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES2)
					output.texcoord2 = input.texcoord2;
				#endif
				
				return output;
			}

			TessellationFactors TessellationFunction (InputPatch<VertexControl,3> input)
			{
				TessellationFactors output;
				float4 tf = 1;
				float tessValue = _TessValue; float tessMin = _TessMin; float tessMax = _TessMax;
				float edgeLength = _TessEdgeLength; float tessMaxDisp = _TessMaxDisp;
				#if defined(ASE_FIXED_TESSELLATION)
				tf = FixedTess( tessValue );
				#elif defined(ASE_DISTANCE_TESSELLATION)
				tf = DistanceBasedTess(input[0].positionOS, input[1].positionOS, input[2].positionOS, tessValue, tessMin, tessMax, GetObjectToWorldMatrix(), _WorldSpaceCameraPos );
				#elif defined(ASE_LENGTH_TESSELLATION)
				tf = EdgeLengthBasedTess(input[0].positionOS, input[1].positionOS, input[2].positionOS, edgeLength, GetObjectToWorldMatrix(), _WorldSpaceCameraPos, _ScreenParams );
				#elif defined(ASE_LENGTH_CULL_TESSELLATION)
				tf = EdgeLengthBasedTessCull(input[0].positionOS, input[1].positionOS, input[2].positionOS, edgeLength, tessMaxDisp, GetObjectToWorldMatrix(), _WorldSpaceCameraPos, _ScreenParams, unity_CameraWorldClipPlanes );
				#endif
				output.edge[0] = tf.x; output.edge[1] = tf.y; output.edge[2] = tf.z; output.inside = tf.w;
				return output;
			}

			[domain("tri")]
			[partitioning("fractional_odd")]
			[outputtopology("triangle_cw")]
			[patchconstantfunc("TessellationFunction")]
			[outputcontrolpoints(3)]
			VertexControl HullFunction(InputPatch<VertexControl, 3> patch, uint id : SV_OutputControlPointID)
			{
				return patch[id];
			}

			[domain("tri")]
			PackedVaryings DomainFunction(TessellationFactors factors, OutputPatch<VertexControl, 3> patch, float3 bary : SV_DomainLocation)
			{
				Attributes output = (Attributes) 0;
				output.positionOS = patch[0].positionOS * bary.x + patch[1].positionOS * bary.y + patch[2].positionOS * bary.z;
				output.normalOS = patch[0].normalOS * bary.x + patch[1].normalOS * bary.y + patch[2].normalOS * bary.z;
				output.tangentOS = patch[0].tangentOS * bary.x + patch[1].tangentOS * bary.y + patch[2].tangentOS * bary.z;
				output.texcoord = patch[0].texcoord * bary.x + patch[1].texcoord * bary.y + patch[2].texcoord * bary.z;
				#if defined(LIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES1)
					output.texcoord1 = patch[0].texcoord1 * bary.x + patch[1].texcoord1 * bary.y + patch[2].texcoord1 * bary.z;
				#endif
				#if defined(DYNAMICLIGHTMAP_ON) || defined(ASE_NEEDS_TEXTURE_COORDINATES2)
					output.texcoord2 = patch[0].texcoord2 * bary.x + patch[1].texcoord2 * bary.y + patch[2].texcoord2 * bary.z;
				#endif
				
				#if defined(ASE_PHONG_TESSELLATION)
				float3 pp[3];
				for (int i = 0; i < 3; ++i)
					pp[i] = output.positionOS.xyz - patch[i].normalOS * (dot(output.positionOS.xyz, patch[i].normalOS) - dot(patch[i].positionOS.xyz, patch[i].normalOS));
				float phongStrength = _TessPhongStrength;
				output.positionOS.xyz = phongStrength * (pp[0]*bary.x + pp[1]*bary.y + pp[2]*bary.z) + (1.0f-phongStrength) * output.positionOS.xyz;
				#endif
				UNITY_TRANSFER_INSTANCE_ID(patch[0], output);
				return VertexFunction(output);
			}
			#else
			PackedVaryings vert ( Attributes input )
			{
				return VertexFunction( input );
			}
			#endif

			void frag ( PackedVaryings input
								#if defined( ASE_DEPTH_WRITE_ON )
								,out float outputDepth : ASE_SV_DEPTH
								#endif
								, out half4 outWaterSSRData : SV_Target0
								 )
			{
				UNITY_SETUP_INSTANCE_ID(input);
				UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

				#if defined(_WATER_REFLECTION_LEGACY)
					discard;
				#endif

				#if defined(LOD_FADE_CROSSFADE)
					LODFadeCrossFade( input.positionCS );
				#endif

				#if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
					float4 shadowCoord = TransformWorldToShadowCoord( input.positionWS );
				#else
					float4 shadowCoord = float4(0, 0, 0, 0);
				#endif

				// @diogo: mikktspace compliant
				float renormFactor = 1.0 / max( FLT_MIN, length( input.normalWS ) );

				float3 PositionWS = input.positionWS;
				float3 PositionRWS = GetCameraRelativePositionWS( PositionWS );
				float3 ViewDirWS = GetWorldSpaceNormalizeViewDir( PositionWS );
				float4 ShadowCoord = shadowCoord;
				float4 ScreenPosNorm = float4( GetNormalizedScreenSpaceUV( input.positionCS ), input.positionCS.zw );
				float4 ClipPos = ComputeClipSpacePosition( ScreenPosNorm.xy, input.positionCS.z ) * input.positionCS.w;
				float4 ScreenPos = ComputeScreenPos( ClipPos );
				float3 TangentWS = input.tangentWS.xyz * renormFactor;
				float3 BitangentWS = cross( input.normalWS, input.tangentWS.xyz ) * input.tangentWS.w * renormFactor;
				float3 NormalWS = input.normalWS * renormFactor;

				#if defined( ENABLE_TERRAIN_PERPIXEL_NORMAL )
					float2 sampleCoords = (input.tangentWS.zw / _TerrainHeightmapRecipSize.zw + 0.5f) * _TerrainHeightmapRecipSize.xy;
					NormalWS = TransformObjectToWorldNormal(normalize(SAMPLE_TEXTURE2D(_TerrainNormalmapTexture, sampler_TerrainNormalmapTexture, sampleCoords).rgb * 2 - 1));
					TangentWS = -cross(GetObjectToWorldMatrix()._13_23_33, NormalWS);
					BitangentWS = cross(NormalWS, -TangentWS);
				#endif

				float2 temp_output_113_0 = (PositionWS).xz;
				float2 temp_cast_0 = (_NormalTiling1).xx;
				float temp_output_100_0 = ( _OffsetSpeed * _TimeParameters.x );
				float2 appendResult107 = (float2(( temp_output_100_0 * -0.5 ) , 0.0));
				float2 temp_cast_1 = (_NormalTiling2).xx;
				float2 appendResult108 = (float2(temp_output_100_0 , 0.0));
				float2 temp_output_116_0 = ( temp_output_113_0 * _BlendTiling );
				float3 lerpResult119 = lerp( UnpackNormalScale( SAMPLE_TEXTURE2D( _Normal_Map, sampler_Normal_Map, ( ( temp_output_113_0 * temp_cast_0 ) + appendResult107 ) ), 1.0f ) , UnpackNormalScale( SAMPLE_TEXTURE2D( _Normal_Map, sampler_Normal_Map, ( ( temp_output_113_0 * temp_cast_1 ) + appendResult108 ) ), 1.0f ) , SAMPLE_TEXTURE2D( _Blend_Map, sampler_Blend_Map, ( temp_output_116_0 + ( temp_output_116_0 + ( _TimeParameters.y * _BlendOffsetSpeed ) ) ) ).r);
				float3 normalizeResult125 = normalize( lerpResult119 );
				float3 temp_output_1_0_g8 = normalizeResult125;
				float temp_output_2_0_g8 = _NormalMapStrength;
				float lerpResult5_g8 = lerp( 1.0 , (temp_output_1_0_g8).z , saturate( temp_output_2_0_g8 ));
				float3 appendResult8_g8 = (float3(( (temp_output_1_0_g8).xy * temp_output_2_0_g8 ) , lerpResult5_g8));
				float3 NormalFinal131 = appendResult8_g8;
				
				float depthLinearEye243 = LinearEyeDepth( SHADERGRAPH_SAMPLE_SCENE_DEPTH( ScreenPosNorm.xy ), _ZBufferParams );
				float3 worldToView250 = mul( UNITY_MATRIX_V, float4( PositionWS, 1 ) ).xyz;
				float AlphaFinal195 = saturate(  (0.0 + ( ( depthLinearEye243 - ( worldToView250.z * -1.0 ) ) - 0.0 ) * ( 1.0 - 0.0 ) / ( _EdgeFade - 0.0 ) ) );
				

				float3 Normal = NormalFinal131;
				float Smoothness = 1.0;
				float Alpha = AlphaFinal195;
				float AlphaClipThreshold = 0.5;

				#ifdef ASE_DEPTH_WRITE_ON
					float DepthValue = input.positionCS.z;
				#endif

				#if defined( _ALPHATEST_ON )
					AlphaDiscard( Alpha, AlphaClipThreshold );
				#endif

				#if defined( ASE_DEPTH_WRITE_ON )
					outputDepth = DepthValue;
				#endif

				#if defined(_NORMALMAP)
					#if _NORMAL_DROPOFF_TS
						float3 waterNormalWS = TransformTangentToWorld(Normal, half3x3(TangentWS, BitangentWS, NormalWS));
					#elif _NORMAL_DROPOFF_OS
						float3 waterNormalWS = TransformObjectToWorldNormal(Normal);
					#elif _NORMAL_DROPOFF_WS
						float3 waterNormalWS = Normal;
					#endif
				#else
					float3 waterNormalWS = NormalWS;
				#endif

				outWaterSSRData = half4(NormalizeNormalPerPixel(waterNormalWS), saturate(Smoothness));
			}

			ENDHLSL
		}

		
		Pass
		{
			
			Name "PathTracing"
			Tags { "LightMode"="PathTracing" "PathTracingAnyHit"="True" }

			HLSLPROGRAM

			#define ASE_GEOMETRY
			#define ASE_BLEND_MODE 0
			#define _ALPHATEST_ON
			#define _NORMAL_DROPOFF_TS 1
			#define ASE_FOG 1
			#define _SURFACE_TYPE_TRANSPARENT 1
			#define _EMISSION
			#define _NORMALMAP 1
			#define ASE_VERSION 19916
			#define ASE_SRP_VERSION 170700
			#define ASE_USING_SAMPLING_MACROS 1


			#pragma raytracing PathTracing
			// @IllusionRP: ASE locates the graph input functions from these stage declarations.
			// #pragma vertex vert
			// #pragma fragment frag

			#define SHADERPASS SHADERPASS_PATH_TRACING
			#define _PATH_TRACING_TRANSMISSION_REFRACTIVE 1

			#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/PathTracing/PathTracingHit.hlsl"
			#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
			#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Texture.hlsl"
			#include "Packages/com.kurisu.illusion-render-pipelines/Shaders/Lit/Lighting.hlsl"
			#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ShaderGraphFunctions.hlsl"
			#include "Packages/com.kurisu.illusion-render-pipelines/Shaders/Water/WaterShaderGraphFunctions.hlsl"
			#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/PathTracing/PathTracingLitSurface.hlsl"

			#define ASE_NEEDS_WORLD_POSITION
			#define ASE_NEEDS_FRAG_WORLD_POSITION


			struct Attributes
			{
				float4 positionOS : POSITION;
				half3 normalOS : NORMAL;
				half4 tangentOS : TANGENT;
				float4 texcoord : TEXCOORD0;
				float4 texcoord1 : TEXCOORD1;
				float4 texcoord2 : TEXCOORD2;
				float4 texcoord3 : TEXCOORD3;
				float4 color : COLOR;
				
			};

			struct PackedVaryings
			{
				float4 positionCS : SV_POSITION;
				float3 positionWS : TEXCOORD0;
				
			};

			CBUFFER_START(UnityPerMaterial)
				float4 _ColorBright;
				float4 _ColorDeep;
				float4 _EdgeColor;
				float2 _BlendOffsetSpeed;
				float2 _RefractionFade;
				float2 _WaterDepthRange;
				float _NormalTiling1;
				float _OffsetSpeed;
				float _NormalTiling2;
				float _BlendTiling;
				float _NormalMapStrength;
				float _Metallic;
				float _EdgeFade;
				float _RefractIntensity;
				float _ColorAlpha;
				float _Ior;
				float _PathTracingSmoothness;
				float4 _TransmittanceColor;
				float _TransmittanceDistance;
			#ifdef ASE_TRANSMISSION
				float _TransmissionShadow;
			#endif
			#ifdef ASE_TRANSLUCENCY
				float _TransStrength;
				float _TransNormal;
				float _TransScattering;
				float _TransDirect;
				float _TransAmbient;
				float _TransShadow;
			#endif
			#ifdef ASE_TESSELLATION
				float _TessPhongStrength;
				float _TessValue;
				float _TessMin;
				float _TessMax;
				float _TessEdgeLength;
				float _TessMaxDisp;
			#endif
			CBUFFER_END

			TEXTURE2D(_Normal_Map);
			SAMPLER(sampler_Normal_Map);
			TEXTURE2D(_Blend_Map);
			SAMPLER(sampler_Blend_Map);


			
			PackedVaryings VertexFunction( Attributes input  )
			{
				PackedVaryings output = (PackedVaryings)0;

				

				input.normalOS = input.normalOS;
				input.tangentOS = input.tangentOS;

				output.positionWS = g_PathTracingHit.positionWS;
				return output;
			}

			PackedVaryings vert ( Attributes input )
			{
				return VertexFunction( input );
			}

			#define PATH_TRACING_TEMPLATE_SURFACE PathTracingLitSurface

			// Water is a smooth dielectric interface over an absorbing medium, as in UE's path tracer. The raster screen-space
			// composition, depth colors and edge fade have no path tracing counterpart.
			PathTracingLitSurface frag ( PackedVaryings input  )
			{
				float3 PositionWS = g_PathTracingHit.positionWS;
				float3 PositionRWS = GetCameraRelativePositionWS( PositionWS );
				float3 ViewDirWS = g_PathTracingHit.viewDirWS;
				float4 ShadowCoord = float4( 0, 0, 0, 0 );
				float4 ScreenPosNorm = g_PathTracingScreenPosition;
				float4 ClipPos = ComputeClipSpacePosition( ScreenPosNorm.xy, ScreenPosNorm.z );
				float4 ScreenPos = ComputeScreenPos( ClipPos );
				float3 TangentWS = g_PathTracingHit.tangentWS.xyz;
				float3 BitangentWS = cross( g_PathTracingHit.vertexNormalWS, g_PathTracingHit.tangentWS.xyz ) * g_PathTracingHit.tangentWS.w;
				float3 NormalWS = g_PathTracingHit.vertexNormalWS;
				float FaceSign = g_PathTracingHit.frontFacing ? 1.0 : -1.0;

				float2 temp_output_113_0 = (PositionWS).xz;
				float2 temp_cast_0 = (_NormalTiling1).xx;
				float temp_output_100_0 = ( _OffsetSpeed * _TimeParameters.x );
				float2 appendResult107 = (float2(( temp_output_100_0 * -0.5 ) , 0.0));
				float2 temp_cast_1 = (_NormalTiling2).xx;
				float2 appendResult108 = (float2(temp_output_100_0 , 0.0));
				float2 temp_output_116_0 = ( temp_output_113_0 * _BlendTiling );
				float3 lerpResult119 = lerp( UnpackNormalScale( SAMPLE_TEXTURE2D( _Normal_Map, sampler_Normal_Map, ( ( temp_output_113_0 * temp_cast_0 ) + appendResult107 ) ), 1.0f ) , UnpackNormalScale( SAMPLE_TEXTURE2D( _Normal_Map, sampler_Normal_Map, ( ( temp_output_113_0 * temp_cast_1 ) + appendResult108 ) ), 1.0f ) , SAMPLE_TEXTURE2D( _Blend_Map, sampler_Blend_Map, ( temp_output_116_0 + ( temp_output_116_0 + ( _TimeParameters.y * _BlendOffsetSpeed ) ) ) ).r);
				float3 normalizeResult125 = normalize( lerpResult119 );
				float3 temp_output_1_0_g8 = normalizeResult125;
				float temp_output_2_0_g8 = _NormalMapStrength;
				float lerpResult5_g8 = lerp( 1.0 , (temp_output_1_0_g8).z , saturate( temp_output_2_0_g8 ));
				float3 appendResult8_g8 = (float3(( (temp_output_1_0_g8).xy * temp_output_2_0_g8 ) , lerpResult5_g8));
				float3 NormalFinal131 = appendResult8_g8;
				

				float3 Normal = NormalFinal131;

				PathTracingLitSurface surface = PathTracingInitLitSurface();
				#ifdef _NORMALMAP
					#if _NORMAL_DROPOFF_TS
						surface.normalWS = TransformTangentToWorld( Normal, half3x3( TangentWS, BitangentWS, NormalWS ) );
					#elif _NORMAL_DROPOFF_OS
						surface.normalWS = TransformObjectToWorldNormal( Normal );
					#elif _NORMAL_DROPOFF_WS
						surface.normalWS = Normal;
					#endif
					surface.normalWS = SafeNormalize( surface.normalWS );
				#else
					surface.normalWS = NormalWS;
				#endif
				surface.albedo = 0.0;
				surface.specular = 0.0;
				surface.metallic = 0.0;
				surface.smoothness = _PathTracingSmoothness;
				surface.emission = 0.0;
				surface.alpha = 1.0;
				surface.specularTransmission = 1.0;
				surface.transmissionTint = 1.0;
				surface.ior = _Ior;
				return surface;
			}

			void PathTracingWriteTemplateSurface( inout IllusionPathPayload payload, PathTracingHitContext hit, PathTracingLitSurface surface )
			{
				PathTracingWriteLitSurface( payload, hit, surface );
			}

			float PathTracingTemplateCoverage( PathTracingLitSurface surface )
			{
				return 1.0;
			}

			#include "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/PathTracing/PathTracingTemplatePass.hlsl"

			ENDHLSL
		}
		
	}
	
//	FallBack "Hidden/Shader Graph/FallbackError"
	CustomEditor "AmplifyShaderEditor.MaterialInspector"
	
	Fallback Off
}
/*ASEBEGIN
Version=19916
{"type":"AmplifyShaderEditor.RangedFloatNode, AmplifyShaderEditor","id":101,"pos":[-5170.916,-1095.845],"params":["Float","False","Property","_OffsetSpeed","OffsetSpeed","5","0","Create","True","0","0","0","False","0","False","Object","-1","","0","0.01","0","0","0","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.SimpleTimeNode, AmplifyShaderEditor","id":99,"pos":[-5204.264,-961.214],"params":["Float","False","False","False","False","False","1","0","FLOAT","1","False","5","FLOAT","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4"]}
{"type":"AmplifyShaderEditor.SinTimeNode, AmplifyShaderEditor","id":102,"pos":[-5234.156,-634.6041],"params":["Float","False","0","5","FLOAT4","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4"]}
{"type":"AmplifyShaderEditor.Vector2Node, AmplifyShaderEditor","id":247,"pos":[-5269.268,-441.315],"params":["Float","False","Property","_BlendOffsetSpeed","BlendOffsetSpeed","16","0","Create","True","0","0","0","False","0","False","Object","-1","","0,0","0,0","0","3","FLOAT2","0","FLOAT","1","FLOAT","2"]}
{"type":"AmplifyShaderEditor.SimpleMultiplyOpNode, AmplifyShaderEditor","id":100,"pos":[-4907.916,-1019.845],"params":["Float","False","2","2","0","FLOAT","0","False","1","FLOAT","0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.RangedFloatNode, AmplifyShaderEditor","id":115,"pos":[-4842.878,-368.7097],"params":["Inherit","False","Property","_BlendTiling","BlendTiling","7","0","Create","True","0","0","0","False","0","False","Object","-1","","0","0.01","0","0","0","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.WorldPosInputsNode, AmplifyShaderEditor","id":112,"pos":[-5029.756,-699.5594],"params":["Inherit","False","0","4","FLOAT3","0","FLOAT","1","FLOAT","2","FLOAT","3"]}
{"type":"AmplifyShaderEditor.SimpleMultiplyOpNode, AmplifyShaderEditor","id":103,"pos":[-5016.415,-488.3447],"params":["Float","False","2","2","0","FLOAT","0","False","1","FLOAT2","0,0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.SimpleMultiplyOpNode, AmplifyShaderEditor","id":105,"pos":[-4736.454,-1009.246],"params":["Float","False","2","2","0","FLOAT","0","False","1","FLOAT","-0.5","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.SimpleMultiplyOpNode, AmplifyShaderEditor","id":116,"pos":[-4617.44,-540.7103],"params":["Float","False","2","2","0","FLOAT2","0,0","False","1","FLOAT","0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.SwizzleNode, AmplifyShaderEditor","id":113,"pos":[-4800.221,-554.9091],"params":["Float","False","FLOAT2","0","2","2","3","1","0","FLOAT3","0,0,0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.SimpleAddOpNode, AmplifyShaderEditor","id":114,"pos":[-4487.919,-416.2781],"params":["Float","False","2","2","0","FLOAT2","0,0","False","1","FLOAT2","0,0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.DynamicAppendNode, AmplifyShaderEditor","id":108,"pos":[-4595.906,-815.8649],"params":["Float","False","FLOAT2","4","0","FLOAT","0","False","1","FLOAT","0","False","2","FLOAT","0","False","3","FLOAT","0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.RangedFloatNode, AmplifyShaderEditor","id":111,"pos":[-4615.906,-899.8649],"params":["Float","False","Property","_NormalTiling2","NormalTiling2","3","0","Create","True","0","0","0","False","0","False","Object","-1","","0.01","0.026","0","0","0","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.DynamicAppendNode, AmplifyShaderEditor","id":107,"pos":[-4600.982,-1017.104],"params":["Float","False","FLOAT2","4","0","FLOAT","0","False","1","FLOAT","0","False","2","FLOAT","0","False","3","FLOAT","0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.RangedFloatNode, AmplifyShaderEditor","id":110,"pos":[-4626.906,-1099.865],"params":["Float","False","Property","_NormalTiling1","NormalTiling1","2","0","Create","True","0","0","0","False","0","False","Object","-1","","0.0025","0.1","0","0","0","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.SimpleAddOpNode, AmplifyShaderEditor","id":117,"pos":[-4377.439,-543.7103],"params":["Float","False","2","2","0","FLOAT2","0,0","False","1","FLOAT2","0,0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.FunctionNode, AmplifyShaderEditor","id":127,"pos":[-4385.994,-1069.375],"params":["Float","False","Tilling And Offset","-1","","6","7b40a8d6c030680458b0b4b002e971c6","0","3","2","FLOAT2","0,0","False","3","FLOAT2","0,0","False","4","FLOAT2","0,0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.FunctionNode, AmplifyShaderEditor","id":128,"pos":[-4405.249,-853.9504],"params":["Float","False","Tilling And Offset","-1","","7","7b40a8d6c030680458b0b4b002e971c6","0","3","2","FLOAT2","0,0","False","3","FLOAT2","0,0","False","4","FLOAT2","0,0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.SamplerNode, AmplifyShaderEditor","id":124,"pos":[-4172.04,-871.3296],"params":["Inherit","True","Property","_TextureSample2","Texture Sample 0","1","0","Create","True","0","0","0","False","0","False","","-1","None","None","True","0","False","white","Auto","True","Instance","122","Auto","Texture2D","False","8","0","SAMPLER2D","","False","1","FLOAT2","0,0","False","2","FLOAT","0","False","3","FLOAT2","0,0","False","4","FLOAT2","0,0","False","5","FLOAT","1","False","6","FLOAT","0","False","7","SAMPLERSTATE","","False","6","FLOAT3","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4","FLOAT3","5"]}
{"type":"AmplifyShaderEditor.SamplerNode, AmplifyShaderEditor","id":118,"pos":[-4178.423,-608.4593],"params":["Inherit","True","Property","_TextureSample0","Texture Sample 0","6","0","Create","True","0","0","0","False","0","False","","-1","None","None","True","0","False","white","Auto","False","Instance","121","Auto","Texture2D","False","8","0","SAMPLER2D","","False","1","FLOAT2","0,0","False","2","FLOAT","0","False","3","FLOAT2","0,0","False","4","FLOAT2","0,0","False","5","FLOAT","1","False","6","FLOAT","0","False","7","SAMPLERSTATE","","False","6","COLOR","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4","FLOAT3","5"]}
{"type":"AmplifyShaderEditor.SamplerNode, AmplifyShaderEditor","id":123,"pos":[-4155.275,-1102.585],"params":["Inherit","True","Property","_TextureSample1","Texture Sample 0","1","0","Create","True","0","0","0","False","0","False","","-1","None","None","True","0","False","white","Auto","True","Instance","122","Auto","Texture2D","False","8","0","SAMPLER2D","","False","1","FLOAT2","0,0","False","2","FLOAT","0","False","3","FLOAT2","0,0","False","4","FLOAT2","0,0","False","5","FLOAT","1","False","6","FLOAT","0","False","7","SAMPLERSTATE","","False","6","FLOAT3","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4","FLOAT3","5"]}
{"type":"AmplifyShaderEditor.LerpOp, AmplifyShaderEditor","id":119,"pos":[-3760.146,-953.1888],"params":["Inherit","False","3","0","FLOAT3","0,0,0","False","1","FLOAT3","0,0,0","False","2","FLOAT","0","False","1","FLOAT3","0"]}
{"type":"AmplifyShaderEditor.NormalizeNode, AmplifyShaderEditor","id":125,"pos":[-3592.04,-945.3296],"params":["Inherit","False","False","1","0","FLOAT3","0,0,0","False","1","FLOAT3","0"]}
{"type":"AmplifyShaderEditor.RangedFloatNode, AmplifyShaderEditor","id":129,"pos":[-3540.885,-790.563],"params":["Inherit","False","Property","_NormalMapStrength","NormalMapStrength","4","0","Create","True","0","0","0","False","0","False","Object","-1","","0","0.145","0","1","0","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.FunctionNode, AmplifyShaderEditor","id":130,"pos":[-3283.012,-950.7101],"params":["Inherit","False","Normal Strength","-1","","8","fc4d2488f1c39a9468cfaef207db9df6","0","2","1","FLOAT3","0,0,0","False","2","FLOAT","0","False","1","FLOAT3","0"]}
{"type":"AmplifyShaderEditor.RegisterLocalVarNode, AmplifyShaderEditor","id":131,"pos":[-3009.442,-954.6816],"params":["Inherit","False","NormalFinal","-1","True","1","0","FLOAT3","0,0,0","False","1","FLOAT3","0"]}
{"type":"AmplifyShaderEditor.WorldPosInputsNode, AmplifyShaderEditor","id":249,"pos":[-2156.156,1324.835],"params":["Inherit","False","0","4","FLOAT3","0","FLOAT","1","FLOAT","2","FLOAT","3"]}
{"type":"AmplifyShaderEditor.TransformPositionNode, AmplifyShaderEditor","id":250,"pos":[-1958.156,1322.835],"params":["Inherit","False","World","View","False","Fast","True","1","0","FLOAT3","0,0,0","False","5","FLOAT3","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4"]}
{"type":"AmplifyShaderEditor.ScreenDepthNode, AmplifyShaderEditor","id":243,"pos":[-1875.764,1170.995],"params":["Inherit","False","0","1","0","FLOAT4","0,0,0,0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.SimpleMultiplyOpNode, AmplifyShaderEditor","id":187,"pos":[-1659.693,1453.388],"params":["Inherit","False","2","2","0","FLOAT","0","False","1","FLOAT","-1","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.SimpleSubtractOpNode, AmplifyShaderEditor","id":188,"pos":[-1450.693,1295.388],"params":["Inherit","False","2","2","0","FLOAT","0","False","1","FLOAT","0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.RangedFloatNode, AmplifyShaderEditor","id":192,"pos":[-1098.406,1372.132],"params":["Inherit","False","Property","_EdgeFade","EdgeFade","10","0","Create","True","0","0","0","False","0","False","Object","-1","","0.2","0.29","0","1","0","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.TFHCRemapNode, AmplifyShaderEditor","id":191,"pos":[-735.3016,1289.431],"params":["Inherit","False","5","0","FLOAT","0","False","1","FLOAT","0","False","2","FLOAT","1","False","3","FLOAT","0","False","4","FLOAT","1","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.SaturateNode, AmplifyShaderEditor","id":193,"pos":[-436.2192,1292.096],"params":["Inherit","False","1","0","FLOAT","0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.RegisterLocalVarNode, AmplifyShaderEditor","id":195,"pos":[-267.343,1289.75],"params":["Inherit","True","AlphaFinal","-1","True","1","0","FLOAT","0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.SimpleMultiplyOpNode, AmplifyShaderEditor","id":15,"pos":[-1679.983,-573.9908],"params":["Inherit","False","2","2","0","FLOAT2","0,0","False","1","FLOAT","0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.SwizzleNode, AmplifyShaderEditor","id":16,"pos":[-1847.984,-573.9908],"params":["Inherit","False","FLOAT2","0","1","2","3","1","0","FLOAT3","0,0,0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.SwizzleNode, AmplifyShaderEditor","id":17,"pos":[-1649.084,-429.4018],"params":["Inherit","False","FLOAT2","0","1","2","3","1","0","FLOAT4","0,0,0,0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.SimpleAddOpNode, AmplifyShaderEditor","id":18,"pos":[-1431.983,-485.3018],"params":["Inherit","False","2","2","0","FLOAT2","0,0","False","1","FLOAT2","0,0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.ScreenPosInputsNode, AmplifyShaderEditor","id":34,"pos":[-1525.402,-2324.419],"params":["Float","False","0","False","0","5","FLOAT4","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4"]}
{"type":"AmplifyShaderEditor.NegateNode, AmplifyShaderEditor","id":36,"pos":[-1816.31,-2785.03],"params":["Inherit","False","1","0","FLOAT3","0,0,0","False","1","FLOAT3","0"]}
{"type":"AmplifyShaderEditor.ReflectOpNode, AmplifyShaderEditor","id":39,"pos":[-1602.78,-2777.131],"params":["Inherit","True","2","0","FLOAT3","0,0,0","False","1","FLOAT3","0,0,0","False","1","FLOAT3","0"]}
{"type":"AmplifyShaderEditor.LerpOp, AmplifyShaderEditor","id":40,"pos":[-582.9385,-1574.318],"params":["Inherit","False","3","0","FLOAT4","0,0,0,0","False","1","FLOAT4","0,0,0,0","False","2","FLOAT","0","False","1","FLOAT4","0"]}
{"type":"AmplifyShaderEditor.WorldPosInputsNode, AmplifyShaderEditor","id":41,"pos":[-2262.195,-1706.611],"params":["Inherit","False","0","4","FLOAT3","0","FLOAT","1","FLOAT","2","FLOAT","3"]}
{"type":"AmplifyShaderEditor.LerpOp, AmplifyShaderEditor","id":43,"pos":[-886.892,-1606.514],"params":["Inherit","False","3","0","FLOAT4","0,0,0,0","False","1","FLOAT4","0,0,0,0","False","2","FLOAT","0","False","1","FLOAT4","0"]}
{"type":"AmplifyShaderEditor.TransformPositionNode, AmplifyShaderEditor","id":45,"pos":[-2054.194,-1710.611],"params":["Inherit","False","World","View","False","Fast","True","1","0","FLOAT3","0,0,0","False","5","FLOAT3","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4"]}
{"type":"AmplifyShaderEditor.SmoothstepOpNode, AmplifyShaderEditor","id":30,"pos":[-1136.059,-1339.589],"params":["Inherit","False","3","0","FLOAT","0","False","1","FLOAT","0","False","2","FLOAT","0.3","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.WireNode, AmplifyShaderEditor","id":134,"pos":[-2388.058,-67.64465],"params":["Inherit","False","Tensions","1","1","1","0","FLOAT3","0,0,0","False","1","FLOAT3","0"]}
{"type":"AmplifyShaderEditor.WireNode, AmplifyShaderEditor","id":133,"pos":[-2450.91,-98.16621],"params":["Inherit","False","Tensions","1","1","1","0","FLOAT3","0,0,0","False","1","FLOAT3","0"]}
{"type":"AmplifyShaderEditor.SaturateNode, AmplifyShaderEditor","id":12,"pos":[-1897.617,-904.4688],"params":["Inherit","False","1","0","FLOAT","0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.SimpleMultiplyOpNode, AmplifyShaderEditor","id":14,"pos":[-1558.618,-825.4686],"params":["Inherit","False","2","2","0","FLOAT","0","False","1","FLOAT2","0,0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.TFHCRemapNode, AmplifyShaderEditor","id":32,"pos":[-2142.733,-1002.115],"params":["Inherit","False","5","0","FLOAT","0","False","1","FLOAT","0","False","2","FLOAT","1","False","3","FLOAT","0","False","4","FLOAT","1","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.OneMinusNode, AmplifyShaderEditor","id":13,"pos":[-1741.917,-933.0686],"params":["Inherit","False","1","0","FLOAT","0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.RangedFloatNode, AmplifyShaderEditor","id":19,"pos":[-2012.986,-476.8908],"params":["Inherit","False","Property","_RefractIntensity","RefractIntensity","9","0","Create","True","0","0","0","False","0","False","Object","-1","","1","1","0","5","0","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.SwizzleNode, AmplifyShaderEditor","id":141,"pos":[-1599.336,521.4312],"params":["Inherit","False","FLOAT","3","1","2","3","1","0","FLOAT4","0,0,0,0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.SimpleMaxOpNode, AmplifyShaderEditor","id":142,"pos":[-845.0909,503.1539],"params":["Inherit","False","2","2","0","FLOAT","0","False","1","FLOAT","0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.TFHCRemapNode, AmplifyShaderEditor","id":143,"pos":[-686.6874,595.7595],"params":["Inherit","False","5","0","FLOAT","0","False","1","FLOAT","0","False","2","FLOAT","1","False","3","FLOAT","0","False","4","FLOAT","1","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.SimpleSubtractOpNode, AmplifyShaderEditor","id":138,"pos":[-1044.79,504.9367],"params":["Inherit","False","2","2","0","FLOAT","0","False","1","FLOAT","0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.Vector2Node, AmplifyShaderEditor","id":145,"pos":[-1046.015,635.8438],"params":["Inherit","False","Property","_WaterDepthRange","WaterDepthRange","12","0","Create","True","0","0","0","False","0","False","Object","-1","","0,0","0,8.5","0","3","FLOAT2","0","FLOAT","1","FLOAT","2"]}
{"type":"AmplifyShaderEditor.SaturateNode, AmplifyShaderEditor","id":147,"pos":[-443.6087,602.4066],"params":["Inherit","False","1","0","FLOAT","0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.ColorNode, AmplifyShaderEditor","id":151,"pos":[-427.0421,233.5125],"params":["Inherit","False","Property","_ColorDeep","ColorDeep","14","0","Create","True","0","0","0","False","0","False","Object","-1","","0.09411765,0.3098039,0.254902,0","0.745283,0.745283,0.745283,1","True","True","0","6","COLOR","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4","FLOAT3","5"]}
{"type":"AmplifyShaderEditor.ColorNode, AmplifyShaderEditor","id":152,"pos":[-429.3068,33.71812],"params":["Inherit","False","Property","_ColorBright","ColorBright","13","0","Create","True","0","0","0","False","0","False","Object","-1","","0.1137255,0.4784314,0.6235294,0","0.6132076,0.6132076,0.6132076,1","True","True","0","6","COLOR","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4","FLOAT3","5"]}
{"type":"AmplifyShaderEditor.ComponentMaskNode, AmplifyShaderEditor","id":153,"pos":[-144.1938,69.09091],"params":["Inherit","False","True","True","True","False","Mask","True","2","0","COLOR","0,0,0,0","False","1","INT","0","False","1","FLOAT3","0"]}
{"type":"AmplifyShaderEditor.ComponentMaskNode, AmplifyShaderEditor","id":154,"pos":[-174.7285,227.3017],"params":["Inherit","False","True","True","True","False","Mask","True","2","0","COLOR","0,0,0,0","False","1","INT","0","False","1","FLOAT3","0"]}
{"type":"AmplifyShaderEditor.LerpOp, AmplifyShaderEditor","id":150,"pos":[129.2103,117.6138],"params":["Inherit","False","3","0","FLOAT3","0,0,0","False","1","FLOAT3","0,0,0","False","2","FLOAT","0","False","1","FLOAT3","0"]}
{"type":"AmplifyShaderEditor.SimpleMultiplyOpNode, AmplifyShaderEditor","id":155,"pos":[263.8646,7.757751],"params":["Inherit","False","2","2","0","COLOR","0,0,0,0","False","1","FLOAT3","0,0,0","False","1","COLOR","0"]}
{"type":"AmplifyShaderEditor.LerpOp, AmplifyShaderEditor","id":156,"pos":[465.8646,87.75775],"params":["Inherit","False","3","0","COLOR","0,0,0,0","False","1","COLOR","0,0,0,0","False","2","FLOAT","0","False","1","COLOR","0"]}
{"type":"AmplifyShaderEditor.RangedFloatNode, AmplifyShaderEditor","id":157,"pos":[105.8646,269.7578],"params":["Inherit","False","Property","_ColorAlpha","ColorAlpha","15","0","Create","True","0","0","0","False","0","False","Object","-1","","0","0.165","0","1","0","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.LerpOp, AmplifyShaderEditor","id":27,"pos":[1126.027,-689.2473],"params":["Inherit","True","3","0","FLOAT4","0,0,0,0","False","1","FLOAT4","0,0,0,0","False","2","FLOAT","0","False","1","FLOAT4","0"]}
{"type":"AmplifyShaderEditor.RegisterLocalVarNode, AmplifyShaderEditor","id":148,"pos":[1445.771,-689.9007],"params":["Inherit","False","ColorFinal","-1","True","1","0","FLOAT4","0,0,0,0","False","1","FLOAT4","0"]}
{"type":"AmplifyShaderEditor.SimpleAddOpNode, AmplifyShaderEditor","id":158,"pos":[752.8511,342.775],"params":["Inherit","False","2","2","0","COLOR","0,0,0,0","False","1","COLOR","0,0,0,0","False","1","COLOR","0"]}
{"type":"AmplifyShaderEditor.SaturateNode, AmplifyShaderEditor","id":159,"pos":[987.73,343.3994],"params":["Inherit","False","1","0","COLOR","0,0,0,0","False","1","COLOR","0"]}
{"type":"AmplifyShaderEditor.ColorNode, AmplifyShaderEditor","id":52,"pos":[1612.552,-2506.957],"params":["Inherit","False","Constant","_Color0","Color 0","2","0","Create","True","0","0","0","False","0","False","Object","-1","","0,0,0,0","0,0,0,0","True","True","0","6","COLOR","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4","FLOAT3","5"]}
{"type":"AmplifyShaderEditor.GetLocalVarNode, AmplifyShaderEditor","id":132,"pos":[1634.219,-2321.377],"params":["Inherit","False","131","NormalFinal","1","0","OBJECT","","False","1","FLOAT3","0"]}
{"type":"AmplifyShaderEditor.SamplerNode, AmplifyShaderEditor","id":122,"pos":[2326.01,-2464.039],"params":["Inherit","True","Property","_Normal_Map","Normal Map","1","2","[NoScaleOffset]","[Normal]","Create","False","0","0","0","False","0","False","","-1","None","dd444bbd1a5706d44a4dd972e16eeb37","True","0","True","bump","Auto","True","Object","-1","Auto","Texture2D","False","8","0","SAMPLER2D","","False","1","FLOAT2","0,0","False","2","FLOAT","0","False","3","FLOAT2","0,0","False","4","FLOAT2","0,0","False","5","FLOAT","1","False","6","FLOAT","0","False","7","SAMPLERSTATE","","False","6","FLOAT3","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4","FLOAT3","5"]}
{"type":"AmplifyShaderEditor.SamplerNode, AmplifyShaderEditor","id":121,"pos":[2647.018,-2464.633],"params":["Inherit","True","Property","_Blend_Map","Blend Map","6","1","[NoScaleOffset]","Create","False","0","0","0","False","0","False","","-1","None","202102724a9170f4580890744f2af4e4","True","0","False","white","Auto","False","Object","-1","Auto","Texture2D","False","8","0","SAMPLER2D","","False","1","FLOAT2","0,0","False","2","FLOAT","0","False","3","FLOAT2","0,0","False","4","FLOAT2","0,0","False","5","FLOAT","1","False","6","FLOAT","0","False","7","SAMPLERSTATE","","False","6","COLOR","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4","FLOAT3","5"]}
{"type":"AmplifyShaderEditor.SimpleMultiplyOpNode, AmplifyShaderEditor","id":160,"pos":[574.0078,483.9282],"params":["Inherit","False","2","2","0","COLOR","0,0,0,0","False","1","COLOR","0,0,0,0","False","1","COLOR","0"]}
{"type":"AmplifyShaderEditor.WireNode, AmplifyShaderEditor","id":162,"pos":[433.8759,-541.0247],"params":["Inherit","False","Tensions","1","1","1","0","COLOR","0,0,0,0","False","1","COLOR","0"]}
{"type":"AmplifyShaderEditor.WireNode, AmplifyShaderEditor","id":161,"pos":[509.7455,-490.6534],"params":["Inherit","False","Tensions","1","1","1","0","COLOR","0,0,0,0","False","1","COLOR","0"]}
{"type":"AmplifyShaderEditor.WireNode, AmplifyShaderEditor","id":163,"pos":[-861.4128,11.42492],"params":["Inherit","False","Tensions","1","1","1","0","COLOR","0,0,0,0","False","1","COLOR","0"]}
{"type":"AmplifyShaderEditor.WireNode, AmplifyShaderEditor","id":165,"pos":[-901.8766,-58.1492],"params":["Inherit","False","Tensions","1","1","1","0","COLOR","0,0,0,0","False","1","COLOR","0"]}
{"type":"AmplifyShaderEditor.SimpleSubtractOpNode, AmplifyShaderEditor","id":167,"pos":[-700.1788,2322.853],"params":["Inherit","False","2","2","0","FLOAT","0","False","1","FLOAT","0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.SwizzleNode, AmplifyShaderEditor","id":169,"pos":[-941.3896,2481.021],"params":["Inherit","False","FLOAT","3","1","2","3","1","0","FLOAT4","0,0,0,0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.SimpleMaxOpNode, AmplifyShaderEditor","id":170,"pos":[-532.7814,2316.262],"params":["Inherit","False","2","2","0","FLOAT","0","False","1","FLOAT","0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.PowerNode, AmplifyShaderEditor","id":171,"pos":[-427.3342,2481.022],"params":["Inherit","False","False","2","0","FLOAT","0","False","1","FLOAT","0.5","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.ColorNode, AmplifyShaderEditor","id":173,"pos":[-356.1575,2200.271],"params":["Inherit","False","Property","_EdgeColor","EdgeColor","11","0","Create","True","0","0","0","False","0","False","Object","-1","","0,0.7647059,1,0","0.3063812,0.358891,0.4245282,0","True","True","0","6","COLOR","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4","FLOAT3","5"]}
{"type":"AmplifyShaderEditor.Vector4Node, AmplifyShaderEditor","id":176,"pos":[-281.0262,1986.741],"params":["Inherit","False","Constant","_Vector0","Vector 0","16","0","Create","True","0","0","0","False","0","False","Object","-1","","1,1,1,0","0,0,0,0","0","5","FLOAT4","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4"]}
{"type":"AmplifyShaderEditor.WireNode, AmplifyShaderEditor","id":179,"pos":[-1315.608,2253.147],"params":["Inherit","False","Tensions","1","1","1","0","FLOAT2","0,0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.GetLocalVarNode, AmplifyShaderEditor","id":149,"pos":[1635.355,-2237.277],"params":["Inherit","False","148","ColorFinal","1","0","OBJECT","","False","1","FLOAT4","0"]}
{"type":"AmplifyShaderEditor.RangedFloatNode, AmplifyShaderEditor","id":98,"pos":[1547.994,-2041.874],"params":["Inherit","False","Property","_Metallic","Metallic","0","0","Create","True","0","0","0","False","0","False","Object","-1","","0","0.74","0","1","0","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.RangedFloatNode, AmplifyShaderEditor","id":197,"pos":[1692.139,-1949.351],"params":["Inherit","False","Constant","_Float1","Float 0","2","0","Create","True","0","0","0","False","0","False","Object","-1","","0","0","0","0","0","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.RangedFloatNode, AmplifyShaderEditor","id":53,"pos":[1689.239,-1840.422],"params":["Inherit","False","Constant","_Float0","Float 0","2","0","Create","True","0","0","0","False","0","False","Object","-1","","0.5","0","0","0","0","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.WireNode, AmplifyShaderEditor","id":180,"pos":[-1203.817,2278.761],"params":["Inherit","False","Tensions","1","1","1","0","FLOAT2","0,0","False","1","FLOAT2","0"]}
{"type":"AmplifyShaderEditor.LerpOp, AmplifyShaderEditor","id":172,"pos":[-39.12959,2152.448],"params":["Inherit","False","3","0","COLOR","0,0,0,0","False","1","COLOR","0,0,0,0","False","2","FLOAT","0","False","1","COLOR","0"]}
{"type":"AmplifyShaderEditor.SaturateNode, AmplifyShaderEditor","id":177,"pos":[132.3536,2149.127],"params":["Inherit","False","1","0","COLOR","0,0,0,0","False","1","COLOR","0"]}
{"type":"AmplifyShaderEditor.GetLocalVarNode, AmplifyShaderEditor","id":196,"pos":[1644.856,-2149.113],"params":["Inherit","False","195","AlphaFinal","1","0","OBJECT","","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.ScreenColorNode, AmplifyShaderEditor","id":238,"pos":[-1247.495,-478.4283],"params":["Inherit","False","Global","_GrabScreen0","Grab Screen 0","17","0","Create","True","0","0","0","False","0","False","","Object","-1","False","False","False","False","True","2","0","FLOAT2","0,0","False","1","FLOAT","0","False","5","COLOR","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4"]}
{"type":"AmplifyShaderEditor.Vector2Node, AmplifyShaderEditor","id":23,"pos":[-2428.163,-861.7456],"params":["Inherit","False","Property","_RefractionFade","RefractionFade","8","0","Create","True","0","0","0","False","0","False","Object","-1","","2.3,17.78","-1.29,13.83","0","3","FLOAT2","0","FLOAT","1","FLOAT","2"]}
{"type":"AmplifyShaderEditor.ScreenPosInputsNode, AmplifyShaderEditor","id":28,"pos":[-1880.784,-383.0012],"params":["Float","False","0","False","0","5","FLOAT4","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4"]}
{"type":"AmplifyShaderEditor.ScreenPosInputsNode, AmplifyShaderEditor","id":140,"pos":[-1874.714,518.9944],"params":["Float","False","1","False","0","5","FLOAT4","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4"]}
{"type":"AmplifyShaderEditor.ScreenColorNode, AmplifyShaderEditor","id":239,"pos":[-1139.275,-1583.904],"params":["Inherit","False","Global","_GrabScreen1","Grab Screen 0","17","0","Create","True","0","0","0","False","0","False","","Object","-1","False","False","False","False","True","2","0","FLOAT2","0,0","False","1","FLOAT","0","False","5","COLOR","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4"]}
{"type":"AmplifyShaderEditor.FresnelNode, AmplifyShaderEditor","id":21,"pos":[-1456.36,-93.87049],"params":["Inherit","False","Standard","WorldNormal","ViewDir","False","False","5","0","FLOAT3","0,0,1","False","4","FLOAT3","0,0,0","False","1","FLOAT","0","False","2","FLOAT","1","False","3","FLOAT","5","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.TFHCRemapNode, AmplifyShaderEditor","id":26,"pos":[-1191.557,-98.29543],"params":["Inherit","False","5","0","FLOAT","0","False","1","FLOAT","0","False","2","FLOAT","1","False","3","FLOAT","0.01","False","4","FLOAT","1","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.WorldPosInputsNode, AmplifyShaderEditor","id":35,"pos":[-1539.083,-2499.23],"params":["Inherit","False","0","4","FLOAT3","0","FLOAT","1","FLOAT","2","FLOAT","3"]}
{"type":"AmplifyShaderEditor.TransformDirectionNode, AmplifyShaderEditor","id":244,"pos":[-2174.12,-1383.216],"params":["Inherit","False","World","View","False","Fast","False","1","0","FLOAT3","0,0,0","False","4","FLOAT3","0","FLOAT","1","FLOAT","2","FLOAT","3"]}
{"type":"AmplifyShaderEditor.ScreenDepthNode, AmplifyShaderEditor","id":237,"pos":[-950.6525,2251.361],"params":["Inherit","False","0","1","0","FLOAT4","0,0,0,0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.ScreenPosInputsNode, AmplifyShaderEditor","id":168,"pos":[-1193.145,2438.842],"params":["Float","False","1","False","0","5","FLOAT4","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4"]}
{"type":"AmplifyShaderEditor.ScreenDepthNode, AmplifyShaderEditor","id":242,"pos":[-1266.527,491.9671],"params":["Inherit","False","0","1","0","FLOAT4","0,0,0,0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.ReflectOpNode, AmplifyShaderEditor","id":42,"pos":[-1796.58,-1481.9],"params":["Inherit","True","2","0","FLOAT3","0,0,0","False","1","FLOAT3","0,0,0","False","1","FLOAT3","0"]}
{"type":"AmplifyShaderEditor.ViewDirInputsCoordNode, AmplifyShaderEditor","id":46,"pos":[-1534.669,-2123.273],"params":["Inherit","False","World","False","0","4","FLOAT3","0","FLOAT","1","FLOAT","2","FLOAT","3"]}
{"type":"AmplifyShaderEditor.RangedFloatNode, AmplifyShaderEditor","id":246,"pos":[-1453.708,-1916.18],"params":["Inherit","False","Constant","_Float2","Float 2","17","0","Create","True","0","0","0","False","0","False","Object","-1","","0","0","0","0","0","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.CustomExpressionNode, AmplifyShaderEditor","id":50,"pos":[-1270.025,-2540.274],"params":["Half","False","return GlossyEnvironmentReflection(reflectVector, positionWS, perceptualRoughness, occlusion, normalizedScreenSpaceUV);","8","File","6","False","reflectVector","FLOAT3","0,0,0","In","","Inherit","False","False","positionWS","FLOAT3","0,0,0","In","","Inherit","False","False","perceptualRoughness","FLOAT","0","In","","Inherit","False","False","occlusion","FLOAT","1","In","","Inherit","False","False","normalizedScreenSpaceUV","FLOAT2","0,0","In","","Inherit","False","False","output","FLOAT3","0,0,0","Out","","Inherit","False","Reflection","False","False","0","b70f2f9c654fd44dca3ff648d097683e","True","","7","0","FLOAT","0","False","1","FLOAT3","0,0,0","False","2","FLOAT3","0,0,0","False","3","FLOAT","0","False","4","FLOAT","1","False","5","FLOAT2","0,0","False","6","FLOAT3","0,0,0","False","2","FLOAT","0","FLOAT3","7"]}
{"type":"AmplifyShaderEditor.ViewDirInputsCoordNode, AmplifyShaderEditor","id":38,"pos":[-2071.726,-2794.284],"params":["Inherit","False","World","True","0","4","FLOAT3","0","FLOAT","1","FLOAT","2","FLOAT","3"]}
{"type":"AmplifyShaderEditor.ScreenDepthNode, AmplifyShaderEditor","id":240,"pos":[-2424.847,-1024.822],"params":["Inherit","False","0","1","0","FLOAT4","0,0,0,0","False","1","FLOAT","0"]}
{"type":"AmplifyShaderEditor.TransformPositionNode, AmplifyShaderEditor","id":126,"pos":[-2763.124,-958.9236],"params":["Inherit","False","Tangent","World","False","Fast","True","1","0","FLOAT3","0,0,0","False","5","FLOAT3","0","FLOAT","1","FLOAT","2","FLOAT","3","FLOAT","4"]}
{"type":"AmplifyShaderEditor.ReflectionProbeNode, AmplifyShaderEditor","id":48,"pos":[-1266.422,-2041.303],"params":["Inherit","False","3","0","FLOAT3","0,0,0","False","1","FLOAT3","0,0,0","False","2","FLOAT","0","False","1","FLOAT3","0"]}
{"type":"AmplifyShaderEditor.CustomExpressionNode, AmplifyShaderEditor","id":254,"pos":[-1274.309,-554.4213],"params":["Half","False","\nfloat2 ViewSpacePosToUV(float3 pos)\n{\n    return ComputeNormalizedDeviceCoordinates(pos, UNITY_MATRIX_P);\n}\n\nhalf OutOfBoundsFade(half2 uv)\n{\n    half2 fade = 0;\n    fade.x = saturate(1 - abs(uv.x - 0.5) * 2);\n    fade.y = saturate(1 - abs(uv.y - 0.5) * 2);\n    return fade.x * fade.y;\n}\n \nsampleUV = 0;\n    valid = 0;\n    outOfBounds = 0;\n    debug = 0;\n\n    float3 baseOrigin = origin;\n    \n    direction *= stepSize;\n    const half rcpStepCount = rcp(steps);\n    \n    [loop]\n    for(int i = 0; i < steps; i++)\n    {\n        debug++;\n        //if(valid == 0)\n        {\n            origin += direction;\n            direction *= 1.5;\n            sampleUV = ViewSpacePosToUV(origin);\n\n            outOfBounds = OutOfBoundsFade(sampleUV);\n            \n            //return;\n            \n            if(!(sampleUV.x > 1 || sampleUV.x < 0 || sampleUV.y > 1 || sampleUV.y < 0))\n            {\n                float deviceDepth = SampleSceneDepth(sampleUV);\n                float3 samplePos = ViewPosFromDepth(sampleUV, deviceDepth);\n\n                if(distance(samplePos.z, origin.z) > length(direction) * thickness) continue;\n\n                \n        \n                if(samplePos.z > origin.z)\n                {\n                    valid = 1;\n                    return;\n                }\n                \n            } else\n            {\n                //outOfBounds = OutOfBoundsFade(sampleUV);\n                return;\n            }\n        }\n    }","4","File","1","False","screenUV","FLOAT2","0,0","In","","Inherit","False","SampleSceneColor","False","False","0","b70f2f9c654fd44dca3ff648d097683e","True","","1","0","FLOAT2","0,0","False","1","FLOAT4","0"]}
{"type":"AmplifyShaderEditor.CustomExpressionNode, AmplifyShaderEditor","id":49,"pos":[-1455.999,-1513.674],"params":["Half","False","\nfloat2 ViewSpacePosToUV(float3 pos)\n{\n    return ComputeNormalizedDeviceCoordinates(pos, UNITY_MATRIX_P);\n}\n\nhalf OutOfBoundsFade(half2 uv)\n{\n    half2 fade = 0;\n    fade.x = saturate(1 - abs(uv.x - 0.5) * 2);\n    fade.y = saturate(1 - abs(uv.y - 0.5) * 2);\n    return fade.x * fade.y;\n}\n \nsampleUV = 0;\n    valid = 0;\n    outOfBounds = 0;\n    debug = 0;\n\n    float3 baseOrigin = origin;\n    \n    direction *= stepSize;\n    const half rcpStepCount = rcp(steps);\n    \n    [loop]\n    for(int i = 0; i < steps; i++)\n    {\n        debug++;\n        //if(valid == 0)\n        {\n            origin += direction;\n            direction *= 1.5;\n            sampleUV = ViewSpacePosToUV(origin);\n\n            outOfBounds = OutOfBoundsFade(sampleUV);\n            \n            //return;\n            \n            if(!(sampleUV.x > 1 || sampleUV.x < 0 || sampleUV.y > 1 || sampleUV.y < 0))\n            {\n                float deviceDepth = SampleSceneDepth(sampleUV);\n                float3 samplePos = ViewPosFromDepth(sampleUV, deviceDepth);\n\n                if(distance(samplePos.z, origin.z) > length(direction) * thickness) continue;\n\n                \n        \n                if(samplePos.z > origin.z)\n                {\n                    valid = 1;\n                    return;\n                }\n                \n            } else\n            {\n                //outOfBounds = OutOfBoundsFade(sampleUV);\n                return;\n            }\n        }\n    }","8","File","9","True","origin","FLOAT3","0,0,0","In","","Inherit","False","True","direction","FLOAT3","0,0,0","In","","Inherit","False","True","steps","FLOAT","12","In","","Inherit","False","True","stepSize","FLOAT","0.2","In","","Inherit","False","True","thickness","FLOAT","1","In","","Inherit","False","True","sampleUV","FLOAT2","0,0","Out","","Inherit","False","True","valid","FLOAT","0","Out","","Inherit","False","True","outOfBounds","FLOAT","0","Out","","Inherit","False","True","debug","FLOAT","0","Out","","Inherit","False","Raymarch","False","False","0","b70f2f9c654fd44dca3ff648d097683e","True","","10","0","FLOAT","0","False","1","FLOAT3","0,0,0","False","2","FLOAT3","0,0,0","False","3","FLOAT","12","False","4","FLOAT","0.2","False","5","FLOAT","1","False","6","FLOAT2","0,0","False","7","FLOAT","0","False","8","FLOAT","0","False","9","FLOAT","0","False","5","FLOAT","0","FLOAT2","7","FLOAT","8","FLOAT","9","FLOAT","10"]}
{"type":"AmplifyShaderEditor.CustomExpressionNode, AmplifyShaderEditor","id":253,"pos":[-1170.115,-1676.302],"params":["Half","False","\nfloat2 ViewSpacePosToUV(float3 pos)\n{\n    return ComputeNormalizedDeviceCoordinates(pos, UNITY_MATRIX_P);\n}\n\nhalf OutOfBoundsFade(half2 uv)\n{\n    half2 fade = 0;\n    fade.x = saturate(1 - abs(uv.x - 0.5) * 2);\n    fade.y = saturate(1 - abs(uv.y - 0.5) * 2);\n    return fade.x * fade.y;\n}\n \nsampleUV = 0;\n    valid = 0;\n    outOfBounds = 0;\n    debug = 0;\n\n    float3 baseOrigin = origin;\n    \n    direction *= stepSize;\n    const half rcpStepCount = rcp(steps);\n    \n    [loop]\n    for(int i = 0; i < steps; i++)\n    {\n        debug++;\n        //if(valid == 0)\n        {\n            origin += direction;\n            direction *= 1.5;\n            sampleUV = ViewSpacePosToUV(origin);\n\n            outOfBounds = OutOfBoundsFade(sampleUV);\n            \n            //return;\n            \n            if(!(sampleUV.x > 1 || sampleUV.x < 0 || sampleUV.y > 1 || sampleUV.y < 0))\n            {\n                float deviceDepth = SampleSceneDepth(sampleUV);\n                float3 samplePos = ViewPosFromDepth(sampleUV, deviceDepth);\n\n                if(distance(samplePos.z, origin.z) > length(direction) * thickness) continue;\n\n                \n        \n                if(samplePos.z > origin.z)\n                {\n                    valid = 1;\n                    return;\n                }\n                \n            } else\n            {\n                //outOfBounds = OutOfBoundsFade(sampleUV);\n                return;\n            }\n        }\n    }","4","File","1","False","screenUV","FLOAT2","0,0","In","","Inherit","False","SampleSceneColor","False","False","0","b70f2f9c654fd44dca3ff648d097683e","True","","1","0","FLOAT2","0,0","False","1","FLOAT4","0"]}
{"type":"AmplifyShaderEditor.TemplateMultiPassMasterNode, AmplifyShaderEditor","id":2,"pos":[0,0],"params":["Float","False","False","-1","2","AmplifyShaderEditor.MaterialInspector","0","25","New Amplify Shader","d7b9740d651f4f47a45c1ff0e4fac727","True","ShadowCaster","0","1","ShadowCaster","0","False","False","False","False","False","False","False","False","False","False","False","False","True","0","False","","False","True","0","False","","False","False","False","False","False","False","False","False","False","True","False","0","False","","255","False","","255","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","False","True","1","False","","True","3","False","","True","True","0","False","","0","False","","False","True","4","RenderPipeline=UniversalPipeline","RenderType=Opaque=RenderType","Queue=Geometry=Queue=0","UniversalMaterialType=Lit","True","3","True","14","all","0","False","False","False","False","False","False","False","False","False","False","False","False","False","True","0","False","","False","False","False","True","False","False","False","False","0","False","","False","False","False","False","False","False","False","False","False","True","1","False","","True","3","False","","False","False","True","1","LightMode=ShadowCaster","False","False","0","False","","0","0","Standard","0","False","0"]}
{"type":"AmplifyShaderEditor.TemplateMultiPassMasterNode, AmplifyShaderEditor","id":3,"pos":[0,0],"params":["Float","False","False","-1","2","AmplifyShaderEditor.MaterialInspector","0","25","New Amplify Shader","d7b9740d651f4f47a45c1ff0e4fac727","True","DepthOnly","0","2","DepthOnly","0","False","False","False","False","False","False","False","False","False","False","False","False","True","0","False","","False","True","0","False","","False","False","False","False","False","False","False","False","False","True","False","0","False","","255","False","","255","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","False","True","1","False","","True","3","False","","True","True","0","False","","0","False","","False","True","4","RenderPipeline=UniversalPipeline","RenderType=Opaque=RenderType","Queue=Geometry=Queue=0","UniversalMaterialType=Lit","True","3","True","14","all","0","False","False","False","False","False","False","False","False","False","False","False","False","False","True","0","False","","False","False","False","True","False","False","False","False","0","False","","False","False","False","False","False","False","False","True","True","0","True","_StencilRefDepth","255","False","","255","True","_StencilWriteMaskDepth","7","False","","3","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","False","True","1","False","","False","False","False","True","1","LightMode=DepthOnly","False","False","0","False","","0","0","Standard","0","False","0"]}
{"type":"AmplifyShaderEditor.TemplateMultiPassMasterNode, AmplifyShaderEditor","id":4,"pos":[0,0],"params":["Float","False","False","-1","2","AmplifyShaderEditor.MaterialInspector","0","25","New Amplify Shader","d7b9740d651f4f47a45c1ff0e4fac727","True","Meta","0","3","Meta","0","False","False","False","False","False","False","False","False","False","False","False","False","True","0","False","","False","True","0","False","","False","False","False","False","False","False","False","False","False","True","False","0","False","","255","False","","255","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","False","True","1","False","","True","3","False","","True","True","0","False","","0","False","","False","True","4","RenderPipeline=UniversalPipeline","RenderType=Opaque=RenderType","Queue=Geometry=Queue=0","UniversalMaterialType=Lit","True","3","True","14","all","0","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","True","2","False","","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","True","1","LightMode=Meta","False","False","0","False","","0","0","Standard","0","False","0"]}
{"type":"AmplifyShaderEditor.TemplateMultiPassMasterNode, AmplifyShaderEditor","id":6,"pos":[0,0],"params":["Float","False","False","-1","2","AmplifyShaderEditor.MaterialInspector","0","25","New Amplify Shader","d7b9740d651f4f47a45c1ff0e4fac727","True","GBuffer","0","4","GBuffer","0","False","False","False","False","False","False","False","False","False","False","False","False","True","0","False","","False","True","0","False","","False","False","False","False","False","False","False","False","False","True","False","0","False","","255","False","","255","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","False","True","1","False","","True","3","False","","True","True","0","False","","0","False","","False","True","4","RenderPipeline=UniversalPipeline","RenderType=Opaque=RenderType","Queue=Geometry=Queue=0","UniversalMaterialType=Lit","True","3","True","14","all","0","False","False","True","1","5","False","","10","False","","1","1","False","","10","False","","False","False","False","False","False","False","False","False","False","False","False","False","False","False","True","True","True","True","True","0","False","","False","False","False","False","False","False","False","True","False","0","False","","255","False","","255","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","False","True","1","False","","True","3","False","","True","True","0","False","","0","False","","False","True","1","LightMode=UniversalGBuffer","False","True","12","d3d11","gles","metal","vulkan","xboxone","xboxseries","playstation","ps4","ps5","switch","switch2","webgpu","0","False","","0","0","Standard","0","False","0"]}
{"type":"AmplifyShaderEditor.TemplateMultiPassMasterNode, AmplifyShaderEditor","id":1,"pos":[1897.124,-2275.099],"params":["Float","False","True","-1","2","AmplifyShaderEditor.MaterialInspector","0","25","Universal Render Pipeline/Water","d7b9740d651f4f47a45c1ff0e4fac727","True","Forward","0","0","Forward","21","False","False","False","False","False","False","False","False","False","False","False","False","True","0","False","","False","True","0","False","","False","False","False","False","False","False","False","False","False","True","False","0","False","","255","False","","255","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","False","True","2","False","","True","3","False","","True","True","0","False","","0","False","","False","True","4","RenderPipeline=UniversalPipeline","RenderType=Transparent=RenderType","Queue=Transparent=Queue=0","UniversalMaterialType=Lit","True","3","True","14","all","0","False","False","True","1","5","False","","10","False","","1","1","False","","10","False","","False","False","False","False","False","False","False","False","False","False","False","False","False","False","True","True","True","True","True","0","False","","False","False","False","False","False","False","False","True","False","0","False","","255","False","","255","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","False","True","1","False","","True","3","False","","True","True","0","False","","0","False","","False","True","1","LightMode=UniversalForwardOnly","False","False","0","False","","0","0","Standard","50","Category","0","0","  Instanced Terrain Normals","1","0","Lighting Model","0","0","Workflow","1","0","Surface","1","638812485755269428","  Keep Alpha","0","0","  Refraction Model","0","0","  Blend","0","0","Two Sided","1","0","Alpha Clipping","1","0","  Use Shadow Threshold","0","0","Fragment Normal Space","0","0","Forward Only","1","638812485901019111","Transmission","0","0","  Transmission Shadow","0.5,False,","0","Translucency","0","0","  Translucency Strength","1,False,","0","  Normal Distortion","0.5,False,","0","  Scattering","2,False,","0","  Direct","0.9,False,","0","  Ambient","0.1,False,","0","  Shadow","0.5,False,","0","Cast Shadows","0","638812594748085911","Receive Shadows","1","0","Specular Highlights","2","0","Environment Reflections","2","0","Receive SSAO","1","0","Motion Vectors","1","0","  Add Precomputed Velocity","0","0","  XR Motion Vectors","0","0","GPU Instancing","1","0","LOD CrossFade","1","0","Built-in Fog","1","0","_FinalColorxAlpha","0","0","Meta Pass","0","638812485795591478","Override Baked GI","0","0","Tessellation","0","0","  Phong","0","0","  Strength","0.5,False,","0","  Type","0","0","  Tess","16,False,","0","  Min","10,False,","0","  Max","25,False,","0","  Edge Length","16,False,","0","  Max Displacement","25,False,","0","Write Depth","0","0","  Early Z","0","0","Vertex Position","1","0","Debug Display","0","0","Clear Coat","0","0","0","9","Forward","True","ShadowCaster","False","DepthOnly","False","Meta","False","GBuffer","False","MotionVectors","True","XRMotionVectors","False","WaterSSRData","True","PathTracing","True","False","","True","0"]}
{"type":"AmplifyShaderEditor.TemplateMultiPassMasterNode, AmplifyShaderEditor","id":252,"pos":[1897.124,-1971.649],"params":["Float","False","False","-1","2","AmplifyShaderEditor.MaterialInspector","0","25","New Amplify Shader","d7b9740d651f4f47a45c1ff0e4fac727","True","WaterSSRData","0","7","WaterSSRData","0","False","False","False","False","False","False","False","False","False","False","False","False","True","0","False","","False","True","0","False","","False","False","False","False","False","False","False","False","False","True","False","0","False","","255","False","","255","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","False","True","1","False","","True","3","False","","True","True","0","False","","0","False","","False","True","4","RenderPipeline=UniversalPipeline","RenderType=Opaque=RenderType","Queue=Geometry=Queue=0","UniversalMaterialType=Lit","True","3","True","14","all","0","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","True","1","False","","True","3","False","","False","False","True","1","LightMode=WaterSSRData","False","True","12","d3d11","gles","metal","vulkan","xboxone","xboxseries","playstation","ps4","ps5","switch","switch2","webgpu","0","False","","0","0","Standard","0","False","0"]}
{"type":"AmplifyShaderEditor.TemplateMultiPassMasterNode, AmplifyShaderEditor","id":255,"pos":[1897.124,-2215.099],"params":["Float","False","False","-1","3","Illusion.Rendering.Editor.HybridLitShader","0","25","New Amplify Shader","d7b9740d651f4f47a45c1ff0e4fac727","True","MotionVectors","0","5","MotionVectors","0","False","False","False","False","False","False","False","False","False","False","False","False","True","0","False","","False","True","0","False","","False","False","False","False","False","False","False","False","False","True","False","0","False","","255","False","","255","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","False","True","1","False","","True","3","False","","True","True","0","False","","0","False","","False","True","4","RenderPipeline=UniversalPipeline","RenderType=Opaque=RenderType","Queue=Geometry=Queue=0","UniversalMaterialType=Lit","True","5","True","14","all","0","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","True","True","True","False","False","0","False","","False","False","False","False","False","False","False","False","False","False","False","False","False","True","1","LightMode=MotionVectors","False","False","0","False","","0","0","Standard","0","False","0"]}
{"type":"AmplifyShaderEditor.TemplateMultiPassMasterNode, AmplifyShaderEditor","id":256,"pos":[1897.124,-2215.099],"params":["Float","False","False","-1","3","Illusion.Rendering.Editor.HybridLitShader","0","25","New Amplify Shader","d7b9740d651f4f47a45c1ff0e4fac727","True","XRMotionVectors","0","6","XRMotionVectors","0","False","False","False","False","False","False","False","False","False","False","False","False","True","0","False","","False","True","0","False","","False","False","False","False","False","False","False","False","False","True","False","0","False","","255","False","","255","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","False","True","1","False","","True","3","False","","True","True","0","False","","0","False","","False","True","4","RenderPipeline=UniversalPipeline","RenderType=Opaque=RenderType","Queue=Geometry=Queue=0","UniversalMaterialType=Lit","True","5","True","14","all","0","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","True","True","True","True","True","0","False","","False","False","False","False","False","False","False","True","True","1","False","","255","False","","1","False","","7","False","","3","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","False","False","False","False","False","True","1","LightMode=XRMotionVectors","False","False","0","False","","0","0","Standard","0","False","0"]}
{"type":"AmplifyShaderEditor.TemplateMultiPassMasterNode, AmplifyShaderEditor","id":257,"pos":[1897.124,-2195.099],"params":["Float","False","False","-1","3","AmplifyShaderEditor.MaterialInspector","0","25","New Amplify Shader","d7b9740d651f4f47a45c1ff0e4fac727","True","PathTracing","0","8","PathTracing","0","False","False","False","False","False","False","False","False","False","False","False","False","True","0","False","","False","True","0","False","","False","False","False","False","False","False","False","False","False","True","False","0","False","","255","False","","255","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","0","False","","False","True","1","False","","True","3","False","","True","True","0","False","","0","False","","False","True","4","RenderPipeline=UniversalPipeline","RenderType=Opaque=RenderType","Queue=Geometry=Queue=0","UniversalMaterialType=Lit","True","5","True","14","all","0","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","False","True","2","LightMode=PathTracing","PathTracingAnyHit=True","False","False","0","False","","0","0","Standard","0","False","0"]}
{"type":"AmplifyShaderEditor.CommentaryNode, AmplifyShaderEditor","id":135,"pos":[-5305.415,-1206.95],"params":["Inherit","False","2753.549","961.8061","","28","131","126","130","129","105","128","127","110","107","111","108","100","99","101","247","103","102","112","115","114","123","118","125","124","113","116","117","119","Normal","1,1,1,1","0","0"]}
{"type":"AmplifyShaderEditor.CommentaryNode, AmplifyShaderEditor","id":8,"pos":[-2312.194,-1760.611],"params":["Inherit","False","1607.303","619.5879","","9","49","45","43","42","41","30","239","245","253","Raymarch","1,1,1,1","0","0"]}
{"type":"AmplifyShaderEditor.CommentaryNode, AmplifyShaderEditor","id":190,"pos":[-2191.755,1104.388],"params":["Inherit","False","907.062","499.4139","","5","249","250","187","243","188","Depth Difference","1,1,1,1","0","0"]}
{"type":"AmplifyShaderEditor.CommentaryNode, AmplifyShaderEditor","id":194,"pos":[-1148.406,1239.431],"params":["Inherit","False","1093.187","316","","4","193","191","192","195","EdgeFade","1,1,1,1","0","0"]}
{"type":"AmplifyShaderEditor.CommentaryNode, AmplifyShaderEditor","id":245,"pos":[-2219.12,-1433.216],"params":["Inherit","False","288","238","TransformWorldToViewNormal","1","244","","1,1,1,1","0","0"]}
{"type":"AmplifyShaderEditor.CommentaryNode, AmplifyShaderEditor","id":178,"pos":[-1243.145,1936.741],"params":["Inherit","False","1555.499","714.1051","","11","167","169","170","171","172","173","177","176","168","180","237","Edge Color","1,1,1,1","0","0"]}
{"type":"AmplifyShaderEditor.CommentaryNode, AmplifyShaderEditor","id":146,"pos":[-1924.714,430.5336],"params":["Inherit","False","1776.025","404.3099","","8","145","138","143","142","140","141","147","242","Water Depth","1,1,1,1","0","0"]}
{"type":"AmplifyShaderEditor.CommentaryNode, AmplifyShaderEditor","id":136,"pos":[-2465.163,-1088.894],"params":["Inherit","False","1068.543","398.4252","","6","12","14","23","32","13","240","Depth for refraction (less noisy far away)","1,1,1,1","0","0"]}
{"type":"AmplifyShaderEditor.CommentaryNode, AmplifyShaderEditor","id":9,"pos":[-1780.896,-148.2952],"params":["Inherit","False","797.998","261.425","Comment","2","26","21","Fersnel","1,1,1,1","0","0"]}
{"type":"AmplifyShaderEditor.CommentaryNode, AmplifyShaderEditor","id":10,"pos":[-2383.268,-664.0608],"params":["Inherit","False","1392.689","499.0071","","8","28","19","18","17","16","15","238","254","Refraction","1,1,1,1","0","0"]}
{"type":"AmplifyShaderEditor.CommentaryNode, AmplifyShaderEditor","id":11,"pos":[-2122.727,-2874.284],"params":["Inherit","False","1206.702","1055.547","","9","50","48","46","39","38","36","35","34","246","Prob Reflection","1,1,1,1","0","0"]}
{"wire":[100,0,101,0]}
{"wire":[100,1,99,0]}
{"wire":[103,0,102,4]}
{"wire":[103,1,247,0]}
{"wire":[105,0,100,0]}
{"wire":[116,0,113,0]}
{"wire":[116,1,115,0]}
{"wire":[113,0,112,0]}
{"wire":[114,0,116,0]}
{"wire":[114,1,103,0]}
{"wire":[108,0,100,0]}
{"wire":[107,0,105,0]}
{"wire":[117,0,116,0]}
{"wire":[117,1,114,0]}
{"wire":[127,2,113,0]}
{"wire":[127,3,110,0]}
{"wire":[127,4,107,0]}
{"wire":[128,2,113,0]}
{"wire":[128,3,111,0]}
{"wire":[128,4,108,0]}
{"wire":[124,1,128,0]}
{"wire":[118,1,117,0]}
{"wire":[123,1,127,0]}
{"wire":[119,0,123,0]}
{"wire":[119,1,124,0]}
{"wire":[119,2,118,1]}
{"wire":[125,0,119,0]}
{"wire":[130,1,125,0]}
{"wire":[130,2,129,0]}
{"wire":[131,0,130,0]}
{"wire":[250,0,249,0]}
{"wire":[187,0,250,3]}
{"wire":[188,0,243,0]}
{"wire":[188,1,187,0]}
{"wire":[191,0,188,0]}
{"wire":[191,2,192,0]}
{"wire":[193,0,191,0]}
{"wire":[195,0,193,0]}
{"wire":[15,0,16,0]}
{"wire":[15,1,19,0]}
{"wire":[16,0,125,0]}
{"wire":[17,0,28,0]}
{"wire":[18,0,14,0]}
{"wire":[18,1,17,0]}
{"wire":[36,0,38,0]}
{"wire":[39,0,36,0]}
{"wire":[39,1,126,0]}
{"wire":[40,0,50,7]}
{"wire":[40,1,43,0]}
{"wire":[40,2,30,0]}
{"wire":[43,0,48,0]}
{"wire":[43,1,253,0]}
{"wire":[43,2,49,8]}
{"wire":[45,0,41,0]}
{"wire":[30,0,49,9]}
{"wire":[134,0,133,0]}
{"wire":[133,0,126,0]}
{"wire":[12,0,32,0]}
{"wire":[14,0,13,0]}
{"wire":[14,1,15,0]}
{"wire":[32,0,240,0]}
{"wire":[32,1,23,1]}
{"wire":[32,2,23,2]}
{"wire":[13,0,12,0]}
{"wire":[141,0,140,0]}
{"wire":[142,0,138,0]}
{"wire":[143,0,142,0]}
{"wire":[143,1,145,1]}
{"wire":[143,2,145,2]}
{"wire":[138,0,242,0]}
{"wire":[138,1,141,0]}
{"wire":[147,0,143,0]}
{"wire":[153,0,152,0]}
{"wire":[154,0,151,0]}
{"wire":[150,0,153,0]}
{"wire":[150,1,154,0]}
{"wire":[150,2,147,0]}
{"wire":[155,0,163,0]}
{"wire":[155,1,150,0]}
{"wire":[156,0,155,0]}
{"wire":[156,1,150,0]}
{"wire":[156,2,157,0]}
{"wire":[27,0,159,0]}
{"wire":[27,1,40,0]}
{"wire":[27,2,26,0]}
{"wire":[148,0,27,0]}
{"wire":[158,0,156,0]}
{"wire":[158,1,160,0]}
{"wire":[159,0,158,0]}
{"wire":[160,0,161,0]}
{"wire":[160,1,177,0]}
{"wire":[162,0,238,0]}
{"wire":[161,0,162,0]}
{"wire":[163,0,165,0]}
{"wire":[165,0,238,0]}
{"wire":[167,0,237,0]}
{"wire":[167,1,169,0]}
{"wire":[169,0,168,0]}
{"wire":[170,0,167,0]}
{"wire":[171,0,170,0]}
{"wire":[179,0,18,0]}
{"wire":[180,0,179,0]}
{"wire":[172,0,176,0]}
{"wire":[172,1,173,0]}
{"wire":[172,2,171,0]}
{"wire":[177,0,172,0]}
{"wire":[238,0,18,0]}
{"wire":[239,0,49,7]}
{"wire":[21,0,134,0]}
{"wire":[26,0,21,0]}
{"wire":[244,0,126,0]}
{"wire":[237,0,180,0]}
{"wire":[242,0,18,0]}
{"wire":[42,0,45,0]}
{"wire":[42,1,244,0]}
{"wire":[50,1,39,0]}
{"wire":[50,2,35,0]}
{"wire":[50,5,34,0]}
{"wire":[126,0,131,0]}
{"wire":[48,0,46,0]}
{"wire":[48,1,126,0]}
{"wire":[48,2,246,0]}
{"wire":[254,0,18,0]}
{"wire":[49,1,45,0]}
{"wire":[49,2,42,0]}
{"wire":[253,0,49,7]}
{"wire":[1,0,52,0]}
{"wire":[1,1,132,0]}
{"wire":[1,3,98,0]}
{"wire":[1,4,196,0]}
{"wire":[1,5,197,0]}
{"wire":[1,2,149,0]}
{"wire":[1,6,196,0]}
{"wire":[1,7,53,0]}
ASEEND*/
//CHKSM=0A5691D61A314217B841255A9523CEA498BDA535
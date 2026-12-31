using System.Reflection;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine.Rendering.Universal.Internal;

namespace UnityEngine.Rendering.Universal
{
    public sealed partial class UniversalRenderer
    {
        internal ForwardLights IllusionForwardLights => m_ForwardLights;
        internal bool IllusionUsesClusterLightLoop => usesClusterLightLoop;
    }

    internal static class UniversalVolumetricFogAccess
    {
        private static FieldInfo s_CookieShaderDataField;
        private static FieldInfo s_CookieBufferField;

        internal static bool UsePersistentConstantBuffer => RenderingUtils.usePersistentConstantBuffer;
        internal static bool UseStructuredBuffer => RenderingUtils.useStructuredBuffer;

        internal static Matrix4x4 GetUnjitteredGPUViewProjectionMatrix(UniversalCameraData cameraData, int viewIndex = 0)
        {
            return GL.GetGPUProjectionMatrix(cameraData.GetProjectionMatrixNoJitter(viewIndex), true) *
                   cameraData.GetViewMatrix(viewIndex);
        }

        internal static void GetForwardPlusParams(
            ForwardLights forwardLights,
            UniversalCameraData cameraData,
            out Vector4 fpParams0,
            out Vector4 fpParams1,
            out Vector4 fpParams2)
        {
            var pixelSize = cameraData.pixelRect.size;
            var tileRes = forwardLights.IllusionTileResolution;
            float invTileWidth = forwardLights.IllusionActualTileWidth > 0 ? 1f / forwardLights.IllusionActualTileWidth : 0f;

            fpParams0 = new Vector4(
                forwardLights.IllusionZBinScale,
                forwardLights.IllusionZBinOffset,
                forwardLights.IllusionLightCount,
                forwardLights.IllusionDirectionalLightCount);
            fpParams1 = new Vector4(
                pixelSize.x * invTileWidth,
                pixelSize.y * invTileWidth,
                tileRes.x,
                forwardLights.IllusionWordsPerTile);
            fpParams2 = new Vector4(
                forwardLights.IllusionBinCount,
                tileRes.x * tileRes.y,
                tileRes.y,
                0f);
        }

        internal static bool IsLightCookieKeywordEnabled(LightCookieManager cookieManager)
        {
            return cookieManager != null && cookieManager.IsKeywordLightCookieEnabled;
        }

        internal static RTHandle GetAdditionalLightsCookieAtlasTexture(LightCookieManager cookieManager)
        {
            return cookieManager?.AdditionalLightsCookieAtlasTexture;
        }

        internal static bool TryGetMainLightCookieData(
            LightCookieManager cookieManager,
            ref VisibleLight visibleMainLight,
            out Texture cookie,
            out Matrix4x4 worldToLight,
            out float cookieFormat)
        {
            if (cookieManager == null)
            {
                cookie = null;
                worldToLight = Matrix4x4.identity;
                cookieFormat = 0f;
                return false;
            }

            return cookieManager.GetMainLightCookieData(ref visibleMainLight, out cookie, out worldToLight, out cookieFormat);
        }

        internal static bool TryGetAdditionalLightsCookieConstantBuffer(
            LightCookieManager cookieManager,
            out GraphicsBuffer buffer,
            out int sizeBytes)
        {
            buffer = null;
            sizeBytes = 0;

            if (cookieManager == null)
                return false;

            // LightCookieManager is not partial, so read its persistent cookie CB via reflection.
            s_CookieShaderDataField ??= typeof(LightCookieManager).GetField(
                "m_AdditionalLightsCookieShaderData",
                BindingFlags.Instance | BindingFlags.NonPublic);
            object shaderData = s_CookieShaderDataField?.GetValue(cookieManager);
            if (shaderData == null)
                return false;

            s_CookieBufferField ??= shaderData.GetType().GetField(
                "m_LightCookieBuffer",
                BindingFlags.Instance | BindingFlags.NonPublic);
            buffer = s_CookieBufferField?.GetValue(shaderData) as GraphicsBuffer;
            if (buffer == null || !buffer.IsValid())
            {
                buffer = null;
                return false;
            }

            sizeBytes = buffer.count * buffer.stride;
            return sizeBytes > 0;
        }
    }
}

namespace UnityEngine.Rendering.Universal.Internal
{
    public partial class ForwardLights
    {
        internal LightCookieManager IllusionLightCookieManager => m_LightCookieManager;
        internal GraphicsBuffer IllusionZBinsBuffer => m_ZBinsBuffer;
        internal GraphicsBuffer IllusionTileMasksBuffer => m_TileMasksBuffer;
        internal GraphicsBuffer IllusionAdditionalLightsConstantBuffer => m_AdditionalLightsBuffer;
        internal int IllusionAdditionalLightsConstantBufferSizeBytes =>
            m_AdditionalLightsData.IsCreated ? m_AdditionalLightsData.Length * UnsafeUtility.SizeOf<Vector4>() : 0;

        internal float IllusionZBinScale => m_ZBinScale;
        internal float IllusionZBinOffset => m_ZBinOffset;
        internal int IllusionLightCount => m_LightCount;
        internal int IllusionDirectionalLightCount => m_DirectionalLightCount;
        internal int IllusionActualTileWidth => m_ActualTileWidth;
        internal int2 IllusionTileResolution => m_TileResolution;
        internal int IllusionWordsPerTile => m_WordsPerTile;
        internal int IllusionBinCount => m_BinCount;
    }
}

using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Illusion.Rendering.AreaLights
{
    // Reference: UnityEngine.Rendering.HighDefinition.LightCookieManager (rectangle area light slice)
    internal sealed class AreaLightCookieManager
    {
        internal static readonly int s_texSource = Shader.PropertyToID("_SourceTexture");
        internal static readonly int s_sourceMipLevel = Shader.PropertyToID("_SourceMipLevel");
        internal static readonly int s_sourceSize = Shader.PropertyToID("_SourceSize");
        internal static readonly int s_uvLimits = Shader.PropertyToID("_UVLimits");

        internal const int k_MinCookieSize = 2;

        static readonly ProfilingSampler s_AreaLightCookieConvolutionSampler = new("Area Light Cookie Convolution");

        readonly Material m_MaterialFilterAreaLights;
        MaterialPropertyBlock m_MPBFilterAreaLights = new MaterialPropertyBlock();

        RenderTexture m_TempRenderTexture0 = null;
        RenderTexture m_TempRenderTexture1 = null;

        PowerOfTwoTextureAtlas m_CookieAtlas;

        // During the light loop, when reserving space for the cookies (first part of the light loop) the atlas
        // can run out of space, in this case, we set to true this flag which will trigger a re-layouting of the
        // atlas (sort entries by size and insert them again).
        bool m_2DCookieAtlasNeedsLayouting = false;
        bool m_NoMoreSpace = false;
        readonly int cookieAtlasLastValidMip;
        readonly GraphicsFormat cookieFormat;

        public AreaLightCookieManager(Shader filterAreaLightCookiesPS, int cookieAtlasSize, GraphicsFormat cookieFormat, int cookieAtlasLastValidMip)
        {
            // Also make sure to create the engine material that is used for the filtering
            m_MaterialFilterAreaLights = CoreUtils.CreateEngineMaterial(filterAreaLightCookiesPS);

            this.cookieFormat = cookieFormat;
            this.cookieAtlasLastValidMip = cookieAtlasLastValidMip;

            var previousActive = RenderTexture.active;
            m_CookieAtlas = new PowerOfTwoTextureAtlas(cookieAtlasSize, cookieAtlasLastValidMip, cookieFormat, name: "Area Light Cookie Atlas", useMipMap: true);
            RenderTexture.active = previousActive;
        }

        public void NewFrame()
        {
            m_CookieAtlas.ResetRequestedTexture();
            m_2DCookieAtlasNeedsLayouting = false;
            m_NoMoreSpace = false;
        }

        public void Release()
        {
            CoreUtils.Destroy(m_MaterialFilterAreaLights);

            if (m_TempRenderTexture0 != null)
            {
                m_TempRenderTexture0.Release();
                m_TempRenderTexture0 = null;
            }
            if (m_TempRenderTexture1 != null)
            {
                m_TempRenderTexture1.Release();
                m_TempRenderTexture1 = null;
            }

            if (m_CookieAtlas != null)
            {
                m_CookieAtlas.Release();
                m_CookieAtlas = null;
            }
        }

        void ReserveTempTextureIfNeeded(CommandBuffer cmd, int mipMapCount)
        {
            if (m_TempRenderTexture0 == null)
            {
                // TODO: we don't need to allocate two temp RT, we can use the atlas as temp render texture
                // it will avoid additional copy of the whole mip chain into the atlas.
                int sourceWidth = m_CookieAtlas.AtlasTexture.rt.width;
                int sourceHeight = m_CookieAtlas.AtlasTexture.rt.height;

                string cacheName = m_CookieAtlas.AtlasTexture.name;
                m_TempRenderTexture0 = new RenderTexture(sourceWidth, sourceHeight, 1, cookieFormat)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    useMipMap = true,
                    autoGenerateMips = false,
                    name = cacheName + "TempAreaLightRT0"
                };

                // Clear the textures to avoid filtering with NaNs on consoles.
                for (int mipIdx = 0; mipIdx < mipMapCount; ++mipIdx)
                {
                    cmd.SetRenderTarget(m_TempRenderTexture0, mipIdx);
                    cmd.ClearRenderTarget(false, true, Color.clear);
                }

                // We start by a horizontal gaussian into mip 1 that reduces the width by a factor 2 but keeps the same height
                m_TempRenderTexture1 = new RenderTexture(sourceWidth >> 1, sourceHeight, 1, cookieFormat)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                    useMipMap = true,
                    autoGenerateMips = false,
                    name = cacheName + "TempAreaLightRT1"
                };

                // Clear the textures to avoid filtering with NaNs on consoles.
                for (int mipIdx = 0; mipIdx < mipMapCount - 1; ++mipIdx)
                {
                    cmd.SetRenderTarget(m_TempRenderTexture1, mipIdx);
                    cmd.ClearRenderTarget(false, true, Color.clear);
                }
            }
        }

        Texture FilterAreaLightTexture(CommandBuffer cmd, Texture source, int finalWidth, int finalHeight)
        {
            if (m_MaterialFilterAreaLights == null)
            {
                IllusionLog.ErrorOnce("AreaLights.FilterShader", "Area Lights: The cookie filter shader is invalid, so area light cookies are not filtered.");
                return null;
            }

            int sourceWidth = m_CookieAtlas.AtlasTexture.rt.width;
            int sourceHeight = m_CookieAtlas.AtlasTexture.rt.height;
            int viewportWidth = finalWidth;// source.width;
            int viewportHeight = finalHeight;// source.height;
            int mipMapCount = CoreUtils.GetMipCount(Mathf.Max(source.width, source.height));

            ReserveTempTextureIfNeeded(cmd, mipMapCount);

            using (new ProfilingScope(cmd, s_AreaLightCookieConvolutionSampler))
            {
                int targetWidth = sourceWidth;
                int targetHeight = sourceHeight;

                {
                    // Start by copying the source texture to the array slice's mip 0
                    m_MPBFilterAreaLights.SetInt(s_sourceMipLevel, 0);
                    m_MPBFilterAreaLights.SetTexture(s_texSource, source);


                    // Since we blit the cookie texture into a common texture, to avoid leaking we blit with an extra border
                    int border = 1;
                    cmd.SetRenderTarget(m_TempRenderTexture0, 0);
                    cmd.SetViewport(new Rect(0, 0, viewportWidth + border, viewportHeight + border));

                    m_MPBFilterAreaLights.SetVector(s_sourceSize, new Vector4(viewportWidth, viewportHeight, (float)(viewportWidth + border) / viewportWidth, (float)(viewportHeight + border) / viewportHeight));
                    cmd.DrawProcedural(Matrix4x4.identity, m_MaterialFilterAreaLights, 0, MeshTopology.Triangles, 3, 1, m_MPBFilterAreaLights);
                }

                // Then operate on all the remaining mip levels
                Vector4 sourceSize = Vector4.zero;
                for (int mipIndex = 1; mipIndex < mipMapCount; mipIndex++)
                {
                    {   // Perform horizontal blur
                        sourceSize.Set(viewportWidth / (float)sourceWidth * 1.0f, viewportHeight / (float)sourceHeight, 1.0f / sourceWidth, 1.0f / sourceHeight);
                        Vector4 uvLimits = new Vector4(0, 0, viewportWidth / (float)sourceWidth, viewportHeight / (float)sourceHeight);

                        viewportWidth = Mathf.Max(1, viewportWidth >> 1);
                        targetWidth = Mathf.Max(1, targetWidth >> 1);

                        m_MPBFilterAreaLights.SetTexture(s_texSource, m_TempRenderTexture0);
                        m_MPBFilterAreaLights.SetInt(s_sourceMipLevel, mipIndex - 1);
                        m_MPBFilterAreaLights.SetVector(s_sourceSize, sourceSize);
                        m_MPBFilterAreaLights.SetVector(s_uvLimits, uvLimits);

                        cmd.SetRenderTarget(m_TempRenderTexture1, mipIndex - 1);    // Temp texture is already 1 mip lower than source
                        cmd.SetViewport(new Rect(0, 0, viewportWidth, viewportHeight));
                        cmd.DrawProcedural(Matrix4x4.identity, m_MaterialFilterAreaLights, 1, MeshTopology.Triangles, 3, 1, m_MPBFilterAreaLights);
                    }

                    sourceWidth = targetWidth;

                    {   // Perform vertical blur
                        sourceSize.Set(viewportWidth / (float)sourceWidth, viewportHeight / (float)sourceHeight * 1.0f, 1.0f / sourceWidth, 1.0f / sourceHeight);
                        Vector4 uvLimits = new Vector4(0, 0, viewportWidth / (float)sourceWidth, viewportHeight / (float)sourceHeight);

                        viewportHeight = Mathf.Max(1, viewportHeight >> 1);
                        targetHeight = Mathf.Max(1, targetHeight >> 1);

                        m_MPBFilterAreaLights.SetTexture(s_texSource, m_TempRenderTexture1);
                        m_MPBFilterAreaLights.SetInt(s_sourceMipLevel, mipIndex - 1);
                        m_MPBFilterAreaLights.SetVector(s_sourceSize, sourceSize);
                        m_MPBFilterAreaLights.SetVector(s_uvLimits, uvLimits);

                        cmd.SetRenderTarget(m_TempRenderTexture0, mipIndex);
                        cmd.SetViewport(new Rect(0, 0, viewportWidth, viewportHeight));
                        cmd.DrawProcedural(Matrix4x4.identity, m_MaterialFilterAreaLights, 2, MeshTopology.Triangles, 3, 1, m_MPBFilterAreaLights);
                    }

                    sourceHeight = targetHeight;
                }
            }

            return m_TempRenderTexture0;
        }

        public void LayoutIfNeeded()
        {
            if (!m_2DCookieAtlasNeedsLayouting)
                return;

            if (!m_CookieAtlas.RelayoutEntries())
            {
                IllusionLog.Error($"Area Lights: No more space in the 2D Cookie Texture Atlas. To solve this issue, increase the resolution of the area light cookie atlas in the Illusion Renderer Feature.");
                m_NoMoreSpace = true;
            }
        }

        public Vector4 FetchAreaCookie(CommandBuffer cmd, Texture cookie)
        {
            if (cookie.width < k_MinCookieSize || cookie.height < k_MinCookieSize)
                return Vector4.zero;

            if (!m_CookieAtlas.IsCached(out var scaleBias, cookie) && !m_NoMoreSpace)
                IllusionLog.ErrorOnce($"AreaLights.Cookie.{cookie.GetEntityId()}", $"Area Lights: Cookie texture {cookie} can't be fetched without having reserved. You can try to increase the area light cookie atlas resolution in the Illusion Renderer Feature.");

#if UNITY_6000_4_OR_NEWER
            var currentID = m_CookieAtlas.GetTextureIdentifier(cookie);
#else
            int currentID = m_CookieAtlas.GetTextureID(cookie);
#endif
            //RTHandle existingTexture;
            if (m_CookieAtlas.NeedsUpdate(cookie, true))
            {
                // Generate the mips
                Texture filteredAreaLight = FilterAreaLightTexture(cmd, cookie, cookie.width, cookie.height);
                Vector4 sourceScaleOffset = new Vector4((cookie.width - 0.5f) / (float)atlasTexture.rt.width, (cookie.height - 0.5f) / (float)atlasTexture.rt.height, 0, 0);
                m_CookieAtlas.BlitTexture(cmd, scaleBias, filteredAreaLight, sourceScaleOffset, blitMips: true, currentID);
            }

            return scaleBias;
        }

        public void ReserveSpace(Texture cookie)
        {
            if (cookie == null)
                return;

            if (cookie.width < k_MinCookieSize || cookie.height < k_MinCookieSize)
                return;

            if (!m_CookieAtlas.ReserveSpace(cookie))
                m_2DCookieAtlasNeedsLayouting = true;
        }

        public RTHandle atlasTexture => m_CookieAtlas.AtlasTexture;

        public Vector4 GetAtlasTransform(Texture cookie)
        {
            if (!m_CookieAtlas.IsCached(out var scaleOffset, cookie))
                return Vector4.zero;
            float rcpPadding = GetCookieAtlasDatas().y;
            float scaleX = scaleOffset.x / (scaleOffset.x + rcpPadding);
            float scaleY = scaleOffset.y / (scaleOffset.y + rcpPadding);
            return new Vector4(scaleX * scaleOffset.x, scaleY * scaleOffset.y,
                0.5f * (1.0f - scaleX) * scaleOffset.x + scaleOffset.z, 0.5f * (1.0f - scaleY) * scaleOffset.y + scaleOffset.w);
        }

        public Vector4 GetCookieAtlasSize()
        {
            return new Vector4(
                m_CookieAtlas.AtlasTexture.rt.width,
                m_CookieAtlas.AtlasTexture.rt.height,
                1.0f / m_CookieAtlas.AtlasTexture.rt.width,
                1.0f / m_CookieAtlas.AtlasTexture.rt.height
            );
        }

        public Vector4 GetCookieAtlasDatas()
        {
            float padding = Mathf.Pow(2.0f, m_CookieAtlas.mipPadding) * 2.0f;
            return new Vector4(
                m_CookieAtlas.AtlasTexture.rt.width,
                padding / (float)m_CookieAtlas.AtlasTexture.rt.width,
                cookieAtlasLastValidMip,
                0
            );
        }
    }
}

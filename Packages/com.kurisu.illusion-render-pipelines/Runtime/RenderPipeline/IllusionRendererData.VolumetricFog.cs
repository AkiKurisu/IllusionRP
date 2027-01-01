using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Illusion.Rendering
{
    internal sealed class VolumetricFogHistoryState : IDisposable
    {
        private readonly RTHandle[] _buffers = new RTHandle[2];
        private int _currentIndex;
        private int _backingWidth;
        private int _backingHeight;
        private int _backingSliceCount;
        private int _activeWidth;
        private int _activeHeight;
        private int _validFrames;
        private int _frameIndex;
        private bool _activeThisFrame;
        private bool _activeLastFrame;

        public Matrix4x4 PreviousViewProjMatrix { get; private set; } = Matrix4x4.identity;
        public Vector3 PreviousCameraPositionWS { get; private set; }
        public Vector4 PreviousDepthEncodingParams { get; private set; }
        public Vector4 PreviousDepthDecodingParams { get; private set; }
        public Vector4 PreviousViewportSize { get; private set; } = Vector4.one;
        public Vector4 PreviousViewportScale { get; private set; } = new(1f, 1f, 1f, 0f);
        public Vector4 PreviousViewportLimit { get; private set; } = new(1f, 1f, 1f, 0f);

        public int FrameIndex => _frameIndex;
        public bool IsHistoryValid => _validFrames > 0 && _buffers[0]?.rt != null && _buffers[1]?.rt != null;

        public RTHandle CurrentTexture => _buffers[_currentIndex];
        public RTHandle PreviousTexture => _buffers[_currentIndex ^ 1];

        public void BeginFrame()
        {
            _activeLastFrame = _activeThisFrame;
            _activeThisFrame = false;
            if (!_activeLastFrame)
                _validFrames = 0;
        }

        public bool PrepareFrame(string cameraName, int width, int height, int sliceCount, bool forceReset)
        {
            if (width <= 0 || height <= 0 || sliceCount <= 0)
            {
                _validFrames = 0;
                return false;
            }

            _activeThisFrame = true;
            _frameIndex++;
            _activeWidth = width;
            _activeHeight = height;

            bool needsAlloc = _buffers[0]?.rt == null || _buffers[1]?.rt == null
                              || width > _backingWidth || height > _backingHeight
                              || sliceCount != _backingSliceCount
                              || width * 2 < _backingWidth || height * 2 < _backingHeight;
            if (needsAlloc)
            {
                ReleaseBuffers();
                string prefix = string.IsNullOrEmpty(cameraName) ? "Camera" : cameraName;
                _buffers[0] = AllocateVolume($"{prefix}_VolumetricFogHistory0", width, height, sliceCount);
                _buffers[1] = AllocateVolume($"{prefix}_VolumetricFogHistory1", width, height, sliceCount);
                _backingWidth = width;
                _backingHeight = height;
                _backingSliceCount = sliceCount;
                _activeWidth = width;
                _activeHeight = height;
                _currentIndex = 0;
                _validFrames = 0;
                return _buffers[0] != null && _buffers[1] != null;
            }

            if (forceReset || !_activeLastFrame)
                _validFrames = 0;

            _currentIndex ^= 1;
            return true;
        }

        public void CommitFrame(
            Matrix4x4 unjitteredViewProj,
            Vector3 cameraPositionWS,
            Vector4 depthEncodingParams,
            Vector4 depthDecodingParams)
        {
            PreviousViewProjMatrix = unjitteredViewProj;
            PreviousCameraPositionWS = cameraPositionWS;
            PreviousDepthEncodingParams = depthEncodingParams;
            PreviousDepthDecodingParams = depthDecodingParams;

            int activeW = Mathf.Max(1, _activeWidth);
            int activeH = Mathf.Max(1, _activeHeight);
            int backingW = Mathf.Max(1, _backingWidth);
            int backingH = Mathf.Max(1, _backingHeight);
            int slices = Mathf.Max(1, _backingSliceCount);

            PreviousViewportSize = new Vector4(activeW, activeH, 1f / activeW, 1f / activeH);
            PreviousViewportScale = new Vector4((float)activeW / backingW, (float)activeH / backingH, 1f, 0f);
            PreviousViewportLimit = new Vector4(
                (activeW - 0.5f) / backingW,
                (activeH - 0.5f) / backingH,
                (slices - 0.5f) / slices,
                0f);
            _validFrames = Mathf.Min(_validFrames + 1, 2);
        }

        public void ReleaseBuffers()
        {
            for (int i = 0; i < _buffers.Length; i++)
            {
                if (_buffers[i] != null)
                {
                    RTHandles.Release(_buffers[i]);
                    _buffers[i] = null;
                }
            }

            _backingWidth = 0;
            _backingHeight = 0;
            _backingSliceCount = 0;
            _activeWidth = 0;
            _activeHeight = 0;
            _validFrames = 0;
            _currentIndex = 0;
        }

        public void Dispose()
        {
            ReleaseBuffers();
            _activeThisFrame = false;
            _activeLastFrame = false;
        }

        private static RTHandle AllocateVolume(string name, int width, int height, int sliceCount)
        {
            return RTHandles.Alloc(
                width,
                height,
                slices: sliceCount,
                dimension: TextureDimension.Tex3D,
                colorFormat: GraphicsFormat.R16G16B16A16_SFloat,
                filterMode: FilterMode.Bilinear,
                wrapMode: TextureWrapMode.Clamp,
                enableRandomWrite: true,
                useDynamicScale: false,
                name: name);
        }
    }

    public partial class IllusionRendererData
    {
        internal VolumetricFogHistoryState CurrentVolumetricFogHistory => _currentCameraState?.VolumetricFogHistory;
    }
}

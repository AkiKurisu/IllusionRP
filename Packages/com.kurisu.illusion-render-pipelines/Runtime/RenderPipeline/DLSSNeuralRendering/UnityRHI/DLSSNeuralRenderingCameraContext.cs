using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using global::UnityRhi;

namespace Illusion.Rendering.UnityRHI
{
    /// <summary>Persistent Unity/UnityRHI resources and NGX history for one camera.</summary>
    internal sealed class DLSSNeuralRenderingCameraContext : IDisposable
    {
        internal readonly struct DispatchParameters
        {
            internal readonly bool Reset;
            internal readonly float MotionScaleX;
            internal readonly float MotionScaleY;
            internal readonly DLSSNeuralRenderingPreset Preset;
            internal readonly DLSSNeuralRenderingStyle Style;
            internal readonly float Intensity;
            internal readonly float LocalToneStrength;
            internal readonly float LocalStructureStrength;
            internal readonly float SkinStructureStrength;
            internal readonly bool UseAutoMask;
            internal readonly bool UiCorrection;

            internal DispatchParameters(bool reset, int width, int height, in DLSSNeuralRenderingSettings settings)
            {
                Reset = reset;
                // URP stores previous-to-current motion in UV/NDC units. NGX consumes
                // current-to-previous motion; convert it to full-resolution pixels.
                MotionScaleX = -width * settings.MotionVectorScale.x;
                MotionScaleY = -height * settings.MotionVectorScale.y;
                Preset = settings.Preset;
                Style = settings.Style;
                Intensity = settings.Intensity;
                LocalToneStrength = settings.LocalToneStrength;
                LocalStructureStrength = settings.LocalStructureStrength;
                SkinStructureStrength = settings.SkinStructureStrength;
                UseAutoMask = settings.UseAutoMask;
                UiCorrection = settings.UiCorrection;
            }
        }

        internal int Width { get; }
        internal int Height { get; }
        internal RenderTexture ColorRt { get; private set; }
        internal RenderTexture MotionRt { get; private set; }
        internal RenderTexture DepthRt { get; private set; }
        internal RenderTexture OutputRt { get; private set; }
        internal RTHandle ColorHandle { get; private set; }
        internal RTHandle MotionHandle { get; private set; }
        internal RTHandle DepthHandle { get; private set; }
        internal RTHandle OutputHandle { get; private set; }

        private readonly DlssNrDispatchDesc _dispatch;
        private DlssNrContext _neuralRenderingContext;
        private CommandList _commandList;
        private int _lastFrame = int.MinValue;
        private int _lastSettingsHash;
        private Vector3 _lastPosition;
        private Quaternion _lastRotation;
        private Matrix4x4 _lastProjection;
        private bool _hasHistory;
        private bool _disposed;

        internal DLSSNeuralRenderingCameraContext(int width, int height, string cameraName)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            Width = width;
            Height = height;
            _dispatch = new DlssNrDispatchDesc
            {
                InputWidth = width,
                InputHeight = height,
                OutputWidth = width,
                OutputHeight = height,
                DepthInverted = SystemInfo.usesReversedZBuffer,
            };

            try
            {
                ColorRt = CreateRenderTexture($"DLSS Neural Rendering {cameraName} Color", width, height,
                    GraphicsFormat.R16G16B16A16_SFloat);
                MotionRt = CreateRenderTexture($"DLSS Neural Rendering {cameraName} Motion", width, height,
                    GraphicsFormat.R16G16_SFloat);
                DepthRt = CreateRenderTexture($"DLSS Neural Rendering {cameraName} Depth", width, height,
                    GraphicsFormat.R32_SFloat);
                OutputRt = CreateRenderTexture($"DLSS Neural Rendering {cameraName} Output", width, height,
                    GraphicsFormat.R16G16B16A16_SFloat);

                ColorHandle = RTHandles.Alloc(ColorRt);
                MotionHandle = RTHandles.Alloc(MotionRt);
                DepthHandle = RTHandles.Alloc(DepthRt);
                OutputHandle = RTHandles.Alloc(OutputRt);

                // D3D12 cannot resolve custom blit destinations in Unity's simulated single-threaded mode.
                if (SystemInfo.renderingThreadingMode == RenderingThreadingMode.SingleThreaded)
                {
                    _dispatch.Color = Wrap(ColorRt, Format.RGBA16_FLOAT, ResourceStates.ShaderResource);
                    _dispatch.Output = Wrap(OutputRt, Format.RGBA16_FLOAT, ResourceStates.UnorderedAccess);
                    _dispatch.MotionVectors = Wrap(MotionRt, Format.RG16_FLOAT, ResourceStates.ShaderResource);
                    _dispatch.Depth = Wrap(DepthRt, Format.R32_FLOAT, ResourceStates.ShaderResource);
                }
                NeedsRenderTargetBinding = _dispatch.Color == null;

                _neuralRenderingContext = new DlssNrContext();
                _commandList = new CommandList(8);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal DispatchParameters BeginFrame(Camera camera, int frameIndex, in DLSSNeuralRenderingSettings settings)
        {
            bool reset = !_hasHistory || frameIndex != _lastFrame + 1 ||
                SettingsHash(settings) != _lastSettingsHash;
            if (_hasHistory)
            {
                if (Vector3.Distance(_lastPosition, camera.transform.position) > settings.CameraCutDistance ||
                    Quaternion.Angle(_lastRotation, camera.transform.rotation) > settings.CameraCutAngle ||
                    ProjectionChanged(_lastProjection, camera.nonJitteredProjectionMatrix))
                    reset = true;
            }

            _lastFrame = frameIndex;
            _lastSettingsHash = SettingsHash(settings);
            _lastPosition = camera.transform.position;
            _lastRotation = camera.transform.rotation;
            _lastProjection = camera.nonJitteredProjectionMatrix;
            _hasHistory = true;
            return new DispatchParameters(reset, Width, Height, settings);
        }

        internal void ResetHistory() => _hasHistory = false;

        internal bool NeedsRenderTargetBinding { get; private set; }

        internal void BindRenderTargets(CommandBuffer commandBuffer, RenderTargetIdentifier color,
            RenderTargetIdentifier output, RenderTargetIdentifier motion, RenderTargetIdentifier depth)
        {
            _neuralRenderingContext.BindRenderTargets(commandBuffer, color, output, motion, depth);
            NeedsRenderTargetBinding = false;
        }

        internal void Record(CommandBuffer commandBuffer, in DispatchParameters parameters)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DLSSNeuralRenderingCameraContext));
            Device.Instance.RunGarbageCollection();
            _commandList.Open();
            try
            {
                _commandList.BeginMarker("URP.DLSSNeuralRendering");
                _dispatch.MotionVectorScaleX = parameters.MotionScaleX;
                _dispatch.MotionVectorScaleY = parameters.MotionScaleY;
                _dispatch.Intensity = parameters.Intensity;
                _dispatch.LocalToneStrength = parameters.LocalToneStrength;
                _dispatch.LocalStructureStrength = parameters.LocalStructureStrength;
                _dispatch.SkinStructureStrength = parameters.SkinStructureStrength;
                _dispatch.Reset = parameters.Reset;
                _dispatch.UseAutoMask = parameters.UseAutoMask;
                _dispatch.UiCorrection = parameters.UiCorrection;
                _dispatch.Preset = (global::UnityRhi.DlssNrPreset)parameters.Preset;
                _dispatch.Style = (global::UnityRhi.DlssNrStyle)parameters.Style;
                if (_dispatch.Color != null)
                    _neuralRenderingContext.Record(_commandList, _dispatch);
                else
                    _neuralRenderingContext.RecordWithBoundRenderTargets(_commandList, _dispatch);
                _commandList.EndMarker();
                _commandList.Close();
                _commandList.SubmitAndForget(commandBuffer);
            }
            catch
            {
                // An exception while recording leaves a command list open. Replace
                // it so a transient managed failure cannot poison later frames.
                _commandList.Dispose();
                _commandList = new CommandList(8);
                throw;
            }
        }

        // The caller must wait for GPU completion before releasing the camera context.
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _commandList?.Dispose();
            _commandList = null;
            _neuralRenderingContext?.Dispose();
            _neuralRenderingContext = null;
            _dispatch.Depth?.Dispose();
            _dispatch.MotionVectors?.Dispose();
            _dispatch.Output?.Dispose();
            _dispatch.Color?.Dispose();
            Device.Instance.RunGarbageCollection();
            OutputHandle?.Release(); OutputHandle = null;
            DepthHandle?.Release(); DepthHandle = null;
            MotionHandle?.Release(); MotionHandle = null;
            ColorHandle?.Release(); ColorHandle = null;
            Destroy(OutputRt); OutputRt = null;
            Destroy(DepthRt); DepthRt = null;
            Destroy(MotionRt); MotionRt = null;
            Destroy(ColorRt); ColorRt = null;
        }

        private static RenderTexture CreateRenderTexture(string name, int width, int height,
            GraphicsFormat format)
        {
            var rt = new RenderTexture(new RenderTextureDescriptor(width, height)
            {
                graphicsFormat = format,
                depthStencilFormat = GraphicsFormat.None,
                msaaSamples = 1,
                volumeDepth = 1,
                dimension = UnityEngine.Rendering.TextureDimension.Tex2D,
                enableRandomWrite = true,
                sRGB = false,
                useMipMap = false,
            })
            {
                name = name,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            if (!rt.Create())
                throw new InvalidOperationException($"Could not create '{name}'.");
            return rt;
        }

        private static global::UnityRhi.Texture Wrap(RenderTexture texture, Format format, ResourceStates state)
        {
            return Device.Instance.CreateTextureFromNativeResource(texture.GetNativeTexturePtr(), new TextureDesc
            {
                Width = (uint)texture.width,
                Height = (uint)texture.height,
                Format = format,
                IsRenderTarget = true,
                IsUAV = true,
                InitialState = state,
                KeepInitialState = true,
                DebugName = texture.name,
            });
        }

        private static bool ProjectionChanged(in Matrix4x4 a, in Matrix4x4 b)
        {
            for (int i = 0; i < 16; ++i)
                if (Mathf.Abs(a[i] - b[i]) > 1e-4f)
                    return true;
            return false;
        }

        private static int SettingsHash(in DLSSNeuralRenderingSettings settings)
        {
            unchecked
            {
                int hash = (int)settings.Preset;
                hash = hash * 397 ^ (int)settings.Style;
                hash = hash * 397 ^ settings.MotionVectorScale.x.GetHashCode();
                hash = hash * 397 ^ settings.MotionVectorScale.y.GetHashCode();
                hash = hash * 397 ^ (settings.UseAutoMask ? 1 : 0);
                hash = hash * 397 ^ (settings.UiCorrection ? 1 : 0);
                return hash;
            }
        }

        private static void Destroy(RenderTexture texture)
        {
            if (texture == null) return;
            texture.Release();
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(texture);
            else
                UnityEngine.Object.DestroyImmediate(texture);
        }
    }
}

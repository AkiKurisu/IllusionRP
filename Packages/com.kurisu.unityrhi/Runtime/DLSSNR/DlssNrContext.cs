using System;
using System.Runtime.InteropServices;
using UnityEngine.Rendering;

namespace UnityRhi
{
    public enum DlssNrPreset : byte
    {
        Default = 0,
        Preset1 = 1,
        Preset2 = 2,
        Preset3 = 3,
    }

    public enum DlssNrStyle : byte
    {
        Default = 0,
        Natural = 1,
        Cinematic = 2,
    }

    /// <summary>Inputs recovered from the experimental DLSSNR feature-18 contract.</summary>
    public sealed class DlssNrDispatchDesc
    {
        public Texture Color;
        public Texture Output;
        public Texture MotionVectors;
        public Texture Depth;
        public int InputWidth;
        public int InputHeight;
        public int OutputWidth;
        public int OutputHeight;
        public float MotionVectorScaleX = 1f;
        public float MotionVectorScaleY = 1f;
        public float Intensity = 1f;
        public float LocalToneStrength = 1f;
        public float LocalStructureStrength = 1f;
        public float SkinStructureStrength = -1f;
        public bool DepthInverted = true;
        public bool Reset;
        public bool UseAutoMask;
        public bool UiCorrection;
        public bool Upscaling;
        public DlssNrPreset Preset;
        public DlssNrStyle Style;
    }

    /// <summary>
    /// Owns a standalone nvngx_dlssnr feature instance. Availability only means
    /// that the signed snippet initialized; feature creation still requires a
    /// supported RTX 50-series GPU and driver.
    /// </summary>
    public sealed class DlssNrContext : IDisposable
    {
        private const uint BindRenderTargetsCommand = 0x4E52;

        [DllImport(Interop.NativeMethods.PluginName)]
        private static extern IntPtr UnityRhiGetDlssNrBatchedBindCallback();

        private readonly int _instanceId;
        private bool _disposed;

        public DlssNrContext()
        {
            _instanceId = Interop.NativeMethods.UnityRhiCreateDlssNrInstance();
            if (_instanceId <= 0)
                throw new InvalidOperationException(
                    "UnityRHI could not create a DLSS Neural Rendering context. " +
                    "Check RhiCore.IsDlssNrAvailable and RhiCore.DlssNrInitResult.");
        }

        public void Record(CommandList commandList, DlssNrDispatchDesc desc)
        {
            ValidateDispatch(commandList, desc);
            if (ReferenceEquals(desc.Color, desc.Output))
                throw new ArgumentException("DLSSNR color and output textures must be distinct.", nameof(desc));

            ulong color = Handle(desc.Color, nameof(desc.Color));
            ulong output = Handle(desc.Output, nameof(desc.Output));
            ulong motion = Handle(desc.MotionVectors, nameof(desc.MotionVectors));
            ulong depth = Handle(desc.Depth, nameof(desc.Depth));
            var command = CreatePayload(desc);
            command.Color = color;
            command.Output = output;
            command.MotionVectors = motion;
            command.Depth = depth;
            commandList.DispatchDlssNr(command, desc.Color, desc.Output, desc.MotionVectors, desc.Depth);
        }

        public void BindRenderTargets(CommandBuffer commandBuffer, RenderTargetIdentifier color,
            RenderTargetIdentifier output, RenderTargetIdentifier motion, RenderTargetIdentifier depth)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DlssNrContext));
            if (commandBuffer == null) throw new ArgumentNullException(nameof(commandBuffer));

            IntPtr callback = UnityRhiGetDlssNrBatchedBindCallback();
            if (callback == IntPtr.Zero)
                throw new InvalidOperationException("DLSSNR render-target binding is unavailable.");

            uint id = checked((uint)_instanceId);
            commandBuffer.IssuePluginCustomBlit(callback, BindRenderTargetsCommand, color, output, id, 0);
            commandBuffer.IssuePluginCustomBlit(callback, BindRenderTargetsCommand, motion, depth, id, 1);
        }

        public void RecordWithBoundRenderTargets(CommandList commandList, DlssNrDispatchDesc desc)
        {
            ValidateDispatch(commandList, desc);
            commandList.DispatchDlssNrWithBoundRenderTargets(CreatePayload(desc));
        }

        private void ValidateDispatch(CommandList commandList, DlssNrDispatchDesc desc)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(DlssNrContext));
            if (commandList == null) throw new ArgumentNullException(nameof(commandList));
            if (desc == null) throw new ArgumentNullException(nameof(desc));
        }

        private CommandWire.DlssNrDispatchPayload CreatePayload(DlssNrDispatchDesc desc)
        {
            return new CommandWire.DlssNrDispatchPayload
            {
                InputWidth = Dimension(desc.InputWidth, nameof(desc.InputWidth)),
                InputHeight = Dimension(desc.InputHeight, nameof(desc.InputHeight)),
                OutputWidth = Dimension(desc.OutputWidth, nameof(desc.OutputWidth)),
                OutputHeight = Dimension(desc.OutputHeight, nameof(desc.OutputHeight)),
                MotionVectorScaleX = desc.MotionVectorScaleX,
                MotionVectorScaleY = desc.MotionVectorScaleY,
                Intensity = desc.Intensity,
                LocalToneStrength = desc.LocalToneStrength,
                LocalStructureStrength = desc.LocalStructureStrength,
                SkinStructureStrength = desc.SkinStructureStrength,
                InstanceId = _instanceId,
                DepthInverted = Flag(desc.DepthInverted),
                Reset = Flag(desc.Reset),
                UseAutoMask = Flag(desc.UseAutoMask),
                UiCorrection = Flag(desc.UiCorrection),
                Upscaling = Flag(desc.Upscaling),
                Preset = (byte)desc.Preset,
                Style = (byte)desc.Style,
            };
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Interop.NativeMethods.UnityRhiDestroyDlssNrInstance(_instanceId);
        }

        private static byte Flag(bool value) => value ? (byte)1 : (byte)0;

        private static ushort Dimension(int value, string name)
        {
            if (value <= 0 || value > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(name, value,
                    "DLSSNR dimensions must be in the range 1..65535.");
            return checked((ushort)value);
        }

        private static ulong Handle(Texture texture, string name)
        {
            if (texture == null || !texture.IsValid)
                throw new ArgumentException("DLSSNR textures must be valid UnityRHI textures.", name);
            return texture.OpaqueIdentity;
        }
    }
}

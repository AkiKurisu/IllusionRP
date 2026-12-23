// Opacity micromaps on Vulkan through the io.davud.vulkan-rt package: the bake runs as a swapped program, the plugin builds the arrays
// and attaches them when it builds the BLASes.
using System;
using UnityEngine;
using UnityEngine.Rendering;
using VulkanRT;

namespace Illusion.Rendering.PathTracing.Vulkan
{
    internal sealed class VulkanPathTracingOpacityMicromaps : IPathTracingOpacityMicromapBackend, IPathTracingOpacityMicromapBake
    {
        private PathTracingInlineProgram _source;
        private VulkanRTProgram _program;

        private VulkanRTProgram Program
        {
            get
            {
                var source = PathTracingInlineRegistry.Instance ? PathTracingInlineRegistry.Instance.OpacityMicromapBake : null;
                if (source != _source)
                {
                    _source = source;
                    _program = source?.Compute && source.RayGenSer
                        ? VulkanRTProgram.CreateCompute(source.RayGenSer.bytes, "InlineMain", VulkanPathTracing.Names)
                        : null;
                }
                return _program;
            }
        }

        public bool IsSupported => VulkanRTOpacityMicromaps.IsSupported && Program is { IsValid: true };

        // Not an address: the plugin matches index ranges by Unity's buffer pointer plus byte offset, which is what IllusionRP adds to this.
        public ulong GpuAddress(IntPtr resource) => (ulong)resource;

        public IntPtr CreateArray(IntPtr data, IntPtr descs, uint count, uint level, uint format) =>
            (IntPtr)(long)VulkanRTOpacityMicromaps.CreateArray(data, descs, count, level, format);

        public void ReleaseArray(IntPtr array) => VulkanRTOpacityMicromaps.ReleaseArray((ulong)array);

        public void Attach(ulong indexAddress, uint indexCount, IntPtr array, IntPtr indices) =>
            VulkanRTOpacityMicromaps.Attach(indexAddress, indexCount, (ulong)array, indices);

        public void Detach(ulong indexAddress, uint indexCount) => VulkanRTOpacityMicromaps.Detach(indexAddress, indexCount);

        public void Issue(CommandBuffer cmd) => VulkanRTOpacityMicromaps.Build(cmd);

        // The plugin only reads the bake buffers inside its build event, so there is nothing to wait for.
        public void Drain() { }

        // A swapped program needs a TLAS bound, which exists once a scene build has been recorded.
        public bool CanBake => VulkanRTScene.HasBuilt && Program is { IsValid: true };

        public ComputeShader Shader => _source.Compute;

        public int Kernel => 0;

        public void BeforeDispatch(CommandBuffer cmd) => _program.Arm(cmd, 0, 0);
    }
}

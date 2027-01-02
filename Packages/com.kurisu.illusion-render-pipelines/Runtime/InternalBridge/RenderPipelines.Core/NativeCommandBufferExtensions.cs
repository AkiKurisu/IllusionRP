using System.Runtime.CompilerServices;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace UnityEngine.Experimental.Rendering
{
    internal static class NativeCommandBufferExtensions
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static CommandBuffer GetNativeCommandBuffer(this BaseCommandBuffer baseBuffer)
        {
            return baseBuffer.m_WrappedCommandBuffer;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsGlobalTextureRegistered(this RenderGraph renderGraph, int globalPropertyId)
        {
            return renderGraph.IsGlobal(globalPropertyId);
        }
    }
}

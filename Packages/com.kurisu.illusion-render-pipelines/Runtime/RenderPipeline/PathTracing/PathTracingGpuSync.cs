using UnityEngine;
using UnityEngine.Rendering;

namespace Illusion.Rendering.PathTracing
{
    // A backend's own signal for "the GPU has finished everything recorded so far", for devices where Unity's fences can't be polled.
    internal interface IPathTracingGpuSyncBackend
    {
        ulong Mark();

        // Null while the backend hasn't placed the mark in a frame yet, which means it has recorded no work since.
        bool? Passed(ulong mark);
    }

    internal static class PathTracingGpuSync
    {
        // Frames a mark waits when there is neither a fence nor a backend signal for it.
        internal const int FallbackFrames = 4;

        internal static IPathTracingGpuSyncBackend Backend;

        // False when marks only count frames.
        public static bool IsExact => SystemInfo.supportsAsyncCompute || Backend != null;

        public static PathTracingGpuMark Mark()
        {
            if (SystemInfo.supportsAsyncCompute)
                return new PathTracingGpuMark(Graphics.CreateGraphicsFence(GraphicsFenceType.AsyncQueueSynchronisation,
                    SynchronisationStageFlags.AllGPUOperations));
            return new PathTracingGpuMark(Backend, Backend?.Mark() ?? 0, PathTracingFrame.Index);
        }
    }

    // Taken once nothing new uses a resource; passed when the GPU is done with the work recorded before it.
    internal readonly struct PathTracingGpuMark
    {
        private readonly GraphicsFence? _fence;
        private readonly IPathTracingGpuSyncBackend _backend;
        private readonly ulong _mark;
        private readonly int _frame;

        internal PathTracingGpuMark(GraphicsFence fence)
        {
            _fence = fence;
            _backend = null;
            _mark = 0;
            _frame = 0;
        }

        internal PathTracingGpuMark(IPathTracingGpuSyncBackend backend, ulong mark, int frame)
        {
            _fence = null;
            _backend = backend;
            _mark = mark;
            _frame = frame;
        }

        public bool Passed => _fence?.passed ?? _backend?.Passed(_mark) ?? PathTracingFrame.Index - _frame > PathTracingGpuSync.FallbackFrames;
    }
}

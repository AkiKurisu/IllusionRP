using UnityEngine.Rendering;

namespace Illusion.Rendering.PathTracing
{
    internal static class PathTracingFrame
    {
        public static int Index { get; private set; }
        public static int HistoryIndex { get; private set; }

        static PathTracingFrame()
        {
            RenderPipelineManager.beginContextRendering += (_, cameras) =>
            {
                Index++;
                if (cameras.Count != 1 || OffscreenCaptureSession.Get(cameras[0]) == null)
                    HistoryIndex++;
            };
        }
    }
}

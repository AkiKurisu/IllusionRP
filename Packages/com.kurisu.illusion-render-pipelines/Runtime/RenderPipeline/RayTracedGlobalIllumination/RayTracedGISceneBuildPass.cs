using Illusion.Rendering.PathTracing;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace Illusion.Rendering
{
    internal sealed class RayTracedGISceneBuildPass : ScriptableRenderPass
    {
        internal sealed class Request : ContextItem
        {
            internal PathTracingWorld World;
            public override void Reset() => World = null;
        }

        private sealed class PassData
        {
            internal Request Request;
            internal int Frame;
        }

        internal RayTracedGISceneBuildPass()
        {
            renderPassEvent = RenderPassEvent.BeforeRenderingShadows;
            profilingSampler = new ProfilingSampler("Ray Traced GI Acceleration Structure");
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            using var builder = renderGraph.AddUnsafePass<PassData>(passName, out var data, profilingSampler);
            // The trace records later and only supplies a world once its inputs and programs are ready.
            data.Request = frameData.Create<Request>();
            data.Frame = PathTracingFrame.Index;
            builder.AllowGlobalStateModification(true);
            builder.AllowPassCulling(false);
            builder.SetRenderFunc(static (PassData pass, UnsafeGraphContext context) =>
                pass.Request.World?.Build(CommandBufferHelpers.GetNativeCommandBuffer(context.cmd), pass.Frame));
        }
    }
}

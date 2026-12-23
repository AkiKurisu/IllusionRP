using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Illusion.Rendering.PathTracing;
using Illusion.Rendering.PRTGI;
using UnityEngine;
using UnityEngine.Rendering;

namespace Illusion.Rendering.Editor
{
    /// <summary>
    /// The bake's rays where Unity has no ray tracing shaders (Vulkan): inline programs that trace the plugin's acceleration
    /// structure and shade hits with the inline material evaluators.
    /// </summary>
    internal sealed class PRTBakeInlineTracer : IPRTBakeTracer
    {
        private const uint Solid = 1, AnyHit = 2;
        private readonly List<PathTracingRendererRecord> _records = new();
        private readonly List<Matrix4x4> _transforms = new();
        private readonly PathTracingInlineScene _scene = new(opacityMicromaps: false);
        private readonly PathTracingInlineDispatcher _capture = new(), _placement = new();
        private readonly GraphicsBuffer _instances, _geometries, _instanceData, _materialRanges, _culledSubMeshes, _subMeshMaterials, _materials,
            _previousPositions, _empty4, _empty2, _emptySamples;
        private readonly float _sceneTime;
        private PathTracingInlineDispatcher _last;
        private ulong _dispatchesBefore;

        internal PRTBakeInlineTracer(PRTBakeInstance[] instances, float sceneTime)
        {
            PathTracingInlineRegistry registry = PathTracingInlineRegistry.Instance;
            if (!registry || registry.PRTBakeCapture?.Compute == null || registry.PRTBakePlacement?.Compute == null)
                throw new InvalidOperationException("PRT baking on Vulkan needs its inline programs. Run Tools/IllusionRP/Generate Inline Evaluators.");
            _sceneTime = sceneTime;
            // The snapshot has one entry per sub-mesh, in order; the scene has one instance per renderer.
            var table = new List<uint>();
            var geometries = new List<uint>();
            var missing = new HashSet<string>();
            Renderer current = null;
            foreach (PRTBakeInstance item in instances)
            {
                if (item.Renderer != current)
                {
                    current = item.Renderer;
                    _records.Add(new PathTracingRendererRecord(item.Renderer) { Mesh = item.Mesh, MeshId = item.Mesh ? item.Mesh.GetEntityId() : default });
                    _transforms.Add(item.LocalToWorld);
                    table.AddRange(new[] { item.RenderingLayers, item.ObjectLayerMask, (uint)geometries.Count / 2, 0u });
                }
                _records[^1].Materials.Add(item.Material);
                geometries.Add(item.MaterialKey);
                geometries.Add((item.Solid ? Solid : 0) | (item.AnyHit ? AnyHit : 0) | (uint)item.Cull << 2);
                if (registry.FindEvaluator(item.Material) == PathTracingInlineRegistry.NoEvaluator)
                    missing.Add($"  {item.Material.name} ({item.Material.shader.name})");
            }
            if (missing.Count > 0)
                throw new InvalidOperationException("PRT capture has no inline evaluator for these materials. Run Tools/IllusionRP/Generate Inline Evaluators:\n" +
                    string.Join("\n", missing));

            // These throw on an unsupported carrier, so they come before the buffers.
            _capture.SetProgram(registry.PRTBakeCapture);
            _placement.SetProgram(registry.PRTBakePlacement);
            int count = Mathf.Max(1, _records.Count);
            var data = new PathTracingInstanceData[count];
            for (int i = 0; i < _records.Count; i++)
                data[i] = new PathTracingInstanceData { PreviousPositionBase = PathTracingInstanceData.NoPositionHistory, RenderingLayers = table[i * 4] };
            if (table.Count == 0) table.AddRange(new uint[4]);
            if (geometries.Count == 0) geometries.AddRange(new uint[2]);
            _instances = Create(GraphicsBuffer.Target.Structured, count, 16, table.ToArray(), "PRT Bake Instances");
            _geometries = Create(GraphicsBuffer.Target.Structured, geometries.Count / 2, 8, geometries.ToArray(), "PRT Bake Geometries");
            _instanceData = Create(GraphicsBuffer.Target.Structured, count, Marshal.SizeOf<PathTracingInstanceData>(), data, "PRT Bake Path Tracing Instances");
            _materialRanges = Create(GraphicsBuffer.Target.Structured, count, 8, new uint[count * 2], "PRT Bake Material Ranges");
            _culledSubMeshes = Create(GraphicsBuffer.Target.Structured, 1, 8, new uint[2], "PRT Bake Culled Submeshes");
            _subMeshMaterials = Create(GraphicsBuffer.Target.Structured, 1, 8, new uint[2], "PRT Bake Submesh Materials");
            _materials = Create(GraphicsBuffer.Target.Structured, 1, Marshal.SizeOf<PathTracingMaterialData>(),
                new PathTracingMaterialData[1], "PRT Bake Materials");
            _previousPositions = Create(GraphicsBuffer.Target.Raw, 3, 4, new uint[3], "PRT Bake Previous Positions");
            _empty4 = Create(GraphicsBuffer.Target.Structured, 1, 16, new uint[4], "PRT Bake Empty");
            _empty2 = Create(GraphicsBuffer.Target.Structured, 1, 8, new uint[2], "PRT Bake Empty Biases");
            _emptySamples = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, PRTCaptureSample.Stride) { name = "PRT Bake Empty Samples" };
        }

        private static GraphicsBuffer Create<T>(GraphicsBuffer.Target target, int count, int stride, T[] data, string name) where T : struct
        {
            var buffer = new GraphicsBuffer(target, count, stride) { name = name };
            buffer.SetData(data);
            return buffer;
        }

        public void Capture(CommandBuffer cmd, GraphicsBuffer probes, int probeCount, GraphicsBuffer directions, int sampleCount,
            GraphicsBuffer samples)
        {
            PathTracingShaderTarget shader = Bind(cmd, _capture, probes, directions, _empty2, samples, _empty4);
            shader.SetInt(cmd, ShaderIDs.SampleCount, sampleCount);
            shader.SetFloat(cmd, ShaderIDs.ConeSpread, Mathf.Sqrt(4f * Mathf.PI / sampleCount));
            Dispatch(cmd, _capture, sampleCount, probeCount);
        }

        public void Place(CommandBuffer cmd, GraphicsBuffer probes, GraphicsBuffer biases, int probeCount, float searchDistance,
            GraphicsBuffer placements)
        {
            PathTracingShaderTarget shader = Bind(cmd, _placement, probes, _empty4, biases, _emptySamples, placements);
            shader.SetFloat(cmd, ShaderIDs.SearchDistance, searchDistance);
            Dispatch(cmd, _placement, probeCount, 1);
        }

        // The plugin skips a dispatch while the program's pipeline is still being built, leaving the output untouched.
        public bool LastDispatchRan => _last == null || _last.GetDispatchCount(out _) > _dispatchesBefore;

        private PathTracingShaderTarget Bind(CommandBuffer cmd, PathTracingInlineDispatcher dispatcher, GraphicsBuffer probes,
            GraphicsBuffer directions, GraphicsBuffer biases, GraphicsBuffer samples, GraphicsBuffer placements)
        {
            _scene.Update(_records, 0, PathTracingFrame.Index);
            if (!_scene.IsReady)
                throw new InvalidOperationException("PRT baking on Vulkan needs the inline ray tracing resource table.");
            // An instance without registered buffers is still in the TLAS and would be captured unshaded.
            if (_scene.UncoveredInstances != 0)
                throw new InvalidOperationException($"PRT capture cannot read the mesh buffers of {_scene.UncoveredInstances} instances. " +
                    "Check the meshes and the resource table capacity.");
            // The plugin has one current scene, and views that render between dispatches replace it.
            PathTracingScene.ExternalBuilder.Build(cmd, _records, _transforms);
            PathTracingShaderTarget shader = dispatcher.Target;
            _scene.Bind(cmd, shader);
            cmd.SetGlobalBuffer(ShaderIDs.PathTracingInstanceData, _instanceData);
            cmd.SetGlobalBuffer(ShaderIDs.PathTracingCulledSubMeshes, _culledSubMeshes);
            cmd.SetGlobalBuffer(ShaderIDs.PathTracingPreviousPositions, _previousPositions);
            cmd.SetGlobalBuffer(ShaderIDs.PathTracingMaterialRanges, _materialRanges);
            cmd.SetGlobalBuffer(ShaderIDs.PathTracingSubMeshMaterials, _subMeshMaterials);
            cmd.SetGlobalBuffer(ShaderIDs.PathTracingMaterials, _materials);
            cmd.SetGlobalInt(ShaderIDs.PathTracingMaterialCount, 0);
            // The carrier declares this texture to keep the material samplers bound when the program has no texture of its own.
            shader.SetTexture(cmd, ShaderIDs.SamplerProbe, Texture2D.blackTexture);
            shader.SetBuffer(cmd, ShaderIDs.Instances, _instances);
            shader.SetBuffer(cmd, ShaderIDs.Geometries, _geometries);
            shader.SetBuffer(cmd, ShaderIDs.Probes, probes);
            shader.SetBuffer(cmd, ShaderIDs.Directions, directions);
            shader.SetBuffer(cmd, ShaderIDs.Biases, biases);
            shader.SetBuffer(cmd, ShaderIDs.Samples, samples);
            shader.SetBuffer(cmd, ShaderIDs.Placements, placements);
            return shader;
        }

        private void Dispatch(CommandBuffer cmd, PathTracingInlineDispatcher dispatcher, int width, int height)
        {
            dispatcher.Prepare();
            _last = dispatcher;
            _dispatchesBefore = dispatcher.GetDispatchCount(out _);
            Vector4[] time = PRTBakeTracer.SetSceneTime(cmd, _sceneTime);
            dispatcher.Dispatch(cmd, width, height);
            PRTBakeTracer.RestoreTime(cmd, time);
        }

        public void Dispose()
        {
            _capture.Dispose();
            _placement.Dispose();
            _scene.Dispose();
            foreach (GraphicsBuffer buffer in new[] { _instances, _geometries, _instanceData, _materialRanges, _culledSubMeshes, _subMeshMaterials,
                         _materials, _previousPositions, _empty4, _empty2, _emptySamples })
                buffer.Release();
        }

        private static class ShaderIDs
        {
            public static readonly int Instances = Shader.PropertyToID("_PRTBakeInstances");
            public static readonly int SamplerProbe = Shader.PropertyToID("_PathTracingInlineSamplerProbe");
            public static readonly int Geometries = Shader.PropertyToID("_PRTBakeGeometries");
            public static readonly int Probes = Shader.PropertyToID("_PRTBakeProbes");
            public static readonly int Directions = Shader.PropertyToID("_PRTBakeDirections");
            public static readonly int Biases = Shader.PropertyToID("_PRTBakeBiases");
            public static readonly int Samples = Shader.PropertyToID("_PRTBakeSamples");
            public static readonly int Placements = Shader.PropertyToID("_PRTBakePlacements");
            public static readonly int SampleCount = Shader.PropertyToID("_PRTBakeSampleCount");
            public static readonly int ConeSpread = Shader.PropertyToID("_PRTBakeConeSpread");
            public static readonly int SearchDistance = Shader.PropertyToID("_PRTBakeSearchDistance");
            public static readonly int PathTracingInstanceData = Shader.PropertyToID("_PathTracingInstanceData");
            public static readonly int PathTracingCulledSubMeshes = Shader.PropertyToID("_PathTracingCulledSubMeshes");
            public static readonly int PathTracingPreviousPositions = Shader.PropertyToID("_PathTracingPreviousPositions");
            public static readonly int PathTracingMaterialRanges = Shader.PropertyToID("_PathTracingMaterialRanges");
            public static readonly int PathTracingSubMeshMaterials = Shader.PropertyToID("_PathTracingSubMeshMaterials");
            public static readonly int PathTracingMaterials = Shader.PropertyToID("_PathTracingMaterials");
            public static readonly int PathTracingMaterialCount = Shader.PropertyToID("_PathTracingMaterialCount");
        }
    }
}

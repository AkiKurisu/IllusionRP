// Inline ray tracing on Vulkan through the io.davud.vulkan-rt package: resource table, dispatch swap and scene TLAS.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using VulkanRT;

namespace Illusion.Rendering.PathTracing.Vulkan
{
    internal static class VulkanPathTracing
    {
        // Must match the names PathTracingInlineVulkan leaves out of the carriers.
        internal static readonly VulkanRTProgram.BindingNames Names = new()
        {
            Dispatch = "PathTracingInlineDispatch", Textures = "_PathTracingInlineTextures", Buffers = "_PathTracingInlineBuffers"
        };

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Register()
        {
            // Only on a Vulkan device: the UnityRHI backend registers into the same slots on every other one.
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan)
                return;
            PathTracingInlineBackend.Register(() => VulkanRayTracing.IsAvailable ? new Table() : null);
            PathTracingInlineDispatchBackend.Register(program => new Dispatch(program));
            PathTracingScene.ExternalBuilder = new SceneBuilder();
            PathTracingGpuSync.Backend = new Sync();
            PathTracingRayReconstructionLoader.Register(() => new VulkanPathTracingRayReconstruction());
            PathTracingOpacityMicromapBackend.Register(() => new VulkanPathTracingOpacityMicromaps());
        }

        private sealed class Table : IPathTracingInlineResourceTable
        {
            public int Capacity => VulkanRayTracing.TableCapacity;
            public void SetTexture(int slot, IntPtr resource, int dxgiFormat) => VulkanRayTracing.SetTableTexture(slot, resource);
            public void SetBuffer(int slot, IntPtr resource, uint byteSize) => VulkanRayTracing.SetTableBuffer(slot, resource);
            public void Clear(int slot) => VulkanRayTracing.ClearTableSlot(slot);
            public void Retire(int slot) => VulkanRayTracing.RetireTableSlot(slot);
            public void Dispose() { }
        }

        // Unity reports no pollable fence on Vulkan; the plugin goes by the device's safe frame number instead.
        private sealed class Sync : IPathTracingGpuSyncBackend
        {
            public ulong Mark() => VulkanRayTracing.IsAvailable ? VulkanRayTracing.SyncMark() : 0;
            public bool? Passed(ulong mark) => mark != 0 ? VulkanRayTracing.SyncPassed(mark) : null;
        }

        private sealed class Dispatch : IPathTracingInlineSizedDispatch
        {
            private readonly VulkanRTProgram _program;

            public Dispatch(PathTracingInlineProgram program)
            {
                if (!VulkanRayTracing.IsAvailable || !program.RayGenSer)
                    return;
                // Modules (a coverage module of their own): a ray tracing pipeline with coverage as callable 0 and the closest hit of
                // evaluator e as callable 1 + e. Otherwise one compute shader with everything compiled in.
                if (program.Coverage && program.Coverage != program.RayGenSer)
                {
                    var modules = new List<(byte[] Code, string Entry)> { (program.Coverage.bytes, "PTCoverage") };
                    foreach (var material in program.Materials ?? Array.Empty<PathTracingInlineProgram.MaterialModule>())
                        modules.Add((material.Code ? material.Code.bytes : null, material.ClosestHit));
                    if (modules.Exists(m => m.Code == null))
                        return;
                    _program = VulkanRTProgram.CreateRayTracing(program.RayGenSer.bytes, "InlineMain", modules, Names);
                }
                else
                    _program = VulkanRTProgram.CreateCompute(program.RayGenSer.bytes, "InlineMain", Names);
            }

            public bool IsAvailable => _program is { IsValid: true };

            public ulong GetDispatchCount(out int status)
            {
                string error = _program.Error;
                if (error != null)
                {
                    status = unchecked((int)0x80004005);
                    Debug.LogError("VulkanRT: " + error);
                    return 0;
                }
                status = 0;
                return _program.Dispatches;
            }

            public void Bind(CommandBuffer commandBuffer) => Bind(commandBuffer, 0, 0);

            public void Bind(CommandBuffer commandBuffer, int width, int height) => _program.Arm(commandBuffer, width, height);

            public void Dispose() { }
        }

        // Instance custom index = table index, one geometry per sub-mesh, masks from the shadow casting mode, like the culling config of
        // PathTracingScene on D3D12.
        private sealed class SceneBuilder : PathTracingScene.IExternalBuilder
        {
            private readonly List<Material> _materials = new();

            public bool IsAvailable => VulkanRayTracing.IsAvailable;

            public void Build(CommandBuffer cmd, IReadOnlyList<PathTracingRendererRecord> records, IReadOnlyList<Matrix4x4> transforms)
            {
                VulkanRTScene.Clear();
                for (int i = 0; i < records.Count; i++)
                {
                    PathTracingRendererRecord record = records[i];
                    if (!record.Mesh)
                        continue;
                    // The caller's ray queries decide opacity per geometry.
                    int meshIndex = VulkanRTScene.AddMesh(record.Mesh, record.FirstSubMesh, record.Materials.Count, 0);
                    if (meshIndex >= 0)
                        VulkanRTScene.AddInstance(meshIndex, transforms[i], (uint)i, 0xFF);
                }
                VulkanRTScene.Build(cmd);
            }

            public void Build(CommandBuffer cmd, PathTracingInstanceTable table, int layerMask)
            {
                VulkanRTScene.Clear();
                IReadOnlyList<Renderer> renderers = table.Renderers;
                for (int i = 0; i < renderers.Count; i++)
                {
                    Renderer renderer = renderers[i];
                    if (!renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy || (layerMask & (1 << renderer.gameObject.layer)) == 0)
                        continue;
                    if (renderer is not MeshRenderer || !renderer.TryGetComponent(out MeshFilter filter) || !filter.sharedMesh)
                        continue;
                    Mesh mesh = filter.sharedMesh;
                    renderer.GetSharedMaterials(_materials);
                    // A statically batched renderer draws only its range of the combined mesh, one sub-mesh per material slot.
                    int firstSubMesh = PathTracingRendererRecord.FirstSubMeshOf(renderer);
                    int subMeshes = renderer.isPartOfStaticBatch ? _materials.Count : mesh.subMeshCount - firstSubMesh;
                    ulong opaque = 0;
                    for (int s = 0; s < subMeshes && s < 64; s++)
                    {
                        Material material = s < _materials.Count ? _materials[s] : null;
                        if (!material || material.renderQueue < (int)RenderQueue.AlphaTest)
                            opaque |= 1ul << s;
                    }
                    // Dynamic Geometry means the mesh is rewritten at runtime: its BLAS is rebuilt every frame.
                    uint version = renderer.rayTracingMode == UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometry
                        ? (uint)Time.frameCount : 0u;
                    int meshIndex = VulkanRTScene.AddMesh(mesh, firstSubMesh, subMeshes, opaque, version);
                    if (meshIndex < 0)
                        continue;
                    uint mask = renderer.shadowCastingMode switch
                    {
                        ShadowCastingMode.Off => PathTracingInstanceTable.SceneMask,
                        ShadowCastingMode.ShadowsOnly => PathTracingInstanceTable.ShadowMask,
                        _ => PathTracingInstanceTable.SceneMask | PathTracingInstanceTable.ShadowMask
                    };
                    VulkanRTScene.AddInstance(meshIndex, renderer.localToWorldMatrix, (uint)i, mask);
                }
                VulkanRTScene.Build(cmd);
            }
        }
    }
}

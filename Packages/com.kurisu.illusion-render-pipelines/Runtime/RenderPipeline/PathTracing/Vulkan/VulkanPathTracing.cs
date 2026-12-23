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
            // The plugin is Linux only.
            if (Application.platform is not (RuntimePlatform.LinuxEditor or RuntimePlatform.LinuxPlayer) ||
                SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan)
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
            // Slots the plugin holds a resource for. It touches their buffers at every build until they're retired.
            private readonly HashSet<int> _held = new();

            public int Capacity => VulkanRayTracing.TableCapacity;

            public void SetTexture(int slot, IntPtr resource, int dxgiFormat)
            {
                _held.Add(slot);
                VulkanRayTracing.SetTableTexture(slot, resource);
            }

            public void SetBuffer(int slot, IntPtr resource, uint byteSize)
            {
                _held.Add(slot);
                VulkanRayTracing.SetTableBuffer(slot, resource);
            }

            public void Clear(int slot)
            {
                _held.Remove(slot);
                VulkanRayTracing.ClearTableSlot(slot);
            }

            public void Retire(int slot) => VulkanRayTracing.RetireTableSlot(slot);

            // The table is dropped without its slots being released (leaving play mode, unloading a scene), and their resources
            // are destroyed afterwards.
            public void Dispose()
            {
                foreach (int slot in _held)
                    VulkanRayTracing.RetireTableSlot(slot);
                _held.Clear();
            }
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
                PathTracingScene.ExternalSceneOwner = null;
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

            public void Build(CommandBuffer cmd, PathTracingInstanceTable table, int layerMask, LODParameters lod, PathTracingInlineScene inline)
            {
                // Deformed vertices are copied once per frame of this counter.
                uint deformVersion = (uint)(Application.isPlaying ? Time.frameCount : PathTracingFrame.Index);
                UpdateLodGroups(table);
                _activeLods.Clear();
                VulkanRTScene.Clear();
                IReadOnlyList<Renderer> renderers = table.Renderers;
                for (int i = 0; i < renderers.Count; i++)
                {
                    Renderer renderer = renderers[i];
                    if (!renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy || (layerMask & (1 << renderer.gameObject.layer)) == 0)
                        continue;
                    Mesh mesh = renderer switch
                    {
                        MeshRenderer => renderer.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null,
                        SkinnedMeshRenderer skinned => skinned.sharedMesh,
                        _ => null
                    };
                    if (!mesh)
                        continue;
                    // Skipped renderers keep their table index: it is the instance's custom index.
                    if (!IsActiveLod(renderer, lod))
                        continue;
                    renderer.GetSharedMaterials(_materials);
                    // One geometry per material slot that has a sub-mesh, the same set PathTracingInlineScene writes records for. A
                    // statically batched renderer's slots are its range of the combined mesh.
                    int firstSubMesh = PathTracingRendererRecord.FirstSubMeshOf(renderer);
                    int subMeshes = Mathf.Min(mesh.subMeshCount - firstSubMesh, _materials.Count);
                    if (subMeshes <= 0)
                        continue;
                    ulong opaque = 0;
                    for (int s = 0; s < subMeshes && s < 64; s++)
                    {
                        // Alpha testing by keyword counts whatever the queue, like PathTracingScene's culling config.
                        Material material = _materials[s];
                        if (!material || (material.renderQueue < (int)RenderQueue.AlphaTest &&
                            !material.IsKeywordEnabled("_ALPHATEST_ON") && !material.IsKeywordEnabled("GEOM_TYPE_FROND") &&
                            !material.IsKeywordEnabled("GEOM_TYPE_LEAF") && !material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT")))
                            opaque |= 1ul << s;
                    }
                    // Dynamic Geometry means the mesh is rewritten at runtime: its BLAS is rebuilt every frame.
                    uint version = renderer.rayTracingMode == UnityEngine.Experimental.Rendering.RayTracingMode.DynamicGeometry
                        ? (uint)Time.frameCount : 0u;
                    // A skinned renderer traces its deformed vertices from a BLAS the plugin refits; its bind pose until the first
                    // copy of them exists.
                    int meshIndex = renderer is SkinnedMeshRenderer && inline != null && inline.TryGetDeformedVertices(renderer, out IntPtr deformed)
                        ? VulkanRTScene.AddDeformingMesh(mesh, deformed, firstSubMesh, subMeshes, opaque, deformVersion)
                        : VulkanRTScene.AddMesh(mesh, firstSubMesh, subMeshes, opaque, renderer is SkinnedMeshRenderer ? 0u : version);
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

            // LODGroup leaves every level's renderer enabled, so the level the camera would draw is picked here.
            private readonly Dictionary<Renderer, (LODGroup Group, uint Levels)> _lodRenderers = new();
            private readonly Dictionary<LODGroup, float[]> _lodHeights = new();
            private readonly Dictionary<LODGroup, int> _activeLods = new();
            private const float LodRefreshSeconds = 0.5f;

            private PathTracingInstanceTable _lodTable;

            private float _lodTime;
            private int _lodVersion = -1;

            private void UpdateLodGroups(PathTracingInstanceTable table)
            {
                // Nothing reports a LODGroup edit (SetLODs), so the groups are also read again twice a second.
                float now = Time.realtimeSinceStartup;
                if (_lodTable == table && _lodVersion == table.Version && now >= _lodTime && now - _lodTime < LodRefreshSeconds)
                    return;
                _lodTable = table;
                _lodVersion = table.Version;
                _lodTime = now;
                _lodRenderers.Clear();
                _lodHeights.Clear();
                foreach (LODGroup group in UnityEngine.Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    LOD[] lods = group.GetLODs();
                    var heights = new float[lods.Length];
                    for (int level = 0; level < lods.Length; level++)
                    {
                        heights[level] = lods[level].screenRelativeTransitionHeight;
                        if (level >= 32 || lods[level].renderers == null)
                            continue;
                        foreach (Renderer renderer in lods[level].renderers)
                        {
                            if (!renderer)
                                continue;
                            _lodRenderers.TryGetValue(renderer, out var entry);
                            _lodRenderers[renderer] = (group, entry.Levels | 1u << level);
                        }
                    }
                    _lodHeights[group] = heights;
                }
            }

            private bool IsActiveLod(Renderer renderer, in LODParameters lod)
            {
                if (!_lodRenderers.TryGetValue(renderer, out var entry) || !entry.Group || !entry.Group.enabled)
                    return true;
                if (!_activeLods.TryGetValue(entry.Group, out int active))
                {
                    active = ActiveLod(entry.Group, _lodHeights[entry.Group], lod);
                    _activeLods.Add(entry.Group, active);
                }
                return active >= 0 && active < 32 && (entry.Levels >> active & 1) != 0;
            }

            // Unity's selection: the group's height relative to the screen against each level's transition height. -1 is culled.
            private static int ActiveLod(LODGroup group, float[] heights, in LODParameters lod)
            {
                Transform transform = group.transform;
                Vector3 scale = transform.lossyScale;
                float size = group.size * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
                float relative;
                if (lod.isOrthographic)
                    relative = size / (2f * Mathf.Max(lod.orthoSize, 1e-5f));
                else
                {
                    float distance = Vector3.Distance(transform.TransformPoint(group.localReferencePoint), lod.cameraPosition);
                    relative = size / (2f * Mathf.Max(distance, 1e-5f) * Mathf.Tan(lod.fieldOfView * 0.5f * Mathf.Deg2Rad));
                }
                relative *= QualitySettings.lodBias;
                for (int level = 0; level < heights.Length; level++)
                    if (relative >= heights[level])
                        return Mathf.Min(Mathf.Max(level, QualitySettings.maximumLODLevel), heights.Length - 1);
                return -1;
            }
        }
    }
}

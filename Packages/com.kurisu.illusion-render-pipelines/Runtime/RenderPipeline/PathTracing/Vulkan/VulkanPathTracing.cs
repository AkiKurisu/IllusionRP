// Inline ray tracing on Vulkan through the GfxPluginIllusionVulkanRT native plugin: resource table, dispatch swap and scene TLAS.
#if UNITY_EDITOR_LINUX || UNITY_STANDALONE_LINUX
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace Illusion.Rendering.PathTracing
{
    internal static unsafe class VulkanPathTracing
    {
        private const string Plugin = "GfxPluginIllusionVulkanRT";
        private const uint DeviceReady = 64;
        public const int TableCapacity = 65536;

        [StructLayout(LayoutKind.Sequential)]
        private struct MeshDesc
        {
            public IntPtr VertexBuffer, IndexBuffer;
            public uint VertexCount, Stride, PositionOffset, Index32, FirstGeometry, GeometryCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct GeometryDesc
        {
            public uint IndexStart, IndexCount, BaseVertex, Opaque;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct InstanceDesc
        {
            public float M00, M01, M02, M03, M10, M11, M12, M13, M20, M21, M22, M23;
            public uint Mesh, CustomIndex, Mask, Flags;
        }

        [DllImport(Plugin)] private static extern uint IVRT_GetStatus();
        [DllImport(Plugin)] private static extern int IVRT_GetBuildEventId();
        [DllImport(Plugin)] private static extern IntPtr IVRT_GetBuildCallback();
        [DllImport(Plugin)] private static extern int IVRT_GetArmEventId();
        [DllImport(Plugin)] private static extern IntPtr IVRT_GetArmCallback();
        [DllImport(Plugin)] private static extern IntPtr IVRT_CreateProgram(byte[] code, int size, string entry);
        [DllImport(Plugin)] private static extern ulong IVRT_GetProgramDispatches(IntPtr program);
        [DllImport(Plugin)] private static extern int IVRT_GetProgramError(IntPtr program, byte[] buffer, int size);
        [DllImport(Plugin)] private static extern void IVRT_TableSetTexture(int slot, IntPtr texture);
        [DllImport(Plugin)] private static extern void IVRT_TableSetBuffer(int slot, IntPtr buffer, uint size);
        [DllImport(Plugin)] private static extern void IVRT_TableClear(int slot);
        [DllImport(Plugin)] private static extern void IVRT_SetScene(MeshDesc* meshes, int meshCount, GeometryDesc* geometries, int geometryCount,
            InstanceDesc* instances, int instanceCount);

        private static bool? s_Available;

        public static bool IsAvailable => s_Available ??= CheckAvailable();

        private static bool CheckAvailable()
        {
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan)
                return false;
            try
            {
                return (IVRT_GetStatus() & DeviceReady) != 0;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                return false;
            }
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
#endif
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Register()
        {
            // Registered whenever the plugin may run, so the editor generates Vulkan programs even before a Vulkan device exists.
            PathTracingInlineBackend.Register(() => IsAvailable ? new Table() : null);
            PathTracingInlineDispatchBackend.Register(program => new Dispatch(program));
        }

        private sealed class Table : IPathTracingInlineResourceTable
        {
            public int Capacity => TableCapacity;
            public void SetTexture(int slot, IntPtr resource, int dxgiFormat) => IVRT_TableSetTexture(slot, resource);
            public void SetBuffer(int slot, IntPtr resource, uint byteSize) => IVRT_TableSetBuffer(slot, resource, byteSize);
            public void Clear(int slot) => IVRT_TableClear(slot);
            public void Dispose() { }
        }

        private sealed class Dispatch : IPathTracingInlineSizedDispatch
        {
            private readonly IntPtr _handle;
            private readonly byte[] _error = new byte[1024];

            public Dispatch(PathTracingInlineProgram program)
            {
                if (VulkanPathTracing.IsAvailable && program.RayGenSer)
                    _handle = IVRT_CreateProgram(program.RayGenSer.bytes, program.RayGenSer.bytes.Length, "InlineMain");
            }

            public bool IsAvailable => _handle != IntPtr.Zero;

            public ulong GetDispatchCount(out int status)
            {
                int length = IVRT_GetProgramError(_handle, _error, _error.Length);
                if (length > 0)
                {
                    status = unchecked((int)0x80004005);
                    Debug.LogError("IllusionVulkanRT: " + System.Text.Encoding.UTF8.GetString(_error, 0, Math.Min(length, _error.Length - 1)));
                    return 0;
                }
                status = 0;
                return IVRT_GetProgramDispatches(_handle);
            }

            public void Bind(CommandBuffer commandBuffer) => Bind(commandBuffer, 0, 0);

            // The program handle and dispatch size travel packed in the event's data pointer.
            public void Bind(CommandBuffer commandBuffer, int width, int height)
            {
                long data = ((long)_handle << 48) | ((long)(width & 0xFFFFFF) << 24) | (long)(height & 0xFFFFFF);
                commandBuffer.IssuePluginEventAndData(IVRT_GetArmCallback(), IVRT_GetArmEventId(), (IntPtr)data);
            }

            public void Dispose() { }
        }

        private static readonly List<MeshDesc> s_Meshes = new();
        private static readonly List<GeometryDesc> s_Geometries = new();
        private static readonly List<InstanceDesc> s_Instances = new();
        private static readonly Dictionary<(Mesh, ulong), int> s_MeshIndices = new();
        private static readonly List<Material> s_Materials = new();

        // Builds the scene TLAS from the instance table: instance custom index = table index, one geometry per sub-mesh,
        // masks from the shadow casting mode, like the culling config of PathTracingScene on D3D12.
        public static void BuildScene(CommandBuffer cmd, PathTracingInstanceTable table, int layerMask)
        {
            s_Meshes.Clear();
            s_Geometries.Clear();
            s_Instances.Clear();
            s_MeshIndices.Clear();
            IReadOnlyList<Renderer> renderers = table.Renderers;
            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer renderer = renderers[i];
                if (!renderer || !renderer.enabled || !renderer.gameObject.activeInHierarchy || (layerMask & (1 << renderer.gameObject.layer)) == 0)
                    continue;
                if (renderer is not MeshRenderer || !renderer.TryGetComponent(out MeshFilter filter) || !filter.sharedMesh)
                    continue;
                Mesh mesh = filter.sharedMesh;
                renderer.GetSharedMaterials(s_Materials);
                ulong opaque = 0;
                for (int s = 0; s < mesh.subMeshCount && s < 64; s++)
                {
                    Material material = s < s_Materials.Count ? s_Materials[s] : null;
                    if (!material || material.renderQueue < (int)RenderQueue.AlphaTest)
                        opaque |= 1ul << s;
                }
                if (!s_MeshIndices.TryGetValue((mesh, opaque), out int meshIndex))
                {
                    meshIndex = AddMesh(mesh, opaque);
                    s_MeshIndices.Add((mesh, opaque), meshIndex);
                }
                if (meshIndex < 0)
                    continue;
                uint mask = renderer.shadowCastingMode switch
                {
                    ShadowCastingMode.Off => PathTracingInstanceTable.SceneMask,
                    ShadowCastingMode.ShadowsOnly => PathTracingInstanceTable.ShadowMask,
                    _ => PathTracingInstanceTable.SceneMask | PathTracingInstanceTable.ShadowMask
                };
                Matrix4x4 m = renderer.localToWorldMatrix;
                s_Instances.Add(new InstanceDesc
                {
                    M00 = m.m00, M01 = m.m01, M02 = m.m02, M03 = m.m03,
                    M10 = m.m10, M11 = m.m11, M12 = m.m12, M13 = m.m13,
                    M20 = m.m20, M21 = m.m21, M22 = m.m22, M23 = m.m23,
                    Mesh = (uint)meshIndex, CustomIndex = (uint)i, Mask = mask
                });
            }
            var meshes = s_Meshes.ToArray();
            var geometries = s_Geometries.ToArray();
            var instances = s_Instances.ToArray();
            fixed (MeshDesc* pm = meshes)
            fixed (GeometryDesc* pg = geometries)
            fixed (InstanceDesc* pi = instances)
                IVRT_SetScene(pm, meshes.Length, pg, geometries.Length, pi, instances.Length);
            cmd.IssuePluginEventAndData(IVRT_GetBuildCallback(), IVRT_GetBuildEventId(), IntPtr.Zero);
        }

        private static int AddMesh(Mesh mesh, ulong opaque)
        {
            if (!mesh.HasVertexAttribute(VertexAttribute.Position) || mesh.GetVertexAttributeFormat(VertexAttribute.Position) != VertexAttributeFormat.Float32)
                return -1;
            int stream = mesh.GetVertexAttributeStream(VertexAttribute.Position);
            IntPtr vertices = mesh.GetNativeVertexBufferPtr(stream), indices = mesh.GetNativeIndexBufferPtr();
            if (vertices == IntPtr.Zero || indices == IntPtr.Zero)
                return -1;
            var desc = new MeshDesc
            {
                VertexBuffer = vertices, IndexBuffer = indices, VertexCount = (uint)mesh.vertexCount,
                Stride = (uint)mesh.GetVertexBufferStride(stream), PositionOffset = (uint)mesh.GetVertexAttributeOffset(VertexAttribute.Position),
                Index32 = mesh.indexFormat == IndexFormat.UInt32 ? 1u : 0u, FirstGeometry = (uint)s_Geometries.Count, GeometryCount = (uint)mesh.subMeshCount
            };
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                SubMeshDescriptor sub = mesh.GetSubMesh(s);
                s_Geometries.Add(new GeometryDesc
                {
                    IndexStart = (uint)sub.indexStart, IndexCount = sub.topology == MeshTopology.Triangles ? (uint)sub.indexCount : 0u,
                    BaseVertex = (uint)sub.baseVertex, Opaque = (opaque >> s & 1) != 0 ? 1u : 0u
                });
            }
            s_Meshes.Add(desc);
            return s_Meshes.Count - 1;
        }
    }
}
#endif

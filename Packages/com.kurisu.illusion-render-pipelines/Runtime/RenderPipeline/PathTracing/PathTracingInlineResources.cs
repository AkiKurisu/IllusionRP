using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Illusion.Rendering.PathTracing
{
#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoad]
#endif
    internal static class PathTracingInlineResources
    {
        public const int DefaultTextureCount = 6;

        private sealed class TextureEntry
        {
            public Texture Texture;
            public int Slot;
            public uint UpdateCount;
            public IntPtr Resource;
            public int References;
        }

        private sealed class MeshEntry
        {
            public Mesh Mesh;
            public readonly int[] VertexSlots = { -1, -1, -1, -1 };
            public int IndexSlot = -1;
            public int References;
            public bool Valid;
            // What the slots were registered with, to notice a mesh rewritten from script.
            public readonly IntPtr[] VertexBuffers = new IntPtr[4];
            public IntPtr IndexBuffer;
            public int Size;
            public bool Readable;
        }

        private static IPathTracingInlineResourceTable s_Table;
        private static readonly Stack<int> s_Free = new();
        private static readonly List<int> s_Released = new();
        private static readonly Queue<(int[] Slots, PathTracingGpuMark Mark)> s_Pending = new();
        private static int s_PendingSlots;
        private static readonly Dictionary<EntityId, TextureEntry> s_Textures = new();
        private static readonly Dictionary<int, EntityId> s_SlotTextures = new();
        private static readonly Dictionary<EntityId, MeshEntry> s_Meshes = new();
        private static readonly List<EntityId> s_Changed = new();
        private static readonly List<MeshEntry> s_ChangedMeshes = new();
        private static int s_NextSlot;
        private static int s_Capacity;
        private static bool s_OverflowReported;

        public static int Generation { get; private set; }

        internal static event Action TableReleased;

        static PathTracingInlineResources()
        {
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            Application.quitting += ReleaseTable;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += Suspend;
#endif
        }

        private static void OnSceneUnloaded(Scene scene) => ReleaseTable();

        private static void ReleaseTable()
        {
            RenderPipelineManager.endContextRendering -= Reclaim;
            if (s_Table == null)
                return;

            s_Table.Dispose();
            s_Table = null;
            s_Capacity = s_NextSlot = s_PendingSlots = 0;
            s_OverflowReported = false;
            s_Pending.Clear();
            s_Released.Clear();
            s_Free.Clear();
            s_Textures.Clear();
            s_SlotTextures.Clear();
            s_Meshes.Clear();
            s_Changed.Clear();
            s_ChangedMeshes.Clear();
            TableReleased?.Invoke();
        }

#if UNITY_EDITOR
        internal static bool Suspended { get; private set; }

        private static void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange state)
        {
            if (state is UnityEditor.PlayModeStateChange.ExitingPlayMode or UnityEditor.PlayModeStateChange.ExitingEditMode)
                Suspend();
            else if (s_Table == null)
                Suspended = false;
        }

        private static void Suspend()
        {
            Suspended = true;
            ReleaseTable();
        }
#endif

        public static bool IsAvailable
        {
            get
            {
#if UNITY_EDITOR
                if (Suspended)
                    return false;
#endif
                EnsureCreated();
                return s_Capacity > 0;
            }
        }

        private static void EnsureCreated()
        {
            if (s_Table != null)
                return;
            s_Table = PathTracingInlineBackend.Create();
            if (s_Table == null)
                return;
            s_Capacity = s_Table.Capacity;
            if (s_Capacity <= DefaultTextureCount)
            {
                s_Capacity = 0;
                return;
            }
            s_NextSlot = DefaultTextureCount;
            SetTexture(0, Texture2D.whiteTexture);
            SetTexture(1, Texture2D.blackTexture);
            SetTexture(2, Texture2D.grayTexture);
            SetTexture(3, Texture2D.normalTexture);
            SetTexture(4, Texture2D.redTexture);
            SetTexture(5, Texture2D.linearGrayTexture);
        }

        public static int DefaultSlot(PathTracingInlineRegistry.TextureDefault value) => (int)value;

        public static void BeginFrame(int frame)
        {
            if (!IsAvailable)
                return;
            s_Changed.Clear();
            foreach (var (id, entry) in s_Textures)
            {
                // Render textures change with every render and the table holds their resources while registered.
                if (!entry.Texture || entry.Texture is RenderTexture)
                    continue;
                if (entry.Texture.updateCount != entry.UpdateCount)
                    s_Changed.Add(id);
            }
            foreach (var id in s_Changed)
            {
                TextureEntry entry = s_Textures[id];
                entry.UpdateCount = entry.Texture.updateCount;
                IntPtr resource = entry.Texture.GetNativeTexturePtr();
                if (resource == entry.Resource)
                    continue;
                int slot = Allocate(frame);
                if (slot < 0)
                    continue;
                Release(entry.Slot, frame);
                s_SlotTextures.Remove(entry.Slot);
                s_SlotTextures[slot] = id;
                entry.Slot = slot;
                entry.Resource = resource;
                SetTexture(slot, entry.Texture);
                Generation++;
            }
            RefreshMeshes(frame);
        }

        public static int AcquireTexture(Texture texture, int frame)
        {
            if (!texture || texture.dimension != TextureDimension.Tex2D || !IsAvailable)
                return -1;
            var id = texture.GetEntityId();
            if (s_Textures.TryGetValue(id, out TextureEntry entry))
            {
                entry.References++;
                return entry.Slot;
            }
            int slot = Allocate(frame);
            if (slot < 0)
                return -1;
            if (!SetTexture(slot, texture))
            {
                Release(slot, frame);
                return -1;
            }
            s_Textures.Add(id, new TextureEntry { Texture = texture, Slot = slot, UpdateCount = texture.updateCount, Resource = texture.GetNativeTexturePtr(), References = 1 });
            s_SlotTextures[slot] = id;
            return slot;
        }

        public static void ReleaseTexture(EntityId textureId, int frame)
        {
            if (!s_Textures.TryGetValue(textureId, out TextureEntry entry) || --entry.References > 0)
                return;
            Release(entry.Slot, frame);
            s_SlotTextures.Remove(entry.Slot);
            s_Textures.Remove(textureId);
        }

        public static bool TryGetTextureContent(int slot, out int content)
        {
            content = slot;
            if ((uint)slot < DefaultTextureCount)
                return true;
            if (!s_SlotTextures.TryGetValue(slot, out var id) || !s_Textures.TryGetValue(id, out TextureEntry entry) || !entry.Texture ||
                entry.Texture is RenderTexture)
                return false;
            content = HashCode.Combine(id, entry.UpdateCount, entry.Resource);
            return true;
        }

        public static bool AcquireMesh(Mesh mesh, int frame, out int[] vertexSlots, out int indexSlot)
        {
            vertexSlots = null;
            indexSlot = -1;
            if (!mesh || !IsAvailable)
                return false;
            var id = mesh.GetEntityId();
            if (!s_Meshes.TryGetValue(id, out MeshEntry entry))
            {
                entry = new MeshEntry { Mesh = mesh };
                entry.Valid = Register(entry, frame);
                s_Meshes.Add(id, entry);
            }
            entry.References++;
            vertexSlots = entry.VertexSlots;
            indexSlot = entry.IndexSlot;
            return entry.Valid;
        }

        public static void ReleaseMesh(EntityId meshId, int frame)
        {
            if (!s_Meshes.TryGetValue(meshId, out MeshEntry entry) || --entry.References > 0)
                return;
            ReleaseEntries(entry, frame);
            s_Meshes.Remove(meshId);
        }

        public static int AcquireBuffer(IntPtr buffer, uint size, int frame)
        {
            if (buffer == IntPtr.Zero || !IsAvailable)
                return -1;
            int slot = Allocate(frame);
            if (slot >= 0)
                s_Table.SetBuffer(slot, buffer, size);
            return slot;
        }

        public static void ReleaseBuffer(int slot, int frame) => Release(slot, frame);

        // Only a readable mesh can be rewritten from script. Unity replaces its buffers when it is next uploaded, so it is uploaded
        // here and registered again when the buffers or their size changed; the table would otherwise point at freed buffers.
        private static void RefreshMeshes(int frame)
        {
            s_ChangedMeshes.Clear();
            foreach (MeshEntry entry in s_Meshes.Values)
            {
                Mesh mesh = entry.Mesh;
                if (!mesh)
                    continue;
                // A mesh uploaded with markNoLongerReadable is compared once more: that upload may have replaced its buffers.
                bool readable = mesh.isReadable;
                if (!readable && !entry.Readable)
                    continue;
                entry.Readable = readable;
                if (readable)
                    mesh.UploadMeshData(false);
                bool changed = Size(mesh) != entry.Size || mesh.GetNativeIndexBufferPtr() != entry.IndexBuffer;
                for (int stream = 0; !changed && stream < mesh.vertexBufferCount && stream < entry.VertexBuffers.Length; stream++)
                    changed = mesh.GetNativeVertexBufferPtr(stream) != entry.VertexBuffers[stream];
                if (changed)
                    s_ChangedMeshes.Add(entry);
            }
            foreach (MeshEntry entry in s_ChangedMeshes)
            {
                ReleaseEntries(entry, frame);
                entry.Valid = Register(entry, frame);
            }
            // The scene's geometry records hold the slots.
            if (s_ChangedMeshes.Count > 0)
                Generation++;
        }

        private static int Size(Mesh mesh) => HashCode.Combine(mesh.vertexCount, mesh.vertexBufferCount, mesh.subMeshCount,
            mesh.indexFormat, mesh.vertexBufferCount > 0 ? mesh.GetVertexBufferStride(0) : 0);

        private static bool Register(MeshEntry entry, int frame)
        {
            Mesh mesh = entry.Mesh;
            if (mesh.isReadable)
                mesh.UploadMeshData(false);
            entry.Size = Size(mesh);
            entry.Readable = mesh.isReadable;
            entry.IndexBuffer = IntPtr.Zero;
            Array.Clear(entry.VertexBuffers, 0, entry.VertexBuffers.Length);
            int streams = mesh.vertexBufferCount;
            if (streams > entry.VertexSlots.Length || mesh.vertexCount == 0)
                return false;
            for (int stream = 0; stream < streams; stream++)
            {
                IntPtr buffer = mesh.GetNativeVertexBufferPtr(stream);
                if (buffer == IntPtr.Zero)
                    return false;
                int slot = Allocate(frame);
                if (slot < 0)
                    return false;
                entry.VertexSlots[stream] = slot;
                entry.VertexBuffers[stream] = buffer;
                s_Table.SetBuffer(slot, buffer, (uint)(mesh.vertexCount * mesh.GetVertexBufferStride(stream)));
            }
            IntPtr indices = mesh.GetNativeIndexBufferPtr();
            if (indices == IntPtr.Zero)
                return false;
            int indexSlot = Allocate(frame);
            if (indexSlot < 0)
                return false;
            entry.IndexSlot = indexSlot;
            entry.IndexBuffer = indices;
            s_Table.SetBuffer(indexSlot, indices, 0u);
            return true;
        }

        private static void ReleaseEntries(MeshEntry entry, int frame)
        {
            for (int i = 0; i < entry.VertexSlots.Length; i++)
            {
                if (entry.VertexSlots[i] >= 0)
                    Release(entry.VertexSlots[i], frame);
                entry.VertexSlots[i] = -1;
            }
            if (entry.IndexSlot >= 0)
                Release(entry.IndexSlot, frame);
            entry.IndexSlot = -1;
        }

        private static int Allocate(int frame)
        {
            if (s_Free.Count > 0)
                return s_Free.Pop();
            if (s_NextSlot < s_Capacity)
                return s_NextSlot++;
            if (!s_OverflowReported)
            {
                s_OverflowReported = true;
                IllusionLog.Warning($"Inline Ray Tracing: The scene resource table is full ({s_Capacity} entries); further resources fall back to the diagnostic surface inline.");
            }
            return -1;
        }

        private static void Release(int slot, int frame)
        {
#if UNITY_EDITOR
            if (Suspended)
                return;
#endif
            if (s_Table == null || slot < DefaultTextureCount)
                return;
            s_Table.Retire(slot);
            if (s_PendingSlots++ == 0)
                RenderPipelineManager.endContextRendering += Reclaim;
            s_Released.Add(slot);
        }

        private static void Reclaim(ScriptableRenderContext context, List<Camera> cameras)
        {
            while (s_Pending.Count > 0 && s_Pending.Peek().Mark.Passed)
            {
                foreach (int slot in s_Pending.Dequeue().Slots)
                {
                    s_Table.Clear(slot);
                    s_Free.Push(slot);
                    s_PendingSlots--;
                }
            }
            if (s_Released.Count > 0)
            {
                s_Pending.Enqueue((s_Released.ToArray(), PathTracingGpuSync.Mark()));
                s_Released.Clear();
            }
            if (s_PendingSlots == 0)
                RenderPipelineManager.endContextRendering -= Reclaim;
        }

        private static bool SetTexture(int slot, Texture texture)
        {
            IntPtr resource = texture.GetNativeTexturePtr();
            if (resource == IntPtr.Zero)
                return false;
            s_Table.SetTexture(slot, resource, DxgiFormat(texture.graphicsFormat));
            return true;
        }

        private static int DxgiFormat(GraphicsFormat format)
        {
            return format switch
            {
                GraphicsFormat.R8G8B8A8_UNorm => 28,
                GraphicsFormat.R8G8B8A8_SRGB => 29,
                GraphicsFormat.B8G8R8A8_UNorm => 87,
                GraphicsFormat.B8G8R8A8_SRGB => 91,
                GraphicsFormat.RGBA_DXT1_UNorm => 71,
                GraphicsFormat.RGBA_DXT1_SRGB => 72,
                GraphicsFormat.RGBA_DXT3_UNorm => 74,
                GraphicsFormat.RGBA_DXT3_SRGB => 75,
                GraphicsFormat.RGBA_DXT5_UNorm => 77,
                GraphicsFormat.RGBA_DXT5_SRGB => 78,
                GraphicsFormat.R_BC4_UNorm => 80,
                GraphicsFormat.R_BC4_SNorm => 81,
                GraphicsFormat.RG_BC5_UNorm => 83,
                GraphicsFormat.RG_BC5_SNorm => 84,
                GraphicsFormat.RGB_BC6H_UFloat => 95,
                GraphicsFormat.RGB_BC6H_SFloat => 96,
                GraphicsFormat.RGBA_BC7_UNorm => 98,
                GraphicsFormat.RGBA_BC7_SRGB => 99,
                GraphicsFormat.R16G16B16A16_SFloat => 10,
                GraphicsFormat.R16G16B16A16_UNorm => 11,
                GraphicsFormat.R32G32B32A32_SFloat => 2,
                GraphicsFormat.R8_UNorm => 61,
                GraphicsFormat.R8G8_UNorm => 49,
                GraphicsFormat.R16_UNorm => 56,
                GraphicsFormat.R16_SFloat => 54,
                GraphicsFormat.R16G16_SFloat => 34,
                GraphicsFormat.R16G16_UNorm => 35,
                GraphicsFormat.R32_SFloat => 41,
                GraphicsFormat.R32G32_SFloat => 16,
                GraphicsFormat.B10G11R11_UFloatPack32 => 26,
                GraphicsFormat.A2B10G10R10_UNormPack32 => 24,
                GraphicsFormat.E5B9G9R9_UFloatPack32 => 67,
                _ => 0
            };
        }

        public static int TextureCount => s_Textures.Count;

        public static int MeshCount => s_Meshes.Count;

        public static int UsedSlots => s_NextSlot - s_Free.Count - s_PendingSlots;
    }
}

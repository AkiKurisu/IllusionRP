using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Illusion.Rendering.PathTracing
{
    internal struct PathTracingMaterialSlot
    {
        public (EntityId Material, EntityId Renderer, int Slot) Key;
        public uint IndexStart;
        public PathTracingMaterialData Data;
    }

    internal struct PathTracingEmissiveSubMesh
    {
        public int SubMesh;
        public int IndexStart;
        public int IndexCount;
        public int BaseVertex;
        public Vector4 Emission;
        public Texture Texture;
        public Vector4 BaseMapST;
        public int TargetIndex;
    }

    internal sealed class PathTracingRendererRecord
    {
        public PathTracingRendererRecord(Renderer renderer)
        {
            Renderer = renderer;
            RendererId = renderer.GetEntityId();
        }

        public Renderer Renderer { get; }

        public EntityId RendererId { get; }

        public Mesh Mesh;

        // Sub-mesh of Mesh that material slot 0 draws: a statically batched renderer draws a range of the combined mesh.
        public int FirstSubMesh;

        public static int FirstSubMeshOf(Renderer renderer) =>
            renderer is MeshRenderer { isPartOfStaticBatch: true } meshRenderer ? meshRenderer.subMeshStartIndex : 0;

        public EntityId MeshId;

        public EntityId ScatteringGroup;

        public uint RenderingLayers;

        public int Hash;

        public bool Dirty = true;

        public readonly List<Material> Materials = new();

        public readonly List<EntityId> MaterialIds = new();

        public readonly List<PathTracingCulledSubMesh> CulledSubMeshes = new();

        public readonly List<PathTracingMaterialSlot> MaterialSlots = new();

        public readonly List<PathTracingEmissiveSubMesh> EmissiveSubMeshes = new();
    }

    internal sealed class PathTracingRendererReader
    {
        private const int MaxCulledSubMeshCount = 0xFF;

        private static readonly int CullModeId = Shader.PropertyToID("_CullMode");

        private static readonly int CullId = Shader.PropertyToID("_Cull");

        private static readonly HashSet<EntityId> ReportedShaders = new();

        private readonly HashSet<EntityId> _checkedMaterials = new();

        private readonly MaterialPropertyBlock _rendererBlock = new();

        private readonly MaterialPropertyBlock _slotBlock = new();

        public bool Read(PathTracingRendererRecord record)
        {
            var renderer = record.Renderer;
            var materials = record.Materials;
            renderer.GetSharedMaterials(materials);
            renderer.GetPropertyBlock(_rendererBlock);
            var mesh = renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh
                : renderer.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
            var group = renderer.GetComponentInParent<PathTracingScatteringGroup>();
            record.Mesh = mesh;
            record.FirstSubMesh = PathTracingRendererRecord.FirstSubMeshOf(renderer);
            var scatteringGroup = group ? group.GetEntityId() : record.RendererId;
            record.RenderingLayers = renderer.renderingLayerMask;
            record.CulledSubMeshes.Clear();
            record.MaterialSlots.Clear();
            record.EmissiveSubMeshes.Clear();

            bool hasBlock = renderer.HasPropertyBlock();
            int hash = HashCode.Combine(mesh ? mesh.GetEntityId() : EntityId.None, record.FirstSubMesh, scatteringGroup, record.RenderingLayers,
                renderer.shadowCastingMode, materials.Count);
            for (int slot = 0; slot < materials.Count; slot++)
            {
                var material = materials[slot];
                hash = HashCode.Combine(hash, material ? material.GetEntityId() : EntityId.None);
                if (!material || !mesh)
                    continue;
                renderer.GetPropertyBlock(_slotBlock, slot);
                var block = _slotBlock.isEmpty ? _rendererBlock : _slotBlock;
                if (hasBlock)
                    hash = HashCode.Combine(hash, HashBlock(material, _rendererBlock), HashBlock(material, _slotBlock));
                if (record.FirstSubMesh + slot < mesh.subMeshCount)
                {
                    ReportMissingPass(material);
                    uint indexStart = (uint)mesh.GetSubMesh(record.FirstSubMesh + slot).indexStart;
                    var key = (material.GetEntityId(), block.isEmpty ? EntityId.None : record.RendererId, _slotBlock.isEmpty ? -1 : slot);
                    var data = PathTracingMaterialTable.ReadMaterial(material, block);
                    record.MaterialSlots.Add(new PathTracingMaterialSlot { Key = key, IndexStart = indexStart, Data = data });
                    hash = HashCode.Combine(hash, key, indexStart, data.IoR, data.AttenuationColor, data.AttenuationDistance, data.Flags);
                    uint faces = slot < MaxCulledSubMeshCount ? CulledFaces(material) : 0u;
                    if (faces != 0u)
                    {
                        record.CulledSubMeshes.Add(new PathTracingCulledSubMesh { IndexStart = indexStart, Faces = faces });
                        hash = HashCode.Combine(hash, faces);
                    }
                }
                if (PathTracingEmissiveTable.TryReadSubMesh(renderer, mesh, material, block, slot, record.FirstSubMesh, out var emissive))
                {
                    record.EmissiveSubMeshes.Add(emissive);
                    hash = HashCode.Combine(hash, emissive.SubMesh, emissive.IndexStart, emissive.IndexCount, emissive.BaseVertex);
                    hash = HashCode.Combine(hash, emissive.Emission, emissive.Texture ? emissive.Texture.GetEntityId() : EntityId.None,
                        emissive.BaseMapST, emissive.TargetIndex);
                }
            }
            bool changed = hash != record.Hash || scatteringGroup != record.ScatteringGroup;
            record.ScatteringGroup = scatteringGroup;
            record.Hash = hash;
            record.Dirty = false;
            return changed;
        }

        private static uint CulledFaces(Material material)
        {
            float mode;
            if (material.HasProperty(CullModeId))
                mode = material.GetFloat(CullModeId);
            else if (material.HasProperty(CullId))
                mode = material.GetFloat(CullId);
            else
                return 0u;
            return (CullMode)(int)mode switch
            {
                CullMode.Back => 1u,
                CullMode.Front => 2u,
                _ => 0u
            };
        }

        private void ReportMissingPass(Material material)
        {
            if (!_checkedMaterials.Add(material.GetEntityId()) || !material.shader
                || PathTracingRuntimeMaterials.Find(material) >= 0
                || PathTracingPass.HasMaterialPass(material) || !ReportedShaders.Add(material.shader.GetEntityId()))
                return;
            IllusionLog.Warning($"Path Tracing: Shader '{material.shader.name}' has no {PathTracingPass.MaterialPassName} pass and renders as a diagnostic surface.", material);
        }

        private static int HashBlock(Material material, MaterialPropertyBlock block)
        {
            if (block.isEmpty)
                return 0;

            var shader = material.shader;
            int hash = 0;
            int count = shader.GetPropertyCount();
            for (int i = 0; i < count; i++)
            {
                int id = shader.GetPropertyNameId(i);
                switch (shader.GetPropertyType(i))
                {
                    case ShaderPropertyType.Color:
                    case ShaderPropertyType.Vector:
                        hash = HashCode.Combine(hash, block.GetVector(id));
                        break;
                    case ShaderPropertyType.Float:
                    case ShaderPropertyType.Range:
                        hash = HashCode.Combine(hash, block.GetFloat(id));
                        break;
                    case ShaderPropertyType.Int:
                        hash = HashCode.Combine(hash, block.GetInteger(id));
                        break;
                    case ShaderPropertyType.Texture:
                        var texture = block.GetTexture(id);
                        hash = HashCode.Combine(hash, texture ? texture.GetEntityId() : EntityId.None);
                        break;
                }
            }
            return hash;
        }
    }
}

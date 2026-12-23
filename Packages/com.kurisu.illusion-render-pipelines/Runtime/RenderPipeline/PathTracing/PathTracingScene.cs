using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Illusion.Rendering.PathTracing
{
    internal sealed class PathTracingScene : IDisposable
    {
        private const int AlphaTestQueueMin = (int)RenderQueue.AlphaTest;

        private const int TransparentQueueMin = (int)RenderQueue.GeometryLast + 1;

        private readonly RayTracingAccelerationStructure _accelerationStructure;

        private readonly RayTracingInstanceCullingTest[] _instanceTests = new RayTracingInstanceCullingTest[3];

        private int _updatedFrame = -1;

        private readonly PathTracingInstanceTable _instances = new();

        public RayTracingAccelerationStructure AccelerationStructure => _accelerationStructure;

        public PathTracingInstanceTable Instances => _instances;

        public int SceneHash { get; private set; }

        public bool TransformsChanged { get; private set; }
        private int _transformHash;

        // Builds the TLAS where Unity has no ray tracing: Vulkan, through Illusion.RenderPipelines.PathTracing.Vulkan.
        internal interface IExternalBuilder
        {
            bool IsAvailable { get; }
            // inline: where the deformed vertices of skinned renderers are.
            void Build(CommandBuffer cmd, PathTracingInstanceTable instances, int layerMask, LODParameters lod, PathTracingInlineScene inline);

            // A scene of exactly these records, for bakes: instance i is records[i] at transforms[i] with every sub-mesh of its
            // materials, visible to every ray mask.
            void Build(CommandBuffer cmd, IReadOnlyList<PathTracingRendererRecord> records, IReadOnlyList<Matrix4x4> transforms);
        }

        internal static IExternalBuilder ExternalBuilder;

        // The builder holds one scene: whoever built it last. Null after a bake's.
        internal static object ExternalSceneOwner;

        // The camera the scene was last updated for, for the external builder's LOD selection.
        public LODParameters LodParameters { get; private set; }

        internal static bool UsesVulkanPlugin => ExternalBuilder?.IsAvailable ?? false;

        public int LayerMask { get; private set; }

        public PathTracingScene()
        {
            if (UsesVulkanPlugin)
                return;
            var settings = new RayTracingAccelerationStructure.Settings(
                RayTracingAccelerationStructure.ManagementMode.Manual,
                RayTracingAccelerationStructure.RayTracingModeMask.Everything, -1);
            _accelerationStructure = new RayTracingAccelerationStructure(settings);
        }

        public bool Update(Camera camera, int layerMask)
        {
            if (_updatedFrame == PathTracingFrame.Index)
                return false;
            _updatedFrame = PathTracingFrame.Index;
            LayerMask = layerMask;
            if (_accelerationStructure == null)
            {
                LodParameters = new LODParameters
                {
                    cameraPosition = camera.transform.position,
                    fieldOfView = camera.fieldOfView,
                    isOrthographic = camera.orthographic,
                    orthoSize = camera.orthographicSize,
                    cameraPixelHeight = camera.pixelHeight
                };
                _instances.Update(null, layerMask);
                if (_instances.Changed)
                    _instances.Upload();
                SceneHash = HashCode.Combine(_instances.Hash, _instances.Version);
                // No RTAS to report moved instances, so compare the renderers' transforms ourselves.
                var transforms = new HashCode();
                foreach (var renderer in _instances.Renderers)
                    if (renderer) transforms.Add(renderer.localToWorldMatrix);
                int transformHash = transforms.ToHashCode();
                TransformsChanged = transformHash != _transformHash;
                _transformHash = transformHash;
                return true;
            }

            _accelerationStructure.ClearInstances();

            _instanceTests[0] = InstanceTest(layerMask, 1 << (int)ShadowCastingMode.Off, PathTracingInstanceTable.SceneMask);
            _instanceTests[1] = InstanceTest(layerMask, (1 << (int)ShadowCastingMode.On) | (1 << (int)ShadowCastingMode.TwoSided),
                PathTracingInstanceTable.SceneMask | PathTracingInstanceTable.ShadowMask);
            _instanceTests[2] = InstanceTest(layerMask, 1 << (int)ShadowCastingMode.ShadowsOnly, PathTracingInstanceTable.ShadowMask);

            var config = new RayTracingInstanceCullingConfig
            {
                flags = RayTracingInstanceCullingFlags.EnableLODCulling,
                instanceTests = _instanceTests,
                // @IllusionRP: ASE can enable alpha testing through defines instead of material keywords.
                subMeshFlagsConfig = new RayTracingSubMeshFlagsConfig
                {
                    opaqueMaterials = RayTracingSubMeshFlags.Enabled | RayTracingSubMeshFlags.ClosestHitOnly,
                    alphaTestedMaterials = RayTracingSubMeshFlags.Enabled | RayTracingSubMeshFlags.UniqueAnyHitCalls,
                    transparentMaterials = RayTracingSubMeshFlags.Enabled | RayTracingSubMeshFlags.UniqueAnyHitCalls
                },
                alphaTestedMaterialConfig = new RayTracingInstanceMaterialConfig
                {
                    renderQueueLowerBound = AlphaTestQueueMin,
                    renderQueueUpperBound = TransparentQueueMin - 1,
                    optionalShaderKeywords = new[] { "_ALPHATEST_ON", "GEOM_TYPE_FROND", "GEOM_TYPE_LEAF" }
                },
                transparentMaterialConfig = new RayTracingInstanceMaterialConfig
                {
                    renderQueueLowerBound = TransparentQueueMin,
                    renderQueueUpperBound = (int)RenderQueue.Overlay,
                    optionalShaderKeywords = new[] { "_SURFACE_TYPE_TRANSPARENT" }
                },
                triangleCullingConfig = new RayTracingInstanceTriangleCullingConfig
                {
                    optionalDoubleSidedShaderKeywords = Array.Empty<string>(),
                    frontTriangleCounterClockwise = false,
                    checkDoubleSidedGIMaterial = false,
                    forceDoubleSided = true
                },
                lodParameters = new LODParameters
                {
                    cameraPosition = camera.transform.position,
                    fieldOfView = camera.fieldOfView,
                    isOrthographic = camera.orthographic,
                    orthoSize = camera.orthographicSize,
                    cameraPixelHeight = camera.pixelHeight
                }
            };

            var results = _accelerationStructure.CullInstances(ref config);
            _instances.Update(_accelerationStructure, layerMask);
            if (_instances.Changed)
                _instances.Upload();
            SceneHash = HashCode.Combine(_instances.Hash, _instances.Version);
            TransformsChanged = results.transformsChanged;
            return true;
        }

        private static RayTracingInstanceCullingTest InstanceTest(int layerMask, int shadowCastingModes, uint instanceMask)
        {
            return new RayTracingInstanceCullingTest
            {
                allowOpaqueMaterials = true,
                allowAlphaTestedMaterials = true,
                allowTransparentMaterials = true,
                allowVisualEffects = false,
                layerMask = layerMask,
                shadowCastingModeMask = shadowCastingModes,
                instanceMask = instanceMask
            };
        }

        public void Dispose()
        {
            _accelerationStructure?.Dispose();
            _instances.Dispose();
        }
    }
}

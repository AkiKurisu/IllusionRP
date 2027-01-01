using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;

namespace Illusion.Rendering
{
    internal struct RayTracedGIDenoiserInputs
    {
        public RTHandle ViewZ;
        public RTHandle NormalRoughness;
        public RTHandle MotionVectors;
        public bool ScreenMotion;
        public RTHandle Diffuse;
        public RTHandle Output;
        public RTHandle Specular;
        public RTHandle SpecularOutput;
        public Matrix4x4 WorldToView;
        public Matrix4x4 ViewToClip;
        public Vector2 Jitter;
        public int Width;
        public int Height;
        public float DenoisingRange;
        public RayTracedGIDenoiser Denoiser;
        public bool Checkerboard;
        public uint FrameIndex;
        public int FrameDataCapacity;
    }

    internal interface IRayTracedGIDenoiser : IDisposable
    {
        bool IsAvailable { get; }

        void Record(RenderGraph renderGraph, Camera camera, in RayTracedGIDenoiserInputs inputs, bool resetHistory);

        void Release(EntityId cameraId, bool gpuCompleted = false);
    }

    internal static class RayTracedGIDenoiserLoader
    {
        private static Func<IRayTracedGIDenoiser> _factory;

        internal static void Register(Func<IRayTracedGIDenoiser> factory) => _factory = factory;

        public static IRayTracedGIDenoiser Create() => _factory?.Invoke();
    }
}

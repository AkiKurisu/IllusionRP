using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Illusion.Rendering.PathTracing
{
    [Serializable]
    public sealed class PathTracingInlineProgram
    {
        public ComputeShader Compute;
        public TextAsset RayGenSer;
        public TextAsset Coverage;
        public MaterialModule[] Materials = Array.Empty<MaterialModule>();

        [Serializable]
        public sealed class MaterialModule
        {
            public TextAsset Code;
            public string ClosestHit;
        }
    }

    internal interface IPathTracingInlineDispatch : IDisposable
    {
        bool IsAvailable { get; }
        ulong GetDispatchCount(out int status);
        void Bind(CommandBuffer commandBuffer);
    }

    internal interface IPathTracingInlineSizedDispatch : IPathTracingInlineDispatch
    {
        void Bind(CommandBuffer commandBuffer, int width, int height);
    }

    internal static class PathTracingInlineDispatchBackend
    {
        internal static Func<PathTracingInlineProgram, IPathTracingInlineDispatch> Factory { get; private set; }
        internal static void Register(Func<PathTracingInlineProgram, IPathTracingInlineDispatch> factory) => Factory = factory;
    }

    internal enum PathTracingInlineReadiness
    {
        Ready,
        // Never built: its first dispatches start the build and draw nothing.
        Unbuilt,
        Building
    }

    internal static class PathTracingInlineBuildProgress
    {
#if UNITY_EDITOR
        private static readonly HashSet<PathTracingInlineDispatcher> Building = new();
        private static int _id = -1;
        private static int _total;
        private static bool _redrawQueued;

        static PathTracingInlineBuildProgress()
        {
            AssemblyReloadEvents.beforeAssemblyReload += () =>
            {
                if (_id >= 0) Progress.Remove(_id);
            };
        }
#endif

        [System.Diagnostics.Conditional("UNITY_EDITOR")]
        public static void Report(PathTracingInlineDispatcher dispatcher, PathTracingInlineReadiness readiness)
        {
#if UNITY_EDITOR
            // Edit Mode views only redraw on changes, so keep them drawing until the pipelines exist.
            if (readiness != PathTracingInlineReadiness.Ready && !Application.isPlaying && !_redrawQueued)
            {
                _redrawQueued = true;
                EditorApplication.update += Redraw;
            }
            bool building = readiness == PathTracingInlineReadiness.Building;
            if (!(building ? Building.Add(dispatcher) : Building.Remove(dispatcher))) return;
            if (building) _total++;
            if (Building.Count == 0)
            {
                if (_id >= 0) Progress.Finish(_id);
                _id = -1;
                _total = 0;
                EditorApplication.update -= Poll;
                return;
            }
            if (_id < 0)
            {
                _id = Progress.Start("Building Ray Tracing Pipelines");
                EditorApplication.update += Poll;
            }
            Progress.Report(_id, _total - Building.Count, _total, $"{Building.Count} of {_total} remaining");
#endif
        }

#if UNITY_EDITOR
        // A dispatcher that stops rendering mid-build is no longer prepared by its pass.
        private static void Poll()
        {
            foreach (var dispatcher in new List<PathTracingInlineDispatcher>(Building))
            {
                try
                {
                    dispatcher.Prepare();
                }
                catch (Exception)
                {
                    Report(dispatcher, PathTracingInlineReadiness.Unbuilt);
                }
            }
        }

        private static void Redraw()
        {
            EditorApplication.update -= Redraw;
            _redrawQueued = false;
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }
#endif
    }

    internal sealed class PathTracingInlineDispatcher : IDisposable
    {
        private const int PendingStatus = unchecked((int)0x8000000A);
        private PathTracingInlineProgram _program;
        private int _moduleRevision;
        private IPathTracingInlineDispatch _backend;
        private Exception _failure;
        private GraphicsBuffer _extension;
        private static readonly int ExtensionId = Shader.PropertyToID("_PathTracingInlineExtension");

        public void SetProgram(PathTracingInlineProgram program)
        {
            int revision = program?.Materials.Length > 0 ? PathTracingRuntimeMaterials.Revision : 0;
            if (_program != program || _moduleRevision != revision)
            {
                Dispose();
                _moduleRevision = revision;
                _program = program;
            }
            if (program?.Compute == null || !program.Compute.IsSupported(0))
                throw new InvalidOperationException("Inline RayGen binding carrier is missing or unsupported. Regenerate inline programs.");
        }

        public PathTracingShaderTarget Target => new(_program.Compute, 0);

        public ulong GetDispatchCount(out int status)
        {
            status = 1;
            return _backend != null ? _backend.GetDispatchCount(out status) : 0;
        }

        public static PathTracingInlineReadiness Max(PathTracingInlineReadiness a, PathTracingInlineReadiness b)
        {
            return a > b ? a : b;
        }

        public void Dispatch(CommandBuffer cmd, int width, int height)
        {
            var backend = Backend();
            _extension ??= new GraphicsBuffer(GraphicsBuffer.Target.Structured, 64, 256);
            cmd.SetComputeBufferParam(_program.Compute, 0, ExtensionId, _extension);
            if (backend is IPathTracingInlineSizedDispatch sized) sized.Bind(cmd, width, height);
            else backend.Bind(cmd);
            cmd.DispatchCompute(_program.Compute, 0, (width + 7) / 8, (height + 3) / 4, 1);
        }

        public PathTracingInlineReadiness Prepare()
        {
            Backend().GetDispatchCount(out int status);
            var readiness = status == PendingStatus ? PathTracingInlineReadiness.Building
                : status == 1 ? PathTracingInlineReadiness.Unbuilt : PathTracingInlineReadiness.Ready;
            PathTracingInlineBuildProgress.Report(this, readiness);
            if (status < 0 && status != PendingStatus)
                throw new InvalidOperationException($"Inline RayGen '{_program.Compute.name}' dispatch failed (0x{status:X8}).");
            return readiness;
        }

        private IPathTracingInlineDispatch Backend()
        {
            var factory = PathTracingInlineDispatchBackend.Factory;
            string name = _program?.Compute ? _program.Compute.name : "unassigned";
            if (factory == null) throw new InvalidOperationException($"Inline RayGen '{name}' requires the UnityRHI backend.");
            if (_backend == null)
            {
                if (_failure != null) throw _failure;
                if (!_program?.RayGenSer || _program.RayGenSer.bytes.Length == 0 || !_program.Coverage)
                    throw new InvalidOperationException($"Inline RayGen '{name}' bytecode is missing.");
                try { _backend = factory(_program); }
                catch (Exception e)
                {
                    _failure = new InvalidOperationException($"Inline RayGen '{name}' initialization failed.", e);
                    throw _failure;
                }
            }
            if (_backend is not { IsAvailable: true })
                throw new InvalidOperationException($"Inline RayGen '{name}' is unavailable.");
            return _backend;
        }

        public void Dispose()
        {
            PathTracingInlineBuildProgress.Report(this, PathTracingInlineReadiness.Ready);
            _backend?.Dispose();
            _backend = null;
            _failure = null;
            _extension?.Dispose();
            _extension = null;
            _program = null;
        }
    }
}

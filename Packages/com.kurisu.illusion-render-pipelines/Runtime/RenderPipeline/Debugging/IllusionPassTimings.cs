using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Illusion.Rendering
{
    internal sealed class IllusionPassTimings : IDisposable
    {
        private const double AveragingWindowSeconds = 1.0;
        private const double IdleTimeoutSeconds = 1.0;
        private const float NanosecondsToMilliseconds = 1e-6f;

        internal sealed class PassGroup
        {
            public readonly string DisplayName;
            public readonly PassEntry[] Entries;

            public PassGroup(string displayName, params PassEntry[] entries)
            {
                DisplayName = displayName;
                Entries = entries;
            }
        }

        internal sealed class PassEntry
        {
            public readonly string DisplayName;
            public readonly string SamplerName;
            public Recorder Recorder;

            public float LastCpuMs;
            public float LastGpuMs;
            public float PeakGpuMs;

            public float DisplayCpuMs;
            public float DisplayGpuMs;
            public float DisplayGpuMaxMs;
            public bool DisplayActive;

            internal float WindowCpuSum;
            internal float WindowGpuSum;
            internal float WindowGpuMax;
            internal bool WindowActive;

            public PassEntry(string samplerName, string displayName = null)
            {
                SamplerName = samplerName;
                DisplayName = displayName ?? samplerName;
            }

            public void ResetWindow()
            {
                WindowCpuSum = 0f;
                WindowGpuSum = 0f;
                WindowGpuMax = 0f;
                WindowActive = false;
            }

            public void ResetAll()
            {
                LastCpuMs = 0f;
                LastGpuMs = 0f;
                PeakGpuMs = 0f;
                DisplayCpuMs = 0f;
                DisplayGpuMs = 0f;
                DisplayGpuMaxMs = 0f;
                DisplayActive = false;
                ResetWindow();
            }
        }

        internal struct MetricStats
        {
            public float DisplayAvg;
            public float DisplayMin;
            public float DisplayMax;

            private float _windowSum;
            private float _windowMin;
            private float _windowMax;
            private int _windowSamples;

            public void Sample(float value, bool hasCompletedWindow)
            {
                if (value <= 0f)
                    return;

                _windowSum += value;
                _windowMin = _windowSamples == 0 ? value : Mathf.Min(_windowMin, value);
                _windowMax = _windowSamples == 0 ? value : Mathf.Max(_windowMax, value);
                _windowSamples++;

                if (!hasCompletedWindow)
                {
                    DisplayAvg = _windowSum / _windowSamples;
                    DisplayMin = _windowMin;
                    DisplayMax = _windowMax;
                }
            }

            public void CommitWindow()
            {
                if (_windowSamples > 0)
                {
                    DisplayAvg = _windowSum / _windowSamples;
                    DisplayMin = _windowMin;
                    DisplayMax = _windowMax;
                }
                else
                {
                    DisplayAvg = 0f;
                    DisplayMin = 0f;
                    DisplayMax = 0f;
                }

                _windowSum = 0f;
                _windowMin = 0f;
                _windowMax = 0f;
                _windowSamples = 0;
            }

            public void Reset()
            {
                DisplayAvg = 0f;
                DisplayMin = 0f;
                DisplayMax = 0f;
                _windowSum = 0f;
                _windowMin = 0f;
                _windowMax = 0f;
                _windowSamples = 0;
            }
        }

        public bool AverageOverOneSecond { get; set; } = true;
        public bool HideInactivePasses { get; set; } = true;

        public PassGroup[] Groups { get; }

        public MetricStats FpsStats;
        public MetricStats FrameTimeStats;
        public MetricStats CpuMainThreadStats;
        public MetricStats CpuRenderThreadStats;
        public MetricStats RenderGraphGpuStats;
#if !UNITY_EDITOR
        public MetricStats GpuFrameStats;
#endif
        public MetricStats TrackedPassesGpuStats;

        private readonly PassEntry[] _allEntries;
        private readonly FrameTiming[] _frameTimingBuffer = new FrameTiming[1];
        private Recorder _renderGraphRecorder;

        private bool _recordersInitialized;
        private bool _isRecording;
        private bool _disposed;
        private bool _hasCompletedWindow;
        private double _lastVisibleTime;
        private double _windowStartTime;
        private double _lastSampleTime;
        private int _windowFrames;
        private int _lastSampledFrame = -1;

        public IllusionPassTimings()
        {
            Groups = BuildGroups();
            int total = 0;
            for (int i = 0; i < Groups.Length; i++)
                total += Groups[i].Entries.Length;

            _allEntries = new PassEntry[total];
            int index = 0;
            for (int i = 0; i < Groups.Length; i++)
            {
                var entries = Groups[i].Entries;
                for (int j = 0; j < entries.Length; j++)
                    _allEntries[index++] = entries[j];
            }
        }

        public void MarkPanelVisible()
        {
            if (_disposed)
                return;

            _lastVisibleTime = Time.realtimeSinceStartupAsDouble;
            if (!_isRecording)
                StartRecording();
        }

        public void ResetStats()
        {
            FpsStats.Reset();
            FrameTimeStats.Reset();
            CpuMainThreadStats.Reset();
            CpuRenderThreadStats.Reset();
            RenderGraphGpuStats.Reset();
#if !UNITY_EDITOR
            GpuFrameStats.Reset();
#endif
            TrackedPassesGpuStats.Reset();

            for (int i = 0; i < _allEntries.Length; i++)
                _allEntries[i].ResetAll();

            _windowStartTime = Time.realtimeSinceStartupAsDouble;
            _lastSampleTime = 0.0;
            _windowFrames = 0;
            _hasCompletedWindow = false;
            _lastSampledFrame = -1;
        }

        public bool IsGroupHidden(PassGroup group)
        {
            if (!HideInactivePasses)
                return false;

            for (int i = 0; i < group.Entries.Length; i++)
            {
                if (group.Entries[i].DisplayActive)
                    return false;
            }

            return true;
        }

        public bool IsEntryHidden(PassEntry entry)
        {
            return HideInactivePasses && !entry.DisplayActive;
        }

        public float GetCpuMs(PassEntry entry)
        {
            MarkPanelVisible();
            return AverageOverOneSecond ? entry.DisplayCpuMs : entry.LastCpuMs;
        }

        public float GetGpuMs(PassEntry entry)
        {
            MarkPanelVisible();
            return AverageOverOneSecond ? entry.DisplayGpuMs : entry.LastGpuMs;
        }

        public float GetGpuMaxMs(PassEntry entry)
        {
            MarkPanelVisible();
            return AverageOverOneSecond ? entry.DisplayGpuMaxMs : entry.PeakGpuMs;
        }

        public void Dispose()
        {
            _disposed = true;
            StopRecording();
        }

        private void StartRecording()
        {
            EnsureRecorders();
            EnsureRenderGraphRecorderEnabled();
            for (int i = 0; i < _allEntries.Length; i++)
            {
                var recorder = _allEntries[i].Recorder;
                if (recorder != null)
                    recorder.enabled = true;
            }

            ResetStats();
            _isRecording = true;

            RenderPipelineManager.beginContextRendering += OnBeginContextRendering;
            DebugManager.windowStateChanged += OnWindowStateChanged;
#if UNITY_EDITOR
            EditorApplication.update += OnEditorUpdate;
#endif
        }

        private void StopRecording()
        {
            if (!_isRecording)
                return;

            _isRecording = false;
            RenderPipelineManager.beginContextRendering -= OnBeginContextRendering;
            DebugManager.windowStateChanged -= OnWindowStateChanged;
#if UNITY_EDITOR
            EditorApplication.update -= OnEditorUpdate;
#endif

            if (_renderGraphRecorder != null)
                _renderGraphRecorder.enabled = false;

            for (int i = 0; i < _allEntries.Length; i++)
            {
                var recorder = _allEntries[i].Recorder;
                if (recorder != null)
                    recorder.enabled = false;
            }
        }

        private void EnsureRecorders()
        {
            if (_recordersInitialized)
                return;

            _recordersInitialized = true;
            for (int i = 0; i < _allEntries.Length; i++)
            {
                var entry = _allEntries[i];
                var recorder = CustomSampler.Create(entry.SamplerName, true)?.GetRecorder();
                if (recorder != null && recorder.isValid)
                    entry.Recorder = recorder;
            }
        }

        private void EnsureRenderGraphRecorderEnabled()
        {
            if (_renderGraphRecorder == null)
            {
                var recorder = Recorder.Get("ExecuteRenderGraph");
                if (recorder == null || !recorder.isValid)
                    return;

                _renderGraphRecorder = recorder;
            }

            if (!_renderGraphRecorder.enabled)
                _renderGraphRecorder.enabled = true;
        }

        private void OnWindowStateChanged(DebugManager.UIMode mode, bool open)
        {
            if (!open && !DebugManager.instance.isAnyDebugUIActive)
                StopRecording();
        }

#if UNITY_EDITOR
        private void OnEditorUpdate()
        {
            if (ShouldStopRecording(Time.realtimeSinceStartupAsDouble))
                StopRecording();
        }
#endif

        private bool ShouldStopRecording(double now)
        {
            return !DebugManager.instance.isAnyDebugUIActive || now - _lastVisibleTime > IdleTimeoutSeconds;
        }

        private void OnBeginContextRendering(ScriptableRenderContext context, List<Camera> cameras)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (ShouldStopRecording(now))
            {
                StopRecording();
                return;
            }

            if (cameras.Count == 0)
                return;

            if (Application.isPlaying)
            {
                int frame = Time.frameCount;
                if (frame == _lastSampledFrame)
                    return;
                _lastSampledFrame = frame;
            }

            SampleFrame(now);
        }

        private void SampleFrame(double now)
        {
            float wallDeltaMs = _lastSampleTime > 0.0 ? (float)((now - _lastSampleTime) * 1000.0) : 0f;
            _lastSampleTime = now;

            FrameTimingManager.CaptureFrameTimings();
            uint timingCount = FrameTimingManager.GetLatestTimings(1, _frameTimingBuffer);

            float cpuFrameMs = 0f;
            float cpuMainMs = 0f;
            float cpuRenderMs = 0f;
#if !UNITY_EDITOR
            float gpuFrameMs = 0f;
#endif
            if (timingCount > 0)
            {
                var timing = _frameTimingBuffer[0];
                cpuFrameMs = (float)timing.cpuFrameTime;
                cpuMainMs = (float)timing.cpuMainThreadFrameTime;
                cpuRenderMs = (float)timing.cpuRenderThreadFrameTime;
#if !UNITY_EDITOR
                gpuFrameMs = (float)timing.gpuFrameTime;
#endif
            }

            if (cpuFrameMs <= 0f && wallDeltaMs > 0f && wallDeltaMs < 5000f)
                cpuFrameMs = wallDeltaMs;

            float fps = cpuFrameMs > 0f ? 1000f / cpuFrameMs : 0f;

            _windowFrames++;
            float trackedGpuSumMs = 0f;

            for (int i = 0; i < _allEntries.Length; i++)
            {
                var entry = _allEntries[i];
                var recorder = entry.Recorder;
                if (recorder == null || !recorder.enabled)
                    continue;

                int cpuCount = recorder.sampleBlockCount;
                int gpuCount = recorder.gpuSampleBlockCount;
                float cpuMs = cpuCount > 0 ? recorder.elapsedNanoseconds * NanosecondsToMilliseconds : 0f;
                float gpuMs = gpuCount > 0 ? recorder.gpuElapsedNanoseconds * NanosecondsToMilliseconds : 0f;
                bool active = cpuCount > 0 || gpuCount > 0;

                entry.LastCpuMs = cpuMs;
                entry.LastGpuMs = gpuMs;
                if (gpuMs > entry.PeakGpuMs)
                    entry.PeakGpuMs = gpuMs;

                entry.WindowCpuSum += cpuMs;
                entry.WindowGpuSum += gpuMs;
                if (gpuMs > entry.WindowGpuMax)
                    entry.WindowGpuMax = gpuMs;
                if (active)
                    entry.WindowActive = true;

                trackedGpuSumMs += gpuMs;

                if (!_hasCompletedWindow)
                {
                    entry.DisplayCpuMs = entry.WindowCpuSum / _windowFrames;
                    entry.DisplayGpuMs = entry.WindowGpuSum / _windowFrames;
                    entry.DisplayGpuMaxMs = entry.WindowGpuMax;
                    entry.DisplayActive = entry.WindowActive;
                }
            }

            if (_renderGraphRecorder == null)
                EnsureRenderGraphRecorderEnabled();

            float renderGraphGpuMs = _renderGraphRecorder != null && _renderGraphRecorder.enabled && _renderGraphRecorder.gpuSampleBlockCount > 0
                ? _renderGraphRecorder.gpuElapsedNanoseconds * NanosecondsToMilliseconds
                : 0f;

            FpsStats.Sample(fps, _hasCompletedWindow);
            FrameTimeStats.Sample(cpuFrameMs, _hasCompletedWindow);
            CpuMainThreadStats.Sample(cpuMainMs, _hasCompletedWindow);
            CpuRenderThreadStats.Sample(cpuRenderMs, _hasCompletedWindow);
            RenderGraphGpuStats.Sample(renderGraphGpuMs, _hasCompletedWindow);
#if !UNITY_EDITOR
            GpuFrameStats.Sample(gpuFrameMs, _hasCompletedWindow);
#endif
            TrackedPassesGpuStats.Sample(trackedGpuSumMs, _hasCompletedWindow);

            if (now - _windowStartTime >= AveragingWindowSeconds)
            {
                float invFrames = _windowFrames > 0 ? 1f / _windowFrames : 0f;
                for (int i = 0; i < _allEntries.Length; i++)
                {
                    var entry = _allEntries[i];
                    entry.DisplayCpuMs = entry.WindowCpuSum * invFrames;
                    entry.DisplayGpuMs = entry.WindowGpuSum * invFrames;
                    entry.DisplayGpuMaxMs = entry.WindowGpuMax;
                    entry.DisplayActive = entry.WindowActive;
                    entry.ResetWindow();
                }

                FpsStats.CommitWindow();
                FrameTimeStats.CommitWindow();
                CpuMainThreadStats.CommitWindow();
                CpuRenderThreadStats.CommitWindow();
                RenderGraphGpuStats.CommitWindow();
#if !UNITY_EDITOR
                GpuFrameStats.CommitWindow();
#endif
                TrackedPassesGpuStats.CommitWindow();

                _windowStartTime = now;
                _windowFrames = 0;
                _hasCompletedWindow = true;
            }
        }

        private static PassGroup[] BuildGroups()
        {
            return new[]
            {
                new PassGroup("Setup & Pyramids",
                    new PassEntry("Global Setup"),
                    new PassEntry("Fixed Exposure"),
                    new PassEntry("PreIntegrated FGD"),
                    new PassEntry("Copy Depth Buffer"),
                    new PassEntry("Depth Pyramid"),
                    new PassEntry("Forward GBuffer"),
                    new PassEntry("Copy History Color"),
                    new PassEntry("Color Pyramid Copy Mip0"),
                    new PassEntry("Color Pyramid"),
                    new PassEntry("Copy History", "Copy History Graphics Buffers")),
                new PassGroup("Shadows",
                    new PassEntry("MainLightPerObjectSceneShadow", "Per-Object Shadow"),
                    new PassEntry("MainLightPerObjectSceneShadow (Preview)", "Per-Object Shadow Preview"),
                    new PassEntry("Shadow Receiver Data"),
                    new PassEntry("Contact Shadow"),
                    new PassEntry("Diffuse Shadow Denoise"),
                    new PassEntry("PCSS Penumbra"),
                    new PassEntry("Screen Space Shadows"),
                    new PassEntry("Screen Space Shadow Temporal"),
                    new PassEntry("Screen Space Shadow Contact Composite"),
                    new PassEntry("Bind Screen Space Shadow Texture"),
                    new PassEntry("ScreenSpaceShadows Post", "Screen Space Shadows Post")),
                new PassGroup("Area Lights",
                    new PassEntry("Render Area Light Shadow Maps"),
                    new PassEntry("EVSM Blur Moments"),
                    new PassEntry("Area Light Cookies"),
                    new PassEntry("Area Light Globals")),
                new PassGroup("Screen Space Lighting",
                    new PassEntry("Ground Truth Ambient Occlusion"),
                    new PassEntry("GTAO Tracing (Compute)"),
                    new PassEntry("GTAO Tracing (Raster)"),
                    new PassEntry("GTAO Spatial Denoise"),
                    new PassEntry("GTAO Bilateral Blur Horizontal"),
                    new PassEntry("GTAO Bilateral Blur Vertical"),
                    new PassEntry("GTAO Bilateral Blur Final"),
                    new PassEntry("GTAO Gaussian Blur Horizontal"),
                    new PassEntry("GTAO Gaussian Blur Vertical"),
                    new PassEntry("Upsample GTAO"),
                    new PassEntry("Render SSR"),
                    new PassEntry("SSR Tracing (Raster)"),
                    new PassEntry("SSR Reprojection (Raster)"),
                    new PassEntry("SSR Accumulation"),
                    new PassEntry("Clear SSR Texture"),
                    new PassEntry("SSGI Trace"),
                    new PassEntry("SSGI Reproject"),
                    new PassEntry("SSGI Validate History"),
                    new PassEntry("SSGI Temporal Denoise"),
                    new PassEntry("SSGI Initialize Denoiser"),
                    new PassEntry("SSGI Spatial Denoise"),
                    new PassEntry("SSGI Upsample"),
                    new PassEntry("SSS Split Lighting"),
                    new PassEntry("SSS Scattering (Compute)"),
                    new PassEntry("SSS Scattering (Raster)"),
                    new PassEntry("SSS Setup Global Variables")),
                new PassGroup("Ray Traced GI",
                    new PassEntry("Ray Traced GI Trace"),
                    new PassEntry("Ray Traced GI Denoiser Guides"),
                    new PassEntry("Ray Traced GI Denoise"),
                    new PassEntry("Ray Traced GI Reflection"),
                    new PassEntry("Ray Traced GI Upsample"),
                    new PassEntry("Ray Traced GI Composite")),
                new PassGroup("PRT GI",
                    new PassEntry("PRT sector world lighting inputs", "PRT World Lighting Inputs"),
                    new PassEntry("PRT freeze environment radiance", "PRT Freeze Environment"),
                    new PassEntry("PRT Relight Bricks"),
                    new PassEntry("PRT Integrate Probes"),
                    new PassEntry("PRT Probe Pyramid"),
                    new PassEntry("PRT frame metadata upload", "PRT Metadata Upload"),
                    new PassEntry("PRT Commit Sector"),
                    new PassEntry("PRT camera cascade layout", "PRT Cascade Layout"),
                    new PassEntry("PRT Publish Cascade Slots"),
                    new PassEntry("PRT camera publication", "PRT Camera Publication"),
                    new PassEntry("PRT reflection normalization publication", "PRT Reflection Normalization")),
                new PassGroup("Wet Surface & VRS",
                    new PassEntry("Reset Wet Surface"),
                    new PassEntry("Wet Surface Mask"),
                    new PassEntry("Wet Surface Smoothness Modify"),
                    new PassEntry("Wet Surface Normal Blur Horizontal"),
                    new PassEntry("Wet Surface Normal Blur Vertical"),
                    new PassEntry("Stencil VRS Generation")),
                new PassGroup("Transparency",
                    new PassEntry("CopyPreDepth", "Transparent Copy Pre-Depth"),
                    new PassEntry("Transparent Post Depth"),
                    new PassEntry("Copy Pre-Refraction Color"),
                    new PassEntry("Water SSR Data"),
                    new PassEntry("Render Transparent SSR"),
                    new PassEntry("OIT Accumulate"),
                    new PassEntry("OIT Composite"),
                    new PassEntry("CopyPostDepth", "Transparent Copy Post-Depth"),
                    new PassEntry("Transparent Overdraw")),
                new PassGroup("Post Processing",
                    new PassEntry("Volumetric Fog Downsample Depth"),
                    new PassEntry("Volumetric Fog Raymarch (Compute)"),
                    new PassEntry("Volumetric Fog Raymarch (Raster)"),
                    new PassEntry("Volumetric Fog Blur (Compute)"),
                    new PassEntry("Volumetric Fog Blur (Raster)"),
                    new PassEntry("Volumetric Fog Upsample (Compute)"),
                    new PassEntry("Volumetric Fog Upsample (Raster)"),
                    new PassEntry("Automatic Exposure"),
                    new PassEntry("Apply Exposure To Intermediate"),
                    new PassEntry("Convolution Bloom OTF PSF"),
                    new PassEntry("Convolution Bloom OTF FFT"),
                    new PassEntry("Convolution Bloom Bright Mask"),
                    new PassEntry("Convolution Bloom FFT Convolution"),
                    new PassEntry("Convolution Bloom Blend"),
                    new PassEntry("Sun Shafts Depth Mask"),
                    new PassEntry("Sun Shafts Radial Blur"),
                    new PassEntry("Sun Shafts Composite"),
                    new PassEntry("Advanced Tonemapping"),
                    new PassEntry("Post Processing Post")),
                new PassGroup("Upscaling & Neural Rendering",
                    new PassEntry("IllusionRP DLSS Prepare"),
                    new PassEntry("IllusionRP DLSS Seed Output"),
                    new PassEntry("IllusionRP DLSS"),
                    new PassEntry("DLSS Neural Rendering Prepare Inputs"),
                    new PassEntry("DLSS Neural Rendering"),
                    new PassEntry("DLSS Neural Rendering Resolve Display sRGB")),
                new PassGroup("Path Tracing",
                    new PassEntry("Path Tracing Trace"),
                    new PassEntry("Path Tracing Accumulate"),
                    new PassEntry("Path Tracing Realtime Trace"),
                    new PassEntry("Path Tracing Realtime Guides"),
                    new PassEntry("Path Tracing Ray Reconstruction"),
                    new PassEntry("Path Tracing Output"),
                    new PassEntry("Path Tracing Depth Texture"))
            };
        }
    }
}

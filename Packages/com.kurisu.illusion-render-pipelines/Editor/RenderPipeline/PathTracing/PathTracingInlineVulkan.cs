using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Illusion.Rendering.PathTracing;
using UnityEditor;
using UnityEngine;

namespace Illusion.Rendering.Editor
{
    // Inline programs for the Vulkan plugin: each consumer becomes one ray query compute shader in SPIR-V (evaluators compiled in,
    // no modules), plus a carrier Unity compiles for Vulkan. The plugin swaps the carrier's dispatch for the SPIR-V, remapping bindings
    // by name, and binds the acceleration structure, the resource table and the dispatch size itself.
    internal static class PathTracingInlineVulkan
    {
        private const string Library = "Packages/com.kurisu.illusion-render-pipelines/ShaderLibrary/";
        private const string Shaders = "Packages/com.kurisu.illusion-render-pipelines/Shaders/";
        private const string Traversal = "#include \"" + Library + "PathTracing/Inline/PathTracingInlineTraversal.hlsl\"\n";

        // Bound by the plugin, so carriers leave them out.
        internal static readonly HashSet<string> PluginBindings = new() { "_PathTracingInlineTextures", "_PathTracingInlineBuffers", "PathTracingInlineDispatch" };

        public static bool IsTarget => PathTracingBackend.GenerationBackend is PathTracingBackend.Vulkan;

        // One ray query compute shader per consumer with every evaluator compiled in, for devices without ray tracing pipelines.
        // Off by default: compiling it takes over half an hour; the modules path (PathTracingInlineModules) takes minutes.
        public static bool Monolithic => EditorPrefs.GetBool("IllusionRP.VulkanMonolithicInline", false);

        public static void Write(PathTracingInlineRegistry registry, string shared, Func<string, string, string> preprocess, DxcCompiler compiler,
            List<string> arguments)
        {
            string prelude = "#include \"" + PathTracingInlineGenerator.PreludeInclude + "\"\n" + shared +
                "#include \"" + PathTracingInlineGenerator.EvaluatorsPath + "\"\n";
            var timer = System.Diagnostics.Stopwatch.StartNew();
            string resampling = Library + "RayTracedGlobalIllumination/RayTracedGIInlineResampling.hlsl";
            var jobs = new List<Job>
            {
                new("InlineReference", Shaders + "PathTracing/PathTracing.hlsl", "RayGen_REF", false, p => registry.Reference = p),
                new("InlineBuild", Shaders + "PathTracing/PathTracingBuild.hlsl", "RayGen_BUILD", false, p => registry.Build = p),
                new("InlineFill", Shaders + "PathTracing/PathTracingFill.hlsl", "RayGen_FILL", false, p => registry.Fill = p),
                new("InlinePerformance", Library + "RayTracedGlobalIllumination/RayTracedGIInlineInitialSamples.hlsl", "RayTracedGIInitialSamples", false, p => registry.Performance = p),
                new("InlineQuality", Shaders + "RayTracedGlobalIllumination/RayTracedGIInitialSamplesQuality.hlsl", "RayGen_InitialSamples", true, p => registry.Quality = p),
                new("InlineCacheUpdate", Shaders + "RayTracedGlobalIllumination/RayTracedGIRadianceCacheUpdate.hlsl", "RayGen_RadianceCacheUpdate", true, p => registry.CacheUpdate = p),
                new("InlineTemporalResampling", resampling, "RayTracedGITemporalResamplingPixel", false, p => registry.TemporalResampling = p),
                new("InlineSpatialResampling", resampling, "RayTracedGISpatialResamplingPixel", false, p => registry.SpatialResampling = p),
                new("InlineFinalShading", resampling, "RayTracedGIFinalShadingPixel", false, p => registry.FinalShading = p),
                new("InlinePRTBakeCapture", Shaders + "PrecomputeRadianceTransfer/PRTBakeTraceInline.hlsl", "PRTBakeCapture", false, p => registry.PRTBakeCapture = p),
                new("InlinePRTBakePlacement", Shaders + "PrecomputeRadianceTransfer/PRTBakeTraceInline.hlsl", "PRTBakePlacement", false, p => registry.PRTBakePlacement = p),
            };
            foreach (Job job in jobs)
            {
                EditorUtility.DisplayProgressBar("Path Tracing Inline Evaluators", $"Preprocessing Vulkan program {job.Name}", 0f);
                Try(job, () => Preprocess(job));
            }
            // One compile at a time: legalizing a full path tracer takes minutes and around 10 GB. Off the main thread so the
            // progress bar keeps updating.
            const string cache = "Library/IllusionRP/Vulkan";
            int done = 0;
            string current = "";
            var compile = System.Threading.Tasks.Task.Run(() =>
            {
                foreach (Job job in jobs.Where(j => j.Error == null))
                {
                    current = job.Name;
                    Try(job, () => Compile(job, cache));
                    System.Threading.Interlocked.Increment(ref done);
                }
            });
            var compileTimer = System.Diagnostics.Stopwatch.StartNew();
            while (!compile.Wait(250))
                EditorUtility.DisplayProgressBar("Path Tracing Inline Evaluators",
                    $"Compiling Vulkan program {current} ({done + 1}/{jobs.Count}, {compileTimer.Elapsed:mm\\:ss})", done / (float)jobs.Count);
            foreach (Job job in jobs)
            {
                if (job.Error == null) Try(job, () => Publish(job));
                if (job.Error != null) IllusionLog.Error($"Inline Ray Tracing: Vulkan program {job.Name} failed.\n{job.Error}");
                else job.Assign(job.Program);
            }
            // Before the registry is saved and its unreferenced outputs are trashed.
            if (jobs.Exists(j => j.Error != null))
                throw new InvalidOperationException("Vulkan programs failed: " + string.Join(", ", jobs.Where(j => j.Error != null).Select(j => j.Name)));
            registry.ModulesHash = "vulkan";
            EditorUtility.SetDirty(registry);
            IllusionLog.Info($"Inline Ray Tracing: Wrote {jobs.Count(j => j.Error == null)} of {jobs.Count} Vulkan programs in {timer.ElapsedMilliseconds} ms.");

            void Preprocess(Job job)
            {
                string body = preprocess(job.Consumer, "");
                if (body == null) throw new InvalidOperationException($"Could not preprocess {job.Consumer}.");
                body = string.Join("\n", body.Split('\n').Where(l => !l.TrimStart().StartsWith("#pragma", StringComparison.Ordinal)));
                string source = prelude + Traversal + body + PathTracingInlineModules.TableInclude +
                    "cbuffer PathTracingInlineDispatch { uint4 _PathTracingInlineDispatchSize; };\n" +
                    "[numthreads(8, 4, 1)]\nvoid InlineMain(uint3 id : SV_DispatchThreadID)\n{\n" +
                    "    if (_ScreenParams.x < 0 || any(id.xy >= _PathTracingInlineDispatchSize.xy)) return;\n    " + job.Entry + "(id.xy);\n}\n";
                var args = new List<string>(arguments) { "-HV", "2018" };
                if (job.Native16) args.AddRange(new[] { "-enable-16bit-types", "-T", "cs_6_6" });
                var expanded = compiler.Preprocess(source, job.Name, args);
                if (!expanded.Succeeded) throw new InvalidOperationException(expanded.Errors);
                job.Code = expanded.Output;
            }

            void Publish(Job job)
            {
                var reflection = compiler.Reflect(job.Dxil, false);
                uint free = reflection.Resources.Where(r => r.Space == 0 && (r.Type == 4 || r.Type == 6 || r.Type == 8 || r.Type == 9 || r.Type == 10 || r.Type == 11))
                    .Select(r => r.BindPoint + Math.Max(1u, r.BindCount)).DefaultIfEmpty(0u).Max();
                reflection.Resources.Add(new DxcCompiler.Resource { Name = "_PathTracingInlineExtension", Type = 6, BindPoint = free, BindCount = 1, ReturnType = 6, Dimension = 1 });
                string carrier = PathTracingInlineBindingCarrier.Generate(job.Code + $"\nRWStructuredBuffer<uint4> _PathTracingInlineExtension : register(u{free});\n",
                    reflection, true, PluginBindings);
                if (job.Native16) carrier = "#pragma require Native16Bit\n" + carrier;
                string carrierPath = PathTracingInlineGenerator.OutputFolder + "/" + job.Name + ".vk.compute";
                string spirvPath = PathTracingInlineGenerator.OutputFolder + "/" + job.Name + ".spv.bytes";
                if (PathTracingInlineGenerator.WriteIfChanged(carrierPath, carrier)) AssetDatabase.ImportAsset(carrierPath);
                if (!File.Exists(spirvPath) || !File.ReadAllBytes(spirvPath).SequenceEqual(job.Spirv))
                {
                    File.WriteAllBytes(spirvPath, job.Spirv);
                    AssetDatabase.ImportAsset(spirvPath);
                }
                job.Program.Compute = AssetDatabase.LoadAssetAtPath<ComputeShader>(carrierPath);
                job.Program.RayGenSer = AssetDatabase.LoadAssetAtPath<TextAsset>(spirvPath);
                job.Program.Coverage = job.Program.RayGenSer;
                IllusionLog.Verbose($"Inline Ray Tracing: Vulkan program {job.Name}: {job.Spirv.Length} bytes of SPIR-V.");
            }
        }

        // The opacity micromap bake as a compute program with a carrier: on Vulkan, only programs the plugin swaps in see the resource table.
        public static void WriteOpacityMicromapBake(PathTracingInlineRegistry registry, DxcCompiler compiler, List<string> arguments)
        {
            const string name = "InlineOpacityMicromapBake";
            try
            {
                var args = new List<string>(arguments) { "-HV", "2018", "-T", "cs_6_6" };
                var expanded = compiler.Preprocess("#include \"" + Shaders + "PathTracing/PathTracingOpacityMicromap.compute\"\n", name, args);
                if (!expanded.Succeeded) throw new InvalidOperationException(expanded.Errors);
                string code = string.Join("\n", expanded.Output.Split('\n').Where(l => !l.TrimStart().StartsWith("#pragma", StringComparison.Ordinal)));
                if (!code.Contains("void BakeOpacityMicromaps(")) throw new InvalidOperationException("BakeOpacityMicromaps not found.");
                code = code.Replace("void BakeOpacityMicromaps(", "void InlineMain(");

                const string cache = "Library/IllusionRP/Vulkan";
                Directory.CreateDirectory(cache);
                var common = new List<string> { "-HV", "2018", "-O3", "-Zpr" };
                var spirvArguments = new List<string>(common)
                {
                    "-spirv", "-fspv-target-env=vulkan1.2", "-fvk-use-dx-layout", "-fspv-use-unknown-image-format",
                    "-fvk-t-shift", "1000", "0", "-fvk-s-shift", "2000", "0", "-fvk-u-shift", "3000", "0"
                };
                string dxilPath = $"{cache}/{Hash128.Compute(code + string.Join(" ", common))}.dxil";
                string spirvPath = $"{cache}/{Hash128.Compute(code + string.Join(" ", spirvArguments))}.spv";
                if (!File.Exists(dxilPath))
                {
                    var dxil = DxcCompiler.CompileExternal(code, "InlineMain", "cs_6_6", common);
                    if (!dxil.Succeeded) throw new InvalidOperationException("DXIL: " + dxil.Errors);
                    File.WriteAllBytes(dxilPath, dxil.Bytecode);
                }
                if (!File.Exists(spirvPath))
                {
                    var spirv = DxcCompiler.CompileExternal(code, "InlineMain", "cs_6_6", spirvArguments);
                    if (!spirv.Succeeded) throw new InvalidOperationException("SPIR-V: " + spirv.Errors);
                    File.WriteAllBytes(spirvPath, spirv.Bytecode);
                }
                byte[] bytes = File.ReadAllBytes(spirvPath);
                var reflection = compiler.Reflect(File.ReadAllBytes(dxilPath), false);
                string carrier = PathTracingInlineBindingCarrier.Generate(code, reflection, true, PluginBindings);
                string carrierPath = PathTracingInlineGenerator.OutputFolder + "/" + name + ".vk.compute";
                string spirvAsset = PathTracingInlineGenerator.OutputFolder + "/" + name + ".spv.bytes";
                if (PathTracingInlineGenerator.WriteIfChanged(carrierPath, carrier)) AssetDatabase.ImportAsset(carrierPath);
                if (!File.Exists(spirvAsset) || !File.ReadAllBytes(spirvAsset).SequenceEqual(bytes))
                {
                    File.WriteAllBytes(spirvAsset, bytes);
                    AssetDatabase.ImportAsset(spirvAsset);
                }
                var program = new PathTracingInlineProgram
                {
                    Compute = AssetDatabase.LoadAssetAtPath<ComputeShader>(carrierPath),
                    RayGenSer = AssetDatabase.LoadAssetAtPath<TextAsset>(spirvAsset)
                };
                program.Coverage = program.RayGenSer;
                registry.OpacityMicromapBake = program;
                EditorUtility.SetDirty(registry);
            }
            catch (Exception e)
            {
                // The registry keeps the bake it had: it doesn't depend on the evaluators.
                IllusionLog.Error($"Inline Ray Tracing: Vulkan program {name} failed.\n{e.Message}");
            }
        }

        private sealed class Job
        {
            public readonly string Name, Consumer, Entry;
            public readonly bool Native16;
            public readonly Action<PathTracingInlineProgram> Assign;
            public readonly PathTracingInlineProgram Program = new();
            public string Code, Error;
            public byte[] Dxil, Spirv;

            public Job(string name, string consumer, string entry, bool native16, Action<PathTracingInlineProgram> assign)
            {
                Name = name;
                Consumer = consumer;
                Entry = entry;
                Native16 = native16;
                Assign = assign;
            }
        }

        private static void Try(Job job, Action action)
        {
            try { action(); }
            catch (Exception e) { job.Error = e.Message; }
        }

        // Compiled bytecode is cached by source hash: a full path tracer takes minutes to legalize.
        private static void Compile(Job job, string cache)
        {
            Directory.CreateDirectory(cache);
            // -Zpr replaces the #pragma pack_matrix(row_major) lines that preprocessing strips, as in PathTracingInlineModules.
            var common = new List<string> { "-HV", "2018", "-O3", "-Zpr" };
            if (job.Native16) common.Add("-enable-16bit-types");
            // HLSL doesn't say a storage image's format and DXC would assume Rgba32f, which is undefined on R16G16B16A16 targets.
            // Legalization inlines every evaluator at every trace call, far past the default id limit; optimization compacts it again.
            var spirvArguments = new List<string>(common)
                { "-spirv", "-fspv-target-env=vulkan1.2", "-fvk-use-dx-layout", "-fspv-use-unknown-image-format", "-fspv-max-id", "67108863" };
            string dxilPath = $"{cache}/{Hash128.Compute(job.Code + string.Join(" ", common))}.dxil";
            string spirvPath = $"{cache}/{Hash128.Compute(job.Code + string.Join(" ", spirvArguments))}.spv";
            File.WriteAllText($"{cache}/{job.Name}.hlsl", job.Code);
            if (!File.Exists(dxilPath))
            {
                var dxil = DxcCompiler.CompileExternal(job.Code, "InlineMain", "cs_6_6", common);
                if (!dxil.Succeeded) throw new InvalidOperationException("DXIL: " + dxil.Errors);
                File.WriteAllBytes(dxilPath, dxil.Bytecode);
            }
            if (!File.Exists(spirvPath))
            {
                var spirv = DxcCompiler.CompileExternal(job.Code, "InlineMain", "cs_6_6", spirvArguments);
                if (!spirv.Succeeded) throw new InvalidOperationException("SPIR-V: " + spirv.Errors);
                File.WriteAllBytes(spirvPath, spirv.Bytecode);
            }
            job.Dxil = File.ReadAllBytes(dxilPath);
            job.Spirv = File.ReadAllBytes(spirvPath);
        }
    }
}

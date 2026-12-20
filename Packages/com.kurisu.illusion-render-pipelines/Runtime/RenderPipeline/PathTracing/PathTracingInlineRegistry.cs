using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Illusion.Rendering
{
    public sealed class PathTracingInlineRegistry : ScriptableObject
    {
        public enum TextureDefault : byte
        {
            White,
            Black,
            Gray,
            Bump,
            Red,
            LinearGray
        }

        [Serializable]
        public struct Constant
        {
            public string Name;
            public byte Components;
            public byte Count;
            public byte Kind;
            public ushort Offset;
        }

        [Serializable]
        public struct Texture
        {
            public string Name;
            public TextureDefault Default;
        }

        [Serializable]
        public sealed class Evaluator
        {
            public Shader Shader;
            public string[] Keywords = Array.Empty<string>();
            public Constant[] Constants = Array.Empty<Constant>();
            public Texture[] Textures = Array.Empty<Texture>();
            public int RecordSize;
            public bool HasAnyHit;
            public uint[] StandardCoverage = Array.Empty<uint>();
        }

        [Serializable]
        public sealed class ShaderKeywords
        {
            public Shader Shader;
            public string[] Keywords = Array.Empty<string>();
        }

        public Evaluator[] Evaluators = Array.Empty<Evaluator>();

        public ShaderKeywords[] PassKeywords = Array.Empty<ShaderKeywords>();

        public string[] Buffers = Array.Empty<string>();

        public bool[] RawBuffers = Array.Empty<bool>();

        public PathTracing.PathTracingInlineProgram Performance;
        public PathTracing.PathTracingInlineProgram Quality;
        public PathTracing.PathTracingInlineProgram CacheUpdate;
        public PathTracing.PathTracingInlineProgram Reference;
        public PathTracing.PathTracingInlineProgram Build;
        public PathTracing.PathTracingInlineProgram Fill;
        public PathTracing.PathTracingInlineProgram TemporalResampling;
        public PathTracing.PathTracingInlineProgram SpatialResampling;
        public PathTracing.PathTracingInlineProgram FinalShading;
        // Vulkan only: the opacity micromap bake, which reads coverage textures through the plugin's resource table.
        public PathTracing.PathTracingInlineProgram OpacityMicromapBake;
        // Vulkan only: the PRT bake's rays. D3D12 bakes with PRTBakeTrace.raytrace.
        public PathTracing.PathTracingInlineProgram PRTBakeCapture;
        public PathTracing.PathTracingInlineProgram PRTBakePlacement;

        public string Hash;
        [HideInInspector] public string ModulesHash;

        [NonSerialized] private Dictionary<(EntityId, string), int> _lookup;
        [NonSerialized] private Dictionary<EntityId, HashSet<string>> _passKeywords;

        public const int NoEvaluator = -1;

        public int FindEvaluator(Material material)
        {
            if (!material || !material.shader)
                return NoEvaluator;
            int runtime = PathTracing.PathTracingRuntimeMaterials.Find(material);
            if (runtime >= 0) return Evaluators.Length + runtime;
            EnsureLookup();
            var shaderId = material.shader.GetEntityId();
            if (!_passKeywords.TryGetValue(shaderId, out HashSet<string> passKeywords))
                passKeywords = null;
            var enabled = new List<string>();
            if (passKeywords != null)
            {
                foreach (string keyword in material.shaderKeywords)
                    if (passKeywords.Contains(keyword))
                        enabled.Add(keyword);
                enabled.Sort(StringComparer.Ordinal);
            }
            return _lookup.TryGetValue((shaderId, string.Join(" ", enabled)), out int index) ? index : NoEvaluator;
        }

        // True when the shader's source has a PathTracing pass. Unity leaves ray tracing passes out of the Shader on devices
        // without ray tracing shaders (Vulkan), so Material.FindPass can't tell there.
        public bool HasPass(Shader shader)
        {
            if (!shader)
                return false;
            EnsureLookup();
            return _passKeywords.ContainsKey(shader.GetEntityId());
        }

        private void EnsureLookup()
        {
            if (_lookup != null)
                return;
            _lookup = new Dictionary<(EntityId, string), int>();
            _passKeywords = new Dictionary<EntityId, HashSet<string>>();
            for (int i = 0; i < Evaluators.Length; i++)
            {
                Evaluator evaluator = Evaluators[i];
                if (evaluator.Shader)
                    _lookup[(evaluator.Shader.GetEntityId(), string.Join(" ", evaluator.Keywords))] = i;
            }
            foreach (ShaderKeywords entry in PassKeywords)
                if (entry.Shader)
                    _passKeywords[entry.Shader.GetEntityId()] = new HashSet<string>(entry.Keywords);
        }

        private void OnValidate()
        {
            _lookup = null;
            _passKeywords = null;
        }

        private static PathTracingInlineRegistry s_Instance;

        internal static PathTracingInlineRegistry Instance
        {
            get
            {
                if (!s_Instance)
                    s_Instance = Resources.Load<PathTracingInlineRegistry>(PathTracingBackend.CurrentBackend.ResourceName);
                return s_Instance;
            }
        }

        internal static void Reload()
        {
            s_Instance = null;
        }
    }
}

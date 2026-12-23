using System.Collections.Generic;
using UnityEngine;

namespace Illusion.Rendering.PathTracing
{
    public static class PathTracingRuntimeMaterials
    {
        internal static readonly List<(string Entry, byte[] Code, PathTracingInlineRegistry.Evaluator Layout)> Modules = new();
        private static readonly Dictionary<string, int> Entries = new();
        private static readonly Dictionary<EntityId, int> Selectors = new();
        internal static int Revision { get; private set; }

        public static void Register(Material material, int selector, PathTracingInlineRegistry.Evaluator layout,
            string entry, byte[] code)
        {
            if (PathTracingScene.UsesVulkanPlugin)
            {
                IllusionLog.ErrorOnce("RuntimeMaterials:Vulkan", "Path Tracing: runtime materials are not supported on Vulkan.");
                return;
            }
            if (!Entries.TryGetValue(entry, out int index))
            {
                index = Modules.Count;
                Modules.Add((entry, code, layout));
                Entries.Add(entry, index);
                Revision++;
            }
            Selectors[material.shader.GetEntityId()] = selector;
            material.SetFloat(selector, index + 1);
        }

        internal static int Find(Material material)
        {
            // The Vulkan dispatch has no callables for runtime modules.
            if (PathTracingScene.UsesVulkanPlugin) return -1;
            if (!Selectors.TryGetValue(material.shader.GetEntityId(), out int selector)) return -1;
            int index = (int)material.GetFloat(selector) - 1;
            return (uint)index < Modules.Count && Modules[index].Layout.Shader == material.shader ? index : -1;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void Clear()
        {
            if (Modules.Count == 0) return;
            Modules.Clear();
            Entries.Clear();
            Selectors.Clear();
            Revision++;
        }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        private static void Initialize()
        {
            UnityEditor.EditorApplication.playModeStateChanged += state =>
            {
                if (state == UnityEditor.PlayModeStateChange.ExitingPlayMode) Clear();
            };
        }
#endif
    }
}

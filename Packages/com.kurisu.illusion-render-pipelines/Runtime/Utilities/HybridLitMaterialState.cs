using UnityEngine;
using UnityEngine.Rendering;

namespace Illusion.Rendering
{
    public static class HybridLitMaterialState
    {
        private const string OrderIndependentKeyword = "_ORDER_INDEPENDENT_ON";

        public static bool SynchronizePasses(Material material)
        {
            if (!material.HasProperty("_Surface"))
                return false;
            bool transparent = (int)material.GetFloat("_Surface") == 1;
            bool orderIndependent = transparent
                && material.HasProperty(IllusionShaderProperties.OrderIndependent)
                && Mathf.Approximately(material.GetFloat(IllusionShaderProperties.OrderIndependent), 1f);
            bool changed = material.GetShaderPassEnabled("ForwardGBuffer") != !transparent
                || material.GetShaderPassEnabled("OIT") != orderIndependent
                || material.GetShaderPassEnabled("UniversalForward") != !orderIndependent
                || material.GetShaderPassEnabled("UniversalForwardOnly") != !orderIndependent
                || material.IsKeywordEnabled(OrderIndependentKeyword) != orderIndependent;
            if (changed)
            {
                material.SetShaderPassEnabled("ForwardGBuffer", !transparent);
                material.SetShaderPassEnabled("OIT", orderIndependent);
                material.SetShaderPassEnabled("UniversalForward", !orderIndependent);
                material.SetShaderPassEnabled("UniversalForwardOnly", !orderIndependent);
                CoreUtils.SetKeyword(material, OrderIndependentKeyword, orderIndependent);
            }
            return changed;
        }
    }
}

using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Illusion.Rendering.PostProcessing
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Light), typeof(UniversalAdditionalLightData))]
    [ExecuteAlways]
    public sealed class VolumetricAdditionalLight : MonoBehaviour
    {
        [Tooltip("Multiplier for volumetric scattering contributed by this light.")]
        [Min(0.0f)]
        [SerializeField]
        private float scattering = 1.0f;

        [Tooltip("Strength of realtime shadows cast by this light inside volumetric fog. Set to 0 to skip shadow sampling.")]
        [Range(0.0f, 1.0f)]
        [SerializeField]
        private float shadowDimmer = 1.0f;

        public float Scattering
        {
            get => scattering;
            set => scattering = Mathf.Max(0.0f, value);
        }

        public float ShadowDimmer
        {
            get => shadowDimmer;
            set => shadowDimmer = Mathf.Clamp01(value);
        }

        private void OnEnable()
        {
            VolumetricLightManager.RegisterVolumetricLight(GetComponent<Light>(), this);
        }

        private void OnDisable()
        {
            VolumetricLightManager.UnregisterVolumetricLight(GetComponent<Light>(), this);
        }
    }
}

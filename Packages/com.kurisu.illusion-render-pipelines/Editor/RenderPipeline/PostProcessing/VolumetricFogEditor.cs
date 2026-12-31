using UnityEditor;
using UnityEditor.Rendering;
using Illusion.Rendering.PostProcessing;

namespace Illusion.Rendering.Editor
{
    [CustomEditor(typeof(VolumetricFog))]
    public sealed class VolumetricFogEditor : VolumeComponentEditor
    {
        private SerializedDataParameter _enable;
        private SerializedDataParameter _albedo;
        private SerializedDataParameter _densityMode;
        private SerializedDataParameter _density;
        private SerializedDataParameter _densityTexture;
        private SerializedDataParameter _densityTextureTiling;
        private SerializedDataParameter _baseHeight;
        private SerializedDataParameter _maximumHeight;
        private SerializedDataParameter _anisotropy;

        private SerializedDataParameter _lightFilter;
        private SerializedDataParameter _enableLightCookies;
        private SerializedDataParameter _ambientLightMultiplier;
        private SerializedDataParameter _enableProbeVolumeContribution;
        private SerializedDataParameter _probeVolumeContributionWeight;

        private SerializedDataParameter _enableAnalyticFallback;
        private SerializedDataParameter _analyticFogColor;

        private SerializedDataParameter _distance;
        private SerializedDataParameter _denoisingMode;
        private SerializedDataParameter _screenResolutionPercentage;
        private SerializedDataParameter _sliceCount;
        private SerializedDataParameter _sliceDistributionUniformity;
        private SerializedDataParameter _densityCutoff;
        private SerializedDataParameter _shadowViewBias;

        public override void OnEnable()
        {
            PropertyFetcher<VolumetricFog> pf = new PropertyFetcher<VolumetricFog>(serializedObject);

            _enable = Unpack(pf.Find(x => x.enable));
            _albedo = Unpack(pf.Find(x => x.albedo));
            _densityMode = Unpack(pf.Find(x => x.densityMode));
            _density = Unpack(pf.Find(x => x.density));
            _densityTexture = Unpack(pf.Find(x => x.densityTexture));
            _densityTextureTiling = Unpack(pf.Find(x => x.densityTextureTiling));
            _baseHeight = Unpack(pf.Find(x => x.baseHeight));
            _maximumHeight = Unpack(pf.Find(x => x.maximumHeight));
            _anisotropy = Unpack(pf.Find(x => x.anisotropy));

            _lightFilter = Unpack(pf.Find(x => x.lightFilter));
            _enableLightCookies = Unpack(pf.Find(x => x.enableLightCookies));
            _ambientLightMultiplier = Unpack(pf.Find(x => x.ambientLightMultiplier));
            _enableProbeVolumeContribution = Unpack(pf.Find(x => x.enableProbeVolumeContribution));
            _probeVolumeContributionWeight = Unpack(pf.Find(x => x.probeVolumeContributionWeight));

            _enableAnalyticFallback = Unpack(pf.Find(x => x.enableAnalyticFallback));
            _analyticFogColor = Unpack(pf.Find(x => x.analyticFogColor));

            _distance = Unpack(pf.Find(x => x.distance));
            _denoisingMode = Unpack(pf.Find(x => x.denoisingMode));
            _screenResolutionPercentage = Unpack(pf.Find(x => x.screenResolutionPercentage));
            _sliceCount = Unpack(pf.Find(x => x.sliceCount));
            _sliceDistributionUniformity = Unpack(pf.Find(x => x.sliceDistributionUniformity));
            _densityCutoff = Unpack(pf.Find(x => x.densityCutoff));
            _shadowViewBias = Unpack(pf.Find(x => x.shadowViewBias));
        }

        public override void OnInspectorGUI()
        {
            var mode = (VolumetricFogDensityMode)_densityMode.value.intValue;
            bool enabledProbeVolume = _enableProbeVolumeContribution.overrideState.boolValue && _enableProbeVolumeContribution.value.boolValue;
            bool enabledAnalytic = _enableAnalyticFallback.overrideState.boolValue && _enableAnalyticFallback.value.boolValue;

            PropertyField(_enable);
            PropertyField(_albedo);
            PropertyField(_densityMode);
            PropertyField(_density);

            if (mode == VolumetricFogDensityMode.Texture)
            {
                PropertyField(_densityTexture);
                PropertyField(_densityTextureTiling);
            }

            if (mode != VolumetricFogDensityMode.Constant)
            {
                PropertyField(_baseHeight);
                PropertyField(_maximumHeight);
            }

            PropertyField(_anisotropy);

            PropertyField(_lightFilter);
            PropertyField(_enableLightCookies);
            PropertyField(_ambientLightMultiplier);

            PropertyField(_enableProbeVolumeContribution);
            if (enabledProbeVolume)
                PropertyField(_probeVolumeContributionWeight);

            PropertyField(_enableAnalyticFallback);
            if (enabledAnalytic)
                PropertyField(_analyticFogColor);

            PropertyField(_distance);
            PropertyField(_denoisingMode);
            PropertyField(_screenResolutionPercentage);
            PropertyField(_sliceCount);
            PropertyField(_sliceDistributionUniformity);
            PropertyField(_densityCutoff);
            PropertyField(_shadowViewBias);
        }
    }
}

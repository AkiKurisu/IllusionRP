#if ENABLE_UPSCALER_FRAMEWORK
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Illusion.Rendering.Editor
{
    [CustomEditor(typeof(DLSSUpscalerOptions))]
    internal sealed class DLSSUpscalerOptionsEditor : UnityEditor.Editor
    {
        private SerializedProperty _qualityMode;
        private SerializedProperty _fixedResolutionMode;
        private SerializedProperty _preset;

        private void OnEnable()
        {
            _qualityMode = serializedObject.FindProperty("qualityMode");
            _fixedResolutionMode = serializedObject.FindProperty("fixedResolutionMode");
            _preset = serializedObject.FindProperty("preset");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            EditorGUILayout.PropertyField(_fixedResolutionMode);
            if (_fixedResolutionMode.boolValue)
                EditorGUILayout.PropertyField(_qualityMode);
            EditorGUILayout.PropertyField(_preset);
            serializedObject.ApplyModifiedProperties();

            if (target is DLSSUpscalerOptions options && options.fixedResolutionMode)
                ApplyFixedRenderScale(options);
        }

        private static void ApplyFixedRenderScale(DLSSUpscalerOptions options)
        {
            float scale = Mathf.Clamp(
                DLSSUpscalerOptions.GetFixedRenderScale(options.qualityMode),
                UniversalRenderPipeline.minRenderScale,
                UniversalRenderPipeline.maxRenderScale);

            string path = AssetDatabase.GetAssetPath(options);
            if (string.IsNullOrEmpty(path))
                return;

            UniversalRenderPipelineAsset asset =
                AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
            if (asset == null)
                return;

            foreach (UnityEditor.Editor editor in ActiveEditorTracker.sharedTracker.activeEditors)
            {
                if (editor == null || editor.target != asset)
                    continue;

                SerializedProperty renderScale = editor.serializedObject.FindProperty("m_RenderScale");
                if (renderScale == null || Mathf.Approximately(renderScale.floatValue, scale))
                    return;

                renderScale.floatValue = scale;
                return;
            }

            if (Mathf.Approximately(asset.renderScale, scale))
                return;

            Undo.RecordObject(asset, "DLSS Render Scale");
            asset.renderScale = scale;
            EditorUtility.SetDirty(asset);
        }
    }
}
#endif

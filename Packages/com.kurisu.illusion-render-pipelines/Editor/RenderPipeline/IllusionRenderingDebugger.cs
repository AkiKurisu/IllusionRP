using UnityEditor;
using UnityEngine.Rendering;

namespace Illusion.Rendering.Editor
{
    public static class IllusionRenderingDebugger
    {
        [MenuItem("Window/Analysis/Illusion Rendering Debugger")]
        public static void ShowWindow()
        {
            EditorApplication.ExecuteMenuItem("Window/Analysis/Rendering Debugger");
            if (DebugManager.instance.PanelIndex(IllusionDebugPanels.FeaturesPanelName) >= 0)
                DebugManager.instance.RequestPanelSelection(IllusionDebugPanels.FeaturesPanelName);
        }
    }
}

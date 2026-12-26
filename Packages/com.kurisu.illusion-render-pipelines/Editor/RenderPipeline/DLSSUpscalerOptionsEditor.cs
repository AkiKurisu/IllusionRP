#if ENABLE_UPSCALER_FRAMEWORK
using UnityEditor;

namespace Illusion.Rendering.Editor
{
    [CustomEditor(typeof(DLSSUpscalerOptions))]
    internal sealed class DLSSUpscalerOptionsEditor : UpscalerOptionsEditor
    {
        protected override bool showsResolutionMode => true;
    }
}
#endif

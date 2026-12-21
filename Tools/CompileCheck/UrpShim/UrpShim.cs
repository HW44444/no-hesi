// Compile-check shim: the Universal Render Pipeline is a source package (not on NuGet), so the code behind
// UNITY_RENDER_PIPELINE_UNIVERSAL would otherwise never be compiled outside Unity. This mirrors, member for member
// and with the same accessibility, the part of the URP 17 / Core RP 17 API that NoHesi.Scenes and NoHesi.Editor use
// (copied from the 6000.0 Graphics repository). Extend it from the package source when the project starts using
// another URP member: an internal setter here must stay internal, that is the kind of error this check exists to catch.
// Never shipped to Unity.
namespace UnityEngine.Rendering
{
    public class VolumeParameter<T>
    {
        public virtual T value { get; set; }
    }

    public class ClampedFloatParameter : VolumeParameter<float> { }

    public class VolumeComponent : ScriptableObject
    {
        public bool active = true;
    }

    public sealed class VolumeProfile : ScriptableObject
    {
        public T Add<T>(bool overrides = false) where T : VolumeComponent { return CreateInstance<T>(); }
    }

    public class Volume : MonoBehaviour
    {
        public bool isGlobal { get; set; }
        public float priority = 0f;
        public VolumeProfile sharedProfile = null;
        public VolumeProfile profile { get; set; }
    }
}

namespace UnityEngine.Rendering.Universal
{
    public enum MotionBlurMode { CameraOnly, CameraAndObjects }

    public enum MotionBlurQuality { Low, Medium, High }

    public sealed class MotionBlurModeParameter : VolumeParameter<MotionBlurMode> { }

    public sealed class MotionBlurQualityParameter : VolumeParameter<MotionBlurQuality> { }

    public sealed class MotionBlur : VolumeComponent
    {
        public MotionBlurModeParameter mode = new MotionBlurModeParameter();
        public MotionBlurQualityParameter quality = new MotionBlurQualityParameter();
        public ClampedFloatParameter intensity = new ClampedFloatParameter();
        public ClampedFloatParameter clamp = new ClampedFloatParameter();
        public bool IsActive() { return intensity.value > 0f; }
    }

    public class UniversalAdditionalCameraData : MonoBehaviour
    {
        public bool renderPostProcessing { get; set; }
    }

    public static class CameraExtensions
    {
        public static UniversalAdditionalCameraData GetUniversalAdditionalCameraData(this Camera camera)
        {
            return camera.gameObject.GetComponent<UniversalAdditionalCameraData>();
        }
    }

    public enum RenderingMode { Forward = 0, ForwardPlus = 2, Deferred = 1 }

    public abstract class ScriptableRendererData : ScriptableObject { }

    public class UniversalRendererData : ScriptableRendererData
    {
        public RenderingMode renderingMode { get; set; }
    }

    public class UniversalRenderPipelineAsset : ScriptableObject
    {
        public static UniversalRenderPipelineAsset Create(ScriptableRendererData rendererData = null) { return CreateInstance<UniversalRenderPipelineAsset>(); }
        public bool supportsCameraDepthTexture { get; set; }
        public bool supportsHDR { get; set; }
        public int msaaSampleCount { get; set; }
        public float renderScale { get; set; }
        public float shadowDistance { get; set; }
        public int shadowCascadeCount { get; set; }
        public bool supportsSoftShadows { get; internal set; }
        public bool useSRPBatcher { get; set; }
    }
}

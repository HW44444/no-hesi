using UnityEngine;
#if UNITY_RENDER_PIPELINE_UNIVERSAL
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
#endif

namespace NoHesi.Scenes
{
    /// <summary>
    /// Copies the Camera area's <see cref="MotionBlurDriver.Current"/> into a URP MotionBlur override on a global
    /// Volume created in code, and switches post-processing on for the camera it sits on. The URP-dependent body
    /// is compiled only when UNITY_RENDER_PIPELINE_UNIVERSAL is defined (set by the NoHesi.Scenes assembly
    /// definition's versionDefines when the URP package is installed); the dotnet compile check sees an empty
    /// component, so the speed-line fallback of MotionBlurDriver is what remains without URP.
    /// </summary>
    [DefaultExecutionOrder(306)]
    public sealed class MotionBlurVolumeBinder : MonoBehaviour
    {
        [Tooltip("Multiplier on the driver's 0..1 intensity before it is written to the override.")] [Range(0f, 1f)] public float maxIntensity = 1f;
        [Tooltip("URP motion blur clamp (fraction of the screen the blur may cover).")] [Range(0f, 0.2f)] public float clamp = 0.05f;
        [Tooltip("URP motion blur quality: 0 = Low, 1 = Medium, 2 = High.")] [Range(0, 2)] public int quality = 1;
        [Tooltip("Priority of the global volume (higher wins over scene volumes).")] public float volumePriority = 10f;
        [Tooltip("Below this intensity the override is disabled entirely (saves the pass).")] public float disableBelow = 0.005f;

        /// <summary>True when a URP volume was created and is being driven.</summary>
        public bool IsBound { get; private set; }
        /// <summary>Last intensity written to the override (0 when unbound).</summary>
        public float AppliedIntensity { get; private set; }

#if UNITY_RENDER_PIPELINE_UNIVERSAL
        Volume volume;
        VolumeProfile profile;
        MotionBlur blur;

        void Awake()
        {
            var go = new GameObject("MotionBlurVolume");
            go.transform.SetParent(transform, false);
            volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = volumePriority;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "RuntimeMotionBlur";
            volume.sharedProfile = profile;
            blur = profile.Add<MotionBlur>(true);
            blur.mode.value = MotionBlurMode.CameraOnly;
            blur.quality.value = (MotionBlurQuality)Mathf.Clamp(quality, 0, 2);
            blur.intensity.value = 0f;
            blur.clamp.value = clamp;
            blur.active = false;
            var cam = GetComponent<Camera>();
            if (cam != null)
            {
                var data = cam.GetUniversalAdditionalCameraData();
                if (data != null) data.renderPostProcessing = true;
            }
            IsBound = true;
        }

        void LateUpdate()
        {
            if (blur == null) return;
            float v = MotionBlurDriver.BlurEnabled ? Mathf.Clamp01(MotionBlurDriver.Current) * maxIntensity : 0f;
            if (!Mathf.Approximately(v, AppliedIntensity))
            {
                AppliedIntensity = v;
                blur.intensity.value = v;
                blur.active = v >= disableBelow;
            }
        }

        void OnDestroy()
        {
            if (profile != null) Destroy(profile);
            IsBound = false;
        }
#else
        void Awake()
        {
            IsBound = false;
            AppliedIntensity = 0f;
        }
#endif
    }
}

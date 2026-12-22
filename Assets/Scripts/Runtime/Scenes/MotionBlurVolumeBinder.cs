using UnityEngine;
#if UNITY_RENDER_PIPELINE_UNIVERSAL
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
#endif

namespace NoHesi.Scenes
{
    /// <summary>
    /// Copies the Camera area's <see cref="MotionBlurDriver.Current"/> into a URP MotionBlur override on a global
    /// Volume created in code, and runs the camera's post-processing pass only while the blur is allowed (setting on
    /// and tier above Low). The URP-dependent body is compiled when UNITY_RENDER_PIPELINE_UNIVERSAL is defined (set by
    /// the NoHesi.Scenes assembly definition's versionDefines when the URP package is installed; the dotnet compile
    /// check defines it too and builds against its URP API shim).
    /// <para>
    /// The driver's own speed lines only run when the settings disable the blur. Whenever no volume is being driven
    /// (URP absent, this component disabled or destroyed, or a bootstrap that switched the binding off and called
    /// <see cref="UseSpeedLines"/>), the binder tells the driver to emit them regardless, so the game never ends up
    /// with neither effect at speed.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(306)]
    public sealed class MotionBlurVolumeBinder : MonoBehaviour
    {
        [Tooltip("Multiplier on the driver's 0..1 intensity before it is written to the override.")] [Range(0f, 1f)] public float maxIntensity = 1f;
        [Tooltip("URP motion blur clamp (fraction of the screen the blur may cover).")] [Range(0f, 0.2f)] public float clamp = 0.05f;
        [Tooltip("URP motion blur quality: 0 = Low, 1 = Medium, 2 = High.")] [Range(0, 2)] public int quality = 1;
        [Tooltip("Priority of the global volume (higher wins over scene volumes).")] public float volumePriority = 10f;
        [Tooltip("Below this intensity the override is disabled entirely (saves the blur pass).")] public float disableBelow = 0.005f;
        [Tooltip("Switch the camera's post-processing pass off while the blur is not allowed (Low tier, or motion blur off in the settings), so those players do not pay for a full-screen pass that does nothing. Untick when other volume overrides (bloom, colour grading) are added to the scene.")] public bool managePostProcessing = true;

        /// <summary>True when a URP volume was created and is being driven.</summary>
        public bool IsBound { get; private set; }
        /// <summary>Last intensity written to the override (0 when unbound).</summary>
        public float AppliedIntensity { get; private set; }
        /// <summary>Whether this binder currently has the camera's post-processing pass switched on.</summary>
        public bool PostProcessingOn { get; private set; }
        /// <summary>True while the driver on this camera has been told to emit speed lines because no volume is driven.</summary>
        public bool SpeedLinesForced { get; private set; }

        MotionBlurDriver driver;
        bool driverLinesAlways;

        /// <summary>
        /// For a camera that will have no binder at all (a bootstrap with the volume binding switched off): the driver's
        /// speed lines become the speed effect whatever the saved motion-blur setting says.
        /// </summary>
        public static void UseSpeedLines(GameObject camera)
        {
            if (camera == null) return;
            var d = camera.GetComponent<MotionBlurDriver>();
            if (d != null) d.speedLinesAlways = true;
        }

        void ForceSpeedLines(bool force)
        {
            if (force == SpeedLinesForced) return;
            if (driver == null) driver = GetComponent<MotionBlurDriver>();
            if (driver == null) return;
            if (force)
            {
                driverLinesAlways = driver.speedLinesAlways;
                driver.speedLinesAlways = true;
            }
            else driver.speedLinesAlways = driverLinesAlways;
            SpeedLinesForced = force;
        }

#if UNITY_RENDER_PIPELINE_UNIVERSAL
        Volume volume;
        VolumeProfile profile;
        MotionBlur blur;
        UniversalAdditionalCameraData cameraData;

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
            if (cam != null) cameraData = cam.GetUniversalAdditionalCameraData();
            IsBound = true;
        }

        void OnEnable()
        {
            if (!IsBound) return;
            ForceSpeedLines(false);
            SetPostProcessing(!managePostProcessing || MotionBlurDriver.BlurEnabled);
        }

        void LateUpdate()
        {
            if (blur == null) return;
            bool allowed = MotionBlurDriver.BlurEnabled;
            // Follows the setting, not the speed: the pass stays on while blur is allowed so it does not toggle as the bike accelerates.
            bool wantPost = !managePostProcessing || allowed;
            if (wantPost != PostProcessingOn) SetPostProcessing(wantPost);
            float v = allowed ? Mathf.Clamp01(MotionBlurDriver.Current) * maxIntensity : 0f;
            if (!Mathf.Approximately(v, AppliedIntensity))
            {
                AppliedIntensity = v;
                blur.intensity.value = v;
                blur.active = v >= disableBelow;
            }
        }

        void SetPostProcessing(bool on)
        {
            PostProcessingOn = on;
            if (cameraData != null) cameraData.renderPostProcessing = on;
        }

        void OnDisable()
        {
            // Nothing drives the override while disabled: take the blur out and let the speed lines stand in.
            if (blur != null)
            {
                blur.intensity.value = 0f;
                blur.active = false;
            }
            AppliedIntensity = 0f;
            if (managePostProcessing) SetPostProcessing(false);
            ForceSpeedLines(true);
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

        void OnEnable() { ForceSpeedLines(true); }
#endif
    }
}

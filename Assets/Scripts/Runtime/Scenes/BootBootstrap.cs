using NoHesi.Audio;
using NoHesi.Core;
using NoHesi.Core.Scenes;
using NoHesi.Progression;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NoHesi.Scenes
{
    /// <summary>
    /// First scene in the build: creates the persistent SaveSystem, loads the save, applies the display and audio
    /// settings to the engine, optionally warms the procedural audio clip cache, then loads the main menu.
    /// </summary>
    public sealed class BootBootstrap : BootstrapBase
    {
        [Header("Flow")]
        [Tooltip("Scene loaded once the save and settings are applied.")] public string nextScene = "MainMenu";
        [Tooltip("Load the next scene automatically (off for tests).")] public bool loadNextScene = true;
        [Tooltip("Frames to wait before loading so the splash camera renders at least once.")] public int framesBeforeLoad = 1;

        [Header("Settings")]
        [Tooltip("Apply the saved graphics tier, v-sync and frame cap to QualitySettings/Application.")] public bool applyDisplaySettings = true;
        [Tooltip("Apply the saved master volume to the AudioListener.")] public bool applyAudioSettings = true;
        [Tooltip("Synthesise every procedural audio clip now so the gameplay scene starts without a hitch.")] public bool warmAudioClips = true;

        [Header("Splash")]
        [Tooltip("Background colour of the splash camera.")] public Color splashColor = new Color(0.02f, 0.02f, 0.04f);

        int framesWaited;
        bool loaded;

        public SaveSystem Save { get; private set; }
        public DisplaySettingsPlan AppliedPlan { get; private set; }
        public bool HasLoadedNextScene => loaded;

        protected override void Build()
        {
            Save = BootstrapUtil.EnsureSave();
            var settings = Save != null && Save.Data != null ? Save.Data.settings : new GameSettingsData();
            AppliedPlan = applyDisplaySettings
                ? BootstrapUtil.ApplySavedDisplay(Save)
                : DisplaySettings.Resolve(settings, QualitySettings.names != null ? QualitySettings.names.Length : 0);
            if (applyAudioSettings) AudioListener.volume = AppliedPlan.MasterVolume;
            if (warmAudioClips) ProceduralAudio.WarmAll();

            var cam = BootstrapUtil.CreateShowcaseCamera("SplashCamera", transform, splashColor, 60f);
            cam.clearFlags = CameraClearFlags.SolidColor;
        }

        /// <summary>Pushes a resolved plan into the engine (also used by tests and, through BootstrapUtil.ApplySavedDisplay, by every scene bootstrap).</summary>
        public static void ApplyDisplay(DisplaySettingsPlan plan)
        {
            int levels = QualitySettings.names != null ? QualitySettings.names.Length : 0;
            if (levels > 0 && QualitySettings.GetQualityLevel() != plan.QualityLevel) QualitySettings.SetQualityLevel(Mathf.Clamp(plan.QualityLevel, 0, levels - 1), true);
            QualitySettings.vSyncCount = plan.VSyncCount;
            Application.targetFrameRate = plan.TargetFrameRate;
        }

        void Update()
        {
            if (loaded || !loadNextScene) return;
            if (framesWaited++ < framesBeforeLoad) return;
            loaded = true;
            if (string.IsNullOrEmpty(nextScene) || !Application.CanStreamedLevelBeLoaded(nextScene))
            {
                Debug.LogError("[BootBootstrap] Scene '" + nextScene + "' is not in the build settings; staying in the boot scene.");
                return;
            }
            SceneManager.LoadScene(nextScene);
        }
    }
}

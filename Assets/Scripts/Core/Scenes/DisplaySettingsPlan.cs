using NoHesi.Core.UI;

namespace NoHesi.Core.Scenes
{
    /// <summary>What the boot scene applies to the engine from the saved settings.</summary>
    public struct DisplaySettingsPlan
    {
        /// <summary>Quality level index (0 = Low … count-1 = High).</summary>
        public int QualityLevel;
        /// <summary>QualitySettings.vSyncCount (0 = off, 1 = every v-blank).</summary>
        public int VSyncCount;
        /// <summary>Application.targetFrameRate (-1 = platform default / unlimited).</summary>
        public int TargetFrameRate;
        /// <summary>Whether the post-process motion blur should be active at all on this tier.</summary>
        public bool MotionBlur;
        /// <summary>0..1 audio master volume to apply to the listener.</summary>
        public float MasterVolume;
    }

    /// <summary>Resolves the saved GameSettingsData into engine-level values. Mirrors the rules of the Settings screen so boot and settings agree.</summary>
    public static class DisplaySettings
    {
        /// <summary>Default plan used when no save exists.</summary>
        public static DisplaySettingsPlan Resolve(GameSettingsData s, int qualityLevelCount)
        {
            if (s == null) s = new GameSettingsData();
            var plan = new DisplaySettingsPlan
            {
                QualityLevel = SettingsMath.QualityLevelFor(s.graphicsTier, qualityLevelCount),
                VSyncCount = s.vsync ? 1 : 0,
                TargetFrameRate = s.vsync ? -1 : (s.targetFrameRate > 0 ? s.targetFrameRate : -1),
                MotionBlur = s.motionBlur && s.graphicsTier != GraphicsTier.Low,
                MasterVolume = MathUtil.Clamp01(s.masterVolume)
            };
            return plan;
        }
    }
}

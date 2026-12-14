namespace NoHesi.Core.UI
{
    /// <summary>Small decisions the settings screen makes that are worth testing: quality level mapping, slider snapping, label text.</summary>
    public static class SettingsMath
    {
        /// <summary>
        /// Maps a graphics tier onto Unity's quality level index for a project with levelCount levels (Low = 0,
        /// Medium = middle, High and Ultra = last). The project ships three QualitySettings levels, so Ultra
        /// shares High's level and adds the scales of <see cref="UltraLodBiasScale"/> / <see cref="UltraShadowDistanceScale"/>
        /// plus the largest rain budget on top (design §15).
        /// </summary>
        public static int QualityLevelFor(GraphicsTier tier, int levelCount)
        {
            if (levelCount <= 1) return 0;
            switch (tier)
            {
                case GraphicsTier.Low: return 0;
                case GraphicsTier.High: return levelCount - 1;
                case GraphicsTier.Ultra: return levelCount - 1;
                default: return (levelCount - 1) / 2;
            }
        }

        /// <summary>LOD bias multiplier the Ultra preset applies on top of the top quality level.</summary>
        public const float UltraLodBiasScale = 1.5f;
        /// <summary>Shadow distance multiplier the Ultra preset applies on top of the top quality level (150 m → 200 m, design §15).</summary>
        public const float UltraShadowDistanceScale = 4f / 3f;

        /// <summary>Inverse of <see cref="QualityLevelFor"/>: which tier a quality index belongs to (the top level reads as High; Ultra is never inferred).</summary>
        public static GraphicsTier TierForQualityLevel(int level, int levelCount)
        {
            if (levelCount <= 1) return GraphicsTier.Medium;
            if (level <= 0) return GraphicsTier.Low;
            if (level >= levelCount - 1) return GraphicsTier.High;
            return GraphicsTier.Medium;
        }

        /// <summary>Snaps a slider value to a step and clamps to the range.</summary>
        public static float Snap(float value, float min, float max, float step)
        {
            if (step <= 0f) return MathUtil.Clamp(value, min, max);
            float snapped = min + MathUtil.Round((value - min) / step) * step;
            return MathUtil.Clamp(snapped, min, max);
        }

        /// <summary>Volume 0..1 shown as "80%".</summary>
        public static int VolumePercent(float volume01) => HudFormat.Percent(volume01);

        /// <summary>Steer sensitivity shown with one decimal as tenths (1.25 → 13 → "1.3").</summary>
        public static int SensitivityTenths(float sensitivity) => (int)MathUtil.Floor(MathUtil.Clamp(sensitivity, 0.1f, 3f) * 10f + 0.5f);

        public static string CameraModeLabel(CameraMode mode) => mode == CameraMode.FirstPerson ? "Helmet cam" : "Chase cam";
        public static string GraphicsTierLabel(GraphicsTier tier) => tier == GraphicsTier.Low ? "Low" : (tier == GraphicsTier.High ? "High" : (tier == GraphicsTier.Ultra ? "Ultra" : "Medium"));
        public static string RainQualityLabel(RainQuality q) => q == RainQuality.MatchPreset ? "Match preset" : q.ToString();
        public static string OnOffLabel(bool on) => on ? "On" : "Off";

        /// <summary>"1920 × 1080" or "Native" for 0 × 0.</summary>
        public static string ResolutionLabel(int width, int height) => width <= 0 || height <= 0 ? "Native" : width + " × " + height;

        /// <summary>
        /// Index of the entry after (width, height) in a resolution list, wrapping past the end to -1 = native.
        /// A size that is not in the list (or native) continues at the first entry; an empty list stays native.
        /// </summary>
        public static int NextResolutionIndex(int[] widths, int[] heights, int width, int height)
        {
            int n = widths == null || heights == null ? 0 : (widths.Length < heights.Length ? widths.Length : heights.Length);
            if (n == 0) return -1;
            for (int i = 0; i < n; i++)
                if (widths[i] == width && heights[i] == height) return i + 1 < n ? i + 1 : -1;
            return 0;
        }
        public static string UnitsLabel(SpeedUnit unit) => unit == SpeedUnit.Mph ? "MPH / miles" : "KM/H / km";

        public static CameraMode NextCameraMode(CameraMode mode) => mode == CameraMode.FirstPerson ? CameraMode.ThirdPerson : CameraMode.FirstPerson;
        public static GraphicsTier NextGraphicsTier(GraphicsTier tier) => tier == GraphicsTier.Low ? GraphicsTier.Medium : (tier == GraphicsTier.Medium ? GraphicsTier.High : (tier == GraphicsTier.High ? GraphicsTier.Ultra : GraphicsTier.Low));
        public static RainQuality NextRainQuality(RainQuality q) => q >= RainQuality.Ultra ? RainQuality.MatchPreset : q + 1;
        public static SpeedUnit NextUnit(SpeedUnit unit) => unit == SpeedUnit.Kmh ? SpeedUnit.Mph : SpeedUnit.Kmh;
    }
}

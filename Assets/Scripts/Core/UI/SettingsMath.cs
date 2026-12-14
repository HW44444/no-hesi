namespace NoHesi.Core.UI
{
    /// <summary>Small decisions the settings screen makes that are worth testing: quality level mapping, slider snapping, label text.</summary>
    public static class SettingsMath
    {
        /// <summary>Maps a graphics tier onto Unity's quality level index for a project with levelCount levels (Low = 0, High = last, Medium = middle).</summary>
        public static int QualityLevelFor(GraphicsTier tier, int levelCount)
        {
            if (levelCount <= 1) return 0;
            switch (tier)
            {
                case GraphicsTier.Low: return 0;
                case GraphicsTier.High: return levelCount - 1;
                default: return (levelCount - 1) / 2;
            }
        }

        /// <summary>Inverse of <see cref="QualityLevelFor"/>: which tier a quality index belongs to.</summary>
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
        public static string GraphicsTierLabel(GraphicsTier tier) => tier == GraphicsTier.Low ? "Low" : (tier == GraphicsTier.High ? "High" : "Medium");
        public static string UnitsLabel(SpeedUnit unit) => unit == SpeedUnit.Mph ? "MPH / miles" : "KM/H / km";

        public static CameraMode NextCameraMode(CameraMode mode) => mode == CameraMode.FirstPerson ? CameraMode.ThirdPerson : CameraMode.FirstPerson;
        public static GraphicsTier NextGraphicsTier(GraphicsTier tier) => tier == GraphicsTier.Low ? GraphicsTier.Medium : (tier == GraphicsTier.Medium ? GraphicsTier.High : GraphicsTier.Low);
        public static SpeedUnit NextUnit(SpeedUnit unit) => unit == SpeedUnit.Kmh ? SpeedUnit.Mph : SpeedUnit.Kmh;
    }
}

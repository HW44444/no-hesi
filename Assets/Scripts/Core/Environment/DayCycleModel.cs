using System;

namespace NoHesi.Core
{
    /// <summary>Named lighting state derived from the sun elevation.</summary>
    public enum DayState { Day, Sunset, Night, Sunrise }

    /// <summary>
    /// Continuous 24 h clock. Time01 runs 0 (midnight) → 0.5 (noon) → 1. Sun elevation is a cosine
    /// of the day fraction; the named state, night flag, neon factor and key-light factors are all
    /// derived from the elevation so the runtime only has to map them to colours.
    /// </summary>
    [Serializable]
    public sealed class DayCycleModel : ISimModel
    {
        /// <summary>Real minutes for one full game day. 0 or less freezes the clock.</summary>
        public float MinutesPerDay = 72f;
        /// <summary>Peak sun elevation at noon, degrees.</summary>
        public float MaxElevationDeg = 75f;
        /// <summary>Elevation above which the state is Day.</summary>
        public float DayElevationDeg = 15f;
        /// <summary>Elevation below which the state is Night.</summary>
        public float NightElevationDeg = -5f;
        /// <summary>Elevation at which the moon reaches full strength.</summary>
        public float MoonFullElevationDeg = -20f;

        public float Time01 { get; private set; } = 0.5f;

        public void Reset() { Time01 = 0.5f; }

        public void SetTime(float time01) { Time01 = Wrap(time01); }

        public void SetPreset(TimeOfDayPresetCore preset) { Time01 = PresetTime(preset); }

        public static float PresetTime(TimeOfDayPresetCore preset)
        {
            switch (preset)
            {
                case TimeOfDayPresetCore.Sunrise: return 0.262f;
                case TimeOfDayPresetCore.Sunset: return 0.738f;
                case TimeOfDayPresetCore.Night: return 0.97f;
                default: return 0.5f;
            }
        }

        public void Step(float dt)
        {
            if (MinutesPerDay <= 0f || dt <= 0f) return;
            Time01 = Wrap(Time01 + dt / (MinutesPerDay * 60f));
        }

        static float Wrap(float t)
        {
            t %= 1f;
            if (t < 0f) t += 1f;
            return t;
        }

        /// <summary>Sun elevation in degrees for a time of day: -Max at midnight, +Max at noon, 0 at 0.25 and 0.75.</summary>
        public float SunElevationDeg(float time01) => -MathUtil.Cos(time01 * MathUtil.TwoPi) * MaxElevationDeg;
        public float SunElevationDeg() => SunElevationDeg(Time01);

        /// <summary>Sun azimuth in degrees (0 = north/+Z, east at sunrise).</summary>
        public float SunAzimuthDeg(float time01) => 90f + (time01 - 0.25f) * 360f;
        public float SunAzimuthDeg() => SunAzimuthDeg(Time01);

        public DayState State(float time01)
        {
            float e = SunElevationDeg(time01);
            if (e >= DayElevationDeg) return DayState.Day;
            if (e <= NightElevationDeg) return DayState.Night;
            return time01 < 0.5f ? DayState.Sunrise : DayState.Sunset;
        }
        public DayState State() => State(Time01);

        public bool IsNight(float time01) => SunElevationDeg(time01) <= NightElevationDeg;
        public bool IsNight() => IsNight(Time01);

        /// <summary>0 in full day, 1 at night, linear in between: drives neon, street lamps and window lights.</summary>
        public float NeonFactor(float time01)
        {
            float e = SunElevationDeg(time01);
            return 1f - MathUtil.InverseLerp(NightElevationDeg, DayElevationDeg, e);
        }
        public float NeonFactor() => NeonFactor(Time01);

        /// <summary>0..1 key light strength: 0 below the night threshold, 1 above the day threshold.</summary>
        public float SunStrength(float time01) => MathUtil.SmoothStep(MathUtil.InverseLerp(NightElevationDeg, DayElevationDeg, SunElevationDeg(time01)));
        public float SunStrength() => SunStrength(Time01);

        /// <summary>0..1 moon strength: 0 above the night threshold, 1 once the sun is well below the horizon.</summary>
        public float MoonStrength(float time01) => MathUtil.SmoothStep(MathUtil.InverseLerp(NightElevationDeg, MoonFullElevationDeg, SunElevationDeg(time01)));
        public float MoonStrength() => MoonStrength(Time01);

        /// <summary>0..1 "golden hour" factor peaking when the sun sits on the horizon.</summary>
        public float HorizonGlow(float time01)
        {
            float e = SunElevationDeg(time01);
            float span = DayElevationDeg - NightElevationDeg;
            float mid = (DayElevationDeg + NightElevationDeg) * 0.5f;
            return MathUtil.Clamp01(1f - MathUtil.Abs(e - mid) / (span * 0.5f + 5f));
        }
        public float HorizonGlow() => HorizonGlow(Time01);
    }

    /// <summary>Core mirror of the runtime TimeOfDayPreset enum (same order).</summary>
    public enum TimeOfDayPresetCore { Day, Sunset, Night, Sunrise }
}

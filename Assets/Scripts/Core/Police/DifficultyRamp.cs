using System;

namespace NoHesi.Core.Police
{
    /// <summary>
    /// Tunables of the difficulty ramp (design §11). Distances in metres, times in seconds. The field defaults are the
    /// shipped values. What the difficulty does to traffic, road and weather is tuned where it is applied: SpawnPolicy
    /// and TrafficBrain settings, RoadLayoutSettings and the weather model.
    /// </summary>
    [Serializable]
    public sealed class DifficultySettings
    {
        /// <summary>Weight of the time term (design 0.6).</summary>
        public float TimeWeight = 0.6f;
        /// <summary>Time constant of the time term (design 300 s).</summary>
        public float TimeTauS = 300f;
        /// <summary>Weight of the distance term (design 0.4).</summary>
        public float DistanceWeight = 0.4f;
        /// <summary>Distance constant of the distance term (design 15 km).</summary>
        public float DistanceTauM = 15000f;
        /// <summary>Ceiling of the difficulty (design 1).</summary>
        public float Cap = 1f;
        /// <summary>Overall scale; the "Chill" option uses 0.6.</summary>
        public float Scale = 1f;
        /// <summary>Fastest the live difficulty may rise (per second); 0.003 = 3 % per 10 s.</summary>
        public float MaxRisePerS = 0.003f;
        /// <summary>Multiplier on the police minimum speed at difficulty 1 (1 at difficulty 0). Only for runs that opt in: design §11 keeps the minimum independent of the difficulty.</summary>
        public float MinSpeedMultiplierAtMax = 1.1f;

        public DifficultySettings Clone() => (DifficultySettings)MemberwiseClone();
    }

    /// <summary>
    /// difficulty = clamp(0.6·(1 − e^−t/300) + 0.4·(1 − e^−d/15 km), 0, cap) · scale. The stateful stepper never lets the
    /// live value fall and rate-limits its rise so the pressure is felt as a slow tide rather than a step.
    /// </summary>
    public sealed class DifficultyRamp
    {
        readonly DifficultySettings s;

        public DifficultyRamp() : this(new DifficultySettings()) { }
        public DifficultyRamp(DifficultySettings settings) { s = settings ?? new DifficultySettings(); Reset(); }

        public DifficultySettings Settings => s;
        /// <summary>Live (rate-limited, non-decreasing) difficulty.</summary>
        public float Current { get; private set; }
        /// <summary>Unlimited target the formula gives for the last inputs.</summary>
        public float Target { get; private set; }
        /// <summary>Multiplier on the police minimum speed at the live difficulty.</summary>
        public float MinSpeedMultiplier => MathUtil.Lerp(1f, s.MinSpeedMultiplierAtMax, Current);

        /// <summary>The design formula for a run time and distance, capped and scaled.</summary>
        public static float Evaluate(DifficultySettings s, float elapsedS, float distanceM)
        {
            float t = MathUtil.Max(0f, elapsedS);
            float d = MathUtil.Max(0f, distanceM);
            float timeTerm = s.TimeTauS > 0f ? 1f - MathUtil.Exp(-t / s.TimeTauS) : 1f;
            float distTerm = s.DistanceTauM > 0f ? 1f - MathUtil.Exp(-d / s.DistanceTauM) : 1f;
            float raw = s.TimeWeight * timeTerm + s.DistanceWeight * distTerm;
            float capped = MathUtil.Clamp(raw, 0f, MathUtil.Clamp01(s.Cap));
            return MathUtil.Clamp01(capped * MathUtil.Max(0f, s.Scale));
        }

        public float Evaluate(float elapsedS, float distanceM) => Evaluate(s, elapsedS, distanceM);

        public void Reset() { Current = 0f; Target = 0f; }

        /// <summary>Advances the live difficulty toward the formula's value, never down and never faster than MaxRisePerS.</summary>
        public float Step(float dt, float elapsedS, float distanceM)
        {
            Target = Evaluate(s, elapsedS, distanceM);
            if (dt > 0f)
            {
                float maxStep = s.MaxRisePerS > 0f ? s.MaxRisePerS * dt : float.PositiveInfinity;
                float next = MathUtil.Min(Target, Current + maxStep);
                if (next > Current) Current = next;
            }
            return Current;
        }
    }
}

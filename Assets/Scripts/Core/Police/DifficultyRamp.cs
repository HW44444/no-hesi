using System;

namespace NoHesi.Core.Police
{
    /// <summary>Tunables of the difficulty ramp (design §11). Distances in metres, times in seconds.</summary>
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

        // Derived parameters at difficulty 0 and 1 (design §11 table).
        public float DensityAtMin = 6f, DensityAtMax = 16f;
        public float LaneDropsPerKmAtMin = 0.15f, LaneDropsPerKmAtMax = 0.6f;
        public float LowLaneProbabilityAtMin = 0.2f, LowLaneProbabilityAtMax = 0.55f;
        public float MistakeRateAtMin = 0.05f, MistakeRateAtMax = 0.5f;
        public float SpeedVariationAtMin = 0.06f, SpeedVariationAtMax = 0.18f;
        public float SportsWeightAtMax = 3f;
        public float TruckWeightAtMax = 2f;
        public float HeadwayScaleAtMax = 0.6f;
        public float RainProbabilityAtMin = 0.15f, RainProbabilityAtMax = 0.4f;
        /// <summary>Multiplier on the police minimum speed at difficulty 1 (1 at difficulty 0).</summary>
        public float MinSpeedMultiplierAtMax = 1.1f;

        public DifficultySettings Clone() => (DifficultySettings)MemberwiseClone();
    }

    /// <summary>Every tunable the ramp drives, for one difficulty value.</summary>
    public struct DifficultyOutputs
    {
        public float Difficulty01;
        /// <summary>Vehicles per km per lane.</summary>
        public float TrafficDensityPerKmPerLane;
        /// <summary>Density relative to difficulty 0 (1 → 2.67 with the design values).</summary>
        public float TrafficDensityMultiplier;
        public float LaneDropsPerKm;
        /// <summary>Lane-drop frequency relative to difficulty 0 (1 → 4).</summary>
        public float LaneDropFrequencyMultiplier;
        public float LowLaneProbability;
        /// <summary>0..1: how aggressive the AI drives (0 = relaxed headways, 1 = tailgating).</summary>
        public float AiAggressiveness;
        /// <summary>Headway scale handed to the traffic brains (1 → 0.6).</summary>
        public float HeadwayScale;
        /// <summary>Driver mistakes per vehicle per minute (ease-in).</summary>
        public float MistakeRatePerMinute;
        /// <summary>Cruise-speed σ as a fraction of the mean.</summary>
        public float SpeedVariation;
        public float SportsSpawnWeight;
        public float TruckSpawnWeight;
        public float RainProbability;
        /// <summary>Multiplier on the police minimum speed.</summary>
        public float MinSpeedMultiplier;
    }

    /// <summary>
    /// difficulty = clamp(0.6·(1 − e^−t/300) + 0.4·(1 − e^−d/15 km), 0, cap) · scale, plus the derived
    /// parameters of the design §11 table. The stateful stepper never lets the live value fall and
    /// rate-limits its rise so the pressure is felt as a slow tide rather than a step.
    /// </summary>
    public sealed class DifficultyRamp
    {
        readonly DifficultySettings s;
        DifficultyOutputs outputs;

        public DifficultyRamp() : this(new DifficultySettings()) { }
        public DifficultyRamp(DifficultySettings settings) { s = settings ?? new DifficultySettings(); Reset(); }

        public DifficultySettings Settings => s;
        /// <summary>Live (rate-limited, non-decreasing) difficulty.</summary>
        public float Current { get; private set; }
        /// <summary>Unlimited target the formula gives for the last inputs.</summary>
        public float Target { get; private set; }
        public DifficultyOutputs Outputs => outputs;

        // ------------------------------------------------------------------ pure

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

        /// <summary>Mistake rate with the design's ease-in (d²) shape.</summary>
        public static float MistakeRate(DifficultySettings s, float d01)
        {
            float d = MathUtil.Clamp01(d01);
            return MathUtil.Lerp(s.MistakeRateAtMin, s.MistakeRateAtMax, d * d);
        }

        /// <summary>Fills every derived parameter for a difficulty value.</summary>
        public static void Derive(DifficultySettings s, float difficulty01, ref DifficultyOutputs o)
        {
            float d = MathUtil.Clamp01(difficulty01);
            o.Difficulty01 = d;
            o.TrafficDensityPerKmPerLane = MathUtil.Lerp(s.DensityAtMin, s.DensityAtMax, d);
            o.TrafficDensityMultiplier = s.DensityAtMin > 0f ? o.TrafficDensityPerKmPerLane / s.DensityAtMin : 1f;
            o.LaneDropsPerKm = MathUtil.Lerp(s.LaneDropsPerKmAtMin, s.LaneDropsPerKmAtMax, d);
            o.LaneDropFrequencyMultiplier = s.LaneDropsPerKmAtMin > 0f ? o.LaneDropsPerKm / s.LaneDropsPerKmAtMin : 1f;
            o.LowLaneProbability = MathUtil.Lerp(s.LowLaneProbabilityAtMin, s.LowLaneProbabilityAtMax, d);
            o.AiAggressiveness = d;
            o.HeadwayScale = MathUtil.Lerp(1f, s.HeadwayScaleAtMax, d);
            o.MistakeRatePerMinute = MistakeRate(s, d);
            o.SpeedVariation = MathUtil.Lerp(s.SpeedVariationAtMin, s.SpeedVariationAtMax, d);
            o.SportsSpawnWeight = MathUtil.Lerp(1f, s.SportsWeightAtMax, d);
            o.TruckSpawnWeight = MathUtil.Lerp(1f, s.TruckWeightAtMax, d);
            o.RainProbability = MathUtil.Lerp(s.RainProbabilityAtMin, s.RainProbabilityAtMax, d);
            o.MinSpeedMultiplier = MathUtil.Lerp(1f, s.MinSpeedMultiplierAtMax, d);
        }

        public static DifficultyOutputs Derive(DifficultySettings s, float difficulty01)
        {
            var o = new DifficultyOutputs();
            Derive(s, difficulty01, ref o);
            return o;
        }

        // ------------------------------------------------------------------ state

        public void Reset()
        {
            Current = 0f; Target = 0f;
            Derive(s, 0f, ref outputs);
        }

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
            Derive(s, Current, ref outputs);
            return Current;
        }
    }
}

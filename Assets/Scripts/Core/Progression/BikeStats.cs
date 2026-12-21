namespace NoHesi.Core
{
    /// <summary>The nine garage stat bars of design §13.2.</summary>
    public enum BikeStat { Power, Torque, Weight, Acceleration, TopSpeed, Braking, Handling, LeanResponse, Wheelie }

    /// <summary>
    /// Measured numbers of a bike as specified (stock or with upgrades applied): what the roster table of design
    /// §12.3 lists, obtained from the same Core models the game rides on rather than typed in. The shop compares
    /// two of these (design §13.2 "comparisons against the selected bike"); the garage shows them as bars.
    /// </summary>
    public struct BikeStats
    {
        public float PowerHp;
        public float TorqueNm;
        /// <summary>Wet mass without the rider (kg).</summary>
        public float MassKg;
        /// <summary>Full-throttle 0–100 km/h (s).</summary>
        public float ZeroTo100S;
        public float TopSpeedKmh;
        /// <summary>Stopping distance from 100 km/h with both brakes on a dry road (m).</summary>
        public float Braking100To0M;
        /// <summary>Lean response at 100 km/h: time from a full steer input to 63 % of a 30° lean (s).</summary>
        public float TauLeanS;
        public float HandlingRating;     // 0..10 from the spec
        public float WheelieRating;      // 0..10 from the spec
        public float BalancePointDeg;

        /// <summary>Bar fill 0..1 for a stat (fuller is always better: lighter, quicker, shorter).</summary>
        public float Bar(BikeStat stat)
        {
            switch (stat)
            {
                case BikeStat.Power: return MathUtil.Clamp01(PowerHp / BikeStatsCalculator.BarPowerHp);
                case BikeStat.Torque: return MathUtil.Clamp01(TorqueNm / BikeStatsCalculator.BarTorqueNm);
                case BikeStat.Weight: return MathUtil.Clamp01(MathUtil.InverseLerp(BikeStatsCalculator.BarMassHeavyKg, BikeStatsCalculator.BarMassLightKg, MassKg));
                case BikeStat.Acceleration: return MathUtil.Clamp01(MathUtil.InverseLerp(BikeStatsCalculator.BarAccelSlowS, BikeStatsCalculator.BarAccelQuickS, ZeroTo100S));
                case BikeStat.TopSpeed: return MathUtil.Clamp01(MathUtil.InverseLerp(BikeStatsCalculator.BarTopSpeedLowKmh, BikeStatsCalculator.BarTopSpeedHighKmh, TopSpeedKmh));
                case BikeStat.Braking: return MathUtil.Clamp01(MathUtil.InverseLerp(BikeStatsCalculator.BarBrakingLongM, BikeStatsCalculator.BarBrakingShortM, Braking100To0M));
                case BikeStat.Handling: return MathUtil.Clamp01(HandlingRating / 10f);
                case BikeStat.LeanResponse: return MathUtil.Clamp01(MathUtil.InverseLerp(BikeStatsCalculator.BarTauSlowS, BikeStatsCalculator.BarTauQuickS, TauLeanS));
                default: return MathUtil.Clamp01(WheelieRating / 10f);
            }
        }
    }

    /// <summary>Signed difference of a candidate bike against a reference (candidate − reference).</summary>
    public struct BikeStatsDelta
    {
        public float PowerHp, TorqueNm, MassKg, ZeroTo100S, TopSpeedKmh, Braking100To0M, TauLeanS;
    }

    public static class BikeStatsCalculator
    {
        public const int StatCount = 9;
        public const float HundredKmhMs = 100f / 3.6f;
        /// <summary>Lean angle of the lean-response measurement (deg) and the fraction of it that defines τ.</summary>
        public const float TauLeanTargetDeg = 30f, TauFraction = 0.632f;

        // Bar scales: the values at which a bar is empty / full (chosen to span the roster with headroom for upgrades).
        public const float BarPowerHp = 250f, BarTorqueNm = 190f;
        public const float BarMassHeavyKg = 260f, BarMassLightKg = 150f;
        public const float BarAccelSlowS = 7f, BarAccelQuickS = 2.4f;
        public const float BarTopSpeedLowKmh = 120f, BarTopSpeedHighKmh = 340f;
        public const float BarBrakingLongM = 52f, BarBrakingShortM = 30f;
        public const float BarTauSlowS = 0.40f, BarTauQuickS = 0.22f;

        static readonly string[] statNames = { "Power", "Torque", "Weight", "Acceleration", "Top speed", "Braking", "Handling", "Lean response", "Wheelie" };

        public static string Name(BikeStat stat) => statNames[(int)stat];

        /// <summary>Runs the longitudinal and lean simulators on the spec. A few thousand model steps: call on demand and cache.</summary>
        public static BikeStats Compute(BikeSpec spec)
        {
            if (spec == null) return default;
            var lon = new LongitudinalSimulator(spec);
            var s = new BikeStats
            {
                PowerHp = spec.peakPowerHp,
                TorqueNm = spec.peakTorqueNm,
                MassKg = spec.massKg,
                ZeroTo100S = lon.TimeToSpeed(0f, HundredKmhMs, 20f),
                TopSpeedKmh = spec.topSpeedKmh,
                Braking100To0M = lon.BrakingDistance(HundredKmhMs, 1f, 1f, 15f),
                TauLeanS = TauLean(spec),
                HandlingRating = spec.ratingHandling,
                WheelieRating = spec.ratingWheelie,
                BalancePointDeg = spec.balancePointDeg,
            };
            return s;
        }

        /// <summary>Time (s) from a full steer step at 100 km/h to 63 % of a 30° lean, with the game's lean model.</summary>
        public static float TauLean(BikeSpec spec)
        {
            var sim = new LeanResponseSimulator(spec, new LeanModel(spec));
            var cfg = sim.Config; cfg.Dt = 0.002f; sim.Config = cfg;
            sim.Reset(HundredKmhMs);
            float target = TauLeanTargetDeg * TauFraction;
            while (sim.Time < 3f)
            {
                sim.Step(1f);
                if (MathUtil.Abs(sim.LeanDeg) >= target) return sim.Time;
            }
            return 3f;
        }

        public static BikeStatsDelta Delta(in BikeStats candidate, in BikeStats reference) => new BikeStatsDelta
        {
            PowerHp = candidate.PowerHp - reference.PowerHp,
            TorqueNm = candidate.TorqueNm - reference.TorqueNm,
            MassKg = candidate.MassKg - reference.MassKg,
            ZeroTo100S = candidate.ZeroTo100S - reference.ZeroTo100S,
            TopSpeedKmh = candidate.TopSpeedKmh - reference.TopSpeedKmh,
            Braking100To0M = candidate.Braking100To0M - reference.Braking100To0M,
            TauLeanS = candidate.TauLeanS - reference.TauLeanS,
        };

        /// <summary>Cache key for a bike with its upgrade levels (the stats only change when one of them does).</summary>
        public static string CacheKey(string bikeId, BikeUpgradeState upgrades)
        {
            if (upgrades == null) return (bikeId ?? "") + ":000000";
            return (bikeId ?? "") + ":" + Digit(upgrades.engine) + Digit(upgrades.ecu) + Digit(upgrades.suspension) + Digit(upgrades.brakes) + Digit(upgrades.tires) + Digit(upgrades.handling);
        }

        static char Digit(int level) => (char)('0' + MathUtil.Clamp(level, 0, 9));
    }
}

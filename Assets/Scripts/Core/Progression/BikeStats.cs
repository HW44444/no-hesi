namespace NoHesi.Core
{
    /// <summary>The nine garage stat bars of design §13.2.</summary>
    public enum BikeStat { Power, Torque, Weight, Acceleration, TopSpeed, Braking, Handling, LeanResponse, Wheelie }

    /// <summary>
    /// The numbers of a bike as specified (stock or with upgrades applied) that the roster table of design §12.3 lists.
    /// Acceleration, braking and lean response are measured with the same Core models the game rides on; power, torque,
    /// mass, top speed, balance point and the two 0..10 ratings are read from the spec, where <see cref="UpgradeCatalog"/>
    /// has already applied the upgrades (BikeCatalogTests keeps the listed top speeds honest). The shop compares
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
        /// <summary>Lean response at 100 km/h: the time constant τ of a step to a 30° lean, i.e. the time to 63 % of it (s).</summary>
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
        /// <summary>Commanded lean angle of the lean-response measurement (deg) and the fraction of it that defines τ.</summary>
        public const float TauLeanTargetDeg = 30f, TauFraction = 0.632f;

        // Bar scales: the values at which a bar is empty / full (chosen to span the roster with headroom for upgrades).
        public const float BarPowerHp = 250f, BarTorqueNm = 190f;
        public const float BarMassHeavyKg = 260f, BarMassLightKg = 150f;
        public const float BarAccelSlowS = 7f, BarAccelQuickS = 2.4f;
        public const float BarTopSpeedLowKmh = 120f, BarTopSpeedHighKmh = 340f;
        public const float BarBrakingLongM = 52f, BarBrakingShortM = 30f;
        public const float BarTauSlowS = 0.44f, BarTauQuickS = 0.20f;

        /// <summary>Share of the peak grip an ABS stop uses at vanishing intervention, and how much of it full intervention costs: a stronger
        /// system releases the brake at less slip, further from the tyre's peak. Fitted to the wheel-level simulation of AbsModel
        /// and TireModel; UpgradeEffectTests checks the fit.</summary>
        public const float AbsUtilisationAtZero = 0.865f, AbsUtilisationLoss = 0.275f;

        static readonly string[] statNames = { "Power", "Torque", "Weight", "Acceleration", "Top speed", "Braking", "Handling", "Lean response", "Wheelie" };

        public static string Name(BikeStat stat) => statNames[(int)stat];

        /// <summary>Runs the longitudinal and lean simulators on the spec. A few thousand model steps: call on demand and cache.</summary>
        public static BikeStats Compute(BikeSpec spec)
        {
            if (spec == null) return default;
            var cfg = LongitudinalSimulator.Settings.Default;
            cfg.AbsGripUtilisation = AbsGripUtilisation(spec.absStrength);
            var lon = new LongitudinalSimulator(spec, cfg);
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

        /// <summary>Average share of the peak grip (0..1) a full-lever stop uses with an ABS of the given strength.</summary>
        public static float AbsGripUtilisation(float absStrength) => AbsUtilisationAtZero - AbsUtilisationLoss * MathUtil.Clamp01(absStrength);

        /// <summary>
        /// Lean time constant τ (s) at 100 km/h, design §12.3: the bars are stepped to the input whose target is a 30° lean and the
        /// time to 63 % of it is taken, with the game's lean model. (A full-steer flick would mostly measure the start of the
        /// roll, where every bike accelerates alike.)
        /// </summary>
        public static float TauLean(BikeSpec spec)
        {
            var model = new LeanModel(spec);
            var sim = new LeanResponseSimulator(spec, model);
            var cfg = sim.Config; cfg.Dt = 0.002f; sim.Config = cfg;
            float lo = 0f, hi = 1f;
            for (int i = 0; i < 16; i++)
            {
                float mid = 0.5f * (lo + hi);
                if (model.TargetLeanDeg(mid, HundredKmhMs, 1f) < TauLeanTargetDeg) lo = mid; else hi = mid;
            }
            sim.Reset(HundredKmhMs);
            float reached = TauLeanTargetDeg * TauFraction;
            while (sim.Time < 3f)
            {
                sim.Step(hi);
                if (MathUtil.Abs(sim.LeanDeg) >= reached) return sim.Time;
            }
            return 3f;
        }

        /// <summary>
        /// How far the engine can lift the front wheel in a gear: the largest ratio, over the rev range, of the full-throttle
        /// thrust to the thrust that just unloads the front wheel (drag, aerodynamic lift and rolling resistance included, rider
        /// weight −1 back .. +1 forward as the wheelie system applies it). Above 1 the bike power-wheelies there.
        /// </summary>
        public static float PeakLiftRatio(BikeSpec spec, int gear, float riderWeight)
        {
            if (spec == null || spec.OverallRatio(gear) <= 0f) return 0f;
            var lon = new LongitudinalSimulator(spec);
            new BalancePointModel(spec).RiderOffset(riderWeight, out float offsetY, out float offsetZ);
            float thrustPerNm = spec.OverallRatio(gear) * MathUtil.Clamp(spec.drivelineEfficiency, 0.1f, 1f) / MathUtil.Max(0.05f, spec.wheelRadiusM);
            float msPerRpm = Units.RpmToRadPerSec(1f) / spec.OverallRatio(gear) * spec.wheelRadiusM;
            float limit = spec.redlineRpm - EngineModel.Settings.Default.LimiterSoftBandRpm * spec.limiterSoftBandScale;
            float best = 0f;
            for (float rpm = spec.idleRpm * 1.5f; rpm <= limit; rpm += 50f)
            {
                float v = rpm * msPerRpm;
                var load = lon.Weight.Compute(new WeightTransferModel.Input { SpeedMs = v, RiderWeight = riderWeight, RiderOffset = new PhysicsVec3(0f, offsetY, offsetZ) });
                float drag = 0.5f * BikeCatalog.AirDensity * load.CdA * v * v;
                float rolling = spec.rollingResistance * spec.TotalMassKg * MathUtil.Gravity;
                float needed = lon.WheelieThrustN(load, drag, rolling, v);
                float ratio = spec.EngineTorque(rpm, 1f) * thrustPerNm / MathUtil.Max(1f, needed);
                if (ratio > best) best = ratio;
            }
            return best;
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

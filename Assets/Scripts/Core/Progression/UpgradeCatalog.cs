using System;

namespace NoHesi.Core
{
    /// <summary>
    /// Six upgrade tracks × three tiers (design.md §12.4). Prices are a fraction of the bike price
    /// (8 / 15 / 25 %), floored at <see cref="Settings.MinimumBikeValue"/> so the free starter bike still
    /// has meaningful upgrade prices. <see cref="Apply"/> produces a modified <b>copy</b> of a
    /// <see cref="BikeSpec"/>; the input is never touched. Every effect composes with any
    /// catalog bike, and a higher tier is never worse on the road: UpgradeEffectTests measures stopping distance,
    /// acceleration, top speed and lean response per tier on every bike instead of trusting the fields.
    /// The 0..10 shop ratings follow the upgrades too (<see cref="ApplyRatings"/>).
    /// </summary>
    public static class UpgradeCatalog
    {
        public const int MaxLevel = 3;
        public const int CategoryCount = 6;

        /// <summary>Tunables of the upgrade system. Change through <see cref="Current"/>; the defaults are the design values.</summary>
        [Serializable]
        public sealed class Settings
        {
            /// <summary>Price fraction of the bike price per tier (index 0 = tier 1).</summary>
            public float[] PriceFractions = { 0.08f, 0.15f, 0.25f };
            /// <summary>Bike value used for pricing when the bike is cheaper than this (the free starter bike).</summary>
            public long MinimumBikeValue = 6000;

            // Engine
            public float[] EngineTorqueGain = { 0.06f, 0.12f, 0.18f };
            public float EngineTier3RedlineRpm = 300f;

            // ECU
            /// <summary>How much of each torque-curve dip is filled per tier (0 = none, 1 = flat to the neighbours' average).</summary>
            public float[] EcuCurveSmoothing = { 0.5f, 0.75f, 1.0f };
            public float EcuQuickshifterShiftTimeS = 0.05f;
            public float EcuTier3RedlineHeadroomRpm = 200f;
            public float EcuTier3EngineBrakingScale = 0.85f;
            /// <summary>Throttle map sharpness from tier 1 on (design: 0.8 → 1.0). Never lowers a bike that is already sharper.</summary>
            public float EcuThrottleMapSharpness = 1.0f;
            /// <summary>Tier 3 traction control: rear slip target (design: 15 %).</summary>
            public float EcuTier3TractionControlSlip = 0.15f;
            /// <summary>Tier 3 launch control: hold rpm as a fraction of the redline on a bike whose launch is limited by engine torque
            /// (neutral lift ratio in first at or below <see cref="EcuTier3LaunchLiftRatioLow"/>): the clutch then bites near the torque peak.</summary>
            public float EcuTier3LaunchRpmFraction = 0.55f;
            /// <summary>Hold rpm fraction on a bike whose launch is limited by the front wheel lifting (lift ratio at or above
            /// <see cref="EcuTier3LaunchLiftRatioHigh"/>). Extra torque buys nothing there, and a higher rpm only adds the time the
            /// engine needs to spin up to it when the throttle is opened from idle.</summary>
            public float EcuTier3LaunchRpmFractionLiftLimited = 0.38f;
            /// <summary>Lift ratios (thrust over the thrust that lifts the front, first gear, neutral rider) between which the hold rpm is blended.</summary>
            public float EcuTier3LaunchLiftRatioLow = 1.15f, EcuTier3LaunchLiftRatioHigh = 1.30f;
            /// <summary>Tier 3 "rev limiter softer": multiplier on the soft limiter band. Capped in Apply so the band never reaches below
            /// the automatic gearbox's upshift rpm, where it would hold the bike in the lower gear.</summary>
            public float EcuTier3LimiterSoftBandScale = 1.5f;

            // Suspension
            public float[] SuspensionSpringGain = { 0.10f, 0.20f, 0.30f };
            public float[] SuspensionDamperGain = { 0.15f, 0.30f, 0.45f };
            public float[] SuspensionTravelGain = { 0.0f, 0.04f, 0.08f };
            /// <summary>Quicker lean (design: −5/−10/−15 %): in the lean model the roll-rate cap is the lever, so the lean rate is raised by
            /// this fraction, about twice the change of τ_lean it gives.</summary>
            public float[] SuspensionLeanRateGain = { 0.08f, 0.18f, 0.30f };

            // Brakes
            public float[] BrakeTorqueGain = { 0.10f, 0.20f, 0.30f };
            /// <summary>Fraction by which the ABS intervention (absStrength) is reduced. The factory systems release the brake at 12–16 % slip,
            /// short of the tyre's grip peak at 20 %; a sport calibration steps in later, so the wheel works closer to the peak and the
            /// stop gets shorter. Never 0 (0 = no ABS). Beyond about 0.75 the release becomes so slow that the first grab of the
            /// stronger brakes locks the front for a third of a second on wet paint.</summary>
            public float[] BrakeAbsInterventionCut = { 0.25f, 0.45f, 0.70f };

            // Tyres (1.25 → 1.29 / 1.33 / 1.38 dry, 0.62 → 0.66 / 0.69 / 0.72 wet floor)
            public float[] TireDryGripGain = { 0.032f, 0.064f, 0.104f };
            public float[] TireWetGripGain = { 0.065f, 0.113f, 0.161f };
            public float[] TireStiffnessGain = { 0.05f, 0.10f, 0.15f };
            public float[] TireWarmupReduction = { 0.10f, 0.20f, 0.35f };

            // Handling
            /// <summary>Roll-rate cap. Race geometry (tier 3) must make the 45° lean response at least 10 % quicker (design scenario 5).</summary>
            public float[] HandlingLeanRateGain = { 0.04f, 0.10f, 0.35f };
            public float[] HandlingSteerResponseGain = { 0.02f, 0.05f, 0.10f };
            public float[] HandlingCountersteerGain = { 0.03f, 0.06f, 0.10f };
            /// <summary>Steering damper: raises leanDamping and, by the same share, leanResponse. The lean model turns their ratio into the
            /// roll-rate demand, so together they track the rider's command more firmly; damping alone would slow the lean.</summary>
            public float[] HandlingDampingGain = { 0.15f, 0.15f, 0.15f };
            public float[] HandlingSelfRightingGain = { 0.0f, 0.0f, 0.10f };
            public float[] HandlingMassReductionKg = { 0f, 2.5f, 5f };
            public float[] HandlingWheelMassReduction = { 0f, 0.08f, 0.12f };
        }

        static Settings current = new Settings();

        /// <summary>Active tunables. Never null; assigning null restores the defaults.</summary>
        public static Settings Current
        {
            get => current;
            set => current = value ?? new Settings();
        }

        static readonly string[] names = { "Engine", "ECU", "Suspension", "Brakes", "Tyres", "Handling" };
        static readonly string[][] tierNames =
        {
            new[] { "Stage 1 map & intake", "Stage 2 exhaust & cams", "Stage 3 race build" },
            new[] { "Sharp throttle map", "Quickshifter", "Launch & traction control" },
            new[] { "Sport springs", "Adjustable damping", "Race suspension" },
            new[] { "Sintered pads", "Braided lines", "Race calipers & ABS" },
            new[] { "Sport compound", "Supersport compound", "Race compound" },
            new[] { "Steering damper", "Lightweight wheels", "Race geometry" },
        };

        public static string Name(UpgradeCategory c) => names[(int)c];

        /// <summary>Display name of a tier (1..3) in a category.</summary>
        public static string TierName(UpgradeCategory c, int tier)
        {
            tier = MathUtil.Clamp(tier, 1, MaxLevel);
            return tierNames[(int)c][tier - 1];
        }

        /// <summary>Short description of what a tier does, for the shop.</summary>
        public static string TierDescription(UpgradeCategory c, int tier)
        {
            var s = current;
            int i = MathUtil.Clamp(tier, 1, MaxLevel) - 1;
            switch (c)
            {
                case UpgradeCategory.Engine:
                    return tier >= 3 ? $"+{Pct(s.EngineTorqueGain[i])} torque, +{s.EngineTier3RedlineRpm:0} rpm redline" : $"+{Pct(s.EngineTorqueGain[i])} torque across the curve";
                case UpgradeCategory.Ecu:
                    if (tier == 1) return $"Throttle map sharpness {Num(s.EcuThrottleMapSharpness)}: direct part-throttle response, same full-throttle power";
                    if (tier == 2) return $"Quickshifter: {s.EcuQuickshifterShiftTimeS * 1000f:0} ms clutchless shifts";
                    return $"Launch control (clutch in, throttle pinned: the revs wait at the launch rpm), traction control (rear slip held to {Pct(s.EcuTier3TractionControlSlip)}; fewer power wheelies when on), softer limiter with +{s.EcuTier3RedlineHeadroomRpm:0} rpm headroom";
                case UpgradeCategory.Suspension:
                    return $"+{Pct(s.SuspensionSpringGain[i])} spring, +{Pct(s.SuspensionDamperGain[i])} damping, +{Pct(s.SuspensionLeanRateGain[i])} lean rate";
                case UpgradeCategory.Brakes:
                    return $"+{Pct(s.BrakeTorqueGain[i])} brake torque, sport ABS that steps in later and works nearer the tyres' grip peak";
                case UpgradeCategory.Tires:
                    return $"+{Pct(s.TireDryGripGain[i])} dry grip, +{Pct(s.TireWetGripGain[i])} wet grip, {Pct(s.TireWarmupReduction[i])} faster warm-up";
                default:
                {
                    string text = "";
                    if (s.HandlingDampingGain[i] > 0f) text = Join(text, $"steering damper +{Pct(s.HandlingDampingGain[i])}");
                    if (s.HandlingLeanRateGain[i] > 0f) text = Join(text, $"+{Pct(s.HandlingLeanRateGain[i])} lean rate");
                    if (s.HandlingSteerResponseGain[i] > 0f) text = Join(text, $"+{Pct(s.HandlingSteerResponseGain[i])} steering");
                    if (s.HandlingSelfRightingGain[i] > 0f) text = Join(text, $"+{Pct(s.HandlingSelfRightingGain[i])} self-righting");
                    if (s.HandlingWheelMassReduction[i] > 0f) text = Join(text, $"{Pct(s.HandlingWheelMassReduction[i])} lighter wheels");
                    if (s.HandlingMassReductionKg[i] > 0f) text = Join(text, "−" + s.HandlingMassReductionKg[i].ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " kg");
                    return text.Length == 0 ? "" : char.ToUpperInvariant(text[0]) + text.Substring(1);
                }
            }
        }

        static string Join(string a, string b) => a.Length == 0 ? b : a + ", " + b;

        static string Num(float f) => f.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture);
        static string Pct(float f) => (f * 100f).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " %";

        /// <summary>Price of buying <paramref name="nextLevel"/> (1..3) for a bike worth <paramref name="bikePrice"/>. 0 for an invalid level.</summary>
        public static long Price(long bikePrice, UpgradeCategory category, int nextLevel)
        {
            if (nextLevel < 1 || nextLevel > MaxLevel) return 0;
            long basis = Math.Max(bikePrice, current.MinimumBikeValue);
            float frac = current.PriceFractions[nextLevel - 1];
            long raw = (long)Math.Round(basis * (double)frac);
            // Round to a tidy 10-unit price so the shop reads cleanly.
            return Math.Max(10, (raw + 5) / 10 * 10);
        }

        /// <summary>Price of the next tier for a catalog bike id (0 when maxed out or unknown).</summary>
        public static long Price(string bikeId, UpgradeCategory category, int nextLevel)
            => BikeCatalog.Contains(bikeId) ? Price(BikeCatalog.PriceOf(bikeId), category, nextLevel) : 0;

        /// <summary>Total cost of taking a category from stock to <paramref name="level"/>.</summary>
        public static long CumulativePrice(long bikePrice, UpgradeCategory category, int level)
        {
            long sum = 0;
            for (int l = 1; l <= MathUtil.Clamp(level, 0, MaxLevel); l++) sum += Price(bikePrice, category, l);
            return sum;
        }

        /// <summary>Returns a new spec with every upgrade in <paramref name="state"/> applied. <paramref name="stock"/> is not modified. Null state = stock clone.</summary>
        public static BikeSpec Apply(BikeSpec stock, BikeUpgradeState state)
        {
            if (stock == null) return null;
            var spec = stock.Clone();
            if (state == null) return spec;
            ApplyEngine(spec, state.engine);
            ApplyEcu(spec, state.ecu);
            ApplySuspension(spec, state.suspension);
            ApplyBrakes(spec, state.brakes);
            ApplyTires(spec, state.tires);
            ApplyHandling(spec, state.handling);
            ApplyRatings(spec, stock);
            return spec;
        }

        /// <summary>
        /// Moves the 0..10 shop ratings with the upgrades: each is the stock rating times how much the quantity it stands for
        /// changed (acceleration and wheelie: thrust per kilogram; top speed; braking: usable grip; handling: the mean of the
        /// lean-rate and steering gains, less the mass), capped at 10. A stock bike keeps its ratings exactly.
        /// </summary>
        static void ApplyRatings(BikeSpec s, BikeSpec stock)
        {
            float mass = stock.TotalMassKg / MathUtil.Max(1f, s.TotalMassKg);
            float thrust = s.peakTorqueNm / MathUtil.Max(1f, stock.peakTorqueNm) * mass;
            float top = s.topSpeedKmh / MathUtil.Max(1f, stock.topSpeedKmh);
            float braking = s.tireGripDry * BikeStatsCalculator.AbsGripUtilisation(s.absStrength)
                          / MathUtil.Max(0.01f, stock.tireGripDry * BikeStatsCalculator.AbsGripUtilisation(stock.absStrength));
            float handling = 0.5f * (s.leanRateDegPerS / MathUtil.Max(1f, stock.leanRateDegPerS) + s.steerResponse / MathUtil.Max(0.01f, stock.steerResponse)) * mass;
            s.ratingAcceleration = Rating(stock.ratingAcceleration, thrust);
            s.ratingTopSpeed = Rating(stock.ratingTopSpeed, top);
            s.ratingBraking = Rating(stock.ratingBraking, braking);
            s.ratingHandling = Rating(stock.ratingHandling, handling);
            s.ratingWheelie = Rating(stock.ratingWheelie, thrust);
        }

        static float Rating(float stock, float ratio) => MathUtil.Clamp(stock * ratio, 0f, 10f);

        /// <summary>Applies a single category at a level to a copy (used by shop previews).</summary>
        public static BikeSpec ApplyOne(BikeSpec stock, UpgradeCategory category, int level)
        {
            var state = new BikeUpgradeState();
            state.SetLevel(category, level);
            return Apply(stock, state);
        }

        static int Tier(int level) => MathUtil.Clamp(level, 0, MaxLevel);

        static void ApplyEngine(BikeSpec s, int level)
        {
            int t = Tier(level);
            if (t == 0) return;
            float gain = 1f + current.EngineTorqueGain[t - 1];
            s.peakTorqueNm *= gain;
            s.peakPowerHp *= gain;
            if (t >= 3) s.redlineRpm += current.EngineTier3RedlineRpm;
            // Drag-limited top speed scales with the cube root of power.
            s.topSpeedKmh *= MathUtil.Pow(gain, 1f / 3f);
        }

        static void ApplyEcu(BikeSpec s, int level)
        {
            int t = Tier(level);
            if (t == 0) return;
            SmoothCurveDips(s.torqueCurve, current.EcuCurveSmoothing[t - 1]);
            s.throttleMapSharpness = MathUtil.Max(s.throttleMapSharpness, current.EcuThrottleMapSharpness);
            if (t >= 2)
            {
                s.quickshifter = 1f;
                s.shiftTimeS = MathUtil.Min(s.shiftTimeS, current.EcuQuickshifterShiftTimeS);
            }
            if (t >= 3)
            {
                s.redlineRpm += current.EcuTier3RedlineHeadroomRpm;
                s.engineBrakingNm *= current.EcuTier3EngineBrakingScale;
                s.tractionControlSlip = s.tractionControlSlip > 0f ? MathUtil.Min(s.tractionControlSlip, current.EcuTier3TractionControlSlip) : current.EcuTier3TractionControlSlip;
                float liftLimited = MathUtil.InverseLerp(current.EcuTier3LaunchLiftRatioLow, current.EcuTier3LaunchLiftRatioHigh, BikeStatsCalculator.PeakLiftRatio(s, 1, 0f));
                float launch = MathUtil.Lerp(current.EcuTier3LaunchRpmFraction, current.EcuTier3LaunchRpmFractionLiftLimited, liftLimited);
                s.launchControlRpm = MathUtil.Max(s.launchControlRpm, s.redlineRpm * MathUtil.Clamp01(launch));
                // The band starts cutting at redline − band; keep that at or above the automatic upshift point.
                var engine = EngineModel.Settings.Default;
                float roomRpm = s.redlineRpm * MathUtil.Max(0f, 1f - engine.UpshiftRpmFraction);
                float widest = roomRpm / MathUtil.Max(1f, engine.LimiterSoftBandRpm);
                s.limiterSoftBandScale = MathUtil.Max(s.limiterSoftBandScale, MathUtil.Min(current.EcuTier3LimiterSoftBandScale, widest));
            }
        }

        /// <summary>Raises every interior key that sits below the average of its neighbours (fills dips; the catalog curves have next to none, an edited bike may); never lowers a key.</summary>
        static void SmoothCurveDips(Curve c, float amount)
        {
            if (c == null || c.KeyCount < 3 || amount <= 0f) return;
            var y = c.keysY;
            var original = (float[])y.Clone();
            for (int i = 1; i < y.Length - 1; i++)
            {
                float avg = 0.5f * (original[i - 1] + original[i + 1]);
                if (avg > original[i]) y[i] = original[i] + (avg - original[i]) * MathUtil.Clamp01(amount);
            }
        }

        static void ApplySuspension(BikeSpec s, int level)
        {
            int t = Tier(level);
            if (t == 0) return;
            int i = t - 1;
            float spring = 1f + current.SuspensionSpringGain[i];
            float damper = 1f + current.SuspensionDamperGain[i];
            s.frontSpringN *= spring; s.rearSpringN *= spring;
            s.frontDamperNs *= damper; s.rearDamperNs *= damper;
            float travel = 1f + current.SuspensionTravelGain[i];
            s.frontTravelM *= travel; s.rearTravelM *= travel;
            s.leanRateDegPerS *= 1f + current.SuspensionLeanRateGain[i];
        }

        static void ApplyBrakes(BikeSpec s, int level)
        {
            int t = Tier(level);
            if (t == 0) return;
            int i = t - 1;
            float torque = 1f + current.BrakeTorqueGain[i];
            s.frontBrakeTorqueNm *= torque;
            s.rearBrakeTorqueNm *= torque;
            s.absStrength *= 1f - MathUtil.Clamp(current.BrakeAbsInterventionCut[i], 0f, 0.95f);
        }

        static void ApplyTires(BikeSpec s, int level)
        {
            int t = Tier(level);
            if (t == 0) return;
            int i = t - 1;
            s.tireGripDry *= 1f + current.TireDryGripGain[i];
            s.tireGripWet *= 1f + current.TireWetGripGain[i];
            float stiff = 1f + current.TireStiffnessGain[i];
            s.frontTireStiffness *= stiff; s.rearTireStiffness *= stiff;
            s.tireWarmupS *= 1f - MathUtil.Clamp01(current.TireWarmupReduction[i]);
        }

        static void ApplyHandling(BikeSpec s, int level)
        {
            int t = Tier(level);
            if (t == 0) return;
            int i = t - 1;
            s.leanRateDegPerS *= 1f + current.HandlingLeanRateGain[i];
            s.steerResponse *= 1f + current.HandlingSteerResponseGain[i];
            s.countersteerGain *= 1f + current.HandlingCountersteerGain[i];
            s.leanDamping *= 1f + current.HandlingDampingGain[i];
            s.leanResponse *= 1f + current.HandlingDampingGain[i];
            s.selfRightingGain *= 1f + current.HandlingSelfRightingGain[i];
            s.massKg = MathUtil.Max(50f, s.massKg - current.HandlingMassReductionKg[i]);
            float wheel = 1f - MathUtil.Clamp01(current.HandlingWheelMassReduction[i]);
            s.frontWheelMassKg *= wheel; s.rearWheelMassKg *= wheel;
        }
    }
}

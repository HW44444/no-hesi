namespace NoHesi.Core
{
    /// <summary>Parameters of one Unity WheelFrictionCurve (engine-independent mirror).</summary>
    public struct TireFrictionParams
    {
        public float ExtremumSlip;
        public float ExtremumValue;
        public float AsymptoteSlip;
        public float AsymptoteValue;
        public float Stiffness;

        /// <summary>The peak friction coefficient the wheel really gets: Unity multiplies the curve by its stiffness.</summary>
        public float PeakValue => ExtremumValue * MathUtil.Max(0f, Stiffness);

        /// <summary>
        /// Friction coefficient at a slip magnitude, approximating the shape of Unity's WheelFrictionCurve: a smooth rise
        /// from the origin to the extremum, a smooth fall to the asymptote, flat beyond (× stiffness). For the Core
        /// simulators and tests that need a tyre force without a WheelCollider; the game's forces are the WheelCollider's.
        /// </summary>
        public float Evaluate(float slip)
        {
            slip = MathUtil.Abs(slip);
            float ext = MathUtil.Max(1e-4f, ExtremumSlip);
            float asym = MathUtil.Max(ext + 1e-4f, AsymptoteSlip);
            float value;
            if (slip <= ext)
            {
                float t = slip / ext;
                value = ExtremumValue * (1f - (1f - t) * (1f - t));          // zero at the origin, flat at the peak
            }
            else if (slip < asym) value = ExtremumValue + (AsymptoteValue - ExtremumValue) * MathUtil.SmoothStep((slip - ext) / (asym - ext));
            else value = AsymptoteValue;
            return value * MathUtil.Max(0f, Stiffness);
        }
    }

    /// <summary>Grip result for one wheel for one physics step.</summary>
    public struct WheelGrip
    {
        public TireFrictionParams Forward;
        public TireFrictionParams Sideways;
        /// <summary>Peak friction coefficient available at this wheel.</summary>
        public float Mu;
        /// <summary>Combined slip estimate 0..1+ (1 = at the friction peak).</summary>
        public float CombinedSlip;
        /// <summary>The forward slip (signed) referred to a tyre of stiffness 1: slip × stiffness. A stiff carcass reaches its
        /// peak at a smaller slip and a soft one at a larger, so the ABS and the traction control, whose thresholds are written
        /// for the reference tyre (peak at ForwardExtremumSlip), work at the same share of the peak on every tyre.</summary>
        public float ReferredForwardSlip;
        public float LoadFactor;
        public float LeanFactor;
        public float WarmupFactor;
    }

    /// <summary>
    /// Tyre friction model. Produces the peak friction coefficient
    /// <c>mu = blend(dry, wet; wetness) * surfaceGrip * f_load * f_lean * f_warmup</c>
    /// and converts it into WheelFrictionCurve parameters for the forward and sideways directions,
    /// plus a combined-slip estimate for telemetry. Grip is counted once, in mu: Unity multiplies the whole curve by
    /// WheelFrictionCurve.stiffness, so that is always 1 here, and the spec's tyre stiffness (Pacejka's cornering
    /// stiffness) sets how steeply the curve rises instead, by dividing its slips. Everything that predicts what the tyres
    /// can hold (HoldableLeanDeg, the simulators, the garage's numbers) therefore uses the peak the wheel really gets.
    /// Warm-up is a per-bike timer that only advances while the bike is rolling.
    /// </summary>
    public sealed class TireModel : ISimModel
    {
        public struct Settings
        {
            /// <summary>Forward slip ratio at the friction peak of a tyre of stiffness 1 (all four slips are divided by the
            /// spec's tyre stiffness: a stiffer carcass builds its grip at a smaller slip).</summary>
            public float ForwardExtremumSlip;
            /// <summary>Forward slip ratio where friction settles to the sliding value.</summary>
            public float ForwardAsymptoteSlip;
            /// <summary>Sliding friction as a fraction of peak (forward).</summary>
            public float ForwardAsymptoteRatio;
            /// <summary>Sideways slip at the friction peak.</summary>
            public float SidewaysExtremumSlip;
            /// <summary>Sideways slip where friction settles to the sliding value.</summary>
            public float SidewaysAsymptoteSlip;
            /// <summary>Sliding friction as a fraction of peak (sideways).</summary>
            public float SidewaysAsymptoteRatio;
            /// <summary>Lean angle (deg) up to which there is no edge-grip penalty.</summary>
            public float LeanPenaltyStartDeg;
            /// <summary>Grip fraction remaining at the spec's maximum lean angle.</summary>
            public float LeanPenaltyAtMaxLean;
            /// <summary>Additional grip fraction lost per degree beyond the maximum lean angle.</summary>
            public float LeanPenaltyBeyondMaxPerDeg;
            /// <summary>Lowest lean-penalty factor (floor).</summary>
            public float LeanPenaltyFloor;
            /// <summary>Grip fraction at spawn before the tyres warm up.</summary>
            public float WarmupStartFactor;
            /// <summary>Grip lost at full wetness because rain cools the tyre.</summary>
            public float WetCoolingLoss;
            /// <summary>Speed (m/s) above which the warm-up timer advances.</summary>
            public float WarmupMinSpeedMs;
            /// <summary>Clamp for load/referenceLoad in the load-sensitivity term.</summary>
            public float LoadRatioMin, LoadRatioMax;
            /// <summary>Smallest tyre stiffness used (the slips of the curve are divided by it).</summary>
            public float MinStiffness;

            public static Settings Default => new Settings
            {
                ForwardExtremumSlip = 0.2f,
                ForwardAsymptoteSlip = 0.6f,
                ForwardAsymptoteRatio = 0.75f,
                SidewaysExtremumSlip = 0.25f,
                SidewaysAsymptoteSlip = 0.6f,
                SidewaysAsymptoteRatio = 0.8f,
                LeanPenaltyStartDeg = 45f,
                LeanPenaltyAtMaxLean = 0.7f,
                LeanPenaltyBeyondMaxPerDeg = 0.03f,
                LeanPenaltyFloor = 0.3f,
                WarmupStartFactor = 0.85f,
                WetCoolingLoss = 0.05f,
                WarmupMinSpeedMs = 1f,
                LoadRatioMin = 0.25f,
                LoadRatioMax = 4f,
                MinStiffness = 0.2f,
            };
        }

        readonly BikeSpec spec;
        Settings cfg;
        float warmupTime;
        float speedForStep;

        public TireModel(BikeSpec spec) : this(spec, Settings.Default) { }
        public TireModel(BikeSpec spec, Settings settings) { this.spec = spec; cfg = settings; Reset(); }

        public Settings Config { get => cfg; set => cfg = value; }
        public BikeSpec Spec => spec;

        /// <summary>0 at spawn .. 1 fully warm.</summary>
        public float Warmup01 => spec.tireWarmupS <= 0f ? 1f : MathUtil.Clamp01(warmupTime / spec.tireWarmupS);
        public float WarmupFactor => MathUtil.Lerp(cfg.WarmupStartFactor, 1f, Warmup01);

        /// <summary>Reference (static, per-wheel) loads used by the load-sensitivity term.</summary>
        public float FrontReferenceLoadN => spec.TotalMassKg * MathUtil.Gravity * MathUtil.Clamp01(spec.cgRearFraction);
        public float RearReferenceLoadN => spec.TotalMassKg * MathUtil.Gravity * (1f - MathUtil.Clamp01(spec.cgRearFraction));

        /// <summary>Lowest friction coefficient the model ever reports (keeps the WheelCollider curve valid on any surface).</summary>
        public const float MinFrictionCoefficient = 0.05f;

        public void Reset() { warmupTime = 0f; speedForStep = 0f; }

        /// <summary>Sets the warm-up state directly (0 = as spawned, 1 = fully warm): a run that starts at speed on tyres
        /// already up to temperature, or a test that measures the warm numbers.</summary>
        public void SetWarmup01(float warmup01) { warmupTime = MathUtil.Clamp01(warmup01) * MathUtil.Max(0f, spec.tireWarmupS); }

        /// <summary>Sets the rolling speed used by the next Step to advance warm-up.</summary>
        public void SetSpeed(float speedMs) => speedForStep = MathUtil.Abs(speedMs);

        public void Step(float dt)
        {
            if (speedForStep >= cfg.WarmupMinSpeedMs) warmupTime += dt;
        }

        public void Step(float speedMs, float dt) { SetSpeed(speedMs); Step(dt); }

        public float LeanFactor(float leanDeg)
        {
            float lean = MathUtil.Abs(leanDeg);
            float start = cfg.LeanPenaltyStartDeg;
            float max = MathUtil.Max(start + 1f, spec.maxLeanDeg);
            float f;
            if (lean <= start) f = 1f;
            else if (lean <= max) f = MathUtil.Lerp(1f, cfg.LeanPenaltyAtMaxLean, (lean - start) / (max - start));
            else f = cfg.LeanPenaltyAtMaxLean - (lean - max) * cfg.LeanPenaltyBeyondMaxPerDeg;
            return MathUtil.Clamp(f, cfg.LeanPenaltyFloor, 1f);
        }

        public float LoadFactor(float loadN, float referenceLoadN)
        {
            if (referenceLoadN <= 1f) return 1f;
            float ratio = MathUtil.Clamp(loadN / referenceLoadN, cfg.LoadRatioMin, cfg.LoadRatioMax);
            float sens = MathUtil.Clamp(spec.tireLoadSensitivity, 0f, 0.5f);
            if (sens <= 0f) return 1f;
            // (ratio)^-k with k chosen so that doubling the load loses 'sens' of the grip.
            float k = -(float)System.Math.Log(1.0 - sens) / 0.6931472f;
            return MathUtil.Pow(ratio, -k);
        }

        /// <summary>Peak friction coefficient of the warm, upright rear tyre on dry asphalt with the bike's whole weight on it
        /// (a wheelie): the dry grip less what the load sensitivity takes for the extra load.</summary>
        public float RearGripCarryingAll()
            => MathUtil.Max(MinFrictionCoefficient, spec.tireGripDry * LoadFactor(spec.TotalMassKg * MathUtil.Gravity, RearReferenceLoadN));

        public float WetBlend(float wetness) => MathUtil.Lerp(spec.tireGripDry, spec.tireGripWet, MathUtil.Clamp01(wetness));

        /// <summary>
        /// The surface factor to hand to Evaluate when the surface sample already carries the weather's wet-grip multiplier
        /// (SurfaceState.GripMultiplier = BaseGrip(type) × weather). Wetness is the tyre's business (WetBlend), so the
        /// weather component is divided out here and only the surface-type part (asphalt 1, paint, metal, ...) remains;
        /// otherwise rain would be counted twice (design §5.6 / test 7: mu(W=1) = mu_peak × wetGripFloor, once).
        /// </summary>
        public static float SurfaceTypeGrip(float surfaceGripWithWeather, float weatherGripMultiplier)
        {
            if (surfaceGripWithWeather <= 0f) return 1f;
            if (weatherGripMultiplier <= 0f) return surfaceGripWithWeather;
            return surfaceGripWithWeather / weatherGripMultiplier;
        }

        /// <summary>
        /// The weather grip multiplier that is inside a surface sample whose wetness differs from the weather's own (a tunnel
        /// deck is drier than the open road): the weather's loss of grip scaled by how wet the sample is relative to the
        /// weather, lerp(1, weatherGrip, localWetness / weatherWetness). Equal wetness returns the weather multiplier itself.
        /// SurfaceTypeGrip must divide by THIS, not by the global multiplier, or a sheltered surface reads as grippier
        /// than dry asphalt.
        /// </summary>
        public static float LocalWeatherGrip(float weatherGripMultiplier, float weatherWetness, float localWetness)
        {
            if (weatherGripMultiplier <= 0f) return 1f;
            if (weatherWetness <= 1e-4f) return weatherGripMultiplier;
            float share = MathUtil.Clamp01(localWetness / weatherWetness);
            return MathUtil.Lerp(1f, weatherGripMultiplier, share);
        }

        /// <summary>Warm-up factor including the cooling of a wet road.</summary>
        public float TemperatureFactor(float wetness) => WarmupFactor * (1f - cfg.WetCoolingLoss * MathUtil.Clamp01(wetness));

        /// <summary>Peak friction coefficient for one wheel (never below MinFrictionCoefficient).</summary>
        public float FrictionCoefficient(float loadN, float referenceLoadN, float leanDeg, float wetness, float surfaceGrip)
        {
            wetness = MathUtil.Clamp01(wetness);
            float mu = WetBlend(wetness) * MathUtil.Max(0f, surfaceGrip) * LoadFactor(loadN, referenceLoadN) * LeanFactor(leanDeg) * TemperatureFactor(wetness);
            return MathUtil.Max(MinFrictionCoefficient, mu);
        }

        /// <summary>
        /// Largest lean angle (deg) the tyres can hold in a steady corner on a flat road: the lean at which the cornering
        /// force a balanced bike needs, g·tan(lean) per unit of weight, uses 'utilisation' of the peak friction at that lean
        /// (each tyre carries its static load in a steady corner, so the load factor is 1). Solved by bisection because the
        /// edge-grip penalty makes mu fall while tan(lean) rises. The lean controller clamps its target to this, so a held
        /// steer input never asks the tyres for more than they have: dry and warm about 47°, cold 44°, wet 36° on the stock tyre.
        /// </summary>
        public float HoldableLeanDeg(float wetness, float surfaceGrip, float utilisation)
        {
            wetness = MathUtil.Clamp01(wetness);
            float mu0 = WetBlend(wetness) * MathUtil.Max(0f, surfaceGrip) * TemperatureFactor(wetness) * MathUtil.Clamp(utilisation, 0.05f, 1f);
            float lo = 0f, hi = 85f;
            for (int k = 0; k < 14; k++)
            {
                float mid = 0.5f * (lo + hi);
                if (MathUtil.Tan(mid * MathUtil.Deg2Rad) <= MathUtil.Max(MinFrictionCoefficient, mu0 * LeanFactor(mid))) lo = mid; else hi = mid;
            }
            return lo;
        }

        /// <summary>Full evaluation for one wheel for this step. 'tireStiffness' (BikeSpec.front/rearTireStiffness) steepens the
        /// curve, i.e. moves its peak to a smaller slip; it never changes the peak itself.</summary>
        public WheelGrip Evaluate(float loadN, float referenceLoadN, float leanDeg, float wetness, float surfaceGrip, float tireStiffness, float forwardSlip, float sidewaysSlip)
        {
            wetness = MathUtil.Clamp01(wetness);
            var g = new WheelGrip();
            g.LoadFactor = LoadFactor(loadN, referenceLoadN);
            g.LeanFactor = LeanFactor(leanDeg);
            g.WarmupFactor = TemperatureFactor(wetness);
            g.Mu = FrictionCoefficient(loadN, referenceLoadN, leanDeg, wetness, surfaceGrip);
            float stiff = MathUtil.Max(cfg.MinStiffness, tireStiffness);
            g.Forward = new TireFrictionParams
            {
                ExtremumSlip = cfg.ForwardExtremumSlip / stiff,
                ExtremumValue = g.Mu,
                AsymptoteSlip = cfg.ForwardAsymptoteSlip / stiff,
                AsymptoteValue = g.Mu * cfg.ForwardAsymptoteRatio,
                Stiffness = 1f,
            };
            g.Sideways = new TireFrictionParams
            {
                ExtremumSlip = cfg.SidewaysExtremumSlip / stiff,
                ExtremumValue = g.Mu,
                AsymptoteSlip = cfg.SidewaysAsymptoteSlip / stiff,
                AsymptoteValue = g.Mu * cfg.SidewaysAsymptoteRatio,
                Stiffness = 1f,
            };
            g.ReferredForwardSlip = forwardSlip * stiff;
            float fs = g.ReferredForwardSlip / MathUtil.Max(0.01f, cfg.ForwardExtremumSlip);
            float ss = sidewaysSlip * stiff / MathUtil.Max(0.01f, cfg.SidewaysExtremumSlip);
            g.CombinedSlip = MathUtil.Sqrt(fs * fs + ss * ss);
            return g;
        }
    }
}

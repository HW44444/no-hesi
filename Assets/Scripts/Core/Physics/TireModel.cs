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
        public float LoadFactor;
        public float LeanFactor;
        public float WarmupFactor;
    }

    /// <summary>
    /// Tyre friction model. Produces the peak friction coefficient
    /// <c>mu = blend(dry, wet; wetness) * surfaceGrip * f_load * f_lean * f_warmup</c>
    /// and converts it into WheelFrictionCurve parameters for the forward and sideways directions,
    /// plus a combined-slip estimate for telemetry. Warm-up is a per-bike timer that only advances
    /// while the bike is rolling.
    /// </summary>
    public sealed class TireModel : ISimModel
    {
        public struct Settings
        {
            /// <summary>Forward slip ratio at the friction peak.</summary>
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
            /// <summary>Smallest friction-curve stiffness emitted.</summary>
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

        public void Reset() { warmupTime = 0f; speedForStep = 0f; }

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

        /// <summary>Peak friction coefficient for one wheel.</summary>
        public float FrictionCoefficient(float loadN, float referenceLoadN, float leanDeg, float wetness, float surfaceGrip)
        {
            wetness = MathUtil.Clamp01(wetness);
            float warm = WarmupFactor * (1f - cfg.WetCoolingLoss * wetness);
            return WetBlend(wetness) * MathUtil.Max(0f, surfaceGrip) * LoadFactor(loadN, referenceLoadN) * LeanFactor(leanDeg) * warm;
        }

        /// <summary>Full evaluation for one wheel for this step.</summary>
        public WheelGrip Evaluate(float loadN, float referenceLoadN, float leanDeg, float wetness, float surfaceGrip, float stiffnessMultiplier, float forwardSlip, float sidewaysSlip)
        {
            wetness = MathUtil.Clamp01(wetness);
            var g = new WheelGrip();
            g.LoadFactor = LoadFactor(loadN, referenceLoadN);
            g.LeanFactor = LeanFactor(leanDeg);
            g.WarmupFactor = WarmupFactor * (1f - cfg.WetCoolingLoss * wetness);
            g.Mu = MathUtil.Max(0.05f, WetBlend(wetness) * MathUtil.Max(0f, surfaceGrip) * g.LoadFactor * g.LeanFactor * g.WarmupFactor);
            float stiff = MathUtil.Max(cfg.MinStiffness, stiffnessMultiplier);
            g.Forward = new TireFrictionParams
            {
                ExtremumSlip = cfg.ForwardExtremumSlip,
                ExtremumValue = g.Mu,
                AsymptoteSlip = cfg.ForwardAsymptoteSlip,
                AsymptoteValue = g.Mu * cfg.ForwardAsymptoteRatio,
                Stiffness = stiff,
            };
            g.Sideways = new TireFrictionParams
            {
                ExtremumSlip = cfg.SidewaysExtremumSlip,
                ExtremumValue = g.Mu,
                AsymptoteSlip = cfg.SidewaysAsymptoteSlip,
                AsymptoteValue = g.Mu * cfg.SidewaysAsymptoteRatio,
                Stiffness = stiff,
            };
            float fs = forwardSlip / MathUtil.Max(0.01f, cfg.ForwardExtremumSlip);
            float ss = sidewaysSlip / MathUtil.Max(0.01f, cfg.SidewaysExtremumSlip);
            g.CombinedSlip = MathUtil.Sqrt(fs * fs + ss * ss);
            return g;
        }
    }
}

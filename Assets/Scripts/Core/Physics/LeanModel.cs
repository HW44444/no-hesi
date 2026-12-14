namespace NoHesi.Core
{
    /// <summary>
    /// Lean / steering controller. Converts the rider's bar input into
    ///  * a target lean angle (kinematic: <c>tan(phi) = v² κ / g</c>, with the demanded curvature κ
    ///    derived from the steer input, a speed curve and a high-speed authority roll-off),
    ///  * a roll torque about the bike's longitudinal axis (cascaded angle→rate controller in units
    ///    of m·g·h, with lean damping, a progressive self-righting term, and a low-speed instability
    ///    that makes the bike fall unless the rider balances it with the bars),
    ///  * the physical steer angle for the front wheel (direct steering at walking pace, blending to
    ///    the lean-following geometric angle <c>atan(wheelbase · κ_lean)</c> at speed, plus a short
    ///    countersteer transient of the opposite sign),
    ///  * a yaw-assist torque ("tyre camber thrust") that drives the yaw rate towards the kinematic
    ///    <c>v · κ_lean</c> so the bike actually turns at the radius implied by its lean,
    ///  * a lateral centre-of-mass shift for the rider hanging off.
    ///
    /// Sign conventions: steer +right, lean +right (roll about +forward), yaw rate +right.
    /// Countersteer: a step of steer input produces a brief lean-rate demand (and front-wheel
    /// flick) in the OPPOSITE direction before the lean settles toward the input.
    /// All gains are dimensionless multiples of m·g·h so the same numbers work for every bike mass.
    /// </summary>
    public sealed class LeanModel : ISimModel
    {
        public struct Settings
        {
            // ---- Target lean ----
            /// <summary>Fraction of max lean reached with full steer at standstill (design: 0.25).</summary>
            public float FullSteerLeanFractionAtZero;
            /// <summary>Fraction of max lean reached with full steer at MidSpeedMs (design: 0.6 at 40 km/h).</summary>
            public float FullSteerLeanFractionAtMid;
            public float MidSpeedMs;
            /// <summary>Speed (m/s) from which full steer reaches the maximum lean (design: 90 km/h).</summary>
            public float FullLeanSpeedMs;
            /// <summary>Speed at which the high-speed authority roll-off equals 1 (it falls as 1/(1+(v/vHigh)²) above).</summary>
            public float AuthorityReferenceMs;
            /// <summary>Lean limit when StabilityAssist is on (deg).</summary>
            public float StabilityAssistMaxLeanDeg;
            /// <summary>Extra self-righting when StabilityAssist is on (fraction, design: 0.25).</summary>
            public float StabilityAssistExtraRighting;

            // ---- Roll controller (multiples of m·g·h per rad / per rad/s) ----
            /// <summary>Proportional stiffness on lean error (× spec.leanResponse).</summary>
            public float LeanStiffness;
            /// <summary>Damping on lean rate (× spec.leanDamping).</summary>
            public float LeanDampingGain;
            /// <summary>Damping grows with speed: factor (1 + DampingSpeedGain · v / highSpeedStabilityMs).</summary>
            public float DampingSpeedGain;
            /// <summary>Stiffness grows with speed: factor (1 + StiffnessSpeedGain · v / highSpeedStabilityMs).</summary>
            public float StiffnessSpeedGain;
            /// <summary>Roll torque saturation (multiples of m·g·h; design: 2.2).</summary>
            public float TorqueLimit;
            /// <summary>Linear part of the self-righting term at max lean.</summary>
            public float SelfRightingLinear;
            /// <summary>Cubic part of the self-righting term at max lean.</summary>
            public float SelfRightingCubic;
            /// <summary>Extra righting stiffness beyond the lean limit (× m·g·h per rad past the limit).</summary>
            public float OverLeanStiffness;
            /// <summary>Extra fall torque at standstill on top of the real gravity the rigid body already feels (× m·g·h · sin(lean)).
            /// A difficulty knob: 0 (default) leaves the fall rate to physics; above 0 the bike topples faster than gravity alone.</summary>
            public float LowSpeedInstability;
            /// <summary>Roll torque per unit steer at standstill (× m·g·h); steering right pushes the bike left.</summary>
            public float LowSpeedSteerTorque;
            /// <summary>Fraction of the lean controller kept active at standstill (0 = the bike must be balanced by hand).</summary>
            public float LowSpeedAssist;
            /// <summary>Speed (m/s, as a multiple of lowSpeedStabilityMs) where the controller is fully active.</summary>
            public float StabilityFullSpeedMultiple;
            /// <summary>Speed (m/s, as a multiple of lowSpeedStabilityMs) where the controller starts to fade in.</summary>
            public float StabilityStartSpeedMultiple;
            /// <summary>Lean-rate limit scales as leanRateDegPerS · RatePeakFactor / (1 + RateSpeedGain · v / highSpeedStabilityMs).</summary>
            public float RateSpeedGain;
            /// <summary>Peak roll rate allowed as a multiple of spec.leanRateDegPerS (the spec value is the sustained rate).</summary>
            public float RatePeakFactor;
            /// <summary>Fraction of the roll torque applied while airborne.</summary>
            public float AirborneAuthority;
            /// <summary>Combined tyre slip (1 = at the friction peak) from which the roll controller starts to lose its
            /// authority: a sliding tyre cannot generate the moment the controller asks for, so gravity wins.</summary>
            public float GripFadeSlipStart;
            /// <summary>Combined tyre slip at which the roll controller has no authority left (near the sliding asymptote).</summary>
            public float GripFadeSlipEnd;
            /// <summary>Lean (deg) from which the REAR tyre's slip counts in full for the fade. Upright, a spinning or locked
            /// rear does not take the bike's balance away (the front steers it), so its slip is weighted by |lean| / this;
            /// leaned over, a sliding rear lets the bike down. 0 = always count the rear in full.</summary>
            public float RearSlipLeanFullDeg;

            // ---- Expert mode ----
            /// <summary>Expert mode (design §6.3): the bar input is inverted above InvertSteerSpeedMs so the player pushes the bar.</summary>
            public bool InvertSteerAtSpeed;
            /// <summary>Speed (m/s) above which the steer input is inverted in expert mode (design: 30 km/h).</summary>
            public float InvertSteerSpeedMs;
            /// <summary>Width (m/s) of the blend from direct to inverted input around InvertSteerSpeedMs.</summary>
            public float InvertSteerBlendMs;

            // ---- Countersteer ----
            /// <summary>Lean-target pulse (rad) per unit of steer step, opposite to the step (× spec.countersteerGain).</summary>
            public float CountersteerLeanRad;
            /// <summary>Decay time constant of the countersteer pulse (s).</summary>
            public float CountersteerTimeConstantS;
            /// <summary>Front-wheel counter-flick (deg) at the peak of a unit pulse at CountersteerFadeFullMs; scales with (vFull/v)² above it.</summary>
            public float CountersteerSteerDeg;
            /// <summary>Delay (s) between bar input and the lean target following it at speed (the bar push comes first).</summary>
            public float CountersteerDelayS;
            /// <summary>Speed (m/s) where countersteer shaping starts to fade in.</summary>
            public float CountersteerFadeStartMs;
            /// <summary>Speed (m/s) where countersteer shaping is fully in.</summary>
            public float CountersteerFadeFullMs;

            // ---- Steering ----
            /// <summary>Direct steering fades out between lowSpeedStabilityMs × Start and × End.</summary>
            public float DirectSteerFadeStartMultiple;
            public float DirectSteerFadeEndMultiple;

            // ---- Yaw assist ----
            /// <summary>Gain of the yaw-rate tracking torque (1 = closes the yaw error with time constant YawAssistTimeConstantS).</summary>
            public float YawAssistGain;
            public float YawAssistTimeConstantS;
            /// <summary>Yaw torque saturation (multiples of m·g·h).</summary>
            public float YawAssistLimit;

            // ---- Lateral CoM ----
            /// <summary>Rider hang-off: lateral CoM shift = HangOffFraction · h · sin(lean).</summary>
            public float HangOffFraction;

            public bool StabilityAssist;

            public static Settings Default => new Settings
            {
                FullSteerLeanFractionAtZero = 0.25f,
                FullSteerLeanFractionAtMid = 0.6f,
                MidSpeedMs = 11.1f,
                FullLeanSpeedMs = 25f,
                AuthorityReferenceMs = 25f,
                StabilityAssistMaxLeanDeg = 50f,
                StabilityAssistExtraRighting = 0.25f,

                LeanStiffness = 9f,
                LeanDampingGain = 0.2f,
                DampingSpeedGain = 0.6f,
                StiffnessSpeedGain = 0.4f,
                TorqueLimit = 2.2f,
                SelfRightingLinear = 0.15f,
                SelfRightingCubic = 0.85f,
                OverLeanStiffness = 6f,
                LowSpeedInstability = 0f,
                LowSpeedSteerTorque = 0.5f,
                LowSpeedAssist = 0f,
                StabilityFullSpeedMultiple = 1.5f,
                StabilityStartSpeedMultiple = 0.5f,
                RateSpeedGain = 0.4f,
                RatePeakFactor = 1.8f,
                AirborneAuthority = 0.3f,
                GripFadeSlipStart = 1.2f,
                GripFadeSlipEnd = 2.2f,
                RearSlipLeanFullDeg = 20f,

                InvertSteerAtSpeed = false,
                InvertSteerSpeedMs = 8.33f,
                InvertSteerBlendMs = 2f,

                CountersteerLeanRad = 0.3f,
                CountersteerTimeConstantS = 0.1f,
                CountersteerSteerDeg = 2.5f,
                CountersteerDelayS = 0.09f,
                CountersteerFadeStartMs = 8f,
                CountersteerFadeFullMs = 16f,

                DirectSteerFadeStartMultiple = 1f,
                DirectSteerFadeEndMultiple = 2.5f,

                YawAssistGain = 1f,
                YawAssistTimeConstantS = 0.25f,
                YawAssistLimit = 1f,

                HangOffFraction = 0.15f,
                StabilityAssist = false,
            };
        }

        public struct Input
        {
            public float Steer;           // -1..1, + right
            public float SpeedMs;         // forward ground speed
            public float LeanDeg;         // + right
            public float LeanRateDegS;    // + rolling right
            public float YawRateDegS;     // + turning right
            public float GripMultiplier;  // 0..1+ (limits the usable lean)
            public bool Grounded;         // at least one wheel on the ground
            /// <summary>Combined slip of the front / rear tyre (telemetry FrontSlip / RearSlip; 1 = at the friction peak). Optional: 0 = gripping.</summary>
            public float FrontSlip;
            public float RearSlip;
            public float Dt;
        }

        public struct Output
        {
            /// <summary>Roll torque about the bike's forward axis (Nm, + leans right).</summary>
            public float RollTorqueNm;
            /// <summary>Steer angle for the front wheel (deg, + right).</summary>
            public float SteerAngleDeg;
            /// <summary>Yaw torque about the bike's up axis (Nm, + turns right).</summary>
            public float YawTorqueNm;
            /// <summary>Lateral CoM shift (m, + right).</summary>
            public float LateralComShiftM;
            public float TargetLeanDeg;
            /// <summary>Target lean including the countersteer pulse (deg).</summary>
            public float EffectiveTargetLeanDeg;
            /// <summary>Kinematic curvature implied by the current lean (1/m, + right).</summary>
            public float LeanCurvature;
            /// <summary>Curvature demanded by the steer input (1/m, + right).</summary>
            public float DemandCurvature;
            public float DesiredYawRateDegS;
            public float LeanRateDemandDegS;
            public float CountersteerPulseDeg;
            /// <summary>0 at standstill .. 1 when the lean controller is fully active.</summary>
            public float StabilityBlend;
            /// <summary>1 = direct steering (walking pace) .. 0 = lean-following steering.</summary>
            public float DirectSteerBlend;
            /// <summary>1 = the tyres grip and the roll controller has full authority .. 0 = sliding, gravity alone acts.</summary>
            public float GripAuthority;
            /// <summary>Steer input after the expert-mode mapping (equal to the raw input unless inverted).</summary>
            public float MappedSteer;
        }

        const int HistoryLength = 64;

        readonly BikeSpec spec;
        readonly float[] targetHistory = new float[HistoryLength];
        Settings cfg;
        float csState;      // countersteer pulse, radians of lean target
        float prevSteer;
        bool hasPrevSteer;
        int historyHead;
        Output last;

        public LeanModel(BikeSpec spec) : this(spec, Settings.Default) { }
        public LeanModel(BikeSpec spec, Settings settings) { this.spec = spec; cfg = settings; Reset(); }

        public Settings Config { get => cfg; set => cfg = value; }
        public BikeSpec Spec => spec;
        public Output Last => last;

        /// <summary>m·g·h – the torque unit all gains are expressed in (Nm).</summary>
        public float Mgh => spec.TotalMassKg * MathUtil.Gravity * MathUtil.Max(0.2f, spec.cgHeightM);
        /// <summary>Yaw inertia estimate used by the yaw assist (kg·m²).</summary>
        public float YawInertiaEstimate => spec.TotalMassKg * spec.wheelbaseM * spec.wheelbaseM / 8f;

        public float MaxLeanDeg => cfg.StabilityAssist ? MathUtil.Min(spec.maxLeanDeg, cfg.StabilityAssistMaxLeanDeg) : spec.maxLeanDeg;

        /// <summary>Clears the countersteer pulse and assumes the bars are centred (so a step input after a reset is shaped).</summary>
        public void Reset() { ResetWithSteer(0f); }

        /// <summary>Clears the countersteer pulse and takes the current steer as the baseline (no pulse on the next step).</summary>
        public void ResetWithSteer(float steer)
        {
            csState = 0f;
            prevSteer = MathUtil.Clamp(steer, -1f, 1f);
            hasPrevSteer = true;
            historyHead = 0;
            for (int k = 0; k < HistoryLength; k++) targetHistory[k] = 0f;
            last = default;
        }

        /// <summary>Used by ISimModel; the model is stateless apart from the countersteer pulse, which decays.</summary>
        public void Step(float dt)
        {
            csState *= MathUtil.Exp(-dt / MathUtil.Max(0.01f, cfg.CountersteerTimeConstantS));
        }

        // ---------------- Pure helpers (unit-tested) ----------------

        /// <summary>Lean limit for the current grip (deg).</summary>
        public float LeanLimitDeg(float gripMultiplier) => MathUtil.Max(5f, MaxLeanDeg) * MathUtil.Sqrt(MathUtil.Clamp(gripMultiplier, 0.05f, 1.5f));

        /// <summary>Fraction of max lean reached with full steer at a speed (the design's k(v) curve).</summary>
        public float FullSteerLeanFraction(float speedMs)
        {
            float v = MathUtil.Abs(speedMs);
            if (v <= cfg.MidSpeedMs) return MathUtil.Lerp(cfg.FullSteerLeanFractionAtZero, cfg.FullSteerLeanFractionAtMid, v / MathUtil.Max(0.01f, cfg.MidSpeedMs));
            if (v >= cfg.FullLeanSpeedMs) return 1f;
            return MathUtil.Lerp(cfg.FullSteerLeanFractionAtMid, 1f, (v - cfg.MidSpeedMs) / MathUtil.Max(0.01f, cfg.FullLeanSpeedMs - cfg.MidSpeedMs));
        }

        /// <summary>High-speed authority: 1 up to the reference speed, then 1/(1+(v/vHigh)²) relative to the reference.</summary>
        public float SteerAuthority(float speedMs)
        {
            float v = MathUtil.Abs(speedMs);
            float vh = MathUtil.Max(1f, spec.highSpeedStabilityMs);
            float r = cfg.AuthorityReferenceMs / vh;
            float a = (1f + r * r) / (1f + (v / vh) * (v / vh));
            return MathUtil.Min(1f, a);
        }

        /// <summary>Target lean angle (deg) for a steer input at a speed and grip level.</summary>
        public float TargetLeanDeg(float steer, float speedMs, float gripMultiplier)
        {
            steer = MathUtil.Clamp(steer, -1f, 1f);
            float fullLean = MathUtil.Min(89f, MaxLeanDeg * FullSteerLeanFraction(speedMs));
            float tanFull = MathUtil.Tan(fullLean * MathUtil.Deg2Rad);
            float tanTarget = steer * tanFull * SteerAuthority(speedMs);
            float lean = MathUtil.Atan(tanTarget) * MathUtil.Rad2Deg;
            float limit = LeanLimitDeg(gripMultiplier);
            return MathUtil.Clamp(lean, -limit, limit);
        }

        /// <summary>Curvature (1/m) of a steady turn at a lean angle and speed.</summary>
        public static float CurvatureFromLean(float leanDeg, float speedMs)
        {
            float v2 = speedMs * speedMs;
            if (v2 < 0.25f) return 0f;
            return MathUtil.Gravity * MathUtil.Tan(MathUtil.Clamp(leanDeg, -80f, 80f) * MathUtil.Deg2Rad) / v2;
        }

        /// <summary>Progressive self-righting torque (multiples of m·g·h), opposing the lean.</summary>
        public float SelfRighting(float leanDeg)
        {
            float u = leanDeg / MathUtil.Max(5f, MaxLeanDeg);
            float mag = MathUtil.Abs(u);
            float sr = cfg.SelfRightingLinear * mag + cfg.SelfRightingCubic * mag * mag * mag;
            float gain = spec.selfRightingGain * (cfg.StabilityAssist ? 1f + cfg.StabilityAssistExtraRighting : 1f);
            return -MathUtil.Sign(u) * sr * gain;
        }

        public float StabilityBlend(float speedMs)
        {
            float vLow = MathUtil.Max(0.5f, spec.lowSpeedStabilityMs);
            return MathUtil.SmoothStep(MathUtil.InverseLerp(vLow * cfg.StabilityStartSpeedMultiple, vLow * cfg.StabilityFullSpeedMultiple, MathUtil.Abs(speedMs)));
        }

        public float DirectSteerBlend(float speedMs)
        {
            float vLow = MathUtil.Max(0.5f, spec.lowSpeedStabilityMs);
            return 1f - MathUtil.SmoothStep(MathUtil.InverseLerp(vLow * cfg.DirectSteerFadeStartMultiple, vLow * cfg.DirectSteerFadeEndMultiple, MathUtil.Abs(speedMs)));
        }

        public float CountersteerWeight(float speedMs) => MathUtil.InverseLerp(cfg.CountersteerFadeStartMs, cfg.CountersteerFadeFullMs, MathUtil.Abs(speedMs));

        /// <summary>Max lean rate allowed by the controller at a speed (deg/s).</summary>
        public float MaxLeanRateDegS(float speedMs)
        {
            float vh = MathUtil.Max(1f, spec.highSpeedStabilityMs);
            return MathUtil.Max(10f, spec.leanRateDegPerS) * MathUtil.Max(0.1f, cfg.RatePeakFactor) / (1f + cfg.RateSpeedGain * MathUtil.Abs(speedMs) / vh);
        }

        /// <summary>Authority of the roll controller for the worse of the two tyre slips: 1 up to GripFadeSlipStart,
        /// 0 from GripFadeSlipEnd. The controller stands for the moments the tyres produce; sliding tyres produce none.
        /// This overload counts the rear in full (a leaned bike).</summary>
        public float GripAuthority(float frontSlip, float rearSlip) => GripAuthority(frontSlip, rearSlip, 90f);

        /// <summary>Authority at a lean angle: the front tyre's slip always counts, the rear's is weighted by the lean
        /// (RearSlipLeanFullDeg), so a wheelspin launch or a locked rear brake in a straight line keeps the bike balanced
        /// while a rear slide in a corner does not.</summary>
        public float GripAuthority(float frontSlip, float rearSlip, float leanDeg)
        {
            float rearWeight = cfg.RearSlipLeanFullDeg > 1e-3f ? MathUtil.Clamp01(MathUtil.Abs(leanDeg) / cfg.RearSlipLeanFullDeg) : 1f;
            float slip = MathUtil.Max(MathUtil.Abs(frontSlip), MathUtil.Abs(rearSlip) * rearWeight);
            float start = cfg.GripFadeSlipStart;
            float end = MathUtil.Max(start + 1e-3f, cfg.GripFadeSlipEnd);
            return 1f - MathUtil.Clamp01((slip - start) / (end - start));
        }

        /// <summary>Expert-mode input mapping: −1 (inverted) above InvertSteerSpeedMs, +1 below, blended over InvertSteerBlendMs.</summary>
        public float SteerMappingSign(float speedMs)
        {
            if (!cfg.InvertSteerAtSpeed) return 1f;
            float half = MathUtil.Max(0.01f, cfg.InvertSteerBlendMs) * 0.5f;
            float t = MathUtil.InverseLerp(cfg.InvertSteerSpeedMs - half, cfg.InvertSteerSpeedMs + half, MathUtil.Abs(speedMs));
            return 1f - 2f * t;
        }

        // ---------------- Step ----------------

        public Output Step(in Input i)
        {
            float dt = MathUtil.Max(1e-4f, i.Dt);
            float vSigned = i.SpeedMs;
            float v = MathUtil.Abs(vSigned);              // fades and gains only depend on how fast, not which way
            float steer = MathUtil.Clamp(i.Steer, -1f, 1f) * SteerMappingSign(v);
            float mgh = Mgh;
            float vHigh = MathUtil.Max(1f, spec.highSpeedStabilityMs);
            float vLow = MathUtil.Max(0.5f, spec.lowSpeedStabilityMs);

            var o = new Output();
            o.StabilityBlend = StabilityBlend(v);
            o.DirectSteerBlend = DirectSteerBlend(v);
            o.MappedSteer = steer;
            o.GripAuthority = GripAuthority(i.FrontSlip, i.RearSlip, i.LeanDeg);

            // ---- Target lean ----
            float targetDeg = TargetLeanDeg(steer, v, i.GripMultiplier);
            o.TargetLeanDeg = targetDeg;
            float limitDeg = LeanLimitDeg(i.GripMultiplier);

            // ---- Countersteer pulse (opposite to the steer step, fades in with speed) ----
            if (!hasPrevSteer) { prevSteer = steer; hasPrevSteer = true; }
            float dSteer = steer - prevSteer;
            prevSteer = steer;
            float csW = CountersteerWeight(v) * MathUtil.Max(0f, spec.countersteerGain);
            csState *= MathUtil.Exp(-dt / MathUtil.Max(0.01f, cfg.CountersteerTimeConstantS));
            csState += -dSteer * cfg.CountersteerLeanRad * csW;
            float csDeg = csState * MathUtil.Rad2Deg;
            o.CountersteerPulseDeg = csDeg;

            // Delay line: at speed the lean follows the bar input after a short lag.
            targetHistory[historyHead] = targetDeg;
            int delaySamples = (int)MathUtil.Round(MathUtil.Max(0f, cfg.CountersteerDelayS) / dt);
            delaySamples = MathUtil.Clamp(delaySamples, 0, HistoryLength - 1);
            int idx = historyHead - delaySamples; if (idx < 0) idx += HistoryLength;
            float delayedTarget = targetHistory[idx];
            historyHead = (historyHead + 1) % HistoryLength;
            float csWeight = CountersteerWeight(v);
            float baseTarget = MathUtil.Lerp(targetDeg, delayedTarget, csWeight);

            float effTargetDeg = MathUtil.Clamp(baseTarget + csDeg, -limitDeg, limitDeg);
            o.EffectiveTargetLeanDeg = effTargetDeg;

            // ---- Roll controller ----
            float stab = o.StabilityBlend;
            float kp = cfg.LeanStiffness * MathUtil.Max(0f, spec.leanResponse) * (1f + cfg.StiffnessSpeedGain * v / vHigh) * MathUtil.Lerp(cfg.LowSpeedAssist, 1f, stab);
            float kd = cfg.LeanDampingGain * MathUtil.Max(0f, spec.leanDamping) * (1f + cfg.DampingSpeedGain * v / vHigh);
            kd = MathUtil.Max(0.02f, kd);

            float leanRad = i.LeanDeg * MathUtil.Deg2Rad;
            float leanRate = i.LeanRateDegS * MathUtil.Deg2Rad;
            float errRad = (effTargetDeg - i.LeanDeg) * MathUtil.Deg2Rad;
            float maxRate = MaxLeanRateDegS(v) * MathUtil.Deg2Rad;
            float rateDemand = MathUtil.Clamp(kp / kd * errRad, -maxRate, maxRate);
            o.LeanRateDemandDegS = rateDemand * MathUtil.Rad2Deg;

            // Everything the tyres have to produce (angle/rate tracking, self-righting, the over-lean spring and the
            // bar-push at walking pace) fades with the grip authority; a sliding tyre leaves the bike to gravity.
            float torque = kd * (rateDemand - leanRate);
            torque += (SelfRighting(i.LeanDeg) - SelfRighting(targetDeg)) * stab;
            float over = MathUtil.Abs(i.LeanDeg) - limitDeg;
            if (over > 0f) torque -= MathUtil.Sign(i.LeanDeg) * cfg.OverLeanStiffness * over * MathUtil.Deg2Rad * stab;
            float lowW = 1f - stab;
            torque += -cfg.LowSpeedSteerTorque * lowW * steer * MathUtil.Max(0f, spec.steerResponse);
            torque *= o.GripAuthority;
            torque += cfg.LowSpeedInstability * lowW * MathUtil.Sin(leanRad);
            torque = MathUtil.Clamp(torque, -cfg.TorqueLimit, cfg.TorqueLimit);
            if (!i.Grounded) torque *= cfg.AirborneAuthority;
            o.RollTorqueNm = torque * mgh;

            // ---- Steering ----
            float direct = o.DirectSteerBlend;
            float barDirect = steer * spec.maxSteerDeg * MathUtil.Max(0f, spec.steerResponse) / (1f + v / vLow);
            float leanCurv = CurvatureFromLean(i.LeanDeg, v);
            o.LeanCurvature = leanCurv;
            // Rolling backwards the lean-following geometry mirrors: the contact patch trails the other way.
            float travelSign = vSigned < 0f ? -1f : 1f;
            float steerLean = MathUtil.Atan(spec.wheelbaseM * leanCurv) * MathUtil.Rad2Deg * travelSign;
            float csSpeedScale = v > cfg.CountersteerFadeFullMs ? (cfg.CountersteerFadeFullMs / v) * (cfg.CountersteerFadeFullMs / v) : 1f;
            float csSteer = cfg.CountersteerSteerDeg * csSpeedScale * (cfg.CountersteerLeanRad > 1e-4f ? csState / cfg.CountersteerLeanRad : 0f);
            float steerDeg = direct * barDirect + (1f - direct) * (steerLean + csSteer);
            o.SteerAngleDeg = MathUtil.Clamp(steerDeg, -spec.maxSteerDeg, spec.maxSteerDeg);

            o.DemandCurvature = direct * MathUtil.Tan(barDirect * MathUtil.Deg2Rad) / MathUtil.Max(0.3f, spec.wheelbaseM)
                              + (1f - direct) * CurvatureFromLean(targetDeg, v);

            // ---- Yaw assist (tyre camber thrust) ----
            // Signed speed: rolling backwards a right lean turns the bike the other way. The assist stands for the camber
            // thrust of a forward-rolling tyre, so it is withdrawn entirely in reverse and while sliding.
            float desiredYaw = vSigned * leanCurv;                 // rad/s, + right
            o.DesiredYawRateDegS = desiredYaw * MathUtil.Rad2Deg;
            float yawErr = desiredYaw - i.YawRateDegS * MathUtil.Deg2Rad;
            float yawTorque = cfg.YawAssistGain * YawInertiaEstimate / MathUtil.Max(0.02f, cfg.YawAssistTimeConstantS) * yawErr * (1f - direct);
            float yawLimit = cfg.YawAssistLimit * mgh;
            yawTorque = MathUtil.Clamp(yawTorque, -yawLimit, yawLimit) * o.GripAuthority;
            if (!i.Grounded || vSigned < 0f) yawTorque = 0f;
            o.YawTorqueNm = yawTorque;

            // ---- Lateral CoM ----
            o.LateralComShiftM = cfg.HangOffFraction * MathUtil.Max(0.2f, spec.cgHeightM) * MathUtil.Sin(leanRad);

            last = o;
            return o;
        }
    }
}

namespace NoHesi.Core
{
    /// <summary>
    /// Lean / steering controller. Converts the rider's bar input into
    ///  * a target lean angle (kinematic: <c>tan(phi) = v² κ / g</c>, with the demanded curvature κ
    ///    derived from the steer input, a speed curve and a high-speed authority roll-off),
    ///  * a roll torque about the bike's longitudinal axis (cascaded angle→rate controller in units
    ///    of m·g·h, with lean damping and a progressive self-righting term; at walking pace either the
    ///    design's walking mode, which holds the bike up, or the expert mode, in which the controller
    ///    fades out and the rider balances with the bars; and the rider's feet at a stop),
    ///  * the physical steer angle for the front wheel (direct steering at walking pace, blending to
    ///    the lean-following geometric angle <c>atan(wheelbase · κ_lean)</c> at speed, plus a short
    ///    countersteer transient of the opposite sign),
    ///  * a yaw-assist torque ("tyre camber thrust") that drives the yaw rate towards the kinematic
    ///    <c>v · κ_lean</c> so the bike actually turns at the radius implied by its lean,
    ///  * a lateral centre-of-mass shift for the rider hanging off.
    ///
    /// Sign conventions: steer +right, lean +right (roll about +forward), yaw rate +right.
    /// Countersteer (design §6.3): a step of steer input flicks the FRONT WHEEL the opposite way for a moment
    /// while the roll starts in the commanded direction at once, as on a real bike (the lean target follows the
    /// bars through a short lag, with no dead time). An optional wrong-way lean pulse exists as a setting, off by default.
    /// The lean the bars can command is limited by what the tyres can hold (Input.GripLeanLimitDeg), and the
    /// rate-loop gain by what the rigid body's own roll inertia allows at the physics step (Input.RollInertiaKgM2).
    /// All gains are dimensionless multiples of m·g·h so the same numbers work for every bike mass.
    /// </summary>
    public sealed class LeanModel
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
            /// <summary>Speed at which the high-speed authority roll-off equals 1 (it falls as 1/(1+(v/vHigh)²) above). High enough
            /// that full steer still reaches the lean the road's tightest turn needs at the highest police minimum (200 km/h,
            /// RoadLayoutSettings.MaxLeanDeg) on every bike that is held to it.</summary>
            public float AuthorityReferenceMs;
            /// <summary>Lean limit when StabilityAssist is on (deg).</summary>
            public float StabilityAssistMaxLeanDeg;
            /// <summary>Extra self-righting when StabilityAssist is on (fraction, design: 0.25).</summary>
            public float StabilityAssistExtraRighting;
            /// <summary>Fraction of the tyres' peak lateral friction the commanded lean may use: the lean target is clamped to
            /// the lean whose cornering force g·tan(lean) is this fraction of mu at that lean (TireModel.HoldableLeanDeg).
            /// The caller computes that angle and passes it as Input.GripLeanLimitDeg.</summary>
            public float GripLeanUtilisation;
            /// <summary>Time constant (s) with which the friction lean limit follows the supplied value, so a painted line
            /// crossed in a few milliseconds does not twitch the lean target.</summary>
            public float GripLeanLimitTimeConstantS;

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
            /// <summary>Roll torque saturation at standstill (multiples of m·g·h), blended to TorqueLimit as the controller fades
            /// in. At speed the torque stands for what gripping tyres produce; at walking pace it is the rider's own balance,
            /// which can save a lean of about asin(this) and no more (0.6 = 37°).</summary>
            public float LowSpeedTorqueLimit;
            /// <summary>Linear part of the self-righting term at max lean.</summary>
            public float SelfRightingLinear;
            /// <summary>Cubic part of the self-righting term at max lean.</summary>
            public float SelfRightingCubic;
            /// <summary>Extra righting stiffness beyond the lean limit (× m·g·h per rad past the limit).</summary>
            public float OverLeanStiffness;
            /// <summary>Extra fall torque at standstill on top of the real gravity the rigid body already feels (× m·g·h · sin(lean)).
            /// A difficulty knob: 0 (default) leaves the fall rate to physics; above 0 the bike topples faster than gravity alone.</summary>
            public float LowSpeedInstability;
            /// <summary>Expert mode (LowSpeedAssist below 1): roll torque per unit steer at standstill (× m·g·h); steering right
            /// pushes the bike left, so the rider catches a fall by steering into it. Scaled by (1 − LowSpeedAssist).</summary>
            public float LowSpeedSteerTorque;
            /// <summary>Fraction of the lean controller kept active at standstill. 1 (default) = the design §6.2 walking mode:
            /// below lowSpeedStabilityMs the controller keeps holding the bike up, the lean target fades to zero and the
            /// bars steer the front wheel directly, so the bike can be ridden away from a stop. 0 = expert: the
            /// controller fades out and the bike must be balanced by steering into the fall (LowSpeedSteerTorque).</summary>
            public float LowSpeedAssist;
            /// <summary>Fraction of the rate damping kept at standstill when LowSpeedAssist is 0, so an unbalanced bike
            /// topples at the pace of gravity instead of sinking through the controller's damper.</summary>
            public float LowSpeedDamping;
            /// <summary>Largest rate-loop gain per physics step, as a fraction of the dead-beat gain I_roll / (m·g·h·dt) of the
            /// rigid body rolling about its own centre of mass (Input.RollInertiaKgM2). Below 1 the roll rate converges
            /// without changing sign from step to step; above 2 it would diverge.</summary>
            public float RateLoopMaxStepGain;
            /// <summary>Speed (m/s) below which the rider's feet are down: an upright hold fades in towards standstill. 0 = none.</summary>
            public float FootDownSpeedMs;
            /// <summary>Stiffness of the feet-down hold (× m·g·h per rad of lean; must exceed 1 to beat gravity).</summary>
            public float FootDownStiffness;
            /// <summary>Damping of the feet-down hold (× m·g·h per rad/s).</summary>
            public float FootDownDamping;
            /// <summary>Most the rider's legs can hold (× m·g·h): past asin(this) of lean the stopped bike still goes over.</summary>
            public float FootDownMaxTorque;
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
            /// <summary>Optional wrong-way lean-target pulse (rad) per unit of steer step (× spec.countersteerGain). 0 (default):
            /// the roll starts in the commanded direction at once, as on a real motorcycle, and only the front wheel flicks.</summary>
            public float CountersteerLeanRad;
            /// <summary>Decay time constant of the countersteer pulse (s).</summary>
            public float CountersteerTimeConstantS;
            /// <summary>Front-wheel counter-flick (deg) at the peak of a unit steer step at CountersteerFadeFullMs (× spec.countersteerGain); scales with (vFull/v)² above it.</summary>
            public float CountersteerSteerDeg;
            /// <summary>First-order lag (s) of the lean target behind the bar input at speed: the time the rider's bar effort and
            /// the front tyre take to build the roll moment. The roll starts at once (no dead time) but builds smoothly.</summary>
            public float LeanCommandLagS;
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
                AuthorityReferenceMs = 40f,
                StabilityAssistMaxLeanDeg = 50f,
                StabilityAssistExtraRighting = 0.25f,
                GripLeanUtilisation = 0.9f,
                GripLeanLimitTimeConstantS = 0.25f,

                LeanStiffness = 9f,
                LeanDampingGain = 0.2f,
                DampingSpeedGain = 0.6f,
                StiffnessSpeedGain = 0.4f,
                TorqueLimit = 2.2f,
                LowSpeedTorqueLimit = 0.6f,
                SelfRightingLinear = 0.15f,
                SelfRightingCubic = 0.85f,
                OverLeanStiffness = 6f,
                LowSpeedInstability = 0f,
                LowSpeedSteerTorque = 0.5f,
                LowSpeedAssist = 1f,
                LowSpeedDamping = 0.1f,
                RateLoopMaxStepGain = 0.8f,
                FootDownSpeedMs = 1f,
                FootDownStiffness = 4f,
                FootDownDamping = 0.6f,
                FootDownMaxTorque = 0.35f,
                StabilityFullSpeedMultiple = 1.5f,
                StabilityStartSpeedMultiple = 0.5f,
                RateSpeedGain = 0.4f,
                RatePeakFactor = 1.4f,
                AirborneAuthority = 0.3f,
                GripFadeSlipStart = 1.2f,
                GripFadeSlipEnd = 2.2f,
                RearSlipLeanFullDeg = 20f,

                InvertSteerAtSpeed = false,
                InvertSteerSpeedMs = 8.33f,
                InvertSteerBlendMs = 2f,

                CountersteerLeanRad = 0f,
                CountersteerTimeConstantS = 0.1f,
                CountersteerSteerDeg = 2.5f,
                LeanCommandLagS = 0.08f,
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
            public float GripMultiplier;  // 0..1+ weather grip (legacy limit maxLean·sqrt(grip); the friction limit below is the binding one)
            /// <summary>Largest lean (deg) the tyres can hold right now with the configured margin (TireModel.HoldableLeanDeg
            /// from wetness, surface and tyre temperature). The lean target is clamped to it. 0 or less = not supplied.</summary>
            public float GripLeanLimitDeg;
            /// <summary>Roll inertia of the rigid body about its own centre of mass (kg·m²), which bounds the rate-loop gain
            /// at the physics step (Settings.RateLoopMaxStepGain). 0 or less = not supplied (no bound).</summary>
            public float RollInertiaKgM2;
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
            /// <summary>Target lean after the command lag, the optional wrong-way pulse and the walking-mode fade (deg).</summary>
            public float EffectiveTargetLeanDeg;
            /// <summary>Lean limit in force this step (deg): the smaller of the spec/weather limit and the smoothed friction limit.</summary>
            public float LeanLimitDeg;
            /// <summary>Rate-loop gain actually applied (× m·g·h per rad/s) after the step-gain bound and the low-speed fade.</summary>
            public float RateGain;
            /// <summary>0..1 weight of the rider's feet-down hold (1 at standstill).</summary>
            public float FootDown;
            /// <summary>Kinematic curvature implied by the current lean (1/m, + right).</summary>
            public float LeanCurvature;
            /// <summary>Curvature demanded by the steer input (1/m, + right).</summary>
            public float DemandCurvature;
            public float DesiredYawRateDegS;
            public float LeanRateDemandDegS;
            /// <summary>Countersteer pulse: the low-passed steer step (bar units, + after a step to the right). The front wheel
            /// flicks by −CountersteerSteerDeg per unit of it.</summary>
            public float CountersteerPulse;
            /// <summary>Wrong-way lean-target offset from the pulse (deg); 0 unless CountersteerLeanRad is set.</summary>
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

        readonly BikeSpec spec;
        Settings cfg;
        float csPulse;      // countersteer pulse: low-passed steer step, bar units
        float prevSteer;
        bool hasPrevSteer;
        float laggedTargetDeg;  // lean target behind the command lag
        bool hasLaggedTarget;
        float gripLimitDeg; // smoothed friction lean limit; <= 0 while none has been supplied

        public LeanModel(BikeSpec spec) : this(spec, Settings.Default) { }
        public LeanModel(BikeSpec spec, Settings settings) { this.spec = spec; cfg = settings; Reset(); }

        public Settings Config { get => cfg; set => cfg = value; }
        public BikeSpec Spec => spec;

        /// <summary>m·g·h – the torque unit all gains are expressed in (Nm).</summary>
        public float Mgh => spec.TotalMassKg * MathUtil.Gravity * MathUtil.Max(0.2f, spec.cgHeightM);
        /// <summary>Yaw inertia estimate used by the yaw assist (kg·m²).</summary>
        public float YawInertiaEstimate => spec.TotalMassKg * spec.wheelbaseM * spec.wheelbaseM / 8f;

        /// <summary>Largest lean the controller allows (deg): the spec's, or the stability assist's limit when that is lower.</summary>
        public float MaxLeanDeg => cfg.StabilityAssist ? MathUtil.Min(spec.maxLeanDeg, cfg.StabilityAssistMaxLeanDeg) : spec.maxLeanDeg;

        /// <summary>Clears the shaping state and assumes the bars are centred (so a step input after a reset is shaped).</summary>
        public void Reset()
        {
            ResetWithSteer(0f);
            hasLaggedTarget = true;     // upright, bars centred: the lagged target starts at zero
        }

        /// <summary>Clears the shaping state and takes the current steer as the baseline: no pulse on the next step, and
        /// the lagged lean target starts on the target of that step (a bike already settled in its turn).</summary>
        public void ResetWithSteer(float steer)
        {
            csPulse = 0f;
            prevSteer = MathUtil.Clamp(steer, -1f, 1f);
            hasPrevSteer = true;
            laggedTargetDeg = 0f;
            hasLaggedTarget = false;
            gripLimitDeg = 0f;
        }

        // ---------------- Pure helpers (unit-tested) ----------------

        /// <summary>Smallest lean limit ever applied (deg), so the bike can still be steered on ice.</summary>
        public const float MinLeanLimitDeg = 5f;

        /// <summary>Lean limit for the weather grip alone (deg): the spec's mechanical limit scaled by sqrt(grip).</summary>
        public float LeanLimitDeg(float gripMultiplier) => MathUtil.Max(MinLeanLimitDeg, MaxLeanDeg) * MathUtil.Sqrt(MathUtil.Clamp(gripMultiplier, 0.05f, 1.5f));

        /// <summary>Lean limit (deg) with the friction limit applied: the smaller of the weather limit and the lean the tyres
        /// can hold (0 or less = no friction limit known).</summary>
        public float LeanLimitDeg(float gripMultiplier, float gripLeanLimitDeg)
        {
            float limit = LeanLimitDeg(gripMultiplier);
            if (gripLeanLimitDeg > 0f) limit = MathUtil.Min(limit, MathUtil.Max(MinLeanLimitDeg, gripLeanLimitDeg));
            return limit;
        }

        /// <summary>Largest rate-loop gain (× m·g·h per rad/s) the rigid body tolerates at a physics step: RateLoopMaxStepGain
        /// times the dead-beat gain I / (m·g·h·dt) of a body of that roll inertia. Infinite when the inertia is unknown.</summary>
        public float MaxRateGain(float rollInertiaKgM2, float dt)
        {
            if (rollInertiaKgM2 <= 0f || dt <= 0f) return float.PositiveInfinity;
            return MathUtil.Max(0f, cfg.RateLoopMaxStepGain) * rollInertiaKgM2 / (Mgh * dt);
        }

        /// <summary>Rate-loop gain the spec and the speed ask for (× m·g·h per rad/s), before the step-gain bound.</summary>
        public float NominalRateGain(float speedMs)
        {
            float vHigh = MathUtil.Max(1f, spec.highSpeedStabilityMs);
            return MathUtil.Max(0.02f, cfg.LeanDampingGain * MathUtil.Max(0f, spec.leanDamping) * (1f + cfg.DampingSpeedGain * MathUtil.Abs(speedMs) / vHigh));
        }

        /// <summary>0..1 weight of the rider's feet on the ground: 1 at standstill, 0 from FootDownSpeedMs.</summary>
        public float FootDownWeight(float speedMs)
        {
            if (cfg.FootDownSpeedMs <= 1e-3f) return 0f;
            return 1f - MathUtil.SmoothStep(MathUtil.Abs(speedMs) / cfg.FootDownSpeedMs);
        }

        /// <summary>
        /// A rider's steer-into-the-fall reflex for scripted riders (tests, the scenario runner): at walking pace, where the
        /// bars push the bike upright, it returns angleGain·lean + rateGain·leanRate; it fades out between fadeStartMs and
        /// fadeEndMs because at speed the same sign is a lean COMMAND (positive feedback) and the lean controller
        /// holds the bike upright by itself with the bars centred.
        /// </summary>
        public static float BalanceSteer(float leanDeg, float leanRateDegS, float speedMs, float angleGain = 0.08f, float rateGain = 0.02f, float fadeStartMs = 2f, float fadeEndMs = 4f)
        {
            float fade = 1f - MathUtil.InverseLerp(fadeStartMs, MathUtil.Max(fadeStartMs + 1e-3f, fadeEndMs), MathUtil.Abs(speedMs));
            return MathUtil.Clamp(angleGain * leanDeg + rateGain * leanRateDegS, -1f, 1f) * fade;
        }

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

        /// <summary>Target lean angle (deg) for a steer input at a speed and weather grip level (the design §6.2 curve; no friction limit).</summary>
        public float TargetLeanDeg(float steer, float speedMs, float gripMultiplier) => TargetLeanDeg(steer, speedMs, gripMultiplier, 0f);

        /// <summary>Target lean angle (deg) clamped to what the tyres can hold (gripLeanLimitDeg; 0 or less = unknown).</summary>
        public float TargetLeanDeg(float steer, float speedMs, float gripMultiplier, float gripLeanLimitDeg)
        {
            steer = MathUtil.Clamp(steer, -1f, 1f);
            // The bike's own lean range, not the stability assist's: the assist only caps the result (LeanLimitDeg). Scaling the
            // whole curve down to its 50° would take a quarter of the steering away at every lean.
            float fullLean = MathUtil.Min(89f, spec.maxLeanDeg * FullSteerLeanFraction(speedMs));
            float tanFull = MathUtil.Tan(fullLean * MathUtil.Deg2Rad);
            float tanTarget = steer * tanFull * SteerAuthority(speedMs);
            float lean = MathUtil.Atan(tanTarget) * MathUtil.Rad2Deg;
            float limit = LeanLimitDeg(gripMultiplier, gripLeanLimitDeg);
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

            // ---- Lean limit: the spec/weather limit and what the tyres can hold (smoothed) ----
            if (i.GripLeanLimitDeg > 0f)
            {
                if (gripLimitDeg <= 0f) gripLimitDeg = i.GripLeanLimitDeg;
                else gripLimitDeg += (i.GripLeanLimitDeg - gripLimitDeg) * (1f - MathUtil.Exp(-dt / MathUtil.Max(1e-3f, cfg.GripLeanLimitTimeConstantS)));
            }
            else gripLimitDeg = 0f;
            float limitDeg = LeanLimitDeg(i.GripMultiplier, gripLimitDeg);
            o.LeanLimitDeg = limitDeg;

            // ---- Target lean ----
            float targetDeg = TargetLeanDeg(steer, v, i.GripMultiplier, gripLimitDeg);
            o.TargetLeanDeg = targetDeg;

            // ---- Countersteer pulse: the low-passed steer step (fades in with speed) ----
            if (!hasPrevSteer) { prevSteer = steer; hasPrevSteer = true; }
            float dSteer = steer - prevSteer;
            prevSteer = steer;
            float csW = CountersteerWeight(v) * MathUtil.Max(0f, spec.countersteerGain);
            csPulse *= MathUtil.Exp(-dt / MathUtil.Max(0.01f, cfg.CountersteerTimeConstantS));
            csPulse += dSteer * csW;
            o.CountersteerPulse = csPulse;
            float csDeg = -csPulse * cfg.CountersteerLeanRad * MathUtil.Rad2Deg;   // optional wrong-way lean (0 by default)
            o.CountersteerPulseDeg = csDeg;

            // Command lag: at speed the lean target follows the bars through a short first-order lag (no dead time).
            if (!hasLaggedTarget) { laggedTargetDeg = targetDeg; hasLaggedTarget = true; }
            float lagS = MathUtil.Max(0f, cfg.LeanCommandLagS) * CountersteerWeight(v);
            laggedTargetDeg = lagS > 1e-4f ? laggedTargetDeg + (targetDeg - laggedTargetDeg) * (1f - MathUtil.Exp(-dt / lagS)) : targetDeg;
            float baseTarget = laggedTargetDeg;

            // Walking mode (design §6.2, LowSpeedAssist): the lean target fades to zero towards standstill.
            float stab = o.StabilityBlend;
            float walkTarget = MathUtil.Lerp(1f, stab, cfg.LowSpeedAssist);
            float effTargetDeg = MathUtil.Clamp((baseTarget + csDeg) * walkTarget, -limitDeg, limitDeg);
            o.EffectiveTargetLeanDeg = effTargetDeg;

            // ---- Roll controller ----
            // Cascade: lean error -> rate demand (kp / kd, rate limited) -> torque kd·(demand − rate). The rate gain is
            // bounded by the rigid body's own roll inertia at this step size (a 100 Hz rate loop with more than the
            // dead-beat gain makes the roll rate alternate every step), and fades with the controller at walking pace so an
            // unbalanced bike topples at the pace of gravity rather than sinking through a damper.
            float lowBlend = MathUtil.Lerp(cfg.LowSpeedAssist, 1f, stab);
            float kp = cfg.LeanStiffness * MathUtil.Max(0f, spec.leanResponse) * (1f + cfg.StiffnessSpeedGain * v / vHigh) * lowBlend;
            float kdNominal = NominalRateGain(v);
            float kdMax = MaxRateGain(i.RollInertiaKgM2, dt);
            float kd = MathUtil.Min(kdNominal, kdMax) * MathUtil.Lerp(MathUtil.Lerp(cfg.LowSpeedDamping, 1f, cfg.LowSpeedAssist), 1f, stab);
            o.RateGain = kd;

            float leanRad = i.LeanDeg * MathUtil.Deg2Rad;
            float leanRate = i.LeanRateDegS * MathUtil.Deg2Rad;
            float errRad = (effTargetDeg - i.LeanDeg) * MathUtil.Deg2Rad;
            float maxRate = MaxLeanRateDegS(v) * MathUtil.Deg2Rad;
            float rateDemand = MathUtil.Clamp(kp / kdNominal * errRad, -maxRate, maxRate);
            o.LeanRateDemandDegS = rateDemand * MathUtil.Rad2Deg;

            // Everything the tyres have to produce (angle/rate tracking, self-righting, the over-lean spring and the
            // bar-push at walking pace) fades with the grip authority; a sliding tyre leaves the bike to gravity.
            float torque = kd * (rateDemand - leanRate);
            torque += (SelfRighting(i.LeanDeg) - SelfRighting(effTargetDeg)) * stab;
            float over = MathUtil.Abs(i.LeanDeg) - limitDeg;
            if (over > 0f) torque -= MathUtil.Sign(i.LeanDeg) * cfg.OverLeanStiffness * over * MathUtil.Deg2Rad * stab;
            float lowW = 1f - stab;
            torque += -cfg.LowSpeedSteerTorque * (1f - MathUtil.Clamp01(cfg.LowSpeedAssist)) * lowW * steer * MathUtil.Max(0f, spec.steerResponse);
            torque *= o.GripAuthority;
            torque += cfg.LowSpeedInstability * lowW * MathUtil.Sin(leanRad);
            // Feet down at a stop: the rider's legs, not the tyres, so it does not fade with grip; limited to what legs hold.
            float foot = i.Grounded ? FootDownWeight(v) : 0f;
            o.FootDown = foot;
            if (foot > 0f)
            {
                float footDamping = MathUtil.Min(cfg.FootDownDamping, MathUtil.Max(0f, kdMax - kd));
                float hold = -cfg.FootDownStiffness * leanRad - footDamping * leanRate;
                torque += foot * MathUtil.Clamp(hold, -cfg.FootDownMaxTorque, cfg.FootDownMaxTorque);
            }
            float torqueLimit = MathUtil.Lerp(MathUtil.Min(cfg.LowSpeedTorqueLimit, cfg.TorqueLimit), cfg.TorqueLimit, stab);
            torque = MathUtil.Clamp(torque, -torqueLimit, torqueLimit);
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
            // Countersteer (design §6.3): the front wheel flicks against the steer step, which moves the contact patches
            // out from under the bike and lets it fall into the turn.
            float csSpeedScale = v > cfg.CountersteerFadeFullMs ? (cfg.CountersteerFadeFullMs / v) * (cfg.CountersteerFadeFullMs / v) : 1f;
            float csSteer = -cfg.CountersteerSteerDeg * csSpeedScale * csPulse;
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

            return o;
        }
    }
}

namespace NoHesi.Core
{
    /// <summary>
    /// Engine, clutch and gearbox simulation. Engine-independent: fed the rear wheel speed and
    /// the rider's pedals every physics step, it produces the torque to apply at the rear wheel.
    ///
    /// Two regimes:
    ///  * <b>Locked</b> – the clutch is fully engaged, the rear wheel is on the ground and the wheel
    ///    speed is above the stall zone. Engine rpm follows the wheel through the gear ratio and
    ///    the whole engine torque (drive or engine braking) is passed to the wheel.
    ///  * <b>Slipping</b> – at launch, with the clutch pulled, in neutral, or with the rear wheel in
    ///    the air. The crank integrates with its own inertia under engine torque minus the clutch
    ///    torque; the clutch transmits up to its capacity, which ramps up with rpm above idle so the
    ///    bike can launch from standstill and the engine can never stall (an idle governor holds
    ///    idle rpm against the drag).
    ///  * <b>Shifting</b> – for <c>shiftTimeS</c> after a gear change on a bike without a full
    ///    quickshifter (design §6.7 shift cut): the ignition is cut to the quickshifter fraction, the
    ///    same fraction of the engine torque still reaches the wheel, and the revs are matched to the
    ///    new gear (falling on the way up, blipped on the way down), so the clutch re-engages without a
    ///    surge on upshifts or a rear-wheel chirp on downshifts.
    ///
    /// While the clutch is locked the engine's inertia turns with the rear wheel:
    /// <see cref="ReflectedInertiaKgM2"/> is what the Runtime adds to the wheel so wheelspin and
    /// lock-up build at the rate a real driveline allows.
    ///
    /// The rev limiter is a soft throttle cut that ramps in over a band below the redline and is
    /// total above it. The automatic gearbox shifts up near the redline and down when rpm falls
    /// below a threshold; manual shifts are honoured in both modes (manual mode disables the
    /// automatic logic). Gear 0 is neutral.
    /// </summary>
    public sealed class EngineModel : ISimModel
    {
        public struct Settings
        {
            /// <summary>Automatic upshift when wheel-derived rpm reaches this fraction of redline, or the start of the soft limiter band if that is lower.</summary>
            public float UpshiftRpmFraction;
            /// <summary>Automatic downshift when wheel-derived rpm falls below this fraction of redline.</summary>
            public float DownshiftRpmFraction;
            /// <summary>Rpm after an automatic downshift must stay below this fraction of redline.</summary>
            public float DownshiftMaxRpmFraction;
            /// <summary>Minimum time between automatic shifts (anti-hunting).</summary>
            public float MinShiftIntervalS;
            /// <summary>The rpm must stay above the upshift threshold for this long (s) before the automatic box shifts up, so a
            /// single sample of wheelspin does not change gear.</summary>
            public float UpshiftDwellS;
            /// <summary>Clutch torque capacity as a multiple of peak engine torque.</summary>
            public float ClutchCapacityFactor;
            /// <summary>Rpm (as a multiple of idle) where the clutch starts to bite during a launch.</summary>
            public float ClutchBiteIdleMultiple;
            /// <summary>Rpm (as a multiple of idle) where the clutch reaches full capacity.</summary>
            public float ClutchFullIdleMultiple;
            /// <summary>Rpm difference below which a slipping clutch locks.</summary>
            public float LockToleranceRpm;
            /// <summary>Wheel rpm must exceed idle times this to lock; below it the clutch slips to avoid a stall.</summary>
            public float StallIdleMultiple;
            /// <summary>Width of the soft rev-limiter band below the redline (rpm).</summary>
            public float LimiterSoftBandRpm;
            /// <summary>Torque the idle governor can add to hold idle (Nm).</summary>
            public float IdleGovernorNm;
            /// <summary>Rpm band below idle over which the governor ramps to full torque.</summary>
            public float IdleGovernorBandRpm;
            /// <summary>A manual downshift that would exceed this fraction of redline is refused.</summary>
            public float ManualDownshiftMaxRpmFraction;
            /// <summary>Speed (m/s) below which neutral can be selected manually.</summary>
            public float NeutralMaxSpeedMs;

            public static Settings Default => new Settings
            {
                UpshiftRpmFraction = 0.95f,
                DownshiftRpmFraction = 0.45f,
                DownshiftMaxRpmFraction = 0.9f,
                MinShiftIntervalS = 0.35f,
                UpshiftDwellS = 0.05f,
                ClutchCapacityFactor = 1.6f,
                ClutchBiteIdleMultiple = 1.5f,
                ClutchFullIdleMultiple = 4.0f,
                LockToleranceRpm = 150f,
                StallIdleMultiple = 1.05f,
                LimiterSoftBandRpm = 400f,
                IdleGovernorNm = 30f,
                IdleGovernorBandRpm = 300f,
                ManualDownshiftMaxRpmFraction = 1.05f,
                NeutralMaxSpeedMs = 1.5f,
            };
        }

        readonly BikeSpec spec;
        Settings cfg;

        // inputs for ISimModel.Step
        float inThrottle, inClutch, inWheelRadS;
        bool inShiftUp, inShiftDown, inRearGrounded;

        float rpm;
        int gear;
        float shiftTimer;
        float timeSinceShift;
        bool clutchLocked;
        float clutchEngagement;
        float engineTorqueNm;
        float driveTorqueNm;
        float throttleApplied;
        float limiterCut;
        float wheelRpmInGear;
        float lastShiftDirection;
        float tractionCut;
        bool launchActive;
        bool launchRevsUp;
        float upshiftDwell;
        bool shiftCutActive;

        public EngineModel(BikeSpec spec) : this(spec, Settings.Default) { }

        public EngineModel(BikeSpec spec, Settings settings)
        {
            this.spec = spec;
            cfg = settings;
            Reset();
        }

        public BikeSpec Spec => spec;
        public Settings Config { get => cfg; set => cfg = value; }

        /// <summary>True = automatic gearbox (default). False = manual: only ShiftUp/ShiftDown change gear.</summary>
        public bool Automatic { get; set; } = true;

        /// <summary>
        /// ECU traction control switch (design §12.4, ECU tier 3). Only has an effect on a spec whose
        /// <see cref="BikeSpec.tractionControlSlip"/> is above zero; the Settings menu toggles it.
        /// </summary>
        public bool TractionControlEnabled { get; set; } = true;
        /// <summary>
        /// Rear-wheel forward slip ratio the traction control acts on (magnitude). Fed by the Runtime from the
        /// rear WheelCollider every physics step; left at 0 the TC never intervenes.
        /// </summary>
        public float RearSlip { get; set; }
        /// <summary>0..1 fraction of throttle removed by traction control this step.</summary>
        public float TractionControlCut => tractionCut;
        /// <summary>Throttle above which launch control arms (the rider has to pin it).</summary>
        public const float LaunchThrottleThreshold = 0.9f;
        /// <summary>True while launch control is holding the revs at the spec's launch rpm.</summary>
        public bool LaunchControlActive => launchActive;

        public float Rpm => rpm;
        /// <summary>Current gear, 0 = neutral.</summary>
        public int Gear => gear;
        public bool IsShifting => shiftTimer > 0f;
        /// <summary>True while a shift without a full quickshifter is cutting the ignition and matching the revs.</summary>
        public bool ShiftCutActive => shiftCutActive;
        /// <summary>
        /// Engine inertia as the rear wheel feels it (kg·m²): engineInertia × overall ratio² while the clutch is locked,
        /// 0 while it slips, is open or the box is in neutral. The Runtime adds it to the rear wheel's own inertia.
        /// </summary>
        public float ReflectedInertiaKgM2
        {
            get
            {
                if (!clutchLocked) return 0f;
                float ratio = spec.OverallRatio(gear);
                return MathUtil.Max(0f, spec.engineInertia) * ratio * ratio;
            }
        }
        public float ShiftTimer => shiftTimer;
        public bool ClutchLocked => clutchLocked;
        /// <summary>0 = clutch transmitting nothing, 1 = locked.</summary>
        public float ClutchEngagement => clutchEngagement;
        /// <summary>Torque at the crank after throttle, limiter and governor (Nm, negative = engine braking).</summary>
        public float EngineTorqueNm => engineTorqueNm;
        /// <summary>Torque to apply at the rear wheel (Nm, negative = engine braking).</summary>
        public float DriveTorqueNm => driveTorqueNm;
        public float ThrottleApplied => throttleApplied;
        /// <summary>0..1 fraction of throttle removed by the rev limiter.</summary>
        public float RevLimiterCut => limiterCut;
        /// <summary>Engine rpm the rear wheel would impose in the current gear.</summary>
        public float WheelRpmInGear => wheelRpmInGear;
        /// <summary>+1 after an upshift, -1 after a downshift, 0 at reset (for audio/HUD).</summary>
        public float LastShiftDirection => lastShiftDirection;

        public float RedlineRpm => spec.redlineRpm;
        public float Rpm01 => MathUtil.Clamp01(rpm / MathUtil.Max(1f, spec.redlineRpm));

        public void Reset()
        {
            rpm = spec.idleRpm;
            gear = 1;
            shiftTimer = 0f;
            timeSinceShift = 10f;
            clutchLocked = false;
            clutchEngagement = 0f;
            engineTorqueNm = 0f;
            driveTorqueNm = 0f;
            throttleApplied = 0f;
            limiterCut = 0f;
            wheelRpmInGear = 0f;
            lastShiftDirection = 0f;
            tractionCut = 0f;
            launchActive = false;
            launchRevsUp = false;
            upshiftDwell = 0f;
            shiftCutActive = false;
            RearSlip = 0f;
            inThrottle = inClutch = inWheelRadS = 0f;
            inShiftUp = inShiftDown = false;
            inRearGrounded = true;
        }

        /// <summary>Resets and selects the gear/rpm that match a ground speed (used by ResetTo).</summary>
        public void ResetToSpeed(float speedMs)
        {
            Reset();
            float wheelRadS = MathUtil.Max(0f, speedMs) / MathUtil.Max(0.05f, spec.wheelRadiusM);
            int count = spec.GearCount;
            int chosen = 1;
            for (int g = 1; g <= count; g++)
            {
                chosen = g;
                if (spec.WheelRadSToRpm(wheelRadS, g) <= spec.redlineRpm * 0.8f) break;
            }
            gear = chosen;
            wheelRpmInGear = spec.WheelRadSToRpm(wheelRadS, gear);
            if (wheelRpmInGear > spec.idleRpm * cfg.StallIdleMultiple)
            {
                rpm = wheelRpmInGear;
                clutchLocked = true;
                clutchEngagement = 1f;
            }
            inWheelRadS = wheelRadS;
        }

        public void SetInputs(float throttle, float clutch, bool shiftUp, bool shiftDown, float rearWheelRadS, bool rearGrounded)
        {
            inThrottle = MathUtil.Clamp01(throttle);
            inClutch = MathUtil.Clamp01(clutch);
            inShiftUp = shiftUp;
            inShiftDown = shiftDown;
            inWheelRadS = rearWheelRadS;
            inRearGrounded = rearGrounded;
        }

        public void Step(float throttle, float clutch, bool shiftUp, bool shiftDown, float rearWheelRadS, bool rearGrounded, float dt)
        {
            SetInputs(throttle, clutch, shiftUp, shiftDown, rearWheelRadS, rearGrounded);
            Step(dt);
        }

        public void Step(float dt)
        {
            if (dt <= 0f) return;
            float redline = MathUtil.Max(1000f, spec.redlineRpm);
            float idle = MathUtil.Max(200f, spec.idleRpm);

            timeSinceShift += dt;
            if (shiftTimer > 0f) shiftTimer = MathUtil.Max(0f, shiftTimer - dt);

            // ---- Gear selection ----
            if (inShiftUp) TryShift(+1, inWheelRadS);
            else if (inShiftDown) TryShift(-1, inWheelRadS);
            inShiftUp = inShiftDown = false;

            // The soft limiter's band is needed by the shift logic too: a bike whose band reaches below the upshift point (a
            // wide band, a low redline) shifts up where the cut begins instead of hanging on the limiter.
            float band = MathUtil.Max(1f, cfg.LimiterSoftBandRpm * MathUtil.Max(0.1f, spec.limiterSoftBandScale));
            float upshiftRpm = MathUtil.Min(redline * cfg.UpshiftRpmFraction, redline - band);

            if (Automatic)
            {
                if (gear == 0) SelectGear(1);
                else if (!IsShifting && timeSinceShift >= cfg.MinShiftIntervalS && inRearGrounded && inClutch < 0.5f)
                {
                    float wheelRpmNow = spec.WheelRadSToRpm(inWheelRadS, gear);
                    bool wantUp = gear < spec.GearCount && wheelRpmNow >= upshiftRpm && inThrottle > 0.05f;
                    upshiftDwell = wantUp ? upshiftDwell + dt : 0f;
                    if (wantUp)
                    {
                        if (upshiftDwell >= cfg.UpshiftDwellS) { TryShift(+1, inWheelRadS); upshiftDwell = 0f; }
                    }
                    else if (gear > 1 && wheelRpmNow < redline * cfg.DownshiftRpmFraction)
                    {
                        float after = spec.WheelRadSToRpm(inWheelRadS, gear - 1);
                        if (after < redline * cfg.DownshiftMaxRpmFraction) TryShift(-1, inWheelRadS);
                    }
                }
                else upshiftDwell = 0f;
            }

            float ratio = spec.OverallRatio(gear);
            bool inGear = ratio > 0f;
            wheelRpmInGear = inGear ? spec.WheelRadSToRpm(inWheelRadS, gear) : 0f;

            // ---- ECU: throttle map, traction control, launch control (design §12.4) ----
            float mappedThrottle = spec.MapThrottle(inThrottle);
            float tcTarget = 0f;
            if (TractionControlEnabled && spec.tractionControlSlip > 0f && inRearGrounded && inGear)
                tcTarget = MathUtil.Clamp01((MathUtil.Abs(RearSlip) - spec.tractionControlSlip) / MathUtil.Max(0.01f, spec.tractionControlBand));
            float tcTau = MathUtil.Max(0f, spec.tractionControlSmoothingS);
            tractionCut = tcTau <= dt ? tcTarget : tractionCut + (tcTarget - tractionCut) * (dt / tcTau);
            mappedThrottle *= 1f - tractionCut;
            // Launch control: with the throttle pinned in first gear and the clutch still slipping off the line, the revs are
            // capped at the launch rpm through the same soft cut as the limiter. Once they have got there (a rider who waits
            // with the lever in), the clutch bites higher (see below), so the bike leaves from the launch rpm instead of
            // dropping to just above idle. A rider who simply opens the throttle from idle keeps the ordinary bite: making the
            // revs climb first would only cost time. It arms only below the launch speed and then holds until the clutch has
            // hooked up (locked) or the throttle is eased, so the hand-over to the locked drive has no torque step.
            float groundSpeed = MathUtil.Abs(inWheelRadS) * MathUtil.Max(0.05f, spec.wheelRadiusM);
            bool launchCanHold = spec.launchControlRpm > idle && gear == 1 && !clutchLocked && inRearGrounded && inThrottle >= LaunchThrottleThreshold;
            launchActive = launchCanHold && (launchActive || groundSpeed < spec.launchControlMaxSpeedMs);
            if (!launchActive) launchRevsUp = false;
            float limitRpm = launchActive ? MathUtil.Min(redline, spec.launchControlRpm) : redline;

            // ---- Rev limiter (soft band below redline, full cut above) ----
            if (launchActive && rpm >= limitRpm - band) launchRevsUp = true;
            limiterCut = MathUtil.Clamp01((rpm - (limitRpm - band)) / band);
            throttleApplied = mappedThrottle * (1f - limiterCut);

            // ---- Crank torque ----
            float governor = cfg.IdleGovernorNm * MathUtil.Clamp01((idle - rpm) / MathUtil.Max(1f, cfg.IdleGovernorBandRpm));
            engineTorqueNm = spec.EngineTorque(rpm, throttleApplied) + governor;

            // ---- Clutch ----
            float pedal = 1f - inClutch;
            float quickshift = MathUtil.Clamp01(spec.quickshifter);
            // Shift cut (design §6.7): in gear, on the ground, lever out, no full quickshifter.
            shiftCutActive = IsShifting && quickshift < 1f && inGear && inRearGrounded && pedal > 0.5f;
            if (IsShifting) pedal *= quickshift;
            float capacityFull = cfg.ClutchCapacityFactor * MathUtil.Max(1f, spec.peakTorqueNm);
            float biteRpm = idle * cfg.ClutchBiteIdleMultiple;
            float fullRpm = MathUtil.Max(biteRpm + 1f, idle * cfg.ClutchFullIdleMultiple);
            if (launchRevsUp && limitRpm - band > fullRpm)
            {
                // Shift the clutch's bite window up so it reaches full capacity where the launch cut begins.
                float window = fullRpm - biteRpm;
                fullRpm = limitRpm - band;
                biteRpm = fullRpm - window;
            }
            float launchRamp = MathUtil.Clamp01((rpm - biteRpm) / (fullRpm - biteRpm));
            float capacity = inGear ? pedal * capacityFull * launchRamp : 0f;

            bool canLock = inGear && inRearGrounded && pedal > 0.99f && wheelRpmInGear > idle * cfg.StallIdleMultiple;
            if (clutchLocked)
            {
                if (!canLock || MathUtil.Abs(engineTorqueNm) > capacityFull) clutchLocked = false;
            }
            else if (canLock && MathUtil.Abs(rpm - wheelRpmInGear) <= cfg.LockToleranceRpm)
            {
                clutchLocked = true;
            }

            float transmitted;
            if (shiftCutActive)
            {
                // The rider (or the ECU) cuts the ignition to the quickshifter fraction and matches the revs to the gear
                // just selected: they fall with the cut on the way up and are blipped on the way down, arriving at the
                // wheel-imposed rpm as the shift completes, so the clutch re-locks with no slip left to dump.
                clutchLocked = false;
                float matchRpm = MathUtil.Clamp(wheelRpmInGear, idle, redline);
                rpm += (matchRpm - rpm) * MathUtil.Clamp01(dt / MathUtil.Max(dt, shiftTimer));   // exactly matched on the last step of the cut
                limiterCut = MathUtil.Clamp01((rpm - (redline - band)) / band);
                throttleApplied = mappedThrottle * quickshift * (1f - limiterCut);
                engineTorqueNm = spec.EngineTorque(rpm, throttleApplied);
                transmitted = quickshift * engineTorqueNm;
                clutchEngagement = quickshift;
            }
            else if (clutchLocked)
            {
                rpm = wheelRpmInGear;
                // Re-evaluate limiter/torque at the wheel-imposed rpm (downshift over-rev, etc.).
                limiterCut = MathUtil.Clamp01((rpm - (redline - band)) / band);
                throttleApplied = mappedThrottle * (1f - limiterCut);
                engineTorqueNm = spec.EngineTorque(rpm, throttleApplied);
                transmitted = engineTorqueNm;
                clutchEngagement = 1f;
            }
            else
            {
                float slip = rpm - wheelRpmInGear;
                float dir = inGear ? (slip >= 0f ? 1f : -1f) : 0f;
                transmitted = dir * capacity;
                // Do not let the clutch torque reverse the slip within one step (prevents chatter).
                float inertia = MathUtil.Max(0.005f, spec.engineInertia);
                float maxTorqueThisStep = MathUtil.Abs(slip) * Units.RpmToRadS * inertia / dt + MathUtil.Abs(engineTorqueNm);
                if (!inRearGrounded && inGear)
                {
                    // Free wheel in the air: do not spin it past the engine within one step (prevents 100 Hz chatter).
                    float wheelInertia = MathUtil.Max(0.05f, 0.5f * spec.rearWheelMassKg * spec.wheelRadiusM * spec.wheelRadiusM);
                    float wheelSlipRadS = MathUtil.Abs(slip) * Units.RpmToRadS / ratio;
                    float maxAtClutch = wheelSlipRadS * wheelInertia / dt / (ratio * MathUtil.Clamp(spec.drivelineEfficiency, 0.1f, 1f));
                    if (maxAtClutch < maxTorqueThisStep) maxTorqueThisStep = maxAtClutch;
                }
                if (MathUtil.Abs(transmitted) > maxTorqueThisStep) transmitted = dir * maxTorqueThisStep;
                clutchEngagement = capacityFull > 0f ? MathUtil.Clamp01(MathUtil.Abs(capacity) / capacityFull) : 0f;

                float rpmDot = (engineTorqueNm - transmitted) / inertia / Units.RpmToRadS;
                rpm += rpmDot * dt;
                rpm = MathUtil.Clamp(rpm, idle * 0.6f, redline * 1.03f);
            }

            driveTorqueNm = transmitted * ratio * MathUtil.Clamp(spec.drivelineEfficiency, 0.1f, 1f);
        }

        void TryShift(int direction, float wheelRadS)
        {
            int target = gear + direction;
            if (target < 0 || target > spec.GearCount) return;
            if (direction < 0 && target >= 1)
            {
                float after = spec.WheelRadSToRpm(wheelRadS, target);
                if (after > spec.redlineRpm * cfg.ManualDownshiftMaxRpmFraction) return;
            }
            if (target == 0)
            {
                float speed = wheelRadS * spec.wheelRadiusM;
                if (MathUtil.Abs(speed) > cfg.NeutralMaxSpeedMs) return;
            }
            SelectGear(target);
            lastShiftDirection = direction;
            shiftTimer = MathUtil.Max(0f, spec.shiftTimeS);
            timeSinceShift = 0f;
            if (clutchLocked && target == 0) clutchLocked = false;
        }

        void SelectGear(int g)
        {
            gear = MathUtil.Clamp(g, 0, spec.GearCount);
        }
    }
}

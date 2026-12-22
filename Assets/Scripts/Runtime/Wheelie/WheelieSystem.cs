using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Sits beside the MotorcycleController (added by the bootstrap; finds the controller itself). Every physics
    /// step, after the controller has integrated and published its telemetry, it:
    ///   1. smooths the rider-weight input and moves the centre of mass through ApplyRiderOffset
    ///      (range scaled by spec.wheelieEase, briefly nudged forward after a hard landing);
    ///   2. computes the balance point and margin from the BalancePointModel and publishes them with SetWheelieInfo
    ///      (telemetry WheelieActive = a counted wheelie, not merely an unloaded front wheel);
    ///   3. detects loop-outs (LoopOutDetector: design §7.5 timed rule, hard angle, or the moment balance saying the rear
    ///      brake can no longer win) and raises RunEvents.Crashed(LoopOut) once;
    ///   4. feeds the WheelieTracker with the ground speed and distance of the centre of mass (taken from the Rigidbody,
    ///      never along the pitched-up bike) and raises RunEvents.WheelieStarted / WheelieEnded with the economy's money
    ///      (WheelieScorer), once the crash system has judged the landing;
    ///   5. shapes the rider's input for the optional assist (design §7.8: rear brake added and throttle cut through
    ///      MotorcycleController.ApplyAssistInput, consumed by the controller's next step; no hidden torque);
    ///   6. shakes the bars when the wheelie lands on a front wheel that has stopped turning (design §7.4).
    /// The ease-driven lift bias (BalancePointModel.LiftBiasMomentNm) is a debug aid only, off by default: nothing in the
    /// code produces a wheelie, the moment balance does (design §7.1).
    /// </summary>
    [DefaultExecutionOrder(50)]
    [DisallowMultipleComponent]
    public sealed class WheelieSystem : MonoBehaviour
    {
        const string AssistOnText = "Wheelie assist ON";
        const string AssistOffText = "Wheelie assist OFF";
        const string LoopOutTag = "LoopOut";

        [Header("Rider weight")]
        [Tooltip("Seconds the rider takes to move across the full back-to-front range (weight input −1 to +1; design §6.4: 0.35). Divided by spec.wheelieControlAuthority per bike.")] public float riderShiftTimeS = 0.35f;
        [Tooltip("Return the rider to neutral once the bike has crashed.")] public bool neutralWhenCrashed = true;

        [Header("Balance point & loop-out")]
        public BalanceTuning balance = new BalanceTuning();
        [Tooltip("Raise RunEvents.Crashed with Cause = LoopOut when the loop-out condition is met (once per wheelie).")] public bool raiseCrashOnLoopOut = true;
        [Tooltip("Also call MotorcycleController.SetCrashed(true) on a loop-out so the drive stops even without a Crash system (harmless if it does the same).")] public bool setControllerCrashedOnLoopOut = true;
        [Tooltip("Only call a loop-out while the rear wheel is on the ground (ignores pitched-up jumps: nothing is decided or remembered while the rear is in the air).")] public bool requireRearGroundedForLoopOut = false;

        [Header("Tracking")]
        public TrackerTuning tracking = new TrackerTuning();

        [Tooltip("Hold the wheelie's end (its money and its toast) until the crash system has finished judging the landing (0.1 s of fork compression after the touchdown, design §7.6), so a landing the fork upgrades to a Slam pays half. Off, or without a crash system, the pitch rate at the touchdown decides alone.")] public bool waitForLandingJudge = true;

        [Header("Scoring")]
        public ScorerTuning scoring = new ScorerTuning();

        [Header("Assist")]
        [Tooltip("Wheelie assist state at start. Overridden by the save's GameSettingsData.wheelieAssist when a save service is registered; RiderInput.WheelieAssistToggle flips it at runtime.")] public bool assistEnabled = false;
        [Tooltip("Read the assist state from the saved settings at start and write toggles back to them.")] public bool syncAssistWithSettings = true;
        [Tooltip("Raise RunEvents.Notification when the assist is toggled.")] public bool notifyAssistToggle = true;
        public AssistTuning assist = new AssistTuning();

        [Header("Lift bias (debug aid, spec.wheelieEase)")]
        [Tooltip("DEBUG ONLY (default off): inject the ease-driven lift bias torque near zero pitch through AddPitchTorque. With it off, wheelie character comes solely from the spec's geometry (CoM height/position), torque curve and gearing through the real moment balance, as design §7.1 requires; wheelieEase then only scales the rider's reach.")] public bool applyLiftBias = false;

        [Header("Landing")]
        [Tooltip("Nose-down pitch rate at touchdown (deg/s) above which the rider is nudged forward over the bars.")] public float landingNudgeRateDegS = 60f;
        [Tooltip("Nose-down pitch rate (deg/s) at which the nudge reaches its full size.")] public float landingNudgeFullRateDegS = 140f;
        [Tooltip("Forward CoM nudge at a full-rate landing (m); the suspension does the rest.")] public float landingNudgeM = 0.08f;
        [Tooltip("Seconds the landing nudge takes to fade out.")] public float landingNudgeDurationS = 0.3f;
        public TankSlapperTuning tankSlapper = new TankSlapperTuning();

        // ---- wiring ----
        MotorcycleController controller;
        BikeSpec boundSpec;
        BalancePointModel balanceModel;
        LoopOutDetector loopOutDetector;
        WheelieTracker tracker;
        WheelieScorer scorer;
        WheelieAssistModel assistModel;

        // ---- state ----
        float riderWeightApplied;
        float landingNudgeAmplitude, landingNudgeTimer, landingNudgeNow;
        bool loopOutRaised;
        bool raisingCrash;
        bool externalCrash;
        bool externalLoopOutPending;
        bool wasCrashed;
        bool assistUsedThisWheelie;
        bool startRaised;
        bool runOver;               // EndForRun: nothing is a wheelie any more until the next run or reset
        float lastDistance;
        float groundSpeed, groundDistance;
        float frontRimSpeedAirMs;
        float lastTankSlapperS;
        float balanceDeg, marginDeg, loopOutDeg;
        float lastLiftBias;
        WheelieAssistModel.Output lastAssist = new WheelieAssistModel.Output { ThrottleScale = 1f };
        WheelieResult lastResult;
        bool hasResult;

        // ---- public surface ----
        public MotorcycleController Controller => controller;
        public BalancePointModel Balance => balanceModel;
        public LoopOutDetector LoopOut => loopOutDetector;
        public WheelieTracker Tracker => tracker;
        public WheelieScorer Scorer => scorer;
        public WheelieAssistModel Assist => assistModel;
        public bool AssistEnabled => assistEnabled;
        /// <summary>Rider weight (−1..1) after smoothing, as applied to the centre of mass.</summary>
        public float RiderWeightApplied => riderWeightApplied;
        public float BalanceAngleDeg => balanceDeg;
        public float MarginDeg => marginDeg;
        public float LoopOutAngleDeg => loopOutDeg;
        /// <summary>Speed over the ground (m/s): the horizontal speed of the centre of mass, whatever the pitch (and whatever
        /// axis the controller's speedometer uses). This is what the wheelie's distance and average speed are built from.</summary>
        public float GroundSpeedMs => groundSpeed;
        /// <summary>Seconds of steer shake the last touchdown on a stopped front wheel asked the controller for (0 = none).</summary>
        public float LastTankSlapperS => lastTankSlapperS;
        /// <summary>True once the current lift has counted as a wheelie (also what Telemetry.WheelieActive reports).</summary>
        public bool WheelieActive => tracker != null && tracker.IsActive;
        /// <summary>True while the front wheel is off the ground (counted or not).</summary>
        public bool FrontUp => tracker != null && tracker.FrontUp;
        public WheelieTracker.Progress Progress => tracker != null ? tracker.Current : default;
        public WheelieResult LastResult => lastResult;
        public bool HasResult => hasResult;
        /// <summary>Rear brake (0..maxBrake) the assist asked the controller for on the last step; 0 with the front down or the assist off.</summary>
        public float LastAssistBrake => lastAssist.RearBrake;
        /// <summary>Throttle multiplier the assist asked for on the last step (1 = untouched).</summary>
        public float LastAssistThrottleScale => lastAssist.ThrottleScale;
        public float LastLiftBiasNm => lastLiftBias;
        public bool LoopOutRaised => loopOutRaised;
        /// <summary>Forward CoM nudge currently applied after a hard landing (m).</summary>
        public float LandingNudgeM => landingNudgeNow;

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            controller = GetComponent<MotorcycleController>();
            if (controller == null) controller = GetComponentInParent<MotorcycleController>();
            BuildModels();
            GameServices.Register<WheelieSystem>(this);
        }

        void Start()
        {
            if (!syncAssistWithSettings) return;
            var save = GameServices.Save;
            if (save != null && save.Data != null && save.Data.settings != null) assistEnabled = save.Data.settings.wheelieAssist;
        }

        void OnEnable()
        {
            RunEvents.Crashed += OnCrashed;
            RunEvents.RunStarted += OnRunStarted;
        }

        void OnDisable()
        {
            RunEvents.Crashed -= OnCrashed;
            RunEvents.RunStarted -= OnRunStarted;
        }

        void OnDestroy()
        {
            if (ReferenceEquals(GameServices.Get<WheelieSystem>(), this)) GameServices.Unregister<WheelieSystem>();
        }

        /// <summary>Binds a controller explicitly (otherwise the one on this GameObject or GameServices.Player is used).</summary>
        public void Bind(MotorcycleController target)
        {
            controller = target;
            BuildModels();
            ResetState();
        }

        void BuildModels()
        {
            boundSpec = controller != null ? controller.Spec : null;
            var spec = boundSpec ?? new BikeSpec();
            balanceModel = new BalancePointModel(spec, balance.ToSettings());
            loopOutDetector = new LoopOutDetector(balanceModel, balance.ToLoopOutSettings());
            tracker = new WheelieTracker(tracking.ToSettings());
            scorer = new WheelieScorer(scoring.assistPayoutScale);
            assistModel = new WheelieAssistModel(assist.ToSettings());
        }

        void SyncTuning()
        {
            balanceModel.Config = balance.ToSettings();
            if (controller != null && controller.WeightTransfer != null) balanceModel.Posture = controller.WeightTransfer.Config;
            loopOutDetector.Config = balance.ToLoopOutSettings();
            tracker.Config = tracking.ToSettings();
            scorer.AssistPayoutScale = scoring.assistPayoutScale;
            assistModel.Config = assist.ToSettings();
        }

        /// <summary>Clears the per-wheelie state (after a ResetTo or a respawn). The last result is kept.</summary>
        public void ResetState()
        {
            tracker.Reset();
            loopOutDetector.Reset();
            loopOutRaised = false;
            externalCrash = false;
            externalLoopOutPending = false;
            startRaised = false;
            runOver = false;
            groundDistance = 0f;
            frontRimSpeedAirMs = 0f;
            lastTankSlapperS = 0f;
            landingNudgeAmplitude = landingNudgeTimer = landingNudgeNow = 0f;
            assistUsedThisWheelie = false;
            riderWeightApplied = 0f;
            lastLiftBias = 0f;
            lastAssist = new WheelieAssistModel.Output { RearBrake = 0f, ThrottleScale = 1f };
        }

        /// <summary>Clears everything including the last result (new run).</summary>
        public void ResetRun()
        {
            ResetState();
            hasResult = false;
            lastResult = default;
        }

        /// <summary>
        /// The run is about to end: a wheelie still in progress ends with it, so its distance, duration and count are in the
        /// summary and the personal bests. Landed already = paid; still in the air = recorded without money, as in a crash.
        /// </summary>
        public void EndForRun()
        {
            runOver = true;
            if (tracker != null && tracker.EndNow()) FinishWheelie();
        }

        /// <summary>Prices the tracker's finished wheelie and announces it.</summary>
        void FinishWheelie()
        {
            // A loop-out before the lift had counted ends as a wheelie too: listeners always get the pair.
            if (!startRaised) RunEvents.RaiseWheelieStarted();
            startRaised = false;
            var r = tracker.LastResult;
            r.Reward = scorer.Reward(in r, assistUsedThisWheelie);
            lastResult = r;
            hasResult = true;
            assistUsedThisWheelie = false;
            RunEvents.RaiseWheelieEnded(r);
        }

        public void SetAssist(bool enabled)
        {
            if (assistEnabled == enabled) return;
            assistEnabled = enabled;
            if (syncAssistWithSettings)
            {
                var save = GameServices.Save;
                if (save != null && save.Data != null && save.Data.settings != null) save.Data.settings.wheelieAssist = enabled;
            }
            if (notifyAssistToggle) RunEvents.RaiseNotification(enabled ? AssistOnText : AssistOffText);
        }

        public void ToggleAssist() => SetAssist(!assistEnabled);

        /// <summary>Money the wheelie in progress would pay if it landed cleanly right now (HUD).</summary>
        public long LiveRewardEstimate()
        {
            if (tracker == null || !tracker.IsActive) return 0;
            var p = tracker.Current;
            var r = new WheelieResult
            {
                DistanceM = p.DistanceM,
                DurationS = p.DurationS,
                MaxAngleDeg = p.MaxAngleDeg,
                AverageAngleDeg = p.AverageAngleDeg,
                AverageSpeedMs = p.AverageSpeedMs,
                AverageBalanceErrorDeg = p.AverageBalanceErrorDeg,
                BalancePointDeg = balanceDeg,
                LandingQuality = 1f,
            };
            return scorer.Reward(r, assistUsedThisWheelie);
        }

        // ------------------------------------------------------------------ events

        void OnCrashed(CrashInfo info)
        {
            if (raisingCrash) return;                 // our own loop-out
            externalCrash = true;
            if (info.Cause == CrashCause.LoopOut && !loopOutRaised)
            {
                // Another system called the loop-out first: the wheelie in progress ends as one (forfeited, counted as a loop-out).
                loopOutRaised = true;
                externalLoopOutPending = true;
            }
        }

        void OnRunStarted() => ResetRun();

        // ------------------------------------------------------------------ physics step

        void FixedUpdate()
        {
            if (controller == null)
            {
                controller = GameServices.Player as MotorcycleController;
                if (controller == null) return;
                BuildModels();
            }
            if (controller.Body == null) return;
            if (!ReferenceEquals(controller.Spec, boundSpec)) BuildModels();   // re-specced (upgrade)
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f) return;
            SyncTuning();

            MotorcycleTelemetry t = controller.Telemetry;
            RiderInput input = controller.LastInput;

            // ---- reset detection: ResetTo zeroes the odometer and clears the crashed flag ----
            if (t.DistanceM + 0.5f < lastDistance || (wasCrashed && !controller.IsCrashed)) ResetState();
            lastDistance = t.DistanceM;
            wasCrashed = controller.IsCrashed;
            bool crashed = controller.IsCrashed || externalCrash;

            // ---- ground speed and distance ----
            // A wheelie is paid on distance over the ground, so both come straight from the horizontal velocity of the
            // centre of mass. A speed measured along the pitched-up bike reads v·cos(pitch): 15–33 % short between 32° and
            // the balance point, exactly where a wheelie is worth most.
            Vector3 velocity = controller.Velocity;
            groundSpeed = Mathf.Sqrt(velocity.x * velocity.x + velocity.z * velocity.z);
            groundDistance += groundSpeed * dt;

            // ---- assist toggle ----
            if (input.WheelieAssistToggle) ToggleAssist();

            // ---- rider weight: the rider needs riderShiftTimeS to cross the whole range ----
            float targetWeight = crashed && neutralWhenCrashed ? 0f : input.RiderWeight;
            float weightRate = 2f / balanceModel.RiderShiftTimeS(riderShiftTimeS) * dt;
            riderWeightApplied = Mathf.MoveTowards(riderWeightApplied, targetWeight, weightRate);

            // ---- landing nudge decay ----
            if (landingNudgeTimer > 0f)
            {
                landingNudgeTimer -= dt;
                landingNudgeNow = landingNudgeAmplitude * Mathf.Clamp01(landingNudgeTimer / Mathf.Max(0.01f, landingNudgeDurationS));
            }
            else landingNudgeNow = 0f;

            balanceModel.RiderOffset(riderWeightApplied, out float offY, out float offZ);
            controller.ApplyRiderOffset(new Vector3(0f, offY, offZ + landingNudgeNow));

            // ---- balance point ----
            balanceDeg = balanceModel.BalanceAngleDeg(riderWeightApplied);
            marginDeg = balanceDeg - t.PitchDeg;
            loopOutDeg = loopOutDetector.LoopOutAngleDeg(riderWeightApplied);

            // ---- loop-out (timed design rule, hard angle, or unrecoverable by the moment balance) ----
            bool loopOutNow = false;
            if (!crashed && !loopOutRaised)
            {
                // A pitched-up jump with the option on: nothing is decided in the air, and nothing is remembered for the
                // touchdown either (the detector latches, so it must not be stepped).
                if (requireRearGroundedForLoopOut && !t.RearGrounded) loopOutDetector.Reset();
                else if (loopOutDetector.Step(t.PitchDeg, t.PitchRateDegS, riderWeightApplied, dt))
                {
                    loopOutNow = true;
                    loopOutRaised = true;
                    RaiseLoopOut(in t);
                    crashed = true;
                }
            }
            if (externalLoopOutPending)
            {
                externalLoopOutPending = false;
                loopOutNow = true;
            }

            // ---- tracking ----
            // The crash system steps after this one, so what it holds here is its state after the previous step.
            var judge = waitForLandingJudge ? LandingJudge() : null;
            var ti = new WheelieTracker.Input
            {
                FrontGrounded = t.FrontGrounded,
                RearAirborne = !t.RearGrounded,
                PitchDeg = t.PitchDeg,
                PitchRateDegS = t.PitchRateDegS,
                SpeedMs = groundSpeed,
                DistanceM = groundDistance,
                BalanceAngleDeg = balanceDeg,
                LoopOut = loopOutNow,
                Crashed = (crashed || runOver) && !loopOutNow,
                LandingJudgePending = judge != null && judge.Watching,
                JudgedLanding = judge != null ? judge.LastQuality : LandingQuality.None,
            };
            var ev = tracker.Step(in ti, dt);
            switch (ev)
            {
                case WheelieTracker.Event.Started:
                    assistUsedThisWheelie = assistEnabled;
                    startRaised = true;
                    RunEvents.RaiseWheelieStarted();
                    break;
                case WheelieTracker.Event.Ended:
                    FinishWheelie();
                    break;
            }
            if (tracker.IsActive && assistEnabled) assistUsedThisWheelie = true;

            // ---- landing: a hard touchdown throws the rider forward for a moment ----
            if (tracker.TouchedDownThisStep)
            {
                float noseDownRate = -tracker.TouchdownPitchRateDegS;
                if (noseDownRate > landingNudgeRateDegS)
                {
                    float span = Mathf.Max(1f, landingNudgeFullRateDegS - landingNudgeRateDegS);
                    landingNudgeAmplitude = landingNudgeM * Mathf.Clamp01((noseDownRate - landingNudgeRateDegS) / span);
                    landingNudgeTimer = landingNudgeDurationS;
                }
                // ...and a front wheel that stopped turning in the air shakes the bars while the tyre catches up (design §7.4).
                lastTankSlapperS = 0f;
                if (tankSlapper.enabled && !crashed)
                {
                    float jitterS = TankSlapperRule.JitterS(frontRimSpeedAirMs, groundSpeed, tankSlapper.ToSettings());
                    if (jitterS > controller.LandingJitterLeftS)     // never cut a longer shake short (the crash system's Slam)
                    {
                        controller.ApplyLanding(jitterS, 0f);
                        lastTankSlapperS = jitterS;
                    }
                }
            }
            // The front wheel's own speed is taken while it is in the air: on the touchdown step the road has already begun to spin it up.
            if (!t.FrontGrounded && controller.FrontWheel != null)
                frontRimSpeedAirMs = Mathf.Abs(controller.FrontWheel.rpm) * Units.RpmToRadS * Mathf.Max(0.05f, balanceModel.Spec.wheelRadiusM);

            // ---- assist: input shaping for the controller's next step (only with the front up and the rear down) ----
            lastAssist = new WheelieAssistModel.Output { RearBrake = 0f, ThrottleScale = 1f };
            if (assistEnabled && !crashed && !t.FrontGrounded && t.RearGrounded)
            {
                lastAssist = assistModel.Shape(t.PitchDeg, t.PitchRateDegS, balanceDeg, input.Throttle, true);
                if (lastAssist.Active) controller.ApplyAssistInput(lastAssist.RearBrake, lastAssist.ThrottleScale);
            }

            // ---- lift bias from spec.wheelieEase (debug aid, off by default) ----
            lastLiftBias = 0f;
            if (applyLiftBias && !crashed && t.RearGrounded)
            {
                lastLiftBias = balanceModel.LiftBiasMomentNm(t.ThrottleApplied, t.PitchDeg);
                if (Mathf.Abs(lastLiftBias) > 1e-3f) controller.AddPitchTorque(lastLiftBias);
            }

            // ---- publish for the HUD / telemetry consumers ----
            // WheelieActive is the counted wheelie (money: the near-miss wheelie bonus, crash records). A front wheel that is
            // merely unloaded is Telemetry.FrontGrounded == false, which is what the HUD gauge fades in on.
            controller.SetWheelieInfo(balanceDeg, marginDeg, tracker.IsActive);
        }

        /// <summary>The landing model of the crash system that watches this bike; null when there is none running.</summary>
        LandingModel LandingJudge()
        {
            var crashSystem = GameServices.Get<CrashSystem>();
            return crashSystem != null && crashSystem.isActiveAndEnabled && ReferenceEquals(crashSystem.Controller, controller) ? crashSystem.Detector.Landing : null;
        }

        void RaiseLoopOut(in MotorcycleTelemetry t)
        {
            if (setControllerCrashedOnLoopOut) controller.SetCrashed(true);
            if (!raiseCrashOnLoopOut) return;
            var info = new CrashInfo
            {
                Cause = CrashCause.LoopOut,
                SpeedMs = groundSpeed,
                ImpulseNs = 0f,
                ImpactAngleDeg = 0f,
                LeanDeg = t.LeanDeg,
                PitchDeg = t.PitchDeg,
                WasWheelie = true,
                // The equipped gear takes its share off here, before anyone hears the number (the crash system keeps an announced severity as it is).
                Severity = CrashSeverity.ApplyProtection(0.5f + groundSpeed / 40f, CrashSystem.GearProtection01()),
                ObjectTag = LoopOutTag,
            };
            raisingCrash = true;
            RunEvents.RaiseCrashed(info);
            raisingCrash = false;
        }
    }
}

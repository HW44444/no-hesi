using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Sits beside the MotorcycleController (added by the bootstrap; finds the controller itself). Every physics
    /// step, after the controller has integrated and published its telemetry, it:
    ///   1. smooths the rider-weight input and moves the centre of mass through ApplyRiderOffset
    ///      (range scaled by spec.wheelieEase, briefly nudged forward after a hard landing);
    ///   2. computes the balance point and margin from the BalancePointModel and publishes them with SetWheelieInfo;
    ///   3. detects loop-outs and raises RunEvents.Crashed(LoopOut) once;
    ///   4. feeds the WheelieTracker and raises RunEvents.WheelieStarted / WheelieEnded with the WheelieScorer's money;
    ///   5. applies the optional assist torque and the ease-driven lift bias through AddPitchTorque.
    /// The rear brake is applied by the controller itself; nothing here duplicates it.
    /// </summary>
    [DefaultExecutionOrder(50)]
    [DisallowMultipleComponent]
    public sealed class WheelieSystem : MonoBehaviour
    {
        const string AssistOnText = "Wheelie assist ON";
        const string AssistOffText = "Wheelie assist OFF";
        const string LoopOutTag = "LoopOut";

        [Header("Rider weight")]
        [Tooltip("Seconds the rider takes to move across the full back-to-front range (weight input −1 to +1).")] public float riderShiftTimeS = 0.3f;
        [Tooltip("Return the rider to neutral once the bike has crashed.")] public bool neutralWhenCrashed = true;

        [Header("Balance point & loop-out")]
        public BalanceTuning balance = new BalanceTuning();
        [Tooltip("Raise RunEvents.Crashed with Cause = LoopOut when the loop-out condition is met (once per wheelie).")] public bool raiseCrashOnLoopOut = true;
        [Tooltip("Also call MotorcycleController.SetCrashed(true) on a loop-out so the drive stops even without a Crash system (harmless if it does the same).")] public bool setControllerCrashedOnLoopOut = true;
        [Tooltip("Only call a loop-out while the rear wheel is on the ground (ignores pitched-up jumps).")] public bool requireRearGroundedForLoopOut = false;

        [Header("Tracking")]
        public TrackerTuning tracking = new TrackerTuning();

        [Header("Scoring")]
        public ScorerTuning scoring = new ScorerTuning();

        [Header("Assist")]
        [Tooltip("Wheelie assist state at start. Overridden by the save's GameSettingsData.wheelieAssist when a save service is registered; RiderInput.WheelieAssistToggle flips it at runtime.")] public bool assistEnabled = false;
        [Tooltip("Read the assist state from the saved settings at start and write toggles back to them.")] public bool syncAssistWithSettings = true;
        [Tooltip("Raise RunEvents.Notification when the assist is toggled.")] public bool notifyAssistToggle = true;
        public AssistTuning assist = new AssistTuning();

        [Header("Lift bias (spec.wheelieEase)")]
        [Tooltip("Apply the ease-driven lift bias torque near zero pitch (bikes with wheelieEase above 1 lift more readily, below 1 less).")] public bool applyLiftBias = true;

        [Header("Landing")]
        [Tooltip("Nose-down pitch rate at touchdown (deg/s) above which the rider is nudged forward over the bars.")] public float landingNudgeRateDegS = 60f;
        [Tooltip("Nose-down pitch rate (deg/s) at which the nudge reaches its full size.")] public float landingNudgeFullRateDegS = 140f;
        [Tooltip("Forward CoM nudge at a full-rate landing (m); the suspension does the rest.")] public float landingNudgeM = 0.08f;
        [Tooltip("Seconds the landing nudge takes to fade out.")] public float landingNudgeDurationS = 0.3f;

        // ---- wiring ----
        MotorcycleController controller;
        BikeSpec boundSpec;
        BalancePointModel balanceModel;
        WheelieTracker tracker;
        WheelieScorer scorer;
        WheelieAssistModel assistModel;
        readonly WheelieStats stats = new WheelieStats();

        // ---- state ----
        float riderWeightApplied;
        float landingNudgeAmplitude, landingNudgeTimer, landingNudgeNow;
        bool loopOutRaised;
        bool raisingCrash;
        bool externalCrash;
        bool wasCrashed;
        bool assistUsedThisWheelie;
        float lastDistance;
        float balanceDeg, marginDeg, loopOutDeg;
        float lastAssistTorque, lastLiftBias;
        WheelieResult lastResult;
        bool hasResult;

        // ---- public surface ----
        public MotorcycleController Controller => controller;
        public BalancePointModel Balance => balanceModel;
        public WheelieTracker Tracker => tracker;
        public WheelieScorer Scorer => scorer;
        public WheelieAssistModel Assist => assistModel;
        /// <summary>Run statistics (count, longest, total distance, loop-outs, money) for the RunDirector.</summary>
        public WheelieStats Stats => stats;
        public bool AssistEnabled => assistEnabled;
        /// <summary>Rider weight (−1..1) after smoothing, as applied to the centre of mass.</summary>
        public float RiderWeightApplied => riderWeightApplied;
        public float BalanceAngleDeg => balanceDeg;
        public float MarginDeg => marginDeg;
        public float LoopOutAngleDeg => loopOutDeg;
        /// <summary>True once the current lift has counted as a wheelie.</summary>
        public bool WheelieActive => tracker != null && tracker.IsActive;
        /// <summary>True while the front wheel is off the ground (counted or not).</summary>
        public bool FrontUp => tracker != null && tracker.FrontUp;
        public WheelieTracker.Progress Progress => tracker != null ? tracker.Current : default;
        public WheelieResult LastResult => lastResult;
        public bool HasResult => hasResult;
        public float LastAssistTorqueNm => lastAssistTorque;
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
            tracker = new WheelieTracker(tracking.ToSettings());
            scorer = new WheelieScorer(scoring.ToSettings());
            assistModel = new WheelieAssistModel(assist.ToSettings());
        }

        void SyncTuning()
        {
            balanceModel.Config = balance.ToSettings();
            tracker.Config = tracking.ToSettings();
            scorer.Config = scoring.ToSettings();
            assistModel.Config = assist.ToSettings();
        }

        /// <summary>Clears the per-wheelie state (after a ResetTo or a respawn). Run statistics are kept.</summary>
        public void ResetState()
        {
            tracker.Reset();
            loopOutRaised = false;
            externalCrash = false;
            landingNudgeAmplitude = landingNudgeTimer = landingNudgeNow = 0f;
            assistUsedThisWheelie = false;
            riderWeightApplied = 0f;
            lastAssistTorque = lastLiftBias = 0f;
        }

        /// <summary>Clears everything including the run statistics (new run).</summary>
        public void ResetRun()
        {
            ResetState();
            stats.Reset();
            hasResult = false;
            lastResult = default;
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
            if (info.Cause == CrashCause.LoopOut) loopOutRaised = true;   // another system called it first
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
            var spec = controller.Spec;

            // ---- reset detection: ResetTo zeroes the odometer and clears the crashed flag ----
            if (t.DistanceM + 0.5f < lastDistance || (wasCrashed && !controller.IsCrashed)) ResetState();
            lastDistance = t.DistanceM;
            wasCrashed = controller.IsCrashed;
            bool crashed = controller.IsCrashed || externalCrash;

            // ---- assist toggle ----
            if (input.WheelieAssistToggle) ToggleAssist();

            // ---- rider weight: the rider needs riderShiftTimeS to cross the whole range ----
            float targetWeight = crashed && neutralWhenCrashed ? 0f : input.RiderWeight;
            float weightRate = 2f / Mathf.Max(0.02f, riderShiftTimeS) * dt;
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
            loopOutDeg = balanceModel.LoopOutAngleDeg(riderWeightApplied);

            // ---- loop-out ----
            bool loopOutNow = false;
            if (!crashed && !loopOutRaised
                && balanceModel.IsLoopOut(t.PitchDeg, t.PitchRateDegS, riderWeightApplied)
                && (!requireRearGroundedForLoopOut || t.RearGrounded))
            {
                loopOutNow = true;
                loopOutRaised = true;
                if (!tracker.IsActive) stats.RecordUncountedLoopOut();
                RaiseLoopOut(in t);
                crashed = true;
            }

            // ---- tracking ----
            var ti = new WheelieTracker.Input
            {
                FrontGrounded = t.FrontGrounded,
                PitchDeg = t.PitchDeg,
                PitchRateDegS = t.PitchRateDegS,
                SpeedMs = t.SpeedMs,
                DistanceM = t.DistanceM,
                BalanceAngleDeg = balanceDeg,
                LoopOut = loopOutNow,
                Crashed = crashed && !loopOutNow,
            };
            var ev = tracker.Step(in ti, dt);
            switch (ev)
            {
                case WheelieTracker.Event.Started:
                    assistUsedThisWheelie = assistEnabled;
                    RunEvents.RaiseWheelieStarted();
                    break;
                case WheelieTracker.Event.Ended:
                    {
                        var r = tracker.LastResult;
                        r.Reward = scorer.Reward(in r, assistUsedThisWheelie);
                        stats.Record(in r);
                        lastResult = r;
                        hasResult = true;
                        RunEvents.RaiseWheelieEnded(r);
                        assistUsedThisWheelie = false;
                        break;
                    }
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
            }

            // ---- assist torque (only with the front up and the rear down) ----
            lastAssistTorque = 0f;
            if (assistEnabled && !crashed && !t.FrontGrounded && t.RearGrounded)
            {
                lastAssistTorque = assistModel.TorqueNm(t.PitchDeg, t.PitchRateDegS, balanceDeg, input.Throttle, true, balanceModel.MghNm, spec.wheelieControlAuthority);
                if (Mathf.Abs(lastAssistTorque) > 1e-3f) controller.AddPitchTorque(lastAssistTorque);
            }

            // ---- lift bias from spec.wheelieEase ----
            lastLiftBias = 0f;
            if (applyLiftBias && !crashed && t.RearGrounded)
            {
                lastLiftBias = balanceModel.LiftBiasMomentNm(t.ThrottleApplied, t.PitchDeg);
                if (Mathf.Abs(lastLiftBias) > 1e-3f) controller.AddPitchTorque(lastLiftBias);
            }

            // ---- publish for the HUD / telemetry consumers ----
            controller.SetWheelieInfo(balanceDeg, marginDeg, tracker.IsActive || tracker.FrontUp);
        }

        void RaiseLoopOut(in MotorcycleTelemetry t)
        {
            if (setControllerCrashedOnLoopOut) controller.SetCrashed(true);
            if (!raiseCrashOnLoopOut) return;
            var info = new CrashInfo
            {
                Cause = CrashCause.LoopOut,
                SpeedMs = t.SpeedMs,
                ImpulseNs = 0f,
                ImpactAngleDeg = 0f,
                LeanDeg = t.LeanDeg,
                PitchDeg = t.PitchDeg,
                WasWheelie = true,
                Severity = Mathf.Clamp01(0.5f + Mathf.Abs(t.SpeedMs) / 40f),
                ObjectTag = LoopOutTag,
            };
            raisingCrash = true;
            RunEvents.RaiseCrashed(info);
            raisingCrash = false;
        }
    }
}

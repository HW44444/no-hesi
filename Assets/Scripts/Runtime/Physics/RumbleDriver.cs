using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Gamepad rumble (design §3.2): feeds the Core RumbleModel with the bike's telemetry (engine load, tyre slip,
    /// suspension bumps, gear changes), near-miss events and the police threat, behind an intensity slider, and
    /// publishes the two motor values. The legacy Input Manager this project is built against has no vibration API
    /// and the Input System package is not available to the compile check, so the driver stops at the published
    /// values: an input backend that can vibrate resolves the driver (GameServices.Get&lt;RumbleDriver&gt;()), reads
    /// LowMotor / HighMotor every frame and sets the pad's motors; without one the values are still visible for
    /// debugging and tests.
    /// </summary>
    [DefaultExecutionOrder(90)]
    [DisallowMultipleComponent]
    public sealed class RumbleDriver : MonoBehaviour
    {
        [Header("Intensity")]
        [Tooltip("Player's rumble intensity slider (0 = off).")] [Range(0f, 1f)] public float intensity = 0.7f;
        [Tooltip("Stop rumbling once the rider has crashed.")] public bool silentWhenCrashed = true;

        [Header("Model")]
        public RumbleTuning tuning = new RumbleTuning();

        readonly RumbleModel model = new RumbleModel();
        MotorcycleController controller;
        bool nearMissPending;
        int lastGear = NoGear;
        const int NoGear = int.MinValue;
        float threat;
        RumbleModel.Output output;

        /// <summary>Low-frequency (left) motor 0..1 for the current frame.</summary>
        public float LowMotor => output.Low;
        /// <summary>High-frequency (right) motor 0..1 for the current frame.</summary>
        public float HighMotor => output.High;
        public RumbleModel Model => model;

        void Awake()
        {
            controller = GetComponent<MotorcycleController>();
            if (controller == null) controller = GetComponentInParent<MotorcycleController>();
            GameServices.Register<RumbleDriver>(this);
        }

        void OnEnable()
        {
            RunEvents.NearMiss += OnNearMiss;
            RunEvents.PoliceThreatChanged += OnThreat;
            RunEvents.RunStarted += OnRunStarted;
        }

        void OnDisable()
        {
            RunEvents.NearMiss -= OnNearMiss;
            RunEvents.PoliceThreatChanged -= OnThreat;
            RunEvents.RunStarted -= OnRunStarted;
            output = default;
        }

        void OnDestroy()
        {
            if (ReferenceEquals(GameServices.Get<RumbleDriver>(), this)) GameServices.Unregister<RumbleDriver>();
        }

        void OnNearMiss(NearMissInfo info) => nearMissPending = true;
        void OnThreat(float t) => threat = Mathf.Clamp01(t);
        void OnRunStarted() { model.Reset(); nearMissPending = false; threat = 0f; lastGear = NoGear; }

        void Update()
        {
            if (controller == null)
            {
                controller = GameServices.Player as MotorcycleController;
                if (controller == null) return;
            }
            var t = controller.Telemetry;
            var spec = controller.Spec;
            float redline = spec != null ? Mathf.Max(1f, spec.redlineRpm) : 14000f;
            var run = GameServices.Run;
            if (run != null) threat = Mathf.Clamp01(run.PoliceThreat);
            model.Config = tuning.ToSettings();
            bool gearChanged = lastGear != NoGear && t.Gear != lastGear;
            lastGear = t.Gear;
            output = model.Step(new RumbleModel.Input
            {
                RpmFraction = t.Rpm / redline,
                Throttle = t.ThrottleApplied,
                FrontSlip = t.FrontSlip,
                RearSlip = t.RearSlip,
                SuspensionFront01 = t.SuspensionFront01,
                SuspensionRear01 = t.SuspensionRear01,
                Threat01 = threat,
                NearMiss = nearMissPending,
                GearChanged = gearChanged,
                Crashed = silentWhenCrashed && t.IsCrashed,
            }, intensity, Time.deltaTime);
            nearMissPending = false;
        }
    }

    /// <summary>Inspector mirror of RumbleModel.Settings.</summary>
    [System.Serializable]
    public sealed class RumbleTuning
    {
        [Tooltip("Low-frequency motor at full throttle and redline.")] [Range(0f, 1f)] public float engineLowMax = RumbleModel.Settings.Default.EngineLowMax;
        [Tooltip("Rpm fraction of the redline from which the engine rumble starts.")] [Range(0f, 1f)] public float engineRpmStart = RumbleModel.Settings.Default.EngineRpmStart;
        [Tooltip("High-frequency motor at a combined tyre slip of slipFull.")] [Range(0f, 1f)] public float slipHighMax = RumbleModel.Settings.Default.SlipHighMax;
        [Tooltip("Combined slip (1 = friction peak) where the slip rumble starts.")] public float slipStart = RumbleModel.Settings.Default.SlipStart;
        [Tooltip("Combined slip where the slip rumble is at its maximum.")] public float slipFull = RumbleModel.Settings.Default.SlipFull;
        [Tooltip("Low-frequency motor per unit of suspension compression change per second (bumps).")] public float bumpGain = RumbleModel.Settings.Default.BumpGain;
        [Tooltip("Near-miss pulse amplitude.")] [Range(0f, 1f)] public float nearMissPulse = RumbleModel.Settings.Default.NearMissPulse;
        [Tooltip("Near-miss pulse duration (s).")] public float nearMissPulseS = RumbleModel.Settings.Default.NearMissPulseS;
        [Tooltip("Police-threat pulse amplitude (fires once when the threat crosses threatPulseLevel).")] [Range(0f, 1f)] public float threatPulse = RumbleModel.Settings.Default.ThreatPulse;
        [Tooltip("Police-threat pulse duration (s).")] public float threatPulseS = RumbleModel.Settings.Default.ThreatPulseS;
        [Tooltip("Threat level that triggers the pulse (design: 0.7).")] [Range(0f, 1f)] public float threatPulseLevel = RumbleModel.Settings.Default.ThreatPulseLevel;
        [Tooltip("Gear-change pulse amplitude (a short kick on both motors; 0 = none).")] [Range(0f, 1f)] public float shiftPulse = RumbleModel.Settings.Default.ShiftPulse;
        [Tooltip("Gear-change pulse duration (s).")] public float shiftPulseS = RumbleModel.Settings.Default.ShiftPulseS;
        [Tooltip("Exponential smoothing rate (1/s) of the continuous terms.")] public float smoothing = RumbleModel.Settings.Default.Smoothing;

        public RumbleModel.Settings ToSettings() => new RumbleModel.Settings
        {
            EngineLowMax = engineLowMax, EngineRpmStart = engineRpmStart,
            SlipHighMax = slipHighMax, SlipStart = slipStart, SlipFull = slipFull,
            BumpGain = bumpGain,
            NearMissPulse = nearMissPulse, NearMissPulseS = nearMissPulseS,
            ThreatPulse = threatPulse, ThreatPulseS = threatPulseS, ThreatPulseLevel = threatPulseLevel,
            ShiftPulse = shiftPulse, ShiftPulseS = shiftPulseS,
            Smoothing = smoothing,
        };
    }
}

using System;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>Inspector mirror of BalancePointModel.Settings (copied to the model every physics step).</summary>
    [Serializable]
    public sealed class BalanceTuning
    {
        [Tooltip("Multiplier on the rider's fore/aft and height range, on top of spec.wheelieEase (1 = spec values × ease).")] public float riderRangeScale = BalancePointModel.Settings.Default.RiderRangeScale;
        [Tooltip("Extra nose-up moment at full throttle per unit of (wheelieEase − 1), as a fraction of m·g·a0. Only acts near zero pitch.")] public float liftBiasFraction = BalancePointModel.Settings.Default.LiftBiasFraction;
        [Tooltip("Pitch (deg) by which the lift bias has faded to nothing, so it can never hold a wheelie.")] public float liftBiasFadeAngleDeg = BalancePointModel.Settings.Default.LiftBiasFadeAngleDeg;
        [Tooltip("Pitch inertia about the CoM for 275 kg (kg·m²), scaled by mass. Keep equal to MotorcycleBuilder.BuildSettings.pitchInertia.")] public float pitchInertiaPer275Kg = BalancePointModel.Settings.Default.PitchInertiaPer275Kg;
        [Tooltip("Pitch damping (Nm per rad/s) the model assumes; the Rigidbody's angular drag 0.05/s × inertia ≈ 3.")] public float pitchDampingNmPerRadS = BalancePointModel.Settings.Default.PitchDampingNmPerRadS;
        [Tooltip("Air density (kg/m³) for the aerodynamic pitch moment.")] public float airDensity = BalancePointModel.Settings.Default.AirDensity;
        [Tooltip("Height of the aerodynamic centre above the CoM (m). Keep equal to MotorcycleController.aeroCentreHeightOffsetM.")] public float aeroCentreAboveComM = BalancePointModel.Settings.Default.AeroCentreAboveComM;
        [Tooltip("Gameplay scale on the rear-brake moment the model describes (1 = physical). Affects the recovery estimates only.")] public float rearBrakeAuthority = BalancePointModel.Settings.Default.RearBrakeAuthority;
        [Tooltip("A wheelie counts as recoverable while pitch is below balance + this (deg).")] public float recoverableMarginDeg = BalancePointModel.Settings.Default.RecoverableMarginDeg;
        [Tooltip("...and the nose-up pitch rate is below this (deg/s).")] public float recoverableRateLimitDegS = BalancePointModel.Settings.Default.RecoverableRateLimitDegS;
        [Tooltip("Loop-out timer (design §7.5): pitch past balance + this (deg) while still rotating nose-up starts the confirmation timer.")] public float loopOutOffsetDeg = LoopOutDetector.Settings.Default.OffsetDeg;
        [Tooltip("Seconds past the offset with a nose-up rate before the loop-out is called (design: 0.2). A rider already bringing the nose down is never crashed by the angle alone.")] public float loopOutConfirmS = LoopOutDetector.Settings.Default.ConfirmS;
        [Tooltip("Absolute pitch (deg) that is always a loop-out (design: 75).")] public float loopOutHardAngleDeg = BalancePointModel.Settings.Default.LoopOutHardAngleDeg;
        [Tooltip("Also call the loop-out the moment the model's moment balance says the full rear brake can no longer reverse the nose-up rotation.")] public bool loopOutWhenBrakeCannotRecover = BalancePointModel.Settings.Default.LoopOutWhenBrakeCannotRecover;
        [Tooltip("Lower clamp on the CoM distance ahead of the rear contact patch (m).")] public float minCgFromRearM = BalancePointModel.Settings.Default.MinCgFromRearM;
        [Tooltip("Lower clamp on the CoM height (m).")] public float minCgHeightM = BalancePointModel.Settings.Default.MinCgHeightM;

        public BalancePointModel.Settings ToSettings() => new BalancePointModel.Settings
        {
            RiderRangeScale = riderRangeScale,
            LiftBiasFraction = liftBiasFraction,
            LiftBiasFadeAngleDeg = liftBiasFadeAngleDeg,
            PitchInertiaPer275Kg = pitchInertiaPer275Kg,
            PitchDampingNmPerRadS = pitchDampingNmPerRadS,
            AirDensity = airDensity,
            AeroCentreAboveComM = aeroCentreAboveComM,
            RearBrakeAuthority = rearBrakeAuthority,
            RecoverableMarginDeg = recoverableMarginDeg,
            RecoverableRateLimitDegS = recoverableRateLimitDegS,
            LoopOutHardAngleDeg = loopOutHardAngleDeg,
            LoopOutWhenBrakeCannotRecover = loopOutWhenBrakeCannotRecover,
            MinCgFromRearM = minCgFromRearM,
            MinCgHeightM = minCgHeightM,
        };

        public LoopOutDetector.Settings ToLoopOutSettings() => new LoopOutDetector.Settings
        {
            OffsetDeg = loopOutOffsetDeg,
            ConfirmS = loopOutConfirmS,
        };
    }

    /// <summary>Inspector mirror of WheelieTracker.Settings.</summary>
    [Serializable]
    public sealed class TrackerTuning
    {
        [Tooltip("The front wheel must be airborne this long (s) before a wheelie counts.")] public float startAirborneS = WheelieTracker.Settings.Default.StartAirborneS;
        [Tooltip("...and the pitch must exceed this (deg) at that moment.")] public float startPitchDeg = WheelieTracker.Settings.Default.StartPitchDeg;
        [Tooltip("The front must be back on the ground this long (s) before the wheelie ends; shorter touches are hops.")] public float endGroundedS = WheelieTracker.Settings.Default.EndGroundedS;
        [Tooltip("Balance error is only averaged while pitch exceeds this (deg).")] public float balanceErrorMinPitchDeg = WheelieTracker.Settings.Default.BalanceErrorMinPitchDeg;
        [Tooltip("Nose-down rate at touchdown (deg/s) at which the landing quality reaches zero.")] public float landingRateScaleDegS = WheelieTracker.Settings.Default.LandingRateScaleDegS;
        [Tooltip("Speed lost at touchdown (m/s) at which the speed term of the landing quality bottoms out.")] public float landingSpeedDeltaScaleMs = WheelieTracker.Settings.Default.LandingSpeedDeltaScaleMs;
        [Tooltip("How much of the landing quality the speed loss can remove (0..1).")] [Range(0f, 1f)] public float landingSpeedDeltaWeight = WheelieTracker.Settings.Default.LandingSpeedDeltaWeight;

        public WheelieTracker.Settings ToSettings() => new WheelieTracker.Settings
        {
            StartAirborneS = startAirborneS,
            StartPitchDeg = startPitchDeg,
            EndGroundedS = endGroundedS,
            BalanceErrorMinPitchDeg = balanceErrorMinPitchDeg,
            LandingRateScaleDegS = landingRateScaleDegS,
            LandingSpeedDeltaScaleMs = landingSpeedDeltaScaleMs,
            LandingSpeedDeltaWeight = landingSpeedDeltaWeight,
        };
    }

    /// <summary>Inspector mirror of WheelieScorer.Settings (design §7.9; defaults equal the Progression economy).</summary>
    [Serializable]
    public sealed class ScorerTuning
    {
        [Tooltip("Money per metre of wheelie before the factors.")] public float moneyPerMeter = WheelieScorer.Settings.Default.MoneyPerMeter;
        [Tooltip("Angle factor at the balance point (1 at angleStartDeg).")] public float angleFactorMax = WheelieScorer.Settings.Default.AngleFactorMax;
        [Tooltip("Average angle (deg) from which the angle factor starts rising.")] public float angleStartDeg = WheelieScorer.Settings.Default.AngleStartDeg;
        [Tooltip("Speed factor at speedStartKmh + speedRangeKmh.")] public float speedFactorMax = WheelieScorer.Settings.Default.SpeedFactorMax;
        [Tooltip("Average speed (km/h) from which the speed factor starts rising.")] public float speedStartKmh = WheelieScorer.Settings.Default.SpeedStartKmh;
        [Tooltip("Speed range (km/h) over which the speed factor rises to its max.")] public float speedRangeKmh = WheelieScorer.Settings.Default.SpeedRangeKmh;
        [Tooltip("Seconds per duration block.")] public float durationBlockS = WheelieScorer.Settings.Default.DurationBlockS;
        [Tooltip("Money per full duration block.")] public long durationBonusPerBlock = WheelieScorer.Settings.Default.DurationBonusPerBlock;
        [Tooltip("Cap on the duration bonus.")] public long durationBonusMax = WheelieScorer.Settings.Default.DurationBonusMax;
        [Tooltip("Landing quality at or below which the landing is a slam.")] [Range(0f, 1f)] public float slamLandingQuality = WheelieScorer.Settings.Default.SlamLandingQuality;
        [Tooltip("Payout multiplier for a slam landing.")] [Range(0f, 1f)] public float slamPayoutScale = WheelieScorer.Settings.Default.SlamPayoutScale;
        [Tooltip("Payout multiplier while the wheelie assist is on (design: 0.6).")] [Range(0f, 1f)] public float assistPayoutScale = WheelieScorer.Settings.Default.AssistPayoutScale;
        [Tooltip("Balance point assumed when a result carries none.")] public float defaultBalancePointDeg = WheelieScorer.Settings.Default.DefaultBalancePointDeg;
        [Tooltip("Average angle assumed as a fraction of the max angle when a result carries no average.")] public float averageFromMaxFraction = WheelieScorer.Settings.Default.AverageFromMaxFraction;

        public WheelieScorer.Settings ToSettings() => new WheelieScorer.Settings
        {
            MoneyPerMeter = moneyPerMeter,
            AngleFactorMax = angleFactorMax,
            AngleStartDeg = angleStartDeg,
            SpeedFactorMax = speedFactorMax,
            SpeedStartKmh = speedStartKmh,
            SpeedRangeKmh = speedRangeKmh,
            DurationBlockS = durationBlockS,
            DurationBonusPerBlock = durationBonusPerBlock,
            DurationBonusMax = durationBonusMax,
            SlamLandingQuality = slamLandingQuality,
            SlamPayoutScale = slamPayoutScale,
            AssistPayoutScale = assistPayoutScale,
            DefaultBalancePointDeg = defaultBalancePointDeg,
            AverageFromMaxFraction = averageFromMaxFraction,
        };
    }

    /// <summary>Inspector mirror of WheelieAssistModel.Settings (design §7.8: rear brake + throttle cut, no hidden torque).</summary>
    [Serializable]
    public sealed class AssistTuning
    {
        [Tooltip("The assist starts applying rear brake at this fraction of the balance angle (design: 0.9).")] [Range(0f, 1f)] public float startFraction = WheelieAssistModel.Settings.Default.StartFraction;
        [Tooltip("Largest rear brake the assist applies, reached at the balance point (design: 0.6). The player's own rear brake still adds on top through max().")] [Range(0f, 1f)] public float maxBrake = WheelieAssistModel.Settings.Default.MaxBrake;
        [Tooltip("The throttle is multiplied by (1 − this × brake); 1 = cut by the same fraction as the brake (design).")] [Range(0f, 1f)] public float throttleCutFraction = WheelieAssistModel.Settings.Default.ThrottleCutFraction;

        public WheelieAssistModel.Settings ToSettings() => new WheelieAssistModel.Settings
        {
            StartFraction = startFraction,
            MaxBrake = maxBrake,
            ThrottleCutFraction = throttleCutFraction,
        };
    }
}

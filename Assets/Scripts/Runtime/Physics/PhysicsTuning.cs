using System;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>Inspector mirror of EngineModel.Settings (every field tooltipped). Converted to the Core struct each step.</summary>
    [Serializable]
    public sealed class EngineTuning
    {
        [Tooltip("Automatic upshift when the wheel-derived rpm reaches this fraction of the redline. Never inside the soft limiter band: with a wider band it shifts where the cut begins.")] public float upshiftRpmFraction = EngineModel.Settings.Default.UpshiftRpmFraction;
        [Tooltip("Automatic downshift when the wheel-derived rpm falls below this fraction of the redline.")] public float downshiftRpmFraction = EngineModel.Settings.Default.DownshiftRpmFraction;
        [Tooltip("An automatic downshift is only taken if the rpm afterwards stays below this fraction of the redline.")] public float downshiftMaxRpmFraction = EngineModel.Settings.Default.DownshiftMaxRpmFraction;
        [Tooltip("Minimum seconds between automatic shifts (anti-hunting).")] public float minShiftIntervalS = EngineModel.Settings.Default.MinShiftIntervalS;
        [Tooltip("Seconds the rpm must stay above the upshift threshold before the automatic box shifts up, so one sample of wheelspin does not change gear.")] public float upshiftDwellS = EngineModel.Settings.Default.UpshiftDwellS;
        [Tooltip("Clutch torque capacity as a multiple of peak engine torque.")] public float clutchCapacityFactor = EngineModel.Settings.Default.ClutchCapacityFactor;
        [Tooltip("Rpm (multiple of idle) where the clutch starts to bite during a launch. Lower = more aggressive launches.")] public float clutchBiteIdleMultiple = EngineModel.Settings.Default.ClutchBiteIdleMultiple;
        [Tooltip("Rpm (multiple of idle) where the clutch reaches full capacity.")] public float clutchFullIdleMultiple = EngineModel.Settings.Default.ClutchFullIdleMultiple;
        [Tooltip("Rpm difference below which a slipping clutch locks to the wheel.")] public float lockToleranceRpm = EngineModel.Settings.Default.LockToleranceRpm;
        [Tooltip("The clutch slips (never stalls) when the wheel-derived rpm is below idle times this.")] public float stallIdleMultiple = EngineModel.Settings.Default.StallIdleMultiple;
        [Tooltip("Width of the soft rev-limiter band below the redline (rpm).")] public float limiterSoftBandRpm = EngineModel.Settings.Default.LimiterSoftBandRpm;
        [Tooltip("Torque the idle governor can add to hold idle (Nm).")] public float idleGovernorNm = EngineModel.Settings.Default.IdleGovernorNm;
        [Tooltip("Rpm band below idle over which the governor ramps to full torque.")] public float idleGovernorBandRpm = EngineModel.Settings.Default.IdleGovernorBandRpm;
        [Tooltip("A manual downshift that would push the engine past this fraction of the redline is refused.")] public float manualDownshiftMaxRpmFraction = EngineModel.Settings.Default.ManualDownshiftMaxRpmFraction;
        [Tooltip("Speed (m/s) below which neutral can be selected with the manual gearbox.")] public float neutralMaxSpeedMs = EngineModel.Settings.Default.NeutralMaxSpeedMs;

        public EngineModel.Settings ToSettings() => new EngineModel.Settings
        {
            UpshiftRpmFraction = upshiftRpmFraction,
            DownshiftRpmFraction = downshiftRpmFraction,
            DownshiftMaxRpmFraction = downshiftMaxRpmFraction,
            MinShiftIntervalS = minShiftIntervalS,
            UpshiftDwellS = upshiftDwellS,
            ClutchCapacityFactor = clutchCapacityFactor,
            ClutchBiteIdleMultiple = clutchBiteIdleMultiple,
            ClutchFullIdleMultiple = clutchFullIdleMultiple,
            LockToleranceRpm = lockToleranceRpm,
            StallIdleMultiple = stallIdleMultiple,
            LimiterSoftBandRpm = limiterSoftBandRpm,
            IdleGovernorNm = idleGovernorNm,
            IdleGovernorBandRpm = idleGovernorBandRpm,
            ManualDownshiftMaxRpmFraction = manualDownshiftMaxRpmFraction,
            NeutralMaxSpeedMs = neutralMaxSpeedMs,
        };
    }

    /// <summary>Inspector mirror of LeanModel.Settings. All torque gains are multiples of m·g·h.</summary>
    [Serializable]
    public sealed class LeanTuning
    {
        [Header("Target lean")]
        [Tooltip("Fraction of max lean reached with full steer at standstill (design: 0.25).")] public float fullSteerLeanFractionAtZero = LeanModel.Settings.Default.FullSteerLeanFractionAtZero;
        [Tooltip("Fraction of max lean reached with full steer at 'midSpeedMs' (design: 0.6 at 40 km/h).")] public float fullSteerLeanFractionAtMid = LeanModel.Settings.Default.FullSteerLeanFractionAtMid;
        [Tooltip("Speed (m/s) of the mid point of the full-steer lean curve.")] public float midSpeedMs = LeanModel.Settings.Default.MidSpeedMs;
        [Tooltip("Speed (m/s) from which full steer reaches the maximum lean (design: 90 km/h).")] public float fullLeanSpeedMs = LeanModel.Settings.Default.FullLeanSpeedMs;
        [Tooltip("Speed (m/s) up to which steer authority is 1; above it the demanded curvature falls as 1/(1+(v/highSpeedStabilityMs)^2) so high speed needs deliberate input. Below about 35 m/s full steer no longer leans a fast bike enough for the tightest street turns at the highest police minimum (200 km/h).")] public float authorityReferenceMs = LeanModel.Settings.Default.AuthorityReferenceMs;
        [Tooltip("Lean limit (deg) when the stability assist is on. Only a cap: below it the bars command the same lean as without the assist.")] public float stabilityAssistMaxLeanDeg = LeanModel.Settings.Default.StabilityAssistMaxLeanDeg;
        [Tooltip("Extra self-righting (fraction) added by the stability assist (design: 0.25).")] public float stabilityAssistExtraRighting = LeanModel.Settings.Default.StabilityAssistExtraRighting;
        [Tooltip("Limit the lean a steer input commands to what the tyres can hold right now (wetness, surface, tyre temperature): a held key then never low-sides the bike by itself. Off = expert: full stick always commands the design curve up to the mechanical lean limit and staying inside the grip is the rider's job.")] public bool limitLeanToGrip = true;
        [Tooltip("Fraction of the tyres' peak lateral friction a held steer input may use: the lean target is clamped to the lean whose cornering force g·tan(lean) is this fraction of the friction available at that lean (wetness, surface, tyre temperature). 0.9 keeps a full-stick corner just inside the grip; 1 rides the limit.")] [Range(0.5f, 1f)] public float gripLeanUtilisation = LeanModel.Settings.Default.GripLeanUtilisation;
        [Tooltip("Seconds over which the friction lean limit follows a change of grip, so a painted line crossed in milliseconds does not twitch the lean target.")] public float gripLeanLimitTimeConstantS = LeanModel.Settings.Default.GripLeanLimitTimeConstantS;

        [Header("Roll controller (x m·g·h)")]
        [Tooltip("Proportional stiffness on lean error, per radian (multiplied by spec.leanResponse). Higher = quicker lean response.")] public float leanStiffness = LeanModel.Settings.Default.LeanStiffness;
        [Tooltip("Damping on lean rate, per rad/s (multiplied by spec.leanDamping). Higher = less overshoot, slower.")] public float leanDampingGain = LeanModel.Settings.Default.LeanDampingGain;
        [Tooltip("Damping grows with speed: factor (1 + value * v / highSpeedStabilityMs). Makes direction changes slower at speed.")] public float dampingSpeedGain = LeanModel.Settings.Default.DampingSpeedGain;
        [Tooltip("Stiffness grows with speed: factor (1 + value * v / highSpeedStabilityMs).")] public float stiffnessSpeedGain = LeanModel.Settings.Default.StiffnessSpeedGain;
        [Tooltip("Roll torque saturation, multiples of m·g·h (design: 2.2). Prevents snap transitions from launching the bike.")] public float torqueLimit = LeanModel.Settings.Default.TorqueLimit;
        [Tooltip("Roll torque saturation at standstill, multiples of m·g·h, blended to torqueLimit as the controller fades in above walking pace. It is the rider's own balance: a stopped or crawling bike leaned past asin(value) (37 degrees at 0.6) goes over even in walking mode.")] public float lowSpeedTorqueLimit = LeanModel.Settings.Default.LowSpeedTorqueLimit;
        [Tooltip("Linear part of the progressive self-righting term at max lean.")] public float selfRightingLinear = LeanModel.Settings.Default.SelfRightingLinear;
        [Tooltip("Cubic part of the progressive self-righting term at max lean.")] public float selfRightingCubic = LeanModel.Settings.Default.SelfRightingCubic;
        [Tooltip("Extra righting stiffness beyond the lean limit (per rad past the limit).")] public float overLeanStiffness = LeanModel.Settings.Default.OverLeanStiffness;
        [Tooltip("Difficulty knob: extra fall torque at standstill (x sin(lean)) on top of the real gravity the rigid body already feels. 0 = physical fall rate; the bike must still be balanced with the bars below lowSpeedStabilityMs.")] public float lowSpeedInstability = LeanModel.Settings.Default.LowSpeedInstability;
        [Tooltip("Expert mode only (scaled by 1 - lowSpeedAssist): roll torque per unit steer at standstill; steering right pushes the bike left so the rider can catch a fall by steering into it.")] public float lowSpeedSteerTorque = LeanModel.Settings.Default.LowSpeedSteerTorque;
        [Tooltip("Fraction of the lean controller kept active at standstill. 1 = design §6.2 walking mode: the bike is held up below lowSpeedStabilityMs, the lean target fades to zero and the bars steer the front wheel directly. 0 = expert: the controller fades out and the bike must be balanced by steering into the fall.")] [Range(0f, 1f)] public float lowSpeedAssist = LeanModel.Settings.Default.LowSpeedAssist;
        [Tooltip("Expert mode: fraction of the roll-rate damping kept at standstill. Low = an unbalanced bike topples at the pace of gravity; 1 = it sinks slowly through the controller's damper.")] [Range(0f, 1f)] public float lowSpeedDamping = LeanModel.Settings.Default.LowSpeedDamping;
        [Tooltip("Largest roll-rate loop gain per physics step as a fraction of the dead-beat gain of the rigidbody's own roll inertia (I / (m·g·h·dt)). Below 1 the roll rate settles without alternating from step to step; raise only together with a smaller fixed time step.")] [Range(0.1f, 1.5f)] public float rateLoopMaxStepGain = LeanModel.Settings.Default.RateLoopMaxStepGain;
        [Tooltip("Speed (m/s) below which the rider's feet are down and hold the bike upright at a stop (fades in towards standstill). 0 = no feet: in expert mode a stopped bike topples.")] public float footDownSpeedMs = LeanModel.Settings.Default.FootDownSpeedMs;
        [Tooltip("Stiffness of the feet-down hold, x m·g·h per radian of lean (above 1 to beat gravity).")] public float footDownStiffness = LeanModel.Settings.Default.FootDownStiffness;
        [Tooltip("Damping of the feet-down hold, x m·g·h per rad/s.")] public float footDownDamping = LeanModel.Settings.Default.FootDownDamping;
        [Tooltip("Most the rider's legs can hold, x m·g·h: a stopped bike leaned past asin(value) (about 20 degrees at 0.35) still goes over.")] public float footDownMaxTorque = LeanModel.Settings.Default.FootDownMaxTorque;
        [Tooltip("The controller starts fading in at lowSpeedStabilityMs times this.")] public float stabilityStartSpeedMultiple = LeanModel.Settings.Default.StabilityStartSpeedMultiple;
        [Tooltip("The controller is fully active at lowSpeedStabilityMs times this.")] public float stabilityFullSpeedMultiple = LeanModel.Settings.Default.StabilityFullSpeedMultiple;
        [Tooltip("Lean-rate limit falls with speed: leanRateDegPerS * ratePeakFactor / (1 + value * v / highSpeedStabilityMs).")] public float rateSpeedGain = LeanModel.Settings.Default.RateSpeedGain;
        [Tooltip("Peak roll rate as a multiple of spec.leanRateDegPerS.")] public float ratePeakFactor = LeanModel.Settings.Default.RatePeakFactor;
        [Tooltip("Fraction of the roll torque applied while both wheels are in the air.")] [Range(0f, 1f)] public float airborneAuthority = LeanModel.Settings.Default.AirborneAuthority;
        [Tooltip("Combined tyre slip (1 = friction peak) from which the roll and yaw controllers start losing authority: sliding tyres cannot right the bike, so gravity wins (low-side).")] public float gripFadeSlipStart = LeanModel.Settings.Default.GripFadeSlipStart;
        [Tooltip("Combined tyre slip at which the roll and yaw controllers have no authority left (the sliding asymptote is at ~2.4).")] public float gripFadeSlipEnd = LeanModel.Settings.Default.GripFadeSlipEnd;
        [Tooltip("Lean (deg) from which the rear tyre's slip counts in full for that fade. Upright (wheelspin launch, locked rear brake) the rear's slip is ignored in proportion, because the front still balances the bike; 0 = always count it.")] public float rearSlipLeanFullDeg = LeanModel.Settings.Default.RearSlipLeanFullDeg;

        [Header("Expert mode")]
        [Tooltip("Invert the bar input above expertInvertSpeedMs so the player pushes the bar themselves (design §6.3). The lean model is unchanged; only the input mapping flips.")] public bool expertInvertSteer = LeanModel.Settings.Default.InvertSteerAtSpeed;
        [Tooltip("Speed (m/s) above which expert mode inverts the bar (design: 30 km/h).")] public float expertInvertSpeedMs = LeanModel.Settings.Default.InvertSteerSpeedMs;
        [Tooltip("Width (m/s) of the blend between direct and inverted input around expertInvertSpeedMs.")] public float expertInvertBlendMs = LeanModel.Settings.Default.InvertSteerBlendMs;

        [Header("Countersteer")]
        [Tooltip("Optional wrong-way lean-target pulse (rad) per unit of steer step (x spec.countersteerGain). 0 (default, realistic): the roll starts the commanded way at once and only the front wheel flicks; 0.3 makes the bike visibly dip the other way first.")] public float countersteerLeanRad = LeanModel.Settings.Default.CountersteerLeanRad;
        [Tooltip("Decay time constant of the countersteer pulse (s).")] public float countersteerTimeConstantS = LeanModel.Settings.Default.CountersteerTimeConstantS;
        [Tooltip("Front-wheel counter-flick (deg) at the peak of a unit steer step at countersteerFadeFullMs (x spec.countersteerGain); scales down with speed squared above it.")] public float countersteerSteerDeg = LeanModel.Settings.Default.CountersteerSteerDeg;
        [Tooltip("First-order lag (s) of the lean target behind the bar input at speed: the time bar effort takes to build the roll moment. The roll starts at once (no dead time); larger = softer turn-in.")] public float leanCommandLagS = LeanModel.Settings.Default.LeanCommandLagS;
        [Tooltip("Speed (m/s) where countersteer shaping starts fading in.")] public float countersteerFadeStartMs = LeanModel.Settings.Default.CountersteerFadeStartMs;
        [Tooltip("Speed (m/s) where countersteer shaping is fully in.")] public float countersteerFadeFullMs = LeanModel.Settings.Default.CountersteerFadeFullMs;

        [Header("Steering")]
        [Tooltip("Direct (walking-pace) steering starts fading out at lowSpeedStabilityMs times this.")] public float directSteerFadeStartMultiple = LeanModel.Settings.Default.DirectSteerFadeStartMultiple;
        [Tooltip("Direct steering is fully replaced by lean-following steering at lowSpeedStabilityMs times this.")] public float directSteerFadeEndMultiple = LeanModel.Settings.Default.DirectSteerFadeEndMultiple;

        [Header("Yaw assist (tyre camber thrust)")]
        [Tooltip("Gain of the torque that drives the yaw rate to the kinematic v*curvature of the current lean. 0 = rely on WheelCollider slip only.")] public float yawAssistGain = LeanModel.Settings.Default.YawAssistGain;
        [Tooltip("Time constant (s) for closing the yaw-rate error.")] public float yawAssistTimeConstantS = LeanModel.Settings.Default.YawAssistTimeConstantS;
        [Tooltip("Yaw torque saturation, multiples of m·g·h.")] public float yawAssistLimit = LeanModel.Settings.Default.YawAssistLimit;

        [Header("Rider")]
        [Tooltip("Lateral CoM shift = value * cgHeight * sin(lean) (rider hanging off; design 0.15). 0 removes the shift entirely.")] public float hangOffFraction = LeanModel.Settings.Default.HangOffFraction;

        public LeanModel.Settings ToSettings(bool stabilityAssist) => new LeanModel.Settings
        {
            FullSteerLeanFractionAtZero = fullSteerLeanFractionAtZero,
            FullSteerLeanFractionAtMid = fullSteerLeanFractionAtMid,
            MidSpeedMs = midSpeedMs,
            FullLeanSpeedMs = fullLeanSpeedMs,
            AuthorityReferenceMs = authorityReferenceMs,
            StabilityAssistMaxLeanDeg = stabilityAssistMaxLeanDeg,
            StabilityAssistExtraRighting = stabilityAssistExtraRighting,
            GripLeanUtilisation = gripLeanUtilisation,
            GripLeanLimitTimeConstantS = gripLeanLimitTimeConstantS,
            LeanStiffness = leanStiffness,
            LeanDampingGain = leanDampingGain,
            DampingSpeedGain = dampingSpeedGain,
            StiffnessSpeedGain = stiffnessSpeedGain,
            TorqueLimit = torqueLimit,
            LowSpeedTorqueLimit = lowSpeedTorqueLimit,
            SelfRightingLinear = selfRightingLinear,
            SelfRightingCubic = selfRightingCubic,
            OverLeanStiffness = overLeanStiffness,
            LowSpeedInstability = lowSpeedInstability,
            LowSpeedSteerTorque = lowSpeedSteerTorque,
            LowSpeedAssist = lowSpeedAssist,
            LowSpeedDamping = lowSpeedDamping,
            RateLoopMaxStepGain = rateLoopMaxStepGain,
            FootDownSpeedMs = footDownSpeedMs,
            FootDownStiffness = footDownStiffness,
            FootDownDamping = footDownDamping,
            FootDownMaxTorque = footDownMaxTorque,
            StabilityStartSpeedMultiple = stabilityStartSpeedMultiple,
            StabilityFullSpeedMultiple = stabilityFullSpeedMultiple,
            RateSpeedGain = rateSpeedGain,
            RatePeakFactor = ratePeakFactor,
            AirborneAuthority = airborneAuthority,
            GripFadeSlipStart = gripFadeSlipStart,
            GripFadeSlipEnd = gripFadeSlipEnd,
            RearSlipLeanFullDeg = rearSlipLeanFullDeg,
            InvertSteerAtSpeed = expertInvertSteer,
            InvertSteerSpeedMs = expertInvertSpeedMs,
            InvertSteerBlendMs = expertInvertBlendMs,
            CountersteerLeanRad = countersteerLeanRad,
            CountersteerTimeConstantS = countersteerTimeConstantS,
            CountersteerSteerDeg = countersteerSteerDeg,
            LeanCommandLagS = leanCommandLagS,
            CountersteerFadeStartMs = countersteerFadeStartMs,
            CountersteerFadeFullMs = countersteerFadeFullMs,
            DirectSteerFadeStartMultiple = directSteerFadeStartMultiple,
            DirectSteerFadeEndMultiple = directSteerFadeEndMultiple,
            YawAssistGain = yawAssistGain,
            YawAssistTimeConstantS = yawAssistTimeConstantS,
            YawAssistLimit = yawAssistLimit,
            HangOffFraction = hangOffFraction,
            StabilityAssist = stabilityAssist,
        };
    }

    /// <summary>Inspector mirror of TireModel.Settings.</summary>
    [Serializable]
    public sealed class TireTuning
    {
        [Tooltip("Forward slip ratio at the friction peak of a tyre of stiffness 1. This and the other three slips are divided by spec.front/rearTireStiffness before they reach the WheelFrictionCurve: a stiffer carcass builds its grip at a smaller slip.")] public float forwardExtremumSlip = TireModel.Settings.Default.ForwardExtremumSlip;
        [Tooltip("Forward slip ratio where friction settles to the sliding value.")] public float forwardAsymptoteSlip = TireModel.Settings.Default.ForwardAsymptoteSlip;
        [Tooltip("Sliding friction as a fraction of peak (forward).")] public float forwardAsymptoteRatio = TireModel.Settings.Default.ForwardAsymptoteRatio;
        [Tooltip("Sideways slip at the friction peak.")] public float sidewaysExtremumSlip = TireModel.Settings.Default.SidewaysExtremumSlip;
        [Tooltip("Sideways slip where friction settles to the sliding value.")] public float sidewaysAsymptoteSlip = TireModel.Settings.Default.SidewaysAsymptoteSlip;
        [Tooltip("Sliding friction as a fraction of peak (sideways).")] public float sidewaysAsymptoteRatio = TireModel.Settings.Default.SidewaysAsymptoteRatio;
        [Tooltip("Lean angle (deg) up to which there is no edge-grip penalty.")] public float leanPenaltyStartDeg = TireModel.Settings.Default.LeanPenaltyStartDeg;
        [Tooltip("Grip fraction remaining at the spec's maximum lean angle (~0.7).")] public float leanPenaltyAtMaxLean = TireModel.Settings.Default.LeanPenaltyAtMaxLean;
        [Tooltip("Extra grip fraction lost per degree beyond the maximum lean angle (lowside territory).")] public float leanPenaltyBeyondMaxPerDeg = TireModel.Settings.Default.LeanPenaltyBeyondMaxPerDeg;
        [Tooltip("Lowest lean-penalty factor.")] public float leanPenaltyFloor = TireModel.Settings.Default.LeanPenaltyFloor;
        [Tooltip("Grip fraction at spawn before the tyres warm up (ramps to 1 over spec.tireWarmupS of riding).")] public float warmupStartFactor = TireModel.Settings.Default.WarmupStartFactor;
        [Tooltip("Grip lost at full wetness because rain cools the tyre.")] public float wetCoolingLoss = TireModel.Settings.Default.WetCoolingLoss;
        [Tooltip("Speed (m/s) above which the warm-up timer advances.")] public float warmupMinSpeedMs = TireModel.Settings.Default.WarmupMinSpeedMs;
        [Tooltip("Lower clamp of load/referenceLoad in the load-sensitivity term.")] public float loadRatioMin = TireModel.Settings.Default.LoadRatioMin;
        [Tooltip("Upper clamp of load/referenceLoad in the load-sensitivity term.")] public float loadRatioMax = TireModel.Settings.Default.LoadRatioMax;
        [Tooltip("Smallest tyre stiffness used when the curve's slips are divided by it.")] public float minStiffness = TireModel.Settings.Default.MinStiffness;

        public TireModel.Settings ToSettings() => new TireModel.Settings
        {
            ForwardExtremumSlip = forwardExtremumSlip,
            ForwardAsymptoteSlip = forwardAsymptoteSlip,
            ForwardAsymptoteRatio = forwardAsymptoteRatio,
            SidewaysExtremumSlip = sidewaysExtremumSlip,
            SidewaysAsymptoteSlip = sidewaysAsymptoteSlip,
            SidewaysAsymptoteRatio = sidewaysAsymptoteRatio,
            LeanPenaltyStartDeg = leanPenaltyStartDeg,
            LeanPenaltyAtMaxLean = leanPenaltyAtMaxLean,
            LeanPenaltyBeyondMaxPerDeg = leanPenaltyBeyondMaxPerDeg,
            LeanPenaltyFloor = leanPenaltyFloor,
            WarmupStartFactor = warmupStartFactor,
            WetCoolingLoss = wetCoolingLoss,
            WarmupMinSpeedMs = warmupMinSpeedMs,
            LoadRatioMin = loadRatioMin,
            LoadRatioMax = loadRatioMax,
            MinStiffness = minStiffness,
        };
    }

    /// <summary>Inspector mirror of AbsModel.Settings.</summary>
    [Serializable]
    public sealed class AbsTuning
    {
        [Tooltip("Longitudinal slip at which a full-strength ABS (spec.absStrength 1) releases the brake (design: keep slip below 12 %). For a tyre of stiffness 1, whose peak is at 20 %; on a stiffer or softer tyre it moves with the peak.")] public float releaseSlip = AbsModel.Settings.Default.ReleaseSlip;
        [Tooltip("Release slip of an ABS of vanishing strength; the threshold in use is interpolated by spec.absStrength, so a weaker system lets more slip build before it reacts.")] public float weakReleaseSlip = AbsModel.Settings.Default.WeakReleaseSlip;
        [Tooltip("Slip below which the brake is re-applied.")] public float reapplySlip = AbsModel.Settings.Default.ReapplySlip;
        [Tooltip("Release rate at full strength (fraction of full brake per second); the brake is released all the way until the wheel spins back up.")] public float releaseRate = AbsModel.Settings.Default.ReleaseRate;
        [Tooltip("Re-apply rate up to the hold level (fraction of full brake per second).")] public float reapplyRate = AbsModel.Settings.Default.ReapplyRate;
        [Tooltip("After a release the brake comes back quickly to this fraction of the level that locked the wheel, then slowly beyond it.")] [Range(0.3f, 1f)] public float holdFraction = AbsModel.Settings.Default.HoldFraction;
        [Tooltip("Re-apply rate beyond the hold level (fraction per second): the slow build that finds the grip limit again. Lower = fewer, gentler cycles.")] public float slowReapplyRate = AbsModel.Settings.Default.SlowReapplyRate;
        [Tooltip("While releasing, a slip that fell by at least this since the last step means the wheel is recovering: the remaining brake is held instead of released further.")] public float recoverySlipDrop = AbsModel.Settings.Default.RecoverySlipDrop;
        [Tooltip("Speed (m/s) below which ABS does not intervene so the bike can stop completely.")] public float minSpeedMs = AbsModel.Settings.Default.MinSpeedMs;
        [Tooltip("Rear-wheel ABS strength as a fraction of the spec's absStrength (the rear system reacts later; it still releases fully).")] [Range(0f, 1f)] public float rearStrengthFraction = 0.6f;

        public AbsModel.Settings ToSettings() => new AbsModel.Settings
        {
            ReleaseSlip = releaseSlip,
            WeakReleaseSlip = weakReleaseSlip,
            ReapplySlip = reapplySlip,
            ReleaseRate = releaseRate,
            ReapplyRate = reapplyRate,
            HoldFraction = holdFraction,
            SlowReapplyRate = slowReapplyRate,
            RecoverySlipDrop = recoverySlipDrop,
            MinSpeedMs = minSpeedMs,
        };
    }

    /// <summary>Inspector mirror of PullOverModel.Settings: how the bike is brought to a stop once the run is over.</summary>
    [Serializable]
    public sealed class PullOverTuning
    {
        [Tooltip("Deceleration (m/s²) the brakes are set for on an upright bike. 4 stops from 100 km/h in about 95 m.")] public float decelMs2 = PullOverModel.Settings.Default.DecelMs2;
        [Tooltip("Share of that braking done by the front wheel.")] [Range(0f, 1f)] public float frontShare = PullOverModel.Settings.Default.FrontShare;
        [Tooltip("Lean (deg) at which the brakes are released completely; they ease off in proportion below it so a leaned bike is not braked off its tyres.")] public float brakeReleaseLeanDeg = PullOverModel.Settings.Default.BrakeReleaseLeanDeg;
        [Tooltip("The bike is steered back to its line over the distance ridden in this time (s). Shorter = tighter, but below about 0.8 s it starts to weave.")] public float pathTimeS = PullOverModel.Settings.Default.PathTimeS;
        [Tooltip("Shortest such distance (m).")] public float minPathM = PullOverModel.Settings.Default.MinPathM;
        [Tooltip("Largest lean asked for (deg).")] [Range(1f, 60f)] public float maxLeanDeg = PullOverModel.Settings.Default.MaxLeanDeg;
        [Tooltip("The held line stays at least this far inside the edge of the open lanes (m), so a lane that ends does not lead into the barrier.")] public float edgeMarginM = 1f;

        public PullOverModel.Settings ToSettings() => new PullOverModel.Settings
        {
            DecelMs2 = decelMs2,
            FrontShare = frontShare,
            BrakeReleaseLeanDeg = brakeReleaseLeanDeg,
            PathTimeS = pathTimeS,
            MinPathM = minPathM,
            MaxLeanDeg = maxLeanDeg,
        };
    }

    /// <summary>Inspector mirror of WeightTransferModel.Settings. The rider's hang-off has one knob, lean.hangOffFraction:
    /// the controller always hands the lean model's lateral shift to the weight model.</summary>
    [Serializable]
    public sealed class WeightTransferTuning
    {
        [Tooltip("Speed (m/s) where the rider starts tucking automatically (design: 180 km/h fully tucked).")] public float autoTuckStartMs = WeightTransferModel.Settings.Default.AutoTuckStartMs;
        [Tooltip("Speed (m/s) where the rider is fully tucked automatically.")] public float autoTuckFullMs = WeightTransferModel.Settings.Default.AutoTuckFullMs;
        [Tooltip("Tuck (drag blend) a rider with the weight fully back still holds. 0 = sitting up in the wind, as the rider pose shows (design §6.8: the automatic tuck applies unless the weight is back).")] [Range(0f, 1f)] public float weightBackTuckFraction = WeightTransferModel.Settings.Default.WeightBackTuckFraction;

        public WeightTransferModel.Settings ToSettings() => new WeightTransferModel.Settings
        {
            AutoTuckStartMs = autoTuckStartMs,
            AutoTuckFullMs = autoTuckFullMs,
            WeightBackTuckFraction = weightBackTuckFraction,
            HangOffFraction = WeightTransferModel.Settings.Default.HangOffFraction,   // unused by the controller: it supplies lean.hangOffFraction's shift
        };
    }
}

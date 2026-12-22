using System;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>Inspector mirror of ReleaseThresholds + CrashDetector.Settings (copied into Core every step, so edits apply live).</summary>
    [Serializable]
    public sealed class ReleaseTuning
    {
        [Header("Collision")]
        [Tooltip("Velocity change of the bike in one physics step (|impulse| / mass, m/s) that is a crash whatever was hit.")] public float collisionImpulsePerKg = 6f;
        [Tooltip("Relative speed (m/s) into a Traffic, Police or Environment object that is a crash even with a soft impulse.")] public float collisionClosingSpeedMs = 9f;

        [Header("Lean")]
        [Tooltip("Degrees beyond spec.maxLeanDeg that count as over the limit (low-side when held with both wheels down).")] public float lowSideLeanMarginDeg = 6f;
        [Tooltip("Seconds over the lean limit with both wheels on the ground before the low-side is called.")] public float lowSideGroundedS = 0.1f;
        [Tooltip("Absolute lean (deg) that is a fall at once, grounded or not.")] public float fallLeanDeg = 70f;

        [Header("Slip (combined slip is normalised: 1.0 = the tyre AT its grip peak, about 2.4 = fully sliding)")]
        [Tooltip("A sliding front only counts as a washout while leaned past this (deg; design §8.2: 30).")] public float frontSlipLeanDeg = ReleaseThresholds.Default.FrontSlipLeanDeg;
        [Tooltip("Front combined slip at or above this is sliding rather than working at the peak (design: 40 % lateral slip = 1.6 × the 25 % peak slip). Keep well above 1.")] public float frontSlipSlide = CrashDetector.Settings.Default.FrontSlipSlide;
        [Tooltip("Seconds the front must keep sliding before the washout is called (a few physics steps, never a single sample).")] public float frontSlipHoldS = CrashDetector.Settings.Default.FrontSlipHoldS;
        [Tooltip("A rear grip snap only counts as a high-side while leaned past this (deg; design §8.2: 35).")] public float highSideLeanDeg = ReleaseThresholds.Default.HighSideLeanDeg;
        [Tooltip("Rear combined slip at or above this (while leaned) arms the high-side detector (design: 30 % lateral slip = 1.2 × peak).")] public float rearSlipHigh = CrashDetector.Settings.Default.RearSlipHigh;
        [Tooltip("Rear combined slip at or below this within the snap window of sliding = grip snapped back (design: 10 % = 0.4 × peak).")] public float rearSlipLow = CrashDetector.Settings.Default.RearSlipLow;
        [Tooltip("Window (s) in which the rear slip must collapse to count as a snap.")] public float rearSnapWindowS = CrashDetector.Settings.Default.RearSnapWindowS;
        [Tooltip("Below this speed (m/s) slip signals are ignored (walking pace noise).")] public float minSpeedForSlipCrashesMs = ReleaseThresholds.Default.MinSpeedForSlipCrashesMs;

        [Header("Extreme lean (design §8.2)")]
        [Tooltip("Lean (deg) past which a sustained slide of either tyre is a crash (design: 50).")] public float extremeLeanDeg = ReleaseThresholds.Default.ExtremeLeanDeg;
        [Tooltip("Combined slip of either tyre that counts as sliding for the extreme-lean rule (design: 35 % lateral slip = 1.4 × peak).")] public float extremeLeanSlip = CrashDetector.Settings.Default.ExtremeLeanSlip;
        [Tooltip("Seconds of sliding past the extreme lean before the rider is released (design: 0.15).")] public float extremeLeanSlideS = ReleaseThresholds.Default.ExtremeLeanSlideS;

        [Header("Rider body contact (design §8.2)")]
        [Tooltip("The mounted rider's head or torso touching a solid object is a crash from this relative speed (m/s); slower is a nudge.")] public float riderContactMinSpeedMs = ReleaseThresholds.Default.RiderContactMinSpeedMs;

        [Header("Loop-out fallback")]
        [Tooltip("Pitch (deg nose up) that is a loop-out even when no WheelieSystem is present. Keep above the wheelie system's own threshold.")] public float loopOutPitchDeg = 82f;

        public CrashDetector.Settings ToSettings() => new CrashDetector.Settings
        {
            Thresholds = new ReleaseThresholds
            {
                CollisionImpulsePerKg = collisionImpulsePerKg,
                CollisionClosingSpeedMs = collisionClosingSpeedMs,
                LowSideLeanMarginDeg = lowSideLeanMarginDeg,
                LowSideGroundedS = lowSideGroundedS,
                FallLeanDeg = fallLeanDeg,
                FrontSlipLeanDeg = frontSlipLeanDeg,
                HighSideLeanDeg = highSideLeanDeg,
                MinSpeedForSlipCrashesMs = minSpeedForSlipCrashesMs,
                ExtremeLeanDeg = extremeLeanDeg,
                ExtremeLeanSlideS = extremeLeanSlideS,
                RiderContactMinSpeedMs = riderContactMinSpeedMs,
            },
            FrontSlipSlide = frontSlipSlide,
            FrontSlipHoldS = frontSlipHoldS,
            RearSlipHigh = rearSlipHigh,
            RearSlipLow = rearSlipLow,
            RearSnapWindowS = rearSnapWindowS,
            ExtremeLeanSlip = extremeLeanSlip,
            Landing = LandingModel.Settings.Default,
            LoopOutPitchDeg = loopOutPitchDeg,
        };
    }

    /// <summary>Inspector mirror of LandingModel.Settings (design §7.6 wheelie landing quality).</summary>
    [Serializable]
    public sealed class LandingTuning
    {
        [Tooltip("Judge wheelie landings at all (off: no jitter, no speed loss, no landing crashes).")] public bool enabled = true;
        [Tooltip("The front wheel must have been off the ground this long (s) for its return to count as a landing.")] public float minAirborneS = LandingModel.Settings.Default.MinAirborneS;
        [Tooltip("...and the nose at least this high (deg) while it was up (ignores skips over bumps).")] public float minPitchDeg = LandingModel.Settings.Default.MinPitchDeg;
        [Tooltip("Nose-down pitch rate at touchdown (deg/s) from which a landing is Hard (design: 60).")] public float hardRateDegS = LandingModel.Settings.Default.HardRateDegS;
        [Tooltip("Nose-down pitch rate at touchdown (deg/s) above which a landing is a Slam (design: 140).")] public float slamRateDegS = LandingModel.Settings.Default.SlamRateDegS;
        [Tooltip("Peak front suspension compression in the window after touchdown from which a landing is Hard (design: 70 %).")] [Range(0f, 1f)] public float hardCompression01 = LandingModel.Settings.Default.HardCompression01;
        [Tooltip("Peak front compression that counts as bottomed: a Slam (design: 95 % and above). Set above 1 to grade by pitch rate only.")] [Range(0f, 1.1f)] public float slamCompression01 = LandingModel.Settings.Default.SlamCompression01;
        [Tooltip("Seconds after touchdown over which the compression is watched (design: 0.1).")] public float compressionWindowS = LandingModel.Settings.Default.CompressionWindowS;
        [Tooltip("Steer jitter (s) after a Hard landing (design: 0.2).")] public float hardJitterS = LandingModel.Settings.Default.HardJitterS;
        [Tooltip("Steer jitter (s) after a Slam (design: 0.5).")] public float slamJitterS = LandingModel.Settings.Default.SlamJitterS;
        [Tooltip("Fraction of the speed lost in a Hard landing (design: 'small').")] [Range(0f, 0.5f)] public float hardSpeedLoss = LandingModel.Settings.Default.HardSpeedLoss;
        [Tooltip("Fraction of the speed lost in a Slam (design: 8 %).")] [Range(0f, 0.5f)] public float slamSpeedLoss = LandingModel.Settings.Default.SlamSpeedLoss;
        [Tooltip("Lean (deg) beyond which a landing faster than the Hard rate, or any Slam, washes the front out (design: 20).")] public float crashLeanDeg = LandingModel.Settings.Default.CrashLeanDeg;
        [Tooltip("Steer angle (deg) beyond which a Slam washes the front out (design: 8).")] public float crashSteerDeg = LandingModel.Settings.Default.CrashSteerDeg;

        public LandingModel.Settings ToSettings() => new LandingModel.Settings
        {
            // Disabled = thresholds nothing can reach, so the model keeps tracking but never grades above Clean.
            MinAirborneS = enabled ? minAirborneS : float.MaxValue,
            MinPitchDeg = minPitchDeg,
            HardRateDegS = hardRateDegS, SlamRateDegS = slamRateDegS,
            HardCompression01 = hardCompression01, SlamCompression01 = slamCompression01, CompressionWindowS = compressionWindowS,
            HardJitterS = hardJitterS, SlamJitterS = slamJitterS,
            HardSpeedLoss = hardSpeedLoss, SlamSpeedLoss = slamSpeedLoss,
            CrashLeanDeg = crashLeanDeg, CrashSteerDeg = crashSteerDeg,
        };
    }

    /// <summary>Inspector mirror of CrashSeveritySettings.</summary>
    [Serializable]
    public sealed class SeverityTuning
    {
        [Tooltip("Severity of a head-on, unprotected crash at 10 m/s.")] public float severityAt10Ms = 0.25f;
        [Tooltip("Severity of a head-on, unprotected crash at 30 m/s.")] public float severityAt30Ms = 0.7f;
        [Tooltip("Severity of a head-on, unprotected crash at 60 m/s (and above).")] public float severityAt60Ms = 1f;
        [Tooltip("Collision velocity change (m/s) at which the impulse term alone saturates.")] public float impulseFullMs = 25f;
        [Tooltip("Factor for a perfectly glancing (90°) impact; head-on is 1.")] public float glancingFactor = 0.5f;
        [Tooltip("Lean (deg) from which a low-side, extreme-lean crash or fall starts to count as a slide (collisions, high-sides and loop-outs are never softened by the lean).")] public float leanSlideStartDeg = CrashSeveritySettings.Default.LeanSlideStartDeg;
        [Tooltip("Lean (deg) at which the slide factor is fully applied.")] public float leanSlideFullDeg = CrashSeveritySettings.Default.LeanSlideFullDeg;
        [Tooltip("Factor applied to a full slide (design §8.3: 0.7, the rider slides instead of tumbling).")] public float leanSlideFactor = CrashSeveritySettings.Default.LeanSlideFactor;
        [Tooltip("Multiplier when the rider is launched rather than slid: every high-side and loop-out, and any crash out of a wheelie (design §8.3: 1.3).")] public float launchFactor = CrashSeveritySettings.Default.LaunchFactor;
        [Tooltip("Fraction removed at gear protection 1 (0.3 = up to 30 % less severe).")] public float maxProtectionReduction = 0.3f;

        public CrashSeveritySettings ToSettings() => new CrashSeveritySettings
        {
            SeverityAt10Ms = severityAt10Ms, SeverityAt30Ms = severityAt30Ms, SeverityAt60Ms = severityAt60Ms,
            ImpulseFullMs = impulseFullMs, GlancingFactor = glancingFactor,
            LeanSlideStartDeg = leanSlideStartDeg, LeanSlideFullDeg = leanSlideFullDeg, LeanSlideFactor = leanSlideFactor,
            LaunchFactor = launchFactor, MaxProtectionReduction = maxProtectionReduction,
        };
    }

    /// <summary>Inspector mirror of RagdollImpulseSettings (m/s and rad/s; each pair is base + perSeverity × severity).</summary>
    [Serializable]
    public sealed class RagdollLaunchTuning
    {
        [Header("Low-side (slide along the velocity, low, into the lean)")]
        [Tooltip("Fraction of the bike velocity the rider keeps.")] public float lowSideKeep = 0.9f;
        [Tooltip("Upward launch (m/s) at severity 0.")] public float lowSideUp = 0.3f;
        [Tooltip("Extra upward launch per unit severity.")] public float lowSideUpPerSev = 0.8f;
        [Tooltip("Sideways drift into the lean (m/s) at severity 0.")] public float lowSideIntoLean = 0.5f;
        [Tooltip("Extra drift per unit severity.")] public float lowSideIntoLeanPerSev = 1.5f;
        [Tooltip("Roll rate about the bike's forward axis (rad/s) at severity 0.")] public float lowSideRoll = 2f;
        [Tooltip("Extra roll rate per unit severity.")] public float lowSideRollPerSev = 3f;

        [Header("High-side (flung over the bike)")]
        [Tooltip("Fraction of the bike velocity kept.")] public float highSideKeep = 1f;
        [Tooltip("Upward launch (m/s).")] public float highSideUp = 3f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float highSideUpPerSev = 5f;
        [Tooltip("Forward launch (m/s) beyond the bike speed.")] public float highSideForward = 1f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float highSideForwardPerSev = 2f;
        [Tooltip("Launch to the outside of the corner (m/s).")] public float highSideOutward = 2f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float highSideOutwardPerSev = 3f;
        [Tooltip("Tumble about the forward axis (rad/s).")] public float highSideRoll = 5f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float highSideRollPerSev = 5f;

        [Header("Collision (over the bars)")]
        [Tooltip("Fraction of the pre-impact velocity kept at severity 0.")] public float collisionKeep = 0.55f;
        [Tooltip("Extra fraction per unit severity.")] public float collisionKeepPerSev = 0.3f;
        [Tooltip("Upward launch (m/s).")] public float collisionUp = 2f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float collisionUpPerSev = 4f;
        [Tooltip("Forward launch (m/s) on top of the kept velocity.")] public float collisionForward = 0.5f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float collisionForwardPerSev = 1f;
        [Tooltip("Forward tumble about the right axis (rad/s).")] public float collisionTumble = 3f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float collisionTumblePerSev = 5f;

        [Header("Loop-out (off the back)")]
        [Tooltip("Fraction of the bike velocity kept.")] public float loopOutKeep = 0.75f;
        [Tooltip("Backward launch (m/s).")] public float loopOutBackward = 1.5f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float loopOutBackwardPerSev = 2.5f;
        [Tooltip("Vertical launch (m/s; negative = down).")] public float loopOutUp = -0.5f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float loopOutUpPerSev = 0f;
        [Tooltip("Backward tumble about the right axis (rad/s).")] public float loopOutTumble = 3f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float loopOutTumblePerSev = 4f;

        [Header("Fall (low speed topple)")]
        [Tooltip("Fraction of the bike velocity kept.")] public float fallKeep = 1f;
        [Tooltip("Launch into the lean (m/s).")] public float fallIntoLean = 1f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float fallIntoLeanPerSev = 1.5f;
        [Tooltip("Upward launch (m/s).")] public float fallUp = 0.2f;
        [Tooltip("Roll about the forward axis (rad/s).")] public float fallRoll = 1f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float fallRollPerSev = 2f;

        public RagdollImpulseSettings ToSettings() => new RagdollImpulseSettings
        {
            LowSideKeep = lowSideKeep, LowSideUp = lowSideUp, LowSideUpPerSev = lowSideUpPerSev, LowSideIntoLean = lowSideIntoLean, LowSideIntoLeanPerSev = lowSideIntoLeanPerSev, LowSideRoll = lowSideRoll, LowSideRollPerSev = lowSideRollPerSev,
            HighSideKeep = highSideKeep, HighSideUp = highSideUp, HighSideUpPerSev = highSideUpPerSev, HighSideForward = highSideForward, HighSideForwardPerSev = highSideForwardPerSev, HighSideOutward = highSideOutward, HighSideOutwardPerSev = highSideOutwardPerSev, HighSideRoll = highSideRoll, HighSideRollPerSev = highSideRollPerSev,
            CollisionKeep = collisionKeep, CollisionKeepPerSev = collisionKeepPerSev, CollisionUp = collisionUp, CollisionUpPerSev = collisionUpPerSev, CollisionForward = collisionForward, CollisionForwardPerSev = collisionForwardPerSev, CollisionTumble = collisionTumble, CollisionTumblePerSev = collisionTumblePerSev,
            LoopOutKeep = loopOutKeep, LoopOutBackward = loopOutBackward, LoopOutBackwardPerSev = loopOutBackwardPerSev, LoopOutUp = loopOutUp, LoopOutUpPerSev = loopOutUpPerSev, LoopOutTumble = loopOutTumble, LoopOutTumblePerSev = loopOutTumblePerSev,
            FallKeep = fallKeep, FallIntoLean = fallIntoLean, FallIntoLeanPerSev = fallIntoLeanPerSev, FallUp = fallUp, FallRoll = fallRoll, FallRollPerSev = fallRollPerSev,
        };
    }

    /// <summary>Inspector mirror of BikeTumbleSettings plus what happens to the downed bike.</summary>
    [Serializable]
    public sealed class BikeTumbleTuning
    {
        [Header("Angular velocity kicks (rad/s, base + perSeverity × severity; about the level heading, the level right and world up)")]
        [Tooltip("Loop-out: extra nose-up pitch rate so the bike keeps going over backwards.")] public float loopOutPitch = 1.5f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float loopOutPitchPerSev = 2f;
        [Tooltip("Loop-out: topple towards the lean side (about the horizontal heading) so it cannot balance on its tail.")] public float loopOutRoll = 0.5f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float loopOutRollPerSev = 0.5f;
        [Tooltip("High-side: flip about the forward axis to the outside of the corner.")] public float highSideRoll = 4f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float highSideRollPerSev = 4f;
        [Tooltip("High-side: yaw into the corner.")] public float highSideYaw = 1f;
        [Tooltip("Low-side: roll further into the lean.")] public float lowSideRoll = 2f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float lowSideRollPerSev = 2f;
        [Tooltip("Low-side: the rear comes round (yaw away from the lean).")] public float lowSideYaw = 1f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float lowSideYawPerSev = 1f;
        [Tooltip("Collision: nose-down pitch (the tail lifts over the obstacle). The three collision kicks are scaled by how head-on the bike itself was hit: |cos(impact angle)|, and 0 when only the rider's body touched something.")] public float collisionPitch = 1.5f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float collisionPitchPerSev = 3f;
        [Tooltip("Collision: roll to the lean side.")] public float collisionRoll = 1f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float collisionRollPerSev = 2f;
        [Tooltip("Collision: yaw to the lean side.")] public float collisionYaw = 0.5f;
        [Tooltip("Fall: roll with the lean.")] public float fallRoll = 1f;
        [Tooltip("Added to the value above per unit of severity (0..1).")] public float fallRollPerSev = 1f;

        [Header("Downed bike")]
        [Tooltip("Friction of the frame collider once crashed. While riding it is the builder's frameFriction (0.35, restored on a reset); bodywork and bars digging into the asphalt stop a tumbling bike sooner than that.")] public float crashFriction = 0.55f;
        [Tooltip("Seconds after the crash before the wheel brakes lock so the bike eventually stops.")] public float brakeDelayS = 1f;
        [Tooltip("Brake torque (Nm) applied to both wheels after the delay.")] public float crashBrakeTorqueNm = 4000f;
        [Tooltip("Take the rider's mass off the bike's rigidbody once the ragdoll has left it.")] public bool dropRiderMass = true;

        public BikeTumbleSettings ToSettings() => new BikeTumbleSettings
        {
            LoopOutPitch = loopOutPitch, LoopOutPitchPerSev = loopOutPitchPerSev, LoopOutRoll = loopOutRoll, LoopOutRollPerSev = loopOutRollPerSev,
            HighSideRoll = highSideRoll, HighSideRollPerSev = highSideRollPerSev, HighSideYaw = highSideYaw,
            LowSideRoll = lowSideRoll, LowSideRollPerSev = lowSideRollPerSev, LowSideYaw = lowSideYaw, LowSideYawPerSev = lowSideYawPerSev,
            CollisionPitch = collisionPitch, CollisionPitchPerSev = collisionPitchPerSev, CollisionRoll = collisionRoll, CollisionRollPerSev = collisionRollPerSev, CollisionYaw = collisionYaw,
            FallRoll = fallRoll, FallRollPerSev = fallRollPerSev,
        };
    }

    /// <summary>Inspector mirror of RiderPoseModel.Settings (the mounted pose).</summary>
    [Serializable]
    public sealed class RiderPoseTuning
    {
        [Tooltip("Torso pitch forward from vertical with a neutral rider (deg).")] public float baseTorsoPitchDeg = 32f;
        [Tooltip("Extra forward pitch at rider weight +1 (deg).")] public float forwardPitchDeg = 22f;
        [Tooltip("Pitch removed (leaning back) at rider weight −1 (deg). The ragdoll brings the torso forward again as far as the arms need to reach the bars (RiderRagdoll.maxArmReachFraction).")] public float backPitchDeg = 14f;
        [Tooltip("Pelvis slides this far forward at +1 and back at −1 (m).")] public float pelvisShiftM = 0.10f;
        [Tooltip("Pelvis drops this far in the tuck (weight −1), m.")] public float tuckDropM = 0.07f;
        [Tooltip("Fraction of the lean the torso adds as hang-off (relative to the bike).")] public float hangOffFraction = 0.3f;
        [Tooltip("Fraction of the lean the head rolls back towards level (head world roll = lean × (1 − this)).")] public float headCounterRoll = 0.6f;
        [Tooltip("Fraction of the torso pitch the head cancels so it looks down the road.")] public float headLookAhead = 0.85f;
        [Tooltip("Head yaw into the corner per degree of lean.")] public float headYawPerLeanDeg = 0.15f;
        [Tooltip("Speed (m/s) from which the rider tucks on their own.")] public float autoTuckStartMs = 40f;
        [Tooltip("Speed (m/s) at which the auto tuck is complete.")] public float autoTuckFullMs = 55f;
        [Tooltip("Extra forward pitch at a full auto tuck (deg).")] public float autoTuckPitchDeg = 18f;
        [Tooltip("Hard cap on the torso pitch (deg).")] public float maxTorsoPitchDeg = 75f;

        public RiderPoseModel.Settings ToSettings() => new RiderPoseModel.Settings
        {
            BaseTorsoPitchDeg = baseTorsoPitchDeg, ForwardPitchDeg = forwardPitchDeg, BackPitchDeg = backPitchDeg,
            PelvisShiftM = pelvisShiftM, TuckDropM = tuckDropM, HangOffFraction = hangOffFraction,
            HeadCounterRoll = headCounterRoll, HeadLookAhead = headLookAhead, HeadYawPerLeanDeg = headYawPerLeanDeg,
            AutoTuckStartMs = autoTuckStartMs, AutoTuckFullMs = autoTuckFullMs, AutoTuckPitchDeg = autoTuckPitchDeg,
            MaxTorsoPitchDeg = maxTorsoPitchDeg,
        };
    }
}

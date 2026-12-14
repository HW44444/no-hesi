namespace NoHesi.Core
{
    /// <summary>What the crash detector decided for one physics step. None = keep riding.</summary>
    public enum ReleaseKind { None, LowSide, HighSide, Collision, LoopOut, Fall, ExtremeLean }

    /// <summary>Signals the release decision looks at. Produced per step by the CrashDetector (or a test).</summary>
    public struct ReleaseInputs
    {
        /// <summary>Velocity change of the bike from a collision this step: |impulse| / mass (m/s). 0 when no contact.</summary>
        public float ImpulsePerKg;
        /// <summary>Relative speed into the other object along the contact normal (m/s), when a solid object was hit.</summary>
        public float ClosingSpeedMs;
        /// <summary>True when the contact was with a Traffic, Police or Environment object (not the road).</summary>
        public bool HitSolidObject;
        public float SpeedMs;
        public float LeanDeg;
        /// <summary>The bike's spec.maxLeanDeg.</summary>
        public float MaxLeanDeg;
        /// <summary>Seconds spent beyond MaxLeanDeg + LowSideLeanMarginDeg with both wheels on the ground.</summary>
        public float OverLeanGroundedS;
        /// <summary>The front tyre has been sliding (slip well past the friction peak, not merely at it) for the hold time: front washout.</summary>
        public bool FrontWashout;
        /// <summary>The rear tyre was sliding and then gripped again within a short window (grip snapped back).</summary>
        public bool RearSlipSnap;
        /// <summary>The bike is pitched past the hard loop-out angle (fallback when no wheelie system is present).</summary>
        public bool LoopOut;
        /// <summary>Seconds a tyre has been sliding while the bike is leaned past ExtremeLeanDeg (design §8.2 'extreme lean').</summary>
        public float ExtremeLeanSlideS;
        /// <summary>A wheelie landing washed the front out this step (design §7.6; from the LandingModel).</summary>
        public bool LandingWashout;
        /// <summary>The mounted rider's head or torso touched a solid object this step (design §8.2).</summary>
        public bool RiderContact;
        /// <summary>Speed of the rider relative to the object touched (m/s).</summary>
        public float RiderContactSpeedMs;
    }

    /// <summary>Thresholds of the release decision. Mirrored by the CrashSystem's Inspector tuning.</summary>
    public struct ReleaseThresholds
    {
        public float CollisionImpulsePerKg;      // m/s of velocity change in one step
        public float CollisionClosingSpeedMs;    // m/s into a Traffic/Police/Environment object
        public float LowSideLeanMarginDeg;       // beyond spec.maxLeanDeg
        public float LowSideGroundedS;           // seconds over the limit with both wheels down
        public float FallLeanDeg;                // absolute lean that is a fall regardless of anything else
        public float FrontSlipLeanDeg;           // a front washout only counts while leaned past this
        public float HighSideLeanDeg;            // a rear grip snap only counts while leaned past this
        public float MinSpeedForSlipCrashesMs;   // below this slip signals are noise (walking pace)
        public float ExtremeLeanDeg;             // lean past which a sustained slide is a crash (design: 50)
        public float ExtremeLeanSlideS;          // seconds of sliding past ExtremeLeanDeg before the release (design: 0.15)
        public float RiderContactMinSpeedMs;     // the rider's body touching a solid object below this relative speed is a nudge, not a crash

        public static ReleaseThresholds Default => new ReleaseThresholds
        {
            CollisionImpulsePerKg = 6f,
            CollisionClosingSpeedMs = 9f,
            LowSideLeanMarginDeg = 6f,
            LowSideGroundedS = 0.1f,
            FallLeanDeg = 70f,
            FrontSlipLeanDeg = 35f,
            HighSideLeanDeg = 30f,
            MinSpeedForSlipCrashesMs = 3f,
            ExtremeLeanDeg = 50f,
            ExtremeLeanSlideS = 0.15f,
            RiderContactMinSpeedMs = 1f,
        };
    }

    /// <summary>Weights of the severity formula. Mirrored by the CrashSystem's Inspector tuning.</summary>
    public struct CrashSeveritySettings
    {
        /// <summary>Severity of a head-on, unprotected crash at 10 / 30 / 60 m/s (piecewise linear from 0, clamped at 1 above 60 m/s).</summary>
        public float SeverityAt10Ms, SeverityAt30Ms, SeverityAt60Ms;
        /// <summary>Velocity change (m/s) at which the impulse term alone saturates.</summary>
        public float ImpulseFullMs;
        /// <summary>Factor applied to a perfectly glancing (90°) impact; head-on is 1.</summary>
        public float GlancingFactor;
        /// <summary>Lean (deg) from which a crash starts to count as a slide, and the factor reached at LeanSlideFullDeg.</summary>
        public float LeanSlideStartDeg, LeanSlideFullDeg, LeanSlideFactor;
        /// <summary>Multiplier when the rider was in a wheelie (launched rather than slid).</summary>
        public float WheelieFactor;
        /// <summary>Fraction removed at protection 1 (0.3 = up to 30 % less severe).</summary>
        public float MaxProtectionReduction;

        public static CrashSeveritySettings Default => new CrashSeveritySettings
        {
            SeverityAt10Ms = 0.25f,
            SeverityAt30Ms = 0.7f,
            SeverityAt60Ms = 1f,
            ImpulseFullMs = 25f,
            GlancingFactor = 0.5f,
            LeanSlideStartDeg = 35f,
            LeanSlideFullDeg = 70f,
            LeanSlideFactor = 0.75f,
            WheelieFactor = 1.3f,
            MaxProtectionReduction = 0.3f,
        };
    }

    /// <summary>Launch state handed to the ragdoll on release (world space, m/s and rad/s).</summary>
    public struct RagdollLaunch
    {
        public PhysicsVec3 Velocity;
        public PhysicsVec3 AngularVelocity;
    }

    /// <summary>Per-cause launch shaping. Every value is "base + perSeverity × severity" in m/s or rad/s.</summary>
    public struct RagdollImpulseSettings
    {
        // Low-side: the bike slides out from under the rider, who slides along the velocity, low.
        public float LowSideKeep, LowSideUp, LowSideUpPerSev, LowSideIntoLean, LowSideIntoLeanPerSev, LowSideRoll, LowSideRollPerSev;
        // High-side: grip snaps back and the rider is catapulted over the bike, up, forward and to the outside of the corner.
        public float HighSideKeep, HighSideUp, HighSideUpPerSev, HighSideForward, HighSideForwardPerSev, HighSideOutward, HighSideOutwardPerSev, HighSideRoll, HighSideRollPerSev;
        // Collision: the bike stops, the rider keeps a severity-scaled share of the speed and goes over the bars.
        public float CollisionKeep, CollisionKeepPerSev, CollisionUp, CollisionUpPerSev, CollisionForward, CollisionForwardPerSev, CollisionTumble, CollisionTumblePerSev;
        // Loop-out: the rider falls off the back, backwards and down.
        public float LoopOutKeep, LoopOutBackward, LoopOutBackwardPerSev, LoopOutUp, LoopOutUpPerSev, LoopOutTumble, LoopOutTumblePerSev;
        // Fall: the bike topples at low speed, the rider goes with it.
        public float FallKeep, FallIntoLean, FallIntoLeanPerSev, FallUp, FallRoll, FallRollPerSev;

        public static RagdollImpulseSettings Default => new RagdollImpulseSettings
        {
            LowSideKeep = 0.9f, LowSideUp = 0.3f, LowSideUpPerSev = 0.8f, LowSideIntoLean = 0.5f, LowSideIntoLeanPerSev = 1.5f, LowSideRoll = 2f, LowSideRollPerSev = 3f,
            HighSideKeep = 1f, HighSideUp = 3f, HighSideUpPerSev = 5f, HighSideForward = 1f, HighSideForwardPerSev = 2f, HighSideOutward = 2f, HighSideOutwardPerSev = 3f, HighSideRoll = 5f, HighSideRollPerSev = 5f,
            CollisionKeep = 0.55f, CollisionKeepPerSev = 0.3f, CollisionUp = 2f, CollisionUpPerSev = 4f, CollisionForward = 0.5f, CollisionForwardPerSev = 1f, CollisionTumble = 3f, CollisionTumblePerSev = 5f,
            LoopOutKeep = 0.75f, LoopOutBackward = 1.5f, LoopOutBackwardPerSev = 2.5f, LoopOutUp = -0.5f, LoopOutUpPerSev = 0f, LoopOutTumble = 3f, LoopOutTumblePerSev = 4f,
            FallKeep = 1f, FallIntoLean = 1f, FallIntoLeanPerSev = 1.5f, FallUp = 0.2f, FallRoll = 1f, FallRollPerSev = 2f,
        };
    }

    /// <summary>Angular velocity kick (rad/s, Core signs: pitch + nose up, roll + right, yaw + right) given to the bike on a crash.</summary>
    public struct BikeTumble
    {
        public float PitchRadS;
        public float RollRadS;
        public float YawRadS;
    }

    public struct BikeTumbleSettings
    {
        public float LoopOutPitch, LoopOutPitchPerSev, LoopOutRoll, LoopOutRollPerSev;
        public float HighSideRoll, HighSideRollPerSev, HighSideYaw;
        public float LowSideRoll, LowSideRollPerSev, LowSideYaw, LowSideYawPerSev;
        public float CollisionPitch, CollisionPitchPerSev, CollisionRoll, CollisionRollPerSev, CollisionYaw;
        public float FallRoll, FallRollPerSev;

        public static BikeTumbleSettings Default => new BikeTumbleSettings
        {
            LoopOutPitch = 1.5f, LoopOutPitchPerSev = 2f, LoopOutRoll = 0.5f, LoopOutRollPerSev = 0.5f,
            HighSideRoll = 4f, HighSideRollPerSev = 4f, HighSideYaw = 1f,
            LowSideRoll = 2f, LowSideRollPerSev = 2f, LowSideYaw = 1f, LowSideYawPerSev = 1f,
            CollisionPitch = 1.5f, CollisionPitchPerSev = 3f, CollisionRoll = 1f, CollisionRollPerSev = 2f, CollisionYaw = 0.5f,
            FallRoll = 1f, FallRollPerSev = 1f,
        };
    }

    /// <summary>
    /// Engine-independent crash maths: how bad a crash is, whether the rider is released this step, how the
    /// ragdoll is launched and how the bike tumbles. The CrashSystem MonoBehaviour feeds sensors in and applies
    /// the results; nothing here touches UnityEngine.
    /// </summary>
    public static class CrashSeverity
    {
        // ------------------------------------------------------------------ severity

        /// <summary>Speed-only severity (head-on, unprotected): 0 at rest, the three calibration points, 1 from 60 m/s.</summary>
        public static float SpeedTerm(float speedMs, in CrashSeveritySettings s)
        {
            float v = MathUtil.Abs(speedMs);
            if (v <= 0f) return 0f;
            if (v <= 10f) return MathUtil.Lerp(0f, s.SeverityAt10Ms, v / 10f);
            if (v <= 30f) return MathUtil.Lerp(s.SeverityAt10Ms, s.SeverityAt30Ms, (v - 10f) / 20f);
            if (v <= 60f) return MathUtil.Lerp(s.SeverityAt30Ms, s.SeverityAt60Ms, (v - 30f) / 30f);
            return MathUtil.Clamp01(s.SeverityAt60Ms);
        }

        /// <summary>
        /// Severity 0..1. Speed dominates (10 m/s ≈ 0.25, 30 ≈ 0.7, 60 ≈ 1.0 head-on); the collision impulse adds
        /// to it (combined as 1 − (1−a)(1−b) so both stay monotonic and bounded); a glancing impact counts half of a
        /// head-on one; a deep lean (slide) softens it; a wheelie launch worsens it; protection removes up to 30 %.
        /// </summary>
        public static float Severity01(float speedMs, float impulsePerKg, float impactAngleDeg, float leanDeg, bool wasWheelie, float protection01)
            => Severity01(speedMs, impulsePerKg, impactAngleDeg, leanDeg, wasWheelie, protection01, CrashSeveritySettings.Default);

        public static float Severity01(float speedMs, float impulsePerKg, float impactAngleDeg, float leanDeg, bool wasWheelie, float protection01, in CrashSeveritySettings s)
        {
            float speedTerm = SpeedTerm(speedMs, s);
            float impulseTerm = s.ImpulseFullMs > 0f ? MathUtil.Clamp01(MathUtil.Abs(impulsePerKg) / s.ImpulseFullMs) : 0f;
            float energy = 1f - (1f - speedTerm) * (1f - impulseTerm);

            float cosAngle = MathUtil.Abs(MathUtil.Cos(MathUtil.Clamp(impactAngleDeg, -180f, 180f) * MathUtil.Deg2Rad));
            float angleFactor = MathUtil.Lerp(MathUtil.Clamp01(s.GlancingFactor), 1f, cosAngle);

            float slide = MathUtil.InverseLerp(s.LeanSlideStartDeg, s.LeanSlideFullDeg, MathUtil.Abs(leanDeg));
            float leanFactor = MathUtil.Lerp(1f, MathUtil.Clamp01(s.LeanSlideFactor), slide);

            float wheelieFactor = wasWheelie ? MathUtil.Max(1f, s.WheelieFactor) : 1f;

            float raw = energy * angleFactor * leanFactor * wheelieFactor;
            float protection = 1f - MathUtil.Clamp01(s.MaxProtectionReduction) * MathUtil.Clamp01(protection01);
            return MathUtil.Clamp01(raw * protection);
        }

        // ------------------------------------------------------------------ release decision

        /// <summary>
        /// Decision table, highest priority first: collision (impulse, closing speed into a solid object, or the rider's
        /// own head/torso touching one), loop-out, fall (lean past FallLeanDeg), then with some speed: landing washout
        /// (design §7.6), high-side (rear grip snap while leaned), front washout (front sliding while leaned), extreme
        /// lean (a tyre sliding past ExtremeLeanDeg for ExtremeLeanSlideS), and finally low-side (over the lean limit with
        /// both wheels down for long enough).
        /// </summary>
        public static ReleaseKind ReleaseDecision(in ReleaseInputs i, in ReleaseThresholds t)
        {
            if (i.ImpulsePerKg > t.CollisionImpulsePerKg) return ReleaseKind.Collision;
            if (i.HitSolidObject && i.ClosingSpeedMs > t.CollisionClosingSpeedMs) return ReleaseKind.Collision;
            if (i.RiderContact && i.RiderContactSpeedMs >= t.RiderContactMinSpeedMs) return ReleaseKind.Collision;
            if (i.LoopOut) return ReleaseKind.LoopOut;
            float lean = MathUtil.Abs(i.LeanDeg);
            if (lean > t.FallLeanDeg) return ReleaseKind.Fall;
            if (MathUtil.Abs(i.SpeedMs) >= t.MinSpeedForSlipCrashesMs)
            {
                if (i.LandingWashout) return ReleaseKind.LowSide;
                if (i.RearSlipSnap && lean > t.HighSideLeanDeg) return ReleaseKind.HighSide;
                if (i.FrontWashout && lean > t.FrontSlipLeanDeg) return ReleaseKind.LowSide;
                if (lean > t.ExtremeLeanDeg && i.ExtremeLeanSlideS >= t.ExtremeLeanSlideS && t.ExtremeLeanSlideS > 0f) return ReleaseKind.ExtremeLean;
            }
            if (lean > i.MaxLeanDeg + t.LowSideLeanMarginDeg && i.OverLeanGroundedS > t.LowSideGroundedS) return ReleaseKind.LowSide;
            return ReleaseKind.None;
        }

        public static ReleaseKind ReleaseDecision(in ReleaseInputs i) => ReleaseDecision(in i, ReleaseThresholds.Default);

        /// <summary>Maps a release kind onto the shared CrashCause (None maps to Fall; callers never ask for None).</summary>
        public static CrashCause ToCrashCause(ReleaseKind kind)
        {
            switch (kind)
            {
                case ReleaseKind.LowSide: return CrashCause.LowSide;
                case ReleaseKind.HighSide: return CrashCause.HighSide;
                case ReleaseKind.Collision: return CrashCause.Collision;
                case ReleaseKind.LoopOut: return CrashCause.LoopOut;
                case ReleaseKind.ExtremeLean: return CrashCause.ExtremeLean;
                default: return CrashCause.Fall;
            }
        }

        // ------------------------------------------------------------------ ragdoll launch

        /// <summary>
        /// World-space launch for the ragdoll. 'velocity' is the bike's velocity just before the crash; forward/up/right
        /// are the bike's world axes (unit); leanDeg + = right (Core sign). The result is a true world-space angular
        /// velocity in the caller's LEFT-HANDED frame (Unity: x right, y up, z forward), usable as Rigidbody.angularVelocity
        /// without any sign conversion: a point at radius r moves with ω × r, so a positive rate about 'right' tumbles the
        /// rider forward (head over the bars) and a positive rate about 'forward' rolls the rider to the LEFT. A roll to
        /// the right (into a right lean) is therefore −forward. (Core's scalar lean/roll sign, + = right, is the opposite
        /// of the vector's forward component; the BikeTumble kick below is in those scalar signs.)
        /// </summary>
        public static RagdollLaunch RagdollImpulse(float severity, PhysicsVec3 velocity, PhysicsVec3 forward, PhysicsVec3 up, PhysicsVec3 right, float leanDeg, CrashCause cause)
            => RagdollImpulse(severity, velocity, forward, up, right, leanDeg, cause, RagdollImpulseSettings.Default);

        public static RagdollLaunch RagdollImpulse(float severity, PhysicsVec3 velocity, PhysicsVec3 forward, PhysicsVec3 up, PhysicsVec3 right, float leanDeg, CrashCause cause, in RagdollImpulseSettings s)
        {
            float sev = MathUtil.Clamp01(severity);
            float leanSign = MathUtil.Abs(leanDeg) < 1f ? 1f : MathUtil.Sign(leanDeg);
            PhysicsVec3 intoLean = right * leanSign;
            RagdollLaunch r;
            switch (cause)
            {
                case CrashCause.HighSide:
                    r.Velocity = velocity * s.HighSideKeep
                               + up * (s.HighSideUp + s.HighSideUpPerSev * sev)
                               + forward * (s.HighSideForward + s.HighSideForwardPerSev * sev)
                               - intoLean * (s.HighSideOutward + s.HighSideOutwardPerSev * sev);
                    r.AngularVelocity = forward * (leanSign * (s.HighSideRoll + s.HighSideRollPerSev * sev));     // rolls away from the lean, over the bike
                    break;
                case CrashCause.Collision:
                    r.Velocity = velocity * (s.CollisionKeep + s.CollisionKeepPerSev * sev)
                               + up * (s.CollisionUp + s.CollisionUpPerSev * sev)
                               + forward * (s.CollisionForward + s.CollisionForwardPerSev * sev);
                    r.AngularVelocity = right * (s.CollisionTumble + s.CollisionTumblePerSev * sev);
                    break;
                case CrashCause.LoopOut:
                    r.Velocity = velocity * s.LoopOutKeep
                               - forward * (s.LoopOutBackward + s.LoopOutBackwardPerSev * sev)
                               + up * (s.LoopOutUp + s.LoopOutUpPerSev * sev);
                    r.AngularVelocity = right * (-(s.LoopOutTumble + s.LoopOutTumblePerSev * sev));
                    break;
                case CrashCause.Fall:
                    r.Velocity = velocity * s.FallKeep
                               + intoLean * (s.FallIntoLean + s.FallIntoLeanPerSev * sev)
                               + up * s.FallUp;
                    r.AngularVelocity = forward * (-leanSign * (s.FallRoll + s.FallRollPerSev * sev));           // rolls with the lean
                    break;
                default:   // LowSide and ExtremeLean: slide along the velocity, low, drifting into the lean
                    r.Velocity = velocity * s.LowSideKeep
                               + up * (s.LowSideUp + s.LowSideUpPerSev * sev)
                               + intoLean * (s.LowSideIntoLean + s.LowSideIntoLeanPerSev * sev);
                    r.AngularVelocity = forward * (-leanSign * (s.LowSideRoll + s.LowSideRollPerSev * sev));     // rolls with the lean, into the slide
                    break;
            }
            return r;
        }

        // ------------------------------------------------------------------ bike tumble

        /// <summary>
        /// Angular velocity change for the bike at the moment of the crash: a loop-out keeps rotating backwards,
        /// a high-side flips the bike about its forward axis to the outside of the corner, a low-side rolls it further
        /// into the lean and spins the rear round, a collision pitches it nose-down over the obstacle.
        /// </summary>
        public static BikeTumble BikeTumbleKick(CrashCause cause, float severity, float leanDeg)
            => BikeTumbleKick(cause, severity, leanDeg, BikeTumbleSettings.Default);

        public static BikeTumble BikeTumbleKick(CrashCause cause, float severity, float leanDeg, in BikeTumbleSettings s)
        {
            float sev = MathUtil.Clamp01(severity);
            float leanSign = MathUtil.Abs(leanDeg) < 1f ? 1f : MathUtil.Sign(leanDeg);
            BikeTumble k = default;
            switch (cause)
            {
                case CrashCause.LoopOut:
                    k.PitchRadS = s.LoopOutPitch + s.LoopOutPitchPerSev * sev;
                    k.RollRadS = leanSign * (s.LoopOutRoll + s.LoopOutRollPerSev * sev);
                    break;
                case CrashCause.HighSide:
                    k.RollRadS = -leanSign * (s.HighSideRoll + s.HighSideRollPerSev * sev);
                    k.YawRadS = leanSign * s.HighSideYaw;
                    break;
                case CrashCause.Collision:
                    k.PitchRadS = -(s.CollisionPitch + s.CollisionPitchPerSev * sev);
                    k.RollRadS = leanSign * (s.CollisionRoll + s.CollisionRollPerSev * sev);
                    k.YawRadS = leanSign * s.CollisionYaw;
                    break;
                case CrashCause.Fall:
                    k.RollRadS = leanSign * (s.FallRoll + s.FallRollPerSev * sev);
                    break;
                default:   // LowSide, ExtremeLean
                    k.RollRadS = leanSign * (s.LowSideRoll + s.LowSideRollPerSev * sev);
                    k.YawRadS = -leanSign * (s.LowSideYaw + s.LowSideYawPerSev * sev);
                    break;
            }
            return k;
        }
    }
}

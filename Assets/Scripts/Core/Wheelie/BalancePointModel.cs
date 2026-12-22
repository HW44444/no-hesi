namespace NoHesi.Core
{
    /// <summary>
    /// Describes (never produces) the wheelie: where the combined centre of mass sits relative to the rear
    /// contact patch for a given rider position, the pitch angle at which it is vertically above the patch
    /// (the balance point), and the moments that act about the patch at any pitch. The HUD indicator,
    /// the assist, the loop-out detector and the scoring all reason with this model; the Rigidbody does
    /// the real work.
    ///
    /// Frame: pivot P = rear contact patch. In the bike's own frame the CoM is 'a' metres ahead of P and
    /// 'h' metres above it. 'h' is the height with the whole weight on the rear wheel: the spec's static height
    /// minus what the rear spring gives under the extra load (WheelieRearSquatM), because that is the geometry the
    /// Rigidbody really has once the front is up. With the bike rotated nose-up by theta about P:
    ///   x(theta) = a·cos(theta) − h·sin(theta) = d·sin(theta_b − theta)   (forward distance of the CoM from P)
    ///   y(theta) = a·sin(theta) + h·cos(theta) = d·cos(theta_b − theta)   (height of the CoM above P)
    /// with d = sqrt(a² + h²) and the balance angle tan(theta_b) = a / h.
    /// Moments (positive nose-up):
    ///   gravity    −m·g·x(theta)                     restoring below theta_b, tipping beyond it
    ///   drive      +F_drive·y(theta)                  the rear tyre pushes the pivot forward, below the CoM
    ///   rear brake −F_rb·y(theta)                     the tyre pulls the pivot back; F_rb capped by brake and grip
    ///   aero       +D·c_aero·cos(theta)               drag acting c_aero above the CoM
    ///   damping    −c·thetaDot                        the Rigidbody's angular drag
    /// Not modelled: the design's transient rider-motion moment (M_rider_rate, §7.2). The rider's weight shift acts only
    /// through the position of the CoM, exactly as the Rigidbody applies it (see Docs/areas/Wheelie.md §5).
    /// All units SI; angles in the public API are degrees.
    /// </summary>
    public sealed class BalancePointModel
    {
        public struct Settings
        {
            /// <summary>Multiplier on the rider's fore/aft and height range (on top of spec.wheelieEase).</summary>
            public float RiderRangeScale;
            /// <summary>How much of the predicted rear-suspension squat in a wheelie lowers the described CoM (1 = the linear
            /// spring estimate (weight − static rear load) / rearSpringN, 0 = rigid suspension, the design's bare geometry).</summary>
            public float RearSquatScale;
            /// <summary>Extra nose-up moment at full throttle per unit of (wheelieEase − 1), as a fraction of m·g·a0. Fades out with pitch so it only helps (or hinders) the initial lift.</summary>
            public float LiftBiasFraction;
            /// <summary>Pitch (deg) at which the lift bias has faded to zero.</summary>
            public float LiftBiasFadeAngleDeg;
            /// <summary>Pitch inertia about the CoM for a 275 kg bike+rider (kg·m²), scaled by the spec's total mass. Matches the builder's rigidbody inertia.</summary>
            public float PitchInertiaPer275Kg;
            /// <summary>Pitch damping moment per rad/s (Nm·s). The Rigidbody's angular drag is 0.05/s × inertia.</summary>
            public float PitchDampingNmPerRadS;
            /// <summary>Air density (kg/m³) for the aerodynamic moment.</summary>
            public float AirDensity;
            /// <summary>Height of the aerodynamic centre above the CoM along the bike's up axis (m).</summary>
            public float AeroCentreAboveComM;
            /// <summary>Gameplay scale on the described rear-brake moment (1 = physical).</summary>
            public float RearBrakeAuthority;
            /// <summary>A wheelie is still recoverable while pitch is below balance + this (deg)...</summary>
            public float RecoverableMarginDeg;
            /// <summary>...and the nose-up pitch rate is below this (deg/s).</summary>
            public float RecoverableRateLimitDegS;
            /// <summary>Absolute pitch (deg) that is always a loop-out regardless of the balance point (design: 75).</summary>
            public float LoopOutHardAngleDeg;
            /// <summary>Call the loop-out as soon as the moment balance says the full rear brake can no longer reverse the
            /// nose-up rotation (the bike physically loops whatever the rider does).</summary>
            public bool LoopOutWhenBrakeCannotRecover;
            /// <summary>Lower clamp on the CoM distance ahead of the rear contact patch (m).</summary>
            public float MinCgFromRearM;
            /// <summary>Lower clamp on the CoM height above the contact patch (m).</summary>
            public float MinCgHeightM;

            public static Settings Default => new Settings
            {
                RiderRangeScale = 1f,
                RearSquatScale = 1f,
                LiftBiasFraction = 0.35f,
                LiftBiasFadeAngleDeg = 10f,
                PitchInertiaPer275Kg = 60f,
                PitchDampingNmPerRadS = 3f,
                AirDensity = 1.2f,
                AeroCentreAboveComM = 0.1f,
                RearBrakeAuthority = 1f,
                RecoverableMarginDeg = 8f,
                RecoverableRateLimitDegS = 60f,
                LoopOutHardAngleDeg = 75f,
                LoopOutWhenBrakeCannotRecover = true,
                MinCgFromRearM = 0.1f,
                MinCgHeightM = 0.2f,
            };
        }

        readonly BikeSpec spec;
        readonly TireModel tyre;
        Settings cfg;

        public BalancePointModel(BikeSpec spec) : this(spec, Settings.Default) { }
        public BalancePointModel(BikeSpec spec, Settings settings)
        {
            this.spec = spec ?? new BikeSpec();
            tyre = new TireModel(this.spec);
            cfg = settings;
        }

        public Settings Config { get => cfg; set => cfg = value; }
        public BikeSpec Spec => spec;
        /// <summary>How the rider's tuck follows the speed and the weight input (the drag term). The WheelieSystem hands over the
        /// controller's own settings, so both see the same drag.</summary>
        public WeightTransferModel.Settings Posture { get; set; } = WeightTransferModel.Settings.Default;

        // ------------------------------------------------------------------ geometry

        public float MassKg => MathUtil.Max(1f, spec.TotalMassKg);
        public float WeightN => MassKg * MathUtil.Gravity;
        /// <summary>spec.wheelieEase, floored so a zero in data cannot remove the rider's range.</summary>
        public float Ease => MathUtil.Max(0.1f, spec.wheelieEase);
        /// <summary>Neutral CoM distance ahead of the rear contact patch (m).</summary>
        public float NeutralCgFromRearM => MathUtil.Clamp01(spec.cgRearFraction) * MathUtil.Max(0.5f, spec.wheelbaseM);
        /// <summary>Neutral CoM height above the ground (m).</summary>
        public float NeutralCgHeightM => MathUtil.Max(cfg.MinCgHeightM, spec.cgHeightM);
        /// <summary>m·g·h for the neutral geometry: the natural unit for pitch moments.</summary>
        public float MghNm => WeightN * NeutralCgHeightM;
        /// <summary>How far back the rider can move the CoM from neutral (m), after the ease and range scaling.</summary>
        public float RiderShiftRangeM => MathUtil.Max(0f, spec.riderWeightShiftM) * Ease * MathUtil.Max(0f, cfg.RiderRangeScale);
        /// <summary>How far forward the rider can move the CoM from neutral (m), after the ease and range scaling. The tank
        /// and the bars stop the rider sooner than the seat does (design §6.4); a spec without its own forward range uses
        /// the rearward one.</summary>
        public float RiderShiftForwardRangeM => spec.riderWeightShiftForwardM > 0f
            ? spec.riderWeightShiftForwardM * Ease * MathUtil.Max(0f, cfg.RiderRangeScale)
            : RiderShiftRangeM;
        /// <summary>How far the rider can lower the CoM when fully back (m), after the ease and range scaling.</summary>
        public float RiderShiftHeightRangeM => MathUtil.Max(0f, spec.riderWeightShiftHeightM) * Ease * MathUtil.Max(0f, cfg.RiderRangeScale);

        /// <summary>CoM displacement commanded by a rider-weight input (−1 back .. +1 forward): forward (+z) and
        /// down (−y, only when leaning back and tucking). This is the offset handed to MotorcycleController.ApplyRiderOffset.</summary>
        public void RiderOffset(float riderWeight, out float offsetY, out float offsetZ)
        {
            riderWeight = MathUtil.Clamp(riderWeight, -1f, 1f);
            offsetZ = (riderWeight >= 0f ? RiderShiftForwardRangeM : RiderShiftRangeM) * riderWeight;
            offsetY = -RiderShiftHeightRangeM * MathUtil.Clamp01(-riderWeight);
        }

        /// <summary>CoM distance ahead of the rear contact patch for a rider position (m), clamped to the wheelbase.</summary>
        public float CgFromRearM(float riderWeight)
        {
            RiderOffset(riderWeight, out _, out float z);
            float wb = MathUtil.Max(0.5f, spec.wheelbaseM);
            return MathUtil.Clamp(NeutralCgFromRearM + z, MathUtil.Max(0.01f, cfg.MinCgFromRearM), 0.95f * wb);
        }

        /// <summary>CoM height above the ground for a rider position with the bike at its static sag (m): the spec's
        /// geometry, and the height the lift threshold is computed with.</summary>
        public float CgHeightM(float riderWeight)
        {
            RiderOffset(riderWeight, out float y, out _);
            return MathUtil.Max(cfg.MinCgHeightM, spec.cgHeightM + y);
        }

        /// <summary>Load on the rear wheel at rest with a neutral rider (N): what the builder sets the static sag for.</summary>
        public float StaticRearLoadN => WeightN * (1f - MathUtil.Clamp01(spec.cgRearFraction));
        /// <summary>Rear suspension sag at rest (m), by the builder's rule (load / spring, at most 80 % of the travel).</summary>
        public float StaticRearSagM => MathUtil.Clamp(StaticRearLoadN / MathUtil.Max(1000f, spec.rearSpringN), 0f, 0.8f * MathUtil.Max(0f, spec.rearTravelM));
        /// <summary>How much further the rear suspension compresses once the front is up and the rear carries the whole
        /// weight (m): (weight − static rear load) / spring, limited by the travel that is left, times RearSquatScale.
        /// The rear contact patch moves this much closer to the CoM, which raises the balance angle by about a degree.</summary>
        public float WheelieRearSquatM
        {
            get
            {
                float scale = MathUtil.Max(0f, cfg.RearSquatScale);
                if (scale <= 0f) return 0f;
                float extra = (WeightN - StaticRearLoadN) / MathUtil.Max(1000f, spec.rearSpringN);
                float left = MathUtil.Max(0f, spec.rearTravelM) - StaticRearSagM;
                return scale * MathUtil.Clamp(extra, 0f, MathUtil.Max(0f, left));
            }
        }

        /// <summary>CoM height above the rear contact patch in a wheelie (m): the static height less the rear squat. Every
        /// pitch-dependent quantity (balance angle, x(θ), y(θ), the moments) uses this height.</summary>
        public float WheelieCgHeightM(float riderWeight) => MathUtil.Max(cfg.MinCgHeightM, CgHeightM(riderWeight) - WheelieRearSquatM);

        /// <summary>Straight-line distance from the contact patch to the CoM in a wheelie (m).</summary>
        public float ComDistanceM(float riderWeight)
        {
            float a = CgFromRearM(riderWeight), h = WheelieCgHeightM(riderWeight);
            return MathUtil.Sqrt(a * a + h * h);
        }

        /// <summary>Seconds the rider needs to cross the whole back-to-front range on this bike: the base time divided by
        /// spec.wheelieControlAuthority (roomier ergonomics let the rider correct with body weight faster).</summary>
        public float RiderShiftTimeS(float baseTimeS) => MathUtil.Max(0.02f, baseTimeS) / MathUtil.Clamp(spec.wheelieControlAuthority, 0.25f, 4f);

        /// <summary>The pitch at which the CoM is vertically above the rear contact patch: atan2(a, h).</summary>
        public static float BalanceAngleFromGeometryDeg(float cgFromRearM, float cgHeightM)
            => MathUtil.Atan2(MathUtil.Max(0f, cgFromRearM), MathUtil.Max(1e-3f, cgHeightM)) * MathUtil.Rad2Deg;

        /// <summary>The balance angle of the bike in a wheelie: atan2(a, h) with h = WheelieCgHeightM.</summary>
        public float BalanceAngleRad(float riderWeight) => MathUtil.Atan2(CgFromRearM(riderWeight), WheelieCgHeightM(riderWeight));
        public float BalanceAngleDeg(float riderWeight) => BalanceAngleRad(riderWeight) * MathUtil.Rad2Deg;

        /// <summary>Balance angle minus pitch; negative once the CoM is behind the contact patch.</summary>
        public float MarginDeg(float pitchDeg, float riderWeight) => BalanceAngleDeg(riderWeight) - pitchDeg;

        /// <summary>Forward distance of the CoM from the pivot at a pitch (m): d·sin(theta_b − theta).</summary>
        public float HorizontalOffsetM(float pitchDeg, float riderWeight)
        {
            float t = pitchDeg * MathUtil.Deg2Rad;
            return CgFromRearM(riderWeight) * MathUtil.Cos(t) - WheelieCgHeightM(riderWeight) * MathUtil.Sin(t);
        }

        /// <summary>Height of the CoM above the pivot at a pitch (m): d·cos(theta_b − theta).</summary>
        public float HeightAbovePivotM(float pitchDeg, float riderWeight)
        {
            float t = pitchDeg * MathUtil.Deg2Rad;
            return CgFromRearM(riderWeight) * MathUtil.Sin(t) + WheelieCgHeightM(riderWeight) * MathUtil.Cos(t);
        }

        /// <summary>Forward acceleration (m/s²) at which the front wheel unloads completely: g·a/h with the static
        /// geometry (design §7.2; both wheels are still on the ground, so the bike sits at its static sag).</summary>
        public float LiftAccelMs2(float riderWeight) => MathUtil.Gravity * CgFromRearM(riderWeight) / CgHeightM(riderWeight);
        public float LiftAccelG(float riderWeight) => CgFromRearM(riderWeight) / CgHeightM(riderWeight);
        /// <summary>Rear-tyre force (N) needed to unload the front wheel: m·g·a/h.</summary>
        public float LiftForceN(float riderWeight) => MassKg * LiftAccelMs2(riderWeight);

        /// <summary>Pitch inertia about the contact patch: I_cm + m·d² (kg·m²).</summary>
        public float PitchInertiaAboutPivot(float riderWeight)
        {
            float d = ComDistanceM(riderWeight);
            float icm = MathUtil.Max(1f, cfg.PitchInertiaPer275Kg) * MassKg / 275f;
            return icm + MassKg * d * d;
        }

        /// <summary>The most longitudinal force the warm rear tyre can transmit on a dry road with the whole weight on it (N): the tyre
        /// model's own grip at that load, load sensitivity included. A cold tyre has up to 15 % less, a wet one a third less.</summary>
        public float MaxTractionForceN => tyre.RearGripCarryingAll() * WeightN;
        /// <summary>Rear-brake force at the contact patch (N) that the brake can produce, limited by grip.</summary>
        public float MaxRearBrakeForceN => MathUtil.Min(MathUtil.Max(0f, spec.rearBrakeTorqueNm) / MathUtil.Max(0.05f, spec.wheelRadiusM), MaxTractionForceN);
        /// <summary>Largest nose-down brake moment at a pitch (Nm, positive magnitude).</summary>
        public float MaxRearBrakeMomentNm(float pitchDeg, float riderWeight)
            => MaxRearBrakeForceN * MathUtil.Max(0f, HeightAbovePivotM(pitchDeg, riderWeight)) * MathUtil.Max(0f, cfg.RearBrakeAuthority);

        // ------------------------------------------------------------------ moments (positive nose-up)

        public float GravityMomentNm(float pitchDeg, float riderWeight) => -WeightN * HorizontalOffsetM(pitchDeg, riderWeight);

        public float DriveMomentNm(float pitchDeg, float driveForceN, float riderWeight)
            => MathUtil.Max(0f, driveForceN) * HeightAbovePivotM(pitchDeg, riderWeight);

        public float RearBrakeMomentNm(float pitchDeg, float rearBrakeForceN, float riderWeight)
        {
            float f = MathUtil.Clamp(rearBrakeForceN, 0f, MaxRearBrakeForceN);
            return -f * MathUtil.Max(0f, HeightAbovePivotM(pitchDeg, riderWeight)) * MathUtil.Max(0f, cfg.RearBrakeAuthority);
        }

        public float DragForceN(float speedMs, float riderWeight)
        {
            float cda = MathUtil.Lerp(spec.dragCdAUpright, spec.dragCdA, WeightTransferModel.TuckFraction(Posture, speedMs, riderWeight));
            return 0.5f * MathUtil.Max(0f, cfg.AirDensity) * MathUtil.Max(0f, cda) * speedMs * speedMs;
        }

        /// <summary>Drag acting above the CoM lifts the nose; the lever shortens as the bike pitches up.</summary>
        public float AeroMomentNm(float pitchDeg, float speedMs, float riderWeight)
            => DragForceN(speedMs, riderWeight) * cfg.AeroCentreAboveComM * MathUtil.Cos(pitchDeg * MathUtil.Deg2Rad);

        public float DampingMomentNm(float pitchRateDegS) => -MathUtil.Max(0f, cfg.PitchDampingNmPerRadS) * pitchRateDegS * MathUtil.Deg2Rad;

        /// <summary>Sum of every moment about the rear contact patch (Nm, positive nose-up).</summary>
        public float NetMomentNm(float pitchDeg, float pitchRateDegS, float driveForceN, float rearBrakeForceN, float speedMs, float riderWeight)
            => GravityMomentNm(pitchDeg, riderWeight)
             + DriveMomentNm(pitchDeg, driveForceN, riderWeight)
             + RearBrakeMomentNm(pitchDeg, rearBrakeForceN, riderWeight)
             + AeroMomentNm(pitchDeg, speedMs, riderWeight)
             + DampingMomentNm(pitchRateDegS);

        /// <summary>Pitch acceleration (deg/s²) from the net moment and the inertia about the pivot.</summary>
        public float PitchAccelDegS2(float pitchDeg, float pitchRateDegS, float driveForceN, float rearBrakeForceN, float speedMs, float riderWeight)
            => NetMomentNm(pitchDeg, pitchRateDegS, driveForceN, rearBrakeForceN, speedMs, riderWeight) / PitchInertiaAboutPivot(riderWeight) * MathUtil.Rad2Deg;

        /// <summary>Rear-tyre force (N) that holds the bike steady at a pitch: (m·g·x − M_aero)/y. Negative when gravity
        /// alone tips the nose up (past the balance point), i.e. the rider needs brake, not throttle.</summary>
        public float RequiredDriveForceToHold(float pitchDeg, float riderWeight, float speedMs = 0f)
        {
            float y = MathUtil.Max(0.05f, HeightAbovePivotM(pitchDeg, riderWeight));
            return (WeightN * HorizontalOffsetM(pitchDeg, riderWeight) - AeroMomentNm(pitchDeg, speedMs, riderWeight)) / y;
        }

        /// <summary>Required drive force as a fraction of what the rear tyre can transmit (1 = at the grip limit).</summary>
        public float RequiredDriveFractionOfTraction(float pitchDeg, float riderWeight, float speedMs = 0f)
            => RequiredDriveForceToHold(pitchDeg, riderWeight, speedMs) / MaxTractionForceN;

        // ------------------------------------------------------------------ stability

        /// <summary>True while the bike can still be brought back comfortably with the rear brake: pitch below balance + margin
        /// and the nose-up rate below the limit (the HUD's amber zone; the detector's timed rule is wider).</summary>
        public bool IsRecoverable(float pitchDeg, float pitchRateDegS, float riderWeight)
        {
            float balance = BalanceAngleDeg(riderWeight);
            return pitchDeg < balance + cfg.RecoverableMarginDeg && pitchRateDegS < cfg.RecoverableRateLimitDegS;
        }

        /// <summary>Net moment (Nm, + nose up) with the throttle closed and the rear brake at its grip-limited maximum: the
        /// best the rider can do. Positive means even the full brake cannot stop the rotation accelerating nose-up.</summary>
        public float NetMomentWithFullBrakeNm(float pitchDeg, float pitchRateDegS, float speedMs, float riderWeight)
            => NetMomentNm(pitchDeg, pitchRateDegS, 0f, MaxRearBrakeForceN, speedMs, riderWeight);

        /// <summary>True while the full rear brake still produces a nose-down net moment at this pitch (the wheelie is physically recoverable).</summary>
        public bool CanRearBrakeRecover(float pitchDeg, float pitchRateDegS, float riderWeight, float speedMs = 0f)
            => NetMomentWithFullBrakeNm(pitchDeg, pitchRateDegS, speedMs, riderWeight) <= 0f;

        /// <summary>Instantaneous, unrecoverable loop-out: pitch past the hard angle, or (when enabled) the moment balance says
        /// the full rear brake can no longer reverse a nose-up rotation. The timed design rule (balance + 12° with a nose-up
        /// rate for 0.2 s) lives in LoopOutDetector.</summary>
        public bool IsLoopOut(float pitchDeg, float pitchRateDegS, float riderWeight)
        {
            if (pitchDeg > cfg.LoopOutHardAngleDeg) return true;
            if (!cfg.LoopOutWhenBrakeCannotRecover) return false;
            return pitchRateDegS >= 0f && !CanRearBrakeRecover(pitchDeg, pitchRateDegS, riderWeight);
        }

        /// <summary>Nose-up moment (Nm) that makes a bike with wheelieEase above 1 lift more readily (and one below 1 less):
        /// (ease − 1)·LiftBiasFraction·m·g·a0·throttle, fading to zero by LiftBiasFadeAngleDeg so it can never hold a wheelie.</summary>
        public float LiftBiasMomentNm(float throttle, float pitchDeg)
        {
            float bias = Ease - 1f;
            if (MathUtil.Abs(bias) < 1e-4f) return 0f;
            float fade = 1f - MathUtil.Clamp01(pitchDeg / MathUtil.Max(0.5f, cfg.LiftBiasFadeAngleDeg));
            return bias * MathUtil.Max(0f, cfg.LiftBiasFraction) * WeightN * NeutralCgFromRearM * MathUtil.Clamp01(throttle) * fade;
        }

        // ------------------------------------------------------------------ integration (tests, estimates)

        /// <summary>Advances the single-degree-of-freedom moment equation one step (semi-implicit Euler). Used by the
        /// EditMode tests to check the directions of every term and by estimators; the game uses the Rigidbody.</summary>
        public void Step(ref float pitchDeg, ref float pitchRateDegS, float driveForceN, float rearBrakeForceN, float speedMs, float riderWeight, float dt)
        {
            if (dt <= 0f) return;
            float accel = PitchAccelDegS2(pitchDeg, pitchRateDegS, driveForceN, rearBrakeForceN, speedMs, riderWeight);
            pitchRateDegS += accel * dt;
            pitchDeg += pitchRateDegS * dt;
        }
    }
}

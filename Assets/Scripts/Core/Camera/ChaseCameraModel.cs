namespace NoHesi.Core
{
    /// <summary>Tunables of the chase camera. Mirrored 1:1 by the Runtime inspector block (ChaseCameraTuning).</summary>
    public struct ChaseCameraSettings
    {
        // Offset from the bike (metres)
        public float BaseDistanceM;          // behind the bike at rest
        public float DistanceGainAtSpeedM;   // extra distance at SpeedRefMs (grows slightly with speed)
        public float BaseHeightM;            // above the bike origin at rest
        public float HeightDropAtSpeedM;     // lowered by this much at SpeedRefMs
        public float SpeedRefMs;             // speed at which the speed-driven offsets and FOV saturate
        // Field of view
        public float FovMinDeg;
        public float FovMaxDeg;
        // Lean follow
        public float LeanFollow;             // camera roll as a fraction of the bike lean (0.35)
        public float RollDampLambda;         // 1/s exponential smoothing of the roll
        public float LookYawPerLeanDeg;      // look yaw into the corner per degree of lean
        public float MaxLookYawDeg;          // cap of that yaw (design: 6°)
        // Look target
        public float LookHeightM;            // look point above the bike origin
        public float LookAheadS;             // look-ahead = velocity × this
        public float LookAheadMaxM;
        // Follow spring
        public float OmegaAtRest;            // rad/s natural frequency at 0 m/s
        public float OmegaPerSpeed;          // extra rad/s per m/s (speed-scaled stiffness)
        public float VelocityFeedForward;    // 0..1 of the bike velocity carried directly (1 = no speed lag at all)
        // Acceleration lag (conveys thrust)
        public float LagPerAccelM;           // metres of extra distance per m/s² of longitudinal acceleration
        public float LagMaxAccelM;           // cap when accelerating (+ distance)
        public float LagMaxBrakeM;           // cap when braking (− distance, camera comes closer)
        public float LagDampLambda;          // 1/s smoothing of the lag
        // Wheelie reaction
        public float WheeliePitchFollow;     // look target pitches up by this fraction of the bike pitch
        public float WheeliePullBackM;       // extra distance at WheelieRefPitchDeg
        public float WheelieHeightRaiseM;    // extra height at WheelieRefPitchDeg
        public float WheelieRefPitchDeg;     // pitch at which the wheelie reaction saturates

        public static ChaseCameraSettings Default => new ChaseCameraSettings
        {
            BaseDistanceM = 2.6f, DistanceGainAtSpeedM = 0.7f, BaseHeightM = 1.05f, HeightDropAtSpeedM = 0.25f, SpeedRefMs = 70f,
            FovMinDeg = 60f, FovMaxDeg = 78f,
            LeanFollow = 0.35f, RollDampLambda = 10f, LookYawPerLeanDeg = 0.15f, MaxLookYawDeg = 6f,
            LookHeightM = 0.7f, LookAheadS = 0.08f, LookAheadMaxM = 4f,
            OmegaAtRest = 10f, OmegaPerSpeed = 0.8f, VelocityFeedForward = 0.85f,
            LagPerAccelM = 0.06f, LagMaxAccelM = 0.6f, LagMaxBrakeM = 0.3f, LagDampLambda = 6f,
            WheeliePitchFollow = 0.4f, WheeliePullBackM = 0.6f, WheelieHeightRaiseM = 0.25f, WheelieRefPitchDeg = 45f,
        };
    }

    /// <summary>What the chase camera needs from the bike each frame. World space, SI, telemetry sign conventions.</summary>
    public struct ChaseCameraInput
    {
        public CamVec3 BikePosition;   // bike origin (ground point at mid-wheelbase)
        public CamVec3 BikeForward;    // bike forward axis (may be pitched/rolled)
        public CamVec3 Velocity;       // m/s
        public float SpeedMs;          // signed ground speed
        public float LeanDeg;          // + right
        public float PitchDeg;         // + nose up
        public float LongAccelMs2;     // + accelerating
        public float Dt;
    }

    /// <summary>A camera pose: where to be, where to look, how much to roll about the view axis, and the FOV.</summary>
    public struct CameraPose
    {
        public CamVec3 Position;
        public CamVec3 LookTarget;
        public float RollDeg;          // + = right (telemetry sign); Runtime negates for Unity's Z axis
        public float FovDeg;
    }

    /// <summary>
    /// Third-person chase camera: a speed-dependent offset behind and above the bike, followed by a
    /// critically damped spring whose stiffness grows with speed (so the lag stays below 0.4 m at 80 m/s),
    /// with most of the bike velocity fed forward, an acceleration lag to convey thrust, 35 % lean roll,
    /// look-ahead along the velocity and a wheelie reaction (pitches up, pulls back and rises as the nose lifts).
    /// Deterministic and allocation-free; one instance per camera.
    /// </summary>
    public sealed class ChaseCameraModel
    {
        ChaseCameraSettings s;
        CamVec3 position, velocity;
        CamVec3 heading = CamVec3.Forward;
        float roll;
        float accelLag;
        bool initialised;

        public ChaseCameraModel() : this(ChaseCameraSettings.Default) { }
        public ChaseCameraModel(ChaseCameraSettings settings) { s = settings; }

        public ChaseCameraSettings Settings { get => s; set => s = value; }
        public CamVec3 Position => position;
        public CamVec3 Heading => heading;
        public float RollDeg => roll;
        public float AccelLagM => accelLag;
        public bool Initialised => initialised;

        /// <summary>Forgets the follow state; the next Step snaps to the ideal pose.</summary>
        public void Reset() { initialised = false; velocity = CamVec3.Zero; roll = 0f; accelLag = 0f; }

        /// <summary>Snaps the follow state to a given camera position (e.g. when leaving the crash view).</summary>
        public void SnapTo(CamVec3 worldPosition) { position = worldPosition; velocity = CamVec3.Zero; initialised = true; }

        public float Speed01(float speedMs) => s.SpeedRefMs <= 0f ? 1f : MathUtil.Clamp01(MathUtil.Abs(speedMs) / s.SpeedRefMs);
        public float Wheelie01(float pitchDeg) => s.WheelieRefPitchDeg <= 0f ? 0f : MathUtil.Clamp01(pitchDeg / s.WheelieRefPitchDeg);

        /// <summary>Distance behind the bike for a speed / pitch / smoothed lag (metres).</summary>
        public float DesiredDistance(float speedMs, float pitchDeg, float lagM) =>
            s.BaseDistanceM + s.DistanceGainAtSpeedM * Speed01(speedMs) + s.WheeliePullBackM * Wheelie01(pitchDeg) + lagM;

        /// <summary>Height above the bike origin for a speed / pitch (metres).</summary>
        public float DesiredHeight(float speedMs, float pitchDeg) =>
            s.BaseHeightM - s.HeightDropAtSpeedM * Speed01(speedMs) + s.WheelieHeightRaiseM * Wheelie01(pitchDeg);

        public float Fov(float speedMs) => CameraRigMath.FovBySpeed(speedMs, s.FovMinDeg, s.FovMaxDeg, s.SpeedRefMs);

        /// <summary>Spring natural frequency at a speed (rad/s).</summary>
        public float Omega(float speedMs) => MathUtil.Max(0.01f, s.OmegaAtRest + s.OmegaPerSpeed * MathUtil.Abs(speedMs));

        /// <summary>Worst-case steady-state lag at a speed with the configured feed-forward (metres).</summary>
        public float SteadyStateLag(float speedMs) =>
            CriticallyDampedSpring.SteadyStateLag(MathUtil.Abs(speedMs) * (1f - MathUtil.Clamp01(s.VelocityFeedForward)), Omega(speedMs));

        /// <summary>The ideal (unsmoothed) camera position for an input, before the spring.</summary>
        public CamVec3 IdealPosition(in ChaseCameraInput input, float lagM)
        {
            var h = input.BikeForward.HorizontalOr(heading);
            float d = DesiredDistance(input.SpeedMs, input.PitchDeg, lagM);
            float hgt = DesiredHeight(input.SpeedMs, input.PitchDeg);
            return input.BikePosition - h * d + CamVec3.Up * hgt;
        }

        public CameraPose Step(in ChaseCameraInput input)
        {
            float dt = MathUtil.Max(0f, input.Dt);
            heading = input.BikeForward.HorizontalOr(heading);

            // Acceleration lag (smoothed so gear shifts do not kick the camera).
            float lagTarget = MathUtil.Clamp(input.LongAccelMs2 * s.LagPerAccelM, -MathUtil.Abs(s.LagMaxBrakeM), MathUtil.Abs(s.LagMaxAccelM));
            accelLag = MathUtil.Damp(accelLag, lagTarget, s.LagDampLambda, dt);

            CamVec3 ideal = IdealPosition(input, accelLag);

            if (!initialised || dt <= 0f)
            {
                position = ideal;
                velocity = CamVec3.Zero;
                initialised = true;
            }
            else
            {
                // Carry the camera with the bike, then let the spring close the remaining error.
                float ff = MathUtil.Clamp01(s.VelocityFeedForward);
                position += input.Velocity * (ff * dt);
                CriticallyDampedSpring.Step(ref position, ref velocity, ideal, Omega(input.SpeedMs), dt);
            }

            // Roll follows a fraction of the lean.
            float rollTarget = CameraRigMath.ChaseRollDeg(input.LeanDeg, s.LeanFollow);
            roll = dt > 0f ? MathUtil.Damp(roll, rollTarget, s.RollDampLambda, dt) : rollTarget;

            // Look target: above the bike, ahead along the velocity, yawed into the corner, pitched up in a wheelie.
            var velDir = input.Velocity.HorizontalOr(heading);
            float ahead = MathUtil.Clamp(MathUtil.Abs(input.SpeedMs) * s.LookAheadS, 0f, s.LookAheadMaxM);
            float lookYaw = MathUtil.Clamp(input.LeanDeg * s.LookYawPerLeanDeg, -s.MaxLookYawDeg, s.MaxLookYawDeg);
            var lookDir = velDir.RotatedAboutUp(lookYaw);
            var look = input.BikePosition + CamVec3.Up * s.LookHeightM + lookDir * ahead;
            float pitchUp = MathUtil.Clamp(input.PitchDeg, 0f, 89f) * s.WheeliePitchFollow;
            if (pitchUp > 0f)
            {
                float dist = MathUtil.Max(0.5f, CamVec3.Distance(position, look));
                look.Y += dist * MathUtil.Tan(pitchUp * MathUtil.Deg2Rad);
            }

            return new CameraPose { Position = position, LookTarget = look, RollDeg = roll, FovDeg = Fov(input.SpeedMs) };
        }
    }
}

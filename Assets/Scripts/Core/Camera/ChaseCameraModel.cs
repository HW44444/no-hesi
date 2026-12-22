namespace NoHesi.Core
{
    /// <summary>Tunables of the chase camera. Mirrored 1:1 by the Runtime inspector block (ChaseCameraTuning).</summary>
    public struct ChaseCameraSettings
    {
        // Offset from the bike (metres)
        public float BaseDistanceM;          // behind the bike at rest
        public float DistanceGainAtSpeedM;   // extra distance at SpeedRefMs (grows slightly with speed)
        public float BaseHeightM;            // above the centre of mass at rest
        public float HeightDropAtSpeedM;     // lowered by this much at SpeedRefMs (0: the design keeps 1.05 m, and lower hides the lane behind the rider)
        public float SpeedRefMs;             // speed at which the speed-driven offsets and FOV saturate
        // Field of view
        public float FovMinDeg;
        public float FovMaxDeg;
        // Lean follow
        public float LeanFollow;             // camera roll as a fraction of the bike lean (0.7, design §4.2)
        public float RollDampLambda;         // 1/s exponential smoothing of the roll
        public float LookYawPerLeanDeg;      // view yaw into the corner per degree of lean
        public float MaxLookYawDeg;          // cap of that yaw (design: 6°)
        // Look target
        public float LookHeightM;            // look point above the centre of mass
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
            BaseDistanceM = 2.6f, DistanceGainAtSpeedM = 0.7f, BaseHeightM = 1.05f, HeightDropAtSpeedM = 0f, SpeedRefMs = 70f,
            FovMinDeg = 65f, FovMaxDeg = 78f,
            LeanFollow = 0.7f, RollDampLambda = 10f, LookYawPerLeanDeg = 0.15f, MaxLookYawDeg = 6f,
            LookHeightM = 0.45f, LookAheadS = 0.08f, LookAheadMaxM = 4f,
            OmegaAtRest = 10f, OmegaPerSpeed = 0.8f, VelocityFeedForward = 0.85f,
            LagPerAccelM = 0.06f, LagMaxAccelM = 0.6f, LagMaxBrakeM = 0.3f, LagDampLambda = 6f,
            WheeliePitchFollow = 0.4f, WheeliePullBackM = 0.6f, WheelieHeightRaiseM = 0.25f, WheelieRefPitchDeg = 45f,
        };
    }

    /// <summary>What the chase camera needs from the bike each frame. World space, SI, telemetry sign conventions.</summary>
    public struct ChaseCameraInput
    {
        public CamVec3 BikePosition;   // bike origin (ground point at mid-wheelbase)
        public float CgHeightM;        // height of the centre of mass above BikePosition (design §4.2 measures the camera from it)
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
    /// with most of the bike velocity fed forward, an acceleration lag to convey thrust, 70 % lean roll,
    /// look-ahead along the velocity, a view yaw into the corner and a wheelie reaction (pitches up, pulls back and
    /// rises as the nose lifts). The first Step after a Reset cuts to the ideal pose; a zero dt (paused) holds the pose.
    /// Deterministic and allocation-free; one instance per camera.
    /// </summary>
    public sealed class ChaseCameraModel
    {
        ChaseCameraSettings s;
        CamVec3 position, velocity;
        CamVec3 heading = CamVec3.Forward;
        float roll;
        float lookYaw;
        float accelLag;
        bool initialised;

        public ChaseCameraModel() : this(ChaseCameraSettings.Default) { }
        public ChaseCameraModel(ChaseCameraSettings settings) { s = settings; }

        public ChaseCameraSettings Settings { get => s; set => s = value; }
        public CamVec3 Position => position;
        public CamVec3 Heading => heading;
        public float RollDeg => roll;
        public float LookYawDeg => lookYaw;
        public float AccelLagM => accelLag;
        public bool Initialised => initialised;

        /// <summary>Forgets the follow state; the next Step snaps to the ideal pose.</summary>
        public void Reset() { initialised = false; velocity = CamVec3.Zero; roll = 0f; lookYaw = 0f; accelLag = 0f; }

        public float Speed01(float speedMs) => s.SpeedRefMs <= 0f ? 1f : MathUtil.Clamp01(MathUtil.Abs(speedMs) / s.SpeedRefMs);
        public float Wheelie01(float pitchDeg) => s.WheelieRefPitchDeg <= 0f ? 0f : MathUtil.Clamp01(pitchDeg / s.WheelieRefPitchDeg);

        /// <summary>Distance behind the bike for a speed / pitch / smoothed lag (metres).</summary>
        public float DesiredDistance(float speedMs, float pitchDeg, float lagM) =>
            s.BaseDistanceM + s.DistanceGainAtSpeedM * Speed01(speedMs) + s.WheeliePullBackM * Wheelie01(pitchDeg) + lagM;

        /// <summary>Height above the centre of mass for a speed / pitch (metres).</summary>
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
            return input.BikePosition - h * d + CamVec3.Up * (input.CgHeightM + hgt);
        }

        public CameraPose Step(in ChaseCameraInput input)
        {
            float dt = MathUtil.Max(0f, input.Dt);
            heading = input.BikeForward.HorizontalOr(heading);

            float lagTarget = MathUtil.Clamp(input.LongAccelMs2 * s.LagPerAccelM, -MathUtil.Abs(s.LagMaxBrakeM), MathUtil.Abs(s.LagMaxAccelM));
            float rollTarget = CameraRigMath.ChaseRollDeg(input.LeanDeg, s.LeanFollow);
            float lookYawTarget = MathUtil.Clamp(input.LeanDeg * s.LookYawPerLeanDeg, -s.MaxLookYawDeg, s.MaxLookYawDeg);

            if (!initialised)
            {
                accelLag = lagTarget;
                roll = rollTarget;
                lookYaw = lookYawTarget;
                position = IdealPosition(input, accelLag);
                velocity = CamVec3.Zero;
                initialised = true;
            }
            else if (dt > 0f)
            {
                // Smoothed so gear shifts do not kick the camera; the roll and the yaw share one rate, so they move together.
                accelLag = MathUtil.Damp(accelLag, lagTarget, s.LagDampLambda, dt);
                roll = MathUtil.Damp(roll, rollTarget, s.RollDampLambda, dt);
                lookYaw = MathUtil.Damp(lookYaw, lookYawTarget, s.RollDampLambda, dt);
                // Carry the camera with the bike, then let the spring close the remaining error.
                float ff = MathUtil.Clamp01(s.VelocityFeedForward);
                position += input.Velocity * (ff * dt);
                CriticallyDampedSpring.Step(ref position, ref velocity, IdealPosition(input, accelLag), Omega(input.SpeedMs), dt);
            }

            // Look target: above the bike, ahead along the velocity, pitched up in a wheelie.
            var velDir = input.Velocity.HorizontalOr(heading);
            float ahead = MathUtil.Clamp(MathUtil.Abs(input.SpeedMs) * s.LookAheadS, 0f, s.LookAheadMaxM);
            var look = input.BikePosition + CamVec3.Up * (input.CgHeightM + s.LookHeightM) + velDir * ahead;
            float pitchUp = MathUtil.Clamp(input.PitchDeg, 0f, 89f) * s.WheeliePitchFollow;
            if (pitchUp > 0f)
            {
                float dist = MathUtil.Max(0.5f, CamVec3.Distance(position, look));
                look.Y += dist * MathUtil.Tan(pitchUp * MathUtil.Deg2Rad);
            }
            // The whole line of sight turns into the corner (design §4.2: up to 6°), not just the short look-ahead.
            look = position + (look - position).RotatedAboutUp(lookYaw);

            return new CameraPose { Position = position, LookTarget = look, RollDeg = roll, FovDeg = Fov(input.SpeedMs) };
        }
    }
}

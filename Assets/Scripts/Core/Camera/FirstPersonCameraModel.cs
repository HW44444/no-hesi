namespace NoHesi.Core
{
    /// <summary>Tunables of the helmet camera. Mirrored by the Runtime inspector block (FirstPersonTuning).</summary>
    public struct FirstPersonSettings
    {
        public float EyeForwardOffsetM;      // eye point ahead of the head anchor
        public float FovMinDeg;
        public float FovMaxDeg;
        public float FovSpeedMaxMs;          // speed at which the FOV saturates (83.3 = 300 km/h)
        // Roll
        public float LeanFollow;             // head rolls with this fraction of the bike lean (1.0)
        public float CounterLean;            // rider counter-rotates by this fraction (0.6 → horizon tilts 40 %, design §4.1)
        public float RollDampLambda;         // 1/s
        // Pitch / yaw head movement
        public float NodPerAccelDeg;         // degrees of pitch per m/s² (brake = negative accel = nod forward/down)
        public float MaxNodDeg;
        public float LeadYawPerLeanDeg;      // head turns into the corner per degree of lean (0.35, design §4.1)
        public float MaxLeadYawDeg;
        public float HeadOmega;              // rad/s of the pitch/yaw springs
        public float LookBackBlendS;         // 0.15 s to flip 180°
        // Bump response
        public float BumpGainM;              // head offset (m) per unit of suspension compression change (negative = head lags the bike)
        public float BumpOmega;              // rad/s of the bob spring
        public float BumpMaxM;               // clamp of the bob offset
        // High-speed shake
        public float ShakeStartMs;
        public float ShakeFullMs;
        public float ShakeMaxM;              // amplitude at ShakeFullMs
        public float ShakeHz;

        public static FirstPersonSettings Default => new FirstPersonSettings
        {
            EyeForwardOffsetM = 0.05f, FovMinDeg = 75f, FovMaxDeg = 88f, FovSpeedMaxMs = 83.3f,
            LeanFollow = 1f, CounterLean = 0.6f, RollDampLambda = 14f,
            NodPerAccelDeg = 0.6f, MaxNodDeg = 7f, LeadYawPerLeanDeg = 0.35f, MaxLeadYawDeg = 22f, HeadOmega = 12f, LookBackBlendS = 0.15f,
            BumpGainM = -0.4f, BumpOmega = 18f, BumpMaxM = 0.06f,
            ShakeStartMs = 40f, ShakeFullMs = 80f, ShakeMaxM = 0.006f, ShakeHz = 11f,
        };
    }

    /// <summary>Per-frame input of the helmet camera. Bike-local conventions: telemetry signs, suspension 0..1.</summary>
    public struct FirstPersonInput
    {
        public float SpeedMs;
        public float LeanDeg;            // + right
        public float LongAccelMs2;       // + accelerating
        public float SuspensionFront01;  // 0 = extended, 1 = bottomed
        public float SuspensionRear01;
        public bool LookBack;
        public float Dt;
    }

    /// <summary>
    /// Helmet camera pose expressed relative to the bike frame so the Runtime applies it as
    /// headAnchor.position + bikeRotation × LocalOffset and bikeRotation × Rotation. The angles are the parts the
    /// rotation is made of, in telemetry signs (pitch + up, yaw + right, roll + right).
    /// </summary>
    public struct FirstPersonPose
    {
        public CamVec3 LocalOffset;          // x right, y up, z forward (metres, in the bike frame)
        public CamQuat Rotation;             // view rotation in the bike frame (see FirstPersonCameraModel.ViewRotation)
        public float PitchOffsetDeg;         // head nod relative to the bike
        public float YawOffsetDeg;           // head turn relative to the bike (includes look-back)
        public float RollRelativeToBikeDeg;  // extra roll relative to the bike (negative = counter-lean)
        public float HelmetRollDeg;          // absolute roll the viewer sees (= lean + RollRelativeToBikeDeg)
        public float FovDeg;
        public float LookBack01;             // 0 = forward, 1 = fully turned
    }

    /// <summary>
    /// First-person (helmet) camera: eye at the head anchor, helmet roll = 100 % lean − 60 % counter-lean
    /// (residual horizon tilt 40 % of the lean), nod from longitudinal acceleration, head lead into corners by
    /// 35 % of the lean, a damped bob from suspension-travel
    /// deltas, a bounded high-speed shake and a 0.15 s look-back flip. The first Step after a Reset starts at the
    /// targets, a zero dt (paused) holds the pose. Allocation-free.
    /// </summary>
    public sealed class FirstPersonCameraModel
    {
        FirstPersonSettings s;
        float roll;                 // relative to bike
        float pitch, pitchVel;
        float yaw, yawVel;
        float bob, bobVel;
        float prevSusp;
        bool hasPrevSusp;
        float lookBack;
        float time;
        bool initialised;

        public FirstPersonCameraModel() : this(FirstPersonSettings.Default) { }
        public FirstPersonCameraModel(FirstPersonSettings settings) { s = settings; }

        public FirstPersonSettings Settings { get => s; set => s = value; }
        public float LookBack01 => lookBack;
        public float BobM => bob;

        public void Reset()
        {
            roll = pitch = pitchVel = yaw = yawVel = bob = bobVel = 0f;
            hasPrevSusp = false; lookBack = 0f; time = 0f; initialised = false;
        }

        public float Fov(float speedMs) => CameraRigMath.FovBySpeed(speedMs, s.FovMinDeg, s.FovMaxDeg, s.FovSpeedMaxMs);
        public float ShakeAmplitude(float speedMs) => CameraRigMath.ShakeAmplitude(speedMs, s.ShakeStartMs, s.ShakeFullMs, s.ShakeMaxM);

        /// <summary>
        /// The view rotation in the frame of a bike leaning by 'leanDeg'. The lean is undone first so the head turns into
        /// the corner about the level up axis (turning about the leaned bike's axis would point the view at the road
        /// inside the corner), then the residual tilt is put back about the line of sight. Looking back turns the
        /// tilted head round, so the rear view shows the same residual tilt.
        /// </summary>
        public static CamQuat ViewRotation(float leanDeg, float rollRelativeToBikeDeg, float leadYawDeg, float nodDeg, float lookBack01) =>
            CamQuat.AboutZ(leanDeg) * CamQuat.AboutY(leadYawDeg) * CamQuat.AboutZ(-(leanDeg + rollRelativeToBikeDeg)) * CamQuat.AboutY(180f * lookBack01) * CamQuat.AboutX(-nodDeg);

        public FirstPersonPose Step(in FirstPersonInput input)
        {
            float dt = MathUtil.Max(0f, input.Dt);
            time += dt;

            // Roll: head follows the lean minus the counter-lean (relative to the bike that is −counterLean × lean).
            float rollTarget = CameraRigMath.HelmetRollRelativeToBikeDeg(input.LeanDeg, s.LeanFollow, s.CounterLean);
            roll = initialised ? MathUtil.Damp(roll, rollTarget, s.RollDampLambda, dt) : rollTarget;

            // Nod from acceleration (brake → negative accel → pitch down) and lead yaw into the corner.
            float nodTarget = MathUtil.Clamp(input.LongAccelMs2 * s.NodPerAccelDeg, -s.MaxNodDeg, s.MaxNodDeg);
            float yawTarget = MathUtil.Clamp(input.LeanDeg * s.LeadYawPerLeanDeg, -s.MaxLeadYawDeg, s.MaxLeadYawDeg);
            if (initialised)
            {
                CriticallyDampedSpring.Step(ref pitch, ref pitchVel, nodTarget, s.HeadOmega, dt);
                CriticallyDampedSpring.Step(ref yaw, ref yawVel, yawTarget, s.HeadOmega, dt);
            }
            else { pitch = nodTarget; yaw = yawTarget; initialised = true; }

            // Bump: a change of mean suspension compression kicks the bob, a stiff spring returns it.
            float susp = 0.5f * (MathUtil.Clamp01(input.SuspensionFront01) + MathUtil.Clamp01(input.SuspensionRear01));
            if (hasPrevSusp && dt > 0f)
            {
                float delta = susp - prevSusp;
                bob += delta * s.BumpGainM;
                CriticallyDampedSpring.Step(ref bob, ref bobVel, 0f, s.BumpOmega, dt);
                bob = MathUtil.Clamp(bob, -MathUtil.Abs(s.BumpMaxM), MathUtil.Abs(s.BumpMaxM));
            }
            prevSusp = susp;
            hasPrevSusp = true;

            // High-speed shake, strictly bounded by the amplitude.
            float amp = ShakeAmplitude(input.SpeedMs);
            float shakeX = amp * CameraRigMath.ShakeNoise(time, s.ShakeHz, 0f);
            float shakeY = amp * CameraRigMath.ShakeNoise(time, s.ShakeHz * 1.23f, 2.1f);

            // Look back.
            lookBack = CameraRigMath.StepLookBack(lookBack, input.LookBack, s.LookBackBlendS, dt);
            float totalYaw = yaw + 180f * lookBack;

            return new FirstPersonPose
            {
                LocalOffset = new CamVec3(shakeX, bob + shakeY, s.EyeForwardOffsetM),
                Rotation = ViewRotation(input.LeanDeg, roll, yaw, pitch, lookBack),
                PitchOffsetDeg = pitch,
                YawOffsetDeg = totalYaw,
                RollRelativeToBikeDeg = roll,
                HelmetRollDeg = input.LeanDeg + roll,
                FovDeg = Fov(input.SpeedMs),
                LookBack01 = lookBack,
            };
        }
    }
}

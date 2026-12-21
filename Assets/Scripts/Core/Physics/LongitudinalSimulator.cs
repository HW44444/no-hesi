namespace NoHesi.Core
{
    /// <summary>
    /// One-dimensional straight-line simulation of EngineModel + WeightTransferModel + TireModel
    /// + aerodynamic drag + rolling resistance. The drive force is limited by rear grip and by the
    /// wheelie threshold (the front wheel unloading, with the drag acting above the centre of mass and
    /// the aerodynamic lift at the front axle as the controller applies them), the brake force by
    /// front/rear grip (with an ABS utilisation factor) and by the stoppie threshold. Used to measure
    /// and test the acceleration, top-speed and braking targets of a BikeSpec without Unity.
    /// Reset warms the tyres by default; the game starts a run on cold ones (warmTires false).
    /// </summary>
    public sealed class LongitudinalSimulator
    {
        public struct Settings
        {
            public float AirDensity;
            /// <summary>Fraction of peak grip the ABS cycle uses on average.</summary>
            public float AbsGripUtilisation;
            /// <summary>Fraction of peak grip a locked (non-ABS) wheel keeps.</summary>
            public float LockedWheelGripFraction;
            /// <summary>Cap the drive force at the wheelie threshold (the front wheel just unloading).</summary>
            public bool WheelieLimited;
            public float Wetness;
            public float SurfaceGrip;
            /// <summary>Rider weight input (-1 back/tucked .. +1 forward).</summary>
            public float RiderWeight;
            /// <summary>Height of the aerodynamic centre above the centre of mass (m); the controller's aeroCentreHeightOffsetM.</summary>
            public float AeroCentreHeightOffsetM;
            public float Dt;

            public static Settings Default => new Settings
            {
                AirDensity = 1.2f,
                AbsGripUtilisation = 0.7f,
                LockedWheelGripFraction = 0.7f,
                WheelieLimited = true,
                Wetness = 0f,
                SurfaceGrip = 1f,
                RiderWeight = 0f,
                AeroCentreHeightOffsetM = 0.1f,
                Dt = 0.005f,
            };
        }

        readonly BikeSpec spec;
        readonly EngineModel engine;
        readonly WeightTransferModel weight;
        readonly TireModel tires;
        Settings cfg;

        public float Time;
        public float Speed;
        public float Distance;
        public float Accel;
        public float DriveForceN;
        public float BrakeForceN;
        public float DragForceN;
        public float FrontLoadN, RearLoadN;
        public bool DriveGripLimited, DriveWheelieLimited;

        public LongitudinalSimulator(BikeSpec spec) : this(spec, Settings.Default) { }

        public LongitudinalSimulator(BikeSpec spec, Settings settings)
        {
            this.spec = spec;
            cfg = settings;
            engine = new EngineModel(spec);
            weight = new WeightTransferModel(spec);
            tires = new TireModel(spec);
            Reset(0f);
        }

        public EngineModel Engine => engine;
        public TireModel Tires => tires;
        public WeightTransferModel Weight => weight;
        public Settings Config { get => cfg; set => cfg = value; }
        public int Gear => engine.Gear;
        public float Rpm => engine.Rpm;

        public void Reset(float speedMs, bool warmTires = true)
        {
            Time = 0f; Speed = MathUtil.Max(0f, speedMs); Distance = 0f; Accel = 0f;
            DriveForceN = BrakeForceN = DragForceN = 0f;
            engine.ResetToSpeed(Speed);
            tires.Reset();
            if (warmTires) tires.SetWarmup01(1f);
        }

        public void Step(float throttle, float frontBrake, float rearBrake)
        {
            float dt = cfg.Dt;
            float m = spec.TotalMassKg;
            float r = MathUtil.Max(0.05f, spec.wheelRadiusM);
            float wheelRadS = Speed / r;

            engine.Step(throttle, 0f, false, false, wheelRadS, true, dt);
            tires.Step(Speed, dt);

            var wt = weight.Compute(new WeightTransferModel.Input
            {
                LongitudinalAccel = Accel,
                SpeedMs = Speed,
                RiderWeight = cfg.RiderWeight,
            });
            FrontLoadN = wt.FrontLoadN; RearLoadN = wt.RearLoadN;

            float muF = tires.FrictionCoefficient(wt.FrontLoadN, tires.FrontReferenceLoadN, 0f, cfg.Wetness, cfg.SurfaceGrip);
            float muR = tires.FrictionCoefficient(wt.RearLoadN, tires.RearReferenceLoadN, 0f, cfg.Wetness, cfg.SurfaceGrip);

            DragForceN = 0.5f * cfg.AirDensity * wt.CdA * Speed * Speed;
            float rolling = Speed > 0.01f ? spec.rollingResistance * m * MathUtil.Gravity : 0f;

            // ---- Drive ----
            float drive = engine.DriveTorqueNm / r;
            DriveGripLimited = DriveWheelieLimited = false;
            float gripLimit = muR * wt.RearLoadN;
            if (drive > gripLimit) { drive = gripLimit; DriveGripLimited = true; }
            if (cfg.WheelieLimited)
            {
                float liftForce = WheelieThrustN(wt, DragForceN, rolling, Speed);
                if (drive > liftForce) { drive = liftForce; DriveWheelieLimited = true; }
            }
            DriveForceN = drive;

            // ---- Brakes ----
            float absF = spec.absStrength > 0f ? cfg.AbsGripUtilisation : cfg.LockedWheelGripFraction;
            float frontForce = MathUtil.Min(MathUtil.Clamp01(frontBrake) * spec.frontBrakeTorqueNm / r, muF * wt.FrontLoadN * absF);
            float rearForce = MathUtil.Min(MathUtil.Clamp01(rearBrake) * spec.rearBrakeTorqueNm / r, muR * wt.RearLoadN * cfg.LockedWheelGripFraction);
            float brake = frontForce + rearForce;
            float stoppieForce = m * wt.StoppieDecel;
            if (brake > stoppieForce) brake = stoppieForce;
            if (Speed <= 0.001f) brake = 0f;
            BrakeForceN = brake;

            float net = drive - brake - DragForceN - rolling;
            Accel = net / m;
            float newSpeed = Speed + Accel * dt;
            if (newSpeed < 0f) { newSpeed = 0f; Accel = -Speed / dt; }
            Distance += 0.5f * (Speed + newSpeed) * dt;
            Speed = newSpeed;
            Time += dt;
        }

        /// <summary>
        /// Thrust at the rear contact patch (N) at which the front wheel just unloads. Moments about the rear contact:
        /// the weight holds the front down (m·g·a), the inertial force of the acceleration lifts it at the CoM height h,
        /// the drag lifts it at h + AeroCentreHeightOffsetM, the aerodynamic lift (liftCoefficient, at the front axle)
        /// lifts or, with winglets, loads it at the wheelbase; rolling resistance acts at the ground. With
        /// m·a_x = F − D − R this gives F = m·LiftAccel + R − D·offset/h − L·wheelbase/h.
        /// </summary>
        public float WheelieThrustN(in WeightTransferModel.Output wt, float dragN, float rollingN, float speedMs)
        {
            float h = MathUtil.Max(0.2f, wt.CgHeightM);
            float liftN = 0.5f * cfg.AirDensity * spec.liftCoefficient * speedMs * speedMs;
            return spec.TotalMassKg * wt.LiftAccel + rollingN - dragN * cfg.AeroCentreHeightOffsetM / h - liftN * MathUtil.Max(0.5f, spec.wheelbaseM) / h;
        }

        /// <summary>Full-throttle time from one speed to another (s) on warm tyres; returns maxTimeS if not reached.</summary>
        public float TimeToSpeed(float fromMs, float toMs, float maxTimeS = 60f) => TimeToSpeed(fromMs, toMs, true, maxTimeS);

        /// <summary>Full-throttle time from one speed to another (s), on warm tyres or as spawned (cold).</summary>
        public float TimeToSpeed(float fromMs, float toMs, bool warmTires, float maxTimeS = 60f)
        {
            Reset(fromMs, warmTires);
            while (Time < maxTimeS)
            {
                Step(1f, 0f, 0f);
                if (Speed >= toMs) return Time;
            }
            return maxTimeS;
        }

        /// <summary>Terminal speed under full throttle (m/s).</summary>
        public float TopSpeed(float maxTimeS = 120f)
        {
            Reset(0f);
            float best = 0f;
            while (Time < maxTimeS)
            {
                Step(1f, 0f, 0f);
                if (Speed > best) best = Speed;
                if (Time > 20f && Accel < 0.005f) break;
            }
            return best;
        }

        /// <summary>Stopping distance from a speed with constant brake inputs (m), on warm tyres.</summary>
        public float BrakingDistance(float fromMs, float frontBrake, float rearBrake, float maxTimeS = 30f) => BrakingDistance(fromMs, frontBrake, rearBrake, true, maxTimeS);

        /// <summary>Stopping distance from a speed with constant brake inputs (m), on warm tyres or as spawned (cold).</summary>
        public float BrakingDistance(float fromMs, float frontBrake, float rearBrake, bool warmTires, float maxTimeS = 30f)
        {
            Reset(fromMs, warmTires);
            while (Time < maxTimeS && Speed > 0.01f) Step(0f, frontBrake, rearBrake);
            return Distance;
        }
    }
}

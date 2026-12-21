namespace NoHesi.Core
{
    /// <summary>
    /// Engine-independent plant for the lean controller: an inverted pendulum about the tyre
    /// contact line (inertia I_cm + m·h², i.e. tyres that do not slip sideways; the other extreme, a body rolling
    /// freely about its own centre of mass, is what bounds the model's rate gain) driven by the LeanModel's roll torque, gravity
    /// (m·g·h·sin φ, falling in) and the centripetal term (m·v²·κ·h·cos φ, standing up).
    /// The path curvature follows the bicycle model from the commanded front steer angle with a
    /// first-order lag, and the yaw-assist torque acts on the yaw rate through the same inertia
    /// estimate the model uses. Used by the EditMode tests and to document response times.
    /// </summary>
    public sealed class LeanResponseSimulator
    {
        public struct Settings
        {
            /// <summary>Roll inertia about the CoM (kg·m²) for a 275 kg bike+rider; scaled by mass.</summary>
            public float RollInertiaCmAt275Kg;
            /// <summary>Lag of the path curvature behind the steer geometry (s).</summary>
            public float CurvatureLagS;
            public float GripMultiplier;
            /// <summary>Friction lean limit handed to the model every step (deg; TireModel.HoldableLeanDeg). 0 = none.</summary>
            public float GripLeanLimitDeg;
            public float Dt;

            public static Settings Default => new Settings { RollInertiaCmAt275Kg = 25f, CurvatureLagS = 0.12f, GripMultiplier = 1f, GripLeanLimitDeg = 0f, Dt = 0.01f };
        }

        readonly BikeSpec spec;
        readonly LeanModel model;
        Settings cfg;

        public float SpeedMs;
        public float LeanRad;
        public float LeanRateRadS;
        public float YawRateRadS;
        public float Curvature;
        public float Time;
        public LeanModel.Output LastOutput;

        public LeanResponseSimulator(BikeSpec spec, LeanModel model, Settings settings)
        {
            this.spec = spec;
            this.model = model;
            cfg = settings;
        }

        public LeanResponseSimulator(BikeSpec spec, LeanModel model) : this(spec, model, Settings.Default) { }

        public LeanModel Model => model;
        public Settings Config { get => cfg; set => cfg = value; }
        public float LeanDeg => LeanRad * MathUtil.Rad2Deg;
        public float LeanRateDegS => LeanRateRadS * MathUtil.Rad2Deg;
        public float YawRateDegS => YawRateRadS * MathUtil.Rad2Deg;

        /// <summary>Roll inertia of the rigid body about its own centre of mass (kg·m²): what MotorcycleBuilder gives the
        /// Rigidbody and what the controller reports to the lean model for its rate-gain bound.</summary>
        public float RollInertiaCm => cfg.RollInertiaCmAt275Kg * spec.TotalMassKg / 275f;
        /// <summary>Roll inertia about the tyre contact line (kg·m²), the pendulum this plant integrates.</summary>
        public float RollInertia => RollInertiaCm + spec.TotalMassKg * spec.cgHeightM * spec.cgHeightM;

        public void Reset(float speedMs, float leanDeg = 0f)
        {
            SpeedMs = speedMs;
            LeanRad = leanDeg * MathUtil.Deg2Rad;
            LeanRateRadS = 0f;
            YawRateRadS = 0f;
            Curvature = 0f;
            Time = 0f;
            model.Reset();
            LastOutput = default;
        }

        public void Step(float steer)
        {
            float dt = cfg.Dt;
            var o = model.Step(new LeanModel.Input
            {
                Steer = steer,
                SpeedMs = SpeedMs,
                LeanDeg = LeanDeg,
                LeanRateDegS = LeanRateDegS,
                YawRateDegS = YawRateDegS,
                GripMultiplier = cfg.GripMultiplier,
                GripLeanLimitDeg = cfg.GripLeanLimitDeg,
                RollInertiaKgM2 = RollInertiaCm,
                Grounded = true,
                Dt = dt,
            });
            LastOutput = o;

            float v = MathUtil.Max(0f, SpeedMs);
            float wb = MathUtil.Max(0.5f, spec.wheelbaseM);
            float kappaSteer = MathUtil.Tan(o.SteerAngleDeg * MathUtil.Deg2Rad) / wb;
            float yawFromSteer = v * kappaSteer;
            float tau = MathUtil.Max(0.01f, cfg.CurvatureLagS);
            YawRateRadS += ((yawFromSteer - YawRateRadS) / tau + o.YawTorqueNm / MathUtil.Max(1f, model.YawInertiaEstimate)) * dt;
            Curvature = v > 0.5f ? YawRateRadS / v : kappaSteer;

            float m = spec.TotalMassKg, g = MathUtil.Gravity, h = spec.cgHeightM;
            float natural = m * g * h * MathUtil.Sin(LeanRad) - m * v * v * Curvature * h * MathUtil.Cos(LeanRad);
            float accel = (o.RollTorqueNm + natural) / RollInertia;
            LeanRateRadS += accel * dt;
            LeanRad += LeanRateRadS * dt;
            Time += dt;
        }

        /// <summary>Runs a constant steer for a duration and returns the final lean (deg).</summary>
        public float Run(float steer, float seconds)
        {
            int n = (int)(seconds / cfg.Dt);
            for (int i = 0; i < n; i++) Step(steer);
            return LeanDeg;
        }
    }
}

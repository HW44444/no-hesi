namespace NoHesi.Core
{
    /// <summary>
    /// Centre-of-mass position and axle loads. The bike's local frame has its origin on the ground
    /// at mid-wheelbase: x right, y up, z forward. The rider offset supplied by the wheelie/crash
    /// systems (through MotorcycleController.ApplyRiderOffset) moves the combined centre of mass
    /// directly (1:1, metres). Loads are the quasi-static front/rear normal forces on flat ground
    /// including longitudinal load transfer; the Core simulators use them (the Runtime controller takes
    /// the real loads from the WheelColliders and uses this model for the centre of mass, the tuck and
    /// the lift / stoppie thresholds).
    /// </summary>
    public sealed class WeightTransferModel
    {
        public struct Settings
        {
            /// <summary>Speed (m/s) where the rider starts to tuck automatically.</summary>
            public float AutoTuckStartMs;
            /// <summary>Speed (m/s) where the rider is fully tucked automatically.</summary>
            public float AutoTuckFullMs;
            /// <summary>Tuck a rider with the weight fully back still holds (0..1). 0 = sitting up, as design §6.8 and the rider pose have it.</summary>
            public float WeightBackTuckFraction;
            /// <summary>Lateral hang-off used when the caller supplies no lateral shift of its own (Input.UseLateralShift false):
            /// CoM x = HangOffFraction · h · sin(lean), 0.15 per design. The Runtime controller always supplies the lean
            /// model's shift, so there this value is not used.</summary>
            public float HangOffFraction;

            public static Settings Default => new Settings
            {
                AutoTuckStartMs = 40f,
                AutoTuckFullMs = 55f,
                WeightBackTuckFraction = 0f,
                HangOffFraction = 0.15f,
            };
        }

        public struct Input
        {
            /// <summary>Longitudinal acceleration of the bike, m/s², + forward.</summary>
            public float LongitudinalAccel;
            public float SpeedMs;
            /// <summary>Rider weight input -1 back .. +1 forward (drives aero tuck only; the CoM shift comes through RiderOffset).</summary>
            public float RiderWeight;
            /// <summary>Displacement of the combined CoM commanded by the rider position systems.</summary>
            public PhysicsVec3 RiderOffset;
            /// <summary>Current lean angle (deg, + right) for the model's own hang-off term (only when UseLateralShift is false).</summary>
            public float LeanDeg;
            /// <summary>True: the lateral CoM shift is LateralShiftM exactly (zero included), e.g. the lean model's hang-off.
            /// False: the model's own HangOffFraction · h · sin(lean) is used.</summary>
            public bool UseLateralShift;
            /// <summary>Lateral CoM shift supplied by the caller (m, + right); see UseLateralShift.</summary>
            public float LateralShiftM;
        }

        public struct Output
        {
            /// <summary>Centre of mass in the bike's local frame (origin on the ground at mid-wheelbase).</summary>
            public PhysicsVec3 CenterOfMass;
            public float FrontLoadN, RearLoadN;
            public float StaticFrontN, StaticRearN;
            /// <summary>Horizontal distance from the rear contact patch to the CoM (m).</summary>
            public float CgFromRearM;
            public float CgHeightM;
            /// <summary>0 upright .. 1 fully tucked.</summary>
            public float Tuck;
            public float CdA;
            /// <summary>Acceleration (m/s²) at which the front wheel unloads completely (wheelie threshold).</summary>
            public float LiftAccel;
            /// <summary>Deceleration (m/s², positive) at which the rear wheel unloads completely (stoppie threshold).</summary>
            public float StoppieDecel;
        }

        readonly BikeSpec spec;
        Settings cfg;

        public WeightTransferModel(BikeSpec spec) : this(spec, Settings.Default) { }
        public WeightTransferModel(BikeSpec spec, Settings settings) { this.spec = spec; cfg = settings; }

        public Settings Config { get => cfg; set => cfg = value; }
        public BikeSpec Spec => spec;

        public float WeightN => spec.TotalMassKg * MathUtil.Gravity;

        /// <summary>Tuck 0..1 (design §6.8): the rider tucks by themselves at speed unless their weight is back; moving back
        /// sits them up again in proportion, down to WeightBackTuckFraction.</summary>
        public float TuckFraction(float speedMs, float riderWeight) => TuckFraction(in cfg, speedMs, riderWeight);

        /// <summary>The same rule for a caller with its own settings (BalancePointModel).</summary>
        public static float TuckFraction(in Settings s, float speedMs, float riderWeight)
        {
            float auto = MathUtil.SmoothStep(MathUtil.InverseLerp(s.AutoTuckStartMs, s.AutoTuckFullMs, MathUtil.Abs(speedMs)));
            return MathUtil.Lerp(auto, MathUtil.Clamp01(s.WeightBackTuckFraction), MathUtil.Clamp01(-riderWeight));
        }

        /// <summary>Largest contact acceleration (m/s²) ShiftTorque follows; anything above is an impact, not riding.</summary>
        public const float MaxShiftAccel = 40f;

        /// <summary>
        /// The torque (world axes, Nm) that makes a rigid body with a FIXED centre of mass turn as if that centre were
        /// displaced by 'shift' (world axes, m). Every contact force F at r turns the shifted body by (r − shift) × F, so
        /// the difference is −shift × ΣF, and ΣF without gravity is mass·(accel − gravity): shift × mass·(gravity − accel).
        /// </summary>
        public static PhysicsVec3 ShiftTorque(PhysicsVec3 shift, PhysicsVec3 accel, PhysicsVec3 gravity, float massKg)
        {
            PhysicsVec3 f = gravity - accel;
            float m = f.Magnitude;
            if (!(m <= MaxShiftAccel)) f = m > MaxShiftAccel && m < float.PositiveInfinity ? f * (MaxShiftAccel / m) : gravity;
            f = f * massKg;
            return new PhysicsVec3(shift.Y * f.Z - shift.Z * f.Y, shift.Z * f.X - shift.X * f.Z, shift.X * f.Y - shift.Y * f.X);
        }

        public Output Compute(in Input i)
        {
            var o = new Output();
            float wb = MathUtil.Max(0.5f, spec.wheelbaseM);
            float m = spec.TotalMassKg;
            float g = MathUtil.Gravity;

            float cgRear = MathUtil.Clamp01(spec.cgRearFraction) * wb + i.RiderOffset.Z;
            cgRear = MathUtil.Clamp(cgRear, 0.05f * wb, 0.95f * wb);
            float h = MathUtil.Max(0.2f, spec.cgHeightM + i.RiderOffset.Y);

            float hang = i.UseLateralShift ? i.LateralShiftM : cfg.HangOffFraction * h * MathUtil.Sin(i.LeanDeg * MathUtil.Deg2Rad);
            float x = i.RiderOffset.X + hang;

            o.CenterOfMass = new PhysicsVec3(x, h, cgRear - 0.5f * wb);
            o.CgFromRearM = cgRear;
            o.CgHeightM = h;

            float weight = m * g;
            o.StaticFrontN = weight * (cgRear / wb);
            o.StaticRearN = weight - o.StaticFrontN;

            float transfer = m * i.LongitudinalAccel * h / wb;   // + forward accel moves load to the rear
            float front = o.StaticFrontN - transfer;
            float rear = o.StaticRearN + transfer;
            if (front < 0f) { rear += front; front = 0f; }
            if (rear < 0f) { front += rear; rear = 0f; }
            o.FrontLoadN = MathUtil.Clamp(front, 0f, weight);
            o.RearLoadN = MathUtil.Clamp(rear, 0f, weight);

            o.Tuck = TuckFraction(i.SpeedMs, i.RiderWeight);
            o.CdA = MathUtil.Lerp(spec.dragCdAUpright, spec.dragCdA, o.Tuck);
            o.LiftAccel = g * cgRear / h;
            o.StoppieDecel = g * (wb - cgRear) / h;
            return o;
        }
    }
}

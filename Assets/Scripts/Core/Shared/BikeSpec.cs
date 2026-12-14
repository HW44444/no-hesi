using System;

namespace NoHesi.Core
{
    /// <summary>
    /// Complete physical and gameplay description of a motorcycle. Pure data; the physics
    /// controller reads it every step, upgrades produce a modified copy. All SI units.
    /// Mirrored by the BikeSpecAsset ScriptableObject in the Runtime assembly.
    /// </summary>
    [Serializable]
    public sealed class BikeSpec
    {
        // ---- Identity / shop ----
        public string id = "bike";
        public string displayName = "Bike";
        public string manufacturerStyle = "";
        public long price = 0;
        public string description = "";

        // ---- Mass & geometry ----
        public float massKg = 200f;                  // wet mass without rider
        public float riderMassKg = 75f;
        public float wheelbaseM = 1.43f;
        public float cgHeightM = 0.62f;               // combined bike+rider CoG height above ground
        public float cgRearFraction = 0.48f;          // 0 = over rear axle, 1 = over front axle (fraction of wheelbase from rear)
        public float wheelRadiusM = 0.32f;
        public float frontWheelMassKg = 12f;
        public float rearWheelMassKg = 15f;
        public float seatHeightM = 0.83f;

        // ---- Engine & drivetrain ----
        public float peakPowerHp = 200f;
        public float peakTorqueNm = 113f;
        public float idleRpm = 1300f;
        public float redlineRpm = 14500f;
        public float engineBrakingNm = 25f;           // torque at closed throttle near redline
        public float engineInertia = 0.08f;           // kg m^2 (crank + clutch)
        /// <summary>Normalised torque (0..1 of peakTorqueNm) vs rpm.</summary>
        public Curve torqueCurve = new Curve((1000f, 0.55f), (4000f, 0.78f), (7000f, 0.9f), (10000f, 1.0f), (12500f, 0.95f), (14500f, 0.8f));
        public float primaryRatio = 1.65f;
        public float[] gearRatios = { 2.58f, 2.0f, 1.67f, 1.44f, 1.29f, 1.18f };
        public float finalDriveRatio = 2.8f;
        public float drivelineEfficiency = 0.9f;
        public float shiftTimeS = 0.12f;
        public float quickshifter = 1f;               // 1 = full quickshifter (no throttle cut needed)

        // ---- Aero & rolling ----
        public float dragCdA = 0.38f;                 // Cd * A (m^2), tucked rider
        public float dragCdAUpright = 0.55f;
        public float rollingResistance = 0.015f;
        public float liftCoefficient = 0.02f;

        // ---- Brakes ----
        public float frontBrakeTorqueNm = 1800f;
        public float rearBrakeTorqueNm = 650f;
        public float absStrength = 0.6f;              // 0 = none, 1 = full intervention

        // ---- Tyres ----
        public float tireGripDry = 1.25f;             // peak friction coefficient on dry asphalt
        public float tireGripWet = 0.85f;
        public float tireLoadSensitivity = 0.08f;     // grip drop per +100% nominal load
        public float frontTireStiffness = 1.0f;       // Pacejka-style stiffness multipliers
        public float rearTireStiffness = 1.0f;
        public float tireWarmupS = 20f;

        // ---- Suspension ----
        public float frontSpringN = 32000f;           // N/m
        public float rearSpringN = 55000f;
        public float frontDamperNs = 2600f;           // N s/m
        public float rearDamperNs = 4200f;
        public float frontTravelM = 0.12f;
        public float rearTravelM = 0.13f;
        public float rakeDeg = 24f;
        public float trailM = 0.098f;

        // ---- Handling / lean ----
        public float maxLeanDeg = 58f;
        public float leanRateDegPerS = 85f;           // how quickly the bike can roll
        public float leanDamping = 6f;
        public float leanResponse = 1.0f;             // multiplier on lean torque
        public float selfRightingGain = 1.0f;
        public float steerResponse = 1.0f;            // low-speed steering authority multiplier
        public float countersteerGain = 1.0f;
        public float maxSteerDeg = 32f;
        public float lowSpeedStabilityMs = 4f;        // below this the bike needs active balance
        public float highSpeedStabilityMs = 40f;      // above this steering requires deliberate input

        // ---- Wheelie character ----
        public float wheelieEase = 1.0f;              // 1 = stock litre bike, >1 lifts easier
        public float balancePointDeg = 42f;           // natural wheelie balance angle (bike only, rider neutral)
        public float riderWeightShiftM = 0.25f;       // how far the rider can move the CoG fore/aft
        public float riderWeightShiftHeightM = 0.08f; // how much the rider can lower the CoG when tucked
        public float wheelieControlAuthority = 1.0f;

        // ---- Gameplay ratings (for shop display; 0..10) ----
        public float ratingAcceleration = 8f;
        public float ratingTopSpeed = 8f;
        public float ratingBraking = 7f;
        public float ratingHandling = 7f;
        public float ratingWheelie = 7f;
        public float topSpeedKmh = 299f;

        public float TotalMassKg => massKg + riderMassKg;
        public float PeakPowerWatts => peakPowerHp * Units.HpToWatts;
        public int GearCount => gearRatios?.Length ?? 0;

        /// <summary>Engine torque (Nm) at rpm for a throttle 0..1, including engine braking.</summary>
        public float EngineTorque(float rpm, float throttle)
        {
            throttle = MathUtil.Clamp01(throttle);
            float drive = peakTorqueNm * (torqueCurve?.Evaluate(rpm) ?? 1f);
            float braking = engineBrakingNm * MathUtil.Clamp01(rpm / MathUtil.Max(1f, redlineRpm));
            return drive * throttle - braking * (1f - throttle);
        }

        /// <summary>Overall ratio engine:wheel for a 1-based gear. Returns 0 for neutral.</summary>
        public float OverallRatio(int gear)
        {
            if (gear < 1 || gear > GearCount) return 0f;
            return primaryRatio * gearRatios[gear - 1] * finalDriveRatio;
        }

        /// <summary>Rear wheel speed (rad/s) to engine rpm for a gear.</summary>
        public float WheelRadSToRpm(float wheelRadS, int gear) => Units.RadPerSecToRpm(wheelRadS * OverallRatio(gear));

        public float GroundSpeedToRpm(float speedMs, int gear) => WheelRadSToRpm(speedMs / MathUtil.Max(0.05f, wheelRadiusM), gear);

        public BikeSpec Clone()
        {
            var c = (BikeSpec)MemberwiseClone();
            c.torqueCurve = torqueCurve?.Clone();
            c.gearRatios = (float[])gearRatios?.Clone();
            return c;
        }
    }
}

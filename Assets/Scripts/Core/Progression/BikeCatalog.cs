using System.Collections.Generic;

namespace NoHesi.Core
{
    /// <summary>
    /// The six stock motorcycles of design.md §12.3 as fully populated <see cref="BikeSpec"/>s.
    /// The numbers are physically coherent with each other: the normalised torque curve times the
    /// peak torque produces the listed peak power (±5 %), the drag-limited top speed solved from
    /// 0.5·ρ·CdA·v³ + Crr·m·g·v = P·η and the straight-line simulator both land within 2 % of the listed
    /// top speed, the top gear reaches that speed near the power peak, atan(a/h) of the centre of mass matches the
    /// listed wheelie balance point, the thrust lifts the front wheel in the gears the description names, and the
    /// lean response (τ_lean, set by leanRateDegPerS) rises from the light twin to the hyperbike as in §12.3. Specs are immutable from the outside: <see cref="Get"/> and
    /// <see cref="All"/> hand out clones so a caller (upgrades, tests) can never corrupt the catalog.
    /// </summary>
    public static class BikeCatalog
    {
        public const string Vespo400 = "vespo400";
        public const string Kestrel650 = "kestrel650";
        public const string Strada900 = "strada900";
        public const string Raiton1000R = "raiton1000r";
        public const string CorsaV4S = "corsav4s";
        public const string Hyperion1400R = "hyperion1400r";

        /// <summary>The bike every new save owns and selects.</summary>
        public const string StarterBikeId = Vespo400;

        /// <summary>Throttle map sharpness of every stock bike (design §12.4: 0.8 stock → 1.0 with ECU tier 1).</summary>
        public const float StockThrottleMapSharpness = 0.8f;

        /// <summary>Air density used by the top-speed estimate (kg/m³, sea level, 20 °C).</summary>
        public const float AirDensity = 1.2f;

        static readonly BikeSpec[] specs = Build();
        static readonly string[] ids = BuildIds(specs);

        /// <summary>Ids in roster order (cheapest first).</summary>
        public static IReadOnlyList<string> Ids => ids;

        /// <summary>Number of bikes in the roster.</summary>
        public static int Count => specs.Length;

        /// <summary>Fresh clones of every bike, in roster order. Allocates; cache the result.</summary>
        public static IReadOnlyList<BikeSpec> All
        {
            get
            {
                var list = new BikeSpec[specs.Length];
                for (int i = 0; i < specs.Length; i++) list[i] = specs[i].Clone();
                return list;
            }
        }

        /// <summary>Clone of the bike with the given id, or null when the id is unknown. Ids are case-insensitive.</summary>
        public static BikeSpec Get(string id)
        {
            int i = IndexOf(id);
            return i < 0 ? null : specs[i].Clone();
        }

        public static bool Contains(string id) => IndexOf(id) >= 0;

        /// <summary>Roster index of an id (−1 when unknown).</summary>
        public static int IndexOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return -1;
            for (int i = 0; i < ids.Length; i++)
                if (string.Equals(ids[i], id, System.StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>The catalog's own spelling of an id (ids are matched case-insensitively), or null when it is unknown.
        /// Saves and purchases store this spelling, so the exact comparisons in <see cref="SaveData"/> always work.</summary>
        public static string CanonicalId(string id)
        {
            int i = IndexOf(id);
            return i < 0 ? null : ids[i];
        }

        /// <summary>Price of a bike (0 for unknown ids).</summary>
        public static long PriceOf(string id)
        {
            int i = IndexOf(id);
            return i < 0 ? 0 : specs[i].price;
        }

        /// <summary>
        /// Drag-limited top speed (m/s): the speed at which the wheel power P·η is entirely spent on
        /// aerodynamic drag (tucked CdA) and rolling resistance. Solved by bisection; monotonic in power.
        /// </summary>
        public static float EstimateTopSpeedMs(BikeSpec spec)
        {
            if (spec == null) return 0f;
            float power = spec.PeakPowerWatts * MathUtil.Clamp(spec.drivelineEfficiency, 0.1f, 1f);
            float k = 0.5f * AirDensity * MathUtil.Max(0.01f, spec.dragCdA);
            float rolling = MathUtil.Max(0f, spec.rollingResistance) * spec.TotalMassKg * MathUtil.Gravity;
            float lo = 0f, hi = 200f;
            for (int i = 0; i < 60; i++)
            {
                float v = 0.5f * (lo + hi);
                float need = k * v * v * v + rolling * v;
                if (need > power) hi = v; else lo = v;
            }
            return 0.5f * (lo + hi);
        }

        /// <summary>Peak crank power implied by the torque curve (W) and the rpm at which it occurs.</summary>
        public static float CurvePeakPowerWatts(BikeSpec spec, out float atRpm)
        {
            atRpm = 0f;
            if (spec == null) return 0f;
            float best = 0f;
            float end = MathUtil.Max(spec.idleRpm + 100f, spec.redlineRpm);
            for (float rpm = spec.idleRpm; rpm <= end; rpm += 25f)
            {
                float p = Units.PowerWatts(spec.EngineTorque(rpm, 1f), rpm);
                if (p > best) { best = p; atRpm = rpm; }
            }
            return best;
        }

        /// <summary>Natural wheelie balance angle implied by the geometry: atan(a / h) with a = cgRearFraction·wheelbase.</summary>
        public static float GeometryBalanceAngleDeg(BikeSpec spec)
        {
            if (spec == null) return 0f;
            float a = spec.cgRearFraction * spec.wheelbaseM;
            return MathUtil.Atan2(a, MathUtil.Max(0.05f, spec.cgHeightM)) * MathUtil.Rad2Deg;
        }

        static string[] BuildIds(BikeSpec[] list)
        {
            var r = new string[list.Length];
            for (int i = 0; i < list.Length; i++) r[i] = list[i].id;
            return r;
        }

        /// <summary>cgRearFraction that puts the balance point at the requested angle for the given geometry.</summary>
        static float RearFractionFor(float balanceDeg, float cgHeightM, float wheelbaseM)
            => cgHeightM * MathUtil.Tan(balanceDeg * MathUtil.Deg2Rad) / wheelbaseM;

        static BikeSpec[] Build()
        {
            // ---------------------------------------------------------------- Vespo 400 — entry twin
            var vespo = new BikeSpec
            {
                id = Vespo400, displayName = "Vespo 400", manufacturerStyle = "entry twin", price = 0,
                description = "A friendly 400 cc parallel twin. Light, forgiving and happy to be thrown around; needs first gear and your weight back to lift the front.",
                massKg = 168f, riderMassKg = 75f, wheelbaseM = 1.37f, cgHeightM = 0.58f, wheelRadiusM = 0.30f,
                frontWheelMassKg = 9f, rearWheelMassKg = 11f, seatHeightM = 0.785f,
                peakPowerHp = 45f, peakTorqueNm = 37f, idleRpm = 1300f, redlineRpm = 10500f, engineBrakingNm = 9f, engineInertia = 0.045f,
                torqueCurve = new Curve((1500f, 0.55f), (3000f, 0.70f), (5000f, 0.88f), (6500f, 1.0f), (8000f, 0.97f), (9500f, 0.91f), (10500f, 0.80f)),
                primaryRatio = 2.0f, gearRatios = new[] { 3.40f, 2.20f, 1.65f, 1.40f, 1.25f, 1.12f }, finalDriveRatio = 2.9f,
                drivelineEfficiency = 0.9f, shiftTimeS = 0.14f, quickshifter = 0f,
                dragCdA = 0.49f, dragCdAUpright = 0.51f, rollingResistance = 0.015f, liftCoefficient = 0.03f,
                frontBrakeTorqueNm = 1150f, rearBrakeTorqueNm = 480f, absStrength = 0.5f,
                tireGripDry = 1.15f, tireGripWet = 0.78f, tireLoadSensitivity = 0.07f, frontTireStiffness = 0.85f, rearTireStiffness = 0.85f, tireWarmupS = 12f,
                frontSpringN = 22000f, rearSpringN = 42000f, frontDamperNs = 1700f, rearDamperNs = 3000f, frontTravelM = 0.12f, rearTravelM = 0.13f, rakeDeg = 24.7f, trailM = 0.092f,
                maxLeanDeg = 52f, leanRateDegPerS = 85f, leanDamping = 5f, leanResponse = 1.08f, selfRightingGain = 1.15f, steerResponse = 1.15f, countersteerGain = 0.85f,
                maxSteerDeg = 35f, lowSpeedStabilityMs = 3.5f, highSpeedStabilityMs = 32f,
                wheelieEase = 1.1f, balancePointDeg = 52f, riderWeightShiftM = 0.30f, riderWeightShiftHeightM = 0.07f, wheelieControlAuthority = 1.2f,
                ratingAcceleration = 3f, ratingTopSpeed = 2f, ratingBraking = 5f, ratingHandling = 8f, ratingWheelie = 3f, topSpeedKmh = 165f,
            };
            vespo.cgRearFraction = RearFractionFor(vespo.balancePointDeg, vespo.cgHeightM, vespo.wheelbaseM);

            // ---------------------------------------------------------------- Kestrel 650 — middleweight twin
            var kestrel = new BikeSpec
            {
                id = Kestrel650, displayName = "Kestrel 650", manufacturerStyle = "middleweight twin", price = 9500,
                description = "The neutral all-rounder. Enough torque to lift in first with your weight back, stable enough to learn lane splitting on.",
                massKg = 190f, riderMassKg = 75f, wheelbaseM = 1.42f, cgHeightM = 0.60f, wheelRadiusM = 0.31f,
                frontWheelMassKg = 10f, rearWheelMassKg = 13f, seatHeightM = 0.81f,
                peakPowerHp = 72f, peakTorqueNm = 64f, idleRpm = 1250f, redlineRpm = 11000f, engineBrakingNm = 14f, engineInertia = 0.06f,
                torqueCurve = new Curve((1500f, 0.60f), (3500f, 0.78f), (5500f, 0.92f), (7000f, 1.0f), (8500f, 0.92f), (9500f, 0.845f), (11000f, 0.70f)),
                primaryRatio = 1.9f, gearRatios = new[] { 2.85f, 2.00f, 1.55f, 1.32f, 1.18f, 1.04f }, finalDriveRatio = 2.75f,
                drivelineEfficiency = 0.9f, shiftTimeS = 0.13f, quickshifter = 0f,
                dragCdA = 0.42f, dragCdAUpright = 0.56f, rollingResistance = 0.015f, liftCoefficient = 0.025f,
                frontBrakeTorqueNm = 1450f, rearBrakeTorqueNm = 560f, absStrength = 0.55f,
                tireGripDry = 1.20f, tireGripWet = 0.82f, tireLoadSensitivity = 0.075f, frontTireStiffness = 0.92f, rearTireStiffness = 0.92f, tireWarmupS = 15f,
                frontSpringN = 26000f, rearSpringN = 48000f, frontDamperNs = 2100f, rearDamperNs = 3600f, frontTravelM = 0.125f, rearTravelM = 0.13f, rakeDeg = 24.5f, trailM = 0.097f,
                maxLeanDeg = 55f, leanRateDegPerS = 74f, leanDamping = 5.5f, leanResponse = 1.0f, selfRightingGain = 1.05f, steerResponse = 1.05f, countersteerGain = 0.95f,
                maxSteerDeg = 34f, lowSpeedStabilityMs = 3.8f, highSpeedStabilityMs = 35f,
                wheelieEase = 0.8f, balancePointDeg = 50f, riderWeightShiftM = 0.26f, riderWeightShiftHeightM = 0.075f, wheelieControlAuthority = 1.1f,
                ratingAcceleration = 5f, ratingTopSpeed = 4f, ratingBraking = 6f, ratingHandling = 7f, ratingWheelie = 5f, topSpeedKmh = 205f,
            };
            kestrel.cgRearFraction = RearFractionFor(kestrel.balancePointDeg, kestrel.cgHeightM, kestrel.wheelbaseM);

            // ---------------------------------------------------------------- Strada 900 — naked triple
            var strada = new BikeSpec
            {
                id = Strada900, displayName = "Strada 900", manufacturerStyle = "naked triple", price = 22000,
                description = "Wide bars, a howling triple and a torque curve that power-wheelies in first. The playful one.",
                massKg = 196f, riderMassKg = 75f, wheelbaseM = 1.44f, cgHeightM = 0.62f, wheelRadiusM = 0.315f,
                frontWheelMassKg = 11f, rearWheelMassKg = 14f, seatHeightM = 0.825f,
                peakPowerHp = 118f, peakTorqueNm = 93f, idleRpm = 1200f, redlineRpm = 12000f, engineBrakingNm = 20f, engineInertia = 0.07f,
                torqueCurve = new Curve((1500f, 0.60f), (3500f, 0.80f), (5500f, 0.92f), (7500f, 1.0f), (9000f, 0.97f), (10500f, 0.86f), (12000f, 0.72f)),
                primaryRatio = 1.7f, gearRatios = new[] { 2.60f, 1.95f, 1.60f, 1.38f, 1.22f, 1.12f }, finalDriveRatio = 2.8f,
                drivelineEfficiency = 0.9f, shiftTimeS = 0.12f, quickshifter = 0.5f,
                dragCdA = 0.43f, dragCdAUpright = 0.58f, rollingResistance = 0.015f, liftCoefficient = 0.03f,
                frontBrakeTorqueNm = 1700f, rearBrakeTorqueNm = 620f, absStrength = 0.6f,
                tireGripDry = 1.25f, tireGripWet = 0.85f, tireLoadSensitivity = 0.08f, frontTireStiffness = 1.0f, rearTireStiffness = 1.0f, tireWarmupS = 18f,
                frontSpringN = 30000f, rearSpringN = 52000f, frontDamperNs = 2400f, rearDamperNs = 4000f, frontTravelM = 0.12f, rearTravelM = 0.135f, rakeDeg = 24.2f, trailM = 0.096f,
                maxLeanDeg = 56f, leanRateDegPerS = 70f, leanDamping = 5.5f, leanResponse = 1.0f, selfRightingGain = 1.0f, steerResponse = 1.1f, countersteerGain = 1.0f,
                maxSteerDeg = 33f, lowSpeedStabilityMs = 4f, highSpeedStabilityMs = 38f,
                wheelieEase = 1.1f, balancePointDeg = 48f, riderWeightShiftM = 0.25f, riderWeightShiftHeightM = 0.08f, wheelieControlAuthority = 1.05f,
                ratingAcceleration = 7f, ratingTopSpeed = 6f, ratingBraking = 7f, ratingHandling = 8f, ratingWheelie = 8f, topSpeedKmh = 240f,
            };
            strada.cgRearFraction = RearFractionFor(strada.balancePointDeg, strada.cgHeightM, strada.wheelbaseM);

            // ---------------------------------------------------------------- Raiton 1000R — litre sport (reference bike)
            var raiton = new BikeSpec
            {
                id = Raiton1000R, displayName = "Raiton 1000R", manufacturerStyle = "litre sport", price = 48000,
                description = "The reference litre bike. Precise, stable, and quick enough to wheelie in first and second, third with your weight back.",
                massKg = 201f, riderMassKg = 75f, wheelbaseM = 1.43f, cgHeightM = 0.62f, wheelRadiusM = 0.32f,
                frontWheelMassKg = 12f, rearWheelMassKg = 15f, seatHeightM = 0.83f,
                peakPowerHp = 198f, peakTorqueNm = 113f, idleRpm = 1300f, redlineRpm = 14500f, engineBrakingNm = 25f, engineInertia = 0.08f,
                torqueCurve = new Curve((1000f, 0.55f), (4000f, 0.78f), (7000f, 0.90f), (10000f, 1.0f), (12000f, 0.97f), (13500f, 0.92f), (14500f, 0.82f)),
                primaryRatio = 1.65f, gearRatios = new[] { 2.58f, 2.00f, 1.67f, 1.44f, 1.29f, 1.18f }, finalDriveRatio = 2.8f,
                drivelineEfficiency = 0.9f, shiftTimeS = 0.12f, quickshifter = 0.5f,
                dragCdA = 0.38f, dragCdAUpright = 0.55f, rollingResistance = 0.015f, liftCoefficient = 0.02f,
                frontBrakeTorqueNm = 1800f, rearBrakeTorqueNm = 650f, absStrength = 0.6f,
                tireGripDry = 1.25f, tireGripWet = 0.85f, tireLoadSensitivity = 0.08f, frontTireStiffness = 1.0f, rearTireStiffness = 1.0f, tireWarmupS = 20f,
                frontSpringN = 32000f, rearSpringN = 55000f, frontDamperNs = 2600f, rearDamperNs = 4200f, frontTravelM = 0.12f, rearTravelM = 0.13f, rakeDeg = 24f, trailM = 0.098f,
                maxLeanDeg = 58f, leanRateDegPerS = 65f, leanDamping = 6f, leanResponse = 1.0f, selfRightingGain = 1.0f, steerResponse = 1.0f, countersteerGain = 1.0f,
                maxSteerDeg = 32f, lowSpeedStabilityMs = 4f, highSpeedStabilityMs = 40f,
                wheelieEase = 1.0f, balancePointDeg = 47f, riderWeightShiftM = 0.25f, riderWeightShiftHeightM = 0.08f, wheelieControlAuthority = 1.0f,
                ratingAcceleration = 9f, ratingTopSpeed = 8f, ratingBraking = 8f, ratingHandling = 8f, ratingWheelie = 7f, topSpeedKmh = 299f,
            };
            raiton.cgRearFraction = RearFractionFor(raiton.balancePointDeg, raiton.cgHeightM, raiton.wheelbaseM);

            // ---------------------------------------------------------------- Corsa V4 S — superbike with winglets
            var corsa = new BikeSpec
            {
                id = CorsaV4S, displayName = "Corsa V4 S", manufacturerStyle = "superbike", price = 85000,
                description = "A razor. Winglets plant the front above 200 km/h, so the lift comes in third with your weight back, and the braking is brutal.",
                massKg = 198f, riderMassKg = 75f, wheelbaseM = 1.45f, cgHeightM = 0.63f, wheelRadiusM = 0.32f,
                frontWheelMassKg = 11f, rearWheelMassKg = 14f, seatHeightM = 0.845f,
                peakPowerHp = 214f, peakTorqueNm = 124f, idleRpm = 1350f, redlineRpm = 15000f, engineBrakingNm = 28f, engineInertia = 0.075f,
                torqueCurve = new Curve((1000f, 0.50f), (4000f, 0.72f), (7000f, 0.86f), (10500f, 1.0f), (12500f, 0.96f), (13500f, 0.91f), (15000f, 0.80f)),
                primaryRatio = 1.8f, gearRatios = new[] { 2.55f, 1.95f, 1.62f, 1.40f, 1.26f, 1.17f }, finalDriveRatio = 2.6f,
                drivelineEfficiency = 0.9f, shiftTimeS = 0.10f, quickshifter = 0.5f,
                dragCdA = 0.385f, dragCdAUpright = 0.54f, rollingResistance = 0.015f, liftCoefficient = -0.03f,
                frontBrakeTorqueNm = 2000f, rearBrakeTorqueNm = 660f, absStrength = 0.7f,
                tireGripDry = 1.30f, tireGripWet = 0.86f, tireLoadSensitivity = 0.085f, frontTireStiffness = 1.08f, rearTireStiffness = 1.08f, tireWarmupS = 24f,
                frontSpringN = 36000f, rearSpringN = 60000f, frontDamperNs = 2900f, rearDamperNs = 4600f, frontTravelM = 0.12f, rearTravelM = 0.13f, rakeDeg = 24.5f, trailM = 0.10f,
                maxLeanDeg = 60f, leanRateDegPerS = 67f, leanDamping = 6.5f, leanResponse = 1.05f, selfRightingGain = 1.05f, steerResponse = 0.95f, countersteerGain = 1.1f,
                maxSteerDeg = 30f, lowSpeedStabilityMs = 4.2f, highSpeedStabilityMs = 42f,
                wheelieEase = 0.95f, balancePointDeg = 46f, riderWeightShiftM = 0.24f, riderWeightShiftHeightM = 0.085f, wheelieControlAuthority = 1.0f,
                ratingAcceleration = 10f, ratingTopSpeed = 9f, ratingBraking = 10f, ratingHandling = 9f, ratingWheelie = 6f, topSpeedKmh = 305f,
            };
            corsa.cgRearFraction = RearFractionFor(corsa.balancePointDeg, corsa.cgHeightM, corsa.wheelbaseM);

            // ---------------------------------------------------------------- Hyperion 1400 R — hyperbike
            var hyperion = new BikeSpec
            {
                id = Hyperion1400R, displayName = "Hyperion 1400 R", manufacturerStyle = "hyperbike", price = 140000,
                description = "Heavy, planted and endlessly torquey. It lifts in second with a neutral rider, loops slowly and saves slowly.",
                massKg = 232f, riderMassKg = 75f, wheelbaseM = 1.48f, cgHeightM = 0.66f, wheelRadiusM = 0.325f,
                frontWheelMassKg = 13f, rearWheelMassKg = 17f, seatHeightM = 0.80f,
                peakPowerHp = 205f, peakTorqueNm = 158f, idleRpm = 1100f, redlineRpm = 11000f, engineBrakingNm = 34f, engineInertia = 0.11f,
                torqueCurve = new Curve((1000f, 0.62f), (3000f, 0.85f), (5000f, 0.97f), (7500f, 1.0f), (9000f, 0.98f), (10000f, 0.92f), (11000f, 0.82f)),
                primaryRatio = 1.55f, gearRatios = new[] { 2.45f, 1.95f, 1.57f, 1.34f, 1.20f, 1.10f }, finalDriveRatio = 2.35f,
                drivelineEfficiency = 0.9f, shiftTimeS = 0.11f, quickshifter = 0.5f,
                dragCdA = 0.342f, dragCdAUpright = 0.50f, rollingResistance = 0.015f, liftCoefficient = 0.01f,
                frontBrakeTorqueNm = 2000f, rearBrakeTorqueNm = 720f, absStrength = 0.7f,
                tireGripDry = 1.25f, tireGripWet = 0.85f, tireLoadSensitivity = 0.09f, frontTireStiffness = 1.05f, rearTireStiffness = 1.1f, tireWarmupS = 22f,
                frontSpringN = 38000f, rearSpringN = 64000f, frontDamperNs = 3100f, rearDamperNs = 5000f, frontTravelM = 0.12f, rearTravelM = 0.125f, rakeDeg = 23.5f, trailM = 0.094f,
                maxLeanDeg = 54f, leanRateDegPerS = 45f, leanDamping = 7f, leanResponse = 0.9f, selfRightingGain = 1.1f, steerResponse = 0.9f, countersteerGain = 1.15f,
                maxSteerDeg = 30f, lowSpeedStabilityMs = 4.5f, highSpeedStabilityMs = 45f,
                wheelieEase = 1.15f, balancePointDeg = 45f, riderWeightShiftM = 0.23f, riderWeightShiftHeightM = 0.07f, wheelieControlAuthority = 0.85f,
                ratingAcceleration = 9f, ratingTopSpeed = 10f, ratingBraking = 7f, ratingHandling = 6f, ratingWheelie = 8f, topSpeedKmh = 312f,
            };
            hyperion.cgRearFraction = RearFractionFor(hyperion.balancePointDeg, hyperion.cgHeightM, hyperion.wheelbaseM);

            var roster = new[] { vespo, kestrel, strada, raiton, corsa, hyperion };
            // Every stock bike ships the soft road throttle map; ECU tier 1 sharpens it to 1.0 (design §12.4).
            for (int i = 0; i < roster.Length; i++) roster[i].throttleMapSharpness = StockThrottleMapSharpness;
            return roster;
        }
    }
}

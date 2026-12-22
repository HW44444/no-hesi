using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Wheelie
{
    public class BalancePointModelTests
    {
        /// <summary>design.md reference bike: a = 0.66 m, h = 0.58 m, wheelbase 1.42 m, 200 kg + 78 kg rider, rider range
        /// −0.16 m back / +0.14 m forward (§6.4).</summary>
        static BikeSpec ReferenceSpec() => new BikeSpec
        {
            massKg = 200f, riderMassKg = 78f, wheelbaseM = 1.42f, cgHeightM = 0.58f, cgRearFraction = 0.66f / 1.42f,
            wheelRadiusM = 0.32f, riderWeightShiftM = 0.16f, riderWeightShiftForwardM = 0.14f, riderWeightShiftHeightM = 0.06f, wheelieEase = 1f,
        };

        /// <summary>The model as the game runs it (defaults, including the rear-suspension squat of a wheelie).</summary>
        static BalancePointModel Model(BikeSpec spec = null) => new BalancePointModel(spec ?? ReferenceSpec());

        /// <summary>The design document's bare geometry: a rigid rear suspension (RearSquatScale = 0), which is what its
        /// tables (48.7°, 40.7°, 54.1°) are computed with.</summary>
        static BalancePointModel Rigid(BikeSpec spec = null)
        {
            var cfg = BalancePointModel.Settings.Default;
            cfg.RearSquatScale = 0f;
            return new BalancePointModel(spec ?? ReferenceSpec(), cfg);
        }

        // ---------------------------------------------------------------- scenario 1: geometry

        [TestCase(0.66f, 0.58f)]
        [TestCase(0.50f, 0.58f)]
        [TestCase(0.80f, 0.58f)]
        [TestCase(0.70f, 0.70f)]
        [TestCase(0.30f, 0.90f)]
        [TestCase(1.00f, 0.40f)]
        public void BalancePoint_AngleMatchesGeometry(float a, float h)
        {
            float expectedRad = MathUtil.Atan(a / h);
            Assert.AreEqual(expectedRad, BalancePointModel.BalanceAngleFromGeometryDeg(a, h) * MathUtil.Deg2Rad, 1e-4f);

            var spec = ReferenceSpec();
            spec.wheelbaseM = 1.5f;
            spec.cgRearFraction = a / 1.5f;
            spec.cgHeightM = h;
            var m = Rigid(spec);
            Assert.AreEqual(a, m.CgFromRearM(0f), 1e-5f);
            Assert.AreEqual(h, m.CgHeightM(0f), 1e-5f);
            Assert.AreEqual(h, m.WheelieCgHeightM(0f), 1e-5f, "rigid suspension: the wheelie height is the static height");
            Assert.AreEqual(expectedRad, m.BalanceAngleRad(0f), 1e-4f, "balance angle = atan(a/h)");
            Assert.AreEqual(0f, m.HorizontalOffsetM(m.BalanceAngleDeg(0f), 0f), 1e-5f, "x(theta_b) == 0");
            Assert.AreEqual(m.ComDistanceM(0f), m.HeightAbovePivotM(m.BalanceAngleDeg(0f), 0f), 1e-5f, "y(theta_b) == d");

            // The game's defaults: the same geometry with the height the bike really has in a wheelie (rear spring squatted).
            var g = Model(spec);
            Assert.AreEqual(a, g.CgFromRearM(0f), 1e-5f);
            Assert.AreEqual(h, g.CgHeightM(0f), 1e-5f, "the static height is the spec's");
            float hw = g.WheelieCgHeightM(0f);
            Assert.AreEqual(MathUtil.Atan(a / hw), g.BalanceAngleRad(0f), 1e-4f, "balance angle = atan(a/h) with the wheelie height");
            Assert.AreEqual(0f, g.HorizontalOffsetM(g.BalanceAngleDeg(0f), 0f), 1e-5f, "x(theta_b) == 0");
            Assert.AreEqual(g.ComDistanceM(0f), g.HeightAbovePivotM(g.BalanceAngleDeg(0f), 0f), 1e-5f, "y(theta_b) == d");
        }

        [Test]
        public void RearSquat_LowersTheComInAWheelie_AndRaisesTheBalanceAngleByAboutADegree()
        {
            // Stock bike: 275 kg, 48 % of the wheelbase from the rear, 55 kN/m rear spring. At rest the rear carries 52 % of the
            // weight; with the front up it carries all of it, so the spring gives another 0.48·W/k = 23.5 mm.
            var spec = new BikeSpec();
            var m = new BalancePointModel(spec);
            float w = spec.TotalMassKg * MathUtil.Gravity;
            Assert.AreEqual(0.52f * w, m.StaticRearLoadN, 1f);
            Assert.AreEqual(0.52f * w / spec.rearSpringN, m.StaticRearSagM, 1e-5f, "the builder's static sag");
            Assert.AreEqual(0.48f * w / spec.rearSpringN, m.WheelieRearSquatM, 1e-5f);
            Assert.AreEqual(0.0235f, m.WheelieRearSquatM, 5e-4f);
            Assert.AreEqual(spec.cgHeightM, m.CgHeightM(0f), 1e-6f, "the static geometry is untouched");
            Assert.AreEqual(spec.cgHeightM - m.WheelieRearSquatM, m.WheelieCgHeightM(0f), 1e-6f);

            var rigid = Rigid(spec);
            Assert.AreEqual(0f, rigid.WheelieRearSquatM, 1e-9f);
            Assert.AreEqual(47.9f, rigid.BalanceAngleDeg(0f), 0.1f, "rigid: atan(0.686 / 0.62)");
            Assert.AreEqual(49.0f, m.BalanceAngleDeg(0f), 0.1f, "squatted: atan(0.686 / 0.5965)");
            Assert.AreEqual(38.9f, rigid.BalanceAngleDeg(-1f), 0.1f);
            Assert.AreEqual(40.2f, m.BalanceAngleDeg(-1f), 0.1f);
            Assert.AreEqual(rigid.LiftAccelG(0f), m.LiftAccelG(0f), 1e-6f, "the lift threshold is static geometry (both wheels down)");

            // Scales with the setting, and can never use more travel than the suspension has left.
            var cfg = m.Config; cfg.RearSquatScale = 2f; m.Config = cfg;
            Assert.AreEqual(2f * 0.48f * w / spec.rearSpringN, m.WheelieRearSquatM, 1e-5f);
            cfg.RearSquatScale = 1f; m.Config = cfg;
            spec.rearSpringN = 12000f;       // a spring so soft the static sag is already capped at 80 % of the travel
            Assert.AreEqual(0.8f * spec.rearTravelM, m.StaticRearSagM, 1e-6f);
            Assert.AreEqual(0.2f * spec.rearTravelM, m.WheelieRearSquatM, 1e-6f, "limited by the travel that is left");
            spec.rearSpringN = 0f;
            Assert.False(float.IsNaN(m.BalanceAngleDeg(0f)), "a zero spring rate in data is floored");
        }

        [Test]
        public void ReferenceBike_NeutralBalanceIs48_7Degrees()
        {
            var m = Rigid();
            Assert.AreEqual(48.7f, m.BalanceAngleDeg(0f), 0.1f);
            Assert.AreEqual(0.66f, m.CgFromRearM(0f), 1e-4f);
            Assert.AreEqual(0.58f, m.CgHeightM(0f), 1e-6f);
            Assert.Greater(Model().BalanceAngleDeg(0f), 49.5f, "with the rear squat of a wheelie the same bike balances a degree higher");
            Assert.Less(Model().BalanceAngleDeg(0f), 50.5f);
        }

        [Test]
        public void DesignTable_RiderBackAndForwardAngles()
        {
            // §7.3: fully back a = 0.50 m → 40.7° / 0.86 g, neutral 48.7° / 1.14 g, fully forward a = 0.80 m → 54.1° / 1.38 g,
            // from one spec with the design's −0.16 m back / +0.14 m forward ranges (no tuck in the table).
            var spec = ReferenceSpec();
            spec.riderWeightShiftHeightM = 0f;
            var m = Rigid(spec);
            Assert.AreEqual(0.50f, m.CgFromRearM(-1f), 1e-4f);
            Assert.AreEqual(0.80f, m.CgFromRearM(1f), 1e-4f);
            Assert.AreEqual(40.7f, m.BalanceAngleDeg(-1f), 0.15f);
            Assert.AreEqual(48.7f, m.BalanceAngleDeg(0f), 0.15f);
            Assert.AreEqual(54.1f, m.BalanceAngleDeg(1f), 0.15f);
            Assert.AreEqual(0.86f, m.LiftAccelG(-1f), 0.01f);
            Assert.AreEqual(1.14f, m.LiftAccelG(0f), 0.01f);
            Assert.AreEqual(1.38f, m.LiftAccelG(1f), 0.01f);
        }

        [Test]
        public void RiderRange_IsAsymmetric_ForwardFallsBackToTheRearwardRangeWhenUnset()
        {
            var spec = ReferenceSpec();
            var m = Model(spec);
            Assert.AreEqual(0.16f, m.RiderShiftRangeM, 1e-6f);
            Assert.AreEqual(0.14f, m.RiderShiftForwardRangeM, 1e-6f);
            m.RiderOffset(0.5f, out _, out float z);
            Assert.AreEqual(0.07f, z, 1e-6f, "half forward = half the forward range");
            m.RiderOffset(-0.5f, out _, out z);
            Assert.AreEqual(-0.08f, z, 1e-6f, "half back = half the rearward range");
            m.RiderOffset(0f, out float y, out z);
            Assert.AreEqual(0f, z, 1e-9f);
            Assert.AreEqual(0f, y, 1e-9f);
            spec.riderWeightShiftForwardM = 0f;
            Assert.AreEqual(0.16f, m.RiderShiftForwardRangeM, 1e-6f, "no forward range in the data: symmetric");
            Assert.AreEqual(0.22f, new BikeSpec().riderWeightShiftForwardM, 1e-6f, "the stock bike reaches less far forward (0.22 m) than back (0.25 m)");
            Assert.Less(new BikeSpec().riderWeightShiftForwardM, new BikeSpec().riderWeightShiftM);
        }

        [Test]
        public void RiderShiftTime_IsDividedByTheBikesControlAuthority()
        {
            var spec = ReferenceSpec();
            var m = Model(spec);
            Assert.AreEqual(0.35f, m.RiderShiftTimeS(0.35f), 1e-6f, "authority 1 = the base time");
            spec.wheelieControlAuthority = 1.25f;
            Assert.AreEqual(0.28f, m.RiderShiftTimeS(0.35f), 1e-6f, "a roomier bike lets the rider move faster");
            spec.wheelieControlAuthority = 0.7f;
            Assert.AreEqual(0.5f, m.RiderShiftTimeS(0.35f), 1e-6f);
            spec.wheelieControlAuthority = 0f;
            Assert.AreEqual(0.35f / 0.25f, m.RiderShiftTimeS(0.35f), 1e-5f, "a zero in data is floored, never a division by zero");
            spec.wheelieControlAuthority = 1f;
            Assert.AreEqual(0.02f, m.RiderShiftTimeS(0f), 1e-6f, "the base time is floored too");
        }

        // ---------------------------------------------------------------- rider position directions

        [Test]
        public void LeaningBack_LowersBalanceAngle_LeaningForwardRaisesIt()
        {
            var m = Model();
            float neutral = m.BalanceAngleDeg(0f);
            Assert.Less(m.BalanceAngleDeg(-1f), neutral, "rider back moves the CoM toward the rear contact: balance reached at a lower pitch");
            Assert.Greater(m.BalanceAngleDeg(1f), neutral, "rider forward raises the balance angle");
            float prev = m.BalanceAngleDeg(-1f);
            for (float w = -0.9f; w <= 1.0001f; w += 0.1f)
            {
                float b = m.BalanceAngleDeg(w);
                Assert.Greater(b, prev, "balance angle is monotonic in rider weight at w=" + w);
                prev = b;
            }
        }

        [Test]
        public void LeaningBack_NeedsLessDriveForceToHoldAndToLift()
        {
            var m = Model();
            for (float pitch = 0f; pitch <= 35f; pitch += 5f)
            {
                float back = m.RequiredDriveForceToHold(pitch, -1f);
                float neutral = m.RequiredDriveForceToHold(pitch, 0f);
                float fwd = m.RequiredDriveForceToHold(pitch, 1f);
                Assert.Less(back, neutral, "less force with the rider back at pitch " + pitch);
                Assert.Greater(fwd, neutral, "more force with the rider forward at pitch " + pitch);
            }
            Assert.Less(m.LiftForceN(-1f), m.LiftForceN(0f));
            Assert.Greater(m.LiftForceN(1f), m.LiftForceN(0f));
            var rigid = Rigid();
            Assert.AreEqual(rigid.LiftForceN(0f), rigid.RequiredDriveForceToHold(0f, 0f), 1e-3f, "at zero pitch holding == lifting (same geometry when the suspension is rigid)");
        }

        // ---------------------------------------------------------------- scenario 2: lift threshold

        [Test]
        public void Wheelie_LiftThresholdScalesWithRiderPosition()
        {
            var m = Model();
            Assert.Less(m.LiftAccelG(-1f), m.LiftAccelG(0f));
            Assert.Less(m.LiftAccelG(0f), m.LiftAccelG(1f));
            Assert.AreEqual(1.14f, m.LiftAccelG(0f), 0.02f, "neutral lift acceleration is 1.14 g for the reference bike");
            Assert.AreEqual(MathUtil.Gravity * 0.66f / 0.58f, m.LiftAccelMs2(0f), 1e-3f);
        }

        // ---------------------------------------------------------------- moments

        [Test]
        public void NetMoment_IsZeroAtBalanceAngle_WithNoDriveOrBrake()
        {
            var m = Model();
            foreach (float w in new[] { -1f, -0.5f, 0f, 0.5f, 1f })
            {
                float b = m.BalanceAngleDeg(w);
                Assert.AreEqual(0f, m.NetMomentNm(b, 0f, 0f, 0f, 0f, w), 1e-3f * m.MghNm, "zero net moment at balance for w=" + w);
                Assert.AreEqual(0f, m.GravityMomentNm(b, w), 1e-3f * m.MghNm);
            }
        }

        [Test]
        public void GravityMoment_RestoresBelowBalance_TipsAboveIt_AndGrowsPastIt()
        {
            var m = Model();
            float b = m.BalanceAngleDeg(0f);
            Assert.Less(m.NetMomentNm(b - 1f, 0f, 0f, 0f, 0f, 0f), 0f, "nose-down below balance");
            Assert.Greater(m.NetMomentNm(b + 1f, 0f, 0f, 0f, 0f, 0f), 0f, "nose-up past balance");
            float prev = m.NetMomentNm(b + 1f, 0f, 0f, 0f, 0f, 0f);
            for (float d = 2f; d <= 40f; d += 1f)
            {
                float cur = m.NetMomentNm(b + d, 0f, 0f, 0f, 0f, 0f);
                Assert.Greater(cur, prev, "the loop-out moment keeps growing at balance + " + d);
                prev = cur;
            }
            // At zero pitch the restoring moment is m·g·a.
            Assert.AreEqual(-m.WeightN * 0.66f, m.GravityMomentNm(0f, 0f), 1e-2f);
        }

        [Test]
        public void DriveMoment_IsNoseUp_ProportionalToForce_AndLeverIsComHeight()
        {
            var m = Model();
            Assert.AreEqual(0f, m.DriveMomentNm(0f, 0f, 0f), 1e-6f);
            Assert.AreEqual(1000f * m.WheelieCgHeightM(0f), m.DriveMomentNm(0f, 1000f, 0f), 1e-3f, "at zero pitch the lever is h");
            Assert.AreEqual(1000f * 0.58f, Rigid().DriveMomentNm(0f, 1000f, 0f), 1e-3f, "the spec's own height when the suspension is rigid");
            Assert.AreEqual(2f * m.DriveMomentNm(20f, 1000f, 0f), m.DriveMomentNm(20f, 2000f, 0f), 1e-3f);
            Assert.AreEqual(0f, m.DriveMomentNm(20f, -500f, 0f), 1e-6f, "a negative drive force is braking, handled by the brake term");
            float b = m.BalanceAngleDeg(0f);
            Assert.AreEqual(1000f * m.ComDistanceM(0f), m.DriveMomentNm(b, 1000f, 0f), 1e-3f, "at balance the lever is the full CoM distance");
        }

        [Test]
        public void RearBrake_AlwaysAddsNoseDownMoment()
        {
            var m = Model();
            for (float pitch = 0f; pitch <= 70f; pitch += 5f)
            {
                foreach (float f in new[] { 1f, 200f, 1000f, 5000f })
                {
                    float withBrake = m.NetMomentNm(pitch, 0f, 1500f, f, 20f, 0f);
                    float without = m.NetMomentNm(pitch, 0f, 1500f, 0f, 20f, 0f);
                    Assert.Less(withBrake, without, "brake lowers the net moment at pitch " + pitch + " force " + f);
                    Assert.Less(m.RearBrakeMomentNm(pitch, f, 0f), 0f);
                }
            }
            Assert.AreEqual(0f, m.RearBrakeMomentNm(30f, 0f, 0f), 1e-6f);
            Assert.AreEqual(0f, m.RearBrakeMomentNm(30f, -100f, 0f), 1e-6f, "negative brake force is ignored");
        }

        [Test]
        public void RearBrake_ForceIsCappedByBrakeAndGrip()
        {
            var spec = ReferenceSpec();
            var m = Model(spec);
            float expectedMax = spec.rearBrakeTorqueNm / spec.wheelRadiusM;
            Assert.AreEqual(expectedMax, m.MaxRearBrakeForceN, 1e-3f);
            Assert.AreEqual(m.RearBrakeMomentNm(30f, expectedMax, 0f), m.RearBrakeMomentNm(30f, 1e6f, 0f), 1e-3f, "beyond the brake capacity nothing changes");
            spec.rearBrakeTorqueNm = 1e6f;
            Assert.AreEqual(m.MaxTractionForceN, m.MaxRearBrakeForceN, 1e-3f, "a huge brake is limited by grip");
            Assert.AreEqual(-m.MaxRearBrakeForceN * m.HeightAbovePivotM(30f, 0f), m.RearBrakeMomentNm(30f, 1e9f, 0f), 1e-2f);
            Assert.AreEqual(m.MaxRearBrakeForceN * m.HeightAbovePivotM(30f, 0f), m.MaxRearBrakeMomentNm(30f, 0f), 1e-2f);
            var cfg = m.Config; cfg.RearBrakeAuthority = 0.5f; m.Config = cfg;
            Assert.AreEqual(0.5f * -m.MaxRearBrakeForceN * m.HeightAbovePivotM(30f, 0f), m.RearBrakeMomentNm(30f, 1e9f, 0f), 1e-2f, "authority scales the described moment");
        }

        [Test]
        public void AeroMoment_IsNoseUp_GrowsWithSpeedSquared_AndShrinksWithPitch()
        {
            var m = Model();
            Assert.AreEqual(0f, m.AeroMomentNm(0f, 0f, 0f), 1e-6f);
            float at20 = m.AeroMomentNm(0f, 20f, 0f);
            float at40 = m.AeroMomentNm(0f, 40f, 0f);
            Assert.Greater(at20, 0f);
            Assert.AreEqual(4f * at20, at40, 1e-3f * at40);
            Assert.Less(m.AeroMomentNm(45f, 20f, 0f), at20);
            // The drag follows the same tuck rule as the controller's (design §6.8).
            Assert.AreEqual(m.DragForceN(30f, 0f), m.DragForceN(30f, -1f), 1e-3f, "below the automatic tuck the weight changes nothing");
            Assert.Greater(m.DragForceN(60f, -1f), m.DragForceN(60f, 0f), "at speed the rider who sits back is out of the tuck");
            var weights = new WeightTransferModel(m.Spec);
            foreach (float v in new[] { 10f, 47f, 70f })
                foreach (float w in new[] { -1f, -0.4f, 0f, 1f })
                {
                    float cda = weights.Compute(new WeightTransferModel.Input { SpeedMs = v, RiderWeight = w }).CdA;
                    Assert.AreEqual(0.5f * m.Config.AirDensity * cda * v * v, m.DragForceN(v, w), 1e-2f, v + " m/s, weight " + w);
                }
        }

        [Test]
        public void MaxTraction_IsTheTyreModelsOwnGripWithTheWholeWeightOnTheRear()
        {
            foreach (var spec in BikeCatalog.All)
            {
                var m = new BalancePointModel(spec);
                Assert.AreEqual(new TireModel(spec).RearGripCarryingAll() * m.WeightN, m.MaxTractionForceN, 0.01f, spec.id);
                Assert.Less(m.MaxTractionForceN, spec.tireGripDry * m.WeightN, spec.id);
            }
        }

        [Test]
        public void Damping_OpposesPitchRate()
        {
            var m = Model();
            Assert.Less(m.DampingMomentNm(50f), 0f);
            Assert.Greater(m.DampingMomentNm(-50f), 0f);
            Assert.AreEqual(0f, m.DampingMomentNm(0f), 1e-6f);
            Assert.AreEqual(-3f, m.DampingMomentNm(MathUtil.Rad2Deg), 1e-4f, "3 Nm per rad/s by default");
        }

        [Test]
        public void RequiredDriveForce_IsPositiveBelowBalance_ZeroAtIt_NegativePastIt()
        {
            var m = Model();
            float b = m.BalanceAngleDeg(0f);
            Assert.Greater(m.RequiredDriveForceToHold(b - 10f, 0f), 0f);
            Assert.AreEqual(0f, m.RequiredDriveForceToHold(b, 0f), 1e-2f);
            Assert.Less(m.RequiredDriveForceToHold(b + 10f, 0f), 0f);
            float prev = m.RequiredDriveForceToHold(0f, 0f);
            for (float p = 2f; p <= b; p += 2f)
            {
                float cur = m.RequiredDriveForceToHold(p, 0f);
                Assert.Less(cur, prev, "less drive is needed the closer to balance (pitch " + p + ")");
                prev = cur;
            }
            Assert.Less(m.RequiredDriveForceToHold(30f, 0f, 40f), m.RequiredDriveForceToHold(30f, 0f, 0f), "drag above the CoM helps hold the nose up");
            Assert.AreEqual(m.RequiredDriveForceToHold(30f, 0f) / m.MaxTractionForceN, m.RequiredDriveFractionOfTraction(30f, 0f), 1e-6f);
            Assert.Less(m.RequiredDriveFractionOfTraction(0f, -1f), 0.9f, "the stock tyre lifts the front with the weight back");
            Assert.Less(m.LiftForceN(0f), m.MaxTractionForceN, "and just unloads it with a neutral rider");
        }

        // ---------------------------------------------------------------- scenario 3: integration

        [Test]
        public void Wheelie_LoopOutPastBalancePoint()
        {
            var m = Model();
            float b = m.BalanceAngleDeg(0f);
            const float dt = 0.01f;

            float pitch = b + 1f, rate = 0f;
            for (int i = 0; i < 50; i++) m.Step(ref pitch, ref rate, 0f, 0f, 0f, 0f, dt);
            Assert.Greater(pitch, b + 1f, "from balance + 1° with no inputs the pitch increases");
            Assert.Greater(rate, 0f);

            pitch = b - 1f; rate = 0f;
            for (int i = 0; i < 50; i++) m.Step(ref pitch, ref rate, 0f, 0f, 0f, 0f, dt);
            Assert.Less(pitch, b - 1f, "from balance − 1° with no inputs the pitch decreases");
            Assert.Less(rate, 0f);

            // Rear brake at its maximum from balance + 8° while still rotating nose-up at the recoverable limit.
            pitch = b + 8f; rate = 50f;
            float t = 0f, tNegative = -1f;
            float brake = m.MaxRearBrakeForceN;
            for (int i = 0; i < 100; i++)
            {
                m.Step(ref pitch, ref rate, 0f, brake, 10f, 0f, dt);
                t += dt;
                if (rate < 0f) { tNegative = t; break; }
            }
            Assert.Greater(tNegative, 0f, "the rear brake must reverse the rotation");
            Assert.LessOrEqual(tNegative, 0.25f, "...within 0.25 s; took " + tNegative);
            Assert.Less(pitch, b + 8f + 10f, "and the pitch never ran away meanwhile");
        }

        [Test]
        public void Integration_FullThrottleFromRestLiftsAndLoopsOut_WeightBackLiftsEarlier()
        {
            var m = Model();
            const float dt = 0.01f;
            float force = 1.5f * m.WeightN;        // 1.5 g of thrust, above every lift threshold (forward needs 1.44 g with the squatted geometry)
            float TimeToPitch(float w, float targetPitch)
            {
                float pitch = 0f, rate = 0f, t = 0f;
                for (int i = 0; i < 2000; i++)
                {
                    m.Step(ref pitch, ref rate, force, 0f, 15f, w, dt);
                    t += dt;
                    if (pitch >= targetPitch) return t;
                }
                return -1f;
            }
            float tBack = TimeToPitch(-1f, 20f);
            float tNeutral = TimeToPitch(0f, 20f);
            float tFwd = TimeToPitch(1f, 20f);
            Assert.Greater(tBack, 0f); Assert.Greater(tNeutral, 0f); Assert.Greater(tFwd, 0f);
            Assert.Less(tBack, tNeutral, "weight back reaches 20° sooner");
            Assert.Less(tNeutral, tFwd, "weight forward reaches 20° later");
            Assert.Greater(TimeToPitch(0f, m.Config.LoopOutHardAngleDeg), 0f, "held thrust eventually loops out");
        }

        [Test]
        public void Integration_HoldingTheExactForceBelowBalanceIsUnstable_ButAProportionalThrottleHoldsIt()
        {
            var m = Model();
            float b = m.BalanceAngleDeg(0f);
            float target = b - 6f;
            const float dt = 0.01f;

            // Open loop: the exact holding force from 1° off drifts away (inverted pendulum).
            float hold = m.RequiredDriveForceToHold(target, 0f);
            float pitch = target + 1f, rate = 0f;
            for (int i = 0; i < 300; i++) m.Step(ref pitch, ref rate, hold, 0f, 0f, 0f, dt);
            Assert.Greater(MathUtil.Abs(pitch - target), 3f, "open loop is unstable: " + pitch);

            // Closed loop: proportional + rate feedback on the rear-tyre force (throttle, rear brake when negative)
            // holds within 2° for 5000 steps.
            pitch = target + 5f; rate = 20f;
            float maxErr = 0f;
            for (int i = 0; i < 5000; i++)
            {
                float f = hold + 150f * (target - pitch) - 20f * rate;
                float drive = MathUtil.Clamp(f, 0f, m.MaxTractionForceN);
                float brake = f < 0f ? -f : 0f;
                m.Step(ref pitch, ref rate, drive, brake, 20f, 0f, dt);
                if (i > 300) maxErr = MathUtil.Max(maxErr, MathUtil.Abs(pitch - target));
                Assert.Less(pitch, b + 2f, "the controlled bike never loops out");
            }
            Assert.Less(maxErr, 2f, "closed loop settles; max error " + maxErr);
            Assert.False(float.IsNaN(pitch));
        }

        // ---------------------------------------------------------------- stability flags

        [Test]
        public void Recoverable_AndLoopOut_Flags()
        {
            var m = Model();
            float b = m.BalanceAngleDeg(0f);
            Assert.True(m.IsRecoverable(b - 10f, 30f, 0f));
            Assert.True(m.IsRecoverable(b + 7.9f, 59f, 0f));
            Assert.False(m.IsRecoverable(b + 8.1f, 0f, 0f), "too far past balance");
            Assert.False(m.IsRecoverable(b - 10f, 61f, 0f), "rotating up too fast");

            // The instantaneous loop-out is only the hard angle or the moment balance saying the brake cannot win.
            Assert.False(m.IsLoopOut(b + 7f, 200f, 0f));
            Assert.False(m.IsLoopOut(b + 18.5f, -50f, 0f), "past the old fixed offset but coming back: the brake can still recover, no loop-out");
            Assert.False(m.IsLoopOut(b + 18.5f, 40f, 0f), "at balance + 18 the full brake moment still exceeds gravity's");
            Assert.True(m.CanRearBrakeRecover(b + 18f, 0f, 0f));
            Assert.Less(m.NetMomentWithFullBrakeNm(b + 18f, 0f, 0f, 0f), 0f, "full brake: net nose-down");
            Assert.True(m.IsLoopOut(76f, -100f, 1f), "past the hard angle whatever the rate");
            Assert.False(m.IsLoopOut(74f, 0f, 1f));

            // With the brake authority turned down the moment balance alone calls the loop-out once gravity beats the brake.
            var cfg = m.Config; cfg.RearBrakeAuthority = 0.2f; m.Config = cfg;
            Assert.False(m.CanRearBrakeRecover(b + 18f, 0f, 0f), "a weak brake cannot hold balance + 18");
            Assert.True(m.IsLoopOut(b + 18f, 5f, 0f), "...so a nose-up rotation there is unrecoverable");
            Assert.False(m.IsLoopOut(b + 18f, -5f, 0f), "but a nose-down rotation is never called by the moment rule");
            cfg.LoopOutWhenBrakeCannotRecover = false; m.Config = cfg;
            Assert.False(m.IsLoopOut(b + 18f, 5f, 0f), "the moment rule can be switched off; only the hard angle remains");
            Assert.True(m.IsLoopOut(80f, 5f, 0f));
        }

        // ---------------------------------------------------------------- rider offset & ease

        [Test]
        public void RiderOffset_MatchesSpecRanges_AndLowersComOnlyWhenBack()
        {
            var spec = ReferenceSpec();
            var m = Model(spec);
            m.RiderOffset(1f, out float y, out float z);
            Assert.AreEqual(spec.riderWeightShiftForwardM, z, 1e-6f);
            Assert.AreEqual(0f, y, 1e-6f, "no tuck when forward");
            m.RiderOffset(-1f, out y, out z);
            Assert.AreEqual(-spec.riderWeightShiftM, z, 1e-6f);
            Assert.AreEqual(-spec.riderWeightShiftHeightM, y, 1e-6f, "tucks when back");
            m.RiderOffset(-0.5f, out y, out z);
            Assert.AreEqual(-0.5f * spec.riderWeightShiftM, z, 1e-6f);
            Assert.AreEqual(-0.5f * spec.riderWeightShiftHeightM, y, 1e-6f);
            m.RiderOffset(3f, out _, out z);
            Assert.AreEqual(spec.riderWeightShiftForwardM, z, 1e-6f, "input is clamped");
            m.RiderOffset(-3f, out _, out z);
            Assert.AreEqual(-spec.riderWeightShiftM, z, 1e-6f);
            Assert.AreEqual(spec.cgHeightM - spec.riderWeightShiftHeightM, m.CgHeightM(-1f), 1e-6f);
            Assert.AreEqual(spec.cgHeightM, m.CgHeightM(1f), 1e-6f);
        }

        [Test]
        public void WheelieEase_ScalesRiderRange_AndLiftBias()
        {
            var spec = ReferenceSpec();
            spec.wheelieEase = 2f;
            var m = Model(spec);
            m.RiderOffset(-1f, out _, out float z);
            Assert.AreEqual(-2f * spec.riderWeightShiftM, z, 1e-6f, "ease doubles the fore/aft range");
            Assert.AreEqual(2f * spec.riderWeightShiftM, m.RiderShiftRangeM, 1e-6f);
            Assert.AreEqual(2f * spec.riderWeightShiftForwardM, m.RiderShiftForwardRangeM, 1e-6f, "forward as well");
            var cfg = m.Config; cfg.RiderRangeScale = 0.5f; m.Config = cfg;
            Assert.AreEqual(spec.riderWeightShiftM, m.RiderShiftRangeM, 1e-6f, "RiderRangeScale multiplies on top");
            Assert.AreEqual(spec.riderWeightShiftForwardM, m.RiderShiftForwardRangeM, 1e-6f);

            spec.wheelieEase = 1f;
            Assert.AreEqual(0f, m.LiftBiasMomentNm(1f, 0f), 1e-6f, "stock ease adds nothing");
            spec.wheelieEase = 1.3f;
            float full = m.LiftBiasMomentNm(1f, 0f);
            Assert.Greater(full, 0f, "easier bikes get a nose-up bias on the initial lift");
            Assert.AreEqual(0.3f * 0.35f * m.WeightN * 0.66f, full, 1e-2f);
            Assert.AreEqual(0.5f * full, m.LiftBiasMomentNm(0.5f, 0f), 1e-3f, "scales with throttle");
            Assert.AreEqual(0f, m.LiftBiasMomentNm(0f, 0f), 1e-6f);
            Assert.Greater(m.LiftBiasMomentNm(1f, 5f), 0f);
            Assert.Less(m.LiftBiasMomentNm(1f, 5f), full, "fades with pitch");
            Assert.AreEqual(0f, m.LiftBiasMomentNm(1f, 10f), 1e-6f, "gone at the fade angle: cannot hold a wheelie");
            Assert.AreEqual(0f, m.LiftBiasMomentNm(1f, 40f), 1e-6f);
            spec.wheelieEase = 0.6f;
            Assert.Less(m.LiftBiasMomentNm(1f, 0f), 0f, "harder bikes resist the initial lift");
            spec.wheelieEase = 0f;
            Assert.AreEqual(0.1f, m.Ease, 1e-6f, "ease is floored so the rider keeps some range");
        }

        [Test]
        public void Geometry_ClampsKeepTheModelSane()
        {
            var spec = ReferenceSpec();
            spec.riderWeightShiftM = 5f;
            spec.riderWeightShiftForwardM = 5f;
            spec.riderWeightShiftHeightM = 5f;
            var m = Model(spec);
            Assert.GreaterOrEqual(m.CgFromRearM(-1f), 0.1f);
            Assert.LessOrEqual(m.CgFromRearM(1f), 0.95f * spec.wheelbaseM);
            Assert.GreaterOrEqual(m.CgHeightM(-1f), 0.2f);
            Assert.Greater(m.BalanceAngleDeg(-1f), 0f);
            Assert.Less(m.BalanceAngleDeg(1f), 90f);
            Assert.False(float.IsNaN(m.NetMomentNm(80f, 100f, 1000f, 1000f, 50f, -1f)));
            var n = new BalancePointModel(null);
            Assert.Greater(n.BalanceAngleDeg(0f), 0f, "a null spec falls back to the default bike");
        }

        [Test]
        public void PitchInertia_IncludesParallelAxisTerm_AndAccelFollowsMoment()
        {
            var spec = ReferenceSpec();
            var m = Model(spec);
            float d = m.ComDistanceM(0f);
            float expected = 60f * spec.TotalMassKg / 275f + spec.TotalMassKg * d * d;
            Assert.AreEqual(expected, m.PitchInertiaAboutPivot(0f), 1e-2f);
            float moment = m.NetMomentNm(20f, 10f, 2000f, 0f, 15f, 0f);
            Assert.AreEqual(moment / expected * MathUtil.Rad2Deg, m.PitchAccelDegS2(20f, 10f, 2000f, 0f, 15f, 0f), 1e-3f);
            Assert.AreEqual(m.WeightN * 0.58f, m.MghNm, 1e-2f);
        }
    }
}

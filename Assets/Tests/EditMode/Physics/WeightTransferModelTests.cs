using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Physics
{
    public class WeightTransferModelTests
    {
        static BikeSpec Spec() => new BikeSpec();

        static WeightTransferModel.Output Compute(BikeSpec spec, float ax, PhysicsVec3 rider = default, float speed = 0f, float riderWeight = 0f, float lean = 0f)
        {
            var m = new WeightTransferModel(spec);
            return m.Compute(new WeightTransferModel.Input { LongitudinalAccel = ax, RiderOffset = rider, SpeedMs = speed, RiderWeight = riderWeight, LeanDeg = lean });
        }

        [Test]
        public void Static_LoadsSumToWeight_AndSplitByCgPosition()
        {
            var spec = Spec();
            var o = Compute(spec, 0f);
            float weight = spec.TotalMassKg * MathUtil.Gravity;
            Assert.AreEqual(weight, o.FrontLoadN + o.RearLoadN, 1e-2f);
            Assert.AreEqual(weight * spec.cgRearFraction, o.FrontLoadN, 1e-2f);
            Assert.AreEqual(weight * (1f - spec.cgRearFraction), o.RearLoadN, 1e-2f);
            Assert.AreEqual(spec.cgHeightM, o.CgHeightM, 1e-5f);
            Assert.AreEqual(spec.cgRearFraction * spec.wheelbaseM, o.CgFromRearM, 1e-5f);
            Assert.AreEqual(0f, o.CenterOfMass.X, 1e-6f);
            Assert.AreEqual((spec.cgRearFraction - 0.5f) * spec.wheelbaseM, o.CenterOfMass.Z, 1e-5f);
        }

        [Test]
        public void Braking_ShiftsLoadForward_Acceleration_Rearward()
        {
            var spec = Spec();
            var rest = Compute(spec, 0f);
            var braking = Compute(spec, -8f);
            var accel = Compute(spec, 8f);
            Assert.Greater(braking.FrontLoadN, rest.FrontLoadN);
            Assert.Less(braking.RearLoadN, rest.RearLoadN);
            Assert.Greater(accel.RearLoadN, rest.RearLoadN);
            Assert.Less(accel.FrontLoadN, rest.FrontLoadN);
            float expectedTransfer = spec.TotalMassKg * 8f * spec.cgHeightM / spec.wheelbaseM;
            Assert.AreEqual(expectedTransfer, accel.RearLoadN - rest.RearLoadN, 1e-2f);
            float weight = spec.TotalMassKg * MathUtil.Gravity;
            Assert.AreEqual(weight, braking.FrontLoadN + braking.RearLoadN, 1e-2f);
            Assert.AreEqual(weight, accel.FrontLoadN + accel.RearLoadN, 1e-2f);
        }

        [Test]
        public void Loads_NeverGoNegative_AndWheelLiftsAtLiftAccel()
        {
            var spec = Spec();
            var o = Compute(spec, 0f);
            Assert.AreEqual(MathUtil.Gravity * spec.cgRearFraction * spec.wheelbaseM / spec.cgHeightM, o.LiftAccel, 1e-4f);
            Assert.AreEqual(MathUtil.Gravity * (1f - spec.cgRearFraction) * spec.wheelbaseM / spec.cgHeightM, o.StoppieDecel, 1e-4f);
            var lifted = Compute(spec, o.LiftAccel * 1.5f);
            Assert.AreEqual(0f, lifted.FrontLoadN, 1e-6f);
            Assert.AreEqual(spec.TotalMassKg * MathUtil.Gravity, lifted.RearLoadN, 1e-2f);
            var stoppie = Compute(spec, -o.StoppieDecel * 1.5f);
            Assert.AreEqual(0f, stoppie.RearLoadN, 1e-6f);
            Assert.AreEqual(spec.TotalMassKg * MathUtil.Gravity, stoppie.FrontLoadN, 1e-2f);
        }

        [Test]
        public void RiderOffset_MovesCenterOfMassAndStaticSplit()
        {
            var spec = Spec();
            var neutral = Compute(spec, 0f);
            var back = Compute(spec, 0f, new PhysicsVec3(0f, -0.08f, -0.25f));
            var fwd = Compute(spec, 0f, new PhysicsVec3(0f, 0f, 0.25f));
            Assert.AreEqual(neutral.CenterOfMass.Z - 0.25f, back.CenterOfMass.Z, 1e-5f);
            Assert.AreEqual(neutral.CenterOfMass.Y - 0.08f, back.CenterOfMass.Y, 1e-5f);
            Assert.Less(back.FrontLoadN, neutral.FrontLoadN);
            Assert.Greater(fwd.FrontLoadN, neutral.FrontLoadN);
            Assert.Less(back.LiftAccel, neutral.LiftAccel, "rider back makes the wheelie easier");
            Assert.Greater(fwd.LiftAccel, neutral.LiftAccel);
            var lateral = Compute(spec, 0f, new PhysicsVec3(0.1f, 0f, 0f));
            Assert.AreEqual(0.1f, lateral.CenterOfMass.X, 1e-6f);
        }

        [Test]
        public void HangOff_ShiftsComTowardsTheInsideOfTheLean()
        {
            var spec = Spec();
            var right = Compute(spec, 0f, lean: 40f);
            var left = Compute(spec, 0f, lean: -40f);
            Assert.Greater(right.CenterOfMass.X, 0f);
            Assert.Less(left.CenterOfMass.X, 0f);
            Assert.AreEqual(0.15f * spec.cgHeightM * MathUtil.Sin(40f * MathUtil.Deg2Rad), right.CenterOfMass.X, 1e-5f);
        }

        [Test]
        public void Aero_TuckBlendsCdA()
        {
            var spec = Spec();
            var upright = Compute(spec, 0f, speed: 20f);
            Assert.AreEqual(spec.dragCdAUpright, upright.CdA, 1e-5f);
            Assert.AreEqual(0f, upright.Tuck, 1e-6f);
            var fast = Compute(spec, 0f, speed: 60f);
            Assert.AreEqual(spec.dragCdA, fast.CdA, 1e-5f, "auto tuck at very high speed");
            var back = Compute(spec, 0f, speed: 20f, riderWeight: -1f);
            Assert.AreEqual(spec.dragCdAUpright, back.CdA, 1e-5f, "weight back = sitting up (design §6.8), no free cut in drag");
            var fastBack = Compute(spec, 0f, speed: 60f, riderWeight: -1f);
            Assert.AreEqual(spec.dragCdAUpright, fastBack.CdA, 1e-5f, "and it cancels the automatic tuck");
            var fastHalf = Compute(spec, 0f, speed: 60f, riderWeight: -0.5f);
            Assert.AreEqual(0.5f, fastHalf.Tuck, 1e-5f, "in proportion to the weight shift");
            Assert.AreEqual(fast.CdA, Compute(spec, 0f, speed: 60f, riderWeight: 1f).CdA, 1e-5f, "weight forward keeps the tuck");
            var mid = Compute(spec, 0f, speed: 47.5f);
            Assert.Greater(mid.CdA, spec.dragCdA);
            Assert.Less(mid.CdA, spec.dragCdAUpright);
            var crouched = WeightTransferModel.Settings.Default; crouched.WeightBackTuckFraction = 0.5f;
            Assert.AreEqual(0.5f, new WeightTransferModel(spec, crouched).TuckFraction(60f, -1f), 1e-5f, "tunable: a rider who stays half down");
            Assert.AreEqual(0.5f, new WeightTransferModel(spec, crouched).TuckFraction(10f, -1f), 1e-5f);
        }

        [Test]
        public void SuppliedLateralShift_ReplacesTheModelsOwnHangOff_ZeroIncluded()
        {
            var spec = Spec();
            var m = new WeightTransferModel(spec);
            var own = m.Compute(new WeightTransferModel.Input { LeanDeg = 40f });
            Assert.AreEqual(0.15f * spec.cgHeightM * MathUtil.Sin(40f * MathUtil.Deg2Rad), own.CenterOfMass.X, 1e-5f, "stand-alone: the model's own hang-off");
            var supplied = m.Compute(new WeightTransferModel.Input { LeanDeg = 40f, UseLateralShift = true, LateralShiftM = 0.03f });
            Assert.AreEqual(0.03f, supplied.CenterOfMass.X, 1e-6f, "the caller's shift is used as given");
            var off = m.Compute(new WeightTransferModel.Input { LeanDeg = 40f, UseLateralShift = true, LateralShiftM = 0f });
            Assert.AreEqual(0f, off.CenterOfMass.X, 1e-6f, "a supplied zero switches the hang-off off: it does not fall back to the model's own");
            var withRider = m.Compute(new WeightTransferModel.Input { LeanDeg = 40f, UseLateralShift = true, LateralShiftM = 0f, RiderOffset = new PhysicsVec3(-0.05f, 0f, 0f) });
            Assert.AreEqual(-0.05f, withRider.CenterOfMass.X, 1e-6f, "the rider offset still adds");
        }

        static PhysicsVec3 Cross(PhysicsVec3 a, PhysicsVec3 b) => new PhysicsVec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        [Test]
        public void ShiftTorque_TurnsAFixedCentreBodyLikeOneWhoseCentreHasMoved()
        {
            const float mass = 276f;
            var g = new PhysicsVec3(0f, -9.81f, 0f);
            var shift = new PhysicsVec3(0.03f, -0.04f, -0.2f);
            // Rear and front contact forces (drive, side grip, load), points measured from the fixed centre.
            var rRear = new PhysicsVec3(0f, -0.62f, -0.7f); var fRear = new PhysicsVec3(150f, 2300f, 1500f);
            var rFront = new PhysicsVec3(0f, -0.62f, 0.73f); var fFront = new PhysicsVec3(-90f, 700f, -40f);
            var accel = (fRear + fFront) * (1f / mass) + g;
            var expected = Cross(rRear - shift, fRear) + Cross(rFront - shift, fFront);
            var actual = Cross(rRear, fRear) + Cross(rFront, fFront) + WeightTransferModel.ShiftTorque(shift, accel, g, mass);
            Assert.AreEqual(0f, (expected - actual).Magnitude, 0.05f, "expected " + expected + " got " + actual);
        }

        [Test]
        public void ShiftTorque_WeightBackLiftsTheNose_NothingInFreeFall_AndImpactsAreCapped()
        {
            var g = new PhysicsVec3(0f, -9.81f, 0f);
            var back = new PhysicsVec3(0f, 0f, -0.2f);
            var rest = WeightTransferModel.ShiftTorque(back, PhysicsVec3.Zero, g, 276f);
            Assert.AreEqual(-0.2f * 276f * 9.81f, rest.X, 0.1f, "-X is nose up in Unity's axes");
            Assert.AreEqual(0f, WeightTransferModel.ShiftTorque(back, g, g, 276f).Magnitude, 1e-3f, "in free fall a shifted centre feels nothing");
            float cap = 0.2f * 276f * WeightTransferModel.MaxShiftAccel;
            Assert.LessOrEqual(WeightTransferModel.ShiftTorque(back, new PhysicsVec3(0f, 5000f, 0f), g, 276f).Magnitude, cap * 1.001f, "an impact spike is capped");
            Assert.AreEqual(rest.X, WeightTransferModel.ShiftTorque(back, new PhysicsVec3(0f, float.NaN, 0f), g, 276f).X, 0.1f, "a bad sample never reaches the bike");
        }
    }
}

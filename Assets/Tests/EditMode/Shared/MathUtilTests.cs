using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests
{
    public class MathUtilTests
    {
        [Test] public void Clamp_Clamps() { Assert.AreEqual(1f, MathUtil.Clamp(5f, 0f, 1f)); Assert.AreEqual(0f, MathUtil.Clamp(-5f, 0f, 1f)); }

        [Test] public void WrapAngle_Wraps() { Assert.AreEqual(-170f, MathUtil.WrapAngle(190f), 1e-4f); Assert.AreEqual(170f, MathUtil.WrapAngle(-190f), 1e-4f); }

        [TestCase(180f, -180f)]
        [TestCase(-180f, -180f)]
        [TestCase(540f, -180f)]
        [TestCase(-540f, -180f)]
        [TestCase(179.5f, 179.5f)]
        [TestCase(360f, 0f)]
        [TestCase(-360f, 0f)]
        [TestCase(0f, 0f)]
        public void WrapAngle_RangeIsHalfOpen_MinusOneEightyIncluded(float deg, float expected)
            => Assert.AreEqual(expected, MathUtil.WrapAngle(deg), 1e-4f);

        [Test]
        public void DeltaAngle_TakesTheShortWay()
        {
            Assert.AreEqual(20f, MathUtil.DeltaAngle(170f, -170f), 1e-4f);
            Assert.AreEqual(-20f, MathUtil.DeltaAngle(-170f, 170f), 1e-4f);
            Assert.AreEqual(0f, MathUtil.DeltaAngle(45f, 405f), 1e-4f);
        }

        [Test]
        public void InverseLerp_Remap_SmoothStep_MoveTowards()
        {
            Assert.AreEqual(0.25f, MathUtil.InverseLerp(10f, 50f, 20f), 1e-6f);
            Assert.AreEqual(0f, MathUtil.InverseLerp(10f, 50f, 0f), "clamped below");
            Assert.AreEqual(1f, MathUtil.InverseLerp(10f, 50f, 99f), "clamped above");
            Assert.AreEqual(0.75f, MathUtil.InverseLerp(50f, 10f, 20f), 1e-6f, "descending range");
            Assert.AreEqual(0f, MathUtil.InverseLerp(5f, 5f, 5f), "a degenerate range is 0, never a division by zero");
            Assert.AreEqual(150f, MathUtil.Remap(0.5f, 0f, 1f, 100f, 200f), 1e-4f);
            Assert.AreEqual(100f, MathUtil.Remap(-3f, 0f, 1f, 100f, 200f), 1e-4f, "Remap clamps to the output range");
            Assert.AreEqual(0f, MathUtil.SmoothStep(-1f));
            Assert.AreEqual(1f, MathUtil.SmoothStep(2f));
            Assert.AreEqual(0.5f, MathUtil.SmoothStep(0.5f), 1e-6f);
            Assert.Less(MathUtil.SmoothStep(0.25f), 0.25f, "eases in");
            Assert.AreEqual(0.3f, MathUtil.MoveTowards(0f, 1f, 0.3f), 1e-6f);
            Assert.AreEqual(1f, MathUtil.MoveTowards(0.9f, 1f, 0.3f), "never overshoots");
            Assert.AreEqual(-0.3f, MathUtil.MoveTowards(0f, -1f, 0.3f), 1e-6f);
            Assert.AreEqual(1f, MathUtil.Sign(0f), "Sign(0) is +1, as in Mathf");
        }

        [Test]
        public void Damp_IsFrameRateIndependent_AndInertAtZeroDt()
        {
            float oneStep = MathUtil.Damp(0f, 10f, 4f, 0.1f);
            float x = 0f;
            for (int i = 0; i < 10; i++) x = MathUtil.Damp(x, 10f, 4f, 0.01f);
            Assert.AreEqual(oneStep, x, 1e-3f, "ten 10 ms steps equal one 100 ms step");
            Assert.AreEqual(3f, MathUtil.Damp(3f, 10f, 4f, 0f), "paused frame");
            Assert.AreEqual(3f, MathUtil.Damp(3f, 10f, 4f, -0.02f), "negative dt");
            Assert.AreEqual(3f, MathUtil.Damp(3f, 10f, 0f, 0.02f), "zero rate");
            Assert.AreEqual(3f, MathUtil.Damp(3f, 10f, float.PositiveInfinity, 0f), "infinite rate with dt 0 used to be NaN (0 · ∞)");
            Assert.AreEqual(10f, MathUtil.Damp(3f, 10f, float.PositiveInfinity, 0.01f), "infinite rate snaps");
            Assert.AreEqual(3f, MathUtil.Damp(3f, 10f, 4f, float.NaN), "NaN dt");
        }

        [Test] public void SmoothDamp_ConvergesWithoutOvershoot()
        {
            float v = 0f, x = 0f;
            for (int i = 0; i < 400; i++) { x = MathUtil.SmoothDamp(x, 10f, ref v, 0.3f, 0.01f); Assert.LessOrEqual(x, 10f + 1e-3f); }
            Assert.AreEqual(10f, x, 0.05f);
        }

        [Test]
        public void SmoothDamp_AtZeroDt_KeepsValueAndVelocity_AndNeverProducesNaN()
        {
            // At rest on the target with dt 0 (Time.deltaTime while paused) the overshoot branch used to divide 0 by 0.
            float v = 0f;
            float x = MathUtil.SmoothDamp(5f, 5f, ref v, 0.3f, 0f);
            Assert.AreEqual(5f, x);
            Assert.AreEqual(0f, v);
            x = MathUtil.SmoothDamp(x, 6f, ref v, 0.3f, 0.01f);
            Assert.IsFalse(float.IsNaN(x) || float.IsNaN(v), "the step after the pause is finite");
            Assert.Greater(x, 5f);

            // Mid-flight: a paused frame changes nothing, the motion resumes where it was.
            float v2 = 0f, x2 = 0f;
            for (int i = 0; i < 10; i++) x2 = MathUtil.SmoothDamp(x2, 10f, ref v2, 0.3f, 0.01f);
            float xBefore = x2, vBefore = v2;
            x2 = MathUtil.SmoothDamp(x2, 10f, ref v2, 0.3f, 0f);
            Assert.AreEqual(xBefore, x2);
            Assert.AreEqual(vBefore, v2);
            x2 = MathUtil.SmoothDamp(x2, 10f, ref v2, 0.3f, -1f);
            Assert.AreEqual(xBefore, x2, "negative dt is a paused frame too");
        }

        [Test]
        public void SmoothDamp_RespectsMaxSpeed()
        {
            float v = 0f, x = 0f;
            for (int i = 0; i < 100; i++)
            {
                float next = MathUtil.SmoothDamp(x, 100f, ref v, 0.2f, 0.01f, 5f);
                Assert.LessOrEqual((next - x) / 0.01f, 5f + 1e-2f);
                x = next;
            }
        }

        [Test] public void Curve_InterpolatesAndClamps()
        {
            var c = new Curve((0f, 0f), (10f, 1f), (20f, 0.5f));
            Assert.AreEqual(0.5f, c.Evaluate(5f), 1e-5f);
            Assert.AreEqual(0.75f, c.Evaluate(15f), 1e-5f);
            Assert.AreEqual(0f, c.Evaluate(-5f));
            Assert.AreEqual(0.5f, c.Evaluate(99f));
        }

        [Test]
        public void Curve_SortsItsKeys_AndADuplicateXIsAStep()
        {
            var unsorted = new Curve((20f, 0.5f), (0f, 0f), (10f, 1f));
            Assert.AreEqual(0f, unsorted.MinX);
            Assert.AreEqual(20f, unsorted.MaxX);
            Assert.AreEqual(0.5f, unsorted.Evaluate(5f), 1e-5f);

            var step = new Curve((0f, 0f), (1f, 0f), (1f, 1f), (2f, 1f));
            Assert.AreEqual(0f, step.Evaluate(0.999f), 1e-5f, "below the step");
            Assert.AreEqual(1f, step.Evaluate(1f), 1e-5f, "at the step the later key holds");
            Assert.AreEqual(1f, step.Evaluate(1.5f), 1e-5f);
            Assert.IsFalse(float.IsNaN(step.Evaluate(1f)), "a zero-width span never divides by zero");

            // The sort is stable: the two keys of a step keep the order they were written in, wherever they sit in a long list.
            var keys = new (float x, float y)[40];
            for (int i = 0; i < 40; i++) keys[i] = (39 - i, 0f);
            keys[10] = (7f, 5f); keys[11] = (7f, 9f);   // both at x = 7, written 5 then 9
            keys[32] = (100f, 0f);                      // the key that was at x = 7 moves out of the way
            var longStep = new Curve(keys);
            Assert.AreEqual(9f, longStep.Evaluate(7f), 1e-5f, "the later of the two equal-x keys is the value at and above the step");
        }

        [Test]
        public void Curve_EmptySingleAndUnevenArrays_AreSafe()
        {
            Assert.AreEqual(0f, new Curve().Evaluate(3f));
            Assert.AreEqual(0, new Curve().KeyCount);
            Assert.AreEqual(7f, new Curve((2f, 7f)).Evaluate(-100f));
            Assert.AreEqual(7f, new Curve((2f, 7f)).Evaluate(100f));
            Assert.AreEqual(4f, Curve.Constant(4f).Evaluate(0.3f));
            Assert.AreEqual(5f, Curve.Linear(0f, 0f, 10f, 10f).Evaluate(5f), 1e-5f);

            // A hand-edited asset with one array longer than the other: the extra entries are ignored.
            var uneven = new Curve { keysX = new[] { 0f, 1f, 2f }, keysY = new[] { 10f, 20f } };
            Assert.AreEqual(2, uneven.KeyCount);
            Assert.AreEqual(20f, uneven.Evaluate(5f));
            Assert.AreEqual(15f, uneven.Evaluate(0.5f), 1e-5f);
            var nulled = new Curve { keysX = null, keysY = null };
            Assert.AreEqual(0f, nulled.Evaluate(1f));
            Assert.AreEqual(0, nulled.Clone().KeyCount);
            Assert.AreEqual(2, uneven.Clone().KeyCount);
        }

        [Test]
        public void Curve_Scaled_And_Clone_AreIndependentCopies()
        {
            var c = new Curve((0f, 0f), (10f, 1f));
            var s = c.Scaled(2f, 3f);
            Assert.AreEqual(1.5f, s.Evaluate(10f), 1e-5f);
            Assert.AreEqual(3f, s.Evaluate(20f), 1e-5f);
            var mirrored = c.Scaled(-1f, 1f);
            Assert.AreEqual(-10f, mirrored.MinX);
            Assert.AreEqual(0.5f, mirrored.Evaluate(-5f), 1e-5f, "a negative x scale re-sorts the keys");
            var clone = c.Clone();
            clone.keysY[1] = 99f;
            Assert.AreEqual(1f, c.Evaluate(10f), "the clone owns its arrays");
        }

        [Test] public void Units_RoundTrip() { Assert.AreEqual(100f, Units.MsToKmh(Units.KmhToMs(100f)), 1e-3f); Assert.AreEqual(62.137f, Units.MsToMph(Units.KmhToMs(100f)), 0.01f); }

        [Test]
        public void Units_Display_PowerAndRpm()
        {
            Assert.AreEqual(100f, Units.MsToMph(Units.MphToMs(100f)), 1e-3f);
            Assert.AreEqual(36f, Units.DisplaySpeed(10f, SpeedUnit.Kmh), 1e-4f);
            Assert.AreEqual(22.369f, Units.DisplaySpeed(10f, SpeedUnit.Mph), 1e-3f);
            Assert.AreEqual(1f, Units.DisplayDistance(1609.344f, SpeedUnit.Mph), 1e-5f);
            Assert.AreEqual(1.5f, Units.DisplayDistance(1500f, SpeedUnit.Kmh), 1e-5f);
            Assert.AreEqual("MPH", Units.SpeedLabel(SpeedUnit.Mph));
            Assert.AreEqual("km", Units.DistanceLabel(SpeedUnit.Kmh));
            Assert.AreEqual(6000f, Units.RadPerSecToRpm(Units.RpmToRadPerSec(6000f)), 1e-2f);
            // 100 Nm at 9549.3 rpm is 100 kW.
            Assert.AreEqual(100000f, Units.PowerWatts(100f, 9549.3f), 5f);
        }

        [Test] public void BikeSpec_RpmFromSpeed_IsMonotonicInGear()
        {
            var s = new BikeSpec();
            float r1 = s.GroundSpeedToRpm(20f, 1), r2 = s.GroundSpeedToRpm(20f, 6);
            Assert.Greater(r1, r2);
            Assert.Greater(s.EngineTorque(10000f, 1f), 0f);
            Assert.Less(s.EngineTorque(10000f, 0f), 0f);
        }

        [Test]
        public void BikeSpec_Defaults_AreOneCoherentBike()
        {
            // The default spec is what the controller, the builder and the wheelie system fall back to, and the HUD and
            // the garage show its listed numbers: they must describe the bike the physical fields simulate.
            var s = new BikeSpec();
            float hp = BikeCatalog.CurvePeakPowerWatts(s, out float peakRpm) / Units.HpToWatts;
            Assert.AreEqual(s.peakPowerHp, hp, s.peakPowerHp * 0.02f, "listed power vs the torque curve's peak (" + hp + " hp at " + peakRpm + " rpm)");
            Assert.AreEqual(s.balancePointDeg, BikeCatalog.GeometryBalanceAngleDeg(s), 0.5f, "listed balance point vs atan(a / h)");
            float est = Units.MsToKmh(BikeCatalog.EstimateTopSpeedMs(s));
            Assert.AreEqual(s.topSpeedKmh, est, s.topSpeedKmh * 0.03f, "listed top speed vs the drag-limited estimate");
            float rpmAtTop = s.GroundSpeedToRpm(Units.KmhToMs(s.topSpeedKmh), s.GearCount);
            Assert.LessOrEqual(rpmAtTop, s.redlineRpm, "top gear reaches the listed top speed below the limiter");
            Assert.AreEqual(peakRpm, rpmAtTop, s.redlineRpm * 0.08f, "and near the power peak");
            // Design §6.9 reference litre bike.
            Assert.That(s.peakPowerHp, Is.InRange(180f, 210f));
            Assert.That(s.maxLeanDeg, Is.InRange(55f, 60f));
        }

        [Test]
        public void BikeSpec_Clone_IsADeepCopy()
        {
            var a = new BikeSpec();
            var b = a.Clone();
            b.gearRatios[0] = 9f;
            b.torqueCurve.keysY[0] = 0.01f;
            b.massKg = 1f;
            Assert.AreEqual(2.58f, a.gearRatios[0], 1e-6f);
            Assert.AreEqual(0.55f, a.torqueCurve.keysY[0], 1e-6f);
            Assert.AreEqual(200f, a.massKg);
            var bare = new BikeSpec { torqueCurve = null, gearRatios = null };
            var bareClone = bare.Clone();
            Assert.IsNull(bareClone.torqueCurve);
            Assert.IsNull(bareClone.gearRatios);
            Assert.AreEqual(0, bareClone.GearCount);
            Assert.AreEqual(0f, bareClone.OverallRatio(1), "no gears: neutral");
            Assert.AreEqual(bare.peakTorqueNm, bareClone.EngineTorque(8000f, 1f), 1e-3f, "no curve: flat peak torque");
        }

        [Test]
        public void BikeSpec_MapThrottle_KeepsTheEndStops_AndIsMonotonic()
        {
            foreach (float sharp in new[] { 0.25f, 0.8f, 1f, 1.5f, 4f, 0f, -1f, 100f })
            {
                var s = new BikeSpec { throttleMapSharpness = sharp };
                Assert.AreEqual(0f, s.MapThrottle(0f), "closed stays closed at sharpness " + sharp);
                Assert.AreEqual(1f, s.MapThrottle(1f), "open stays open at sharpness " + sharp);
                Assert.AreEqual(0f, s.MapThrottle(-0.5f));
                Assert.AreEqual(1f, s.MapThrottle(1.5f));
                float prev = 0f;
                for (float t = 0.05f; t < 1f; t += 0.05f)
                {
                    float m = s.MapThrottle(t);
                    Assert.That(m, Is.InRange(0f, 1f));
                    Assert.GreaterOrEqual(m, prev - 1e-6f, "monotonic at sharpness " + sharp);
                    prev = m;
                }
            }
            Assert.Less(new BikeSpec { throttleMapSharpness = 0.8f }.MapThrottle(0.5f), 0.5f, "the soft stock map opens later");
            Assert.AreEqual(0.5f, new BikeSpec { throttleMapSharpness = 1f }.MapThrottle(0.5f), 1e-6f, "sharpness 1 is linear");
            Assert.AreEqual(0.5f, new BikeSpec { throttleMapSharpness = 0f }.MapThrottle(0.5f), 1e-6f, "an unset sharpness is linear");
        }

        [Test]
        public void BikeSpec_Ratios_NeutralAndOutOfRangeGearsAreZero()
        {
            var s = new BikeSpec();
            Assert.AreEqual(0f, s.OverallRatio(0));
            Assert.AreEqual(0f, s.OverallRatio(7));
            Assert.AreEqual(s.primaryRatio * s.gearRatios[0] * s.finalDriveRatio, s.OverallRatio(1), 1e-5f);
            Assert.AreEqual(0f, s.GroundSpeedToRpm(30f, 0), "neutral: the wheel does not turn the engine");
            Assert.AreEqual(275f, s.TotalMassKg);
        }

        [Test]
        public void RiderInput_Clamped_BoundsEveryAxis_AndTurnsNaNIntoZero()
        {
            var r = new RiderInput { Steer = -3f, Throttle = 2f, FrontBrake = -1f, RearBrake = 1.5f, RiderWeight = 9f, Clutch = 0.4f, ShiftUp = true, LookBack = true }.Clamped();
            Assert.AreEqual(-1f, r.Steer); Assert.AreEqual(1f, r.Throttle); Assert.AreEqual(0f, r.FrontBrake);
            Assert.AreEqual(1f, r.RearBrake); Assert.AreEqual(1f, r.RiderWeight); Assert.AreEqual(0.4f, r.Clutch);
            Assert.IsTrue(r.ShiftUp && r.LookBack, "buttons pass through");

            var nan = new RiderInput { Steer = float.NaN, Throttle = float.NaN, FrontBrake = float.NaN, RearBrake = float.NaN, RiderWeight = float.NaN, Clutch = float.NaN }.Clamped();
            Assert.AreEqual(0f, nan.Steer); Assert.AreEqual(0f, nan.Throttle); Assert.AreEqual(0f, nan.FrontBrake);
            Assert.AreEqual(0f, nan.RearBrake); Assert.AreEqual(0f, nan.RiderWeight); Assert.AreEqual(0f, nan.Clutch);
            Assert.AreEqual(1f, new RiderInput { Throttle = float.PositiveInfinity }.Clamped().Throttle);
        }

        [Test]
        public void SurfaceState_BaseGrip_FollowsTheDesignTable()
        {
            Assert.AreEqual(1f, SurfaceState.BaseGrip(SurfaceType.Asphalt));
            Assert.AreEqual(0.7f, SurfaceState.BaseGrip(SurfaceType.Metal), "design §6.6: metal grate 0.7");
            Assert.Less(SurfaceState.BaseGrip(SurfaceType.Grass), SurfaceState.BaseGrip(SurfaceType.PaintedLine));
            var dry = SurfaceState.DryAsphalt;
            Assert.AreEqual(SurfaceType.Asphalt, dry.Type);
            Assert.AreEqual(1f, dry.GripMultiplier);
            Assert.AreEqual(0f, dry.Wetness);
        }
    }
}

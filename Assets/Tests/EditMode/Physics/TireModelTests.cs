using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Physics
{
    public class TireModelTests
    {
        static BikeSpec Spec() => new BikeSpec();

        static TireModel Warm(BikeSpec spec)
        {
            var t = new TireModel(spec);
            for (int i = 0; i < 1000; i++) t.Step(10f, 0.1f);
            return t;
        }

        [Test]
        public void Wet_IsLessGripThanDry()
        {
            var spec = Spec();
            var t = Warm(spec);
            float refLoad = t.RearReferenceLoadN;
            float dry = t.FrictionCoefficient(refLoad, refLoad, 0f, 0f, 1f);
            float wet = t.FrictionCoefficient(refLoad, refLoad, 0f, 1f, 1f);
            Assert.Less(wet, dry);
            Assert.AreEqual(spec.tireGripDry, dry, 1e-4f, "warm, dry, nominal load, upright = spec dry grip");
            Assert.AreEqual(spec.tireGripWet * (1f - t.Config.WetCoolingLoss), wet, 1e-4f);
        }

        [Test]
        public void Wetness_IsCountedOnce_SurfaceTypeGripStripsTheWeatherFactor()
        {
            var spec = Spec();
            var t = Warm(spec);
            float refLoad = t.RearReferenceLoadN;
            // The surface sample carries BaseGrip(asphalt) = 1 × the weather's wet floor (0.62 at W = 1); the tyre owns wetness.
            float weatherFloor = 0.62f;
            float asphaltSample = 1f * weatherFloor;
            Assert.AreEqual(1f, TireModel.SurfaceTypeGrip(asphaltSample, weatherFloor), 1e-6f, "asphalt in the rain is still asphalt");
            Assert.AreEqual(0.6f, TireModel.SurfaceTypeGrip(0.6f * weatherFloor, weatherFloor), 1e-6f, "a painted line keeps its own factor");
            Assert.AreEqual(1f, TireModel.SurfaceTypeGrip(0f, weatherFloor), 1e-6f, "no sample: no surface penalty");
            Assert.AreEqual(0.8f, TireModel.SurfaceTypeGrip(0.8f, 0f), 1e-6f, "no weather: the sample is used as is");

            float dry = t.FrictionCoefficient(refLoad, refLoad, 0f, 0f, TireModel.SurfaceTypeGrip(1f, 1f));
            float wet = t.FrictionCoefficient(refLoad, refLoad, 0f, 1f, TireModel.SurfaceTypeGrip(asphaltSample, weatherFloor));
            float expectedWet = spec.tireGripWet * (1f - t.Config.WetCoolingLoss);
            Assert.AreEqual(expectedWet, wet, 1e-4f, "design test 7: mu(W=1) = mu_peak × the tyre's wet floor, applied once");
            Assert.Greater(wet / dry, 0.55f, "wet grip is ~0.65× dry, not 0.42× (the double-counted value)");
            Assert.Less(wet / dry, 0.75f);
        }

        [Test]
        public void Grip_IsMonotonicNonIncreasingInWetness()
        {
            var t = Warm(Spec());
            float refLoad = t.RearReferenceLoadN;
            float prev = float.MaxValue;
            for (float w = 0f; w <= 1.0001f; w += 0.05f)
            {
                float mu = t.FrictionCoefficient(refLoad, refLoad, 0f, w, 1f);
                Assert.LessOrEqual(mu, prev + 1e-6f, "wetness " + w);
                prev = mu;
            }
        }

        [Test]
        public void LeanPenalty_IsBounded_FlatUpTo45_NonIncreasingBeyond()
        {
            var spec = Spec();
            var t = Warm(spec);
            Assert.AreEqual(1f, t.LeanFactor(0f), 1e-6f);
            Assert.AreEqual(1f, t.LeanFactor(44f), 1e-6f);
            Assert.AreEqual(1f, t.LeanFactor(-30f), 1e-6f);
            Assert.AreEqual(t.Config.LeanPenaltyAtMaxLean, t.LeanFactor(spec.maxLeanDeg), 1e-4f, "~70% at max lean");
            float prev = 1f;
            for (float lean = 45f; lean <= 90f; lean += 1f)
            {
                float f = t.LeanFactor(lean);
                Assert.LessOrEqual(f, prev + 1e-6f);
                Assert.GreaterOrEqual(f, t.Config.LeanPenaltyFloor - 1e-6f);
                Assert.LessOrEqual(f, 1f);
                Assert.AreEqual(f, t.LeanFactor(-lean), 1e-6f);
                prev = f;
            }
        }

        [Test]
        public void LoadSensitivity_LessGripPerNewtonAtHigherLoad()
        {
            var spec = Spec();
            var t = Warm(spec);
            float refLoad = t.FrontReferenceLoadN;
            Assert.AreEqual(1f, t.LoadFactor(refLoad, refLoad), 1e-5f);
            Assert.AreEqual(1f - spec.tireLoadSensitivity, t.LoadFactor(refLoad * 2f, refLoad), 1e-4f, "doubling the load loses the spec's sensitivity");
            Assert.Greater(t.LoadFactor(refLoad * 0.5f, refLoad), 1f);
            float prev = float.MaxValue;
            for (float ratio = 0.25f; ratio <= 4f; ratio += 0.25f)
            {
                float f = t.LoadFactor(refLoad * ratio, refLoad);
                Assert.LessOrEqual(f, prev + 1e-6f);
                prev = f;
            }
            // total force still grows with load
            Assert.Greater(t.LoadFactor(refLoad * 2f, refLoad) * 2f, t.LoadFactor(refLoad, refLoad));
        }

        [Test]
        public void Warmup_RampsFrom85PercentOnlyWhileRolling()
        {
            var spec = Spec();
            var t = new TireModel(spec);
            Assert.AreEqual(t.Config.WarmupStartFactor, t.WarmupFactor, 1e-5f);
            for (int i = 0; i < 100; i++) t.Step(0f, 0.1f);
            Assert.AreEqual(0f, t.Warmup01, 1e-6f, "standing still does not warm the tyres");
            float prev = t.WarmupFactor;
            for (int i = 0; i < 10; i++)
            {
                for (int k = 0; k < 20; k++) t.Step(10f, 0.1f);
                Assert.GreaterOrEqual(t.WarmupFactor, prev);
                prev = t.WarmupFactor;
            }
            Assert.AreEqual(1f, t.Warmup01, 1e-5f, "20 s of riding = fully warm");
            Assert.AreEqual(1f, t.WarmupFactor, 1e-5f);
            t.Reset();
            Assert.AreEqual(0f, t.Warmup01, 1e-6f);
        }

        [Test]
        public void FrictionCurves_ArePositiveAndWellOrdered()
        {
            var spec = Spec();
            var t = Warm(spec);
            foreach (float wet in new[] { 0f, 0.5f, 1f })
            foreach (float lean in new[] { 0f, 50f, 70f })
            foreach (float surface in new[] { 1f, 0.55f, 0.1f })
            {
                var g = t.Evaluate(1300f, t.FrontReferenceLoadN, lean, wet, surface, spec.frontTireStiffness, 0f, 0f);
                Assert.Greater(g.Forward.Stiffness, 0f);
                Assert.Greater(g.Sideways.Stiffness, 0f);
                Assert.Greater(g.Mu, 0f);
                Assert.Greater(g.Forward.ExtremumValue, g.Forward.AsymptoteValue);
                Assert.Greater(g.Forward.AsymptoteSlip, g.Forward.ExtremumSlip);
                Assert.Greater(g.Sideways.ExtremumValue, g.Sideways.AsymptoteValue);
                Assert.Greater(g.Sideways.AsymptoteSlip, g.Sideways.ExtremumSlip);
                Assert.AreEqual(g.Mu, g.Forward.ExtremumValue, 1e-6f);
                Assert.AreEqual(g.Mu, g.Sideways.ExtremumValue, 1e-6f);
            }
            var zero = t.Evaluate(1300f, t.FrontReferenceLoadN, 0f, 0f, 1f, 0f, 0f, 0f);
            Assert.GreaterOrEqual(zero.Forward.Stiffness, t.Config.MinStiffness, "stiffness never collapses to zero");
        }

        [Test]
        public void CombinedSlip_IsOneAtTheFrictionPeak()
        {
            var t = Warm(Spec());
            var g = t.Evaluate(1300f, t.FrontReferenceLoadN, 0f, 0f, 1f, 1f, t.Config.ForwardExtremumSlip, 0f);
            Assert.AreEqual(1f, g.CombinedSlip, 1e-5f);
            g = t.Evaluate(1300f, t.FrontReferenceLoadN, 0f, 0f, 1f, 1f, t.Config.ForwardExtremumSlip, t.Config.SidewaysExtremumSlip);
            Assert.AreEqual(MathUtil.Sqrt(2f), g.CombinedSlip, 1e-5f);
            g = t.Evaluate(1300f, t.FrontReferenceLoadN, 0f, 0f, 1f, 1f, 0f, -0.5f * t.Config.SidewaysExtremumSlip);
            Assert.AreEqual(0.5f, g.CombinedSlip, 1e-5f);
        }

        [Test]
        public void SurfaceGrip_ScalesLinearly()
        {
            var t = Warm(Spec());
            float refLoad = t.RearReferenceLoadN;
            float full = t.FrictionCoefficient(refLoad, refLoad, 0f, 0f, 1f);
            Assert.AreEqual(full * 0.5f, t.FrictionCoefficient(refLoad, refLoad, 0f, 0f, 0.5f), 1e-5f);
        }
    }
}

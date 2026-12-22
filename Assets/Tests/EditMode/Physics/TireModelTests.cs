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
            Assert.AreEqual(t.Config.ForwardExtremumSlip / t.Config.MinStiffness, zero.Forward.ExtremumSlip, 1e-4f, "a zero in data is floored, never a division by zero");
        }

        [Test]
        public void TireStiffness_MovesThePeakToASmallerSlip_AndNeverChangesTheGrip()
        {
            // Unity multiplies the curve's values by WheelFrictionCurve.stiffness. A stiffness handed on as such would raise or
            // lower the peak behind the back of everything that predicts it (the lean limit, the garage's braking distance).
            var t = Warm(Spec());
            float load = t.FrontReferenceLoadN;
            var reference = t.Evaluate(load, load, 0f, 0f, 1f, 1f, 0f, 0f);
            foreach (float stiffness in new[] { 0.85f, 1f, 1.265f })
            {
                var g = t.Evaluate(load, load, 0f, 0f, 1f, stiffness, 0.1f, -0.1f);
                Assert.AreEqual(1f, g.Forward.Stiffness, 0f);
                Assert.AreEqual(1f, g.Sideways.Stiffness, 0f);
                Assert.AreEqual(reference.Mu, g.Forward.Evaluate(g.Forward.ExtremumSlip), 1e-5f, "the peak is mu");
                Assert.AreEqual(reference.Mu, g.Sideways.Evaluate(g.Sideways.ExtremumSlip), 1e-5f);
                Assert.AreEqual(t.Config.ForwardExtremumSlip / stiffness, g.Forward.ExtremumSlip, 1e-5f);
                Assert.AreEqual(t.Config.SidewaysExtremumSlip / stiffness, g.Sideways.ExtremumSlip, 1e-5f);
                Assert.AreEqual(t.Config.ForwardAsymptoteSlip / stiffness, g.Forward.AsymptoteSlip, 1e-5f);
                Assert.AreEqual(0.1f * stiffness, g.ReferredForwardSlip, 1e-6f, "ABS and traction control see the slip as a share of the peak");
                var peak = t.Evaluate(load, load, 0f, 0f, 1f, stiffness, g.Forward.ExtremumSlip, 0f);
                Assert.AreEqual(1f, peak.CombinedSlip, 1e-4f, "1 = the friction peak, whatever the stiffness");
            }
            Assert.Greater(t.Evaluate(load, load, 0f, 0f, 1f, 1.2f, 0f, 0f).Forward.Evaluate(0.05f), reference.Forward.Evaluate(0.05f), "a stiffer tyre grips earlier");
        }

        [Test]
        public void RearGripCarryingAll_IsTheWarmDryGripAtTheWholeWeight()
        {
            foreach (var spec in BikeCatalog.All)
            {
                var t = Warm(spec);
                float weight = spec.TotalMassKg * MathUtil.Gravity;
                Assert.AreEqual(t.FrictionCoefficient(weight, t.RearReferenceLoadN, 0f, 0f, 1f), t.RearGripCarryingAll(), 1e-5f, spec.id);
                Assert.Less(t.RearGripCarryingAll(), spec.tireGripDry, spec.id + ": the extra load costs grip");
            }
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
        [Test]
        public void Evaluate_AndFrictionCoefficient_AreOneFormula_WithOneFloor()
        {
            var t = Warm(Spec());
            float refLoad = t.FrontReferenceLoadN;
            foreach (float lean in new[] { 0f, 30f, 50f, 65f })
                foreach (float wet in new[] { 0f, 0.5f, 1f })
                    foreach (float surface in new[] { 1f, 0.55f, 0.02f, 0f })
                    {
                        float mu = t.FrictionCoefficient(1.4f * refLoad, refLoad, lean, wet, surface);
                        var g = t.Evaluate(1.4f * refLoad, refLoad, lean, wet, surface, 1f, 0f, 0f);
                        Assert.AreEqual(mu, g.Mu, 1e-6f, $"lean {lean} wet {wet} surface {surface}");
                        Assert.GreaterOrEqual(mu, TireModel.MinFrictionCoefficient);
                        Assert.AreEqual(g.Mu, g.Forward.ExtremumValue, 1e-6f);
                    }
            Assert.AreEqual(TireModel.MinFrictionCoefficient, t.FrictionCoefficient(refLoad, refLoad, 0f, 0f, 0f), 1e-6f, "the floor is applied on both paths");
        }

        [Test]
        public void HoldableLean_IsWhereCorneringForceMeetsTheFrictionAtThatLean()
        {
            var spec = Spec();
            var t = Warm(spec);
            float refLoad = t.RearReferenceLoadN;
            foreach (float wet in new[] { 0f, 0.4f, 1f })
                foreach (float surface in new[] { 1f, 0.85f, 0.55f })
                    foreach (float u in new[] { 0.8f, 0.9f, 1f })
                    {
                        float lean = t.HoldableLeanDeg(wet, surface, u);
                        float need = MathUtil.Tan(lean * MathUtil.Deg2Rad);
                        float have = u * t.FrictionCoefficient(refLoad, refLoad, lean, wet, surface);
                        Assert.AreEqual(have, need, 0.005f, $"wet {wet} surface {surface} utilisation {u}: tan(lean) = u x mu(lean)");
                        Assert.Greater(MathUtil.Tan((lean + 1f) * MathUtil.Deg2Rad), u * t.FrictionCoefficient(refLoad, refLoad, lean + 1f, wet, surface), "a degree more is past it");
                    }
            float dryWarm = t.HoldableLeanDeg(0f, 1f, 0.9f);
            float wetWarm = t.HoldableLeanDeg(1f, 1f, 0.9f);
            var cold = new TireModel(spec);
            float dryCold = cold.HoldableLeanDeg(0f, 1f, 0.9f);
            Assert.That(dryWarm, Is.InRange(45f, 49f), "stock tyre, dry and warm");
            Assert.That(dryCold, Is.InRange(42f, 45f), "cold tyres hold less");
            Assert.That(wetWarm, Is.InRange(33f, 38f), "wet holds much less");
            Assert.Less(dryWarm, spec.maxLeanDeg, "the stock tyre cannot hold the mechanical lean limit: grip, not clearance, is the limit");
            Assert.Less(t.HoldableLeanDeg(1f, 0.55f, 0.9f), wetWarm, "a wet painted line holds less still");
            float prev = float.MaxValue;
            for (float w = 0f; w <= 1.0001f; w += 0.1f)
            {
                float lean = t.HoldableLeanDeg(w, 1f, 0.9f);
                Assert.LessOrEqual(lean, prev + 1e-3f, "non-increasing in wetness");
                prev = lean;
            }
            var sticky = spec.Clone(); sticky.tireGripDry = 2.6f;
            Assert.Greater(new TireModel(sticky).HoldableLeanDeg(0f, 1f, 0.9f), 55f, "a sticky enough tyre gets near the mechanical limit");
        }

        [Test]
        public void LocalWeatherGrip_ASheleteredSurfaceIsStrippedWithItsOwnMultiplier()
        {
            // SurfaceProvider: a tunnel deck has 35 % of the weather's wetness and grip lerp(1, weatherGrip, 0.35).
            float weatherGrip = 0.62f, weatherWetness = 1f;
            float tunnelWetness = 0.35f * weatherWetness;
            float tunnelSampleGrip = 1f * MathUtil.Lerp(1f, weatherGrip, 0.35f);          // asphalt x local weather
            float local = TireModel.LocalWeatherGrip(weatherGrip, weatherWetness, tunnelWetness);
            Assert.AreEqual(MathUtil.Lerp(1f, weatherGrip, 0.35f), local, 1e-5f);
            Assert.AreEqual(1f, TireModel.SurfaceTypeGrip(tunnelSampleGrip, local), 1e-5f, "asphalt in a tunnel is asphalt: factor 1, not 1.40");
            Assert.Greater(TireModel.SurfaceTypeGrip(tunnelSampleGrip, weatherGrip), 1.35f, "stripping with the global multiplier is the bug");
            Assert.AreEqual(weatherGrip, TireModel.LocalWeatherGrip(weatherGrip, weatherWetness, weatherWetness), 1e-6f, "open road: the weather's own multiplier");
            Assert.AreEqual(1f, TireModel.LocalWeatherGrip(weatherGrip, weatherWetness, 0f), 1e-6f, "a dry spot carries no weather penalty");
            Assert.AreEqual(1f, TireModel.LocalWeatherGrip(1f, 0f, 0f), 1e-6f, "dry weather");
            Assert.AreEqual(0.8f, TireModel.LocalWeatherGrip(0.8f, 0f, 0.3f), 1e-6f, "no weather wetness to compare with: the multiplier as given");
            Assert.AreEqual(1f, TireModel.LocalWeatherGrip(0f, 1f, 1f), 1e-6f, "no multiplier");

            // And the tyre is then far grippier in the tunnel than in the open: the design's tactical relief.
            var t = Warm(Spec());
            float refLoad = t.RearReferenceLoadN;
            float open = t.FrictionCoefficient(refLoad, refLoad, 0f, weatherWetness, 1f);
            float tunnel = t.FrictionCoefficient(refLoad, refLoad, 0f, tunnelWetness, TireModel.SurfaceTypeGrip(tunnelSampleGrip, local));
            Assert.Greater(tunnel, open * 1.2f);
            Assert.Less(tunnel, t.FrictionCoefficient(refLoad, refLoad, 0f, 0f, 1f), "but not grippier than dry asphalt");
        }

        [Test]
        public void FrictionCurve_RisesToThePeak_FallsToTheSlidingValue_ThenStaysFlat()
        {
            var t = Warm(Spec());
            var g = t.Evaluate(1300f, t.FrontReferenceLoadN, 0f, 0f, 1f, 1f, 0f, 0f);
            var c = g.Forward;
            Assert.AreEqual(0f, c.Evaluate(0f), 1e-6f);
            Assert.AreEqual(c.ExtremumValue, c.Evaluate(c.ExtremumSlip), 1e-5f);
            Assert.AreEqual(c.AsymptoteValue, c.Evaluate(c.AsymptoteSlip), 1e-5f);
            Assert.AreEqual(c.AsymptoteValue, c.Evaluate(5f), 1e-5f);
            Assert.AreEqual(c.Evaluate(0.1f), c.Evaluate(-0.1f), 1e-6f, "magnitude only");
            float prev = 0f;
            for (float slip = 0f; slip <= c.ExtremumSlip + 1e-4f; slip += 0.01f) { float v = c.Evaluate(slip); Assert.GreaterOrEqual(v, prev - 1e-6f); prev = v; }
            for (float slip = c.ExtremumSlip; slip <= 1f; slip += 0.01f) { float v = c.Evaluate(slip); Assert.LessOrEqual(v, prev + 1e-6f); prev = v; }
            Assert.Greater(c.Evaluate(0.5f * c.ExtremumSlip), 0.7f * c.ExtremumValue, "most of the grip is there by half the peak slip");
        }

        [Test]
        public void SetWarmup_SetsTheTemperatureDirectly()
        {
            var spec = Spec();
            var t = new TireModel(spec);
            Assert.AreEqual(t.Config.WarmupStartFactor, t.WarmupFactor, 1e-6f, "as spawned");
            t.SetWarmup01(1f);
            Assert.AreEqual(1f, t.Warmup01, 1e-6f);
            Assert.AreEqual(1f, t.WarmupFactor, 1e-6f);
            t.SetWarmup01(0.5f);
            Assert.AreEqual(0.5f, t.Warmup01, 1e-5f);
            t.Step(10f, spec.tireWarmupS * 0.5f);
            Assert.AreEqual(1f, t.Warmup01, 1e-4f, "and keeps warming from there");
            t.Reset();
            Assert.AreEqual(0f, t.Warmup01, 1e-6f);
            Assert.AreEqual(t.WarmupFactor * (1f - t.Config.WetCoolingLoss), t.TemperatureFactor(1f), 1e-6f);
        }
    }
}

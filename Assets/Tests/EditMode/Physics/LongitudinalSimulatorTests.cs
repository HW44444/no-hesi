using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Physics
{
    /// <summary>
    /// Performance envelope of the stock BikeSpec as predicted by the Core models
    /// (EngineModel + WeightTransferModel + TireModel + drag + rolling resistance, 1-D).
    /// The measured numbers are quoted in Docs/areas/Physics.md.
    /// </summary>
    public class LongitudinalSimulatorTests
    {
        static BikeSpec Spec() => new BikeSpec();

        [Test]
        public void StockBike_ZeroToHundred_InAboutThreeSeconds()
        {
            var sim = new LongitudinalSimulator(Spec());
            float t = sim.TimeToSpeed(0f, Units.KmhToMs(100f));
            Assert.GreaterOrEqual(t, 2.8f, "0-100 km/h too quick: " + t);
            Assert.LessOrEqual(t, 3.6f, "0-100 km/h too slow: " + t);
            Assert.AreEqual(1, sim.Gear, "100 km/h is reached in first gear on a litre bike");
        }

        [Test]
        public void StockBike_ZeroToTwoHundred_InUnderEightSeconds()
        {
            var sim = new LongitudinalSimulator(Spec());
            float t = sim.TimeToSpeed(0f, Units.KmhToMs(200f));
            Assert.GreaterOrEqual(t, 5.5f);
            Assert.LessOrEqual(t, 8.5f, "0-200 km/h: " + t);
        }

        [Test]
        public void StockBike_TopSpeed_Around295Kmh_InTopGear()
        {
            var sim = new LongitudinalSimulator(Spec());
            float top = Units.MsToKmh(sim.TopSpeed());
            Assert.GreaterOrEqual(top, 288f, "top speed " + top);
            Assert.LessOrEqual(top, 302f, "top speed " + top);
            Assert.AreEqual(Spec().GearCount, sim.Gear);
        }

        [Test]
        public void StockBike_FrontBrake_100To0_In40To45Metres()
        {
            var sim = new LongitudinalSimulator(Spec());
            float d = sim.BrakingDistance(Units.KmhToMs(100f), 1f, 0f);
            Assert.GreaterOrEqual(d, 40f, "braking distance " + d);
            Assert.LessOrEqual(d, 45f, "braking distance " + d);
            Assert.Less(sim.Speed, 0.02f);
        }

        [Test]
        public void BothBrakes_StopShorterThanFrontOnly_AndWetIsLonger()
        {
            var sim = new LongitudinalSimulator(Spec());
            float v = Units.KmhToMs(100f);
            float front = sim.BrakingDistance(v, 1f, 0f);
            float both = sim.BrakingDistance(v, 1f, 1f);
            Assert.Less(both, front);
            var wet = new LongitudinalSimulator(Spec());
            var cfg = wet.Config; cfg.Wetness = 1f; cfg.SurfaceGrip = 0.6f; wet.Config = cfg;
            Assert.Greater(wet.BrakingDistance(v, 1f, 0f), front * 1.3f);
        }

        [Test]
        public void Acceleration_IsCappedByWheelieOrGripThreshold_OnDryAsphalt()
        {
            // On the stock spec the rear-grip limit (~1.13 g) and the wheelie threshold (~1.11 g) nearly coincide,
            // so the launch is capped by one or the other through most of first gear and never exceeds the lift accel.
            var sim = new LongitudinalSimulator(Spec());
            sim.Reset(0f);
            int cappedSteps = 0, steps = 0;
            float liftAccel = sim.Weight.Compute(new WeightTransferModel.Input()).LiftAccel;
            while (sim.Speed < 25f && sim.Time < 10f)
            {
                sim.Step(1f, 0f, 0f);
                steps++;
                if (sim.DriveWheelieLimited || sim.DriveGripLimited) cappedSteps++;
                Assert.LessOrEqual(sim.Accel, liftAccel + 1e-3f);
            }
            Assert.Greater(cappedSteps, steps / 4, "a litre bike should hit the traction/wheelie ceiling through most of first gear");
            Assert.Greater(sim.Accel, liftAccel * 0.85f, "at 25 m/s in first the bike is still pinned to the ceiling");
        }

        [Test]
        public void WheelieCeiling_CountsTheDragAboveTheCentreOfMass_AndTheLiftAtTheFront()
        {
            // The controller applies drag 0.1 m above the CoM and thrust at the contact patch, so at speed the front
            // unloads at a thrust below m x LiftAccel; winglets (negative lift) raise it again.
            var spec = Spec();
            var sim = new LongitudinalSimulator(spec);
            var wt = sim.Weight.Compute(new WeightTransferModel.Input { SpeedMs = 30f });
            float m = spec.TotalMassKg;
            float drag = 0.5f * 1.2f * wt.CdA * 30f * 30f, rolling = spec.rollingResistance * m * MathUtil.Gravity;
            float lift = 0.5f * 1.2f * spec.liftCoefficient * 30f * 30f;
            float expected = m * wt.LiftAccel + rolling - drag * 0.1f / wt.CgHeightM - lift * spec.wheelbaseM / wt.CgHeightM;
            Assert.AreEqual(expected, sim.WheelieThrustN(wt, drag, rolling, 30f), 0.5f);
            Assert.Less(sim.WheelieThrustN(wt, drag, rolling, 30f), m * wt.LiftAccel + drag + rolling, "below the old cap, which let the bike out-accelerate its own wheelie threshold");
            Assert.AreEqual(m * wt.LiftAccel, sim.WheelieThrustN(wt, 0f, 0f, 0f), 1e-2f, "at standstill it is the textbook m·g·a/h");
            // At the ceiling the net acceleration is below LiftAccel by exactly the drag's extra leverage.
            float accelAtCap = (expected - drag - rolling) / m;
            Assert.Less(accelAtCap, wt.LiftAccel);

            var winglets = spec.Clone(); winglets.liftCoefficient = -0.03f;
            var simW = new LongitudinalSimulator(winglets);
            Assert.Greater(simW.WheelieThrustN(wt, drag, rolling, 60f), sim.WheelieThrustN(wt, drag, rolling, 60f) + 100f, "downforce at the front axle makes wheelies harder at speed (design §6.8)");

            var cfg = sim.Config; cfg.AeroCentreHeightOffsetM = 0f; sim.Config = cfg;
            Assert.Greater(sim.WheelieThrustN(wt, drag, rolling, 30f), expected, "drag through the CoM has no leverage");
        }

        [Test]
        public void ColdTyres_AsEveryRunStarts_AreSlowerOffTheLineAndLongerToStop()
        {
            // The controller's ResetTo leaves the tyres cold (85 % grip for the first tireWarmupS of riding, design §6.6);
            // the published numbers are for warm tyres. Both are pinned here so neither drifts unnoticed.
            var sim = new LongitudinalSimulator(Spec());
            float v100 = Units.KmhToMs(100f);
            float warm = sim.TimeToSpeed(0f, v100);
            float cold = sim.TimeToSpeed(0f, v100, false);
            Assert.That(warm, Is.InRange(2.8f, 3.3f), "warm 0-100 km/h (the design's scenario-16 window): " + warm);
            Assert.That(cold, Is.InRange(3.3f, 3.8f), "cold 0-100 km/h: " + cold);
            Assert.Greater(cold, warm + 0.3f);
            float warmStop = sim.BrakingDistance(v100, 1f, 1f);
            float coldStop = sim.BrakingDistance(v100, 1f, 1f, false);
            Assert.That(warmStop, Is.InRange(34f, 42f), "warm 100-0 km/h, both brakes (the scenario-16 window): " + warmStop);
            Assert.That(coldStop, Is.InRange(40f, 46f), "cold 100-0 km/h, both brakes: " + coldStop);
            Assert.Greater(coldStop, warmStop + 3f);
            sim.Reset(0f, false);
            Assert.AreEqual(0f, sim.Tires.Warmup01, 1e-6f);
            sim.Reset(0f);
            Assert.AreEqual(1f, sim.Tires.Warmup01, 1e-6f);
        }

        [Test]
        public void WetAndHalfGrip_IsGripLimited()
        {
            var sim = new LongitudinalSimulator(Spec());
            var cfg = sim.Config; cfg.Wetness = 1f; cfg.SurfaceGrip = 0.5f; sim.Config = cfg;
            sim.Reset(0f);
            int gripSteps = 0;
            while (sim.Time < 3f) { sim.Step(1f, 0f, 0f); if (sim.DriveGripLimited) gripSteps++; }
            Assert.Greater(gripSteps, 50, "with half grip the rear tyre, not the wheelie, limits the launch");
            Assert.Greater(sim.TimeToSpeed(0f, Units.KmhToMs(100f)), 3.6f, "0-100 is slower on a wet, slippery road");
        }

        [Test]
        public void Coasting_DeceleratesFromDragRollingAndEngineBraking()
        {
            var sim = new LongitudinalSimulator(Spec());
            sim.Reset(40f);
            for (int i = 0; i < 400; i++) sim.Step(0f, 0f, 0f);
            Assert.Less(sim.Speed, 40f);
            Assert.Greater(sim.Speed, 25f);
            Assert.Less(sim.DriveForceN, 0f, "engine braking at closed throttle");
        }
    }
}

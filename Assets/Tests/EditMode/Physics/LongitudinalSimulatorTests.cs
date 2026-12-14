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
            Assert.Greater(sim.Accel, liftAccel * 0.9f, "at 25 m/s in first the bike is still pinned to the ceiling");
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

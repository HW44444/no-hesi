using NoHesi.Core;
using NoHesi.Core.Traffic;
using NUnit.Framework;

namespace NoHesi.Tests.Traffic
{
    /// <summary>Civilians and police cars: the cars are vehicles in the lane registry, drivers in front of a siren clear the lane when they safely can.</summary>
    public class SirenYieldTests
    {
        const float Dt = 0.01f;

        static TrafficSimHarness.Obstacle Police(float distance, float lane, float speed, bool siren = true)
            => new TrafficSimHarness.Obstacle { Id = 1 << 20, Distance = distance, LateralLanes = lane, Speed = speed, LengthM = 4.9f, WidthM = 1.9f, Siren = siren };

        static TrafficSimHarness Quiet(float reactionS = 0.7f)
        {
            var sim = new TrafficSimHarness { LanesBefore = 3, LanesAfter = 3 };
            sim.Settings.MistakeRateAtMin = 0f; sim.Settings.MistakeRateAtMax = 0f;
            sim.Settings.ReturnToPreferredChance = 0f;
            sim.Settings.SirenReactionS = reactionS;
            return sim;
        }

        [Test]
        public void DriverInFrontOfASiren_SignalsAndMovesRight_BeforeThePoliceGetThere()
        {
            foreach (int seed in new[] { 1, 7, 90, 255, 1234 })
            {
                var sim = Quiet();
                var car = sim.Add(VehicleArchetypeId.Sedan, 60f, 1, 25f, seed);
                sim.Obstacles.Add(Police(0f, 1f, 31f));
                bool signalled = false;
                for (int i = 0; i < 1500; i++)
                {
                    sim.Step(Dt);
                    if (sim.Time < sim.Settings.SirenReactionS) Assert.AreEqual(TrafficSignal.None, car.Out.Signal, "nobody reacts instantly");
                    signalled |= car.Out.Signal == TrafficSignal.Right;
                    Assert.IsFalse(sim.AnyCollision(out _, out _), "seed " + seed + " t=" + sim.Time);
                }
                Assert.IsTrue(signalled);
                Assert.AreEqual(1, car.Brain.YieldCount, "one change, not back and forth; seed " + seed);
                Assert.AreEqual(2, car.Brain.Lane, "to the right");
                Assert.Greater(sim.Obstacles[0].Distance, car.Distance, "the police car is past");
                Assert.AreEqual(25f, car.Speed, 0.5f, "without slowing down for it");
            }
        }

        [Test]
        public void MovesLeft_WhenTheRightLaneIsTakenOrEnds_AndStaysPutWhenBoxedIn()
        {
            var sim = Quiet();
            var car = sim.Add(VehicleArchetypeId.Sedan, 60f, 1, 25f, 3);
            sim.Add(VehicleArchetypeId.Sedan, 61f, 2, 25f, 4);
            sim.Obstacles.Add(Police(20f, 1f, 25f));
            for (int i = 0; i < 1000; i++) sim.Step(Dt);
            Assert.AreEqual(0, car.Brain.Lane, "the right lane is taken beside it");

            sim = Quiet();
            car = sim.Add(VehicleArchetypeId.Sedan, 60f, 1, 25f, 3);
            sim.Add(VehicleArchetypeId.Sedan, 61f, 2, 25f, 4);
            sim.Add(VehicleArchetypeId.Sedan, 59f, 0, 25f, 5);
            sim.Obstacles.Add(Police(20f, 1f, 25f));
            for (int i = 0; i < 1000; i++) sim.Step(Dt);
            Assert.AreEqual(1, car.Brain.Lane);
            Assert.AreEqual(0, car.Brain.YieldCount);
            Assert.AreEqual(25f, car.Speed, 0.5f, "it keeps the pace: slowing down would hold the police up");
        }

        [Test]
        public void WithoutASiren_OrWithTheReactionSwitchedOff_NobodyMakesWay()
        {
            var sim = Quiet();
            var car = sim.Add(VehicleArchetypeId.Sedan, 60f, 1, 25f, 3);
            sim.Obstacles.Add(Police(20f, 1f, 25f, siren: false));
            for (int i = 0; i < 1000; i++) sim.Step(Dt);
            Assert.AreEqual(1, car.Brain.Lane, "a police car on patrol is just another car");

            sim = Quiet(reactionS: 0f);
            car = sim.Add(VehicleArchetypeId.Sedan, 60f, 1, 25f, 3);
            sim.Obstacles.Add(Police(20f, 1f, 25f));
            for (int i = 0; i < 1000; i++) sim.Step(Dt);
            Assert.AreEqual(1, car.Brain.Lane);

            // A siren that falls back (withdrawing), and one out of earshot.
            sim = Quiet();
            car = sim.Add(VehicleArchetypeId.Sedan, 60f, 1, 25f, 3);
            sim.Obstacles.Add(Police(20f, 1f, 18f));
            sim.Obstacles.Add(Police(-60f, 1f, 25f));
            for (int i = 0; i < 1000; i++) sim.Step(Dt);
            Assert.AreEqual(1, car.Brain.Lane);
        }

        [Test]
        public void NobodyOvertakesIntoTheLaneOfASiren_NorIntoAPoliceCar()
        {
            TrafficSimHarness Scene(TrafficSimHarness.Obstacle police)
            {
                var sim = Quiet();
                sim.LanesBefore = sim.LanesAfter = 2;
                var slow = sim.Add(VehicleArchetypeId.SemiTruck, 100f, 1, 15f, 9);
                slow.HoldSpeed = true;
                sim.Add(VehicleArchetypeId.Sedan, 50f, 1, 20f, 3, cruise: 32f);
                if (police != null) sim.Obstacles.Add(police);
                return sim;
            }
            int LeftAfter(TrafficSimHarness sim, float seconds, bool follow)
            {
                for (float t = 0f; t < seconds; t += Dt)
                {
                    if (follow) { sim.Obstacles[0].Speed = sim.Vehicles[1].Speed; }
                    sim.Step(Dt);
                    Assert.IsFalse(sim.AnyCollision(out _, out _));
                }
                return sim.Vehicles[1].Brain.Lane;
            }
            Assert.AreEqual(0, LeftAfter(Scene(null), 20f, false), "an empty left lane is taken");
            Assert.AreEqual(1, LeftAfter(Scene(Police(-5f, 0f, 20f)), 20f, true), "with a siren 50 m back in it the driver waits, although the gap would do");
            Assert.AreEqual(1, LeftAfter(Scene(Police(49f, 0f, 20f, siren: false)), 20f, true), "nor does anybody change lane into a police car");
        }

        [Test]
        public void APoliceCarWorkingThroughDenseTraffic_CausesNoCollisions()
        {
            var sim = new TrafficSimHarness { LanesBefore = 3, LanesAfter = 3, Difficulty = 0.8f };
            var rng = new TrafficRng(77);
            for (int i = 0; i < 24; i++)
            {
                var id = (VehicleArchetypeId)rng.RangeInt(0, VehicleCatalog.Count);
                var a = VehicleCatalog.Get(id);
                sim.Add(id, 100f + i * 40f, rng.RangeInt(0, 3), a.CruiseSpeedMeanMs, 900 + i, cruise: a.CruiseSpeedMeanMs * rng.Range(0.9f, 1.1f));
            }
            var police = Police(0f, 1f, 35f);
            sim.Obstacles.Add(police);
            int yields = 0;
            for (int step = 0; step < 30000; step++)
            {
                // The police car: IDM behind whoever is in its lane, starting again at the back once it is through.
                float gap = float.PositiveInfinity, lead = 0f, rear = float.PositiveInfinity, front = float.NegativeInfinity;
                foreach (var v in sim.Vehicles)
                {
                    rear = MathUtil.Min(rear, v.Distance); front = MathUtil.Max(front, v.Distance);
                    if (v.Distance < police.Distance || MathUtil.Abs(sim.LateralLanes(v) - 1f) > 0.6f) continue;
                    float g = v.Distance - police.Distance - (v.Archetype.LengthM + police.LengthM) * 0.5f;
                    if (g < gap) { gap = g; lead = v.Speed; }
                }
                if (police.Distance > front + 100f) { police.Distance = rear - 150f; police.Speed = 35f; }
                float accel = IdmModel.Acceleration(police.Speed, 38f, gap, float.IsInfinity(gap) ? 0f : police.Speed - lead, 4f, 6f, 2f, 0.6f);
                police.Speed = MathUtil.Max(0f, police.Speed + MathUtil.Clamp(accel, -9.5f, 4f) * Dt);
                sim.Step(Dt);
                Assert.IsFalse(sim.AnyCollision(out int a, out int b), $"{a} and {b} at t={sim.Time:F1}");
            }
            foreach (var v in sim.Vehicles) yields += v.Brain.YieldCount;
            Assert.Greater(yields, 5, "drivers did make way");
        }
    }
}

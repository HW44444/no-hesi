using NoHesi.Core;
using NoHesi.Core.Traffic;
using NUnit.Framework;

namespace NoHesi.Tests.Traffic
{
    public class SpawnPolicyTests
    {
        readonly SpawnPolicy policy = new SpawnPolicy(new SpawnPolicySettings());

        [TestCase(0f, 6f)]
        [TestCase(0.5f, 11f)]
        [TestCase(1f, 16f)]
        [TestCase(1.7f, 16f)]
        [TestCase(-1f, 6f)]
        public void DensityIsLinearAndClamped(float difficulty, float expected)
        {
            Assert.AreEqual(expected, policy.DensityPerKmPerLane(difficulty), 1e-4f);
        }

        [Test]
        public void DensityAndSpeedVariationAreMonotonic()
        {
            float prevD = -1f, prevV = -1f;
            for (float d = 0f; d <= 1.0001f; d += 0.05f)
            {
                float dens = policy.DensityPerKmPerLane(d), var = policy.SpeedVariation(d);
                Assert.GreaterOrEqual(dens, prevD); Assert.GreaterOrEqual(var, prevV);
                prevD = dens; prevV = var;
            }
            Assert.AreEqual(0.06f, policy.SpeedVariation(0f), 1e-5f);
            Assert.AreEqual(0.18f, policy.SpeedVariation(1f), 1e-5f);
        }

        [Test]
        public void TargetsFollowDensityLanesAndWindow()
        {
            // Ahead: full density to 420 m, thinning out to the 580 m edge = 500 m. 6 veh/km/lane × 3 lanes × 0.5 km = 9.
            Assert.AreEqual(500f, policy.AheadWindowM, 1e-3f);
            Assert.AreEqual(9, policy.TargetAhead(0f, 3f));
            Assert.AreEqual(24, policy.TargetAhead(1f, 3f));
            Assert.AreEqual(20, policy.TargetAhead(1f, 2.5f), "a drop halfway the window counts for half a lane");
            // Behind: 16 × 3 × 0.23 = 11.04 → 11
            Assert.AreEqual(11, policy.TargetBehind(1f, 3f));
            Assert.AreEqual((int)MathUtil.Round(35 * 0.15f), policy.OncomingTargetCount(1f, 3f));
        }

        [Test]
        public void CruiseSpeedSamplesStayInRangeAndCentreOnTheMean()
        {
            var a = VehicleCatalog.Get(VehicleArchetypeId.Sedan);
            var rng = new TrafficRng(42);
            double sum = 0; int n = 20000; float min = float.MaxValue, max = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                float v = policy.SampleCruiseSpeed(a, 0.5f, ref rng);
                sum += v; if (v < min) min = v; if (v > max) max = v;
                Assert.That(v, Is.InRange(a.CruiseSpeedMinMs * 0.9f, a.CruiseSpeedMaxMs * 1.1f));
            }
            Assert.AreEqual(a.CruiseSpeedMeanMs, sum / n, a.CruiseSpeedMeanMs * 0.01f);
            Assert.Less(max - min, a.CruiseSpeedMeanMs * 0.12f * 2f * 2f + 0.1f, "clamped to ±2σ");
            Assert.Greater(max - min, a.CruiseSpeedMeanMs * 0.12f * 2f, "spread actually used");
        }

        [Test]
        public void SpeedSpreadGrowsWithDifficulty()
        {
            var a = VehicleCatalog.Get(VehicleArchetypeId.CompactCar);
            Assert.Less(Spread(a, 0f), Spread(a, 1f));
        }

        float Spread(VehicleArchetype a, float d)
        {
            var rng = new TrafficRng(9);
            double sum = 0, sq = 0; int n = 5000;
            for (int i = 0; i < n; i++) { float v = policy.SampleCruiseSpeed(a, d, ref rng); sum += v; sq += v * v; }
            double mean = sum / n;
            return (float)System.Math.Sqrt(sq / n - mean * mean);
        }

        [Test]
        public void DespawnAndExclusionRules()
        {
            Assert.IsTrue(policy.ShouldDespawn(-251f));
            Assert.IsFalse(policy.ShouldDespawn(-249f));
            Assert.IsTrue(policy.ShouldDespawn(601f));
            Assert.IsFalse(policy.ShouldDespawn(599f));
            Assert.IsTrue(policy.InsidePlayerExclusion(20f));
            Assert.IsTrue(policy.InsidePlayerExclusion(-20f));
            Assert.IsFalse(policy.InsidePlayerExclusion(60f));
            Assert.IsTrue(policy.ShouldDespawnOncoming(-81f));
            Assert.IsFalse(policy.ShouldDespawnOncoming(300f));
        }

        [Test]
        public void OnlyTheFirstFillUsesTheRoadInView()
        {
            var rng = new TrafficRng(5);
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < 5000; i++)
            {
                Assert.That(policy.SampleSpawnOffset(ref rng, false, false), Is.InRange(420f, 580f), "replacements enter at the far edge");
                Assert.That(-policy.SampleSpawnOffset(ref rng, true, false), Is.InRange(140f, 230f), "or well behind the player");
                float first = policy.SampleSpawnOffset(ref rng, false, true);
                Assert.That(first, Is.InRange(90f, 580f));
                nearest = MathUtil.Min(nearest, first);
                Assert.That(-policy.SampleSpawnOffset(ref rng, true, true), Is.InRange(45f, 230f));
            }
            Assert.Less(nearest, 100f);
            Assert.IsFalse(policy.ShouldDespawn(policy.SpawnEdgeM));
        }

        [Test]
        public void SpawnGapCoversTheSpeedDifference()
        {
            Assert.AreEqual(10f, policy.RequiredSpawnGap(5f, 5f, 2.5f), 1e-4f, "absolute floor");
            Assert.AreEqual(30f, policy.RequiredSpawnGap(30f, 30f, 2.5f), 1e-4f, "1 s headway at matched speed (design §9.7)");
            Assert.AreEqual(30f, policy.RequiredSpawnGap(30f, 40f, 2.5f), 1e-4f, "a faster vehicle in front needs no more");
            Assert.AreEqual(47f + 25f * 25f / 6f, policy.RequiredSpawnGap(47f, 22f, 3f), 1e-3f);

            var sedan = VehicleCatalog.Get(VehicleArchetypeId.Sedan);
            var semi = VehicleCatalog.Get(VehicleArchetypeId.SemiTruck);
            Assert.IsTrue(policy.TryFitSpeed(LaneGaps.Empty, sedan, 32f, out float speed));
            Assert.AreEqual(32f, speed, "free road: cruise speed");
            Assert.IsTrue(policy.TryFitSpeed(LaneGaps.Of(45f, 23f, float.PositiveInfinity, 0f), sedan, 32f, out speed));
            Assert.AreEqual(25f, speed, 1e-4f, "behind a slower leader: about its speed");
            Assert.IsFalse(policy.TryFitSpeed(LaneGaps.Of(50f, 0f, float.PositiveInfinity, 0f), sedan, 31f, out _), "50 m behind a stopped player");
            var fastBehind = LaneGaps.Of(float.PositiveInfinity, 0f, 60f, 47f);
            fastBehind.BehindBrakeMs2 = 3f;
            Assert.IsFalse(policy.TryFitSpeed(fastBehind, semi, 22f, out _), "a sports car could not stop for this truck");
            fastBehind.GapBehind = 160f;
            Assert.IsTrue(policy.TryFitSpeed(fastBehind, semi, 22f, out _));
        }

        [Test]
        public void ASpawnNeverForcesTheVehicleBehindIntoAnEmergency()
        {
            // The tightest spawns the rule allows, for every pair of archetypes: the one behind copes without a panic stop.
            for (int r = 0; r < VehicleCatalog.Count; r++)
                for (int f = 0; f < VehicleCatalog.Count; f++)
                {
                    var rear = VehicleCatalog.Get(r); var front = VehicleCatalog.Get(f);
                    float vr = rear.CruiseSpeedMaxMs, vf = front.CruiseSpeedMinMs;
                    var sim = new TrafficSimHarness { LanesBefore = 1, LanesAfter = 1 };
                    float centres = policy.RequiredSpawnGap(vr, vf, rear.ComfortBrakeMs2) + rear.HalfLength + front.HalfLength;
                    var lead = sim.Add(front.Id, centres, 0, vf, 1);
                    var follow = sim.Add(rear.Id, 0f, 0, vr, 2);
                    float hardest = 0f;
                    for (int i = 0; i < 3000; i++)
                    {
                        sim.Step(0.01f);
                        Assert.Greater(TrafficSimHarness.Gap(lead, follow), 0.5f, rear.Name + " behind a new " + front.Name);
                        if (follow.Out.Mistake == MistakeKind.None) hardest = MathUtil.Min(hardest, follow.Out.Acceleration);
                    }
                    Assert.GreaterOrEqual(hardest, -(rear.ComfortBrakeMs2 + 2f), rear.Name + " behind a new " + front.Name + ": well short of an emergency stop");
                }
        }

        [TestCase(30f, 0.5f)]
        [TestCase(45f, 0f)]
        [TestCase(45f, 0.5f)]
        [TestCase(45f, 1f)]
        [TestCase(60f, 0.5f)]
        [TestCase(75f, 1f)]
        public void DensityAheadMatchesTheDesignAndNothingPopsUpInView(float playerSpeed, float difficulty)
        {
            // The runtime's spawn loop over the real policy, three lanes.
            const int lanes = 3;
            const float dt = 0.02f;
            // Four independent scenes: the density of a single one scatters by several percent from seed to seed.
            float nearestLate = float.PositiveInfinity;
            double densitySum = 0; int samples = 0;
            foreach (int seed in new[] { 31, 32, 33, 34 })
            {
                var sim = new TrafficSimHarness { LanesBefore = lanes, LanesAfter = lanes, Difficulty = difficulty };
                var player = new TrafficSimHarness.Obstacle { Speed = playerSpeed, LateralLanes = 0.5f };
                sim.Obstacles.Add(player);
                var rng = new TrafficRng(seed);
                for (int step = 0; step < 4000; step++)
                {
                    sim.Vehicles.RemoveAll(v => policy.ShouldDespawn(v.Distance - player.Distance));
                    sim.Step(dt);
                    int ahead = 0, behind = 0, inWindow = 0;
                    foreach (var v in sim.Vehicles)
                    {
                        float o = v.Distance - player.Distance;
                        if (o < 0f) behind++; else if (policy.CountsAhead(o, v.Speed, playerSpeed)) ahead++;
                        if (o >= 0f && o <= 420f) inWindow++;
                    }
                    bool first = step == 0;
                    for (int n = 0; n < (first ? 400 : 12) && (ahead < policy.TargetAhead(difficulty, lanes) || behind < policy.TargetBehind(difficulty, lanes)); n++)
                    {
                        bool wantBehind = behind < policy.TargetBehind(difficulty, lanes), wantAhead = ahead < policy.TargetAhead(difficulty, lanes);
                        bool back = wantBehind && (!wantAhead || rng.NextFloat() < policy.Settings.SpawnBehindShare);
                        if (!back && !wantAhead) continue;
                        float offset = policy.SampleSpawnOffset(ref rng, back, first);
                        var a = VehicleCatalog.Pick(ref rng, difficulty, lanes);
                        float cruise = policy.SampleCruiseSpeed(a, difficulty, ref rng);
                        if (back && cruise < playerSpeed * 1.05f) continue;
                        int lane = VehicleCatalog.PickSpawnLane(a, lanes, ref rng);
                        var gaps = GapsIn(sim, lane, player.Distance + offset, a.LengthM, player);
                        if (!policy.TryFitSpeed(in gaps, a, cruise, out float speed)) continue;
                        sim.Add(a.Id, player.Distance + offset, lane, speed, (int)rng.NextUInt(), cruise);
                        if (back) behind++; else ahead++;
                        if (!first && !back) nearestLate = MathUtil.Min(nearestLate, offset);
                    }
                    if (step > 1500) { densitySum += inWindow / (0.42 * lanes); samples++; }
                }
            }
            Assert.GreaterOrEqual(nearestLate, 420f, "nothing appears in view after the first fill");
            float target = policy.DensityPerKmPerLane(difficulty);
            Assert.AreEqual(target, densitySum / samples, target * 0.15f, "vehicles per km per lane over the 420 m ahead");
        }

        static LaneGaps GapsIn(TrafficSimHarness sim, int lane, float distance, float length, TrafficSimHarness.Obstacle player)
        {
            var g = LaneGaps.Empty;
            foreach (var v in sim.Vehicles)
            {
                if (System.Math.Abs(sim.LateralLanes(v) - lane) > 0.8f) continue;
                Closest(ref g, v.Distance - distance, (v.Archetype.LengthM + length) * 0.5f, v.Speed, v.Archetype.ComfortBrakeMs2);
            }
            if (System.Math.Abs(player.LateralLanes - lane) < 0.7f) Closest(ref g, player.Distance - distance, (player.LengthM + length) * 0.5f, player.Speed, 8f);
            return g;
        }

        static void Closest(ref LaneGaps g, float rel, float halfLengths, float speed, float brake)
        {
            float gap = System.Math.Abs(rel) - halfLengths;
            if (rel > 0f && gap < g.GapAhead) { g.GapAhead = gap; g.AheadSpeed = speed; }
            if (rel <= 0f && gap < g.GapBehind) { g.GapBehind = gap; g.BehindSpeed = speed; g.BehindBrakeMs2 = brake; }
        }
    }
}

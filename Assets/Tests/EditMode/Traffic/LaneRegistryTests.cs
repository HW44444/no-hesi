using NoHesi.Core.Traffic;
using NUnit.Framework;

namespace NoHesi.Tests.Traffic
{
    public class LaneRegistryTests
    {
        static LaneEntry E(int id, int lane, float d, float speed, float length = 4f, int target = -1, bool moving = false, bool signalling = false)
            => new LaneEntry { Id = id, Lane = lane, TargetLane = target < 0 ? lane : target, Distance = d, Speed = speed, Length = length, MovingLaterally = moving, Signalling = signalling };

        [Test]
        public void GapsAreBumperToBumperAndSortedRegardlessOfInsertionOrder()
        {
            var r = new LaneRegistry(4);
            r.Clear(3);
            int c = r.Add(E(3, 1, 300f, 20f, 6f));
            int a = r.Add(E(1, 1, 100f, 30f, 4f));
            int b = r.Add(E(2, 1, 150f, 25f, 4f));
            r.Add(E(4, 0, 120f, 35f, 4f));
            r.Build();
            var g = r.QueryOwnLane(a);
            Assert.AreEqual(150f - 2f - (100f + 2f), g.GapAhead, 1e-4f);
            Assert.AreEqual(25f, g.AheadSpeed);
            Assert.IsTrue(float.IsPositiveInfinity(g.GapBehind));
            g = r.QueryOwnLane(b);
            Assert.AreEqual(300f - 3f - 152f, g.GapAhead, 1e-4f);
            Assert.AreEqual(148f - 102f, g.GapBehind, 1e-4f);
            Assert.AreEqual(30f, g.BehindSpeed);
            g = r.QueryOwnLane(c);
            Assert.IsTrue(float.IsPositiveInfinity(g.GapAhead));
            Assert.AreEqual(297f - 152f, g.GapBehind, 1e-4f);
            // Neighbour lane query from lane 1 vehicle b into lane 0.
            g = r.Query(b, 0);
            Assert.IsTrue(g.Exists);
            Assert.IsTrue(float.IsPositiveInfinity(g.GapAhead));
            Assert.AreEqual(148f - 122f, g.GapBehind, 1e-4f);
            Assert.IsFalse(r.Query(b, 3).Exists, "lane out of range");
            Assert.AreEqual(3, r.LaneVehicleCount(1));
            Assert.AreEqual(1, r.LaneVehicleCount(0));
            Assert.AreEqual(0, r.LaneVehicleCount(2));
        }

        [Test]
        public void MovingVehicleOccupiesBothLanesAndSignallingIsVisible()
        {
            var r = new LaneRegistry(8);
            r.Clear(2);
            int mover = r.Add(E(1, 0, 100f, 30f, 4f, target: 1, moving: true));
            int follower = r.Add(E(2, 1, 80f, 32f, 4f));
            int signaller = r.Add(E(3, 0, 130f, 28f, 4f, target: 1, signalling: true));
            r.Build();
            var g = r.QueryOwnLane(follower);
            Assert.AreEqual(98f - 82f, g.GapAhead, 1e-4f, "the mover is seen as the leader in lane 1");
            Assert.AreEqual(2, r.LaneVehicleCount(1));
            Assert.IsTrue(r.SignallingInto(follower, 1, 10f, 60f));
            Assert.IsFalse(r.SignallingInto(follower, 1, 10f, 20f), "too far ahead for the window");
            Assert.IsFalse(r.SignallingInto(signaller, 1, 10f, 60f), "never yourself");
            Assert.IsFalse(r.SignallingInto(mover, 0, 10f, 60f), "nobody signals into lane 0");
        }

        [Test]
        public void IsGapFreeChecksBothNeighbours()
        {
            var r = new LaneRegistry(8);
            r.Clear(2);
            r.Add(E(1, 0, 100f, 30f, 4f));
            r.Add(E(2, 0, 200f, 30f, 4f));
            r.Build();
            Assert.IsTrue(r.IsGapFree(0, 150f, 4f, 40f, out float ahead, out float behind));
            Assert.AreEqual(198f - 152f, ahead, 1e-4f);
            Assert.AreEqual(148f - 102f, behind, 1e-4f);
            Assert.IsFalse(r.IsGapFree(0, 150f, 4f, 47f, out _, out _));
            Assert.IsFalse(r.IsGapFree(0, 110f, 4f, 10f, out _, out behind));
            Assert.AreEqual(108f - 102f, behind, 1e-4f);
            Assert.IsTrue(r.IsGapFree(1, 150f, 4f, 1000f, out ahead, out behind), "empty lane");
            Assert.IsTrue(float.IsPositiveInfinity(ahead) && float.IsPositiveInfinity(behind));
            Assert.IsFalse(r.IsGapFree(2, 150f, 4f, 1f, out _, out _), "lane does not exist");
        }

        [Test]
        public void RebuildingManyTimesWithRandomOrderKeepsLanesSorted()
        {
            var r = new LaneRegistry(8);
            var rng = new TrafficRng(11);
            for (int step = 0; step < 500; step++)
            {
                r.Clear(4);
                int n = 40 + rng.RangeInt(0, 40);
                for (int i = 0; i < n; i++) r.Add(E(i, rng.RangeInt(0, 4), rng.Range(0f, 1000f), 30f, 4f));
                r.Build();
                for (int lane = 0; lane < 4; lane++)
                {
                    float prev = float.NegativeInfinity;
                    for (int i = 0; i < r.LaneVehicleCount(lane); i++)
                    {
                        float d = r.Entry(r.LaneEntryAt(lane, i)).Distance;
                        Assert.GreaterOrEqual(d, prev); prev = d;
                    }
                }
                // Spot-check one query against brute force.
                int me = rng.RangeInt(0, n);
                ref var self = ref r.Entry(me);
                var g = r.QueryOwnLane(me);
                float bestAhead = float.PositiveInfinity, bestBehind = float.PositiveInfinity;
                for (int i = 0; i < n; i++)
                {
                    if (i == me) continue;
                    ref var o = ref r.Entry(i);
                    if (o.Lane != self.Lane) continue;
                    if (o.Distance > self.Distance) bestAhead = System.Math.Min(bestAhead, o.Rear - self.Front);
                    else bestBehind = System.Math.Min(bestBehind, self.Rear - o.Front);
                }
                Assert.AreEqual(bestAhead, g.GapAhead, 1e-3f);
                Assert.AreEqual(bestBehind, g.GapBehind, 1e-3f);
            }
        }

        [Test]
        public void GrowsBeyondInitialCapacity()
        {
            var r = new LaneRegistry(8);
            r.Clear(1);
            for (int i = 0; i < 100; i++) r.Add(E(i, 0, i * 10f, 20f));
            r.Build();
            Assert.AreEqual(100, r.Count);
            Assert.AreEqual(6f, r.QueryOwnLane(50).GapAhead, 1e-4f);
        }
    }
}

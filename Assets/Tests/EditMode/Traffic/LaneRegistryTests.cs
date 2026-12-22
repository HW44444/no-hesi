using NoHesi.Core;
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
        public void GapsAtAnEmptySpotReportBothNeighbours()
        {
            var r = new LaneRegistry(8);
            r.Clear(2);
            r.Add(E(1, 0, 100f, 30f, 4f));
            r.Add(E(2, 0, 200f, 25f, 4f));
            r.Build();
            var g = r.GapsAt(0, 150f, 4f);
            Assert.AreEqual(198f - 152f, g.GapAhead, 1e-4f);
            Assert.AreEqual(25f, g.AheadSpeed);
            Assert.AreEqual(148f - 102f, g.GapBehind, 1e-4f);
            Assert.AreEqual(30f, g.BehindSpeed);
            Assert.IsFalse(g.VehicleAlongside);
            g = r.GapsAt(0, 103f, 4f);
            Assert.Less(g.GapBehind, 0f);
            Assert.IsTrue(g.VehicleAlongside);
            g = r.GapsAt(1, 150f, 4f);
            Assert.IsTrue(g.Exists && float.IsPositiveInfinity(g.GapAhead) && float.IsPositiveInfinity(g.GapBehind), "empty lane");
            Assert.IsFalse(r.GapsAt(2, 150f, 4f).Exists, "lane does not exist");
        }

        [Test]
        public void TheNearestBumperCountsNotTheNearestCentre()
        {
            // A bike 14 m ahead in lane 1 and a semi centred 16 m ahead that is moving into the lane: the semi's tail is nearer.
            var r = new LaneRegistry(8);
            r.Clear(3);
            int me = r.Add(E(1, 1, 100f, 25f, 4f));
            r.Add(E(2, 1, 114f, 25f, 2f));
            r.Add(E(3, 2, 116f, 22f, 18f, target: 1, moving: true));
            r.Build();
            var g = r.QueryOwnLane(me);
            Assert.AreEqual(116f - 9f - 102f, g.GapAhead, 1e-4f);
            Assert.AreEqual(22f, g.AheadSpeed);
        }

        static LaneEntry Body(int id, int lane, float distance, float lateralFromLaneCentre, float halfWidth, float length = 4.8f, float speed = 30f)
        {
            float lateral = (lane + 0.5f) * 3.6f + lateralFromLaneCentre;
            return new LaneEntry { Id = id, Lane = lane, TargetLane = lane, Distance = distance, Speed = speed, Length = length, HalfWidth = halfWidth, Lateral = lateral, HeadingLateral = lateral };
        }

        [Test]
        public void ABikeOnTheLaneLineIsInNobodysWayButOccupiesBothLanes()
        {
            var r = new LaneRegistry(8);
            r.Clear(3);
            int car = r.Add(Body(1, 1, 100f, 0f, 0.925f));
            r.Add(Body(-1, 1, 101f, 1.7f, 0.4f, 2.1f, 45f));   // the player squeezes past, its centre already ahead of the car's
            r.Add(Body(2, 1, 160f, 0f, 0.925f, 4.8f, 28f));
            r.Build();
            var inp = BrainInputs.FreeRoad(30f, 3);
            r.Sense(car, 1, 3, 10f, 60f, ref inp);
            Assert.AreEqual(160f - 2.4f - 102.4f, inp.GapAhead, 1e-3f, "the car follows the next vehicle in its lane, not the bike beside it");
            Assert.AreEqual(28f, inp.LeaderSpeed);
            Assert.IsFalse(inp.PathLeader.Exists);
            Assert.Less(inp.Own.GapAhead, 0f, "the bike does occupy lane 1...");
            Assert.Less(inp.Right.GapAhead, 0f, "...and lane 2: nobody changes lane into it");
            Assert.IsFalse(inp.Right.VehicleAlongside, "the player is not a vehicle a merger waits for");

            // Same place, but right in front of the bumper with less room beside it: now it is a leader.
            r.Clear(3);
            car = r.Add(Body(1, 1, 100f, 0f, 0.925f));
            r.Add(Body(-1, 1, 112f, 1.0f, 0.4f, 2.1f, 25f));
            r.Build();
            r.Sense(car, 1, 3, 10f, 60f, ref inp);
            Assert.AreEqual(112f - 1.05f - 102.4f, inp.GapAhead, 1e-3f);
        }

        [Test]
        public void SenseSeparatesTheLeaderInTheWayFromTheOneWeSteerTowards()
        {
            var r = new LaneRegistry(8);
            r.Clear(3);
            var mover = Body(1, 0, 100f, 2.6f, 0.925f);   // most of the way from lane 0 to lane 1
            mover.TargetLane = 1; mover.MovingLaterally = true; mover.HeadingLateral = 1.5f * 3.6f;
            int me = r.Add(mover);
            r.Add(Body(2, 0, 110f, 0f, 0.925f, 4.8f, 1f));    // the stopped car it pulls out from behind: cleared
            r.Add(Body(3, 1, 150f, 0f, 0.925f, 4.8f, 26f));
            r.Build();
            var inp = BrainInputs.FreeRoad(20f, 3);
            r.Sense(me, 0, 3, 10f, 60f, ref inp);
            Assert.AreEqual(26f, inp.LeaderSpeed, "the cleared car is no leader any more; the one in the target lane already is");

            r.Clear(3);
            mover.Lateral = 0.5f * 3.6f + 0.5f;                  // only just started
            me = r.Add(mover);
            r.Add(Body(2, 0, 110f, 0f, 0.925f, 4.8f, 1f));
            r.Add(Body(3, 1, 150f, 0f, 0.925f, 4.8f, 26f));
            r.Build();
            r.Sense(me, 0, 3, 10f, 60f, ref inp);
            Assert.AreEqual(1f, inp.LeaderSpeed);
            Assert.IsTrue(inp.PathLeader.Exists);
            Assert.AreEqual(26f, inp.PathLeader.Speed);
        }

        [Test]
        public void ASignallingMergerIsAClaimNotALeader()
        {
            var r = new LaneRegistry(8);
            r.Clear(3);
            int through = r.Add(Body(1, 1, 100f, 0f, 0.925f));
            var merger = Body(2, 2, 101f, 0f, 0.925f);
            merger.TargetLane = 1; merger.Signalling = true; merger.ClaimsTargetLane = true;
            r.Add(merger);
            r.Build();
            var inp = BrainInputs.FreeRoad(30f, 3);
            r.Sense(through, 1, 3, 10f, 60f, ref inp);
            Assert.IsTrue(float.IsPositiveInfinity(inp.GapAhead));
            Assert.IsTrue(inp.Claim.Exists);
            Assert.AreEqual(1f - 4.8f, inp.Claim.Gap, 1e-3f);
            Assert.IsTrue(inp.NeighbourSignallingIn);
        }

        [Test]
        public void LaneFrameNumbersTheSameLaneAlikeOnBothSidesOfEveryTaper()
        {
            // Over a real road: whatever the drops and gains do to the local indices, frame lane = physical lane.
            var spline = new RoadSpline();
            spline.AppendSegment(RoadSegmentPlan.Straight(100f, 3));
            spline.AppendSegment(RoadSegmentPlan.LaneDrop(200f, 3, LaneSide.Left));
            spline.AppendSegment(RoadSegmentPlan.LaneGain(200f, 2, LaneSide.Right));
            spline.AppendSegment(RoadSegmentPlan.LaneGain(200f, 3, LaneSide.Left));
            spline.AppendSegment(RoadSegmentPlan.LaneDrop(200f, 4, LaneSide.Right));
            var frame = new LaneFrame(0, spline.LaneWidth);
            RoadSplineSample s = default;
            var insets = new System.Collections.Generic.HashSet<int>();
            for (float d = spline.StartDistance; d < spline.EndDistance; d += 0.5f)
            {
                Assert.IsTrue(spline.SampleAt(d, ref s));
                int inset = LaneFrame.InsetLanes(s.CenterOffset, spline.MedianHalfWidth, spline.LaneWidth, s.LaneCount);
                insets.Add(inset);
                for (int lane = 0; lane < s.LaneCount; lane++)
                {
                    float fromMedian = s.CenterOffset + (lane - (s.LaneCount - 1) * 0.5f) * spline.LaneWidth - spline.MedianHalfWidth;
                    int expected = (int)System.Math.Floor(fromMedian / spline.LaneWidth) + LaneFrame.Margin;
                    Assert.AreEqual(expected, frame.Lane(lane, inset), "d = " + d);
                    Assert.AreEqual(fromMedian + LaneFrame.Margin * spline.LaneWidth, frame.Lateral(lane, inset), 1e-2f, "d = " + d);
                }
            }
            CollectionAssert.AreEquivalent(new[] { 0, 1 }, insets);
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

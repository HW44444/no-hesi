using System.Collections;
using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Environment;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode.Environment
{
    /// <summary>Scene-level tests of the streamed road: generation window, lane drops, colliders.</summary>
    public class RoadNetworkPlayTests
    {
        GameObject roadGo;
        RoadNetwork road;

        [SetUp]
        public void SetUp()
        {
            GameServices.Clear();
            Physics.autoSimulation = true;
            roadGo = new GameObject("RoadNetwork");
            road = roadGo.AddComponent<RoadNetwork>();
        }

        [TearDown]
        public void TearDown()
        {
            if (roadGo != null) Object.Destroy(roadGo);
            GameServices.Clear();
        }

        [UnityTest]
        public IEnumerator RoadGeneratesAheadOnEnsureGeneratedAndSamplesAreValid()
        {
            road.EnsureGenerated(600f);
            yield return null;
            Assert.GreaterOrEqual(road.EndDistance, 600f, "centreline planned at least 600 m ahead");
            Assert.GreaterOrEqual(road.BuiltEndDistance, 600f, "meshes built at least 600 m ahead");
            Assert.IsTrue(ReferenceEquals(GameServices.Road, road), "registered as IRoadNetwork");

            for (float d = -100f; d <= 600f; d += 50f)
            {
                var s = road.SampleAt(d);
                Assert.IsTrue(s.Valid, $"SampleAt({d}) valid");
                Assert.AreEqual(d, s.DistanceAlong, 1e-3f);
                Assert.That(s.LaneCount, Is.InRange(1, 4));
                Assert.AreEqual(3.6f, s.LaneWidth, 1e-5f);
                Assert.AreEqual(1f, s.Forward.magnitude, 1e-3f);
                Assert.AreEqual(1f, s.Right.magnitude, 1e-3f);
                Assert.Greater(s.Up.y, 0.9f);
                Assert.Greater(s.Surface.GripMultiplier, 0f);
            }
            // The first segment is the 3-lane starting straight facing +Z through the origin.
            var at0 = road.SampleAt(0f);
            Assert.AreEqual(3, at0.LaneCount);
            Assert.AreEqual(1f, at0.Forward.z, 1e-3f);
            Assert.AreEqual(0f, at0.Center.z, 0.01f);
            Assert.AreEqual(0f, at0.Center.y, 0.01f);
            Assert.AreEqual(road.Spline.MedianHalfWidth + 1.5f * 3.6f, at0.Center.x, 0.01f);

            // Sampling by world position recovers the distance and the lateral offset.
            var world = road.Sample(at0.Center + at0.Right * 3.6f + Vector3.forward * 120f);
            Assert.IsTrue(world.Valid);
            Assert.AreEqual(120f, world.DistanceAlong, 0.2f);
            Assert.AreEqual(3.6f, world.LateralOffset, 0.05f);
            Assert.AreEqual(2, world.NearestLane);
            Assert.AreEqual(SurfaceType.Asphalt, world.Surface.Type);
        }

        [UnityTest]
        public IEnumerator StreamingFollowsThePlayerAndReleasesBehind()
        {
            var playerGo = new GameObject("Player");
            var player = playerGo.AddComponent<TestPlayerStub>();
            try
            {
                player.ResetTo(Vector3.zero, Quaternion.identity, 0f);
                road.EnsureGenerated(600f);
                yield return null;
                int liveAtStart = road.LiveSegmentCount;
                Assert.Greater(liveAtStart, 0);
                // Teleport the stub 1.2 km down the road and let the tracker stream.
                var far = road.SampleAt(1200f);
                Assert.IsTrue(far.Valid);
                player.transform.position = far.Center + Vector3.up * 0.5f;
                for (int i = 0; i < 30; i++) yield return null;
                Assert.GreaterOrEqual(road.BuiltEndDistance, 1200f + road.urgentAheadM - 1f, "meshes guaranteed ahead of the player");
                Assert.GreaterOrEqual(road.EndDistance, 1200f + road.urgentAheadM + road.keepAheadM - 1f, "centreline planned further ahead");
                Assert.IsFalse(road.IsSegmentLive(0), "the starting segment was released behind the player");
                Assert.AreEqual(1200f, road.PlayerDistance, 1f);
                var events = new List<RoadEvent>();
                road.GetUpcomingEvents(1200f, 2000f, events);
                foreach (var e in events) Assert.GreaterOrEqual(e.DistanceAheadM, 0f);
                var line = new List<Vector3>();
                road.GetCenterline(1200f, 200f, 400f, 20f, line);
                Assert.AreEqual(31, line.Count);
            }
            finally
            {
                Object.Destroy(playerGo);
            }
        }

        [UnityTest]
        public IEnumerator LaneDropReducesLaneCountFromThreeToTwoAcrossTheTaper()
        {
            var plan = new List<RoadSegmentPlan>
            {
                RoadSegmentPlan.Straight(300f, 3),
                RoadSegmentPlan.LaneDrop(300f, 3, LaneSide.Right),
                RoadSegmentPlan.Straight(600f, 2)
            };
            road.SetPlan(plan);
            road.EnsureGenerated(900f);
            yield return null;
            // Segment 1 spans 150..450 (the road starts at -150); taper is centred: 270..330.
            float segStart = road.Spline.SegmentStart(1);
            Assert.AreEqual(150f, segStart, 1e-3f);
            var before = road.SampleAt(segStart + 100f);
            var inTaper = road.SampleAt(segStart + 150f);
            var after = road.SampleAt(segStart + 200f);
            var farAfter = road.SampleAt(700f);
            Assert.AreEqual(3, before.LaneCount);
            Assert.AreEqual(2, inTaper.LaneCount, "integer lane count switches at the taper midpoint");
            Assert.AreEqual(2, after.LaneCount);
            Assert.AreEqual(2, farAfter.LaneCount);
            Assert.AreEqual(2, before.LaneCountAhead, "150 m lookahead sees the reduction");
            Assert.IsFalse(before.LaneDropsOnLeft);
            // Lane 0 keeps its position through a right-side drop.
            Assert.AreEqual(before.LaneCenter(0).x, after.LaneCenter(0).x, 0.01f);
            Assert.AreEqual(before.LaneCenter(1).x, after.LaneCenter(1).x, 0.01f);
            Assert.AreEqual(before.Center.x - 1.8f, after.Center.x, 0.01f, "centre of the surviving lanes moves half a lane left");
            var events = new List<RoadEvent>();
            road.GetUpcomingEvents(0f, 400f, events);
            bool sawDrop = false;
            foreach (var e in events) if (e.Kind == "LaneDrop") { sawDrop = true; Assert.AreEqual(270f, e.DistanceAheadM, 1f); Assert.AreEqual(1f, e.Magnitude, 1e-4f); }
            Assert.IsTrue(sawDrop);

            // Left-side drop mirrors: the inner edge moves and LaneDropsOnLeft is flagged.
            plan[1] = RoadSegmentPlan.LaneDrop(300f, 3, LaneSide.Left);
            road.SetPlan(plan);
            road.EnsureGenerated(900f);
            yield return null;
            var beforeL = road.SampleAt(segStart + 100f);
            var afterL = road.SampleAt(segStart + 200f);
            Assert.IsTrue(beforeL.LaneDropsOnLeft);
            Assert.AreEqual(2, afterL.LaneCount);
            Assert.AreEqual(beforeL.LaneCenter(1).x, afterL.LaneCenter(0).x, 0.01f, "old lane 1 becomes lane 0 in place");
            Assert.AreEqual(beforeL.LaneCenter(2).x, afterL.LaneCenter(1).x, 0.01f);
            // Oncoming carriageway mirrors the lane count and faces -Z.
            Assert.AreEqual(2, road.OppositeLaneCount(segStart + 200f));
            Assert.Less(road.OppositeForward(segStart + 200f).z, -0.99f);
            Assert.Less(road.OppositeLaneCenter(segStart + 200f, 0).x, 0f);
        }

        [UnityTest]
        public IEnumerator RaycastDownHitsRoadLayerAtSampledHeight()
        {
            var plan = new List<RoadSegmentPlan>
            {
                RoadSegmentPlan.Straight(300f, 3),
                RoadSegmentPlan.Curve(400f, 0.003f, 3),
                RoadSegmentPlan.HillOrDip(RoadSegmentKind.Hill, 400f, 5f, 3),
                RoadSegmentPlan.Elevated(RoadSegmentKind.Bridge, 500f, 10f, 3),
                RoadSegmentPlan.Tunnel(300f, 3),
                RoadSegmentPlan.Straight(300f, 3)
            };
            road.SetPlan(plan);
            road.EnsureGenerated(2000f);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            int mask = Layers.Mask(Layers.Road);
            foreach (float d in new[] { -100f, 0f, 150f, 400f, 650f, 900f, 1200f, 1500f, 1700f, 1950f })
            {
                var s = road.SampleAt(d);
                Assert.IsTrue(s.Valid, $"sample at {d}");
                foreach (float lateral in new[] { -5f, 0f, 5f })
                {
                    var origin = s.Center + s.Right * lateral + Vector3.up * 3f;
                    Assert.IsTrue(Physics.Raycast(origin, Vector3.down, out var hit, 20f, mask), $"no Road hit at distance {d}, lateral {lateral}");
                    Assert.AreEqual(Layers.Road, hit.collider.gameObject.layer);
                    Assert.AreEqual(s.Center.y, hit.point.y, 0.2f, $"height mismatch at distance {d}, lateral {lateral}");
                    Assert.Greater(hit.normal.y, 0.95f);
                }
            }
            // Bridge deck sits above ground, tunnel flag set inside the tube.
            Assert.Greater(road.SampleAt(1200f).Center.y, 8f);
            Assert.IsTrue(road.SampleAt(1200f).OnBridge);
            Assert.AreEqual(SurfaceType.Concrete, road.SampleAt(1200f).Surface.Type);
            Assert.IsTrue(road.SampleAt(1700f).InTunnel);
            Assert.IsFalse(road.SampleAt(1950f).InTunnel);
            // Barriers stop a sideways ray from leaving the road.
            var mid = road.SampleAt(100f);
            Assert.IsTrue(Physics.Raycast(mid.Center + Vector3.up * 0.5f, mid.Right, out var wall, 30f, Layers.Mask(Layers.Environment)), "barrier on the right");
            Assert.Less(wall.distance, 3f * 3.6f);
        }
    }
}

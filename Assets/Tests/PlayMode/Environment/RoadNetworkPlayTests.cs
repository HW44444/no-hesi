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

            // The closed lane is fenced off (design §5.4): the median barrier follows the taper on both carriageways.
            yield return new WaitForFixedUpdate();
            int walls = Layers.Mask(Layers.Environment);
            float gap = road.Spline.MedianHalfWidth - road.profile.medianBarrierThickness * 0.5f;   // barrier face to lane edge
            foreach (float d in new[] { segStart + 100f, segStart + 200f, 700f })
            {
                var at = road.SampleAt(d);
                Assert.IsTrue(Physics.Raycast(at.Center + Vector3.up * 0.5f, -at.Right, out var wall, 40f, walls), $"no median barrier at {d}");
                Assert.AreEqual(at.LaneCount * 1.8f + gap, wall.distance, 0.1f, $"the barrier stands beside the innermost open lane at {d}");
                Assert.Greater(Vector3.Dot(wall.normal, at.Right), 0.99f);
                var opposite = road.SampleOpposite(d);
                Assert.IsTrue(Physics.Raycast(opposite.Center + Vector3.up * 0.5f, -opposite.Right, out wall, 40f, walls));
                Assert.AreEqual(opposite.LaneCount * 1.8f + gap, wall.distance, 0.1f, "mirrored for the oncoming side");
            }
            // The barrier has a top a falling rider lands on.
            Assert.IsTrue(Physics.Raycast(new Vector3(0.1f, 3f, 0f), Vector3.down, out var top, 5f, walls));
            Assert.AreEqual(road.profile.medianBarrierHeight, top.point.y, 0.02f);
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

        [UnityTest]
        public IEnumerator BridgesStandInTheSeaAndOverpassesCrossLand()
        {
            var plan = new List<RoadSegmentPlan>
            {
                RoadSegmentPlan.HillOrDip(RoadSegmentKind.Hill, 500f, 7f, 2),
                RoadSegmentPlan.Elevated(RoadSegmentKind.Bridge, 500f, 10f, 2),
                RoadSegmentPlan.Elevated(RoadSegmentKind.Overpass, 400f, 8f, 2),
                RoadSegmentPlan.Straight(300f, 2)
            };
            road.SetPlan(plan);
            road.EnsureGenerated(1500f);
            yield return new WaitForFixedUpdate();
            Assert.Greater(road.SampleAt(road.Spline.SegmentStart(1)).Center.y, 20f, "the bridge starts high above the sea");
            Renderer bridge = null;
            foreach (var r in roadGo.GetComponentsInChildren<MeshRenderer>())
                if (r.name == "Structure" && r.transform.parent.name == "RoadSegment 1") bridge = r;
            Assert.IsNotNull(bridge);
            Assert.LessOrEqual(bridge.bounds.min.y, road.profile.seaBedY + 0.1f, "its pillars reach the sea bed");
            // Under and beside the deck of the overpass there is ground.
            var mid = road.SampleAt((road.Spline.SegmentStart(2) + road.Spline.SegmentEnd(2)) * 0.5f);
            foreach (float lateral in new[] { 20f, 0f })
            {
                var from = mid.Center + mid.Right * lateral - Vector3.up * (lateral > 0f ? -1f : 2f);
                Assert.IsTrue(Physics.Raycast(from, Vector3.down, out var ground, 20f, Layers.Mask(Layers.Road)), $"no ground at lateral {lateral}");
                Assert.AreEqual(mid.Center.y - 8f, ground.point.y, 0.6f);
            }
        }

        [UnityTest]
        public IEnumerator StreetsOpenAtIntersectionsCarryOncomingTrafficAndStayClosedElsewhere()
        {
            // Design §5.3: highway → ramp → city street (four-way intersections) → boulevard (T junctions on the city side) → ramp → highway.
            var plan = new List<RoadSegmentPlan>
            {
                RoadSegmentPlan.Straight(300f, 2),                                        // −150 .. 150
                RoadSegmentPlan.Ramp(200f, 0.002f, 3f, 2),                                // 150 .. 350
                RoadSegmentPlan.Street(RoadSegmentKind.CityStreet, 400f, 0f, 2, 110f),    // 350 .. 750, intersections at 440 / 550 / 660
                RoadSegmentPlan.Street(RoadSegmentKind.Boulevard, 400f, 0f, 2, 170f),     // 750 .. 1150, junctions at 865 / 1035
                RoadSegmentPlan.Ramp(200f, -0.002f, 3f, 2),                               // 1150 .. 1350
                RoadSegmentPlan.Straight(300f, 2)
            };
            road.SetPlan(plan);
            var city = roadGo.AddComponent<CityGenerator>();
            road.EnsureGenerated(1600f);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            yield return null;

            Assert.AreEqual(RoadSegmentKind.CityStreet, road.SegmentKindAt(500f));
            Assert.AreEqual(RoadSegmentKind.Boulevard, road.SegmentKindAt(900f));
            Assert.IsFalse(road.HasOncomingTrafficAt(0f), "the highway is median separated");
            Assert.IsFalse(road.HasOncomingTrafficAt(250f), "so is the ramp");
            Assert.IsTrue(road.HasOncomingTrafficAt(500f), "city streets carry oncoming traffic");
            Assert.IsTrue(road.HasOncomingTrafficAt(900f), "boulevards carry oncoming traffic");
            Assert.IsFalse(road.HasOncomingTrafficAt(1250f));

            int walls = Layers.Mask(Layers.Environment);
            float stub = road.profile.crossStreetLengthM;
            RaycastHit hit;
            // Highway: the median barrier is right next to the inner lane.
            var hw = road.SampleAt(0f);
            Assert.IsTrue(Physics.Raycast(hw.Center + Vector3.up * 0.5f, -hw.Right, out hit, 80f, walls), "median barrier on the highway");
            Assert.Less(hit.distance, 2f * 3.6f);
            // The barrier ends in a wall where the flat street median runs into the exit ramp's barrier (and at the entry ramp).
            foreach (float d in new[] { 1140f, 360f })
            {
                var end = road.SampleAt(d);
                Vector3 ahead = d > 750f ? end.Forward : -end.Forward;
                var onMedian = end.Center - end.Right * (road.Spline.MedianHalfWidth + 3.6f) + Vector3.up * 0.4f;
                Assert.IsTrue(Physics.Raycast(onMedian, ahead, out hit, 30f, walls), $"end face of the median barrier seen from {d}");
                Assert.AreEqual(10f, hit.distance, 0.5f);
                Assert.Less(Vector3.Dot(hit.normal, ahead), -0.99f);
            }
            // City street between two intersections: closed on the right, and no median barrier on the left (the far side barrier is hit).
            var block = road.SampleAt(495f);
            Assert.IsTrue(Physics.Raycast(block.Center + Vector3.up * 0.5f, block.Right, out hit, 80f, walls), "barrier between intersections");
            Assert.Less(hit.distance, 9f);
            Assert.IsTrue(Physics.Raycast(block.Center + Vector3.up * 0.5f, -block.Right, out hit, 80f, walls));
            Assert.That(hit.distance, Is.InRange(12f, 20f), "no median barrier on a street: the ray crosses the oncoming lanes");
            // City street intersection: open on both sides up to the wall at the end of each cross-street stub.
            var cross = road.SampleAt(550f);
            Assert.IsTrue(Physics.Raycast(cross.Center + Vector3.up * 0.5f, cross.Right, out hit, 120f, walls), "the stub ends in a wall");
            Assert.That(hit.distance, Is.InRange(stub, stub + 10f), "right cross street is open");
            Assert.IsTrue(Physics.Raycast(cross.Center + Vector3.up * 0.5f, -cross.Right, out hit, 120f, walls));
            Assert.That(hit.distance, Is.InRange(stub + 10f, stub + 22f), "left cross street is open");
            // The stub is paved and drivable.
            var onStub = cross.Center + cross.Right * (3.6f + road.profile.shoulderWidth + stub * 0.5f) + Vector3.up * 3f;
            Assert.IsTrue(Physics.Raycast(onStub, Vector3.down, out hit, 20f, Layers.Mask(Layers.Road)), "cross street surface");
            Assert.AreEqual(cross.Center.y, hit.point.y, 0.2f);
            // Boulevard junction: a T, open toward the city (right), closed toward the shore (left).
            var tee = road.SampleAt(865f);
            Assert.IsTrue(Physics.Raycast(tee.Center + Vector3.up * 0.5f, tee.Right, out hit, 120f, walls));
            Assert.That(hit.distance, Is.InRange(stub, stub + 10f), "boulevard opens toward the city");
            Assert.IsTrue(Physics.Raycast(tee.Center + Vector3.up * 0.5f, -tee.Right, out hit, 120f, walls));
            Assert.Less(hit.distance, 20f, "boulevard stays closed toward the shore");
            // The whole road is still drivable (surface under the lanes at the intersections and on the ramps).
            foreach (float d in new[] { 250f, 440f, 550f, 865f, 1035f, 1250f })
            {
                var smp = road.SampleAt(d);
                Assert.IsTrue(Physics.Raycast(smp.Center + Vector3.up * 3f, Vector3.down, out hit, 20f, Layers.Mask(Layers.Road)), $"no road at {d}");
                Assert.AreEqual(smp.Center.y, hit.point.y, 0.2f);
            }
            Assert.Greater(road.SampleAt(700f).Center.y, 3f, "the entry ramp climbed");

            // Dressing: one traffic light per direction at each of the five intersections.
            Assert.AreEqual(road.LiveSegmentCount, city.LiveSegmentCount + city.WaitingSegmentCount);
            Assert.AreEqual(10, city.LiveSignalCount);

            // The palms down the boulevard's median are solid (nothing separates them from the lanes) and keep out of the junctions.
            int solidPalms = 0;
            foreach (var c in roadGo.GetComponentsInChildren<CapsuleCollider>())
            {
                if (!c.enabled || c.name != "Palm") continue;
                solidPalms++;
                Assert.AreEqual(Layers.Environment, c.gameObject.layer);
                var s = road.Sample(c.transform.position);
                Assert.AreEqual(RoadSegmentKind.Boulevard, road.SegmentKindAt(s.DistanceAlong));
                Assert.Greater(Mathf.Min(Mathf.Abs(s.DistanceAlong - 865f), Mathf.Abs(s.DistanceAlong - 1035f)), road.profile.crossStreetWidthM * 0.5f + 3f, "no palm in a junction");
            }
            Assert.Greater(solidPalms, 10);
        }

        /// <summary>A road that only has the members every stand-in needs.</summary>
        sealed class PlainRoad : IRoadNetwork
        {
            public RoadSample Sample(Vector3 worldPosition) => SampleAt(worldPosition.z);
            public RoadSample SampleAt(float d) => new RoadSample { Valid = true, DistanceAlong = d, Center = Vector3.forward * d, Forward = Vector3.forward, Right = Vector3.right, Up = Vector3.up, LaneCount = 3, LaneWidth = 3.6f };
            public float GeneratedLength => 1000f;
            public void EnsureGenerated(float distanceAlong) { }
            public void ReleaseBefore(float distanceAlong) { }
            public void GetUpcomingEvents(float distanceAlong, float lookaheadM, List<RoadEvent> results) { results.Clear(); }
            public void GetCenterline(float distanceAlong, float behindM, float aheadM, float stepM, List<Vector3> results) { results.Clear(); }
        }

        [UnityTest]
        public IEnumerator CrossSection_IsAnsweredThroughTheInterface()
        {
            road.SetPlan(new[] { RoadSegmentPlan.Straight(400f, 3), RoadSegmentPlan.LaneDrop(200f, 3, LaneSide.Left), RoadSegmentPlan.Straight(1600f, 2) });
            var network = road;
            yield return null;
            IRoadNetwork r = network;
            Assert.IsTrue(r.HasOppositeCarriageway);
            Assert.AreEqual(2f * network.medianHalfWidth, r.MedianWidthM, 1e-4f);
            Assert.AreEqual(network.taperLengthM, r.LaneTaperLengthM, 1e-4f);
            Assert.AreEqual(0, r.ClosedLanesAt(100f));
            Assert.AreEqual(1, r.ClosedLanesAt(700f), "the lane next to the median is closed after a left drop");
            var here = r.SampleAt(100f); var there = r.SampleOpposite(100f);
            Assert.IsTrue(there.Valid);
            Assert.Less(Vector3.Dot(here.Forward, there.Forward), -0.99f);
            Assert.AreEqual(3f * network.laneWidth + 2f * network.medianHalfWidth, Vector3.Distance(here.Center, there.Center), 0.05f);

            IRoadNetwork plain = new PlainRoad();
            Assert.IsFalse(plain.HasOppositeCarriageway);
            Assert.IsFalse(plain.SampleOpposite(100f).Valid);
            Assert.AreEqual(0, plain.ClosedLanesAt(100f));
            Assert.AreEqual(RoadSegmentKind.Straight, plain.SegmentKindAt(100f));
            Assert.IsTrue(float.IsPositiveInfinity(plain.MedianWidthM));
            Assert.AreEqual(60f, NoHesi.Traffic.Carriageway.TaperLength(plain, 60f), "a road that does not say: the caller's fallback");
        }
    }
}

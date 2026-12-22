using NoHesi.Core;
using NoHesi.Core.Scenes;
using NUnit.Framework;

namespace NoHesi.Tests.Scenes
{
    public class WorldBoundsModelTests
    {
        static WorldBoundsModel.Verdict OnRoad(WorldBoundsModel m, float dt, float y = 0f) => m.Step(dt, y, true, 0f, 5.4f, 0.3f);

        [Test]
        public void FallingBelowTheFloor_IsAnImmediateVerdict_OnlyOnce()
        {
            var m = new WorldBoundsModel { FloorY = -50f };
            Assert.AreEqual(WorldBoundsModel.Verdict.None, OnRoad(m, 0.02f, -49.9f));
            Assert.AreEqual(WorldBoundsModel.Verdict.Fell, OnRoad(m, 0.02f, -50.1f));
            Assert.IsTrue(m.Latched);
            Assert.AreEqual(WorldBoundsModel.Verdict.None, OnRoad(m, 0.02f, -80f), "latched: no second verdict");
            m.Reset();
            Assert.IsFalse(m.Latched);
            Assert.AreEqual(WorldBoundsModel.Verdict.Fell, OnRoad(m, 0.02f, -80f));
        }

        [Test]
        public void OffRoad_NeedsTheGracePeriod()
        {
            var m = new WorldBoundsModel { OffRoadGraceS = 3f, OffRoadMarginM = 4f };
            int steps = 0;
            WorldBoundsModel.Verdict v = WorldBoundsModel.Verdict.None;
            while (v == WorldBoundsModel.Verdict.None && steps < 1000)
            {
                v = m.Step(0.02f, 0f, true, 12f, 5.4f, 0.3f);   // 12 m off a 5.4 m half width + 4 m margin
                steps++;
            }
            Assert.AreEqual(WorldBoundsModel.Verdict.OffRoad, v);
            Assert.AreEqual(150, steps, 1, "3 s at 20 ms steps");
        }

        [Test]
        public void ReturningToTheRoad_ResetsTheTimer()
        {
            var m = new WorldBoundsModel { OffRoadGraceS = 3f };
            for (int i = 0; i < 140; i++) Assert.AreEqual(WorldBoundsModel.Verdict.None, m.Step(0.02f, 0f, true, 20f, 5.4f, 0.3f));
            Assert.AreEqual(2.8f, m.OffRoadTimerS, 1e-3f);
            Assert.AreEqual(WorldBoundsModel.Verdict.None, OnRoad(m, 0.02f));
            Assert.AreEqual(0f, m.OffRoadTimerS);
            for (int i = 0; i < 140; i++) Assert.AreEqual(WorldBoundsModel.Verdict.None, m.Step(0.02f, 0f, true, 20f, 5.4f, 0.3f));
            Assert.IsFalse(m.Latched);
        }

        static int StepsUntil(WorldBoundsModel m, WorldBoundsModel.Verdict expected, bool valid, float lateral, float height)
        {
            for (int i = 1; i <= 1000; i++)
            {
                var v = m.Step(0.02f, 0f, valid, lateral, 5.4f, height);
                if (v == expected) return i;
                if (v != WorldBoundsModel.Verdict.None) Assert.Fail("unexpected verdict " + v);
            }
            Assert.Fail("verdict never returned");
            return -1;
        }

        [Test]
        public void InvalidSampleOrLargeHeightCountsAsOffRoad()
        {
            var m = new WorldBoundsModel { OffRoadGraceS = 1f, MaxHeightAboveRoadM = 6f };
            Assert.AreEqual(50, StepsUntil(m, WorldBoundsModel.Verdict.OffRoad, false, 0f, 0f), 1, "invalid sample: 1 s grace");
            m.Reset();
            Assert.AreEqual(50, StepsUntil(m, WorldBoundsModel.Verdict.OffRoad, true, 0f, 7f), 1, "7 m above the road");
            m.Reset();
            Assert.AreEqual(50, StepsUntil(m, WorldBoundsModel.Verdict.OffRoad, true, 0f, -7f), 1, "7 m below the road");
        }

        [Test]
        public void InsideTheMargin_IsOnRoad()
        {
            var m = new WorldBoundsModel { OffRoadMarginM = 4f, OffRoadGraceS = 0.1f };
            for (int i = 0; i < 100; i++) Assert.AreEqual(WorldBoundsModel.Verdict.None, m.Step(0.02f, 0f, true, -9.3f, 5.4f, 0.2f));
            Assert.AreEqual(0f, m.OffRoadTimerS);
        }

        // ---------------------------------------------------------------- whole cross-section (design §2.4 / §9.2)

        const float Shoulder = 2.5f, StubWidth = 11f, StubLength = 45f;

        /// <summary>A 2-lane city street after a short highway lead-in, sampled through the real spline.</summary>
        static RoadSpline StreetSpline(out int streetSegment, float intersectionSpacingM = 0f)
        {
            var spline = new RoadSpline(new RoadSplineSettings { StartDistance = 0f, StartZ = 0f });
            spline.AppendSegment(RoadSegmentPlan.Straight(100f, 2));
            streetSegment = spline.AppendSegment(RoadSegmentPlan.Street(RoadSegmentKind.CityStreet, 400f, 0f, 2, intersectionSpacingM));
            return spline;
        }

        /// <summary>Runs the rule for a bike held at an offset from the road centreline; returns true when it ended the run.</summary>
        static bool EndsTheRun(RoadSpline spline, float distance, float offsetFromCentreline, float seconds = 6f)
        {
            var sample = new RoadSplineSample();
            Assert.IsTrue(spline.SampleAt(distance, ref sample));
            int seg = sample.SegmentIndex;
            var extent = WorldBoundsModel.Drivable(sample.OuterEdge, spline.PlanOf(seg), spline.SegmentLength(seg), distance - spline.SegmentStart(seg), Shoulder, StubWidth, StubLength);
            var m = new WorldBoundsModel { OffRoadGraceS = 3f, OffRoadMarginM = 4f };
            for (float t = 0f; t < seconds; t += 0.02f)
            {
                if (m.Step(0.02f, 0f, true, offsetFromCentreline, extent.LeftM, extent.RightM, 0.3f) == WorldBoundsModel.Verdict.OffRoad) return true;
            }
            return false;
        }

        [Test]
        public void OncomingLaneOfACityStreet_IsDrivableSurface()
        {
            var spline = StreetSpline(out _);
            var sample = new RoadSplineSample();
            Assert.IsTrue(spline.SampleAt(300f, ref sample));
            Assert.AreEqual(RoadSegmentKind.CityStreet, sample.Kind);
            float lw = spline.LaneWidth, median = spline.MedianHalfWidth;
            Assert.AreEqual(median + 2f * lw, sample.OuterEdge, 1e-3f);

            // Centres of the two oncoming lanes, the centre line itself and both of the player's lanes.
            foreach (float offset in new[] { -(median + 0.5f * lw), -(median + 1.5f * lw), 0f, median + 0.5f * lw, median + 1.5f * lw })
                Assert.IsFalse(EndsTheRun(spline, 300f, offset), "offset " + offset + " m from the centreline is on the road");

            // The rule the tracker used before measured from the centre of the player's own carriageway with its half
            // width: the nearest oncoming lane centre then lies beyond the limit and three seconds there ended the run.
            float carriagewayCentre = sample.CenterOffset;
            float oldLateral = -(median + 0.5f * lw) - carriagewayCentre;
            var old = new WorldBoundsModel { OffRoadGraceS = 3f, OffRoadMarginM = 4f };
            bool oldVerdict = false;
            for (int i = 0; i < 300 && !oldVerdict; i++) oldVerdict = old.Step(0.02f, 0f, true, oldLateral, sample.LaneCount * lw * 0.5f, 0.3f) == WorldBoundsModel.Verdict.OffRoad;
            Assert.IsTrue(oldVerdict, "measured from the carriageway centre the oncoming lane was off-road");
        }

        [Test]
        public void BeyondTheBarrierOnEitherSide_StillEndsTheRunAfterTheGrace()
        {
            var spline = StreetSpline(out _);
            float outer = spline.MedianHalfWidth + 2f * spline.LaneWidth;
            Assert.IsFalse(EndsTheRun(spline, 300f, outer + 3.9f), "on the shoulder, inside the margin");
            Assert.IsFalse(EndsTheRun(spline, 300f, -(outer + 3.9f)), "on the oncoming shoulder, inside the margin");
            Assert.IsTrue(EndsTheRun(spline, 300f, outer + 8f), "past the right barrier");
            Assert.IsTrue(EndsTheRun(spline, 300f, -(outer + 8f)), "past the left barrier");
            Assert.IsTrue(EndsTheRun(spline, 300f, 20f + outer), "20 m off the carriageway");
            Assert.IsFalse(EndsTheRun(spline, 300f, outer + 8f, 2.9f), "not before the grace period");
        }

        [Test]
        public void HighwayCrossSection_IsSymmetricAboutTheCentreline()
        {
            var spline = StreetSpline(out _);
            var sample = new RoadSplineSample();
            Assert.IsTrue(spline.SampleAt(50f, ref sample));
            Assert.AreEqual(RoadSegmentKind.Straight, sample.Kind);
            var e = WorldBoundsModel.Drivable(sample.OuterEdge, spline.PlanOf(0), spline.SegmentLength(0), 50f, Shoulder, StubWidth, StubLength);
            Assert.AreEqual(sample.OuterEdge, e.RightM, 1e-4f);
            Assert.AreEqual(sample.OuterEdge, e.LeftM, 1e-4f);
            Assert.AreEqual(0f, WorldBoundsModel.Drivable(-3f, spline.PlanOf(0), 100f, 50f, Shoulder, StubWidth, StubLength).RightM, "a negative edge is clamped");
        }

        [Test]
        public void CrossStreetStub_ExtendsTheSideItIsOn_OnlyAcrossItsMouth()
        {
            var spline = StreetSpline(out int street, 120f);
            var plan = spline.PlanOf(street);
            float length = spline.SegmentLength(street);
            Assert.Greater(RoadIntersections.Count(plan, length), 0, "the street has intersections");
            float centre = RoadIntersections.Offset(plan, length, 0);
            float outer = spline.MedianHalfWidth + 2f * spline.LaneWidth;

            var mouth = WorldBoundsModel.Drivable(outer, plan, length, centre, Shoulder, StubWidth, StubLength);
            Assert.AreEqual(outer + Shoulder + StubLength, mouth.RightM, 1e-3f, "a city street crosses on both sides");
            Assert.AreEqual(outer + Shoulder + StubLength, mouth.LeftM, 1e-3f);
            var edge = WorldBoundsModel.Drivable(outer, plan, length, centre + StubWidth * 0.5f - 0.1f, Shoulder, StubWidth, StubLength);
            Assert.AreEqual(mouth.RightM, edge.RightM, 1e-3f, "still inside the mouth");
            var past = WorldBoundsModel.Drivable(outer, plan, length, centre + StubWidth * 0.5f + 0.5f, Shoulder, StubWidth, StubLength);
            Assert.AreEqual(outer, past.RightM, 1e-3f, "past the mouth the barrier is back");
            Assert.AreEqual(outer, past.LeftM, 1e-3f);

            // The boulevard only opens on its city side (the shore is on the left).
            var boulevard = RoadSegmentPlan.Street(RoadSegmentKind.Boulevard, 400f, 0f, 2, 120f);
            float bCentre = RoadIntersections.Offset(boulevard, 400f, 0);
            var b = WorldBoundsModel.Drivable(outer, boulevard, 400f, bCentre, Shoulder, StubWidth, StubLength);
            Assert.AreEqual(outer + Shoulder + StubLength, b.RightM, 1e-3f);
            Assert.AreEqual(outer, b.LeftM, 1e-3f);

            // A bike parked 30 m into the stub is on paved ground; the same offset beside the barrier is not.
            float segStart = spline.SegmentStart(street);
            Assert.IsFalse(EndsTheRun(spline, segStart + centre, outer + Shoulder + 30f), "inside the cross-street stub");
            Assert.IsTrue(EndsTheRun(spline, segStart + centre + 30f, outer + Shoulder + 30f), "the same offset away from the intersection");
        }

        [Test]
        public void SymmetricStep_MatchesTheTwoSidedOneWithEqualExtents()
        {
            var a = new WorldBoundsModel { OffRoadGraceS = 0.5f };
            var b = new WorldBoundsModel { OffRoadGraceS = 0.5f };
            var rng = new System.Random(7);
            for (int i = 0; i < 2000; i++)
            {
                float lateral = (float)(rng.NextDouble() * 40.0 - 20.0);
                Assert.AreEqual(a.Step(0.02f, 0f, true, lateral, 5.4f, 0.2f), b.Step(0.02f, 0f, true, lateral, 5.4f, 5.4f, 0.2f), "step " + i);
            }
        }

        [Test]
        public void LongRunOnRoad_NeverFires()
        {
            var m = new WorldBoundsModel();
            for (int i = 0; i < 100000; i++)
            {
                float lateral = 5f * (float)System.Math.Sin(i * 0.01);
                Assert.AreEqual(WorldBoundsModel.Verdict.None, m.Step(0.01f, 3f, true, lateral, 5.4f, 0.3f));
            }
        }
    }
}

using System;
using System.Collections.Generic;
using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Environment
{
    public class RoadSplineTests
    {
        static RoadSpline Build(params RoadSegmentPlan[] plans)
        {
            var s = new RoadSpline(new RoadSplineSettings());
            foreach (var p in plans) s.AppendSegment(p);
            return s;
        }

        static RoadSpline BuildGenerated(int seed, int count, float difficulty = 0.5f)
        {
            var g = new RoadLayoutGenerator(seed);
            var s = new RoadSpline(new RoadSplineSettings());
            for (int i = 0; i < count; i++) s.AppendSegment(g.GetNext(i, difficulty));
            return s;
        }

        [Test]
        public void StartsAtNegativeDistanceSoOriginFacesPlusZ()
        {
            var s = Build(RoadSegmentPlan.Straight(450f, 3));
            var smp = new RoadSplineSample();
            Assert.IsTrue(s.SampleAt(0f, ref smp));
            Assert.AreEqual(0f, smp.X, 1e-3f);
            Assert.AreEqual(0f, smp.Z, 1e-3f);
            Assert.AreEqual(0f, smp.HeadingRad, 1e-6f);
            Assert.AreEqual(1f, smp.ForwardZ, 1e-6f);
            Assert.AreEqual(1f, smp.RightX, 1e-6f);
            Assert.IsTrue(s.SampleAt(-100f, ref smp));
            Assert.AreEqual(-100f, smp.Z, 1e-3f);
            Assert.AreEqual(-150f, s.StartDistance);
            Assert.AreEqual(300f, s.EndDistance, 1e-3f);
        }

        [Test]
        public void TotalLengthMatchesPlanAndSegmentStartsChain()
        {
            var s = BuildGenerated(21, 40);
            float sum = 0f;
            for (int i = 0; i < s.SegmentCount; i++)
            {
                Assert.AreEqual(s.StartDistance + sum, s.SegmentStart(i), 1e-3f);
                Assert.AreEqual(s.PlanOf(i).LengthM, s.SegmentLength(i), s.StepM * 0.5f + 1e-3f);
                sum += s.SegmentLength(i);
            }
            Assert.AreEqual(sum, s.TotalLength, 1e-2f);
            Assert.AreEqual(s.SegmentEnd(s.SegmentCount - 1), s.EndDistance, 1e-3f);
        }

        [Test]
        public void OutsideRangeIsInvalid()
        {
            var s = Build(RoadSegmentPlan.Straight(200f, 2));
            var smp = new RoadSplineSample { Valid = true };
            Assert.IsFalse(s.SampleAt(-151f, ref smp));
            Assert.IsFalse(smp.Valid);
            Assert.IsFalse(s.SampleAt(51f, ref smp));
            Assert.AreEqual(-1, s.FindSegment(1000f));
            Assert.AreEqual(0, s.FindSegment(50f));
        }

        [Test]
        public void PositionAndHeadingAreContinuous()
        {
            var s = BuildGenerated(3, 60, 1f);
            var a = new RoadSplineSample();
            var b = new RoadSplineSample();
            float step = 0.37f;
            // The tightest generated curvature is the street / ramp cap (lean limit at the street design speed).
            float maxCurv = new RoadLayoutGenerator(3).CurvatureCap(RoadSegmentKind.CityStreet);
            Assert.Greater(maxCurv, new RoadLayoutGenerator(3).CurvatureCap(RoadSegmentKind.CurveLeft));
            for (float d = s.StartDistance; d + step <= s.EndDistance; d += step)
            {
                Assert.IsTrue(s.SampleAt(d, ref a));
                Assert.IsTrue(s.SampleAt(d + step, ref b));
                float dx = b.X - a.X, dz = b.Z - a.Z;
                float chord = (float)Math.Sqrt(dx * dx + dz * dz);
                Assert.AreEqual(step, chord, 0.01f, $"position jump at {d}");
                Assert.LessOrEqual(Math.Abs(b.HeadingRad - a.HeadingRad), maxCurv * step * 1.05f + 1e-5f, $"heading jump at {d}");
                Assert.LessOrEqual(Math.Abs(b.Curvature - a.Curvature), maxCurv * 0.05f, $"curvature jump at {d}");
                Assert.LessOrEqual(Math.Abs(b.Elevation - a.Elevation), step * 0.3f, $"elevation jump at {d}");
                Assert.LessOrEqual(Math.Abs(b.Curvature), maxCurv + 1e-6f);
            }
        }

        [Test]
        public void CurveTurnsByExpectedAngleAndEasesCurvature()
        {
            float k = 0.003f;
            float len = 400f;
            var s = Build(RoadSegmentPlan.Straight(150f, 2), RoadSegmentPlan.Curve(len, k, 2), RoadSegmentPlan.Straight(100f, 2));
            var smp = new RoadSplineSample();
            s.SampleAt(0f, ref smp);
            Assert.AreEqual(0f, smp.HeadingRad, 1e-6f);
            s.SampleAt(400f, ref smp);
            // Linear ramps over the first and last 25 %: mean curvature = 0.75 k.
            Assert.AreEqual(0.75f * k * len, smp.HeadingRad, 1e-3f);
            Assert.AreEqual(0f, smp.Curvature, 1e-6f);
            s.SampleAt(50f, ref smp);
            Assert.AreEqual(k * 0.5f, smp.Curvature, 1e-5f, "half way through the ramp");
            s.SampleAt(200f, ref smp);
            Assert.AreEqual(k, smp.Curvature, 1e-6f, "plateau");
            Assert.Greater(smp.X, 0f, "right turn moves to +X");
            // Left curve mirrors.
            var l = Build(RoadSegmentPlan.Straight(150f, 2), RoadSegmentPlan.Curve(len, -k, 2));
            l.SampleAt(400f, ref smp);
            Assert.AreEqual(-0.75f * k * len, smp.HeadingRad, 1e-3f);
            Assert.Less(smp.X, 0f);
        }

        [Test]
        public void StreetsTurnLikeCurvesAndRampsSpiralWithAnElevationChange()
        {
            // A turning city street / boulevard is a single eased turn, exactly like a highway curve of the same curvature.
            float k = 0.0036f, len = 300f;
            var smp = new RoadSplineSample();
            foreach (var kind in new[] { RoadSegmentKind.CityStreet, RoadSegmentKind.Boulevard })
            {
                var s = Build(RoadSegmentPlan.Straight(150f, 2), RoadSegmentPlan.Street(kind, len, -k, 2, 110f), RoadSegmentPlan.Straight(100f, 2));
                s.SampleAt(150f, ref smp);
                Assert.AreEqual(kind, smp.Kind);
                Assert.AreEqual(-k, smp.Curvature, 1e-6f, "plateau");
                Assert.AreEqual(0f, smp.GradeRad, 1e-6f, "streets are level");
                s.SampleAt(300f, ref smp);
                Assert.AreEqual(-0.75f * k * len, smp.HeadingRad, 1e-3f);
                Assert.Less(smp.X, 0f, "left turn");
                Assert.AreEqual(0f, smp.Elevation, 1e-5f);
                Assert.AreEqual(2, smp.LaneCount);
            }
            var straight = Build(RoadSegmentPlan.Straight(150f, 1), RoadSegmentPlan.Street(RoadSegmentKind.CityStreet, len, 0f, 1, 110f));
            straight.SampleAt(300f, ref smp);
            Assert.AreEqual(0f, smp.HeadingRad, 1e-6f, "a street without curvature is straight");
            Assert.AreEqual(1, smp.LaneCount);

            // The ramp: the same eased turn plus a smooth grade bump whose net height is the generator's ElevationChange.
            var ramp = RoadSegmentPlan.Ramp(220f, k, -4f, 2);
            var r = Build(RoadSegmentPlan.Straight(150f, 2), ramp, RoadSegmentPlan.Straight(100f, 2));
            r.SampleAt(110f, ref smp);
            Assert.AreEqual(RoadSegmentKind.Ramp, smp.Kind);
            Assert.AreEqual(k, smp.Curvature, 1e-6f);
            Assert.AreEqual(-4f * MathUtil.Deg2Rad, smp.GradeRad, 1e-4f, "peak grade mid ramp");
            r.SampleAt(220f, ref smp);
            Assert.AreEqual(0.75f * k * 220f, smp.HeadingRad, 1e-3f);
            Assert.AreEqual(0f, smp.GradeRad, 1e-5f, "level again at the end");
            Assert.AreEqual(RoadLayoutGenerator.ElevationChange(ramp), smp.Elevation, 0.3f);
            Assert.Less(smp.Elevation, -5f, "a descending ramp loses height");
            Assert.AreEqual(0f, smp.DeckHeight, 1e-5f, "a ramp follows the ground");
        }

        [Test]
        public void SCurveReturnsToOriginalHeading()
        {
            var plan = new RoadSegmentPlan { Kind = RoadSegmentKind.SCurve, LengthM = 600f, Curvature = 0.0025f, LanesStart = 2, LanesEnd = 2 };
            var s = Build(RoadSegmentPlan.Straight(150f, 2), plan);
            var smp = new RoadSplineSample();
            s.SampleAt(600f, ref smp);
            Assert.AreEqual(0f, smp.HeadingRad, 1e-3f);
            Assert.AreEqual(0f, smp.Curvature, 1e-6f);
            s.SampleAt(150f, ref smp);
            Assert.Greater(smp.Curvature, 0f);
            s.SampleAt(450f, ref smp);
            Assert.Less(smp.Curvature, 0f);
            s.SampleAt(300f, ref smp);
            Assert.AreEqual(0f, smp.Curvature, 1e-5f, "zero at the inflection");
        }

        [Test]
        public void HillRaisesGroundAndGradeIsZeroAtEnds()
        {
            var s = Build(RoadSegmentPlan.Straight(150f, 2), RoadSegmentPlan.HillOrDip(RoadSegmentKind.Hill, 400f, 6f, 2), RoadSegmentPlan.Straight(100f, 2));
            var smp = new RoadSplineSample();
            s.SampleAt(0f, ref smp);
            Assert.AreEqual(0f, smp.GradeRad, 1e-6f);
            Assert.AreEqual(0f, smp.Elevation, 1e-6f);
            s.SampleAt(200f, ref smp);
            Assert.AreEqual(6f * MathUtil.Deg2Rad, smp.GradeRad, 1e-4f, "peak grade mid hill");
            s.SampleAt(400f, ref smp);
            Assert.AreEqual(0f, smp.GradeRad, 1e-5f);
            // Elevation gain ~ L * tan(g) * mean(shape) where mean of the double smoothstep bump is 0.5.
            Assert.AreEqual(400f * Math.Tan(6f * MathUtil.Deg2Rad) * 0.5f, smp.Elevation, 0.5f);
            Assert.AreEqual(smp.Elevation, smp.GroundElevation, 1e-6f);
            var d = Build(RoadSegmentPlan.Straight(150f, 2), RoadSegmentPlan.HillOrDip(RoadSegmentKind.Dip, 400f, 6f, 2));
            d.SampleAt(400f, ref smp);
            Assert.Less(smp.Elevation, -10f);
        }

        [Test]
        public void BridgeLiftsDeckAboveGroundWithSmoothRamps()
        {
            var s = Build(RoadSegmentPlan.Straight(150f, 2), RoadSegmentPlan.Elevated(RoadSegmentKind.Bridge, 500f, 10f, 2), RoadSegmentPlan.Straight(100f, 2));
            var smp = new RoadSplineSample();
            s.SampleAt(0f, ref smp);
            Assert.AreEqual(0f, smp.DeckHeight, 1e-5f);
            s.SampleAt(250f, ref smp);
            Assert.AreEqual(10f, smp.DeckHeight, 1e-4f);
            Assert.AreEqual(10f, smp.Elevation, 1e-4f);
            Assert.AreEqual(0f, smp.GroundElevation, 1e-5f);
            Assert.AreEqual(0f, smp.GradeRad, 1e-5f);
            s.SampleAt(50f, ref smp);
            Assert.Greater(smp.GradeRad, 0.02f, "climbing the ramp");
            Assert.AreEqual(5f, smp.DeckHeight, 0.2f, "half height at ramp midpoint");
            s.SampleAt(450f, ref smp);
            Assert.Less(smp.GradeRad, -0.02f, "descending the ramp");
            s.SampleAt(520f, ref smp);
            Assert.AreEqual(0f, smp.DeckHeight, 1e-4f);
            Assert.AreEqual(0f, smp.GradeRad, 1e-5f);
            // Grade matches the numeric derivative of elevation.
            var a = new RoadSplineSample(); var b = new RoadSplineSample();
            for (float d = 0f; d < 500f; d += 7f)
            {
                s.SampleAt(d, ref a); s.SampleAt(d + 1f, ref b);
                Assert.AreEqual(Math.Atan(b.Elevation - a.Elevation), (a.GradeRad + b.GradeRad) * 0.5f, 0.01f, $"grade/elevation mismatch at {d}");
            }
        }

        [Test]
        public void LaneDropRightTapersWidthAndKeepsInnerEdge()
        {
            var s = Build(RoadSegmentPlan.Straight(150f, 3), RoadSegmentPlan.LaneDrop(300f, 3, LaneSide.Right), RoadSegmentPlan.Straight(200f, 2));
            var smp = new RoadSplineSample();
            float lw = s.LaneWidth;
            s.SampleAt(0f, ref smp);
            Assert.AreEqual(3, smp.LaneCount);
            Assert.AreEqual(3f * lw, smp.CarriagewayWidth, 1e-4f);
            Assert.AreEqual(s.MedianHalfWidth, smp.InnerEdge, 1e-5f);
            Assert.AreEqual(s.MedianHalfWidth + 1.5f * lw, smp.CenterOffset, 1e-4f);
            // Taper is centred in the segment: [120, 180] local → 120..180 absolute.
            s.SampleAt(119f, ref smp);
            Assert.AreEqual(3, smp.LaneCount); Assert.IsFalse(smp.InTaper); Assert.AreEqual(3f * lw, smp.CarriagewayWidth, 1e-4f);
            s.SampleAt(150f, ref smp);
            Assert.IsTrue(smp.InTaper); Assert.AreEqual(2.5f * lw, smp.CarriagewayWidth, 1e-3f);
            Assert.AreEqual(2, smp.LaneCount, "integer count switches at the taper midpoint");
            Assert.AreEqual(s.MedianHalfWidth + 1f * lw, smp.CenterOffset, 1e-4f, "surviving lanes anchored on the inner edge");
            s.SampleAt(181f, ref smp);
            Assert.AreEqual(2, smp.LaneCount); Assert.IsFalse(smp.InTaper); Assert.AreEqual(2f * lw, smp.CarriagewayWidth, 1e-4f);
            s.SampleAt(400f, ref smp);
            Assert.AreEqual(2, smp.LaneCount); Assert.AreEqual(s.MedianHalfWidth, smp.InnerEdge, 1e-5f);
            // Width is monotonic non-increasing through the taper.
            float prev = float.MaxValue;
            for (float d = 100f; d <= 200f; d += 0.5f) { s.SampleAt(d, ref smp); Assert.LessOrEqual(smp.CarriagewayWidth, prev + 1e-5f); prev = smp.CarriagewayWidth; }
            Assert.AreEqual(2, s.LaneCountAt(300f));
            Assert.AreEqual(3, s.LaneCountAt(100f));
        }

        [Test]
        public void LaneDropLeftMovesInnerEdgeAndKeepsOuterEdge()
        {
            var s = Build(RoadSegmentPlan.Straight(150f, 3), RoadSegmentPlan.LaneDrop(300f, 3, LaneSide.Left), RoadSegmentPlan.Straight(200f, 2));
            var smp = new RoadSplineSample();
            float lw = s.LaneWidth;
            s.SampleAt(0f, ref smp);
            float outer0 = smp.OuterEdge;
            float middleLaneCentre = smp.CenterOffset; // lane 1 of 3
            s.SampleAt(200f, ref smp);
            Assert.AreEqual(2, smp.LaneCount);
            Assert.AreEqual(outer0, smp.OuterEdge, 1e-4f, "outer edge fixed");
            Assert.AreEqual(s.MedianHalfWidth + lw, smp.InnerEdge, 1e-4f, "inner edge moved out by one lane");
            Assert.AreEqual(1, s.InsetLanesAtEnd(1));
            Assert.AreEqual(LaneSide.Left, smp.ChangeSide);
            // Old lane 1 is new lane 0: its centre is unchanged.
            float newLane0 = smp.CenterOffset - 0.5f * lw;
            Assert.AreEqual(middleLaneCentre, newLane0, 1e-4f);
        }

        [Test]
        public void LaneGainLeftReclaimsClosedLaneOtherwiseGainsOnRight()
        {
            var s = Build(RoadSegmentPlan.Straight(150f, 3), RoadSegmentPlan.LaneDrop(300f, 3, LaneSide.Left), RoadSegmentPlan.LaneGain(240f, 2, LaneSide.Left), RoadSegmentPlan.LaneGain(240f, 3, LaneSide.Left));
            Assert.AreEqual(LaneSide.Left, s.EffectiveChangeSide(2));
            Assert.AreEqual(0, s.InsetLanesAtEnd(2));
            Assert.AreEqual(LaneSide.Right, s.EffectiveChangeSide(3), "no closed lane left to reclaim");
            var smp = new RoadSplineSample();
            s.SampleAt(s.SegmentEnd(3) - 1f, ref smp);
            Assert.AreEqual(4, smp.LaneCount);
            Assert.AreEqual(s.MedianHalfWidth, smp.InnerEdge, 1e-4f);
            Assert.AreEqual(4f * s.LaneWidth, smp.CarriagewayWidth, 1e-3f);
        }

        [Test]
        public void ProjectionRecoversDistanceAlongCurvedRoad()
        {
            var s = BuildGenerated(8, 30, 0.9f);
            var smp = new RoadSplineSample();
            var rnd = new Random(4);
            for (int i = 0; i < 400; i++)
            {
                float d = (float)(s.StartDistance + rnd.NextDouble() * s.TotalLength);
                float lateral = (float)(rnd.NextDouble() * 20.0 - 10.0);
                s.SampleAt(d, ref smp);
                float px = smp.X + smp.RightX * lateral;
                float pz = smp.Z + smp.RightZ * lateral;
                float found = s.ProjectXZ(px, pz, s.StartDistance, s.EndDistance, out float sq);
                Assert.AreEqual(d, found, 0.15f, $"iteration {i}");
                Assert.AreEqual(lateral * lateral, sq, Math.Abs(lateral) * 0.3f + 0.05f);
            }
            // Range limited projection sticks to the window.
            float far = s.ProjectXZ(smp.X, smp.Z, s.StartDistance, s.StartDistance + 100f, out _);
            Assert.LessOrEqual(far, s.StartDistance + 100f + 1f);
        }

        [Test]
        public void ProjectionIsStableWhenCallersAlternateBetweenFarApartPositions()
        {
            var s = BuildGenerated(12, 20, 0.5f);
            var a = new RoadSplineSample(); var b = new RoadSplineSample();
            s.SampleAt(100f, ref a);
            s.SampleAt(3000f, ref b);
            for (int i = 0; i < 50; i++)
            {
                Assert.AreEqual(100f, s.ProjectXZ(a.X, a.Z, s.StartDistance, s.EndDistance, out _), 0.1f);
                Assert.AreEqual(3000f, s.ProjectXZ(b.X, b.Z, s.StartDistance, s.EndDistance, out _), 0.1f);
            }
        }

        [Test]
        public void SegmentLookupMatchesSamplesForThousandsOfQueries()
        {
            var s = BuildGenerated(5, 100, 0.7f);
            var smp = new RoadSplineSample();
            var rnd = new Random(1);
            for (int i = 0; i < 5000; i++)
            {
                float d = (float)(s.StartDistance + rnd.NextDouble() * s.TotalLength);
                int seg = s.FindSegment(d);
                Assert.GreaterOrEqual(seg, 0);
                Assert.LessOrEqual(s.SegmentStart(seg), d + 1e-4f);
                Assert.GreaterOrEqual(s.SegmentEnd(seg), d - 1e-4f);
                Assert.IsTrue(s.SampleAt(d, ref smp));
                Assert.AreEqual(seg, smp.SegmentIndex);
                Assert.AreEqual(s.PlanOf(seg).Kind, smp.Kind);
                Assert.That(smp.LaneCount, Is.InRange(1, 4));
                Assert.That(smp.SegmentT, Is.InRange(0f, 1f));
            }
        }

        [Test]
        public void StepRoundingKeepsSegmentsOnTheGrid()
        {
            var s = new RoadSpline(new RoadSplineSettings { StepM = 2f });
            s.AppendSegment(RoadSegmentPlan.Straight(301f, 2));
            Assert.AreEqual(302f, s.SegmentLength(0), 1e-4f);
            s.AppendSegment(RoadSegmentPlan.Straight(1f, 2));
            Assert.AreEqual(4f, s.SegmentLength(1), 1e-4f, "minimum two steps");
        }
    }
}

using System.Collections.Generic;
using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Environment
{
    public class RoadLayoutGeneratorTests
    {
        const int SegmentCount = 2000;

        [Test]
        public void EveryGeneratedKindIsAMedianSeparatedHighwayWithoutOncomingTraffic()
        {
            // Design §5.3 / §9.2: the generated world is highway only; oncoming traffic belongs to streets and boulevards.
            foreach (RoadSegmentKind kind in System.Enum.GetValues(typeof(RoadSegmentKind)))
            {
                Assert.IsTrue(RoadArchetype.IsHighway(kind), kind + " is a highway kind");
                Assert.IsFalse(RoadArchetype.HasOncomingTraffic(kind), kind + " has no oncoming traffic");
            }
            foreach (var plan in Generate(11, 0.7f, 300)) Assert.IsFalse(plan.HasOncomingTraffic);
            Assert.IsFalse(RoadArchetype.HasOncomingTraffic(RoadSegmentKind.Straight));
        }

        static List<RoadSegmentPlan> Generate(int seed, float difficulty, int count = SegmentCount)
        {
            var g = new RoadLayoutGenerator(seed);
            var list = new List<RoadSegmentPlan>(count);
            for (int i = 0; i < count; i++) list.Add(g.GetNext(i, difficulty));
            return list;
        }

        [TestCase(1, 0f)]
        [TestCase(7, 0.5f)]
        [TestCase(42, 1f)]
        public void LanesAlwaysWithinOneToFourAndContinuous(int seed, float difficulty)
        {
            var plans = Generate(seed, difficulty);
            for (int i = 0; i < plans.Count; i++)
            {
                Assert.That(plans[i].LanesStart, Is.InRange(1, 4), $"segment {i} start lanes");
                Assert.That(plans[i].LanesEnd, Is.InRange(1, 4), $"segment {i} end lanes");
                if (i > 0) Assert.AreEqual(plans[i - 1].LanesEnd, plans[i].LanesStart, $"lane continuity at segment {i}");
                if (!plans[i].IsLaneChange) Assert.AreEqual(plans[i].LanesStart, plans[i].LanesEnd, $"segment {i} changes lanes without being a lane change");
                Assert.Greater(plans[i].LengthM, 19f);
            }
        }

        [TestCase(3, 0f)]
        [TestCase(99, 1f)]
        public void LaneDropsAreAtLeast400MetresApart(int seed, float difficulty)
        {
            var g = new RoadLayoutGenerator(seed);
            float lastDropEnd = float.NegativeInfinity;
            int drops = 0;
            for (int i = 0; i < SegmentCount; i++)
            {
                var p = g.GetNext(i, difficulty);
                float start = g.StartOf(i);
                if (p.Kind == RoadSegmentKind.LaneDrop)
                {
                    Assert.GreaterOrEqual(start - lastDropEnd, 400f - 1e-3f, $"lane drop {drops} at segment {i} too close to previous drop");
                    Assert.AreEqual(p.LanesStart - 1, p.LanesEnd);
                    Assert.AreNotEqual(LaneSide.None, p.LaneDropSide);
                    lastDropEnd = start + p.LengthM;
                    drops++;
                }
            }
            Assert.Greater(drops, 10, "expected some lane drops");
        }

        [TestCase(11)]
        [TestCase(2024)]
        public void CurvesNeverExceedLeanLimitAtDesignSpeed(int seed)
        {
            float maxCurv = RoadLayoutGenerator.MaxSafeCurvature(60f, 50f);
            Assert.AreEqual(9.81f * 1.19175f / 3600f, maxCurv, 1e-5f);
            var plans = Generate(seed, 1f);
            foreach (var p in plans)
            {
                Assert.LessOrEqual(System.Math.Abs(p.Curvature), maxCurv + 1e-7f);
                if (p.Kind == RoadSegmentKind.CurveRight) Assert.Greater(p.Curvature, 0f);
                if (p.Kind == RoadSegmentKind.CurveLeft) Assert.Less(p.Curvature, 0f);
                if (!p.IsCurve) Assert.AreEqual(0f, p.Curvature);
            }
        }

        [Test]
        public void DeterministicPerSeedAndDifferentAcrossSeeds()
        {
            var a = Generate(5, 0.3f, 500);
            var b = Generate(5, 0.3f, 500);
            var c = Generate(6, 0.3f, 500);
            int differences = 0;
            for (int i = 0; i < a.Count; i++)
            {
                Assert.AreEqual(a[i].Kind, b[i].Kind);
                Assert.AreEqual(a[i].LengthM, b[i].LengthM);
                Assert.AreEqual(a[i].Curvature, b[i].Curvature);
                Assert.AreEqual(a[i].LanesEnd, b[i].LanesEnd);
                if (a[i].Kind != c[i].Kind || a[i].LengthM != c[i].LengthM) differences++;
            }
            Assert.Greater(differences, 100);
        }

        [Test]
        public void HigherDifficultyMeansMoreLaneDropsAndTighterCurves()
        {
            int dropsEasy = 0, dropsHard = 0;
            double curvEasy = 0, curvHard = 0;
            int nEasy = 0, nHard = 0;
            for (int seed = 1; seed <= 5; seed++)
            {
                foreach (var p in Generate(seed, 0f))
                {
                    if (p.Kind == RoadSegmentKind.LaneDrop) dropsEasy++;
                    if (p.IsCurve) { curvEasy += System.Math.Abs(p.Curvature); nEasy++; }
                }
                foreach (var p in Generate(seed, 1f))
                {
                    if (p.Kind == RoadSegmentKind.LaneDrop) dropsHard++;
                    if (p.IsCurve) { curvHard += System.Math.Abs(p.Curvature); nHard++; }
                }
            }
            Assert.Greater(dropsHard, dropsEasy * 1.5f);
            Assert.Greater(curvHard / nHard, curvEasy / nEasy * 1.5);
        }

        [Test]
        public void HighDifficultyFavoursNarrowRoads()
        {
            float narrowEasy = 0, narrowHard = 0;
            for (int seed = 1; seed <= 5; seed++)
            {
                foreach (var p in Generate(seed, 0f)) if (p.LanesStart <= 2) narrowEasy++;
                foreach (var p in Generate(seed, 1f)) if (p.LanesStart <= 2) narrowHard++;
            }
            Assert.Greater(narrowHard, narrowEasy);
        }

        [Test]
        public void FirstSegmentIsAStartingStraight()
        {
            var g = new RoadLayoutGenerator(123);
            var p = g.GetNext(0, 1f);
            Assert.AreEqual(RoadSegmentKind.Straight, p.Kind);
            Assert.AreEqual(3, p.LanesStart);
            Assert.GreaterOrEqual(p.LengthM, 400f);
            Assert.AreEqual(0f, g.StartOf(0));
        }

        [Test]
        public void InjectedPlanIsReturnedVerbatimThenGenerationContinues()
        {
            var g = new RoadLayoutGenerator(9);
            var plan = new List<RoadSegmentPlan>
            {
                RoadSegmentPlan.Straight(300f, 3),
                RoadSegmentPlan.LaneDrop(250f, 3, LaneSide.Right),
                RoadSegmentPlan.Curve(400f, 0.002f, 2),
            };
            g.SetPlan(plan);
            Assert.AreEqual(3, g.Count);
            Assert.AreEqual(RoadSegmentKind.LaneDrop, g.GetNext(1, 0f).Kind);
            Assert.AreEqual(2, g.GetNext(1, 0f).LanesEnd);
            Assert.AreEqual(0.002f, g.GetNext(2, 0f).Curvature);
            Assert.AreEqual(300f, g.StartOf(1));
            var next = g.GetNext(3, 0.5f);
            Assert.AreEqual(2, next.LanesStart, "generation continues from the injected lane count");
            Assert.AreEqual(950f, g.StartOf(3));
            for (int i = 4; i < 300; i++) g.GetNext(i, 0.5f);
            Assert.AreEqual(300, g.Count);
        }

        [Test]
        public void InjectedPlanIsSanitised()
        {
            var g = new RoadLayoutGenerator(1);
            g.SetPlan(new[]
            {
                new RoadSegmentPlan { Kind = RoadSegmentKind.Straight, LengthM = 5f, LanesStart = 0, LanesEnd = 0 },
                new RoadSegmentPlan { Kind = RoadSegmentKind.LaneGain, LengthM = 200f, LanesStart = 3, LanesEnd = 4, LaneDropSide = LaneSide.Left },
                new RoadSegmentPlan { Kind = RoadSegmentKind.Straight, LengthM = 100f, LanesStart = 9, LanesEnd = 9 },
            });
            Assert.AreEqual(3, g.GetNext(0, 0f).LanesStart, "missing lane count defaults to the start lanes");
            Assert.AreEqual(3, g.GetNext(0, 0f).LanesEnd);
            Assert.GreaterOrEqual(g.GetNext(0, 0f).LengthM, 20f);
            Assert.AreEqual(LaneSide.Right, g.GetNext(1, 0f).LaneDropSide, "a Left gain with no closed lane becomes a Right gain");
            Assert.AreEqual(4, g.GetNext(2, 0f).LanesStart, "clamped to four lanes");
        }

        [Test]
        public void LeftGainsOnlyFollowLeftDrops()
        {
            for (int seed = 1; seed <= 8; seed++)
            {
                var g = new RoadLayoutGenerator(seed);
                int inset = 0;
                for (int i = 0; i < SegmentCount; i++)
                {
                    var p = g.GetNext(i, 0.8f);
                    if (p.Kind == RoadSegmentKind.LaneDrop && p.LaneDropSide == LaneSide.Left) inset++;
                    if (p.Kind == RoadSegmentKind.LaneGain && p.LaneDropSide == LaneSide.Left)
                    {
                        Assert.Greater(inset, 0, $"seed {seed} segment {i}: Left gain without a closed lane");
                        inset--;
                    }
                }
                Assert.AreEqual(inset, g.LeftInsetLanes);
            }
        }

        [Test]
        public void TunnelsAndBridgesStayAtThreeLanesOrFewerAndNeverRepeat()
        {
            foreach (var seed in new[] { 4, 8, 15, 16 })
            {
                var plans = Generate(seed, 0.6f);
                for (int i = 1; i < plans.Count; i++)
                {
                    var p = plans[i];
                    if (p.IsTunnel || p.IsElevated)
                    {
                        Assert.LessOrEqual(p.LanesStart, 3);
                        Assert.AreNotEqual(plans[i - 1].Kind, p.Kind);
                    }
                    if (p.IsElevated) Assert.Greater(p.DeckHeightM, 0f);
                    if (p.Kind == RoadSegmentKind.Hill) Assert.Greater(p.GradeChangeDeg, 0f);
                    if (p.Kind == RoadSegmentKind.Dip) Assert.Less(p.GradeChangeDeg, 0f);
                    Assert.That(p.SpeedHintMs, Is.InRange(20f, 60f));
                }
            }
        }

        [Test]
        public void GroundElevationStaysAboveSeaLevelAndBelowCap()
        {
            foreach (var seed in new[] { 2, 13, 101, 777 })
            {
                var g = new RoadLayoutGenerator(seed);
                var spline = new RoadSpline(new RoadSplineSettings());
                float elev = 0f;
                int hills = 0, dips = 0;
                for (int i = 0; i < 300; i++)
                {
                    var p = g.GetNext(i, 0.5f);
                    elev += RoadLayoutGenerator.ElevationChange(p);
                    Assert.GreaterOrEqual(elev, -1e-3f, $"seed {seed} segment {i} ({p.Kind}) takes the road below the start level");
                    Assert.LessOrEqual(elev, 120f + 1e-3f);
                    Assert.AreEqual(elev, g.GroundElevationAtEnd, 1e-3f);
                    spline.AppendSegment(p);
                    if (p.Kind == RoadSegmentKind.Hill) hills++;
                    if (p.Kind == RoadSegmentKind.Dip) dips++;
                }
                Assert.Greater(hills, 0);
                Assert.Greater(dips, 0, "dips still occur once there is height to lose");
                var smp = new RoadSplineSample();
                for (float d = spline.StartDistance; d <= spline.EndDistance; d += 5f)
                {
                    spline.SampleAt(d, ref smp);
                    Assert.GreaterOrEqual(smp.GroundElevation, -0.6f, $"seed {seed}: integrated ground elevation dips below sea level at {d}");
                }
            }
        }

        [Test]
        public void AllKindsAppearOverLongRoads()
        {
            var seen = new HashSet<RoadSegmentKind>();
            foreach (var p in Generate(77, 0.5f)) seen.Add(p.Kind);
            foreach (RoadSegmentKind k in System.Enum.GetValues(typeof(RoadSegmentKind))) Assert.IsTrue(seen.Contains(k), $"{k} never generated");
        }
    }
}

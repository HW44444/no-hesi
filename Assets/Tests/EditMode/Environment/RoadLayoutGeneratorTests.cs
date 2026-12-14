using System.Collections.Generic;
using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Environment
{
    public class RoadLayoutGeneratorTests
    {
        const int SegmentCount = 2000;

        [Test]
        public void OnlyStreetsAndBoulevardsCarryOncomingTraffic()
        {
            // Design §5.3 / §9.2: oncoming traffic belongs to city streets and boulevards; every other kind (the ramps
            // included) is a median-separated highway.
            foreach (RoadSegmentKind kind in System.Enum.GetValues(typeof(RoadSegmentKind)))
            {
                bool street = kind == RoadSegmentKind.CityStreet || kind == RoadSegmentKind.Boulevard;
                Assert.AreEqual(street, RoadArchetype.IsStreet(kind), kind + " street");
                Assert.AreEqual(!street, RoadArchetype.IsHighway(kind), kind + " highway");
                Assert.AreEqual(street, RoadArchetype.HasOncomingTraffic(kind), kind + " oncoming traffic");
            }
            int with = 0, without = 0;
            foreach (var plan in Generate(11, 0.7f, 600))
            {
                Assert.AreEqual(plan.IsStreet, plan.HasOncomingTraffic);
                if (plan.HasOncomingTraffic) with++; else without++;
            }
            Assert.Greater(with, 0, "a long road has street segments with oncoming traffic");
            Assert.Greater(without, with, "most of the road is still highway");
        }

        [Test]
        public void ArchetypeLaneRangesFollowTheDesignTable()
        {
            Assert.AreEqual(1, RoadArchetype.MinLanes(RoadSegmentKind.CityStreet));
            Assert.AreEqual(2, RoadArchetype.MaxLanes(RoadSegmentKind.CityStreet));
            Assert.AreEqual(2, RoadArchetype.MinLanes(RoadSegmentKind.Boulevard));
            Assert.AreEqual(2, RoadArchetype.MaxLanes(RoadSegmentKind.Boulevard));
            Assert.AreEqual(1, RoadArchetype.MinLanes(RoadSegmentKind.Ramp));
            Assert.AreEqual(2, RoadArchetype.MaxLanes(RoadSegmentKind.Ramp));
            Assert.AreEqual(4, RoadArchetype.MaxLanes(RoadSegmentKind.Straight));
            Assert.IsFalse(RoadArchetype.FitsLanes(RoadSegmentKind.Boulevard, 1));
            Assert.IsFalse(RoadArchetype.FitsLanes(RoadSegmentKind.CityStreet, 3));
            Assert.IsTrue(RoadArchetype.FitsLanes(RoadSegmentKind.CityStreet, 1));
            // The factories clamp to the range.
            Assert.AreEqual(2, RoadSegmentPlan.Street(RoadSegmentKind.Boulevard, 300f, 0f, 1, 150f).LanesStart);
            Assert.AreEqual(2, RoadSegmentPlan.Street(RoadSegmentKind.CityStreet, 300f, 0f, 4, 100f).LanesEnd);
            Assert.AreEqual(2, RoadSegmentPlan.Ramp(200f, 0.003f, 4f, 3).LanesStart);
            Assert.AreEqual(RoadSegmentKind.CityStreet, RoadSegmentPlan.Street(RoadSegmentKind.Tunnel, 300f, 0f, 2, 100f).Kind, "not a street kind: falls back to a city street");
            // Cross streets: four-way on a city street, only on the city side of the coastal boulevard.
            Assert.IsTrue(RoadArchetype.HasCrossStreet(RoadSegmentKind.CityStreet, LaneSide.Left));
            Assert.IsTrue(RoadArchetype.HasCrossStreet(RoadSegmentKind.CityStreet, LaneSide.Right));
            Assert.IsFalse(RoadArchetype.HasCrossStreet(RoadSegmentKind.Boulevard, LaneSide.Left));
            Assert.IsTrue(RoadArchetype.HasCrossStreet(RoadSegmentKind.Boulevard, LaneSide.Right));
            Assert.IsFalse(RoadArchetype.HasCrossStreet(RoadSegmentKind.Straight, LaneSide.Right));
            Assert.IsTrue(RoadArchetype.IsCoastal(RoadSegmentKind.Boulevard));
            Assert.IsFalse(RoadArchetype.IsCoastal(RoadSegmentKind.CityStreet));
        }

        [TestCase(1, 0f)]
        [TestCase(7, 0.5f)]
        [TestCase(42, 1f)]
        [TestCase(2024, 0.2f)]
        public void StreetDistrictsFollowTheTransitionRules(int seed, float difficulty)
        {
            // Design §5.2 / §5.3: a district is ramp → city street or boulevard segments → ramp, entered only from a
            // road already narrowed to the archetype's lanes, and it keeps that lane count throughout.
            var g = new RoadLayoutGenerator(seed);
            var plans = new List<RoadSegmentPlan>(SegmentCount);
            for (int i = 0; i < SegmentCount; i++) plans.Add(g.GetNext(i, difficulty));
            int districts = 0, boulevards = 0, cityStreets = 0, ramps = 0;
            float streetLength = 0f, total = 0f, firstStreetAt = -1f;
            float cap = g.CurvatureCap(RoadSegmentKind.CityStreet);
            for (int i = 1; i < plans.Count - 1; i++)
            {
                var p = plans[i]; var prev = plans[i - 1]; var next = plans[i + 1];
                total += p.LengthM;
                if (p.IsStreet)
                {
                    if (firstStreetAt < 0f) firstStreetAt = g.StartOf(i);
                    streetLength += p.LengthM;
                    if (p.Kind == RoadSegmentKind.Boulevard) boulevards++; else cityStreets++;
                    Assert.IsTrue(prev.IsStreet || prev.Kind == RoadSegmentKind.Ramp, $"segment {i}: a {p.Kind} is entered from a ramp or another street segment, not {prev.Kind}");
                    Assert.IsTrue(next.IsStreet || next.Kind == RoadSegmentKind.Ramp, $"segment {i}: a {p.Kind} is left through a ramp, not {next.Kind}");
                    if (prev.IsStreet) Assert.AreEqual(prev.Kind, p.Kind, "one archetype per district");
                    Assert.IsTrue(RoadArchetype.FitsLanes(p.Kind, p.LanesStart), $"segment {i}: {p.Kind} with {p.LanesStart} lanes");
                    Assert.AreEqual(p.LanesStart, p.LanesEnd);
                    Assert.Greater(p.IntersectionSpacingM, 50f, "streets have intersections");
                    Assert.Greater(RoadIntersections.Count(p, p.LengthM), 0);
                    Assert.LessOrEqual(System.Math.Abs(p.Curvature), cap + 1e-7f);
                    Assert.LessOrEqual(System.Math.Abs(p.Curvature) * 0.75f * p.LengthM, 90f * MathUtil.Deg2Rad + 1e-3f, "one street segment turns at most 90°");
                }
                else Assert.AreEqual(0f, p.IntersectionSpacingM, $"segment {i}: only streets have intersections");
                if (p.Kind == RoadSegmentKind.Ramp)
                {
                    ramps++;
                    Assert.IsTrue(RoadArchetype.FitsLanes(RoadSegmentKind.Ramp, p.LanesStart));
                    Assert.AreEqual(p.LanesStart, p.LanesEnd);
                    Assert.IsTrue(prev.IsStreet != next.IsStreet, $"segment {i}: a ramp connects the highway and a street district (prev {prev.Kind}, next {next.Kind})");
                    if (next.IsStreet) districts++;
                    Assert.Greater(System.Math.Abs(p.Curvature), cap * 0.8f, "a ramp is a tight spiral");
                    Assert.LessOrEqual(System.Math.Abs(p.Curvature), cap + 1e-7f);
                    Assert.LessOrEqual(System.Math.Abs(p.GradeChangeDeg), 5f + 1e-4f);
                }
            }
            Assert.Greater(districts, 5, "districts keep coming");
            Assert.Greater(cityStreets, 0);
            Assert.Greater(ramps, districts, "an entry and an exit ramp per district");
            Assert.That(streetLength / total, Is.InRange(0.05f, 0.4f), "streets are a real but minor share of the road");
            Assert.That(firstStreetAt, Is.InRange(1000f, 12000f), "the first district arrives within the first minutes of a run");
            if (seed == 7) Assert.Greater(boulevards, 0, "boulevards appear as well");
        }

        [Test]
        public void CityStreetsHaveTheTightestTurnsOfTheWorld()
        {
            // Design §5.3: city streets are the slowest archetype with the tightest turns, boulevards have wide curves.
            foreach (float difficulty in new[] { 0f, 1f })
            {
                var g = new RoadLayoutGenerator(31);
                float highway = 0f, city = 0f, boulevard = 0f;
                for (int i = 0; i < SegmentCount; i++)
                {
                    var p = g.GetNext(i, difficulty);
                    float k = System.Math.Abs(p.Curvature);
                    if (p.Kind == RoadSegmentKind.CityStreet) city = System.Math.Max(city, k);
                    else if (p.Kind == RoadSegmentKind.Boulevard) boulevard = System.Math.Max(boulevard, k);
                    else if (p.IsCurve) highway = System.Math.Max(highway, k);
                }
                Assert.Greater(city, highway * 1.05f, $"difficulty {difficulty}: the tightest city turn beats the tightest highway curve");
                Assert.Less(boulevard, city * 0.7f, "boulevard curves are wide");
                Assert.Greater(boulevard, 0f);
            }
            // The street cap is the lean limit at the highest police minimum speed (200 km/h), so it stays rideable there.
            var gen = new RoadLayoutGenerator(1);
            Assert.AreEqual(RoadLayoutGenerator.MaxSafeCurvature(200f / 3.6f, 50f), gen.CurvatureCap(RoadSegmentKind.CityStreet), 1e-7f);
            Assert.AreEqual(gen.CurvatureCap(RoadSegmentKind.CityStreet), gen.CurvatureCap(RoadSegmentKind.Ramp), 1e-9f);
            Assert.AreEqual(RoadLayoutGenerator.MaxSafeCurvature(60f, 50f), gen.CurvatureCap(RoadSegmentKind.CurveLeft), 1e-9f);
            Assert.Greater(gen.CurvatureCap(RoadSegmentKind.CityStreet), gen.CurvatureCap(RoadSegmentKind.SCurve));
        }

        [Test]
        public void AWideHighwayIsNarrowedBeforeAStreetDistrict()
        {
            // No jump from a 4-lane highway to a street (design §5.2): the lane reductions come first, 400 m apart.
            var settings = new RoadLayoutSettings { StartLanes = 4, StreetDebtAtStart = 1f, LaneDropsPerKmAtMinDifficulty = 0f, LaneDropsPerKmAtMaxDifficulty = 0f };
            var g = new RoadLayoutGenerator(5, settings);
            int drops = 0, firstStreet = -1;
            for (int i = 0; i < 60 && firstStreet < 0; i++)
            {
                var p = g.GetNext(i, 0f);
                if (p.Kind == RoadSegmentKind.LaneDrop) drops++;
                if (p.IsStreet) firstStreet = i;
                else if (p.Kind != RoadSegmentKind.Ramp) Assert.IsFalse(g.InStreetDistrict);
            }
            Assert.Greater(firstStreet, 0, "the district is reached");
            Assert.AreEqual(2, drops, "4 → 3 → 2 lanes through two lane-reduction segments");
            Assert.AreEqual(RoadSegmentKind.Ramp, g.GetNext(firstStreet - 1, 0f).Kind);
            Assert.AreEqual(2, g.GetNext(firstStreet, 0f).LanesStart);
            Assert.IsTrue(g.InStreetDistrict);
        }

        [Test]
        public void StreetDistrictsCanBeSwitchedOff()
        {
            var g = new RoadLayoutGenerator(7, new RoadLayoutSettings { StreetDistrictsPerKm = 0f });
            for (int i = 0; i < 800; i++)
            {
                var p = g.GetNext(i, 0.5f);
                Assert.IsFalse(p.IsStreet);
                Assert.AreNotEqual(RoadSegmentKind.Ramp, p.Kind);
            }
        }

        [Test]
        public void InjectedStreetPlansAreSanitisedAndLeftThroughARamp()
        {
            var g = new RoadLayoutGenerator(3, new RoadLayoutSettings { StreetDistrictsPerKm = 0f });
            g.SetPlan(new[]
            {
                RoadSegmentPlan.Straight(300f, 2),
                new RoadSegmentPlan { Kind = RoadSegmentKind.CityStreet, LengthM = 300f, LanesStart = 4, LanesEnd = 3, IntersectionSpacingM = -5f, LaneDropSide = LaneSide.Left },
            });
            var street = g.GetNext(1, 0f);
            Assert.AreEqual(2, street.LanesStart, "clamped to the archetype's range");
            Assert.AreEqual(2, street.LanesEnd);
            Assert.AreEqual(LaneSide.None, street.LaneDropSide);
            Assert.AreEqual(0f, street.IntersectionSpacingM);
            Assert.IsTrue(g.InStreetDistrict);
            Assert.AreEqual(RoadSegmentKind.Ramp, g.GetNext(2, 0f).Kind, "generation leaves the injected street through a ramp");
            Assert.IsFalse(g.GetNext(3, 0f).IsStreet);
            Assert.IsFalse(g.InStreetDistrict);
        }

        [Test]
        public void IntersectionsAreCentredAndKeepClearOfTheSegmentEnds()
        {
            var street = RoadSegmentPlan.Street(RoadSegmentKind.CityStreet, 400f, 0f, 2, 110f);
            Assert.AreEqual(3, RoadIntersections.Count(street, 400f));   // usable 310 m → 1 + 2
            Assert.AreEqual(90f, RoadIntersections.Offset(street, 400f, 0), 1e-3f);
            Assert.AreEqual(200f, RoadIntersections.Offset(street, 400f, 1), 1e-3f);
            Assert.AreEqual(310f, RoadIntersections.Offset(street, 400f, 2), 1e-3f);
            Assert.AreEqual(310f, RoadIntersections.Offset(street, 400f, 9), 1e-3f, "index clamped");
            Assert.AreEqual(0f, RoadIntersections.DistanceToNearest(street, 400f, 200f), 1e-3f);
            Assert.AreEqual(55f, RoadIntersections.DistanceToNearest(street, 400f, 145f), 1e-3f);
            for (float len = 60f; len < 700f; len += 7f)
            {
                int n = RoadIntersections.Count(street, len);
                if (len < 2f * RoadIntersections.EndMarginM) { Assert.AreEqual(0, n); continue; }
                Assert.GreaterOrEqual(n, 1);
                Assert.GreaterOrEqual(RoadIntersections.Offset(street, len, 0), RoadIntersections.EndMarginM - 1e-3f);
                Assert.LessOrEqual(RoadIntersections.Offset(street, len, n - 1), len - RoadIntersections.EndMarginM + 1e-3f);
                Assert.AreEqual(len, RoadIntersections.Offset(street, len, 0) + RoadIntersections.Offset(street, len, n - 1), 1e-2f, "symmetric");
            }
            Assert.AreEqual(0, RoadIntersections.Count(RoadSegmentPlan.Straight(400f, 2), 400f), "highways have none");
            Assert.AreEqual(0, RoadIntersections.Count(RoadSegmentPlan.Street(RoadSegmentKind.Boulevard, 400f, 0f, 2, 0f), 400f), "spacing 0 = none");
            Assert.IsTrue(float.IsPositiveInfinity(RoadIntersections.DistanceToNearest(RoadSegmentPlan.Straight(400f, 2), 400f, 100f)));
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
            var g = new RoadLayoutGenerator(seed);
            for (int i = 0; i < SegmentCount; i++)
            {
                var p = g.GetNext(i, 1f);
                // Highway kinds are capped at the highway design speed; streets and ramps at the street design speed.
                bool streetCap = p.IsStreet || p.Kind == RoadSegmentKind.Ramp;
                Assert.LessOrEqual(System.Math.Abs(p.Curvature), (streetCap ? g.CurvatureCap(p.Kind) : maxCurv) + 1e-7f);
                if (p.Kind == RoadSegmentKind.CurveRight) Assert.Greater(p.Curvature, 0f);
                if (p.Kind == RoadSegmentKind.CurveLeft) Assert.Less(p.Curvature, 0f);
                if (!p.IsCurve && !streetCap) Assert.AreEqual(0f, p.Curvature);
                Assert.AreEqual(p.IsCurve && p.Kind != RoadSegmentKind.SCurve || streetCap, p.IsSingleTurn);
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

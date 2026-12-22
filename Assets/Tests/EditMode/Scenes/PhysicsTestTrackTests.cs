using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Scenes;
using NUnit.Framework;

namespace NoHesi.Tests.Scenes
{
    public class PhysicsTestTrackTests
    {
        // Half width of everything the road builds on one side: median 1.5, three 3.6 m lanes, shoulder 2.5, barrier 0.35, verge 14.
        const float RoadHalfWidth = 1.5f + 3f * 3.6f + 2.5f + 0.35f + 14f;

        static RoadSegmentPlan Loop(List<RoadSegmentPlan> plan) => plan[plan.Count - 2];
        static RoadSegmentPlan Tail(List<RoadSegmentPlan> plan) => plan[plan.Count - 1];

        /// <summary>The plan integrated by the real spline, exactly as the RoadNetwork does (1 m step, start 150 m behind the origin).</summary>
        static RoadSpline Integrate(PhysicsTestTrackSettings s, List<RoadSegmentPlan> plan)
        {
            var spline = new RoadSpline(new RoadSplineSettings { StepM = 1f, CurveEaseFraction = s.CurveEaseFraction, StartDistance = -s.StartBehindM, StartX = 0f, StartZ = -s.StartBehindM });
            foreach (var p in plan) spline.AppendSegment(p);
            return spline;
        }

        [Test]
        public void Build_ProducesStraightLoopStraightWithTheRequestedLanes()
        {
            var s = new PhysicsTestTrackSettings { Lanes = 2, StraightPieceM = 0f };
            var plan = PhysicsTestTrack.Build(s);
            Assert.AreEqual(3, plan.Count);
            Assert.AreEqual(RoadSegmentKind.Straight, plan[0].Kind);
            Assert.IsTrue(plan[1].IsCurve);
            Assert.AreEqual(RoadSegmentKind.Straight, plan[2].Kind);
            foreach (var p in plan) { Assert.AreEqual(2, p.LanesStart); Assert.AreEqual(2, p.LanesEnd); }
        }

        [Test]
        public void FirstStraight_CoversTheRoadBehindTheStartPlusThreeKilometres()
        {
            var s = new PhysicsTestTrackSettings { StraightLengthM = 3000f, StartBehindM = 150f, StraightPieceM = 0f };
            var plan = PhysicsTestTrack.Build(s);
            Assert.AreEqual(3150f, plan[0].LengthM, 1e-3f);
            Assert.AreEqual(3000f, PhysicsTestTrack.LoopStartM(s), 1e-3f);
            Assert.AreEqual(3150f, PhysicsTestTrack.StraightTotalM(s), 1e-3f);
        }

        [Test]
        public void Straight_IsPlannedInPieces_SoOnlyTheStartIsBuiltAtOnce()
        {
            var s = new PhysicsTestTrackSettings { StraightLengthM = 3000f, StartBehindM = 150f, StraightPieceM = 500f };
            var plan = PhysicsTestTrack.Build(s);
            int pieces = PhysicsTestTrack.StraightPieceCount(s);
            Assert.AreEqual(7, pieces, "six 500 m pieces and the 150 m remainder");
            Assert.AreEqual(pieces + 2, plan.Count);
            float sum = 0f;
            for (int i = 0; i < pieces; i++)
            {
                Assert.AreEqual(RoadSegmentKind.Straight, plan[i].Kind);
                Assert.GreaterOrEqual(plan[i].LengthM, PhysicsTestTrack.MinStraightPieceM, "piece " + i);
                Assert.AreEqual(plan[i].LengthM, (float)System.Math.Round(plan[i].LengthM), 1e-4f, "whole metres: the spline step cannot shift the loop");
                sum += plan[i].LengthM;
            }
            Assert.AreEqual(3150f, sum, 1e-3f);
            Assert.IsTrue(plan[pieces].IsCurve, "the loop follows the last piece");

            // The RoadNetwork builds every segment that starts at or before the requested distance: with the default
            // 600 m of initial build that is the first two pieces (-150..350, 350..850), not the whole straight.
            var spline = Integrate(s, plan);
            int builtAtOnce = 0;
            for (int i = 0; i < spline.SegmentCount; i++) if (spline.SegmentStart(i) <= 600f) builtAtOnce++;
            Assert.AreEqual(2, builtAtOnce);
            Assert.AreEqual(3000f, spline.SegmentStart(pieces), 1e-3f, "the loop starts exactly at the end of the straight");

            // A remainder shorter than the minimum is merged into the last full piece instead of becoming a sliver.
            var merged = PhysicsTestTrack.Build(new PhysicsTestTrackSettings { StraightLengthM = 1000f, StartBehindM = 20f, StraightPieceM = 500f });
            Assert.AreEqual(2 + 2, merged.Count);
            Assert.AreEqual(500f, merged[0].LengthM, 1e-3f);
            Assert.AreEqual(520f, merged[1].LengthM, 1e-3f);
            // A fractional or tiny piece length is floored to whole metres and raised to the minimum.
            Assert.AreEqual(PhysicsTestTrack.MinStraightPieceM, PhysicsTestTrack.StraightPieceLengthM(new PhysicsTestTrackSettings { StraightPieceM = 3.7f }), 1e-6f);
            Assert.AreEqual(250f, PhysicsTestTrack.StraightPieceLengthM(new PhysicsTestTrackSettings { StraightPieceM = 250.9f }), 1e-6f);
            Assert.AreEqual(0f, PhysicsTestTrack.StraightPieceLengthM(new PhysicsTestTrackSettings { StraightPieceM = -1f }), 1e-6f);
        }

        [Test]
        public void LoopCurvature_IsOneOverRadius_AndUnderTheLeanCap()
        {
            var s = new PhysicsTestTrackSettings();
            float k = PhysicsTestTrack.LoopCurvature(s);
            Assert.AreEqual(1f / 410f, k, 1e-7f, "the default radius is the one that is built, not a value the cap overrides");
            Assert.LessOrEqual(k, PhysicsTestTrack.CurvatureCap(s));
            var layout = new RoadLayoutGenerator(1).Settings;
            Assert.AreEqual(layout.MaxLeanDeg, s.MaxLeanDeg, 1e-6f, "the road layout's own limits");
            Assert.AreEqual(layout.DesignSpeedMs, s.DesignSpeedMs, 1e-6f);
            Assert.AreEqual(1f / 450f, PhysicsTestTrack.LoopCurvature(new PhysicsTestTrackSettings { LoopRadiusM = 450f }), 1e-7f);
            Assert.AreEqual(RoadLayoutGenerator.MaxSafeCurvature(60f, 42f), PhysicsTestTrack.CurvatureCap(s), 1e-9f);
        }

        [Test]
        public void LoopRadius_IsClampedToTheCurvatureCap()
        {
            var s = new PhysicsTestTrackSettings { LoopRadiusM = 50f };
            float cap = PhysicsTestTrack.CurvatureCap(s);
            Assert.AreEqual(1f / cap, PhysicsTestTrack.EffectiveRadiusM(s), 1e-3f);
            Assert.AreEqual(cap, PhysicsTestTrack.LoopCurvature(s), 1e-9f);
            var plan = PhysicsTestTrack.Build(s);
            Assert.AreEqual(cap, Loop(plan).Curvature, 1e-9f);
        }

        [Test]
        public void LoopLength_GivesTheRequestedTurnThroughTheMeanCurvature()
        {
            var s = new PhysicsTestTrackSettings { LoopRadiusM = 450f, LoopTurnDeg = 150f, CurveEaseFraction = 0.25f };
            float length = PhysicsTestTrack.LoopLengthM(s);
            float meanK = PhysicsTestTrack.LoopCurvature(s) * PhysicsTestTrack.MeanCurvatureFraction(s);
            Assert.AreEqual(0.75f, PhysicsTestTrack.MeanCurvatureFraction(s), 1e-6f);
            Assert.AreEqual(150f * MathUtil.Deg2Rad, meanK * length, 1e-4f, "turn = mean curvature x length");
            Assert.AreEqual(150f * MathUtil.Deg2Rad * 450f / 0.75f, length, 1e-2f);
        }

        [Test]
        public void LoopTurn_DefaultsToAHalfTurn_AndIsClampedToIt()
        {
            Assert.AreEqual(180f, new PhysicsTestTrackSettings().LoopTurnDeg, 1e-6f);
            Assert.AreEqual(180f, PhysicsTestTrack.EffectiveTurnDeg(new PhysicsTestTrackSettings { LoopTurnDeg = 270f }), 1e-6f);
            Assert.AreEqual(-180f, PhysicsTestTrack.EffectiveTurnDeg(new PhysicsTestTrackSettings { LoopTurnDeg = -400f }), 1e-6f);
            Assert.AreEqual(90f, PhysicsTestTrack.EffectiveTurnDeg(new PhysicsTestTrackSettings { LoopTurnDeg = 90f }), 1e-6f);
            Assert.AreEqual(PhysicsTestTrack.LoopLengthM(new PhysicsTestTrackSettings { LoopTurnDeg = 180f }), PhysicsTestTrack.LoopLengthM(new PhysicsTestTrackSettings { LoopTurnDeg = 270f }), 1e-3f,
                "a three-quarter turn is built as a half turn");
        }

        /// <summary>
        /// Smallest horizontal distance from the centreline of the main straight to the centreline of the road after it,
        /// from <paramref name="fromM"/> metres past the end of the straight (the first metres of the loop are the same
        /// road leaving it) to the end of the tail.
        /// </summary>
        static float ClearanceToTheStraight(PhysicsTestTrackSettings s, float fromM, out float headingAtEndDeg)
        {
            var plan = PhysicsTestTrack.Build(s);
            var spline = Integrate(s, plan);
            float loopStart = PhysicsTestTrack.LoopStartM(s);
            float straightMinZ = -s.StartBehindM, straightMaxZ = loopStart;
            var sample = new RoadSplineSample();
            float min = float.MaxValue;
            for (float d = loopStart + fromM; d <= spline.EndDistance; d += 2f)
            {
                Assert.IsTrue(spline.SampleAt(d, ref sample));
                float dz = sample.Z < straightMinZ ? straightMinZ - sample.Z : (sample.Z > straightMaxZ ? sample.Z - straightMaxZ : 0f);
                float dist = (float)System.Math.Sqrt(sample.X * sample.X + dz * dz);
                if (dist < min) min = dist;
            }
            Assert.IsTrue(spline.SampleAt(spline.EndDistance, ref sample));
            headingAtEndDeg = sample.HeadingRad * MathUtil.Rad2Deg;
            return min;
        }

        [Test]
        public void BuiltTrack_NeverComesBackToTheMainStraight()
        {
            // Two road cross-sections (each about 15 m from centreline to barrier) must fit between the centrelines.
            const float twoRoads = 2f * (1.5f + 3f * 3.6f + 2.5f + 0.35f) + 5f;
            var def = new PhysicsTestTrackSettings();
            float tailClearance = ClearanceToTheStraight(def, PhysicsTestTrack.LoopLengthM(def), out float heading);
            Assert.AreEqual(180f, heading, 0.5f, "the default tail runs back parallel to the straight");
            Assert.Greater(tailClearance, 500f, "about two loop radii away (got " + tailClearance + " m)");

            // Whatever turn is asked for, either direction, including the old three-quarter loop whose tail crossed
            // the straight at grade 106 m before its end. From 150 m into the loop the road has left the straight
            // for good; before that it is the same carriageway bending away.
            foreach (float turn in new[] { 45f, 90f, 135f, 180f, 225f, 270f, 360f, -90f, -180f, -270f })
            {
                foreach (float tail in new[] { 600f, 3000f })
                {
                    var s = new PhysicsTestTrackSettings { LoopTurnDeg = turn, TailStraightM = tail };
                    float clearance = ClearanceToTheStraight(s, 150f, out _);
                    Assert.Greater(clearance, twoRoads, "turn " + turn + " deg, tail " + tail + " m: clearance " + clearance + " m");
                }
            }
        }

        [Test]
        public void SkidPad_LiesBesideTheStraight_ClearOfTheWholeTrack()
        {
            foreach (float turn in new[] { 180f, 90f, -180f, -90f })
            {
                var s = new PhysicsTestTrackSettings { LoopTurnDeg = turn };
                var pad = PhysicsTestTrack.SkidPad(s, RoadHalfWidth);
                Assert.AreEqual(s.SkidPadSizeM, pad.SizeXM, 1e-3f);
                Assert.AreEqual(s.SkidPadSizeM, pad.SizeZM, 1e-3f);
                if (turn > 0f) Assert.AreEqual(-(RoadHalfWidth + s.SkidPadGapM), pad.MaxX, 1e-3f, "a right-hand loop puts the pad on the left of the road");
                else Assert.AreEqual(RoadHalfWidth + s.SkidPadGapM, pad.MinX, 1e-3f, "a left-hand loop puts it on the right");
                Assert.IsTrue(pad.Contains(pad.StartX, pad.StartZ));

                // No point of the built track (centreline ± its half width) touches the pad.
                var spline = Integrate(s, PhysicsTestTrack.Build(s));
                var sample = new RoadSplineSample();
                for (float d = spline.StartDistance; d <= spline.EndDistance; d += 5f)
                {
                    Assert.IsTrue(spline.SampleAt(d, ref sample));
                    Assert.Less(pad.EdgeDistanceM(sample.X, sample.Z), -(RoadHalfWidth + s.SkidPadGapM) + 0.5f, "turn " + turn + ": road at " + d + " m is too close to the pad");
                }
            }
        }

        [Test]
        public void SkidPadLayout_EdgeDistanceIsSignedAndContainsAgrees()
        {
            var pad = new SkidPadLayout { CenterX = -100f, CenterZ = 50f, SizeXM = 200f, SizeZM = 100f };
            Assert.AreEqual(-200f, pad.MinX); Assert.AreEqual(0f, pad.MaxX); Assert.AreEqual(0f, pad.MinZ); Assert.AreEqual(100f, pad.MaxZ);
            Assert.AreEqual(50f, pad.EdgeDistanceM(-100f, 50f), 1e-4f, "centre: the nearer pair of edges");
            Assert.AreEqual(10f, pad.EdgeDistanceM(-10f, 50f), 1e-4f);
            Assert.AreEqual(0f, pad.EdgeDistanceM(0f, 50f), 1e-4f);
            Assert.AreEqual(-5f, pad.EdgeDistanceM(5f, 50f), 1e-4f);
            Assert.AreEqual(-5f, pad.EdgeDistanceM(3f, 104f), 1e-4f, "outside a corner: distance to the corner");
            Assert.IsTrue(pad.Contains(-1f, 1f));
            Assert.IsFalse(pad.Contains(1f, 1f));
            Assert.IsFalse(pad.Contains(-1f, 101f));
            // Degenerate settings still give a usable pad.
            var tiny = PhysicsTestTrack.SkidPad(new PhysicsTestTrackSettings { SkidPadSizeM = -5f, SkidPadGapM = -9f }, -3f);
            Assert.AreEqual(100f, tiny.SizeXM, 1e-3f);
            Assert.AreEqual(0f, tiny.MaxX, 1e-3f);
            Assert.IsTrue(tiny.Contains(tiny.StartX, tiny.StartZ));
            Assert.IsNotNull(PhysicsTestTrack.Build(null));
            Assert.AreEqual(600f, PhysicsTestTrack.SkidPad(null, 10f).SizeXM, 1e-3f);
        }

        /// <summary>
        /// Runs one of the steering scripts against the Physics area's Core lean plant for the stock reference bike and
        /// integrates the path over the ground (x to the right of the start heading, z along it).
        /// </summary>
        static void RideScript(ScenarioKind kind, out float maxRight, out float minRight, out float maxAhead, out float minAhead, out float rightAtWindowStart)
        {
            var spec = BikeCatalog.Get(BikeCatalog.Raiton1000R);
            var sim = new LeanResponseSimulator(spec, new LeanModel(spec));
            var model = new ScenarioRunnerModel();
            var def = ScenarioCatalog.Get(kind);
            sim.Reset(def.StartSpeedMs);
            model.Start(kind);
            float x = 0f, z = 0f, heading = 0f, dt = sim.Config.Dt;
            maxRight = 0f; minRight = 0f; maxAhead = 0f; minAhead = 0f; rightAtWindowStart = float.NaN;
            var th = model.Thresholds;
            float windowStart = th.CorneringSettleS + th.CorneringHoldS - th.CorneringAverageWindowS;
            while (model.IsRunning)
            {
                var input = model.Step(new ScenarioTelemetry
                {
                    SpeedMs = sim.SpeedMs, LeanDeg = sim.LeanDeg, LeanRateDegS = sim.LeanRateDegS, FrontGrounded = true, DistanceM = z
                }, dt);
                sim.Step(input.Steer);
                heading += sim.YawRateRadS * dt;
                x += (float)System.Math.Sin(heading) * sim.SpeedMs * dt;
                z += (float)System.Math.Cos(heading) * sim.SpeedMs * dt;
                if (x > maxRight) maxRight = x;
                if (x < minRight) minRight = x;
                if (z > maxAhead) maxAhead = z;
                if (z < minAhead) minAhead = z;
                if (float.IsNaN(rightAtWindowStart) && model.ElapsedS >= windowStart) rightAtWindowStart = x;
            }
        }

        [Test]
        public void SteeringScripts_LeaveTheCarriageway_ButStayOnTheSkidPad()
        {
            var s = new PhysicsTestTrackSettings();
            var pad = PhysicsTestTrack.SkidPad(s, RoadHalfWidth);
            // From the centre lane of three the side barrier is 5.4 m of lanes + 2.5 m of shoulder away.
            const float barrierFromCentreLane = 1.5f * 3.6f + 2.5f;
            const float margin = 40f;

            RideScript(ScenarioKind.Cornering100, out float right, out float left, out float ahead, out float behind, out float atWindow);
            Assert.Greater(atWindow, barrierFromCentreLane, "before the lean is even averaged the bike is past where the barrier would be (" + atWindow + " m)");
            Assert.Greater(right, 50f, "the held lean carries the bike tens of metres sideways (" + right + " m)");

            foreach (var kind in new[] { ScenarioKind.Cornering100, ScenarioKind.CountersteerStep, ScenarioKind.MaxLean, ScenarioKind.LowSide })
            {
                Assert.IsTrue(ScenarioCatalog.Get(kind).NeedsOpenArea);
                RideScript(kind, out right, out left, out ahead, out behind, out _);
                Assert.Less(pad.StartX + right, pad.MaxX - margin, kind + ": " + right + " m to the right");
                Assert.Greater(pad.StartX + left, pad.MinX + margin, kind + ": " + left + " m to the left");
                Assert.Less(pad.StartZ + ahead, pad.MaxZ - margin, kind + ": " + ahead + " m ahead");
                Assert.Greater(pad.StartZ + behind, pad.MinZ + margin, kind + ": " + behind + " m behind");
            }

            // Worst cases the scripts could produce on a mis-tuned bike: dead straight for the longest timeout at the
            // highest start speed, and the tightest circle a 60 degree lean gives at the lowest one, both stay on the pad.
            float longest = 0f, fastest = 0f, slowest = float.MaxValue;
            foreach (var def in ScenarioCatalog.All)
            {
                if (!def.NeedsOpenArea) continue;
                longest = System.Math.Max(longest, def.TimeoutS);
                fastest = System.Math.Max(fastest, def.StartSpeedMs);
                slowest = System.Math.Min(slowest, def.StartSpeedMs);
            }
            Assert.Less(pad.StartZ + fastest * longest, pad.MaxZ - margin, "straight on for the whole timeout");
            float tightRadius = slowest * slowest / (MathUtil.Gravity * (float)System.Math.Tan(60.0 * System.Math.PI / 180.0));
            Assert.Greater(pad.StartZ - tightRadius, pad.MinZ + margin, "a full tight circle comes back behind the start pose");
            Assert.Less(pad.StartX + 2f * tightRadius, pad.MaxX - margin);
            float wideRadius = fastest * fastest / (MathUtil.Gravity * (float)System.Math.Tan(15.0 * System.Math.PI / 180.0));
            Assert.Less(pad.StartX + System.Math.Min(2f * wideRadius, fastest * longest), pad.MaxX - margin, "a shallow 15 degree lean for the whole timeout");
        }

        [Test]
        public void NegativeTurn_ProducesALeftCurve()
        {
            var s = new PhysicsTestTrackSettings { LoopTurnDeg = -90f };
            var plan = PhysicsTestTrack.Build(s);
            Assert.Less(Loop(plan).Curvature, 0f);
            Assert.AreEqual(90f * MathUtil.Deg2Rad, -Loop(plan).Curvature * PhysicsTestTrack.MeanCurvatureFraction(s) * Loop(plan).LengthM, 1e-4f);
        }

        [Test]
        public void SectionDistances_AreConsistent()
        {
            var s = new PhysicsTestTrackSettings { StraightLengthM = 3000f, TailStraightM = 600f, StartBehindM = 150f };
            float loopLen = PhysicsTestTrack.LoopLengthM(s);
            Assert.AreEqual(3000f + loopLen, PhysicsTestTrack.LoopEndM(s), 1e-3f);
            Assert.AreEqual(3600f + loopLen, PhysicsTestTrack.EndM(s), 1e-3f);
            Assert.AreEqual(3750f + loopLen, PhysicsTestTrack.TotalLengthM(s), 1e-3f);
            var plan = PhysicsTestTrack.Build(s);
            float sum = 0f;
            foreach (var p in plan) sum += p.LengthM;
            Assert.AreEqual(PhysicsTestTrack.TotalLengthM(s), sum, 1e-3f);
        }

        [Test]
        public void DegenerateSettings_AreSanitised()
        {
            var s = new PhysicsTestTrackSettings { StraightLengthM = -10f, TailStraightM = 0f, LoopTurnDeg = 0f, Lanes = 9, StartBehindM = -5f, LoopRadiusM = -1f, CurveEaseFraction = 0.9f };
            var plan = PhysicsTestTrack.Build(s);
            Assert.AreEqual(3, plan.Count);
            Assert.AreEqual(20f, plan[0].LengthM, 1e-3f);
            Assert.AreEqual(20f, plan[1].LengthM, 1e-3f);
            Assert.AreEqual(20f, plan[2].LengthM, 1e-3f);
            Assert.AreEqual(4, plan[0].LanesStart);
            Assert.Greater(PhysicsTestTrack.EffectiveRadiusM(s), 0f);
            Assert.IsFalse(float.IsNaN(plan[1].Curvature) || float.IsInfinity(plan[1].Curvature));
            Assert.AreEqual(0.5f, PhysicsTestTrack.MeanCurvatureFraction(s), 1e-6f);
            Assert.IsNotNull(PhysicsTestTrack.Build(null));
        }

        [Test]
        public void Build_ReusesTheProvidedList()
        {
            var list = new List<RoadSegmentPlan>(8) { RoadSegmentPlan.Straight(5f, 1) };
            var settings = new PhysicsTestTrackSettings();
            var result = PhysicsTestTrack.Build(settings, list);
            Assert.AreSame(list, result);
            Assert.AreEqual(PhysicsTestTrack.StraightPieceCount(settings) + 2, list.Count);
        }

        [Test]
        public void InjectedPlan_SurvivesTheGeneratorSanitiser()
        {
            var s = new PhysicsTestTrackSettings();
            var gen = new RoadLayoutGenerator(1);
            gen.SetPlan(PhysicsTestTrack.Build(s));
            int loop = PhysicsTestTrack.StraightPieceCount(s);
            Assert.AreEqual(loop + 2, gen.Count);
            Assert.AreEqual(PhysicsTestTrack.LoopLengthM(s), gen.Plans[loop].LengthM, 1e-3f);
            Assert.AreEqual(PhysicsTestTrack.LoopCurvature(s), gen.Plans[loop].Curvature, 1e-9f);
            Assert.AreEqual(0f, gen.StartOf(0), 1e-6f);
            Assert.AreEqual(3150f, gen.StartOf(loop), 1e-3f);
            var next = gen.GetNext(loop + 2, 0f);
            Assert.Greater(next.LengthM, 0f, "generation continues procedurally after the injected plan");
        }
    }
}

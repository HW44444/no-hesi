using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Scenes;
using NUnit.Framework;

namespace NoHesi.Tests.Scenes
{
    public class PhysicsTestTrackTests
    {
        [Test]
        public void Build_ProducesStraightLoopStraightWithTheRequestedLanes()
        {
            var s = new PhysicsTestTrackSettings { Lanes = 2 };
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
            var s = new PhysicsTestTrackSettings { StraightLengthM = 3000f, StartBehindM = 150f };
            var plan = PhysicsTestTrack.Build(s);
            Assert.AreEqual(3150f, plan[0].LengthM, 1e-3f);
            Assert.AreEqual(3000f, PhysicsTestTrack.LoopStartM(s), 1e-3f);
        }

        [Test]
        public void LoopCurvature_IsOneOverRadius_AndUnderTheLeanCap()
        {
            var s = new PhysicsTestTrackSettings { LoopRadiusM = 320f };
            float k = PhysicsTestTrack.LoopCurvature(s);
            Assert.AreEqual(1f / 320f, k, 1e-7f);
            Assert.LessOrEqual(k, PhysicsTestTrack.CurvatureCap(s));
            Assert.AreEqual(RoadLayoutGenerator.MaxSafeCurvature(60f, 50f), PhysicsTestTrack.CurvatureCap(s), 1e-9f);
        }

        [Test]
        public void LoopRadius_IsClampedToTheCurvatureCap()
        {
            var s = new PhysicsTestTrackSettings { LoopRadiusM = 50f };
            float cap = PhysicsTestTrack.CurvatureCap(s);
            Assert.AreEqual(1f / cap, PhysicsTestTrack.EffectiveRadiusM(s), 1e-3f);
            Assert.AreEqual(cap, PhysicsTestTrack.LoopCurvature(s), 1e-9f);
            var plan = PhysicsTestTrack.Build(s);
            Assert.AreEqual(cap, plan[1].Curvature, 1e-9f);
        }

        [Test]
        public void LoopLength_GivesTheRequestedTurnThroughTheMeanCurvature()
        {
            var s = new PhysicsTestTrackSettings { LoopRadiusM = 320f, LoopTurnDeg = 270f, CurveEaseFraction = 0.25f };
            float length = PhysicsTestTrack.LoopLengthM(s);
            float meanK = PhysicsTestTrack.LoopCurvature(s) * PhysicsTestTrack.MeanCurvatureFraction(s);
            Assert.AreEqual(0.75f, PhysicsTestTrack.MeanCurvatureFraction(s), 1e-6f);
            Assert.AreEqual(270f * MathUtil.Deg2Rad, meanK * length, 1e-4f, "turn = mean curvature x length");
            Assert.AreEqual(270f * MathUtil.Deg2Rad * 320f / 0.75f, length, 1e-2f);
        }

        [Test]
        public void NegativeTurn_ProducesALeftCurve()
        {
            var s = new PhysicsTestTrackSettings { LoopTurnDeg = -90f };
            var plan = PhysicsTestTrack.Build(s);
            Assert.Less(plan[1].Curvature, 0f);
            Assert.AreEqual(90f * MathUtil.Deg2Rad, -plan[1].Curvature * PhysicsTestTrack.MeanCurvatureFraction(s) * plan[1].LengthM, 1e-4f);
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
            var result = PhysicsTestTrack.Build(new PhysicsTestTrackSettings(), list);
            Assert.AreSame(list, result);
            Assert.AreEqual(3, list.Count);
        }

        [Test]
        public void InjectedPlan_SurvivesTheGeneratorSanitiser()
        {
            var s = new PhysicsTestTrackSettings();
            var gen = new RoadLayoutGenerator(1);
            gen.SetPlan(PhysicsTestTrack.Build(s));
            Assert.AreEqual(3, gen.Count);
            Assert.AreEqual(PhysicsTestTrack.LoopLengthM(s), gen.Plans[1].LengthM, 1e-3f);
            Assert.AreEqual(PhysicsTestTrack.LoopCurvature(s), gen.Plans[1].Curvature, 1e-9f);
            Assert.AreEqual(0f, gen.StartOf(0), 1e-6f);
            Assert.AreEqual(3150f, gen.StartOf(1), 1e-3f);
            var fourth = gen.GetNext(3, 0f);
            Assert.Greater(fourth.LengthM, 0f, "generation continues procedurally after the injected plan");
        }
    }
}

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

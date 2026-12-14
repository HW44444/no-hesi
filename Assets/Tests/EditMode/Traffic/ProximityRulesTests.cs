using NoHesi.Core;
using NoHesi.Core.Traffic;
using NUnit.Framework;

namespace NoHesi.Tests.Traffic
{
    public class ProximityRulesTests
    {
        readonly ProximitySettings s = new ProximitySettings();

        [TestCase(0.89f, 8.1f, false, true)]
        [TestCase(0.9f, 20f, false, false)]
        [TestCase(0.3f, 8f, false, false)]
        [TestCase(0.3f, 30f, true, false)]
        [TestCase(0.1f, 50f, false, true)]
        public void NearMissPredicate(float gap, float closing, bool contact, bool expected)
        {
            Assert.AreEqual(expected, ProximityRules.IsNearMiss(gap, closing, contact, s));
        }

        [TestCase(0.8f, 10f, 1)]
        [TestCase(0.4f, 10f, 2)]
        [TestCase(0.2f, 10f, 3)]
        [TestCase(0.2f, 25f, 4)]
        [TestCase(0.8f, 25f, 2)]
        [TestCase(1.0f, 25f, 0)]
        public void NearMissTiers(float gap, float closing, int tier)
        {
            Assert.AreEqual(tier, ProximityRules.NearMissTier(gap, closing, s));
        }

        [Test]
        public void NearMissRewardFollowsDesignFormula()
        {
            // 25 · (1 + (rel − 40)/100) · proximity
            Assert.AreEqual(25, ProximityRules.NearMissReward(0.6f, Units.KmhToMs(40f), s));
            Assert.AreEqual(25, ProximityRules.NearMissReward(0.85f, Units.KmhToMs(30f), s), "no negative speed term, proximity 1 beyond the outer gap");
            Assert.AreEqual(100, ProximityRules.NearMissReward(0.15f, Units.KmhToMs(140f), s), "2 × 2 × 25");
            Assert.AreEqual(2f, ProximityRules.NearMissProximityFactor(0.1f, s), 1e-5f);
            Assert.AreEqual(1.5f, ProximityRules.NearMissProximityFactor(0.375f, s), 1e-4f);
            long prev = long.MaxValue;
            for (float g = 0.1f; g <= 0.9f; g += 0.05f) { long r = ProximityRules.NearMissReward(g, 20f, s); Assert.LessOrEqual(r, prev); prev = r; }
        }

        [Test]
        public void NearMissTrackerCreditsOncePerPassWithoutContact()
        {
            var t = new NearMissTracker(s, 8);
            float now = 0f;
            // Bike comes alongside vehicle 5 for 0.3 s with gap shrinking to 0.4 m at 15 m/s closing.
            for (int i = 0; i < 30; i++, now += 0.01f)
                Assert.IsFalse(t.Update(5, true, 0.9f - i * 0.0167f, 15f, false, now, out _));
            Assert.AreEqual(1, t.ActiveEncounters);
            Assert.IsTrue(t.Update(5, false, 2f, 15f, false, now, out var info), "credited when the encounter ends");
            Assert.AreEqual(0.9f - 29 * 0.0167f, info.GapM, 1e-4f);
            Assert.AreEqual(15f, info.ClosingSpeedMs, 1e-4f);
            Assert.AreEqual(ProximityRules.NearMissReward(info.GapM, 15f, s), info.Reward);
            Assert.AreEqual(0, t.ActiveEncounters);
            Assert.IsFalse(t.Update(5, false, 2f, 15f, false, now + 0.01f, out _), "nothing to close twice");
            // Same vehicle again within the cooldown: no second payout.
            now += 1f;
            t.Update(5, true, 0.3f, 20f, false, now, out _);
            Assert.IsFalse(t.Update(5, false, 2f, 20f, false, now + 0.1f, out _));
            // After the cooldown it pays again.
            now += 4f;
            t.Update(5, true, 0.3f, 20f, false, now, out _);
            Assert.IsTrue(t.Update(5, false, 2f, 20f, false, now + 0.1f, out _));
        }

        [Test]
        public void NearMissTrackerRejectsContactSlowAndWideEncounters()
        {
            var t = new NearMissTracker(s, 8);
            t.Update(1, true, 0.3f, 20f, false, 0f, out _);
            t.MarkContact(1);
            Assert.IsFalse(t.Update(1, false, 2f, 20f, false, 0.2f, out _), "collision during the encounter");
            t.Update(2, true, 0.3f, 5f, false, 0f, out _);
            Assert.IsFalse(t.Update(2, false, 2f, 5f, false, 0.2f, out _), "too slow");
            t.Update(3, true, 1.2f, 30f, false, 0f, out _);
            Assert.IsFalse(t.Update(3, false, 2f, 30f, false, 0.2f, out _), "too wide");
            t.Update(4, true, 0.3f, 30f, true, 0f, out _);
            Assert.IsFalse(t.Update(4, false, 2f, 30f, false, 0.2f, out _), "contact flag through Update");
        }

        [Test]
        public void StaleEncountersAreDroppedAndSlotsRecycled()
        {
            var t = new NearMissTracker(s, 4);
            for (int i = 0; i < 4; i++) t.Update(i, true, 0.3f, 20f, false, 0f, out _);
            Assert.AreEqual(4, t.ActiveEncounters);
            Assert.IsFalse(t.Update(9, true, 0.3f, 20f, false, 0.5f, out _), "no slot yet");
            t.Tick(2f);
            Assert.AreEqual(0, t.ActiveEncounters, "all stale");
            t.Update(9, true, 0.3f, 20f, false, 2f, out _);
            Assert.AreEqual(1, t.ActiveEncounters);
            Assert.IsTrue(t.Update(9, false, 2f, 20f, false, 2.2f, out _));
        }

        [Test]
        public void LaneSplitPredicateAndReward()
        {
            Assert.IsTrue(ProximityRules.IsLaneSplit(1.39f, 1.0f, 4f, 40f, 25f, s));
            Assert.IsFalse(ProximityRules.IsLaneSplit(1.4f, 1.0f, 4f, 40f, 25f, s), "left gap at the limit");
            Assert.IsFalse(ProximityRules.IsLaneSplit(1.0f, 1.0f, 3.9f, 40f, 25f, s), "not enough travel");
            Assert.IsFalse(ProximityRules.IsLaneSplit(1.0f, 1.0f, 10f, 30f, 25f, s), "bike not fast enough relative to the slower vehicle");
            Assert.AreEqual(25, ProximityRules.LaneSplitReward(0.8f, s), "zero clearance pays the maximum");
            Assert.AreEqual(10, ProximityRules.LaneSplitReward(2.2f, s), "1.4 m clearance pays the base");
            Assert.AreEqual(10, ProximityRules.LaneSplitReward(5f, s), "clamped");
            Assert.AreEqual(18, ProximityRules.LaneSplitReward(1.5f, s), "clearance 0.7 → 10 + 7.5 rounded");
        }

        [Test]
        public void LaneSplitTrackerAccumulatesTravelAndCreditsOnce()
        {
            var t = new LaneSplitTracker(s, 4);
            float now = 0f;
            // 3 m of tight riding then a widening gap: not enough.
            for (int i = 0; i < 10; i++, now += 0.01f) Assert.IsFalse(t.Update(true, 1, 2, 0.6f, 0.7f, 40f, 25f, 0.3f, now, out _));
            Assert.IsFalse(t.Update(false, 1, 2, 2f, 0.7f, 40f, 25f, 0.3f, now, out _));
            Assert.IsFalse(t.Active);
            // 6 m of tight riding: credited when it ends, with the smallest vehicle-to-vehicle gap.
            for (int i = 0; i < 20; i++, now += 0.01f) t.Update(true, 1, 2, 0.5f - i * 0.01f, 0.5f, 40f, 25f, 0.3f, now, out _);
            Assert.IsTrue(t.Active);
            Assert.AreEqual(6f, t.TravelledM, 1e-3f);
            Assert.IsTrue(t.Update(false, 1, 2, 2f, 0.5f, 40f, 25f, 0.3f, now, out var info));
            float expectedGap = (0.5f - 19 * 0.01f) + 0.5f + s.BikeWidthM;
            Assert.AreEqual(expectedGap, info.GapM, 1e-3f);
            Assert.AreEqual(6f, info.LengthM, 1e-3f);
            Assert.AreEqual(40f, info.PlayerSpeedMs, 1e-3f);
            Assert.AreEqual(ProximityRules.LaneSplitReward(expectedGap, s), info.Reward);
            // Same pair right away: cooldown.
            for (int i = 0; i < 20; i++, now += 0.01f) t.Update(true, 1, 2, 0.5f, 0.5f, 40f, 25f, 0.3f, now, out _);
            Assert.IsFalse(t.Update(false, 1, 2, 2f, 0.5f, 40f, 25f, 0.3f, now, out _));
            // Different pair (reversed order counts as the same pair).
            for (int i = 0; i < 20; i++, now += 0.01f) t.Update(true, 2, 1, 0.5f, 0.5f, 40f, 25f, 0.3f, now, out _);
            Assert.IsFalse(t.Update(false, 2, 1, 2f, 0.5f, 40f, 25f, 0.3f, now, out _));
            for (int i = 0; i < 20; i++, now += 0.01f) t.Update(true, 3, 4, 0.5f, 0.5f, 40f, 25f, 0.3f, now, out _);
            Assert.IsTrue(t.Update(false, 3, 4, 2f, 0.5f, 40f, 25f, 0.3f, now, out _));
        }

        [Test]
        public void LaneSplitPairChangeClosesTheFirstSplit()
        {
            var t = new LaneSplitTracker(s, 4);
            float now = 0f;
            for (int i = 0; i < 20; i++, now += 0.01f) t.Update(true, 1, 2, 0.5f, 0.5f, 40f, 20f, 0.3f, now, out _);
            // Vehicle on the right changes: the (1,2) split is credited immediately and a new (1,3) split starts.
            Assert.IsTrue(t.Update(true, 1, 3, 0.5f, 0.5f, 40f, 20f, 0.3f, now, out var info));
            Assert.AreEqual(6f, info.LengthM, 1e-3f);
            Assert.IsTrue(t.Active);
            Assert.AreEqual(0.3f, t.TravelledM, 1e-4f);
        }
    }
}

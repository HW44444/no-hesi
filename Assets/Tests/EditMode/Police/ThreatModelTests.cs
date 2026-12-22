using NoHesi.Core;
using NoHesi.Core.Police;
using NUnit.Framework;

namespace NoHesi.Tests.Police
{
    public class ThreatModelTests
    {
        const float Dt = 0.01f;
        static readonly float VMin = Units.KmhToMs(120f);

        /// <summary>The shipped meter: the pure rise / fall of design §10.3.</summary>
        static ThreatModel Exact() => new ThreatModel();
        /// <summary>With both optional extensions on.</summary>
        static ThreatModel Extended(float proximityWeight = 0.8f, float timePressureMax = 0f) => new ThreatModel(new ThreatSettings { ProximityWeight = proximityWeight, TimePressureMax = timePressureMax });

        [Test]
        public void Scenario13_ReachesOneInEightSeconds_At40KmhBelow()
        {
            var m = Exact();
            float speed = VMin - Units.KmhToMs(40f);
            float t = 0f;
            while (m.Threat < 1f && t < 20f) { m.Step(Dt, speed, VMin, true, t); t += Dt; }
            Assert.AreEqual(8f, t, 0.1f);
            Assert.AreEqual(PursuitTier.MultipleCars, m.Tier);
        }

        [Test]
        public void Scenario13_WithTimePressure_StillWithinTolerance()
        {
            var m = Extended(0.8f, 0.08f);
            float speed = VMin - Units.KmhToMs(40f);
            float t = 0f;
            while (m.Threat < 1f && t < 20f) { m.Step(Dt, speed, VMin, true, t); t += Dt; }
            Assert.AreEqual(8f, t, 0.1f);
        }

        [Test]
        public void Scenario13_DecaysToZeroInFourSeconds()
        {
            var m = Exact();
            float t = 0f;
            while (m.Threat < 1f) { m.Step(Dt, 0f, VMin, true, t); t += Dt; }
            float start = t;
            while (m.Threat > 0f && t < start + 10f) { m.Step(Dt, VMin + 1f, VMin, true, t); t += Dt; }
            Assert.AreEqual(4f, t - start, 0.05f);
            Assert.AreEqual(0f, m.Threat, 1e-6f);
            Assert.AreEqual(PursuitTier.None, m.Tier);
        }

        [Test]
        public void SixtyKmhBelow_ReachesOneIn5_3Seconds_AndTheClampHolds()
        {
            var m = Exact();
            float t = 0f;
            float speed = VMin - Units.KmhToMs(60f);
            while (m.Threat < 1f) { m.Step(Dt, speed, VMin, true, t); t += Dt; }
            Assert.AreEqual(8f / 1.5f, t, 0.1f, "design: 5.3 s at 60 below");
            // 200 km/h below is clamped to the same 1.5 units.
            var m2 = Exact();
            t = 0f;
            while (m2.Threat < 1f) { m2.Step(Dt, 0f, Units.KmhToMs(200f), true, t); t += Dt; }
            Assert.AreEqual(8f / 1.5f, t, 0.1f);
        }

        [Test]
        public void DeficitRate_IsProportionalThenClamped_AndNegativeWhenFast()
        {
            var m = Exact();
            Assert.AreEqual(-0.25f, m.DeficitRate(VMin, VMin, true), 1e-6f);
            Assert.AreEqual(-0.25f, m.DeficitRate(VMin + 10f, VMin, true), 1e-6f);
            Assert.AreEqual(0.125f * 0.5f, m.DeficitRate(VMin - Units.KmhToMs(20f), VMin, true), 1e-5f);
            Assert.AreEqual(0.125f * 1.5f, m.DeficitRate(0f, VMin, true), 1e-5f);
            Assert.AreEqual(-0.25f, m.DeficitRate(0f, VMin, false), 1e-6f, "not enforced = decaying");
        }

        [Test]
        public void NotEnforced_NeverRises()
        {
            var m = new ThreatModel();
            for (int i = 0; i < 2000; i++) m.Step(Dt, 0f, VMin, false, 0f);
            Assert.AreEqual(0f, m.DeficitThreat, 1e-6f);
            Assert.IsFalse(m.BelowMinimum);
        }

        [Test]
        public void Crash_PinsTheMeterAtOne_UntilReset()
        {
            var m = new ThreatModel();
            m.NotifyCrashed();
            Assert.AreEqual(1f, m.Threat);
            Assert.AreEqual(PursuitTier.MultipleCars, m.Tier);
            for (int i = 0; i < 1000; i++) m.Step(Dt, 100f, VMin, true, i * Dt);
            Assert.AreEqual(1f, m.Threat);
            Assert.IsTrue(m.HasCrashed);
            m.Reset();
            Assert.AreEqual(0f, m.Threat);
            Assert.IsFalse(m.HasCrashed);
            Assert.AreEqual(PursuitTier.None, m.Tier);
        }

        [Test]
        public void ACatch_HoldsTheMeterAtOne_ThroughTheOverlay()
        {
            var m = new ThreatModel();
            m.NotifyCaught();
            Assert.IsTrue(m.IsPinned);
            Assert.IsFalse(m.HasCrashed, "caught is not crashed");
            for (int i = 0; i < 200; i++) Assert.AreEqual(1f, m.Step(Dt, VMin + 30f, VMin, true, i * Dt), "twisting the throttle changes nothing any more");
            Assert.AreEqual(PursuitTier.MultipleCars, m.Tier);
            m.Reset();
            Assert.IsFalse(m.IsPinned);
            Assert.AreEqual(0f, m.Threat);
        }

        [TestCase(0f, 1f)]
        [TestCase(10f, 1f)]
        [TestCase(80f, 0.5f)]
        [TestCase(150f, 0f)]
        [TestCase(500f, 0f)]
        [TestCase(-1f, 0f)]
        [TestCase(float.PositiveInfinity, 0f)]
        public void ProximityFor_Table(float gap, float expected)
        {
            var m = new ThreatModel();
            Assert.AreEqual(expected, m.ProximityFor(gap), 1e-4f);
        }

        [Test]
        public void Pursuers_HoldTheMeterUp_WhileTheDeficitMeterIsHigh()
        {
            var m = Extended();
            float t = 0f;
            while (m.DeficitThreat < m.Settings.ProximityGateThreat) { m.Step(Dt, 0f, VMin, true, t); t += Dt; }
            m.SetPursuit(20f, 1);
            m.Step(Dt, 0f, VMin, true, t);
            float expected = m.Settings.ProximityWeight * m.ProximityFor(20f);
            Assert.AreEqual(expected, m.Threat, 1e-3f, "a close pursuer dominates a moderate deficit meter");
            m.SetPursuit(20f, 0);
            m.Step(Dt, 0f, VMin, true, t);
            Assert.AreEqual(m.DeficitThreat, m.Threat, 1e-4f, "no pursuers = no proximity term");
            m.SetPursuit(400f, 2);
            m.Step(Dt, 0f, VMin, true, t);
            Assert.AreEqual(m.DeficitThreat, m.Threat, 1e-4f, "far pursuers contribute nothing");
        }

        [Test]
        public void Pursuers_LetARiderGo_OnceTheyAreBackAboveTheMinimum()
        {
            // A car glued to the bumper (proximity 1) must not keep the meter up forever while the rider is fast.
            var m = Extended();
            float t = 0f;
            while (m.Threat < 1f) { m.Step(Dt, 0f, VMin, true, t); t += Dt; }
            m.SetPursuit(5f, 1);
            float start = t;
            while (m.Threat >= 0.2f && t < start + 30f) { m.Step(Dt, VMin + 10f, VMin, true, t); t += Dt; }
            Assert.Less(m.Threat, 0.2f, "the meter falls below the despawn threshold");
            Assert.Less(t - start, 6f, "within a few seconds of riding fast");
            while (m.Threat > 0f && t < start + 30f) { m.Step(Dt, VMin + 10f, VMin, true, t); t += Dt; }
            Assert.AreEqual(0f, m.Threat, 1e-6f, "and all the way to zero");
        }

        [Test]
        public void ProximityGate_IsLinearUpToTheGateThreat()
        {
            var m = new ThreatModel();
            Assert.AreEqual(0f, m.ProximityGate(0f), 1e-6f);
            Assert.AreEqual(0.5f, m.ProximityGate(m.Settings.ProximityGateThreat * 0.5f), 1e-6f);
            Assert.AreEqual(1f, m.ProximityGate(m.Settings.ProximityGateThreat), 1e-6f);
            Assert.AreEqual(1f, m.ProximityGate(1f), 1e-6f);
            var open = new ThreatModel(new ThreatSettings { ProximityGateThreat = 0f });
            Assert.AreEqual(1f, open.ProximityGate(0f), "a zero gate admits proximity always");
        }

        [Test]
        public void Proximity_NeverAddsToTheDeficit_ItIsAMax()
        {
            var m = Extended();
            float t = 0f;
            while (m.DeficitThreat < 0.9f) { m.Step(Dt, 0f, VMin, true, t); t += Dt; }
            m.SetPursuit(100f, 1);
            m.Step(Dt, 0f, VMin, true, t);
            Assert.AreEqual(m.DeficitThreat, m.Threat, 1e-4f, "max(), not a sum");
        }

        [Test]
        public void TimePressure_IsBoundedAndMonotonic()
        {
            Assert.AreEqual(0f, new ThreatModel().TimePressure(1e6f), "off as shipped: a rider above the minimum sits at exactly 0");
            var m = Extended(0.8f, 0.08f);
            float prev = -1f;
            for (float t = 0f; t < 7200f; t += 10f)
            {
                float p = m.TimePressure(t);
                Assert.GreaterOrEqual(p, prev); Assert.LessOrEqual(p, m.Settings.TimePressureMax + 1e-6f);
                prev = p;
            }
            Assert.AreEqual(0f, m.TimePressure(0f), 1e-6f);
            Assert.AreEqual(m.Settings.TimePressureMax, m.TimePressure(1e6f), 1e-4f);
            Assert.Less(m.TimePressure(600f), m.Settings.Tier1Threshold, "time alone never reaches tier 1");
        }

        [Test]
        public void Tiers_RiseAtThresholds_AndDropWithHysteresis()
        {
            var m = new ThreatModel();
            var s = m.Settings;
            Assert.AreEqual(0, m.TierFor(0f, 0));
            Assert.AreEqual(0, m.TierFor(s.Tier1Threshold - 0.001f, 0));
            Assert.AreEqual(1, m.TierFor(s.Tier1Threshold, 0));
            Assert.AreEqual(2, m.TierFor(s.Tier2Threshold, 0));
            Assert.AreEqual(3, m.TierFor(s.Tier3Threshold, 0));
            Assert.AreEqual(3, m.TierFor(1f, 0));
            // Dropping from 3: stays 3 until below threshold − hysteresis.
            Assert.AreEqual(3, m.TierFor(s.Tier3Threshold - s.TierHysteresis * 0.5f, 3));
            Assert.AreEqual(2, m.TierFor(s.Tier3Threshold - s.TierHysteresis - 0.001f, 3));
            Assert.AreEqual(2, m.TierFor(s.Tier2Threshold - s.TierHysteresis * 0.5f, 3));
            Assert.AreEqual(0, m.TierFor(0f, 3), "a collapse drops every tier");
            Assert.AreEqual(1, m.TierFor(s.Tier1Threshold - s.TierHysteresis * 0.5f, 2));
        }

        [Test]
        public void Tier_StateFollowsTheMeter_WithoutFlapping()
        {
            var m = Exact();
            float t = 0f;
            int changes = 0, last = 0;
            // Hover around the tier-2 threshold: just below the minimum, then just above, repeated.
            while (m.Threat < m.Settings.Tier2Threshold) { m.Step(Dt, 0f, VMin, true, t); t += Dt; }
            Assert.AreEqual(2, m.TierIndex);
            last = 2;
            for (int i = 0; i < 2000; i++)
            {
                float speed = (i / 25) % 2 == 0 ? VMin - 2f : VMin + 2f;   // flip every 0.25 s
                m.Step(Dt, speed, VMin, true, t); t += Dt;
                if (m.TierIndex != last) { changes++; last = m.TierIndex; }
            }
            Assert.LessOrEqual(changes, 2, "hysteresis keeps the tier from flapping");
        }

        [Test]
        public void DesiredPursuers_PerTier()
        {
            var m = new ThreatModel();
            Assert.AreEqual(0, m.DesiredPursuers(PursuitTier.None));
            Assert.AreEqual(0, m.DesiredPursuers(PursuitTier.SirensDistant));
            Assert.AreEqual(m.Settings.PursuersAtTier2, m.DesiredPursuers(PursuitTier.PatrolBehind));
            Assert.AreEqual(m.Settings.PursuersAtTier3, m.DesiredPursuers(PursuitTier.MultipleCars));
            Assert.AreEqual(0, m.DesiredPursuers());
        }

        [Test]
        public void Threat_StaysInRange_OverRandomInputs()
        {
            var m = Extended(0.8f, 0.08f);
            var rng = new System.Random(7);
            for (int i = 0; i < 100000; i++)
            {
                float speed = (float)rng.NextDouble() * 80f;
                float vmin = 10f + (float)rng.NextDouble() * 50f;
                if (rng.Next(50) == 0) m.SetPursuit((float)rng.NextDouble() * 200f, rng.Next(0, 4));
                float t = m.Step((float)rng.NextDouble() * 0.05f, speed, vmin, rng.Next(10) != 0, i * 0.01f);
                Assert.GreaterOrEqual(t, 0f); Assert.LessOrEqual(t, 1f);
                Assert.GreaterOrEqual(m.TierIndex, 0); Assert.LessOrEqual(m.TierIndex, 3);
            }
        }
    }
}

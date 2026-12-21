using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Camera
{
    /// <summary>Individual visor droplets (design §5.6): accumulate with the rain, blown off in proportion to speed, peak coverage about 20 %.</summary>
    public class VisorDropletModelTests
    {
        const float Dt = 1f / 60f;
        const float Aspect = 16f / 9f;

        static VisorDropletModel Run(float seconds, float amount, float speed, float aperture = 1f, int seed = 3, VisorDropletModel m = null)
        {
            m = m ?? new VisorDropletModel(VisorDropletSettings.Default, seed);
            for (float t = 0f; t < seconds; t += Dt) m.Step(Dt, amount, speed, aperture, Aspect);
            return m;
        }

        [Test]
        public void NoRain_NoDroplets()
        {
            var m = Run(10f, 0f, 30f);
            Assert.AreEqual(0, m.Count);
            Assert.AreEqual(0f, m.Coverage, 0f);
        }

        [Test]
        public void FullRain_AtLowSpeed_CoversAboutTwentyPercent_AndNeverMore()
        {
            var m = new VisorDropletModel(VisorDropletSettings.Default, 3);
            float biggest = MathUtil.Pi * 0.034f * 0.034f / Aspect;
            float peak = 0f;
            for (float t = 0f; t < 30f; t += Dt)
            {
                m.Step(Dt, 1f, 8f, 1f, Aspect);
                peak = MathUtil.Max(peak, m.Coverage);
                Assert.LessOrEqual(m.Coverage, 0.20f + biggest + 1e-5f, "never more than one droplet past the target");
                Assert.LessOrEqual(m.Count, m.Capacity);
            }
            Assert.Greater(m.Coverage, 0.17f, "the visor reaches the design's peak coverage");
            Assert.Greater(peak, 0.19f);
            Assert.Greater(m.Count, 100, "made of many individual droplets");
        }

        [Test]
        public void Coverage_ScalesWithTheRain()
        {
            float light = Run(30f, 0.3f, 8f).Coverage, heavy = Run(30f, 1f, 8f).Coverage;
            Assert.AreEqual(0.06f, light, 0.012f, "30 % rain → about 30 % of the peak");
            Assert.Greater(heavy, light * 2.5f);
        }

        [Test]
        public void Speed_BlowsDropletsOff()
        {
            float slow = Run(30f, 1f, 8f).Coverage, fast = Run(30f, 1f, 80f).Coverage;
            Assert.Less(fast, slow * 0.6f, "at 290 km/h the same rain leaves far fewer droplets on the visor");
            Assert.Greater(fast, 0.01f, "but it is still raining");

            // After the rain stops the visor clears faster the faster you go.
            float TimeToClear(float speed)
            {
                var m = Run(30f, 1f, 8f);
                float t = 0f;
                while (m.Coverage > 0.02f && t < 120f) { m.Step(Dt, 0f, speed, 1f, Aspect); t += Dt; }
                return t;
            }
            float clearSlow = TimeToClear(5f), clearFast = TimeToClear(60f);
            Assert.Less(clearFast, clearSlow * 0.4f);
            Assert.Less(clearFast, 3f);
            Assert.Less(clearSlow, 60f, "droplets also dry on a parked bike");
        }

        [Test]
        public void Aperture_WiderHelmetCollectsMoreRain_RaceLidLess()
        {
            float standard = Run(30f, 1f, 8f, 1f).Coverage, open = Run(30f, 1f, 8f, 1.35f).Coverage, race = Run(30f, 1f, 8f, 0.8f).Coverage;
            Assert.Greater(open, standard * 1.2f);
            Assert.Less(race, standard * 0.9f);
            var m = new VisorDropletModel();
            Assert.AreEqual(0.27f, m.TargetCoverage(1f, 1.35f), 1e-4f);
            Assert.AreEqual(0.16f, m.TargetCoverage(1f, 0.8f), 1e-4f);
            Assert.AreEqual(0f, m.TargetCoverage(0f, 1f), 0f);
            Assert.AreEqual(1f, m.TargetCoverage(1f, 50f), 0f, "clamped");
        }

        [Test]
        public void Droplets_StayInsideTheView_AndFadeInAndOut()
        {
            var m = new VisorDropletModel(VisorDropletSettings.Default, 9);
            for (float t = 0f; t < 20f; t += Dt)
            {
                m.Step(Dt, 1f, 45f, 1f, Aspect);
                for (int i = 0; i < m.Count; i++)
                {
                    float r = m.Radius(i);
                    Assert.GreaterOrEqual(m.X(i), -r); Assert.LessOrEqual(m.X(i), 1f + r);
                    Assert.GreaterOrEqual(m.Y(i), -r); Assert.LessOrEqual(m.Y(i), 1f + r);
                    Assert.GreaterOrEqual(r, 0.010f - 1e-6f); Assert.LessOrEqual(r, 0.034f + 1e-6f);
                    Assert.Greater(m.Life(i), 0f); Assert.LessOrEqual(m.Life(i), 1f);
                    float o = m.Opacity(i);
                    Assert.GreaterOrEqual(o, 0f); Assert.LessOrEqual(o, 1f);
                    float d = m.DirX(i) * m.DirX(i) + m.DirY(i) * m.DirY(i);
                    Assert.AreEqual(1f, d, 1e-3f, "unit direction");
                }
            }
            Assert.Greater(m.Count, 0);
        }

        [Test]
        public void AtRest_LargeDropletsRunDown_AtSpeed_TheyArePushedOutward()
        {
            var cfg = VisorDropletSettings.Default;
            cfg.MinRadius = cfg.MaxRadius;              // every droplet is large
            var rest = new VisorDropletModel(cfg, 5);
            rest.Step(Dt, 1f, 0f, 1f, Aspect);
            Assert.Greater(rest.Count, 0);
            float y0 = rest.Y(0), x0 = rest.X(0);
            for (int i = 0; i < 30; i++) rest.Step(Dt, 0f, 0f, 1f, Aspect);
            Assert.Greater(rest.Y(0), y0 + 0.01f, "runs down the visor (y grows downward)");
            Assert.AreEqual(x0, rest.X(0), 1e-5f);
            Assert.AreEqual(1f, rest.DirY(0), 1e-4f);

            var fast = new VisorDropletModel(cfg, 5);
            fast.Step(Dt, 1f, 70f, 1f, Aspect);
            float cx = (fast.X(0) - 0.5f) * Aspect, cy = fast.Y(0) - 0.5f;
            float before = MathUtil.Sqrt(cx * cx + cy * cy);
            for (int i = 0; i < 6; i++) fast.Step(Dt, 0f, 70f, 1f, Aspect);
            cx = (fast.X(0) - 0.5f) * Aspect; cy = fast.Y(0) - 0.5f;
            Assert.Greater(MathUtil.Sqrt(cx * cx + cy * cy), before + 0.005f, "the wind pushes it away from the centre");
        }

        [Test]
        public void Deterministic_ForASeed_AndResetClears()
        {
            var a = Run(8f, 0.8f, 30f, 1f, seed: 21);
            var b = Run(8f, 0.8f, 30f, 1f, seed: 21);
            var c = Run(8f, 0.8f, 30f, 1f, seed: 22);
            Assert.AreEqual(a.Count, b.Count);
            Assert.AreEqual(a.Coverage, b.Coverage, 0f);
            for (int i = 0; i < a.Count; i++) { Assert.AreEqual(a.X(i), b.X(i), 0f); Assert.AreEqual(a.Y(i), b.Y(i), 0f); }
            bool differs = a.Count != c.Count;
            for (int i = 0; !differs && i < a.Count; i++) differs = a.X(i) != c.X(i);
            Assert.IsTrue(differs, "another seed gives another layout");
            a.Reset();
            Assert.AreEqual(0, a.Count);
            Assert.AreEqual(0f, a.Coverage, 0f);
            Run(8f, 0.8f, 30f, 1f, m: a);
            Assert.AreEqual(b.Count, a.Count, "after a reset the same sequence replays");
        }

        [Test]
        public void TinyPool_NeverOverflows_AndZeroDtIsANoOp()
        {
            var cfg = VisorDropletSettings.Default;
            cfg.Capacity = 5;
            var m = new VisorDropletModel(cfg, 1);
            for (int i = 0; i < 600; i++) { m.Step(Dt, 1f, 0f, 1f, Aspect); Assert.LessOrEqual(m.Count, 5); }
            Assert.AreEqual(5, m.Count);
            Assert.AreEqual(5, m.Capacity);
            int n = m.Count; float cov = m.Coverage;
            m.Step(0f, 1f, 0f, 1f, Aspect);
            m.Step(-1f, 1f, 0f, 1f, Aspect);
            Assert.AreEqual(n, m.Count); Assert.AreEqual(cov, m.Coverage, 0f);
            m.Settings = VisorDropletSettings.Default;
            Assert.AreEqual(5, m.Settings.Capacity, "the pool size is fixed at construction");
        }
    }
}

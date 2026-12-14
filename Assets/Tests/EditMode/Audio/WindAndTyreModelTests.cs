using NoHesi.Core;
using NoHesi.Core.Audio;
using NUnit.Framework;

namespace NoHesi.Tests.Audio
{
    public class WindModelTests
    {
        const float Dt = 1f / 60f;

        [Test]
        public void TargetGain_IsCubicInSpeed()
        {
            var w = new WindModel();
            float full = w.Config.FullGainSpeedMs;
            Assert.AreEqual(0f, w.TargetGain(0f, false), 1e-6f);
            Assert.AreEqual(0.125f, w.TargetGain(full * 0.5f, false), 1e-4f);
            Assert.AreEqual(1f, w.TargetGain(full, false), 1e-4f);
            Assert.AreEqual(1f, w.TargetGain(full * 3f, false), 1e-6f);
            Assert.AreEqual(w.TargetGain(20f, false), w.TargetGain(-20f, false), 1e-6f);
        }

        [Test]
        public void TargetGain_IsMonotonicAndBounded()
        {
            var w = new WindModel();
            float prev = -1f;
            for (float v = 0f; v <= 120f; v += 0.5f)
            {
                float g = w.TargetGain(v, true);
                Assert.GreaterOrEqual(g, prev); Assert.LessOrEqual(g, 1f); Assert.GreaterOrEqual(g, 0f);
                prev = g;
            }
        }

        [Test]
        public void FirstPerson_IsLouderButMoreMuffled()
        {
            var w = new WindModel();
            Assert.Greater(w.TargetGain(30f, true), w.TargetGain(30f, false));
            Assert.LessOrEqual(w.TargetCutoff(60f, true), w.Config.HelmetCutoffHz);
            Assert.Greater(w.TargetCutoff(60f, false), w.TargetCutoff(60f, true));
            Assert.Less(w.TargetGain(30f, true, 1f), w.TargetGain(30f, true, 0f));
        }

        [Test]
        public void Cutoff_OpensWithSpeed()
        {
            var w = new WindModel();
            Assert.AreEqual(w.Config.CutoffMinHz, w.TargetCutoff(0f, false), 1e-3f);
            Assert.AreEqual(w.Config.CutoffMaxHz, w.TargetCutoff(w.Config.FullGainSpeedMs, false), 1e-3f);
            float prev = 0f;
            for (float v = 0f; v < 100f; v += 1f) { float c = w.TargetCutoff(v, false); Assert.GreaterOrEqual(c, prev); prev = c; }
        }

        [Test]
        public void Flutter_OnlyAboveThresholdSpeed()
        {
            var w = new WindModel();
            for (int i = 0; i < 200; i++) w.Step(20f, false, 0f, Dt);
            Assert.AreEqual(0f, w.Pan, 1e-3f);
            float maxPan = 0f;
            for (int i = 0; i < 200; i++) { w.Step(80f, false, 0f, Dt); maxPan = MathUtil.Max(maxPan, MathUtil.Abs(w.Pan)); }
            Assert.Greater(maxPan, w.Config.FlutterDepth * 0.8f);
            Assert.LessOrEqual(maxPan, w.Config.FlutterDepth + 1e-4f);
        }

        [Test]
        public void Step_ConvergesAndStaysBounded()
        {
            var w = new WindModel();
            for (int i = 0; i < 600; i++) w.Step(50f, false, 0f, Dt);
            Assert.AreEqual(w.TargetGain(50f, false), w.Gain, 0.01f);
            Assert.AreEqual(w.TargetCutoff(50f, false), w.CutoffHz, 5f);
            var rng = new NoiseRng(11);
            for (int i = 0; i < 20000; i++)
            {
                w.Step(rng.Range(-10f, 120f), rng.Next01() < 0.5f, rng.Next01(), rng.Range(0f, 0.05f));
                Assert.GreaterOrEqual(w.Gain, 0f); Assert.LessOrEqual(w.Gain, 1f);
                Assert.GreaterOrEqual(w.Pitch, w.Config.PitchMin); Assert.LessOrEqual(w.Pitch, w.Config.PitchMax);
                Assert.LessOrEqual(MathUtil.Abs(w.Pan), 1f);
            }
        }
    }

    public class TyreSoundModelTests
    {
        const float Dt = 0.01f;

        static TyreSoundModel.Input In(float speed, float fSlip = 0f, float rSlip = 0f, float wet = 0f, float load = 1300f)
            => new TyreSoundModel.Input { SpeedMs = speed, FrontSlip = fSlip, RearSlip = rSlip, FrontLoadN = load, RearLoadN = load, Wetness = wet, FrontGrounded = true, RearGrounded = true };

        [Test]
        public void RollGain_RisesMonotonicallyWithSpeed_AndIsBounded()
        {
            var t = new TyreSoundModel();
            float prev = -1f;
            for (float v = 0f; v <= 100f; v += 1f)
            {
                float g = t.TargetRollGain(v, 0f);
                Assert.GreaterOrEqual(g, prev); Assert.LessOrEqual(g, 1f); Assert.GreaterOrEqual(g, 0f);
                prev = g;
            }
            Assert.AreEqual(0f, t.TargetRollGain(0f, 0f));
            Assert.AreEqual(1f, t.TargetRollGain(t.Config.RollFullSpeedMs, 0f), 1e-5f);
            Assert.Greater(t.TargetRollGain(20f, 1f), t.TargetRollGain(20f, 0f));
        }

        [TestCase(0f)]
        [TestCase(0.1f)]
        [TestCase(0.19f)]
        [TestCase(0.2f)]
        public void Squeal_IsSilentAtOrBelowThreshold(float slip)
        {
            var t = new TyreSoundModel();
            Assert.AreEqual(0f, t.TargetSquealGain(slip, 1300f, 30f, true));
            for (int i = 0; i < 300; i++) t.Step(In(30f, slip, slip), Dt);
            Assert.AreEqual(0f, t.SquealGain, 1e-6f);
            Assert.AreEqual(0f, t.HissGain, 1e-6f);
        }

        [Test]
        public void Squeal_GrowsWithSlipAndLoad()
        {
            var t = new TyreSoundModel();
            float a = t.TargetSquealGain(0.3f, 1300f, 30f, true);
            float b = t.TargetSquealGain(0.5f, 1300f, 30f, true);
            float c = t.TargetSquealGain(0.5f, 1950f, 30f, true);
            float d = t.TargetSquealGain(0.5f, 650f, 30f, true);
            Assert.Greater(a, 0f); Assert.Greater(b, a); Assert.Greater(c, b); Assert.Less(d, b);
            Assert.AreEqual(1f, t.TargetSquealGain(2f, 5000f, 30f, true));
            Assert.AreEqual(0f, t.TargetSquealGain(0.9f, 1300f, 30f, false), "airborne wheel");
            Assert.AreEqual(0f, t.TargetSquealGain(0.9f, 1300f, 0.5f, true), "stationary burnout has no ground speed");
        }

        [Test]
        public void WetRoad_ReplacesSquealWithHiss()
        {
            var dry = new TyreSoundModel(); var wet = new TyreSoundModel();
            for (int i = 0; i < 300; i++) { dry.Step(In(30f, 0.5f, 0.5f, 0f), Dt); wet.Step(In(30f, 0.5f, 0.5f, 1f), Dt); }
            Assert.Greater(dry.SquealGain, 0.3f); Assert.AreEqual(0f, dry.HissGain, 1e-4f);
            Assert.AreEqual(0f, wet.SquealGain, 1e-4f); Assert.Greater(wet.HissGain, 0.3f);
            Assert.AreEqual(dry.SquealGain, wet.HissGain, 1e-3f);
        }

        [Test]
        public void SquealPitch_RisesWithSlip()
        {
            var t = new TyreSoundModel();
            t.Step(In(30f, 0.25f, 0f), Dt); float lo = t.SquealPitch;
            t.Step(In(30f, 0.6f, 0f), Dt); float hi = t.SquealPitch;
            Assert.Greater(hi, lo);
            Assert.AreEqual(t.Config.SquealPitchMax, hi, 1e-4f);
        }

        [Test]
        public void Gains_AttackFasterThanRelease()
        {
            var t = new TyreSoundModel();
            int up = 0;
            while (t.SquealGain < 0.5f && up < 1000) { t.Step(In(30f, 0.6f, 0.6f), Dt); up++; }
            int down = 0;
            while (t.SquealGain > 0.25f && down < 1000) { t.Step(In(30f), Dt); down++; }
            Assert.Greater(down, up);
        }

        [Test]
        public void Bump_FiresOnFastCompressionOnlyOnce_AndRespectsCooldown()
        {
            var t = new TyreSoundModel();
            var inp = In(20f);
            inp.SuspensionFront01 = 0.3f; inp.SuspensionRear01 = 0.3f;
            for (int i = 0; i < 10; i++) t.Step(inp, Dt);
            Assert.IsFalse(t.BumpTriggered);
            inp.SuspensionFront01 = 0.3f + 0.08f;   // 8 /s > threshold 2.5 /s
            t.Step(inp, Dt);
            Assert.IsTrue(t.BumpTriggered);
            Assert.Greater(t.BumpGain, 0.5f); Assert.LessOrEqual(t.BumpGain, 1f);
            inp.SuspensionFront01 += 0.08f;
            t.Step(inp, Dt);
            Assert.IsFalse(t.BumpTriggered, "cooldown suppresses the next bump");
            // Slow compression never bumps.
            for (int i = 0; i < 100; i++) { inp.SuspensionFront01 = MathUtil.Min(1f, inp.SuspensionFront01 + 0.01f); t.Step(inp, Dt); Assert.IsFalse(t.BumpTriggered); }
        }

        [Test]
        public void Bump_IgnoresExtension()
        {
            var t = new TyreSoundModel();
            var inp = In(20f); inp.SuspensionFront01 = 0.8f; inp.SuspensionRear01 = 0.8f;
            for (int i = 0; i < 5; i++) t.Step(inp, Dt);
            inp.SuspensionFront01 = 0.2f; inp.SuspensionRear01 = 0.2f;
            t.Step(inp, Dt);
            Assert.IsFalse(t.BumpTriggered);
        }

        [Test]
        public void Step_StaysBoundedOverRandomInput()
        {
            var t = new TyreSoundModel();
            var rng = new NoiseRng(5);
            for (int i = 0; i < 20000; i++)
            {
                var inp = new TyreSoundModel.Input
                {
                    SpeedMs = rng.Range(-5f, 90f), FrontSlip = rng.Range(0f, 1.5f), RearSlip = rng.Range(0f, 1.5f),
                    FrontLoadN = rng.Range(0f, 4000f), RearLoadN = rng.Range(0f, 4000f), Wetness = rng.Next01(),
                    FrontGrounded = rng.Next01() < 0.9f, RearGrounded = rng.Next01() < 0.9f,
                    SuspensionFront01 = rng.Next01(), SuspensionRear01 = rng.Next01(),
                };
                t.Step(inp, rng.Range(0.001f, 0.05f));
                Assert.GreaterOrEqual(t.RollGain, 0f); Assert.LessOrEqual(t.RollGain, 1f);
                Assert.GreaterOrEqual(t.SquealGain, 0f); Assert.LessOrEqual(t.SquealGain, 1f);
                Assert.GreaterOrEqual(t.HissGain, 0f); Assert.LessOrEqual(t.HissGain, 1f);
                Assert.LessOrEqual(t.SquealGain + t.HissGain, 1.01f);
                Assert.GreaterOrEqual(t.BumpGain, 0f); Assert.LessOrEqual(t.BumpGain, 1f);
            }
        }
    }
}

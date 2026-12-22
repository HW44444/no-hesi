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
            Assert.LessOrEqual(w.TargetCutoff(200f, true), w.Config.HelmetCutoffHz + 1e-3f);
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
            // Inside the helmet it is duller but still opens with speed: the main view must not lose the cue.
            Assert.Greater(w.TargetCutoff(60f, true), w.TargetCutoff(20f, true) * 1.8f);
        }

        /// <summary>Spectral centroid (Hz) from the zero-lag and one-sample-lag statistics: the rms frequency of the signal.</summary>
        static float RmsFrequencyHz(float[] x, float sampleRate)
        {
            double e = 0, d = 0;
            for (int i = 1; i < x.Length; i++) { double diff = x[i] - x[i - 1]; e += x[i] * (double)x[i]; d += diff * diff; }
            // d/e = mean of (2 sin(w/2))^2 weighted by the power spectrum
            return (float)(2.0 * System.Math.Asin(System.Math.Min(1.0, 0.5 * System.Math.Sqrt(d / e))) * sampleRate / (2.0 * System.Math.PI));
        }

        [TestCase(false, 1.7f)]
        [TestCase(true, 1.4f)]
        public void FilteredWindClip_ActuallyBrightensWithSpeed(bool firstPerson, float minRatio)
        {
            // The clip and the runtime low-pass together: a clip already duller than the cutoff leaves the filter nothing to do.
            const int sr = SynthClips.DefaultSampleRate;
            var clip = new float[sr];
            SynthClips.WindLoop(clip, sr);
            var w = new WindModel();
            float prev = 0f, first = 0f;
            foreach (float v in new[] { 20f, 35f, 50f, 70f })
            {
                var b = (float[])clip.Clone();
                var lp = Biquad.Create(BiquadType.LowPass, w.TargetCutoff(v, firstPerson), 0.707f, sr);
                lp.Process(b);
                float hz = RmsFrequencyHz(b, sr);
                Assert.Greater(hz, prev * 1.1f, $"{v} m/s");
                if (first == 0f) first = hz;
                prev = hz;
            }
            Assert.Greater(prev, first * minRatio);
        }

        [Test]
        public void HelmetResonance_FollowsTheWindInFirstPersonOnly()
        {
            var w = new WindModel();
            for (int i = 0; i < 300; i++) w.Step(50f, false, 0f, Dt);
            Assert.AreEqual(0f, w.ResonanceGain, 1e-4f, "no helmet around the chase camera");
            for (int i = 0; i < 300; i++) w.Step(30f, true, 0f, Dt);
            float slow = w.ResonanceGain;
            for (int i = 0; i < 300; i++) w.Step(50f, true, 0f, Dt);
            Assert.Greater(slow, 0f);
            Assert.Greater(w.ResonanceGain, slow);
            Assert.AreEqual(w.Gain * w.Config.HelmetResonance, w.ResonanceGain, 0.01f);
            for (int i = 0; i < 300; i++) w.Step(50f, false, 0f, Dt);
            Assert.AreEqual(0f, w.ResonanceGain, 1e-3f, "fades out when the view leaves the helmet");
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
            => new TyreSoundModel.Input { SpeedMs = speed, FrontSlip = fSlip, RearSlip = rSlip, FrontLoadN = load, RearLoadN = load, Wetness = wet, FrontGrounded = true, RearGrounded = true, FrontWheelSpeedMs = speed };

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
        [TestCase(0.3f)]
        [TestCase(0.6f)]     // 84 % of the peak grip: hard riding, nothing slides
        [TestCase(0.85f)]
        public void Squeal_IsSilentAtOrBelowThreshold(float slip)
        {
            var t = new TyreSoundModel();
            Assert.AreEqual(0f, t.TargetSquealGain(slip, 1300f, 30f, true));
            for (int i = 0; i < 300; i++) t.Step(In(30f, slip, slip), Dt);
            Assert.AreEqual(0f, t.SquealGain, 1e-6f);
            Assert.AreEqual(0f, t.HissGain, 1e-6f);
        }

        [Test]
        public void Squeal_UsesTheTyreModelsSlipScale_OnePeak()
        {
            // The telemetry slip is TireModel's CombinedSlip: 1 at the friction peak. The squeal has to start around that
            // peak and still have room to grow while the tyre slides, or it says nothing about the grip.
            var tyre = new TireModel(new BikeSpec());
            var g = tyre.Evaluate(1300f, 1300f, 0f, 0f, 1f, 1f, TireModel.Settings.Default.ForwardExtremumSlip, 0f);
            Assert.AreEqual(1f, g.CombinedSlip, 1e-3f);
            var t = new TyreSoundModel();
            float atPeak = t.TargetSquealGain(g.CombinedSlip, 1300f, 30f, true);
            Assert.Greater(atPeak, 0.02f); Assert.Less(atPeak, 0.35f, "audible at the peak, far from saturated");
            Assert.AreEqual(1f, t.TargetSquealGain(2f, 1300f, 30f, true), 1e-5f, "full once the tyre slides");
        }

        [Test]
        public void Squeal_GrowsWithSlipAndLoad()
        {
            var t = new TyreSoundModel();
            float a = t.TargetSquealGain(1.0f, 1300f, 30f, true);
            float b = t.TargetSquealGain(1.3f, 1300f, 30f, true);
            float c = t.TargetSquealGain(1.3f, 1950f, 30f, true);
            float d = t.TargetSquealGain(1.3f, 650f, 30f, true);
            Assert.Greater(a, 0f); Assert.Greater(b, a); Assert.Greater(c, b); Assert.Less(d, b);
            Assert.AreEqual(1f, t.TargetSquealGain(3f, 5000f, 30f, true));
            Assert.AreEqual(0f, t.TargetSquealGain(1.6f, 1300f, 30f, false), "airborne wheel");
            Assert.AreEqual(0f, t.TargetSquealGain(1.6f, 1300f, 0.5f, true), "stationary burnout has no ground speed");
        }

        [Test]
        public void WetRoad_ReplacesSquealWithHiss()
        {
            var dry = new TyreSoundModel(); var wet = new TyreSoundModel();
            for (int i = 0; i < 300; i++) { dry.Step(In(30f, 1.3f, 1.3f, 0f), Dt); wet.Step(In(30f, 1.3f, 1.3f, 1f), Dt); }
            Assert.Greater(dry.SquealGain, 0.3f); Assert.AreEqual(0f, dry.HissGain, 1e-4f);
            Assert.AreEqual(0f, wet.SquealGain, 1e-4f); Assert.Greater(wet.HissGain, 0.3f);
            Assert.AreEqual(dry.SquealGain, wet.HissGain, 1e-3f);
        }

        [Test]
        public void SquealPitch_RisesWithSlip()
        {
            var t = new TyreSoundModel();
            t.Step(In(30f, 1f, 0f), Dt); float lo = t.SquealPitch;
            t.Step(In(30f, 1.8f, 0f), Dt); float hi = t.SquealPitch;
            Assert.Greater(hi, lo);
            Assert.AreEqual(t.Config.SquealPitchMax, hi, 1e-4f);
        }

        [Test]
        public void Gains_AttackFasterThanRelease()
        {
            var t = new TyreSoundModel();
            int up = 0;
            while (t.SquealGain < 0.5f && up < 1000) { t.Step(In(30f, 1.8f, 1.8f), Dt); up++; }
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
            for (int i = 0; i < 10; i++) t.StepContact(inp, Dt);
            Assert.IsFalse(t.BumpTriggered);
            inp.SuspensionFront01 = 0.3f + 0.08f;   // 8 /s > threshold 2.5 /s
            t.StepContact(inp, Dt);
            Assert.IsTrue(t.BumpTriggered);
            Assert.Greater(t.BumpGain, 0.5f); Assert.LessOrEqual(t.BumpGain, 1f);
            inp.SuspensionFront01 += 0.08f;
            t.StepContact(inp, Dt);
            Assert.IsFalse(t.BumpTriggered, "cooldown suppresses the next bump");
            // Slow compression never bumps.
            for (int i = 0; i < 100; i++) { inp.SuspensionFront01 = MathUtil.Min(1f, inp.SuspensionFront01 + 0.01f); t.StepContact(inp, Dt); Assert.IsFalse(t.BumpTriggered); }
        }

        [Test]
        public void Bump_IgnoresExtension()
        {
            var t = new TyreSoundModel();
            var inp = In(20f); inp.SuspensionFront01 = 0.8f; inp.SuspensionRear01 = 0.8f;
            for (int i = 0; i < 5; i++) t.StepContact(inp, Dt);
            inp.SuspensionFront01 = 0.2f; inp.SuspensionRear01 = 0.2f;
            t.StepContact(inp, Dt);
            Assert.IsFalse(t.BumpTriggered);
        }

        [Test]
        public void Bump_DoesNotDependOnTheFrameRate()
        {
            // 1.5 travel/s of brake dive: below the threshold however often the levels are stepped in between,
            // because the physics step is the only one that looks at the suspension.
            foreach (int framesPerPhysicsStep in new[] { 1, 3, 8 })
            {
                var t = new TyreSoundModel();
                var inp = In(20f);
                for (int i = 0; i < 50; i++)
                {
                    inp.SuspensionFront01 = 0.1f + 0.015f * i;
                    t.StepContact(inp, Dt);
                    Assert.IsFalse(t.BumpTriggered, $"step {i} at {framesPerPhysicsStep} frames per step");
                    for (int f = 0; f < framesPerPhysicsStep; f++) t.Step(inp, Dt / framesPerPhysicsStep);
                }
            }
        }

        static void Run(TyreSoundModel t, TyreSoundModel.Input inp, float seconds)
        {
            for (int i = 0; i < (int)(seconds / Dt + 0.5f); i++) { t.StepContact(inp, Dt); t.Step(inp, Dt); }
        }

        [Test]
        public void Wheelie_DropsTheFrontsRollingNoise_AndTheFreeWheelIsHeardSpinningDown()
        {
            var t = new TyreSoundModel();
            var inp = In(30f);
            Run(t, inp, 2f);
            float both = t.RollGain;
            Assert.AreEqual(0f, t.FrontSpinGain, 0f, "a rolling wheel has no whirr of its own");
            inp.FrontGrounded = false; inp.FrontLoadN = 0f;
            Run(t, inp, 2f);
            Assert.IsTrue(t.FrontAirborne);
            Assert.AreEqual(both * (1f - t.Config.FrontRollShare), t.RollGain, 0.01f, "only the rear is left on the road");
            float spin = t.FrontSpinGain, pitch = t.FrontSpinPitch;
            Assert.Greater(spin, 0.1f);
            inp.FrontWheelSpeedMs = 12f;
            Run(t, inp, 1f);
            Assert.Less(t.FrontSpinGain, spin * 0.6f, "quieter as it slows down");
            Assert.Less(t.FrontSpinPitch, pitch, "and lower");
            inp.RearGrounded = false;
            Run(t, inp, 2f);
            Assert.AreEqual(0f, t.RollGain, 1e-3f, "both wheels off the ground: nothing rolls");
            inp.FrontGrounded = inp.RearGrounded = true;
            Run(t, inp, 2f);
            Assert.AreEqual(0f, t.FrontSpinGain, 1e-3f);
        }

        static float TouchdownChirp(float airS, float wheelMs, float wet = 0f)
        {
            var t = new TyreSoundModel();
            var inp = In(30f, wet: wet);
            Run(t, inp, 0.5f);
            inp.FrontGrounded = false; inp.FrontWheelSpeedMs = wheelMs;
            Run(t, inp, airS);
            inp.FrontGrounded = true; inp.FrontWheelSpeedMs = 30f;     // the contact has already spun it up when the telemetry shows it grounded
            t.StepContact(inp, Dt);
            float gain = t.ChirpTriggered ? t.ChirpGain : 0f;
            t.StepContact(inp, Dt);
            Assert.IsFalse(t.ChirpTriggered, "one chirp per touchdown");
            return gain;
        }

        [Test]
        public void Touchdown_ChirpsByTheSpeedTheWheelHasLost()
        {
            Assert.AreEqual(0f, TouchdownChirp(1f, 29f), 0f, "landed at road speed");
            Assert.AreEqual(0f, TouchdownChirp(0.05f, 10f), 0f, "a skip over a bump is not a landing");
            float some = TouchdownChirp(1f, 22f), lots = TouchdownChirp(2f, 5f);
            Assert.Greater(some, 0.2f);
            Assert.Greater(lots, some);
            Assert.AreEqual(1f, lots, 1e-4f);
            Assert.Less(TouchdownChirp(2f, 5f, 1f), lots * 0.5f, "a wet road hardly chirps");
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
                    SpeedMs = rng.Range(-5f, 90f), FrontSlip = rng.Range(0f, 3f), RearSlip = rng.Range(0f, 3f),
                    FrontLoadN = rng.Range(0f, 4000f), RearLoadN = rng.Range(0f, 4000f), Wetness = rng.Next01(),
                    FrontGrounded = rng.Next01() < 0.9f, RearGrounded = rng.Next01() < 0.9f,
                    SuspensionFront01 = rng.Next01(), SuspensionRear01 = rng.Next01(), FrontWheelSpeedMs = rng.Range(-5f, 90f),
                };
                t.StepContact(inp, Dt);
                t.Step(inp, rng.Range(0.001f, 0.05f));
                Assert.GreaterOrEqual(t.FrontSpinGain, 0f); Assert.LessOrEqual(t.FrontSpinGain, 1f); Assert.Greater(t.FrontSpinPitch, 0f);
                Assert.GreaterOrEqual(t.ChirpGain, 0f); Assert.LessOrEqual(t.ChirpGain, 1f);
                Assert.GreaterOrEqual(t.RollGain, 0f); Assert.LessOrEqual(t.RollGain, 1f);
                Assert.GreaterOrEqual(t.SquealGain, 0f); Assert.LessOrEqual(t.SquealGain, 1f);
                Assert.GreaterOrEqual(t.HissGain, 0f); Assert.LessOrEqual(t.HissGain, 1f);
                Assert.LessOrEqual(t.SquealGain + t.HissGain, 1.01f);
                Assert.GreaterOrEqual(t.BumpGain, 0f); Assert.LessOrEqual(t.BumpGain, 1f);
            }
        }
    }
}

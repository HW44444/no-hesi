using System;
using NoHesi.Core;
using NoHesi.Core.Audio;
using NUnit.Framework;

namespace NoHesi.Tests.Audio
{
    public class SynthClipsTests
    {
        const int Sr = SynthClips.DefaultSampleRate;

        static float[] Buf(float seconds) => new float[(int)(seconds * Sr)];

        static void AssertBoundedAndAudible(float[] b)
        {
            for (int i = 0; i < b.Length; i++)
            {
                Assert.IsFalse(float.IsNaN(b[i]) || float.IsInfinity(b[i]), $"non-finite at {i}");
                Assert.LessOrEqual(MathUtil.Abs(b[i]), 1f, $"sample {i} = {b[i]}");
            }
            Assert.Greater(Synth.Peak(b), 0.3f, "clip is too quiet");
            Assert.Greater(Synth.Rms(b), 0.01f, "clip is nearly silent");
        }

        /// <summary>A loop is seamless when the jump from its last to its first sample is no larger than the largest jump inside it.</summary>
        static void AssertSeamless(float[] b, float slack = 1.1f)
        {
            float seam = MathUtil.Abs(b[0] - b[b.Length - 1]);
            float inner = Synth.MaxAdjacentStep(b);
            Assert.LessOrEqual(seam, inner * slack + 1e-4f, $"seam {seam} > inner max step {inner}");
        }

        static readonly (string name, Action<float[], int> gen, float seconds)[] Loops =
        {
            ("EngineLow", SynthClips.EngineLow, 1f),
            ("EngineMid", SynthClips.EngineMid, 1f),
            ("ExhaustRumble", SynthClips.ExhaustRumble, 1f),
            ("IntakeNoise", (b, sr) => SynthClips.IntakeNoise(b, sr), 1.5f),
            ("WindLoop", (b, sr) => SynthClips.WindLoop(b, sr), 2f),
            ("TyreRollLoop", (b, sr) => SynthClips.TyreRollLoop(b, sr), 2f),
            ("SquealLoop", (b, sr) => SynthClips.SquealLoop(b, sr), 1f),
            ("HissLoop", (b, sr) => SynthClips.HissLoop(b, sr), 1.5f),
            ("RainLoop", (b, sr) => SynthClips.RainLoop(b, sr), 2f),
            ("TrafficHumLoop", (b, sr) => SynthClips.TrafficHumLoop(b, sr), 3f),
            ("VehicleDrone", SynthClips.VehicleDrone, 1f),
            ("SirenWail", SynthClips.SirenWail, 3f),
            ("SirenYelp", SynthClips.SirenYelp, 0.35f),
            ("ScrapeLoop", (b, sr) => SynthClips.ScrapeLoop(b, sr), 1.5f),
        };

        static readonly (string name, Action<float[], int> gen, float seconds)[] OneShots =
        {
            ("Whoosh", (b, sr) => SynthClips.Whoosh(b, sr), 0.5f),
            ("ImpactThud", (b, sr) => SynthClips.ImpactThud(b, sr), 0.6f),
            ("GearClack", (b, sr) => SynthClips.GearClack(b, sr), 0.12f),
            ("ExhaustPop", (b, sr) => SynthClips.ExhaustPop(b, sr), 0.15f),
            ("SuspensionBump", (b, sr) => SynthClips.SuspensionBump(b, sr), 0.25f),
            ("BodyThud", (b, sr) => SynthClips.BodyThud(b, sr), 0.25f),
            ("Horn", SynthClips.Horn, 0.4f),
            ("UiBlip", SynthClips.UiBlip, 0.06f),
        };

        static string[] LoopNames() { var n = new string[Loops.Length]; for (int i = 0; i < n.Length; i++) n[i] = Loops[i].name; return n; }
        static string[] OneShotNames() { var n = new string[OneShots.Length]; for (int i = 0; i < n.Length; i++) n[i] = OneShots[i].name; return n; }

        [TestCaseSource(nameof(LoopNames))]
        public void Loop_IsBoundedAudibleAndSeamless(string name)
        {
            foreach (var (n, gen, seconds) in Loops)
            {
                if (n != name) continue;
                var b = Buf(seconds);
                gen(b, Sr);
                AssertBoundedAndAudible(b);
                AssertSeamless(b);
                return;
            }
            Assert.Fail("unknown loop " + name);
        }

        [TestCaseSource(nameof(OneShotNames))]
        public void OneShot_IsBoundedAudibleAndEndsSilent(string name)
        {
            foreach (var (n, gen, seconds) in OneShots)
            {
                if (n != name) continue;
                var b = Buf(seconds);
                gen(b, Sr);
                AssertBoundedAndAudible(b);
                Assert.Less(MathUtil.Abs(b[b.Length - 1]), 0.02f, "last sample not silent");
                // Energy should be front-loaded: the first half louder than the last tenth.
                var head = new float[b.Length / 2]; Array.Copy(b, head, head.Length);
                var tail = new float[b.Length / 10]; Array.Copy(b, b.Length - tail.Length, tail, 0, tail.Length);
                Assert.Greater(Synth.Rms(head), Synth.Rms(tail));
                return;
            }
            Assert.Fail("unknown one-shot " + name);
        }

        [Test]
        public void Recipes_AreDeterministic()
        {
            var a = Buf(1f); var b = Buf(1f);
            SynthClips.WindLoop(a, Sr); SynthClips.WindLoop(b, Sr);
            for (int i = 0; i < a.Length; i++) Assert.AreEqual(a[i], b[i]);
            SynthClips.ImpactThud(a, Sr); SynthClips.ImpactThud(b, Sr);
            for (int i = 0; i < a.Length; i++) Assert.AreEqual(a[i], b[i]);
        }

        [Test]
        public void EngineLow_FundamentalMatchesReference()
        {
            var b = Buf(1f);
            SynthClips.EngineLow(b, Sr);
            // Count rising zero crossings: should be ~EngineRefHz per second.
            int crossings = 0;
            for (int i = 1; i < b.Length; i++) if (b[i - 1] < 0f && b[i] >= 0f) crossings++;
            Assert.AreEqual(SynthClips.EngineRefHz, crossings, 3f);
        }

        [Test]
        public void VehicleDrone_FundamentalMatchesReference()
        {
            var b = Buf(1f);
            SynthClips.VehicleDrone(b, Sr);
            int crossings = 0;
            for (int i = 1; i < b.Length; i++) if (b[i - 1] < 0f && b[i] >= 0f) crossings++;
            Assert.AreEqual(SynthClips.DroneRefHz, crossings, 3f);
        }

        [Test]
        public void SirenSweep_RisesThenFalls()
        {
            var b = Buf(2f);
            SynthClips.SirenSweep(b, Sr, 600f, 1200f);
            int quarter = b.Length / 4;
            int Crossings(int from, int to) { int c = 0; for (int i = from + 1; i < to; i++) if (b[i - 1] < 0f && b[i] >= 0f) c++; return c; }
            int first = Crossings(0, quarter), middle = Crossings(quarter, 3 * quarter), last = Crossings(3 * quarter, b.Length);
            // The middle half sits around the top of the triangle, so it has more cycles per sample than the ends.
            Assert.Greater(middle / 2f, first * 1.1f);
            Assert.Greater(middle / 2f, last * 1.1f);
        }

        [Test]
        public void Whoosh_CentreFrequencyFalls()
        {
            var b = Buf(0.5f);
            SynthClips.Whoosh(b, Sr);
            int third = b.Length / 3;
            int Crossings(int from, int to) { int c = 0; for (int i = from + 1; i < to; i++) if (b[i - 1] < 0f && b[i] >= 0f) c++; return c; }
            Assert.Greater(Crossings(0, third), Crossings(2 * third, b.Length) * 1.5f);
        }

        [Test]
        public void SquealLoop_IsTonalNear1800Hz()
        {
            var b = Buf(1f);
            SynthClips.SquealLoop(b, Sr);
            int crossings = 0;
            for (int i = 1; i < b.Length; i++) if (b[i - 1] < 0f && b[i] >= 0f) crossings++;
            Assert.AreEqual(1800f, crossings, 150f);
        }

        [Test]
        public void HissLoop_HasMoreHighFrequencyContentThanRumble()
        {
            var hiss = Buf(1f); var rumble = Buf(1f);
            SynthClips.HissLoop(hiss, Sr); SynthClips.ExhaustRumble(rumble, Sr);
            float Step(float[] x) { double s = 0; for (int i = 1; i < x.Length; i++) s += MathUtil.Abs(x[i] - x[i - 1]); return (float)(s / x.Length); }
            Assert.Greater(Step(hiss), Step(rumble) * 4f);
        }
    }
}

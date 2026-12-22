using NoHesi.Core;
using NoHesi.Core.Audio;
using NUnit.Framework;

namespace NoHesi.Tests.Audio
{
    /// <summary>Thunder delayed by distance (design §5.6) and individual visor droplet ticks in first person (design §14).</summary>
    public class WeatherAudioModelTests
    {
        const float Dt = 1f / 60f;
        const int Sr = SynthClips.DefaultSampleRate;

        [TestCase(343f, 1f)]
        [TestCase(1715f, 5f)]
        [TestCase(0f, 0f)]
        public void Thunder_ArrivesAfterDistanceOverTheSpeedOfSound(float distanceM, float expectedS)
        {
            var m = new WeatherAudioModel();
            Assert.AreEqual(expectedS, m.ThunderDelayS(distanceM), 1e-4f);
            m.OnLightning(distanceM);
            Assert.AreEqual(1, m.PendingThunder);
            float t = 0f; int fired = 0; float firedAt = -1f;
            while (t < expectedS + 1f)
            {
                m.Step(Dt, 0f, false);
                t += Dt;
                if (m.DueThunderCount > 0) { fired += m.DueThunderCount; firedAt = t; Assert.AreEqual(distanceM, m.DueThunder(0).DistanceM, 0f); }
            }
            Assert.AreEqual(1, fired, "exactly one thunderclap per flash");
            Assert.AreEqual(expectedS, firedAt, Dt * 1.5f);
            Assert.AreEqual(0, m.PendingThunder);
        }

        [Test]
        public void Thunder_IsQuieterAndDullerWithDistance()
        {
            var m = new WeatherAudioModel();
            Assert.AreEqual(1f, m.ThunderGain(100f), 1e-5f, "closer than the near distance: full level");
            Assert.AreEqual(0.25f, m.ThunderGain(9000f), 1e-5f, "beyond the far distance: the far level");
            Assert.AreEqual(6000f, m.ThunderCutoffHz(0f), 1e-2f);
            Assert.AreEqual(500f, m.ThunderCutoffHz(4000f), 1e-2f);
            float prevGain = 2f, prevCut = 1e9f;
            for (float d = 0f; d <= 5000f; d += 250f)
            {
                Assert.LessOrEqual(m.ThunderGain(d), prevGain + 1e-6f);
                Assert.LessOrEqual(m.ThunderCutoffHz(d), prevCut + 1e-3f);
                prevGain = m.ThunderGain(d); prevCut = m.ThunderCutoffHz(d);
            }
            m.OnLightning(2000f);
            WeatherAudioModel.Thunder th = default;
            for (int i = 0; i < 600; i++) { m.Step(Dt, 0f, false); if (m.DueThunderCount > 0) th = m.DueThunder(0); }
            Assert.AreEqual(m.ThunderGain(2000f), th.Gain, 1e-6f);
            Assert.AreEqual(m.ThunderCutoffHz(2000f), th.CutoffHz, 1e-3f);
            Assert.GreaterOrEqual(th.Pitch, 0.8f); Assert.LessOrEqual(th.Pitch, 1.15f);
        }

        [Test]
        public void Thunder_SeveralStrikesKeepTheirOwnDelays_AndTheQueueIsBounded()
        {
            var m = new WeatherAudioModel();
            m.OnLightning(3430f);      // 10 s
            m.OnLightning(686f);       // 2 s
            float t = 0f; float first = -1f, second = -1f;
            while (t < 12f)
            {
                m.Step(Dt, 0f, false); t += Dt;
                if (m.DueThunderCount > 0) { if (first < 0f) first = t; else second = t; }
            }
            Assert.AreEqual(2f, first, 0.05f, "the nearer strike is heard first although it flashed second");
            Assert.AreEqual(10f, second, 0.05f);

            for (int i = 0; i < 50; i++) m.OnLightning(1000f + i * 100f);
            Assert.AreEqual(WeatherAudioModel.MaxPendingThunder, m.PendingThunder);
            m.OnLightning(10f);        // nearer than anything queued: replaces the latest one
            int total = 0; bool sawNear = false;
            for (int i = 0; i < 60 * 30; i++)
            {
                m.Step(Dt, 0f, false);
                for (int k = 0; k < m.DueThunderCount; k++) { total++; if (m.DueThunder(k).DistanceM == 10f) sawNear = true; }
            }
            Assert.AreEqual(WeatherAudioModel.MaxPendingThunder, total);
            Assert.IsTrue(sawNear);
        }

        [Test]
        public void Ticks_OnlyInFirstPerson_AtARateThatFollowsTheRain()
        {
            int Count(float amount, bool firstPerson, float seconds = 20f)
            {
                var m = new WeatherAudioModel();
                int n = 0;
                for (float t = 0f; t < seconds; t += Dt) { m.Step(Dt, amount, firstPerson); n += m.DueTickCount; }
                return n;
            }
            Assert.AreEqual(0, Count(1f, false), "third person: no visor to tick on");
            Assert.AreEqual(0, Count(0f, true), "no rain");
            Assert.AreEqual(0, Count(0.02f, true), "below the minimum amount");
            int heavy = Count(1f, true), light = Count(0.3f, true);
            Assert.Greater(heavy, 150, "many individual ticks in a downpour");
            Assert.Less(heavy, 16 * 20 + 1, "never more than the configured rate");
            Assert.Greater(light, 20);
            Assert.Less(light, heavy * 0.5f, "fewer in light rain");
        }

        [Test]
        public void Ticks_AreIrregular_Bounded_AndVaried()
        {
            var m = new WeatherAudioModel(WeatherAudioModel.Settings.Default, 3, 5);
            var seenVariant = new bool[3];
            float minGain = 9f, maxGain = 0f, minPan = 9f, maxPan = -9f;
            float last = -1f, minGap = 9f, maxGap = 0f, t = 0f;
            for (int i = 0; i < 60 * 30; i++)
            {
                m.Step(Dt, 1f, true); t += Dt;
                Assert.LessOrEqual(m.DueTickCount, 3);
                for (int k = 0; k < m.DueTickCount; k++)
                {
                    var tick = m.DueTick(k);
                    Assert.GreaterOrEqual(tick.Gain, 0f); Assert.LessOrEqual(tick.Gain, 1f);
                    Assert.GreaterOrEqual(tick.Pan, -1f); Assert.LessOrEqual(tick.Pan, 1f);
                    Assert.GreaterOrEqual(tick.Variant, 0); Assert.Less(tick.Variant, 3);
                    seenVariant[tick.Variant] = true;
                    minGain = MathUtil.Min(minGain, tick.Gain); maxGain = MathUtil.Max(maxGain, tick.Gain);
                    minPan = MathUtil.Min(minPan, tick.Pan); maxPan = MathUtil.Max(maxPan, tick.Pan);
                    if (last >= 0f && t > last) { minGap = MathUtil.Min(minGap, t - last); maxGap = MathUtil.Max(maxGap, t - last); }
                    last = t;
                }
            }
            Assert.IsTrue(seenVariant[0] && seenVariant[1] && seenVariant[2], "every pitch variant is used");
            Assert.Greater(maxGain - minGain, 0.3f, "ticks differ in level");
            Assert.Less(minPan, -0.3f); Assert.Greater(maxPan, 0.3f);
            Assert.Greater(maxGap, minGap * 2f, "the rhythm is irregular");

            // A hitch does not fire a burst afterwards.
            m.Step(5f, 1f, true);
            Assert.LessOrEqual(m.DueTickCount, 3);
            m.Step(Dt, 1f, true);
            Assert.LessOrEqual(m.DueTickCount, 1);
        }

        [Test]
        public void Deterministic_AndResetReplays()
        {
            var a = new WeatherAudioModel(WeatherAudioModel.Settings.Default, 3, 9);
            var b = new WeatherAudioModel(WeatherAudioModel.Settings.Default, 3, 9);
            int na = 0, nb = 0;
            for (int i = 0; i < 600; i++) { a.Step(Dt, 0.7f, true); b.Step(Dt, 0.7f, true); na += a.DueTickCount; nb += b.DueTickCount; }
            Assert.AreEqual(na, nb);
            a.OnLightning(500f);
            a.Reset();
            Assert.AreEqual(0, a.PendingThunder);
            int again = 0;
            for (int i = 0; i < 600; i++) { a.Step(Dt, 0.7f, true); again += a.DueTickCount; }
            Assert.AreEqual(na, again);
            a.Step(0f, 1f, true);
            Assert.AreEqual(0, a.DueTickCount, "a zero step reports nothing");
        }

        [Test]
        public void ThunderClip_CracksThenRumblesLowAndLong()
        {
            var b = new float[(int)(4.5f * Sr)];
            SynthClips.Thunder(b, Sr);
            for (int i = 0; i < b.Length; i++) { Assert.IsFalse(float.IsNaN(b[i])); Assert.LessOrEqual(MathUtil.Abs(b[i]), 1f); }
            Assert.Greater(Synth.Peak(b), 0.5f);
            Assert.Less(MathUtil.Abs(b[b.Length - 1]), 0.02f, "ends silent");
            float Part(float from, float to) { var p = new float[(int)((to - from) * Sr)]; System.Array.Copy(b, (int)(from * Sr), p, 0, p.Length); return Synth.Rms(p); }
            Assert.Greater(Part(0f, 0.3f), Part(3.5f, 4.5f) * 3f, "front-loaded");
            Assert.Greater(Part(1f, 2.5f), 0.02f, "the rumble carries on for seconds");
            // The tail is low-frequency: sample-to-sample steps are small compared with the crack's.
            float Roughness(float from, float to) { double d = 0, e = 0; for (int i = (int)(from * Sr) + 1; i < (int)(to * Sr); i++) { float x = b[i] - b[i - 1]; d += x * x; e += b[i] * b[i]; } return (float)(d / (e + 1e-12)); }
            Assert.Less(Roughness(1.5f, 3f), Roughness(0f, 0.05f) * 0.2f, "a bright crack, then a dull rumble");
            var again = new float[b.Length];
            SynthClips.Thunder(again, Sr);
            for (int i = 0; i < b.Length; i += 97) Assert.AreEqual(b[i], again[i], 0f, "deterministic");
        }

        [Test]
        public void DropletTickClip_IsAShortBrightTick()
        {
            var b = new float[(int)(0.03f * Sr)];
            SynthClips.DropletTick(b, Sr);
            for (int i = 0; i < b.Length; i++) { Assert.IsFalse(float.IsNaN(b[i])); Assert.LessOrEqual(MathUtil.Abs(b[i]), 1f); }
            Assert.Greater(Synth.Peak(b), 0.5f);
            Assert.Less(MathUtil.Abs(b[b.Length - 1]), 0.02f);
            var head = new float[b.Length / 3]; var tail = new float[b.Length / 3];
            System.Array.Copy(b, head, head.Length); System.Array.Copy(b, b.Length - tail.Length, tail, 0, tail.Length);
            Assert.Greater(Synth.Rms(head), Synth.Rms(tail) * 5f, "over within a few milliseconds");
        }

        [Test]
        public void RainBed_IsAudibleAtAStandstill_AndRisesWithTheSpeed()
        {
            // The real rain model's published intensity for a downpour (R = 1) and a drizzle (R = 0.2).
            float Level(float rain, float kmh) => WeatherAudioModel.RainBedLevel(new RainModel().SpeedFactor.Evaluate(Units.KmhToMs(kmh)) * rain / 3f, 0.5f);
            Assert.AreEqual(0.577f, Level(1f, 0f), 0.005f);
            Assert.AreEqual(0.730f, Level(1f, 100f), 0.005f);
            Assert.AreEqual(1f, Level(1f, 300f), 0.005f);
            Assert.Greater(Level(0.2f, 0f), 0.2f, "a drizzle is heard");
            float prev = -1f;
            for (float v = 0f; v <= 300f; v += 10f) { float l = Level(1f, v); Assert.Greater(l, prev); prev = l; }
            Assert.AreEqual(0f, WeatherAudioModel.RainBedLevel(0f, 0.5f));
            Assert.AreEqual(1f, WeatherAudioModel.RainBedLevel(7f, 0.5f));
            Assert.AreEqual(0.4f, WeatherAudioModel.RainBedLevel(0.4f, 1f), 1e-6f, "proportional");
            Assert.AreEqual(1f, WeatherAudioModel.RainBedLevel(1f, -3f), 1e-6f);
        }
    }
}

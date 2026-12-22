using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Environment
{
    public class DayCycleModelTests
    {
        [Test]
        public void SunElevationPeaksAtNoonAndCrossesHorizonAtQuarterDays()
        {
            var m = new DayCycleModel();
            Assert.AreEqual(75f, m.SunElevationDeg(0.5f), 1e-4f);
            Assert.AreEqual(-75f, m.SunElevationDeg(0f), 1e-4f);
            Assert.AreEqual(0f, m.SunElevationDeg(0.25f), 1e-3f);
            Assert.AreEqual(0f, m.SunElevationDeg(0.75f), 1e-3f);
        }

        [Test]
        public void NamedStatesFollowElevationThresholds()
        {
            var m = new DayCycleModel();
            Assert.AreEqual(DayState.Day, m.State(0.5f));
            Assert.AreEqual(DayState.Night, m.State(0f));
            Assert.AreEqual(DayState.Sunrise, m.State(0.26f));
            Assert.AreEqual(DayState.Sunset, m.State(0.74f));
            Assert.IsTrue(m.IsNight(0.02f));
            Assert.IsFalse(m.IsNight(0.5f));
            Assert.IsFalse(m.IsNight(0.26f));
        }

        [TestCase(TimeOfDayPresetCore.Day, DayState.Day)]
        [TestCase(TimeOfDayPresetCore.Sunset, DayState.Sunset)]
        [TestCase(TimeOfDayPresetCore.Night, DayState.Night)]
        [TestCase(TimeOfDayPresetCore.Sunrise, DayState.Sunrise)]
        public void PresetsLandInTheirState(TimeOfDayPresetCore preset, DayState expected)
        {
            var m = new DayCycleModel();
            m.SetPreset(preset);
            Assert.AreEqual(expected, m.State());
        }

        [Test]
        public void ClockAdvancesAtConfiguredRateAndWraps()
        {
            var m = new DayCycleModel { MinutesPerDay = 10f };
            m.SetTime(0.9f);
            for (int i = 0; i < 6000; i++) m.Step(0.01f);   // 60 s = 0.1 day
            Assert.AreEqual(0f, m.Time01, 1e-3f);
            m.MinutesPerDay = 0f;
            m.Step(100f);
            Assert.AreEqual(0f, m.Time01, 1e-3f, "frozen clock");
            m.SetTime(-0.25f);
            Assert.AreEqual(0.75f, m.Time01, 1e-6f);
        }

        [Test]
        public void NeonAndLightFactorsAreBoundedAndComplementary()
        {
            var m = new DayCycleModel();
            for (float t = 0f; t <= 1f; t += 0.005f)
            {
                float neon = m.NeonFactor(t), sun = m.SunStrength(t), moon = m.MoonStrength(t), glow = m.HorizonGlow(t);
                Assert.That(neon, Is.InRange(0f, 1f));
                Assert.That(sun, Is.InRange(0f, 1f));
                Assert.That(moon, Is.InRange(0f, 1f));
                Assert.That(glow, Is.InRange(0f, 1f));
                if (sun > 0.99f) Assert.Less(neon, 0.01f);
                if (moon > 0.99f) Assert.Greater(neon, 0.99f);
                Assert.LessOrEqual(sun * moon, 0.01f, "sun and moon are never both strong");
            }
            Assert.AreEqual(1f, m.NeonFactor(0f), 1e-6f);
            Assert.AreEqual(0f, m.NeonFactor(0.5f), 1e-6f);
            Assert.Greater(m.HorizonGlow(0.26f), 0.8f);
            Assert.Less(m.HorizonGlow(0.5f), 0.05f);
        }

        [Test]
        public void SunAzimuthSweepsAFullCircle()
        {
            var m = new DayCycleModel();
            Assert.AreEqual(90f, m.SunAzimuthDeg(0.25f), 1e-4f, "rises in the east");
            Assert.AreEqual(270f, m.SunAzimuthDeg(0.75f), 1e-4f, "sets in the west");
        }
    }

    public class WeatherModelTests
    {
        [Test]
        public void StartsClearAndDry()
        {
            var w = new WeatherModel(1);
            Assert.AreEqual(WeatherKindCore.Clear, w.Kind);
            Assert.AreEqual(0f, w.BaseRain);
            Assert.AreEqual(0f, w.Overcast01);
            Assert.IsFalse(w.InTransition);
        }

        [Test]
        public void TransitionToRainBuildsCloudsFirstThenRainWithinDuration()
        {
            var w = new WeatherModel(2) { AutoChange = false };
            w.SetKind(WeatherKindCore.Rain, 0.8f, false, 40f);
            float t = 0f;
            bool sawOvercastBeforeRain = false;
            while (t < 40f + 0.02f)
            {
                w.Step(0.01f, 0f);
                t += 0.01f;
                if (w.Overcast01 > 0.4f && w.BaseRain < 0.01f) sawOvercastBeforeRain = true;
                Assert.That(w.BaseRain, Is.InRange(0f, 0.8f));
                Assert.That(w.Overcast01, Is.InRange(0f, 1f));
            }
            Assert.IsTrue(sawOvercastBeforeRain);
            Assert.AreEqual(0.8f, w.BaseRain, 1e-3f);
            Assert.AreEqual(1f, w.Overcast01, 1e-3f);
            Assert.AreEqual(WeatherKindCore.Rain, w.Kind);
            Assert.IsFalse(w.InTransition);
        }

        [Test]
        public void ClearingStopsRainBeforeCloudsGo()
        {
            var w = new WeatherModel(3) { AutoChange = false };
            w.SetKind(WeatherKindCore.Rain, 1f, true);
            w.SetKind(WeatherKindCore.Clear, 0f, false, 30f);
            float rainEnded = -1f, t = 0f;
            while (t < 31f)
            {
                w.Step(0.01f, 0f); t += 0.01f;
                if (rainEnded < 0f && w.BaseRain <= 0f) rainEnded = t;
            }
            Assert.Greater(rainEnded, 0f);
            Assert.Less(rainEnded, 16f, "rain gone within the first half");
            Assert.AreEqual(0f, w.Overcast01, 1e-3f);
            Assert.AreEqual(WeatherKindCore.Clear, w.Kind);
        }

        [Test]
        public void ImmediateChangeSkipsTransition()
        {
            var w = new WeatherModel(4) { AutoChange = false };
            w.SetKind(WeatherKindCore.Overcast, 0f, true);
            Assert.AreEqual(WeatherKindCore.Overcast, w.Kind);
            Assert.AreEqual(1f, w.Overcast01);
            Assert.IsFalse(w.InTransition);
            w.SetKind(WeatherKindCore.Rain, 0.5f, true);
            Assert.AreEqual(0.5f, w.BaseRain);
        }

        [Test]
        public void AutoChangeIsDeterministicAndRainsMoreAtHighDifficulty()
        {
            float RainFraction(int seed, float difficulty)
            {
                var w = new WeatherModel(seed);
                int rainy = 0, total = 0;
                for (int i = 0; i < 360000; i++)   // one hour at 100 Hz
                {
                    w.Step(0.01f, difficulty);
                    if (i % 100 == 0) { total++; if (w.Kind == WeatherKindCore.Rain) rainy++; }
                    Assert.That(w.BaseRain, Is.InRange(0f, 1f));
                }
                return (float)rainy / total;
            }
            float a = RainFraction(10, 0f), b = RainFraction(10, 0f);
            Assert.AreEqual(a, b, 1e-6f, "deterministic");
            float easy = 0f, hard = 0f;
            for (int seed = 1; seed <= 4; seed++) { easy += RainFraction(seed, 0f); hard += RainFraction(seed, 1f); }
            Assert.Greater(hard, easy);
            Assert.Greater(easy, 0f, "it rains occasionally even at difficulty 0");
        }
    }

    public class SurfaceClassifierTests
    {
        [Test]
        public void LaneBoundariesArePaintedLines()
        {
            float lw = 3.6f;
            // Three lanes centred at 0: boundaries at -5.4, -1.8, 1.8, 5.4.
            Assert.IsTrue(SurfaceClassifier.IsOnPaintedLine(1.8f, 3, lw));
            Assert.IsTrue(SurfaceClassifier.IsOnPaintedLine(-5.4f + 0.05f, 3, lw));
            Assert.IsTrue(SurfaceClassifier.IsOnPaintedLine(5.4f, 3, lw));
            Assert.IsFalse(SurfaceClassifier.IsOnPaintedLine(0f, 3, lw));
            Assert.IsFalse(SurfaceClassifier.IsOnPaintedLine(1.8f + 0.2f, 3, lw));
            Assert.IsFalse(SurfaceClassifier.IsOnPaintedLine(6f, 3, lw), "off the carriageway");
            Assert.IsFalse(SurfaceClassifier.IsOnPaintedLine(0f, 0, lw));
        }

        [Test]
        public void LinesBetweenLanesArePaintOnlyWhereADashIs()
        {
            // The mesh paints 3 m dashes with 9 m gaps, phase locked to the global distance; the two edge lines are solid.
            const float lw = 3.6f;
            SurfaceType At(float lateral, float distance) => SurfaceClassifier.Classify(RoadSegmentKind.Straight, lateral, 3, lw, false, distance);
            Assert.AreEqual(SurfaceType.PaintedLine, At(1.8f, 120f + 1.5f), "on a dash");
            Assert.AreEqual(SurfaceType.Asphalt, At(1.8f, 120f + 7f), "in the gap");
            Assert.AreEqual(SurfaceType.PaintedLine, At(-1.8f, -12f + 2f), "phase holds behind the start");
            Assert.AreEqual(SurfaceType.Asphalt, At(-1.8f, -12f + 5f));
            Assert.AreEqual(SurfaceType.PaintedLine, At(5.4f, 120f + 7f), "edge lines are solid");
            Assert.AreEqual(SurfaceType.PaintedLine, At(-5.4f, 120f + 7f));
            Assert.AreEqual(SurfaceType.PaintedLine, At(1.8f, float.NaN), "no distance: every boundary counts");
            Assert.AreEqual(SurfaceType.Asphalt, At(0.4f, 120f + 1.5f), "beside the line");
            int painted = 0, samples = 0;
            for (float d = -600f; d < 600f; d += 0.1f, samples++) if (SurfaceClassifier.IsOnDash(d)) painted++;
            Assert.AreEqual(0.25f, painted / (float)samples, 0.01f, "a quarter of the line is paint");
            // Other profiles: no gap is a solid line, no dash is none.
            Assert.IsTrue(SurfaceClassifier.IsOnDash(7f, 3f, 0f));
            Assert.IsFalse(SurfaceClassifier.IsOnDash(1f, 0f, 9f));
            Assert.AreEqual(SurfaceType.PaintedLine, SurfaceClassifier.Classify(RoadSegmentKind.Straight, 1.8f, 3, lw, false, 127f, 8f, 4f));
        }

        [Test]
        public void KindsMapToSurfaceTypes()
        {
            Assert.AreEqual(SurfaceType.Asphalt, SurfaceClassifier.Classify(RoadSegmentKind.Straight, 0f, 3, 3.6f));
            Assert.AreEqual(SurfaceType.Asphalt, SurfaceClassifier.Classify(RoadSegmentKind.Tunnel, 0f, 3, 3.6f));
            Assert.AreEqual(SurfaceType.Concrete, SurfaceClassifier.Classify(RoadSegmentKind.Bridge, 0f, 3, 3.6f));
            Assert.AreEqual(SurfaceType.Concrete, SurfaceClassifier.Classify(RoadSegmentKind.Overpass, 1.8f + 0.5f, 2, 3.6f));
            Assert.AreEqual(SurfaceType.PaintedLine, SurfaceClassifier.Classify(RoadSegmentKind.Bridge, 0f, 2, 3.6f), "centre line of a two lane road is painted");
            Assert.AreEqual(SurfaceType.Concrete, SurfaceClassifier.Classify(RoadSegmentKind.Straight, 0f, 2, 3.6f, true));
        }

        [Test]
        public void DeckJointsAreMetalGratesAcrossTheWholeDeck()
        {
            float joint = SurfaceClassifier.DeckJointSpacingM * 2.5f;   // the third joint
            Assert.IsTrue(SurfaceClassifier.IsOnDeckJoint(joint));
            Assert.IsTrue(SurfaceClassifier.IsOnDeckJoint(joint + SurfaceClassifier.DeckJointHalfWidth * 0.9f));
            Assert.IsFalse(SurfaceClassifier.IsOnDeckJoint(joint + SurfaceClassifier.DeckJointHalfWidth * 1.5f));
            Assert.IsFalse(SurfaceClassifier.IsOnDeckJoint(SurfaceClassifier.DeckJointSpacingM * 2f), "between joints");
            Assert.IsFalse(SurfaceClassifier.IsOnDeckJoint(-3f), "negative distances wrap like positive ones");
            // On the joint: metal everywhere across the deck, even on the painted lines.
            Assert.AreEqual(SurfaceType.Metal, SurfaceClassifier.Classify(RoadSegmentKind.Bridge, 0f, 3, 3.6f, false, joint));
            Assert.AreEqual(SurfaceType.Metal, SurfaceClassifier.Classify(RoadSegmentKind.Overpass, 1.8f, 3, 3.6f, false, joint), "the grate covers the lane line");
            Assert.AreEqual(SurfaceType.Concrete, SurfaceClassifier.Classify(RoadSegmentKind.Bridge, 0f, 3, 3.6f, true, joint), "the shoulder stays concrete");
            // Off the joint: the usual deck surfaces; joints never appear on ordinary road.
            Assert.AreEqual(SurfaceType.Concrete, SurfaceClassifier.Classify(RoadSegmentKind.Bridge, 0f, 3, 3.6f, false, joint + 5f));
            Assert.AreEqual(SurfaceType.PaintedLine, SurfaceClassifier.Classify(RoadSegmentKind.Bridge, 1.8f, 3, 3.6f, false, joint + 13f), "a dash between two joints");
            Assert.AreEqual(SurfaceType.Asphalt, SurfaceClassifier.Classify(RoadSegmentKind.Straight, 0f, 3, 3.6f, false, joint));
            Assert.AreEqual(SurfaceType.Asphalt, SurfaceClassifier.Classify(RoadSegmentKind.Tunnel, 0f, 3, 3.6f, false, joint));
            Assert.AreEqual(SurfaceType.Concrete, SurfaceClassifier.Classify(RoadSegmentKind.Bridge, 0f, 3, 3.6f, false, float.NaN), "NaN ignores joints");
            // Joints are a small share of the deck: well under 5 % of its length.
            int metal = 0, samples = 0;
            for (float d = 0f; d < 1000f; d += 0.1f, samples++) if (SurfaceClassifier.IsOnDeckJoint(d)) metal++;
            Assert.Less(metal / (float)samples, 0.05f);
            Assert.Greater(metal, 0);
        }

        [Test]
        public void BuildCombinesBaseGripWeatherAndWetPaint()
        {
            var dry = SurfaceClassifier.Build(SurfaceType.Asphalt, 0f, 1f);
            Assert.AreEqual(1f, dry.GripMultiplier, 1e-6f);
            Assert.AreEqual(0f, dry.Wetness);
            var wet = SurfaceClassifier.Build(SurfaceType.Asphalt, 1f, 0.62f);
            Assert.AreEqual(0.62f, wet.GripMultiplier, 1e-6f);
            var paint = SurfaceClassifier.Build(SurfaceType.PaintedLine, 1f, 0.62f);
            Assert.AreEqual(0.85f * 0.65f * 0.62f, paint.GripMultiplier, 1e-5f, "design §6.6: a wet painted line is a 0.55 surface (0.85 · 0.65)");
            Assert.AreEqual(0.85f * 0.62f * (1f - SurfaceClassifier.WetPaintPenalty), paint.GripMultiplier, 1e-5f);
            Assert.Less(paint.GripMultiplier, wet.GripMultiplier);
            var halfWet = SurfaceClassifier.Build(SurfaceType.PaintedLine, 0.5f, 1f);
            Assert.AreEqual(0.85f * (1f - 0.5f * SurfaceClassifier.WetPaintPenalty), halfWet.GripMultiplier, 1e-5f, "the penalty scales with wetness");
            var grate = SurfaceClassifier.Build(SurfaceType.Metal, 0f, 1f);
            Assert.AreEqual(0.7f, grate.GripMultiplier, 1e-5f, "design §6.6: metal grate 0.7");
            var concrete = SurfaceClassifier.Build(SurfaceType.Concrete, 0.3f, 0.9f);
            Assert.AreEqual(0.95f * 0.9f, concrete.GripMultiplier, 1e-5f);
            Assert.Greater(concrete.Roughness, dry.Roughness);
            Assert.AreEqual(SurfaceType.Concrete, concrete.Type);
        }
    }
}

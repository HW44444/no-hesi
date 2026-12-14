using NoHesi.Core;
using NoHesi.Core.UI;
using NUnit.Framework;

namespace NoHesi.Tests.UI
{
    public class SettingsMathTests
    {
        [TestCase(GraphicsTier.Low, 6, 0)]
        [TestCase(GraphicsTier.Medium, 6, 2)]
        [TestCase(GraphicsTier.High, 6, 5)]
        [TestCase(GraphicsTier.Medium, 3, 1)]
        [TestCase(GraphicsTier.High, 1, 0)]
        [TestCase(GraphicsTier.High, 0, 0)]
        [TestCase(GraphicsTier.Ultra, 3, 2)]
        [TestCase(GraphicsTier.Ultra, 6, 5)]
        [TestCase(GraphicsTier.Ultra, 1, 0)]
        public void QualityLevel(GraphicsTier tier, int count, int expected) => Assert.AreEqual(expected, SettingsMath.QualityLevelFor(tier, count));

        [Test]
        public void QualityLevel_RoundTrips()
        {
            for (int count = 3; count <= 8; count++)
                foreach (GraphicsTier t in System.Enum.GetValues(typeof(GraphicsTier)))
                {
                    // Ultra shares the top quality level with High, so the level alone reads back as High.
                    var expected = t == GraphicsTier.Ultra ? GraphicsTier.High : t;
                    Assert.AreEqual(expected, SettingsMath.TierForQualityLevel(SettingsMath.QualityLevelFor(t, count), count), $"count {count} tier {t}");
                }
        }

        [Test]
        public void Snap()
        {
            Assert.AreEqual(0.8f, SettingsMath.Snap(0.78f, 0f, 1f, 0.05f), 1e-6f);
            Assert.AreEqual(1f, SettingsMath.Snap(1.4f, 0f, 1f, 0.05f), 1e-6f);
            Assert.AreEqual(0f, SettingsMath.Snap(-3f, 0f, 1f, 0.05f), 1e-6f);
            Assert.AreEqual(0.33f, SettingsMath.Snap(0.33f, 0f, 1f, 0f), 1e-6f);
        }

        [Test] public void Percent_And_Tenths() { Assert.AreEqual(80, SettingsMath.VolumePercent(0.8f)); Assert.AreEqual(13, SettingsMath.SensitivityTenths(1.25f)); Assert.AreEqual(1, SettingsMath.SensitivityTenths(0f)); Assert.AreEqual(30, SettingsMath.SensitivityTenths(9f)); }

        [Test]
        public void Cycles()
        {
            Assert.AreEqual(CameraMode.FirstPerson, SettingsMath.NextCameraMode(CameraMode.ThirdPerson));
            Assert.AreEqual(CameraMode.ThirdPerson, SettingsMath.NextCameraMode(CameraMode.FirstPerson));
            Assert.AreEqual(GraphicsTier.Ultra, SettingsMath.NextGraphicsTier(SettingsMath.NextGraphicsTier(SettingsMath.NextGraphicsTier(GraphicsTier.Low))));
            Assert.AreEqual(GraphicsTier.Low, SettingsMath.NextGraphicsTier(GraphicsTier.Ultra), "the cycle wraps after Ultra");
            Assert.AreEqual("Ultra", SettingsMath.GraphicsTierLabel(GraphicsTier.Ultra));
            var q = RainQuality.MatchPreset;
            for (int i = 0; i < 5; i++) q = SettingsMath.NextRainQuality(q);
            Assert.AreEqual(RainQuality.MatchPreset, q, "five steps cycle the rain quality");
            Assert.AreEqual(RainQuality.Low, SettingsMath.NextRainQuality(RainQuality.MatchPreset));
            Assert.AreEqual("Match preset", SettingsMath.RainQualityLabel(RainQuality.MatchPreset));
            Assert.AreEqual("High", SettingsMath.RainQualityLabel(RainQuality.High));
            Assert.AreEqual("On", SettingsMath.OnOffLabel(true));
            Assert.AreEqual(SpeedUnit.Mph, SettingsMath.NextUnit(SpeedUnit.Kmh));
            Assert.AreEqual("Helmet cam", SettingsMath.CameraModeLabel(CameraMode.FirstPerson));
            Assert.AreEqual("High", SettingsMath.GraphicsTierLabel(GraphicsTier.High));
            Assert.AreEqual("MPH / miles", SettingsMath.UnitsLabel(SpeedUnit.Mph));
        }

        [Test]
        public void Resolution_CyclesThroughTheListAndBackToNative()
        {
            int[] w = { 1280, 1920, 2560 }, h = { 720, 1080, 1440 };
            Assert.AreEqual(0, SettingsMath.NextResolutionIndex(w, h, 0, 0), "native → first entry");
            Assert.AreEqual(1, SettingsMath.NextResolutionIndex(w, h, 1280, 720));
            Assert.AreEqual(2, SettingsMath.NextResolutionIndex(w, h, 1920, 1080));
            Assert.AreEqual(-1, SettingsMath.NextResolutionIndex(w, h, 2560, 1440), "last entry → native");
            Assert.AreEqual(0, SettingsMath.NextResolutionIndex(w, h, 800, 600), "an unlisted size restarts at the first entry");
            Assert.AreEqual(-1, SettingsMath.NextResolutionIndex(new int[0], new int[0], 1920, 1080));
            Assert.AreEqual(-1, SettingsMath.NextResolutionIndex(null, h, 1920, 1080));
            Assert.AreEqual("Native", SettingsMath.ResolutionLabel(0, 0));
            Assert.AreEqual("1920 × 1080", SettingsMath.ResolutionLabel(1920, 1080));
        }

        [Test]
        public void RainTier_FollowsThePresetUnlessPinned()
        {
            var s = new GameSettingsData { graphicsTier = GraphicsTier.Ultra };
            Assert.AreEqual(GraphicsTier.Ultra, s.EffectiveRainTier);
            s.rainQuality = RainQuality.Low;
            Assert.AreEqual(GraphicsTier.Low, s.EffectiveRainTier);
            s.rainQuality = RainQuality.Medium; Assert.AreEqual(GraphicsTier.Medium, s.EffectiveRainTier);
            s.rainQuality = RainQuality.High; Assert.AreEqual(GraphicsTier.High, s.EffectiveRainTier);
            s.rainQuality = RainQuality.Ultra; s.graphicsTier = GraphicsTier.Low;
            Assert.AreEqual(GraphicsTier.Ultra, s.EffectiveRainTier);
        }
    }
}

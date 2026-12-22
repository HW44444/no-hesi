using NoHesi.Core;
using NoHesi.Core.UI;
using NUnit.Framework;

namespace NoHesi.Tests.UI
{
    public class SettingsMathTests
    {
        [TestCase(GraphicsTier.Low, 6, 0)]
        [TestCase(GraphicsTier.Medium, 6, 2)]
        [TestCase(GraphicsTier.High, 6, 4)]
        [TestCase(GraphicsTier.Low, 4, 0)]
        [TestCase(GraphicsTier.Medium, 4, 1)]
        [TestCase(GraphicsTier.High, 4, 2)]
        [TestCase(GraphicsTier.Ultra, 4, 3)]
        [TestCase(GraphicsTier.High, 3, 2)]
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
                    // With three levels Ultra shares the last one with High, which is what it reads back as.
                    var expected = t == GraphicsTier.Ultra && count < 4 ? GraphicsTier.High : t;
                    Assert.AreEqual(expected, SettingsMath.TierForQualityLevel(SettingsMath.QualityLevelFor(t, count), count), $"count {count} tier {t}");
                }
        }

        /// <summary>The value of a field in each level of ProjectSettings/QualitySettings.asset, in order.</summary>
        static System.Collections.Generic.List<string> QualityValues(string field)
        {
            var values = new System.Collections.Generic.List<string>();
            foreach (var line in System.IO.File.ReadAllLines(System.IO.Path.Combine(ProjectRoot(), "ProjectSettings", "QualitySettings.asset")))
                if (line.StartsWith("    " + field + ":")) values.Add(line.Substring(field.Length + 5).Trim());
            return values;
        }

        static string ProjectRoot()
        {
            foreach (var start in new[] { System.IO.Directory.GetCurrentDirectory(), TestContext.CurrentContext.TestDirectory })
                for (var dir = new System.IO.DirectoryInfo(start); dir != null; dir = dir.Parent)
                    if (System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "ProjectSettings", "QualitySettings.asset"))) return dir.FullName;
            Assert.Fail("project root not found");
            return null;
        }

        [Test]
        public void EveryPreset_HasAQualityLevelAndPipelineAssetOfItsOwn_AndEachStepUpDrawsMore()
        {
            var names = QualityValues("name");
            CollectionAssert.AreEqual(System.Enum.GetNames(typeof(GraphicsTier)), names);
            foreach (GraphicsTier t in System.Enum.GetValues(typeof(GraphicsTier))) Assert.AreEqual(t.ToString(), names[SettingsMath.QualityLevelFor(t, names.Count)]);
            var pipelines = QualityValues("customRenderPipeline");
            Assert.AreEqual(names.Count, pipelines.Count);
            CollectionAssert.AllItemsAreUnique(pipelines);
            float lod = 0f, shadows = 0f;
            for (int i = 0; i < names.Count; i++)
            {
                string settings = System.IO.Path.Combine(ProjectRoot(), "Assets", "Settings");
                string meta = System.IO.File.ReadAllText(System.IO.Path.Combine(settings, "URP-" + names[i] + ".asset.meta"));
                string guid = System.Text.RegularExpressions.Regex.Match(meta, "guid: ([0-9a-f]{32})").Groups[1].Value;
                StringAssert.Contains(guid, pipelines[i], names[i] + " uses its own pipeline asset");
                string asset = System.IO.File.ReadAllText(System.IO.Path.Combine(settings, "URP-" + names[i] + ".asset"));
                StringAssert.Contains("m_Name: URP-" + names[i] + "\n", asset.Replace("\r", ""));
                float Number(string text) => float.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
                float distance = Number(System.Text.RegularExpressions.Regex.Match(asset, "m_ShadowDistance: ([0-9.]+)").Groups[1].Value);
                Assert.Greater(distance, shadows, names[i] + ": shadow distance");
                Assert.AreEqual(distance, Number(QualityValues("shadowDistance")[i]), 1e-3f, names[i] + ": the level and its pipeline asset agree");
                Assert.Greater(Number(QualityValues("lodBias")[i]), lod, names[i] + ": LOD bias");
                shadows = distance; lod = Number(QualityValues("lodBias")[i]);
            }
            Assert.AreEqual(200f, shadows, 1e-3f, "design §15: up to 200 m on Ultra");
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

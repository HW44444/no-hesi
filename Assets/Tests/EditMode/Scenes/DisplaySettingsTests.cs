using NoHesi.Core;
using NoHesi.Core.Scenes;
using NUnit.Framework;

namespace NoHesi.Tests.Scenes
{
    public class DisplaySettingsTests
    {
        [TestCase(GraphicsTier.Low, 3, 0)]
        [TestCase(GraphicsTier.Medium, 3, 1)]
        [TestCase(GraphicsTier.High, 3, 2)]
        [TestCase(GraphicsTier.High, 6, 5)]
        [TestCase(GraphicsTier.Medium, 1, 0)]
        public void QualityLevel_FollowsTheTier(GraphicsTier tier, int count, int expected)
        {
            var plan = DisplaySettings.Resolve(new GameSettingsData { graphicsTier = tier }, count);
            Assert.AreEqual(expected, plan.QualityLevel);
        }

        [Test]
        public void VSync_DisablesTheFrameCap()
        {
            var plan = DisplaySettings.Resolve(new GameSettingsData { vsync = true, targetFrameRate = 120 }, 3);
            Assert.AreEqual(1, plan.VSyncCount);
            Assert.AreEqual(-1, plan.TargetFrameRate);
        }

        [Test]
        public void NoVSync_UsesTheFrameCap_OrUnlimited()
        {
            Assert.AreEqual(144, DisplaySettings.Resolve(new GameSettingsData { vsync = false, targetFrameRate = 144 }, 3).TargetFrameRate);
            Assert.AreEqual(0, DisplaySettings.Resolve(new GameSettingsData { vsync = false, targetFrameRate = 144 }, 3).VSyncCount);
            Assert.AreEqual(-1, DisplaySettings.Resolve(new GameSettingsData { vsync = false, targetFrameRate = 0 }, 3).TargetFrameRate);
        }

        [Test]
        public void MotionBlur_IsOffOnLowTier_OrWhenDisabled()
        {
            Assert.IsFalse(DisplaySettings.Resolve(new GameSettingsData { motionBlur = true, graphicsTier = GraphicsTier.Low }, 3).MotionBlur);
            Assert.IsFalse(DisplaySettings.Resolve(new GameSettingsData { motionBlur = false, graphicsTier = GraphicsTier.High }, 3).MotionBlur);
            Assert.IsTrue(DisplaySettings.Resolve(new GameSettingsData { motionBlur = true, graphicsTier = GraphicsTier.Medium }, 3).MotionBlur);
        }

        [Test]
        public void NullSettings_UseDefaults_AndVolumeIsClamped()
        {
            var plan = DisplaySettings.Resolve(null, 3);
            Assert.AreEqual(1, plan.QualityLevel);
            Assert.AreEqual(1, plan.VSyncCount);
            Assert.AreEqual(0.8f, plan.MasterVolume, 1e-6f);
            Assert.AreEqual(1f, DisplaySettings.Resolve(new GameSettingsData { masterVolume = 7f }, 3).MasterVolume);
            Assert.AreEqual(0f, DisplaySettings.Resolve(new GameSettingsData { masterVolume = -1f }, 3).MasterVolume);
        }
    }
}

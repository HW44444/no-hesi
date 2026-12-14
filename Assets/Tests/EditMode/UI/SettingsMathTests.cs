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
        public void QualityLevel(GraphicsTier tier, int count, int expected) => Assert.AreEqual(expected, SettingsMath.QualityLevelFor(tier, count));

        [Test]
        public void QualityLevel_RoundTrips()
        {
            for (int count = 3; count <= 8; count++)
                foreach (GraphicsTier t in System.Enum.GetValues(typeof(GraphicsTier)))
                    Assert.AreEqual(t, SettingsMath.TierForQualityLevel(SettingsMath.QualityLevelFor(t, count), count), $"count {count} tier {t}");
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
            Assert.AreEqual(GraphicsTier.Low, SettingsMath.NextGraphicsTier(SettingsMath.NextGraphicsTier(SettingsMath.NextGraphicsTier(GraphicsTier.Low))));
            Assert.AreEqual(SpeedUnit.Mph, SettingsMath.NextUnit(SpeedUnit.Kmh));
            Assert.AreEqual("Helmet cam", SettingsMath.CameraModeLabel(CameraMode.FirstPerson));
            Assert.AreEqual("High", SettingsMath.GraphicsTierLabel(GraphicsTier.High));
            Assert.AreEqual("MPH / miles", SettingsMath.UnitsLabel(SpeedUnit.Mph));
        }
    }
}

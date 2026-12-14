using NoHesi.Core.UI;
using NUnit.Framework;

namespace NoHesi.Tests.UI
{
    public class PoliceWarningModelTests
    {
        [Test]
        public void Hidden_WhenNoThreatAndFast()
        {
            var s = PoliceWarningModel.Evaluate(0f, false, true, 1f);
            Assert.IsFalse(s.Visible); Assert.IsFalse(s.ShowTag); Assert.IsFalse(s.ShowSpeedUp); Assert.IsFalse(s.DigitsAmber); Assert.AreEqual(0f, s.BorderAlpha); Assert.AreEqual(0f, s.ThreatBar);
        }

        [Test]
        public void SpeedUp_OnlyWhileMinimumEnforced()
        {
            Assert.IsTrue(PoliceWarningModel.Evaluate(0f, true, true, 0f).ShowSpeedUp);
            Assert.IsFalse(PoliceWarningModel.Evaluate(0f, true, false, 0f).ShowSpeedUp);
            Assert.IsTrue(PoliceWarningModel.Evaluate(0f, true, true, 0f).Visible);
            Assert.IsTrue(PoliceWarningModel.Evaluate(0f, true, true, 0f).DigitsAmber);
        }

        [TestCase(0.3f, false, false)]
        [TestCase(0.41f, true, false)]
        [TestCase(0.69f, true, false)]
        [TestCase(0.71f, true, true)]
        [TestCase(1f, true, true)]
        public void Tiers(float threat, bool tag, bool strobe)
        {
            var s = PoliceWarningModel.Evaluate(threat, false, true, 0.3f);
            Assert.AreEqual(tag, s.ShowTag);
            Assert.AreEqual(strobe, s.StrobeActive);
            Assert.IsTrue(s.Visible);
            Assert.AreEqual(threat, s.ThreatBar, 1e-6f);
        }

        [Test]
        public void Threat_ClampedAndNaNSafe()
        {
            Assert.AreEqual(1f, PoliceWarningModel.Evaluate(5f, false, true, 0f).ThreatBar);
            Assert.AreEqual(0f, PoliceWarningModel.Evaluate(-1f, false, true, 0f).ThreatBar);
            Assert.AreEqual(0f, PoliceWarningModel.Evaluate(float.NaN, false, true, 0f).ThreatBar);
        }

        [Test]
        public void BorderAlpha_BoundedAndPulses()
        {
            float min = 1f, max = 0f;
            for (float t = 0f; t < 10f; t += 0.01f)
            {
                var s = PoliceWarningModel.Evaluate(0.5f, false, true, t);
                Assert.GreaterOrEqual(s.BorderAlpha, 0f); Assert.LessOrEqual(s.BorderAlpha, 1f);
                Assert.GreaterOrEqual(s.Pulse01, 0f); Assert.LessOrEqual(s.Pulse01, 1f);
                if (s.BorderAlpha < min) min = s.BorderAlpha;
                if (s.BorderAlpha > max) max = s.BorderAlpha;
            }
            Assert.Greater(max - min, 0.1f);
        }

        [Test]
        public void Strobe_Alternates()
        {
            int blue = 0, red = 0;
            for (int i = 0; i < 400; i++)
            {
                var s = PoliceWarningModel.Evaluate(0.9f, false, true, i * 0.01f, strobeHz: 4f);
                if (s.StrobeBlue) blue++; else red++;
            }
            Assert.AreEqual(200, blue, 8); Assert.AreEqual(200, red, 8);
            Assert.AreNotEqual(PoliceWarningModel.Evaluate(0.9f, false, true, 0.01f, strobeHz: 4f).BorderAlpha, PoliceWarningModel.Evaluate(0.9f, false, true, 0.2f, strobeHz: 4f).BorderAlpha);
        }
    }
}

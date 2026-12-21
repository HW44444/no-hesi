using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Wheelie
{
    public class TankSlapperRuleTests
    {
        static readonly TankSlapperRule.Settings S = TankSlapperRule.Settings.Default;

        [Test]
        public void Defaults_FollowTheDesign()
        {
            Assert.AreEqual(0.3f, S.JitterS, 1e-6f, "design §7.4: 0.3 s of steer oscillation");
            Assert.AreEqual(0.3f, S.StoppedSpeedFraction, 1e-6f);
            Assert.AreEqual(5f, S.MinGroundSpeedMs, 1e-6f);
        }

        [Test]
        public void AStoppedFrontWheel_AtSpeed_ShakesTheBars()
        {
            Assert.IsTrue(TankSlapperRule.IsFrontWheelStopped(0f, 30f, S), "front brake held in the air: the wheel is stopped");
            Assert.AreEqual(0.3f, TankSlapperRule.JitterS(0f, 30f, S), 1e-6f);
            Assert.IsTrue(TankSlapperRule.IsFrontWheelStopped(8.9f, 30f, S), "below 30 % of the ground speed");
            Assert.IsTrue(TankSlapperRule.IsFrontWheelStopped(-5f, 30f, S), "direction does not matter");
            Assert.IsTrue(TankSlapperRule.IsFrontWheelStopped(0f, -30f, S));
        }

        [Test]
        public void ASpinningFrontWheel_OrALowSpeed_DoesNot()
        {
            Assert.IsFalse(TankSlapperRule.IsFrontWheelStopped(30f, 30f, S), "a short wheelie: the wheel still turns at road speed");
            Assert.IsFalse(TankSlapperRule.IsFrontWheelStopped(9.1f, 30f, S), "just above 30 %");
            Assert.AreEqual(0f, TankSlapperRule.JitterS(20f, 30f, S), 1e-9f);
            Assert.IsFalse(TankSlapperRule.IsFrontWheelStopped(0f, 4.9f, S), "walking pace: nothing for the tyre to catch up with");
            Assert.IsTrue(TankSlapperRule.IsFrontWheelStopped(0f, 5f, S));
        }

        [Test]
        public void CustomSettings_AreHonoured_AndClamped()
        {
            var s = new TankSlapperRule.Settings { StoppedSpeedFraction = 0.8f, MinGroundSpeedMs = 0f, JitterS = 0.5f };
            Assert.IsTrue(TankSlapperRule.IsFrontWheelStopped(7f, 10f, s));
            Assert.IsFalse(TankSlapperRule.IsFrontWheelStopped(9f, 10f, s));
            Assert.AreEqual(0.5f, TankSlapperRule.JitterS(1f, 10f, s), 1e-6f);
            s.StoppedSpeedFraction = 0f;
            Assert.IsFalse(TankSlapperRule.IsFrontWheelStopped(0f, 10f, s), "a zero fraction switches the rule off");
            s.StoppedSpeedFraction = 5f; s.JitterS = -1f;
            Assert.IsFalse(TankSlapperRule.IsFrontWheelStopped(10f, 10f, s), "the fraction is clamped to 1: a wheel at road speed is never 'stopped'");
            Assert.AreEqual(0f, TankSlapperRule.JitterS(0f, 10f, s), 1e-9f, "a negative duration is no shake");
        }
    }
}

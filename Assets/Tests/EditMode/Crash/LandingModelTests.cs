using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Crash
{
    /// <summary>Design §7.6: Clean / Hard / Slam landings, their effects and the landing crashes.</summary>
    public class LandingModelTests
    {
        const float Dt = 0.01f;

        static LandingModel.Input Air(float pitch, float rate, float lean = 0f, float steer = 0f) => new LandingModel.Input
        {
            FrontGrounded = false, PitchDeg = pitch, PitchRateDegS = rate, LeanDeg = lean, SteerDeg = steer, SuspensionFront01 = 0f,
        };

        static LandingModel.Input Ground(float rate, float lean = 0f, float steer = 0f, float compression = 0.35f) => new LandingModel.Input
        {
            FrontGrounded = true, PitchDeg = 0.5f, PitchRateDegS = rate, LeanDeg = lean, SteerDeg = steer, SuspensionFront01 = compression,
        };

        /// <summary>Holds a wheelie for 0.5 s coming down at 'rate' and returns the verdict of the touchdown step.</summary>
        static LandingModel.Output Land(LandingModel m, float noseDownRate, float lean = 0f, float steer = 0f, float compression = 0.35f)
        {
            for (int n = 0; n < 50; n++)
            {
                var o = m.Step(Air(30f, -noseDownRate, lean, steer), Dt);
                Assert.AreEqual(LandingQuality.None, o.Quality, "no verdict while the wheel is up");
            }
            return m.Step(Ground(-noseDownRate, lean, steer, compression), Dt);
        }

        /// <summary>Runs the compression window out with a constant compression and returns the first verdict it produces.</summary>
        static LandingModel.Output Window(LandingModel m, float compression, float lean = 0f, float steer = 0f)
        {
            var result = default(LandingModel.Output);
            for (int n = 0; n < 20; n++)
            {
                var o = m.Step(Ground(-5f, lean, steer, compression), Dt);
                if (o.Quality != LandingQuality.None) { Assert.AreEqual(LandingQuality.None, result.Quality, "one upgrade at most"); result = o; }
            }
            Assert.IsFalse(m.Watching, "the window has closed");
            return result;
        }

        [TestCase(0f, LandingQuality.Clean)]
        [TestCase(59f, LandingQuality.Clean)]
        [TestCase(60f, LandingQuality.Hard)]
        [TestCase(140f, LandingQuality.Hard)]
        [TestCase(141f, LandingQuality.Slam)]
        [TestCase(300f, LandingQuality.Slam)]
        public void PitchRateBands_MatchTheDesignTable(float noseDownRate, LandingQuality expected)
        {
            var m = new LandingModel();
            Assert.AreEqual(expected, m.QualityFromRate(noseDownRate));
            Assert.AreEqual(expected, Land(m, noseDownRate).Quality);
            Assert.AreEqual(noseDownRate, m.LastTouchdownRateDegS, 1e-4f);
        }

        [TestCase(0.5f, LandingQuality.Clean)]
        [TestCase(0.69f, LandingQuality.Clean)]
        [TestCase(0.7f, LandingQuality.Hard)]
        [TestCase(0.94f, LandingQuality.Hard)]
        [TestCase(0.95f, LandingQuality.Slam)]
        [TestCase(1f, LandingQuality.Slam)]
        public void CompressionBands_MatchTheDesignTable(float compression, LandingQuality expected)
        {
            Assert.AreEqual(expected, new LandingModel().QualityFromCompression(compression));
        }

        [Test]
        public void Effects_HardIsTwoTenthsAndASmallLoss_SlamIsHalfASecondAndEightPercent()
        {
            var m = new LandingModel();
            var clean = Land(m, 20f);
            Assert.AreEqual(0f, clean.JitterS, 1e-6f);
            Assert.AreEqual(0f, clean.SpeedLossFraction, 1e-6f);
            Assert.IsFalse(clean.Washout);

            m.Reset();
            var hard = Land(m, 100f);
            Assert.AreEqual(0.2f, hard.JitterS, 1e-6f);
            Assert.Greater(hard.SpeedLossFraction, 0f, "a small speed loss");
            Assert.Less(hard.SpeedLossFraction, 0.08f);
            Assert.IsFalse(hard.Washout, "upright and straight");

            m.Reset();
            var slam = Land(m, 180f);
            Assert.AreEqual(0.5f, slam.JitterS, 1e-6f);
            Assert.AreEqual(0.08f, slam.SpeedLossFraction, 1e-6f);
            Assert.IsFalse(slam.Washout, "a straight Slam is survivable");
        }

        [Test]
        public void LeanedPastTwenty_AboveSixtyDegPerSecond_IsACrash_BelowItIsNot()
        {
            var m = new LandingModel();
            Assert.IsTrue(Land(m, 61f, lean: 21f).Washout, "leaned 21° at 61°/s: the front washes out");
            m.Reset();
            Assert.IsTrue(Land(m, 100f, lean: -30f).Washout, "either side");
            m.Reset();
            Assert.IsFalse(Land(m, 100f, lean: 19f).Washout, "19° is inside the limit");
            m.Reset();
            Assert.IsFalse(Land(m, 50f, lean: 35f).Washout, "set down gently it holds even leaned over");
        }

        [Test]
        public void Slam_CrashesWithLeanPastTwenty_OrSteerPastEight()
        {
            var m = new LandingModel();
            Assert.IsTrue(Land(m, 150f, lean: 30f).Washout, "150°/s leaned 30°");
            m.Reset();
            Assert.IsTrue(Land(m, 150f, steer: 9f).Washout, "bars turned 9°");
            m.Reset();
            Assert.IsTrue(Land(m, 150f, steer: -9f).Washout);
            m.Reset();
            Assert.IsFalse(Land(m, 150f, steer: 7f).Washout, "7° of steer is inside the limit");
            m.Reset();
            Assert.IsFalse(Land(m, 100f, steer: 15f).Washout, "the steer rule is for Slams only");
        }

        [Test]
        public void BottomingTheFork_UpgradesAGentleTouchdownToASlam_WithOnlyTheExtraLoss()
        {
            var m = new LandingModel();
            var first = Land(m, 100f);
            Assert.AreEqual(LandingQuality.Hard, first.Quality);
            Assert.IsTrue(m.Watching);
            var upgrade = Window(m, 0.97f);
            Assert.AreEqual(LandingQuality.Slam, upgrade.Quality, "bottomed within 0.1 s");
            Assert.AreEqual(0.5f, upgrade.JitterS, 1e-6f);
            Assert.AreEqual(0.08f, first.SpeedLossFraction + upgrade.SpeedLossFraction, 1e-6f, "8 % in total, not 8 % on top of the Hard loss");
            Assert.AreEqual(LandingQuality.Slam, m.LastQuality);
            Assert.AreEqual(0.97f, m.LastPeakCompression01, 1e-6f);
        }

        [Test]
        public void CompressionUpgrade_ToSlam_CrashesWhenTheTouchdownWasLeanedOrSteered()
        {
            var m = new LandingModel();
            var first = Land(m, 40f, lean: 25f);
            Assert.AreEqual(LandingQuality.Clean, first.Quality);
            Assert.IsFalse(first.Washout, "gentle by rate");
            Assert.IsTrue(Window(m, 1f, lean: 25f).Washout, "but the fork bottomed: a Slam leaned 25°");

            m.Reset();
            Land(m, 40f, steer: 10f);
            Assert.IsTrue(Window(m, 1f).Washout, "the steer at touchdown is what counts");

            m.Reset();
            Land(m, 40f);
            var straight = Window(m, 1f);
            Assert.AreEqual(LandingQuality.Slam, straight.Quality);
            Assert.IsFalse(straight.Washout);
        }

        [Test]
        public void NoUpgrade_WhenTheCompressionStaysInTheSameBand()
        {
            var m = new LandingModel();
            Assert.AreEqual(LandingQuality.Hard, Land(m, 100f).Quality);
            Assert.AreEqual(LandingQuality.None, Window(m, 0.8f).Quality, "Hard by rate and Hard by compression: nothing new");
            Assert.AreEqual(LandingQuality.Hard, m.LastQuality);

            m.Reset();
            Assert.AreEqual(LandingQuality.Clean, Land(m, 10f).Quality);
            Assert.AreEqual(LandingQuality.None, Window(m, 0.5f).Quality);
            Assert.AreEqual(LandingQuality.Clean, m.LastQuality);
        }

        [Test]
        public void ShortHops_AndFlatSkips_AreNotLandings()
        {
            var m = new LandingModel();
            for (int n = 0; n < 5; n++) m.Step(Air(20f, -200f), Dt);                 // 0.05 s in the air
            Assert.AreEqual(LandingQuality.None, m.Step(Ground(-200f, lean: 40f), Dt).Quality, "too short to be a wheelie");

            m.Reset();
            for (int n = 0; n < 50; n++) m.Step(Air(2f, -200f), Dt);                 // long but flat: the front skipping over a crest
            var o = m.Step(Ground(-200f, lean: 40f), Dt);
            Assert.AreEqual(LandingQuality.None, o.Quality, "the nose never came up");
            Assert.IsFalse(o.Washout);
        }

        [Test]
        public void TheRateJustBeforeContact_IsTheLandingRate()
        {
            // On the first grounded step the tyre has already slowed the rotation; the landing is graded by the rate it
            // arrived with.
            var m = new LandingModel();
            for (int n = 0; n < 50; n++) m.Step(Air(30f, -160f), Dt);
            var o = m.Step(Ground(-20f), Dt);
            Assert.AreEqual(LandingQuality.Slam, o.Quality);
            Assert.AreEqual(160f, m.LastTouchdownRateDegS, 1e-4f);
        }

        [Test]
        public void LiftingAgainInsideTheWindow_CancelsTheUpgrade_AndTheNextLandingIsJudgedAfresh()
        {
            var m = new LandingModel();
            Assert.AreEqual(LandingQuality.Hard, Land(m, 100f).Quality);
            m.Step(Ground(-5f, compression: 0.5f), Dt);
            Assert.IsTrue(m.Watching);
            for (int n = 0; n < 30; n++) m.Step(Air(15f, -30f), Dt);                 // bounced back up
            Assert.IsFalse(m.Watching);
            var again = m.Step(Ground(-30f, compression: 1f), Dt);
            Assert.AreEqual(LandingQuality.Clean, again.Quality, "the second touchdown is gentle by rate");
            Assert.AreEqual(LandingQuality.Slam, Window(m, 1f).Quality, "and its own window upgrades it");
        }

        [Test]
        public void CustomSettings_AndReset()
        {
            var cfg = LandingModel.Settings.Default;
            cfg.HardRateDegS = 30f; cfg.SlamRateDegS = 80f; cfg.CrashLeanDeg = 10f; cfg.SlamSpeedLoss = 0.2f; cfg.SlamJitterS = 1f;
            var m = new LandingModel(cfg);
            var o = Land(m, 90f, lean: 5f);
            Assert.AreEqual(LandingQuality.Slam, o.Quality);
            Assert.AreEqual(1f, o.JitterS, 1e-6f);
            Assert.AreEqual(0.2f, o.SpeedLossFraction, 1e-6f);
            Assert.IsFalse(o.Washout);
            m.Reset();
            Assert.AreEqual(LandingQuality.None, m.LastQuality);
            Assert.AreEqual(0f, m.LastTouchdownRateDegS, 1e-6f);
            Assert.IsTrue(Land(m, 40f, lean: 12f).Washout, "custom lean limit and hard rate");
            m.Reset();
            Assert.AreEqual(LandingQuality.None, m.Step(Ground(-300f, lean: 50f), Dt).Quality, "after a reset the wheel counts as down: no phantom landing");
        }
    }
}

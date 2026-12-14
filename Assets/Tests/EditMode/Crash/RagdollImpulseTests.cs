using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Crash
{
    public class RagdollImpulseTests
    {
        static readonly PhysicsVec3 F = new PhysicsVec3(0f, 0f, 1f);
        static readonly PhysicsVec3 U = new PhysicsVec3(0f, 1f, 0f);
        static readonly PhysicsVec3 R = new PhysicsVec3(1f, 0f, 0f);

        static RagdollLaunch Launch(CrashCause cause, float sev, float speed = 30f, float lean = 0f)
            => CrashSeverity.RagdollImpulse(sev, F * speed, F, U, R, lean, cause);

        [Test]
        public void LowSide_SlidesAlongTheVelocity_Low_IntoTheLean()
        {
            var l = Launch(CrashCause.LowSide, 0.5f, 30f, 45f);
            Assert.Greater(CrashVec.Dot(l.Velocity, F), 20f, "keeps most of the speed");
            Assert.Less(CrashVec.Dot(l.Velocity, U), 1.5f, "stays low");
            Assert.Greater(CrashVec.Dot(l.Velocity, R), 0f, "drifts to the right (into a right lean)");
            var left = Launch(CrashCause.LowSide, 0.5f, 30f, -45f);
            Assert.Less(CrashVec.Dot(left.Velocity, R), 0f, "drifts to the left for a left lean");
            Assert.AreEqual(CrashVec.Dot(l.AngularVelocity, F), -CrashVec.Dot(left.AngularVelocity, F), 1e-5f, "rolls into the lean side");
        }

        [Test]
        public void HighSide_FlungUpForwardAndOutward()
        {
            var l = Launch(CrashCause.HighSide, 0.6f, 25f, 40f);
            Assert.Greater(CrashVec.Dot(l.Velocity, U), 4f, "well up");
            Assert.Greater(CrashVec.Dot(l.Velocity, F), 25f, "faster than the bike forward");
            Assert.Less(CrashVec.Dot(l.Velocity, R), 0f, "to the outside of a right-hand corner");
            Assert.Greater(l.AngularVelocity.Magnitude, 5f, "tumbles");
            Assert.Greater(CrashVec.Dot(l.Velocity, U), CrashVec.Dot(Launch(CrashCause.LowSide, 0.6f, 25f, 40f).Velocity, U), "a high-side throws higher than a low-side");
        }

        [Test]
        public void Collision_OverTheBars_ScaledBySeverity()
        {
            var mild = Launch(CrashCause.Collision, 0.2f, 30f);
            var severe = Launch(CrashCause.Collision, 0.9f, 30f);
            Assert.Greater(CrashVec.Dot(mild.Velocity, F), 0f, "the rider keeps going forward");
            Assert.Less(CrashVec.Dot(mild.Velocity, F), 30f, "but slower than the bike was");
            Assert.Greater(CrashVec.Dot(severe.Velocity, F), CrashVec.Dot(mild.Velocity, F));
            Assert.Greater(CrashVec.Dot(severe.Velocity, U), CrashVec.Dot(mild.Velocity, U));
            Assert.Greater(CrashVec.Dot(severe.AngularVelocity, R), 0f, "tumbles forward over the bars");
            Assert.Greater(CrashVec.Dot(severe.AngularVelocity, R), CrashVec.Dot(mild.AngularVelocity, R));
        }

        [Test]
        public void LoopOut_FallsOffTheBack_Downwards()
        {
            var l = Launch(CrashCause.LoopOut, 0.7f, 15f);
            Assert.Less(CrashVec.Dot(l.Velocity, F), 15f, "falls behind the bike");
            Assert.LessOrEqual(CrashVec.Dot(l.Velocity, U), 0f, "down, not up");
            Assert.Less(CrashVec.Dot(l.AngularVelocity, R), 0f, "tumbles backwards");
            Assert.Greater(CrashVec.Dot(l.Velocity, F), 0f, "still moving forward with the bike's momentum at 15 m/s");
        }

        [Test]
        public void Fall_GoesWithTheLean()
        {
            var right = Launch(CrashCause.Fall, 0.2f, 3f, 75f);
            var left = Launch(CrashCause.Fall, 0.2f, 3f, -75f);
            Assert.Greater(CrashVec.Dot(right.Velocity, R), 0f);
            Assert.Less(CrashVec.Dot(left.Velocity, R), 0f);
            Assert.Less(right.Velocity.Magnitude, 6f, "a walking-pace fall is gentle");
        }

        [Test]
        public void ExtremeLean_BehavesLikeALowSide()
        {
            var a = Launch(CrashCause.ExtremeLean, 0.4f, 20f, 60f);
            var b = Launch(CrashCause.LowSide, 0.4f, 20f, 60f);
            Assert.AreEqual(a.Velocity.X, b.Velocity.X, 1e-6f);
            Assert.AreEqual(a.Velocity.Y, b.Velocity.Y, 1e-6f);
            Assert.AreEqual(a.Velocity.Z, b.Velocity.Z, 1e-6f);
        }

        [TestCase(CrashCause.LowSide)]
        [TestCase(CrashCause.HighSide)]
        [TestCase(CrashCause.Collision)]
        [TestCase(CrashCause.LoopOut)]
        [TestCase(CrashCause.Fall)]
        public void AddedEnergy_IsMonotonicInSeverity(CrashCause cause)
        {
            // A collision keeps a growing share of the bike's speed, so its measure is the launch speed itself;
            // every other cause is measured by how far the launch departs from the bike's velocity.
            float prev = -1f;
            for (float sev = 0f; sev <= 1f; sev += 0.05f)
            {
                var l = Launch(cause, sev, 20f, 30f);
                var delta = cause == CrashCause.Collision ? l.Velocity : l.Velocity - F * 20f;
                float added = delta.Magnitude + l.AngularVelocity.Magnitude;
                Assert.GreaterOrEqual(added, prev - 1e-5f, cause + " at " + sev);
                Assert.IsFalse(float.IsNaN(added));
                prev = added;
            }
        }

        [Test]
        public void SeverityIsClamped_AndNearZeroLeanDefaultsToTheRight()
        {
            var a = Launch(CrashCause.LowSide, 1f, 20f, 0f);
            var b = Launch(CrashCause.LowSide, 3f, 20f, 0.5f);
            Assert.AreEqual(a.Velocity.X, b.Velocity.X, 1e-6f);
            Assert.Greater(a.Velocity.X, 0f);
        }

        [Test]
        public void RotatedAxes_AreRespected()
        {
            // Bike heading along +X with up +Y: forward = (1,0,0), right = (0,0,-1).
            var f = new PhysicsVec3(1f, 0f, 0f);
            var r = new PhysicsVec3(0f, 0f, -1f);
            var l = CrashSeverity.RagdollImpulse(0.5f, f * 20f, f, U, r, 0f, CrashCause.Collision);
            Assert.Greater(l.Velocity.X, 5f);
            Assert.AreEqual(0f, l.Velocity.Z, 1e-6f);
            Assert.Less(l.AngularVelocity.Z, 0f, "tumble about the right axis, which is -Z here");
        }
    }

    public class BikeTumbleTests
    {
        [Test]
        public void LoopOut_KeepsRotatingBackwards_MoreWithSeverity()
        {
            var a = CrashSeverity.BikeTumbleKick(CrashCause.LoopOut, 0.2f, 0f);
            var b = CrashSeverity.BikeTumbleKick(CrashCause.LoopOut, 0.9f, 0f);
            Assert.Greater(a.PitchRadS, 0f, "nose-up");
            Assert.Greater(b.PitchRadS, a.PitchRadS);
            Assert.AreNotEqual(0f, a.RollRadS, "it also falls to one side so it cannot balance on its tail");
        }

        [Test]
        public void HighSide_FlipsToTheOutside()
        {
            var right = CrashSeverity.BikeTumbleKick(CrashCause.HighSide, 0.5f, 40f);
            var left = CrashSeverity.BikeTumbleKick(CrashCause.HighSide, 0.5f, -40f);
            Assert.Less(right.RollRadS, 0f, "leaning right, flips left/over");
            Assert.Greater(left.RollRadS, 0f);
            Assert.Greater(MathUtil.Abs(right.RollRadS), 4f);
            Assert.AreEqual(0f, right.PitchRadS, 1e-6f);
        }

        [Test]
        public void LowSide_RollsFurtherIntoTheLean_RearComesRound()
        {
            var right = CrashSeverity.BikeTumbleKick(CrashCause.LowSide, 0.5f, 60f);
            Assert.Greater(right.RollRadS, 0f);
            Assert.Less(right.YawRadS, 0f);
            var extreme = CrashSeverity.BikeTumbleKick(CrashCause.ExtremeLean, 0.5f, 60f);
            Assert.AreEqual(right.RollRadS, extreme.RollRadS, 1e-6f);
        }

        [Test]
        public void Collision_PitchesNoseDown()
        {
            var k = CrashSeverity.BikeTumbleKick(CrashCause.Collision, 0.8f, 0f);
            Assert.Less(k.PitchRadS, 0f);
            Assert.Less(k.PitchRadS, CrashSeverity.BikeTumbleKick(CrashCause.Collision, 0.1f, 0f).PitchRadS);
        }

        [Test]
        public void Fall_RollsWithTheLean_Gently()
        {
            var k = CrashSeverity.BikeTumbleKick(CrashCause.Fall, 0.1f, -75f);
            Assert.Less(k.RollRadS, 0f);
            Assert.Less(MathUtil.Abs(k.RollRadS), 2f);
            Assert.AreEqual(0f, k.PitchRadS, 1e-6f);
            Assert.AreEqual(0f, k.YawRadS, 1e-6f);
        }

        [Test]
        public void Magnitudes_StayBelowTheBikesAngularVelocityCap()
        {
            foreach (CrashCause c in System.Enum.GetValues(typeof(CrashCause)))
            {
                var k = CrashSeverity.BikeTumbleKick(c, 1f, 45f);
                float mag = MathUtil.Sqrt(k.PitchRadS * k.PitchRadS + k.RollRadS * k.RollRadS + k.YawRadS * k.YawRadS);
                Assert.Less(mag, 30f, c.ToString());
            }
        }
    }
}

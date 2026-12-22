using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Crash
{
    public class CrashSeverityTests
    {
        static float Sev(float speed, float impulse = 0f, float angle = 0f, float lean = 0f, bool wheelie = false, float prot = 0f, CrashCause cause = CrashCause.Collision)
            => CrashSeverity.Severity01(cause, speed, impulse, angle, lean, wheelie, prot);

        [TestCase(10f, 0.25f)]
        [TestCase(30f, 0.70f)]
        [TestCase(60f, 1.00f)]
        [TestCase(0f, 0.00f)]
        public void HeadOnUnprotected_MatchesCalibrationPoints(float speed, float expected)
        {
            Assert.AreEqual(expected, Sev(speed), 1e-4f);
        }

        [Test]
        public void SpeedBeyondSixty_ClampsAtOne()
        {
            Assert.AreEqual(1f, Sev(90f), 1e-6f);
            Assert.AreEqual(1f, Sev(300f), 1e-6f);
        }

        [Test]
        public void NegativeSpeed_UsesMagnitude()
        {
            Assert.AreEqual(Sev(30f), Sev(-30f), 1e-6f);
        }

        [Test]
        public void MonotonicInSpeed_AtEveryHalfMetrePerSecond()
        {
            float prev = -1f;
            for (float v = 0f; v <= 80f; v += 0.5f)
            {
                float s = Sev(v);
                Assert.GreaterOrEqual(s, prev - 1e-6f, "speed " + v);
                Assert.That(s, Is.InRange(0f, 1f));
                prev = s;
            }
        }

        [Test]
        public void MonotonicInSpeed_WithImpulseAngleLeanAndProtection()
        {
            float prev = -1f;
            for (float v = 0f; v <= 80f; v += 1f)
            {
                float s = Sev(v, 8f, 40f, 50f, true, 0.6f);
                Assert.GreaterOrEqual(s, prev - 1e-6f, "speed " + v);
                prev = s;
            }
            prev = -1f;
            for (float v = 0f; v <= 80f; v += 1f)
            {
                float s = Sev(v, 2f, 70f, 55f, false, 0.4f, CrashCause.LowSide);
                Assert.GreaterOrEqual(s, prev - 1e-6f, "low-side at speed " + v);
                prev = s;
            }
        }

        [Test]
        public void MonotonicInImpulse()
        {
            float prev = -1f;
            for (float imp = 0f; imp <= 40f; imp += 0.5f)
            {
                float s = Sev(20f, imp);
                Assert.GreaterOrEqual(s, prev - 1e-6f, "impulse " + imp);
                prev = s;
            }
            Assert.Greater(Sev(20f, 10f), Sev(20f, 0f), "an impulse adds severity");
        }

        [Test]
        public void ImpulseAlone_IsBoundedAndSaturates()
        {
            Assert.That(Sev(0f, 10f), Is.InRange(0.3f, 0.5f));
            Assert.AreEqual(1f, Sev(0f, 25f), 1e-6f);
            Assert.AreEqual(1f, Sev(0f, 100f), 1e-6f);
        }

        [Test]
        public void HeadOn_WorseThanGlancing()
        {
            float headOn = Sev(30f, 5f, 0f);
            float oblique = Sev(30f, 5f, 45f);
            float glancing = Sev(30f, 5f, 90f);
            Assert.Greater(headOn, oblique);
            Assert.Greater(oblique, glancing);
            Assert.AreEqual(headOn * 0.5f, glancing, 1e-4f, "a glancing impact counts half");
        }

        [Test]
        public void Protection_ReducesByAtMostThirtyPercent_AndIsClamped()
        {
            float bare = Sev(30f);
            Assert.AreEqual(bare * 0.7f, Sev(30f, prot: 1f), 1e-5f);
            Assert.AreEqual(bare * 0.85f, Sev(30f, prot: 0.5f), 1e-5f);
            Assert.AreEqual(Sev(30f, prot: 1f), Sev(30f, prot: 5f), 1e-6f, "over-protection clamps to 1");
            Assert.AreEqual(bare, Sev(30f, prot: -1f), 1e-6f, "negative protection clamps to 0");
            for (float p = 0f; p <= 1f; p += 0.05f)
            {
                float s = Sev(45f, 3f, 20f, 0f, false, p);
                Assert.GreaterOrEqual(s, Sev(45f, 3f, 20f, 0f, false, 0f) * 0.7f - 1e-6f);
                Assert.LessOrEqual(s, Sev(45f, 3f, 20f, 0f, false, 0f) + 1e-6f);
            }
        }

        [Test]
        public void Protection_NeverChangesMonotonicityInProtection()
        {
            float prev = 2f;
            for (float p = 0f; p <= 1f; p += 0.01f)
            {
                float s = Sev(25f, 4f, 10f, 30f, false, p);
                Assert.LessOrEqual(s, prev + 1e-6f);
                prev = s;
            }
        }

        [Test]
        public void ApplyProtection_GivesAnAnnouncedSeverityTheSameGearReduction()
        {
            // A system that announces its own crash (the wheelie system's loop-out: 0.5 + v/40) runs its number through this
            // before raising the event, so full race gear takes the same 30 % off a loop-out as off any other crash.
            Assert.AreEqual(0.8f, CrashSeverity.ApplyProtection(0.8f, 0f), 1e-6f, "no gear, no change");
            Assert.AreEqual(0.8f * 0.7f, CrashSeverity.ApplyProtection(0.8f, 1f), 1e-6f);
            Assert.AreEqual(0.8f * 0.85f, CrashSeverity.ApplyProtection(0.8f, 0.5f), 1e-6f);
            Assert.AreEqual(0.7f, CrashSeverity.ApplyProtection(3f, 1f), 1e-6f, "the severity is clamped to 1 first");
            Assert.AreEqual(0f, CrashSeverity.ApplyProtection(-1f, 0.5f), 1e-6f);
            Assert.AreEqual(CrashSeverity.ApplyProtection(0.6f, 1f), CrashSeverity.ApplyProtection(0.6f, 9f), 1e-6f, "over-protection clamps");
            var s = CrashSeveritySettings.Default;
            s.MaxProtectionReduction = 0.5f;
            Assert.AreEqual(0.3f, CrashSeverity.ApplyProtection(0.6f, 1f, s), 1e-6f);
            // The same factor Severity01 itself applies.
            Assert.AreEqual(Sev(30f) * CrashSeverity.ProtectionFactor(0.4f, CrashSeveritySettings.Default), Sev(30f, prot: 0.4f), 1e-6f);
        }

        [Test]
        public void DeepLean_SoftensASlide_WheelieWorsensIt()
        {
            float upright = Sev(25f);
            float slide = Sev(25f, lean: 70f, cause: CrashCause.LowSide);
            Assert.Less(slide, upright);
            Assert.AreEqual(upright * 0.7f, slide, 1e-4f, "design §8.3: 0.7 for low-sides, the rider slides");
            Assert.AreEqual(Sev(25f, lean: -70f, cause: CrashCause.LowSide), slide, 1e-6f, "lean sign is irrelevant");
            Assert.AreEqual(slide, Sev(25f, lean: 70f, cause: CrashCause.ExtremeLean), 1e-6f);
            Assert.AreEqual(slide, Sev(25f, lean: 70f, cause: CrashCause.Fall), 1e-6f);
            Assert.AreEqual(upright, Sev(25f, lean: 30f, cause: CrashCause.LowSide), 1e-6f, "a shallow low-side is not yet a slide");
            Assert.Greater(Sev(25f, wheelie: true), upright);
            Assert.AreEqual(upright * 1.3f, Sev(25f, wheelie: true), 1e-4f);
        }

        [Test]
        public void HighSidesAndLoopOuts_AreLaunches_NeverSoftenedByTheLean()
        {
            // Design §8.3: orientation factor 1.3 for high-sides and loop-outs (rider launched). A high-side happens leaned
            // over by definition; the slide reduction must not eat into it.
            float upright = Sev(25f);
            Assert.AreEqual(upright * 1.3f, Sev(25f, lean: 45f, cause: CrashCause.HighSide), 1e-4f, "a high-side at 45° is 30 % worse than an upright crash");
            Assert.AreEqual(upright * 1.3f, Sev(25f, lean: 70f, cause: CrashCause.HighSide), 1e-4f, "at any lean");
            Assert.AreEqual(upright * 1.3f, Sev(25f, cause: CrashCause.LoopOut), 1e-4f);
            Assert.AreEqual(Sev(25f, cause: CrashCause.HighSide), Sev(25f, wheelie: true, cause: CrashCause.HighSide), 1e-6f, "launched once, not twice");
            Assert.Greater(Sev(25f, lean: 45f, cause: CrashCause.HighSide), Sev(25f, lean: 45f, cause: CrashCause.LowSide), "the same corner: thrown over the bike is worse than sliding off it");
        }

        [Test]
        public void Collisions_AreNotSoftenedByTheLean_AndAWheelieLandingWashoutIsALaunch()
        {
            Assert.AreEqual(Sev(25f), Sev(25f, lean: 70f), 1e-6f, "hitting a car while leaned over is still hitting a car");
            // A landing that washes the front out is a LowSide out of a wheelie: launched, whatever the lean.
            Assert.AreEqual(Sev(25f) * 1.3f, Sev(25f, lean: 60f, wheelie: true, cause: CrashCause.LowSide), 1e-4f);
        }

        [Test]
        public void OrientationFactor_PerCause()
        {
            var s = CrashSeveritySettings.Default;
            Assert.AreEqual(1f, CrashSeverity.OrientationFactor(CrashCause.Collision, 60f, false, s), 1e-6f);
            Assert.AreEqual(1.3f, CrashSeverity.OrientationFactor(CrashCause.HighSide, 60f, false, s), 1e-6f);
            Assert.AreEqual(1.3f, CrashSeverity.OrientationFactor(CrashCause.LoopOut, 0f, false, s), 1e-6f);
            Assert.AreEqual(1.3f, CrashSeverity.OrientationFactor(CrashCause.Collision, 0f, true, s), 1e-6f);
            Assert.AreEqual(0.7f, CrashSeverity.OrientationFactor(CrashCause.LowSide, 70f, false, s), 1e-6f);
            Assert.AreEqual(0.85f, CrashSeverity.OrientationFactor(CrashCause.ExtremeLean, 52.5f, false, s), 1e-5f, "half way between 35° and 70°");
            s.LaunchFactor = 0.5f;
            Assert.AreEqual(1f, CrashSeverity.OrientationFactor(CrashCause.HighSide, 40f, false, s), 1e-6f, "a launch never reduces the severity");
        }

        [Test]
        public void AlwaysWithinZeroOne_AcrossAGrid()
        {
            for (float v = -70f; v <= 120f; v += 7f)
                for (float imp = -5f; imp <= 60f; imp += 6.5f)
                    for (float ang = -200f; ang <= 200f; ang += 37f)
                        for (float lean = -120f; lean <= 120f; lean += 23f)
                        {
                            var cause = (CrashCause)(MathUtil.Abs((int)(v + ang)) % 6);
                            float s = Sev(v, imp, ang, lean, (int)v % 2 == 0, lean / 100f, cause);
                            Assert.That(s, Is.InRange(0f, 1f), $"v {v} imp {imp} ang {ang} lean {lean}");
                            Assert.IsFalse(float.IsNaN(s));
                        }
        }

        [Test]
        public void LowSpeedFall_IsMinor()
        {
            Assert.Less(Sev(3f, 0f, 0f, 75f, cause: CrashCause.Fall), 0.35f);
            Assert.Less(Sev(3f, 1.5f, 60f, 75f, cause: CrashCause.Fall), 0.35f);
            Assert.Greater(Sev(3f, 0f, 0f, 75f, cause: CrashCause.Fall), 0f);
        }

        [Test]
        public void HighSpeedCollision_IsSevere()
        {
            Assert.Greater(Sev(35f, 20f, 0f, 0f, false, 0.6f), 0.6f, "even with good gear a 35 m/s head-on is severe");
            Assert.Greater(Sev(35f, 0f, 30f, 0f), 0.6f, "35 m/s alone at 30 degrees is severe");
        }

        [Test]
        public void CustomSettings_AreHonoured()
        {
            var s = CrashSeveritySettings.Default;
            s.SeverityAt10Ms = 0.5f; s.SeverityAt30Ms = 0.8f; s.SeverityAt60Ms = 0.9f; s.MaxProtectionReduction = 0.5f;
            Assert.AreEqual(0.5f, CrashSeverity.Severity01(CrashCause.Collision, 10f, 0f, 0f, 0f, false, 0f, s), 1e-6f);
            Assert.AreEqual(0.9f, CrashSeverity.Severity01(CrashCause.Collision, 80f, 0f, 0f, 0f, false, 0f, s), 1e-6f);
            Assert.AreEqual(0.45f, CrashSeverity.Severity01(CrashCause.Collision, 80f, 0f, 0f, 0f, false, 1f, s), 1e-6f);
        }

        [Test]
        public void SpeedTerm_IsContinuousAtTheKnots()
        {
            var s = CrashSeveritySettings.Default;
            Assert.AreEqual(CrashSeverity.SpeedTerm(9.999f, s), CrashSeverity.SpeedTerm(10.001f, s), 1e-3f);
            Assert.AreEqual(CrashSeverity.SpeedTerm(29.999f, s), CrashSeverity.SpeedTerm(30.001f, s), 1e-3f);
            Assert.AreEqual(CrashSeverity.SpeedTerm(59.999f, s), CrashSeverity.SpeedTerm(60.001f, s), 1e-3f);
        }
    }
}

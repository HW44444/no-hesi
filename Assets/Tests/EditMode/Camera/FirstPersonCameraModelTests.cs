using System;
using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Camera
{
    public class FirstPersonCameraModelTests
    {
        const float Dt = 0.01f;

        static FirstPersonInput Input(float speed, float lean = 0f, float accel = 0f, float sf = 0.3f, float sr = 0.3f, bool lookBack = false, float dt = Dt) => new FirstPersonInput
        {
            SpeedMs = speed, LeanDeg = lean, LongAccelMs2 = accel, SuspensionFront01 = sf, SuspensionRear01 = sr, LookBack = lookBack, Dt = dt,
        };

        [Test]
        public void AtRest_EyeOffsetOnly()
        {
            var m = new FirstPersonCameraModel();
            var p = m.Step(Input(0f));
            Assert.AreEqual(0.05f, p.LocalOffset.Z, 1e-6f, "design §4.1: 0.05 m forward of the eye point");
            Assert.AreEqual(0f, p.LocalOffset.X, 1e-6f);
            Assert.AreEqual(0f, p.LocalOffset.Y, 1e-6f);
            Assert.AreEqual(75f, p.FovDeg, 1e-5f);
            Assert.AreEqual(0f, p.YawOffsetDeg, 1e-6f);
            Assert.AreEqual(0f, p.PitchOffsetDeg, 1e-6f);
        }

        [TestCase(10f)] [TestCase(-30f)] [TestCase(50f)]
        public void HelmetRoll_ConvergesTo40PercentOfLean(float lean)
        {
            var m = new FirstPersonCameraModel();
            FirstPersonPose p = default;
            for (int i = 0; i < 200; i++) p = m.Step(Input(20f, lean));
            Assert.AreEqual(lean * 0.4f, p.HelmetRollDeg, 0.02f, "residual roll = lean × 0.4");
            Assert.AreEqual(-lean * 0.6f, p.RollRelativeToBikeDeg, 0.02f, "the head counter-rotates 60 %");
        }

        [Test]
        public void Braking_NodsForward_AcceleratingLiftsHead()
        {
            var brake = new FirstPersonCameraModel();
            var accel = new FirstPersonCameraModel();
            FirstPersonPose pb = default, pa = default;
            for (int i = 0; i < 300; i++) { pb = brake.Step(Input(30f, accel: -8f)); pa = accel.Step(Input(30f, accel: 6f)); }
            Assert.AreEqual(-4.8f, pb.PitchOffsetDeg, 0.05f, "brake → nod down 0.6°/(m/s²)");
            Assert.AreEqual(3.6f, pa.PitchOffsetDeg, 0.05f);
            for (int i = 0; i < 300; i++) pb = brake.Step(Input(30f, accel: -40f));
            Assert.AreEqual(-7f, pb.PitchOffsetDeg, 0.05f, "clamped at the max nod");
        }

        [Test]
        public void HeadLeadsIntoCorner_Capped()
        {
            var m = new FirstPersonCameraModel();
            FirstPersonPose p = default;
            for (int i = 0; i < 300; i++) p = m.Step(Input(30f, lean: 40f));
            Assert.AreEqual(14f, p.YawOffsetDeg, 0.05f, "the head leads by 35 % of the lean");
            for (int i = 0; i < 300; i++) p = m.Step(Input(30f, lean: 55f));
            Assert.AreEqual(19.25f, p.YawOffsetDeg, 0.05f, "a 55° lean is not clipped by the cap");
            for (int i = 0; i < 300; i++) p = m.Step(Input(30f, lean: -100f));
            Assert.AreEqual(-22f, p.YawOffsetDeg, 0.05f);
        }

        [Test]
        public void LookBack_Flips180In150ms_AndBack()
        {
            var m = new FirstPersonCameraModel();
            FirstPersonPose p = default;
            for (int i = 0; i < 15; i++) p = m.Step(Input(30f, lookBack: true));
            Assert.AreEqual(180f, p.YawOffsetDeg, 1e-3f);
            Assert.AreEqual(1f, p.LookBack01, 1e-6f);
            p = m.Step(Input(30f, lookBack: false));
            Assert.Less(p.YawOffsetDeg, 180f);
            for (int i = 0; i < 20; i++) p = m.Step(Input(30f, lookBack: false));
            Assert.AreEqual(0f, p.YawOffsetDeg, 1e-3f);
        }

        [Test]
        public void Bump_CompressionStepMovesHeadDown_ThenRecovers_Bounded()
        {
            var m = new FirstPersonCameraModel();
            for (int i = 0; i < 50; i++) m.Step(Input(20f, sf: 0.3f, sr: 0.3f));
            var hit = m.Step(Input(20f, sf: 0.6f, sr: 0.6f));         // sudden compression (bike jumps up, head lags)
            Assert.Less(hit.LocalOffset.Y, -0.01f, "head lags the bike downwards");
            Assert.GreaterOrEqual(hit.LocalOffset.Y, -0.06f - 1e-6f, "bounded by BumpMaxM");
            FirstPersonPose p = default;
            for (int i = 0; i < 200; i++) p = m.Step(Input(20f, sf: 0.6f, sr: 0.6f));
            Assert.AreEqual(0f, p.LocalOffset.Y, 1e-3f, "recovers to the eye point");
        }

        [Test]
        public void Bump_NeverExceedsClamp_UnderViolentInput()
        {
            var m = new FirstPersonCameraModel();
            var rng = new Random(3);
            for (int i = 0; i < 5000; i++)
            {
                var p = m.Step(Input(20f, sf: (float)rng.NextDouble(), sr: (float)rng.NextDouble()));
                Assert.LessOrEqual(MathUtil.Abs(p.LocalOffset.Y), 0.06f + 1e-6f);
                Assert.IsTrue(p.LocalOffset.IsFinite());
            }
        }

        [Test]
        public void Shake_ZeroAtLowSpeed_BoundedAtHighSpeed()
        {
            var m = new FirstPersonCameraModel();
            for (int i = 0; i < 500; i++)
            {
                var p = m.Step(Input(30f));
                Assert.AreEqual(0f, p.LocalOffset.X, 1e-7f, "no shake below 40 m/s");
            }
            float maxX = 0f, maxY = 0f;
            for (int i = 0; i < 5000; i++)
            {
                var p = m.Step(Input(90f));
                maxX = MathUtil.Max(maxX, MathUtil.Abs(p.LocalOffset.X));
                maxY = MathUtil.Max(maxY, MathUtil.Abs(p.LocalOffset.Y));
            }
            Assert.LessOrEqual(maxX, 0.006f + 1e-6f, "shake bounded by the amplitude");
            Assert.LessOrEqual(maxY, 0.006f + 0.06f + 1e-6f);
            Assert.Greater(maxX, 0.003f, "shake actually visible at 90 m/s");
        }

        [Test]
        public void ShakeAmplitude_MonotonicInSpeed()
        {
            var m = new FirstPersonCameraModel();
            float prev = -1f;
            for (float v = 0f; v <= 120f; v += 2f)
            {
                float a = m.ShakeAmplitude(v);
                Assert.GreaterOrEqual(a, prev);
                Assert.LessOrEqual(a, 0.006f + 1e-7f);
                prev = a;
            }
        }

        [Test]
        public void Fov_75To88()
        {
            var m = new FirstPersonCameraModel();
            Assert.AreEqual(75f, m.Fov(0f), 1e-5f);
            Assert.AreEqual(88f, m.Fov(83.3f), 1e-4f);
            Assert.Greater(m.Fov(40f), m.Fov(20f));
        }

        [Test]
        public void StableOverThousandsOfRandomSteps()
        {
            var m = new FirstPersonCameraModel();
            var rng = new Random(99);
            for (int i = 0; i < 20000; i++)
            {
                var p = m.Step(new FirstPersonInput
                {
                    SpeedMs = (float)rng.NextDouble() * 100f,
                    LeanDeg = (float)(rng.NextDouble() * 140.0 - 70.0),
                    LongAccelMs2 = (float)(rng.NextDouble() * 40.0 - 20.0),
                    SuspensionFront01 = (float)rng.NextDouble(),
                    SuspensionRear01 = (float)rng.NextDouble(),
                    LookBack = rng.NextDouble() > 0.8,
                    Dt = 0.004f + (float)rng.NextDouble() * 0.05f,
                });
                Assert.IsTrue(p.LocalOffset.IsFinite());
                Assert.LessOrEqual(MathUtil.Abs(p.PitchOffsetDeg), 7f + 1e-3f);
                Assert.LessOrEqual(MathUtil.Abs(p.YawOffsetDeg), 180f + FirstPersonSettings.Default.MaxLeadYawDeg + 1e-3f);
                Assert.LessOrEqual(MathUtil.Abs(p.RollRelativeToBikeDeg), 70f * FirstPersonSettings.Default.CounterLean + 1e-3f, "never counter-rotates past 60 % of the largest lean fed in");
                Assert.LessOrEqual(MathUtil.Abs(p.LocalOffset.Y), 0.066f + 1e-6f);
            }
        }

        // ---------------------------------------------------------------- composed view

        /// <summary>World rotation of the view on a level bike heading north that leans by 'lean' (telemetry sign).</summary>
        static CamQuat World(FirstPersonPose p, float lean) => CamQuat.AboutZ(-lean) * p.Rotation;
        static float ViewPitchDeg(CamQuat q) => MathUtil.Asin((q * CamVec3.Forward).Y) * MathUtil.Rad2Deg;
        /// <summary>Tilt of the horizon as telemetry measures lean (+ right).</summary>
        static float TiltDeg(CamQuat q) => MathUtil.Atan2(-(q * CamVec3.Right).Y, (q * CamVec3.Up).Y) * MathUtil.Rad2Deg;

        static FirstPersonPose Settled(float lean, bool lookBack = false, float accel = 0f)
        {
            var m = new FirstPersonCameraModel();
            FirstPersonPose p = default;
            for (int i = 0; i < 300; i++) p = m.Step(Input(30f, lean, accel, lookBack: lookBack));
            return p;
        }

        [TestCase(0f)] [TestCase(20f)] [TestCase(-30f)] [TestCase(45f)] [TestCase(55f)] [TestCase(-55f)]
        public void View_TurnsIntoTheCornerWithoutDiving_AndTiltsBy40Percent(float lean)
        {
            var q = World(Settled(lean), lean);
            var fwd = q * CamVec3.Forward;
            Assert.AreEqual(0f, ViewPitchDeg(q), 0.05f, "looks down the road, not at the asphalt inside the corner");
            Assert.AreEqual(lean * 0.35f, CameraRigMath.HeadingDeg(fwd.X, fwd.Z), 0.05f, "head lead about the vertical");
            Assert.AreEqual(lean * 0.4f, TiltDeg(q), 0.05f, "residual horizon tilt");
        }

        [TestCase(0f)] [TestCase(20f)] [TestCase(45f)] [TestCase(-55f)]
        public void LookBack_WhileLeaned_KeepsTheHorizonAsLevelAsLookingAhead(float lean)
        {
            var ahead = World(Settled(lean), lean);
            var back = World(Settled(lean, lookBack: true), lean);
            Assert.AreEqual(-1f, CamVec3.Dot(ahead * CamVec3.Forward, back * CamVec3.Forward), 1e-3f, "exactly the other way");
            Assert.AreEqual(0f, ViewPitchDeg(back), 0.05f);
            Assert.AreEqual(MathUtil.Abs(lean) * 0.4f, MathUtil.Abs(TiltDeg(back)), 0.05f, "residual tilt, not 1.6 × the lean");
        }

        [Test]
        public void Braking_PointsTheViewDown_AlsoWhileLeaned()
        {
            Assert.AreEqual(-4.8f, ViewPitchDeg(World(Settled(0f, accel: -8f), 0f)), 0.05f);
            Assert.Less(ViewPitchDeg(World(Settled(45f, accel: -8f), 45f)), -4f);
        }

        [Test]
        public void ZeroDt_HoldsThePose()
        {
            var m = new FirstPersonCameraModel();
            m.Step(Input(80f));
            FirstPersonPose before = default;
            for (int i = 0; i < 6; i++) before = m.Step(Input(80f, lean: 40f, accel: -8f, sf: 0.3f + i * 0.05f));
            var held = m.Step(Input(80f, lean: 40f, accel: -8f, sf: 0.55f, dt: 0f));
            Assert.Less(before.YawOffsetDeg, 13f, "still on its way, so a snap would show");
            Assert.AreEqual(before.YawOffsetDeg, held.YawOffsetDeg, 1e-6f);
            Assert.AreEqual(before.PitchOffsetDeg, held.PitchOffsetDeg, 1e-6f);
            Assert.AreEqual(before.RollRelativeToBikeDeg, held.RollRelativeToBikeDeg, 1e-6f);
            Assert.AreEqual(0f, CamVec3.Distance(before.LocalOffset, held.LocalOffset), 1e-6f);
        }

        [Test]
        public void FirstStepAfterReset_StartsAtTheTargets()
        {
            var m = new FirstPersonCameraModel();
            var p = m.Step(Input(30f, lean: 40f));
            Assert.AreEqual(16f, p.HelmetRollDeg, 1e-3f, "switching to the helmet in a corner does not roll the view in from the bike's lean");
            Assert.AreEqual(14f, p.YawOffsetDeg, 1e-3f);
        }

        [Test]
        public void Reset_ClearsState()
        {
            var m = new FirstPersonCameraModel();
            for (int i = 0; i < 100; i++) m.Step(Input(30f, lean: 40f, accel: -8f, lookBack: true));
            m.Reset();
            var p = m.Step(Input(0f, dt: 0f));
            Assert.AreEqual(0f, p.YawOffsetDeg, 1e-6f);
            Assert.AreEqual(0f, p.LookBack01, 1e-6f);
            Assert.AreEqual(0f, p.LocalOffset.Y, 1e-6f);
        }
    }
}

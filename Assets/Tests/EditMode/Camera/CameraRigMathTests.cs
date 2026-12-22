using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Camera
{
    public class CameraRigMathTests
    {
        // ---------------------------------------------------------------- FOV

        [TestCase(-50f)] [TestCase(0f)] [TestCase(10f)] [TestCase(35f)] [TestCase(70f)] [TestCase(120f)] [TestCase(400f)]
        public void ChaseFov_StaysWithin65And78(float speed)
        {
            float f = CameraRigMath.ChaseFov(speed);
            Assert.GreaterOrEqual(f, 65f - 1e-4f);
            Assert.LessOrEqual(f, 78f + 1e-4f);
        }

        [Test]
        public void ChaseFov_EndpointsAndMonotonic()
        {
            Assert.AreEqual(65f, CameraRigMath.ChaseFov(0f), 1e-5f, "design §4.2: 65° base");
            Assert.AreEqual(78f, CameraRigMath.ChaseFov(70f), 1e-5f);
            Assert.AreEqual(78f, CameraRigMath.ChaseFov(150f), 1e-5f, "clamped above the reference speed");
            float prev = CameraRigMath.ChaseFov(0f);
            for (float v = 0.5f; v <= 90f; v += 0.5f)
            {
                float f = CameraRigMath.ChaseFov(v);
                Assert.GreaterOrEqual(f, prev - 1e-6f, $"FOV must not shrink with speed at {v} m/s");
                prev = f;
            }
            Assert.AreEqual(71.5f, CameraRigMath.ChaseFov(35f), 1e-4f, "smoothstep midpoint is the mean");
        }

        [Test]
        public void FirstPersonFov_75To88()
        {
            Assert.AreEqual(75f, CameraRigMath.FirstPersonFov(0f), 1e-5f);
            Assert.AreEqual(88f, CameraRigMath.FirstPersonFov(83.3f), 1e-4f);
            Assert.AreEqual(88f, CameraRigMath.FirstPersonFov(200f), 1e-4f);
            Assert.Greater(CameraRigMath.FirstPersonFov(40f), 75f);
            Assert.Less(CameraRigMath.FirstPersonFov(40f), 88f);
        }

        [Test]
        public void FovBySpeed_ZeroReferenceSpeedReturnsMax()
        {
            Assert.AreEqual(78f, CameraRigMath.FovBySpeed(10f, 60f, 78f, 0f), 1e-6f);
        }

        // ---------------------------------------------------------------- roll fractions

        [TestCase(0f)] [TestCase(10f)] [TestCase(-25f)] [TestCase(55f)] [TestCase(-60f)]
        public void ChaseRoll_Is70PercentOfLean(float lean)
        {
            Assert.AreEqual(lean * 0.7f, CameraRigMath.ChaseRollDeg(lean, ChaseCameraSettings.Default.LeanFollow), 1e-5f);
        }

        [TestCase(0f)] [TestCase(10f)] [TestCase(-25f)] [TestCase(50f)] [TestCase(-60f)]
        public void HelmetRoll_Is40PercentOfLean_AndRelativeIsMinus60(float lean)
        {
            var d = FirstPersonSettings.Default;
            Assert.AreEqual(lean * 0.4f, CameraRigMath.HelmetRollDeg(lean, d.LeanFollow, d.CounterLean), 1e-4f);
            Assert.AreEqual(-lean * 0.6f, CameraRigMath.HelmetRollRelativeToBikeDeg(lean, d.LeanFollow, d.CounterLean), 1e-4f);
        }

        [Test]
        public void HelmetRoll_DesignExample_55DegLeanShows22DegHorizonTilt()
        {
            var d = FirstPersonSettings.Default;
            Assert.AreEqual(22f, CameraRigMath.HelmetRollDeg(55f, d.LeanFollow, d.CounterLean), 1e-3f);
        }

        [Test]
        public void RiderTuck_ForwardWeightAndHighSpeedTuckFully_BackOnlyPartly()
        {
            Assert.AreEqual(0f, CameraRigMath.RiderTuck01(0f, 20f, 40f, 55f, 0.5f), 0f, "upright below the auto-tuck speed");
            Assert.AreEqual(1f, CameraRigMath.RiderTuck01(1f, 0f, 40f, 55f, 0.5f), 0f, "weight forward over the tank");
            Assert.AreEqual(0.4f, CameraRigMath.RiderTuck01(0.4f, 10f, 40f, 55f, 0.5f), 1e-6f);
            Assert.AreEqual(1f, CameraRigMath.RiderTuck01(0f, 60f, 40f, 55f, 0.5f), 0f, "automatic tuck at speed");
            Assert.AreEqual(0.5f, CameraRigMath.RiderTuck01(0f, 47.5f, 40f, 55f, 0.5f), 1e-5f, "halfway through the auto-tuck band");
            Assert.AreEqual(0.5f, CameraRigMath.RiderTuck01(-1f, 80f, 40f, 55f, 0.5f), 1e-6f, "weight back: low and back, no auto tuck");
            Assert.AreEqual(0.25f, CameraRigMath.RiderTuck01(-0.5f, 0f, 40f, 55f, 0.5f), 1e-6f);
            Assert.AreEqual(1f, CameraRigMath.RiderTuck01(5f, -90f, 40f, 55f, 0.5f), 0f, "clamped, speed sign ignored");
            Assert.AreEqual(0f, CameraRigMath.RiderTuck01(0f, 90f, 55f, 55f, 0.5f), 0f, "a degenerate band disables the auto tuck");
            for (float w = -1f; w <= 1f; w += 0.1f)
                for (float v = 0f; v <= 90f; v += 10f)
                {
                    float t = CameraRigMath.RiderTuck01(w, v, 40f, 55f, 0.5f);
                    Assert.GreaterOrEqual(t, 0f); Assert.LessOrEqual(t, 1f);
                }
        }

        [Test]
        public void HelmetRoll_HorizonTiltsLessThanBike()
        {
            for (float lean = -60f; lean <= 60f; lean += 5f)
            {
                float helmet = CameraRigMath.HelmetRollDeg(lean, 1f, 0.6f);
                Assert.LessOrEqual(MathUtil.Abs(helmet), MathUtil.Abs(lean) + 1e-6f);
                Assert.AreEqual(MathUtil.Sign(lean), MathUtil.Sign(helmet == 0f ? lean : helmet), "same direction as the lean");
            }
        }

        // ---------------------------------------------------------------- motion blur

        [Test]
        public void MotionBlur_ZeroBelowStart_MaxAtFull_FirstPersonHigher()
        {
            Assert.AreEqual(0f, CameraRigMath.MotionBlurIntensity(10f, 16.7f, 83.3f, 0.6f, 1f, true, false), 1e-6f);
            Assert.AreEqual(0.6f, CameraRigMath.MotionBlurIntensity(83.3f, 16.7f, 83.3f, 0.6f, 1f, true, false), 1e-5f);
            Assert.AreEqual(0.6f, CameraRigMath.MotionBlurIntensity(200f, 16.7f, 83.3f, 0.6f, 1f, true, false), 1e-5f);
            float fp = CameraRigMath.MotionBlurIntensity(50f, 16.7f, 83.3f, 0.6f, 1f, true, false);
            float tp = CameraRigMath.MotionBlurIntensity(50f, 16.7f, 83.3f, 0.6f, 0.6f, true, false);
            Assert.Greater(fp, tp);
            Assert.Greater(tp, 0f);
        }

        [Test]
        public void MotionBlur_DisabledOrCrashIsZero_AndAlwaysWithin01()
        {
            Assert.AreEqual(0f, CameraRigMath.MotionBlurIntensity(80f, 16.7f, 83.3f, 0.6f, 1f, false, false));
            Assert.AreEqual(0f, CameraRigMath.MotionBlurIntensity(80f, 16.7f, 83.3f, 0.6f, 1f, true, true));
            for (float v = -100f; v <= 300f; v += 7f)
            {
                float b = CameraRigMath.MotionBlurIntensity(v, 16.7f, 83.3f, 1.5f, 2f, true, false);
                Assert.GreaterOrEqual(b, 0f); Assert.LessOrEqual(b, 1f);
            }
        }

        // ---------------------------------------------------------------- shake

        [Test]
        public void ShakeAmplitude_ZeroBelowStart_SaturatesAtFull_Monotonic()
        {
            Assert.AreEqual(0f, CameraRigMath.ShakeAmplitude(20f, 40f, 80f, 0.006f), 1e-9f);
            Assert.AreEqual(0.006f, CameraRigMath.ShakeAmplitude(80f, 40f, 80f, 0.006f), 1e-7f);
            Assert.AreEqual(0.006f, CameraRigMath.ShakeAmplitude(150f, 40f, 80f, 0.006f), 1e-7f);
            float prev = 0f;
            for (float v = 0f; v <= 120f; v += 1f)
            {
                float a = CameraRigMath.ShakeAmplitude(v, 40f, 80f, 0.006f);
                Assert.GreaterOrEqual(a, prev - 1e-9f);
                prev = a;
            }
        }

        [Test]
        public void ShakeNoise_BoundedForThousandsOfSamples()
        {
            float min = 1f, max = -1f;
            for (int i = 0; i < 20000; i++)
            {
                float n = CameraRigMath.ShakeNoise(i * 0.0137f, 11f, 0.7f);
                Assert.LessOrEqual(MathUtil.Abs(n), 1f + 1e-5f);
                min = MathUtil.Min(min, n); max = MathUtil.Max(max, n);
            }
            Assert.Less(min, -0.5f, "noise actually moves");
            Assert.Greater(max, 0.5f);
        }

        [Test]
        public void TunnelVision_ZeroBelowStart_OneAboveFull()
        {
            Assert.AreEqual(0f, CameraRigMath.TunnelVision(30f, 55.6f, 83.3f));
            Assert.AreEqual(1f, CameraRigMath.TunnelVision(90f, 55.6f, 83.3f));
            Assert.Greater(CameraRigMath.TunnelVision(70f, 55.6f, 83.3f), 0f);
        }

        // ---------------------------------------------------------------- blends

        [Test]
        public void BlendWeight_ZeroToOneOverDuration()
        {
            Assert.AreEqual(0f, CameraRigMath.BlendWeight(0f, 0.35f));
            Assert.AreEqual(0.5f, CameraRigMath.BlendWeight(0.175f, 0.35f), 1e-5f);
            Assert.AreEqual(1f, CameraRigMath.BlendWeight(0.35f, 0.35f));
            Assert.AreEqual(1f, CameraRigMath.BlendWeight(5f, 0.35f));
            Assert.AreEqual(1f, CameraRigMath.BlendWeight(0f, 0f), "zero duration = instant");
        }

        [Test]
        public void LookBack_FlipsIn150ms_AndReturns()
        {
            float v = 0f;
            int steps = 0;
            while (v < 1f && steps < 1000) { v = CameraRigMath.StepLookBack(v, true, 0.15f, 0.01f); steps++; }
            Assert.That(steps, Is.InRange(15, 16), "150 ms at 100 Hz (float accumulation may need one extra step)");
            Assert.AreEqual(1f, v, 1e-6f);
            while (v > 0f && steps < 1000) { v = CameraRigMath.StepLookBack(v, false, 0.15f, 0.01f); steps++; }
            Assert.AreEqual(0f, v, 1e-6f);
        }

        // ---------------------------------------------------------------- headings / minimap

        [TestCase(0f, 1f, 0f)]
        [TestCase(1f, 0f, 90f)]
        [TestCase(0f, -1f, 180f)]
        [TestCase(-1f, 0f, -90f)]
        [TestCase(1f, 1f, 45f)]
        public void HeadingDeg_MatchesUnityYaw(float x, float z, float expected)
        {
            Assert.AreEqual(expected, CameraRigMath.HeadingDeg(x, z), 1e-4f);
        }

        [Test]
        public void HeadingDeg_DegenerateIsZero()
        {
            Assert.AreEqual(0f, CameraRigMath.HeadingDeg(0f, 0f));
        }

        [Test]
        public void MinimapOrthoSize_GrowsWithSpeedAndClamps()
        {
            Assert.AreEqual(120f, CameraRigMath.MinimapOrthoSize(0f, 120f, 400f, 80f), 1e-5f);
            Assert.AreEqual(400f, CameraRigMath.MinimapOrthoSize(80f, 120f, 400f, 80f), 1e-5f);
            Assert.AreEqual(400f, CameraRigMath.MinimapOrthoSize(500f, 120f, 400f, 80f), 1e-5f);
            Assert.AreEqual(260f, CameraRigMath.MinimapOrthoSize(40f, 120f, 400f, 80f), 1e-4f);
        }

        [Test]
        public void DampHeading_ContinuousAcrossWrap()
        {
            float h = 170f;
            for (int i = 0; i < 200; i++) h = CameraRigMath.DampHeading(h, -170f, 8f, 0.016f);
            Assert.AreEqual(-170f, h, 0.05f);
            // must have gone the short way: through 180, never through 0
            float probe = CameraRigMath.DampHeading(170f, -170f, 8f, 0.016f);
            Assert.Greater(MathUtil.Abs(probe), 170f);
        }

        // ---------------------------------------------------------------- cuts and crash focus

        [Test]
        public void Teleport_IsAResetNotRiding()
        {
            Assert.IsTrue(CameraRigMath.IsTeleport(300f, 60f, 0.016f, 5f, 3f), "respawn");
            Assert.IsTrue(CameraRigMath.IsTeleport(6f, 0f, 0.016f, 5f, 3f), "standing bike moved away");
            Assert.IsFalse(CameraRigMath.IsTeleport(83f / 60f, 83f, 1f / 60f, 5f, 3f), "300 km/h at 60 fps");
            Assert.IsFalse(CameraRigMath.IsTeleport(83f * 0.33f, 83f, 0.33f, 5f, 3f), "300 km/h through a long hitch");
            Assert.IsFalse(CameraRigMath.IsTeleport(0f, 0f, 0f, 5f, 3f), "paused");
        }

        [Test]
        public void CrashFocus_StaysOnTheRider_HoweverFarTheBikeIs()
        {
            var rider = new CamVec3(1f, 0.3f, 50f);
            var near = CameraRigMath.CrashFocus(rider, rider + new CamVec3(0f, 0f, -3f), 2f);
            Assert.AreEqual(48.5f, near.Z, 1e-4f, "half way between them while both fit in the shot");
            var far = CameraRigMath.CrashFocus(rider, rider + new CamVec3(0f, 0f, -45f), 2f);
            Assert.AreEqual(48f, far.Z, 1e-4f, "2 m towards the bike, not on the empty road between");
            Assert.AreEqual(rider.X, far.X, 1e-5f);
            Assert.AreEqual(0f, CamVec3.Distance(rider, CameraRigMath.CrashFocus(rider, rider, 2f)), 1e-6f);
            Assert.AreEqual(0f, CamVec3.Distance(rider, CameraRigMath.CrashFocus(rider, CamVec3.Zero, -1f)), 1e-6f);
        }
    }
}

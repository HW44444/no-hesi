using System;
using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Camera
{
    public class ChaseCameraModelTests
    {
        const float Dt = 1f / 60f;
        const float Cg = 0.62f;       // centre of mass above the road

        static ChaseCameraInput Input(float z, float speed, float lean = 0f, float pitch = 0f, float accel = 0f, float dt = Dt, float vx = 0f) => new ChaseCameraInput
        {
            BikePosition = new CamVec3(0f, 0f, z),
            CgHeightM = Cg,
            BikeForward = CamVec3.Forward,
            Velocity = new CamVec3(vx, 0f, speed),
            SpeedMs = speed,
            LeanDeg = lean,
            PitchDeg = pitch,
            LongAccelMs2 = accel,
            Dt = dt,
        };

        // ---------------------------------------------------------------- geometry

        [Test]
        public void FirstStep_SnapsToIdealPose()
        {
            var m = new ChaseCameraModel();
            var pose = m.Step(Input(0f, 0f));
            Assert.AreEqual(-2.6f, pose.Position.Z, 1e-4f, "2.6 m behind at rest");
            Assert.AreEqual(Cg + 1.05f, pose.Position.Y, 1e-4f, "1.05 m above the centre of mass at rest (design §4.2)");
            Assert.AreEqual(0f, pose.Position.X, 1e-6f);
            Assert.AreEqual(65f, pose.FovDeg, 1e-4f);
            Assert.AreEqual(0f, pose.RollDeg, 1e-6f);
            Assert.AreEqual(Cg + 0.45f, pose.LookTarget.Y, 1e-4f, "looks at a point above the centre of mass");
        }

        [Test]
        public void DistanceGrowsWithSpeed_HeightLowersOnlyWhenTunedTo()
        {
            var s = ChaseCameraSettings.Default;
            Assert.AreEqual(1.05f, new ChaseCameraModel(s).DesiredHeight(70f, 0f), 1e-6f, "design §4.2: 1.05 m above the centre of mass at any speed");
            s.HeightDropAtSpeedM = 0.2f;
            var m = new ChaseCameraModel(s);
            float prevD = m.DesiredDistance(0f, 0f, 0f), prevH = m.DesiredHeight(0f, 0f);
            for (float v = 5f; v <= 100f; v += 5f)
            {
                float d = m.DesiredDistance(v, 0f, 0f), h = m.DesiredHeight(v, 0f);
                Assert.GreaterOrEqual(d, prevD - 1e-6f);
                Assert.LessOrEqual(h, prevH + 1e-6f);
                prevD = d; prevH = h;
            }
            Assert.AreEqual(2.6f + 0.7f, m.DesiredDistance(70f, 0f, 0f), 1e-4f, "saturates at the reference speed");
            Assert.AreEqual(1.05f - 0.2f, m.DesiredHeight(70f, 0f), 1e-4f);
            Assert.AreEqual(m.DesiredDistance(70f, 0f, 0f), m.DesiredDistance(200f, 0f, 0f), 1e-6f);
        }

        [TestCase(55f)] [TestCase(80f)]
        public void SeesTheRoadOverTheTuckedRider(float speed)
        {
            // The line of sight over the helmet of the tucked rider (top at about 1.5 m, 0.2 m ahead of mid-wheelbase; the
            // rider pose model tucks fully from 55 m/s) has to reach the lane near enough to read the traffic in it.
            var pose = new ChaseCameraModel().Step(Input(0f, speed));
            const float helmetTop = 1.5f, helmetZ = 0.2f;
            Assert.Greater(pose.Position.Y, helmetTop + 0.1f);
            float slope = (pose.Position.Y - helmetTop) / (helmetZ - pose.Position.Z);
            Assert.Less(pose.Position.Y / slope, 40f, "metres of lane hidden behind the rider");
        }

        [Test]
        public void Fov_65To78_BetweenRestAnd70()
        {
            var m = new ChaseCameraModel();
            Assert.AreEqual(65f, m.Fov(0f), 1e-5f);
            Assert.AreEqual(78f, m.Fov(70f), 1e-5f);
            Assert.AreEqual(78f, m.Fov(120f), 1e-5f);
            for (float v = 0f; v <= 100f; v += 2f) { Assert.GreaterOrEqual(m.Fov(v), 65f); Assert.LessOrEqual(m.Fov(v), 78f); }
        }

        [Test]
        public void WheelieReaction_PullsBackRaisesAndPitchesUp()
        {
            var m = new ChaseCameraModel();
            Assert.Greater(m.DesiredDistance(20f, 30f, 0f), m.DesiredDistance(20f, 0f, 0f));
            Assert.Greater(m.DesiredHeight(20f, 30f), m.DesiredHeight(20f, 0f));
            Assert.AreEqual(m.DesiredDistance(20f, 45f, 0f), m.DesiredDistance(20f, 80f, 0f), 1e-6f, "saturates at the reference pitch");

            var flat = new ChaseCameraModel();
            var up = new ChaseCameraModel();
            CameraPose pf = default, pu = default;
            for (int i = 0; i < 300; i++)
            {
                pf = flat.Step(Input(i * 20f * Dt, 20f));
                pu = up.Step(Input(i * 20f * Dt, 20f, pitch: 40f));
            }
            Assert.Greater(pu.LookTarget.Y, pf.LookTarget.Y + 0.5f, "look target rises in a wheelie");
            Assert.Greater(pu.Position.Y, pf.Position.Y, "camera rises in a wheelie");
        }

        // ---------------------------------------------------------------- roll

        [TestCase(20f)] [TestCase(-45f)] [TestCase(55f)]
        public void Roll_ConvergesTo70PercentOfLean(float lean)
        {
            var m = new ChaseCameraModel();
            CameraPose p = default;
            for (int i = 0; i < 240; i++) p = m.Step(Input(0f, 10f, lean));
            Assert.AreEqual(lean * 0.7f, p.RollDeg, 0.05f);
        }

        [Test]
        public void Roll_IsSmoothed_NotInstant()
        {
            var m = new ChaseCameraModel();
            m.Step(Input(0f, 10f, 0f));
            var p = m.Step(Input(0f, 10f, 40f));
            Assert.Greater(p.RollDeg, 0f);
            Assert.Less(p.RollDeg, 14f, "first frame is only part of the way");
        }

        [TestCase(0f)] [TestCase(15f)] [TestCase(30f)] [TestCase(70f)]
        public void ViewYaw_IntoTheCorner_ReachesTheDesigns6Degrees(float speed)
        {
            // Design §4.2: the camera itself yaws by up to 6°, at any speed (not just the look-ahead point).
            float YawAt(float lean)
            {
                var m = new ChaseCameraModel();
                CameraPose p = default;
                for (int i = 0; i < 120; i++) p = m.Step(Input(0f, speed, lean));
                var dir = p.LookTarget - p.Position;
                return CameraRigMath.HeadingDeg(dir.X, dir.Z);
            }
            Assert.AreEqual(0f, YawAt(0f), 1e-3f);
            Assert.AreEqual(6f, YawAt(50f), 0.01f, "right lean turns the view right, 50 × 0.15 capped at 6°");
            Assert.AreEqual(-3f, YawAt(-20f), 0.01f, "20 × 0.15 to the left");
        }

        [Test]
        public void ViewYaw_IsSmoothed()
        {
            var m = new ChaseCameraModel();
            m.Step(Input(0f, 30f));
            m.Step(Input(0f, 30f, lean: 40f));
            Assert.Greater(m.LookYawDeg, 0f);
            Assert.Less(m.LookYawDeg, 2f, "first frame is only part of the way");
        }

        // ---------------------------------------------------------------- follow

        [Test]
        public void Follow_FromRest_ConvergesWithoutOvershoot()
        {
            var m = new ChaseCameraModel();
            m.Step(Input(-9.4f, 0f));                   // start 9.4 m further back
            float prevErr = float.MaxValue;
            CameraPose p = default;
            for (int i = 0; i < 400; i++)
            {
                p = m.Step(Input(0f, 0f));
                float err = MathUtil.Abs(p.Position.Z + 2.6f);
                Assert.LessOrEqual(err, prevErr + 1e-5f, "error shrinks monotonically");
                Assert.GreaterOrEqual(p.Position.Z, -12f - 1e-4f);
                Assert.LessOrEqual(p.Position.Z, -2.6f + 1e-4f, "no overshoot past the target");
                prevErr = err;
            }
            Assert.AreEqual(-2.6f, p.Position.Z, 1e-3f);
        }

        [TestCase(10f)] [TestCase(30f)] [TestCase(55f)] [TestCase(80f)]
        public void Follow_AtConstantSpeed_LagBelow0p4m(float speed)
        {
            var m = new ChaseCameraModel();
            float z = 0f;
            CameraPose p = default;
            ChaseCameraInput inp = default;
            for (int i = 0; i < 1200; i++)
            {
                z += speed * Dt;
                inp = Input(z, speed);
                p = m.Step(inp);
            }
            var ideal = m.IdealPosition(inp, m.AccelLagM);
            float lag = CamVec3.Distance(p.Position, ideal);
            Assert.Less(lag, 0.4f, $"lag {lag:0.000} m at {speed} m/s");
            float bound = m.SteadyStateLag(speed);
            Assert.Less(bound, 0.4f, "analytic bound too");
            Assert.LessOrEqual(lag, bound + 1e-3f, "the continuous-time bound is an upper bound of the discrete lag");
            float residualSpeed = speed * (1f - 0.85f);
            Assert.GreaterOrEqual(lag, bound - residualSpeed * Dt - 1e-3f, "and the discrete lag is at most half a step below it");
        }

        [Test]
        public void Follow_StaysBehindTheBike_WhileAccelerating()
        {
            var m = new ChaseCameraModel();
            float z = 0f, v = 0f;
            for (int i = 0; i < 600; i++)
            {
                v += 8f * Dt; z += v * Dt;
                var p = m.Step(Input(z, v, accel: 8f));
                var toBike = (new CamVec3(0f, 0f, z) - p.Position).Normalized;
                Assert.Greater(CamVec3.Dot(toBike, CamVec3.Forward), 0.8f, "camera is behind the bike");
                float dist = CamVec3.Distance(p.Position, new CamVec3(0f, 0f, z));
                Assert.Greater(dist, 2f); Assert.Less(dist, 7f);
            }
            Assert.Greater(m.AccelLagM, 0.3f, "acceleration lag pulled the camera back");
            Assert.LessOrEqual(m.AccelLagM, 0.6f + 1e-4f, "capped at 0.6 m");
        }

        [Test]
        public void AccelLag_BrakingBringsCameraCloser_Capped()
        {
            var m = new ChaseCameraModel();
            for (int i = 0; i < 300; i++) m.Step(Input(0f, 20f, accel: -15f));
            Assert.AreEqual(-0.3f, m.AccelLagM, 1e-3f);
        }

        [Test]
        public void Follow_ThroughACurve_StaysBehindAndNearIdeal()
        {
            var m = new ChaseCameraModel();
            float speed = 30f, headingDeg = 0f;
            var pos = CamVec3.Zero;
            for (int i = 0; i < 1800; i++)
            {
                headingDeg += 20f * Dt;                                        // 20°/s turn
                var fwd = CamVec3.Forward.RotatedAboutUp(headingDeg);
                var vel = fwd * speed;
                pos += vel * Dt;
                var inp = new ChaseCameraInput { BikePosition = pos, BikeForward = fwd, Velocity = vel, SpeedMs = speed, LeanDeg = 30f, Dt = Dt };
                var p = m.Step(inp);
                Assert.IsTrue(p.Position.IsFinite());
                if (i > 120)
                {
                    var toBike = (pos - p.Position).HorizontalOr(fwd);
                    Assert.Greater(CamVec3.Dot(toBike, fwd), 0.8f, $"behind the bike at step {i}");
                    float dist = CamVec3.Distance(p.Position, pos);
                    Assert.Greater(dist, 2f); Assert.Less(dist, 7f);
                }
            }
        }

        [Test]
        public void StableOverThousandsOfRandomSteps()
        {
            var m = new ChaseCameraModel();
            var rng = new Random(17);
            float z = 0f;
            for (int i = 0; i < 20000; i++)
            {
                float speed = (float)rng.NextDouble() * 90f;
                float dt = 0.005f + (float)rng.NextDouble() * 0.06f;
                z += speed * dt;
                var p = m.Step(Input(z, speed, lean: (float)(rng.NextDouble() * 120.0 - 60.0), pitch: (float)(rng.NextDouble() * 70.0), accel: (float)(rng.NextDouble() * 30.0 - 15.0), dt: dt));
                Assert.IsTrue(p.Position.IsFinite() && p.LookTarget.IsFinite());
                Assert.IsFalse(float.IsNaN(p.RollDeg) || float.IsNaN(p.FovDeg));
                Assert.LessOrEqual(MathUtil.Abs(p.RollDeg), 60f * ChaseCameraSettings.Default.LeanFollow + 1e-3f, "never rolls past 70 % of the largest lean fed in");
                Assert.Less(CamVec3.Distance(p.Position, new CamVec3(0f, 0f, z)), 12f, "never flies away");
            }
        }

        [Test]
        public void ZeroDt_HoldsThePose()
        {
            // Pausing (dt 0) in the middle of a lagging, leaning, accelerating ride must not move the picture.
            var m = new ChaseCameraModel();
            float z = 0f;
            CameraPose before = default;
            for (int i = 0; i < 30; i++) { z += 60f * Dt; before = m.Step(Input(z, 60f, lean: i * 1.5f, accel: 8f)); }
            Assert.Greater(CamVec3.Distance(before.Position, m.IdealPosition(Input(z, 60f, lean: 43.5f, accel: 8f), m.AccelLagM)), 0.05f, "the camera lags, so a snap would show");
            for (int i = 0; i < 3; i++)
            {
                var held = m.Step(Input(z, 60f, lean: 43.5f, accel: 8f, dt: 0f));
                Assert.AreEqual(0f, CamVec3.Distance(before.Position, held.Position), 1e-6f);
                Assert.AreEqual(0f, CamVec3.Distance(before.LookTarget, held.LookTarget), 1e-5f);
                Assert.AreEqual(before.RollDeg, held.RollDeg, 1e-6f);
            }
        }

        [Test]
        public void DegenerateForward_KeepsHeading()
        {
            var m = new ChaseCameraModel();
            m.Step(Input(0f, 10f));
            var inp = Input(0f, 10f);
            inp.BikeForward = CamVec3.Up;        // bike pointing straight up (loop-out)
            var p = m.Step(inp);
            Assert.IsTrue(p.Position.IsFinite());
            Assert.AreEqual(1f, m.Heading.Z, 1e-6f, "keeps the last valid heading");
        }

        [Test]
        public void Reset_SnapsAgainOnNextStep()
        {
            var m = new ChaseCameraModel();
            m.Step(Input(0f, 0f));
            m.Reset();
            Assert.IsFalse(m.Initialised);
            var p = m.Step(Input(100f, 0f));
            Assert.AreEqual(97.4f, p.Position.Z, 1e-3f);
        }

        [Test]
        public void Reset_CutsToTheLeanedPose()
        {
            var m = new ChaseCameraModel();
            m.Step(Input(0f, 30f));
            m.Reset();
            var p = m.Step(Input(500f, 30f, lean: 40f));
            Assert.AreEqual(28f, p.RollDeg, 1e-3f, "a cut does not roll in from level");
        }
    }
}

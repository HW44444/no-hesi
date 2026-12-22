using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Camera
{
    public class CrashCameraModelTests
    {
        const float Dt = 1f / 60f;

        static CrashCameraModel Begun(out CamVec3 focus)
        {
            focus = new CamVec3(100f, 0.3f, 500f);
            var m = new CrashCameraModel();
            m.Begin(focus + new CamVec3(0f, 1f, -3f), new CamVec3(0f, 0f, 40f), focus, CamVec3.Zero, new CamVec3(0f, 0f, 40f), 70f);
            return m;
        }

        [Test]
        public void FreeFlight_KeepsWorldVelocityFor0p3s()
        {
            var m = Begun(out var focus);
            var start = m.Position;
            float t = 0f;
            CameraPose p = default;
            while (t < 0.27f) { p = m.Step(focus, Dt); t += Dt; }
            Assert.IsTrue(m.InFreeFlight);
            float travelled = p.Position.Z - start.Z;
            // integrated decaying velocity: v0 (1 - e^{-λt}) / λ with λ = 4, t ≈ 0.28
            float expected = 40f * (1f - MathUtil.Exp(-4f * t)) / 4f;
            Assert.AreEqual(expected, travelled, 0.8f);
            Assert.Greater(travelled, 4.5f, "the camera really flies on");
            Assert.AreEqual(70f, p.FovDeg, 1e-5f, "no zoom during free flight");
        }

        [Test]
        public void Orbit_SettlesOnRadius_ZoomsAndNarrowsFov()
        {
            var m = Begun(out var focus);
            CameraPose p = default;
            for (int i = 0; i < 60 * 6; i++) p = m.Step(focus, Dt);
            Assert.IsFalse(m.InFreeFlight);
            float horiz = (p.Position - focus).HorizontalOr(CamVec3.Forward).Magnitude;
            var rel = p.Position - focus;
            float r = MathUtil.Sqrt(rel.X * rel.X + rel.Z * rel.Z);
            Assert.AreEqual(4.5f, r, 0.3f, "slow zoom reached the end radius");
            Assert.AreEqual(2.2f, rel.Y, 0.2f, "orbit height");
            Assert.AreEqual(50f, p.FovDeg, 1e-3f, "FOV narrowed");
            Assert.AreEqual(focus.Y + 0.4f, p.LookTarget.Y, 1e-3f);
            Assert.AreEqual(1f, horiz, 1e-5f);
        }

        [Test]
        public void Orbit_AngleAdvancesSteadily_And_RadiusShrinksMonotonically()
        {
            var m = Begun(out var focus);
            for (int i = 0; i < 60; i++) m.Step(focus, Dt);           // past the free flight
            float prevAngle = m.OrbitAngleDeg;
            float total = 0f;
            for (int i = 0; i < 300; i++)
            {
                m.Step(focus, Dt);
                float d = MathUtil.DeltaAngle(prevAngle, m.OrbitAngleDeg);
                Assert.AreEqual(18f * Dt, d, 1e-3f, "18°/s");
                total += d;
                prevAngle = m.OrbitAngleDeg;
            }
            Assert.AreEqual(90f, total, 0.5f);
            float prevR = float.MaxValue;
            for (float t = 0f; t <= 3f; t += 0.1f) { float r = m.Radius(t); Assert.LessOrEqual(r, prevR + 1e-6f); prevR = r; }
            Assert.AreEqual(7f, m.Radius(0f), 1e-6f);
            Assert.AreEqual(4.5f, m.Radius(2.5f), 1e-6f);
            Assert.AreEqual(4.5f, m.Radius(10f), 1e-6f);
        }

        [Test]
        public void Begin_StartsOrbitFromCurrentDirection_NoJump()
        {
            var focus = new CamVec3(0f, 0f, 0f);
            var m = new CrashCameraModel();
            m.Begin(new CamVec3(0f, 1f, -5f), CamVec3.Zero, focus, CamVec3.Zero, CamVec3.Zero, 65f);
            Assert.AreEqual(-90f, m.OrbitAngleDeg, 1e-3f, "camera behind (−Z) → angle −90°");
            var pt = m.OrbitPoint(m.OrbitAngleDeg, 0f);
            Assert.AreEqual(0f, pt.X, 1e-4f);
            Assert.AreEqual(-7f, pt.Z, 1e-4f, "orbit starts on the same side as the camera");
            var p = m.Step(focus, 0.02f);
            Assert.Less(CamVec3.Distance(p.Position, new CamVec3(0f, 1f, -5f)), 0.05f, "first step barely moves");
        }

        [Test]
        public void FollowsAMovingFocus_SmoothlyAndStably()
        {
            var m = Begun(out var focus);
            CameraPose p = default;
            for (int i = 0; i < 2000; i++)
            {
                focus += new CamVec3(0.2f * Dt, 0f, 3f * Dt);               // sliding rider
                focus.Y = 0.3f + 0.2f * MathUtil.Sin(i * 0.5f);              // jittery ragdoll height
                p = m.Step(focus, Dt);
                Assert.IsTrue(p.Position.IsFinite() && p.LookTarget.IsFinite());
                if (i > 400) Assert.Less(CamVec3.Distance(p.Position, focus), 12f);
            }
            Assert.Less(CamVec3.Distance(m.Focus, focus), 0.5f, "smoothed focus keeps up");
        }

        [TestCase(20f)] [TestCase(40f)]
        public void Orbit_TravelsWithARiderSlidingAtSpeed(float v)
        {
            // A rider thrown at 40 m/s is still sliding when the summary comes up: the camera has to keep them in shot.
            var focus = new CamVec3(0f, 0.3f, 0f);
            var vel = new CamVec3(0f, 0f, v);
            var m = new CrashCameraModel();
            m.Begin(new CamVec3(0f, 1.6f, -3f), vel, focus, vel, vel, 70f);
            for (int i = 0; i < 150; i++)
            {
                vel.Z = MathUtil.Max(0f, vel.Z - 6f * Dt);
                focus += vel * Dt;
                var p = m.Step(focus, Dt);
                Assert.Less(CamVec3.Distance(m.Focus, focus), 0.5f, $"the smoothed focus stays on the rider at step {i}");
                Assert.Less(CamVec3.Distance(p.Position, focus), 12f, $"and so does the camera at step {i}");
            }
            Assert.Less(CamVec3.Distance(m.Position, focus), 7f, "settled on the orbit while the rider still moves");
        }

        [Test]
        public void Focus_RecoversFromAnAbruptStop()
        {
            var focus = new CamVec3(0f, 0.3f, 0f);
            var m = new CrashCameraModel();
            m.Begin(new CamVec3(0f, 1.6f, -3f), new CamVec3(0f, 0f, 40f), focus, new CamVec3(0f, 0f, 40f), new CamVec3(0f, 0f, 40f), 70f);
            for (int i = 0; i < 90; i++) { m.Step(focus, Dt); Assert.Less(CamVec3.Distance(m.Focus, focus), 2.5f); }
            Assert.Less(CamVec3.Distance(m.Focus, focus), 0.05f);
        }

        [Test]
        public void Orbit_StartsWhereTheFlightEnded_NeverBackThroughTheRider()
        {
            // The rider stopped dead against the truck; the camera flew past.
            var m = Begun(out var focus);
            CameraPose p = default;
            while (m.InFreeFlight) p = m.Step(focus, Dt);
            Assert.Greater(p.Position.Z, focus.Z + 2f, "flew past the focus");
            for (int i = 0; i < 200; i++)
            {
                p = m.Step(focus, Dt);
                var rel = p.Position - focus; rel.Y = 0f;
                Assert.Greater(rel.Magnitude, 2f, "does not swing back over the rider");
            }
        }

        [Test]
        public void Block_StopsTheFlight()
        {
            var m = Begun(out var focus);
            m.Step(focus, Dt);
            var wall = m.Position;
            m.Block(wall);
            for (int i = 0; i < 12; i++) Assert.AreEqual(0f, CamVec3.Distance(wall, m.Step(focus, Dt).Position), 1e-5f, "stays at the wall until the orbit starts");
            Assert.IsTrue(m.InFreeFlight);
        }

        [Test]
        public void AfterAnImpact_BacksOffTheWayTheRiderCame()
        {
            // The rider stopped 1.5 m before the wall the camera then ran into, and bounces back: orbiting from the camera's
            // side of the rider, or "behind" the bounce, would press the camera into the wall.
            var focus = new CamVec3(0f, 0.3f, 0f);
            var bounce = new CamVec3(0f, 0f, -3f);
            var north = new CamVec3(0f, 0f, 40f);
            var m = new CrashCameraModel();
            m.Begin(new CamVec3(0f, 1.6f, -3f), north, focus, bounce, north, 70f);
            while (m.InFreeFlight)
            {
                m.Step(focus, Dt);
                if (m.Position.Z > 1.25f) m.Block(new CamVec3(0f, 1.6f, 1.25f));
            }
            CameraPose p = default;
            for (int i = 0; i < 60; i++) p = m.Step(focus, Dt);
            Assert.Less(p.Position.Z, -4f);

            // The same out of the helmet.
            m.Begin(focus + new CamVec3(0f, 0.4f, 0.2f), bounce, focus, bounce, north, 85f, freeFlight: false);
            for (int i = 0; i < 60; i++) p = m.Step(focus, Dt);
            Assert.Less(p.Position.Z, -4f);
        }

        [Test]
        public void WithoutFreeFlight_LeavesTheRidersHeadBackwards()
        {
            // Out of the helmet: the camera is on top of the focus, the rider slides north.
            var focus = new CamVec3(0f, 0.5f, 0f);
            var vel = new CamVec3(0f, 0f, 15f);
            var m = new CrashCameraModel();
            m.Begin(focus + new CamVec3(0.1f, 0.5f, 0.2f), vel, focus, vel, vel, 85f, freeFlight: false);
            Assert.IsFalse(m.InFreeFlight);
            Assert.AreEqual(-90f, m.OrbitAngleDeg, 1e-3f, "orbits from behind the sliding rider");
            CameraPose p = default;
            for (int i = 0; i < 45; i++) { focus += vel * Dt; p = m.Step(focus, Dt); }
            Assert.Less(p.Position.Z, focus.Z - 4f, "backed off behind the rider");
            Assert.Less(p.FovDeg, 85f, "zooming in from the helmet's FOV");
        }

        [Test]
        public void ZeroDt_HoldsThePose()
        {
            var m = Begun(out var focus);
            for (int i = 0; i < 40; i++) m.Step(focus, Dt);
            var p0 = m.Step(focus, Dt);
            var p1 = m.Step(focus + new CamVec3(1f, 0f, 0f), 0f);
            Assert.AreEqual(0f, CamVec3.Distance(p0.Position, p1.Position), 1e-6f);
            Assert.AreEqual(0f, CamVec3.Distance(p0.LookTarget, p1.LookTarget), 1e-6f);
        }

        [Test]
        public void Inactive_ReturnsLastPose_WithoutAdvancing()
        {
            var m = Begun(out var focus);
            m.Step(focus, Dt);
            m.End();
            Assert.IsFalse(m.Active);
            float e = m.Elapsed;
            var p = m.Step(focus, Dt);
            Assert.AreEqual(e, m.Elapsed);
            Assert.AreEqual(m.Position.Z, p.Position.Z);
        }

        [Test]
        public void ZeroAndNegativeDt_AreHarmless()
        {
            var m = Begun(out var focus);
            var p0 = m.Step(focus, 0f);
            var p1 = m.Step(focus, -1f);
            Assert.AreEqual(p0.Position.Z, p1.Position.Z, 1e-6f);
            Assert.IsTrue(p1.Position.IsFinite());
        }
    }
}

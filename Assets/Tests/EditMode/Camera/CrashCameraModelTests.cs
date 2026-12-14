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
            m.Begin(focus + new CamVec3(0f, 1f, -3f), new CamVec3(0f, 0f, 40f), focus, 70f);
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
            m.Begin(new CamVec3(0f, 1f, -5f), CamVec3.Zero, focus, 65f);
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

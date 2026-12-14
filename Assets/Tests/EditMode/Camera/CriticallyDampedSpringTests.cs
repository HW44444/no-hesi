using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Camera
{
    public class CriticallyDampedSpringTests
    {
        [Test]
        public void FromRest_ConvergesMonotonically_NoOvershoot()
        {
            float x = 10f, v = 0f, prev = x;
            for (int i = 0; i < 400; i++)
            {
                CriticallyDampedSpring.Step(ref x, ref v, 0f, 12f, 0.0166f);
                Assert.LessOrEqual(x, prev + 1e-6f, "never moves away");
                Assert.GreaterOrEqual(x, -1e-5f, "never overshoots the target");
                prev = x;
            }
            Assert.AreEqual(0f, x, 1e-3f);
            Assert.AreEqual(0f, v, 1e-3f);
        }

        [Test]
        public void MatchesClosedFormSolution()
        {
            // e(t) = (e0 + (v0 + w e0) t) exp(-w t), independent of step size
            float e0 = 3f, v0 = -2f, w = 7f, t = 0.8f;
            float xa = e0, va = v0;
            for (int i = 0; i < 80; i++) CriticallyDampedSpring.Step(ref xa, ref va, 0f, w, t / 80f);
            float xb = e0, vb = v0;
            CriticallyDampedSpring.Step(ref xb, ref vb, 0f, w, t);
            float expected = (e0 + (v0 + w * e0) * t) * MathUtil.Exp(-w * t);
            Assert.AreEqual(expected, xa, 1e-4f, "many small steps");
            Assert.AreEqual(expected, xb, 1e-4f, "one big step (exact integration)");
            Assert.AreEqual(xa, xb, 1e-4f);
        }

        [TestCase(0.001f)] [TestCase(0.0166f)] [TestCase(0.1f)] [TestCase(1f)] [TestCase(5f)]
        public void StableForAnyStepAndStiffness(float dt)
        {
            float x = 100f, v = 50f;
            for (int i = 0; i < 2000; i++)
            {
                CriticallyDampedSpring.Step(ref x, ref v, 1f, 400f, dt);
                Assert.IsFalse(float.IsNaN(x) || float.IsInfinity(x));
                Assert.LessOrEqual(MathUtil.Abs(x - 1f), 200f, "bounded");
            }
            Assert.AreEqual(1f, x, 1e-3f);
        }

        [Test]
        public void SteadyStateLag_MatchesTheory()
        {
            // A target moving at constant speed: the follower lags by 2 v / omega.
            float speed = 30f, w = 20f;
            float x = 0f, v = 0f, target = 0f, dt = 0.005f;
            for (int i = 0; i < 4000; i++)
            {
                target += speed * dt;
                CriticallyDampedSpring.Step(ref x, ref v, target, w, dt);
            }
            float lag = target - x;
            // The discrete scheme advances the target before each step, so it sits half a step ahead of the continuous solution.
            float expected = CriticallyDampedSpring.SteadyStateLag(speed, w) - speed * dt * 0.5f;
            Assert.AreEqual(3f, CriticallyDampedSpring.SteadyStateLag(speed, w), 1e-5f);
            Assert.AreEqual(expected, lag, 0.02f);
            Assert.LessOrEqual(lag, CriticallyDampedSpring.SteadyStateLag(speed, w), "the continuous bound is an upper bound");
        }

        [Test]
        public void Vector_StepsEachAxis()
        {
            var x = new CamVec3(1f, 2f, 3f);
            var v = CamVec3.Zero;
            for (int i = 0; i < 300; i++) CriticallyDampedSpring.Step(ref x, ref v, new CamVec3(-1f, 0f, 5f), 15f, 0.02f);
            Assert.AreEqual(-1f, x.X, 1e-3f);
            Assert.AreEqual(0f, x.Y, 1e-3f);
            Assert.AreEqual(5f, x.Z, 1e-3f);
        }

        [Test]
        public void ZeroDtOrOmega_DoNothingHarmful()
        {
            float x = 2f, v = 1f;
            CriticallyDampedSpring.Step(ref x, ref v, 0f, 10f, 0f);
            Assert.AreEqual(2f, x); Assert.AreEqual(1f, v);
            CriticallyDampedSpring.Step(ref x, ref v, 0f, 0f, 0.1f);
            Assert.AreEqual(2f, x); Assert.AreEqual(0f, v);
        }

        [Test]
        public void CamVec3_CrossMatchesUnityConvention()
        {
            var r = CamVec3.Cross(CamVec3.Up, CamVec3.Forward);
            Assert.AreEqual(1f, r.X, 1e-6f); Assert.AreEqual(0f, r.Y, 1e-6f); Assert.AreEqual(0f, r.Z, 1e-6f);
            var rot = CamVec3.Forward.RotatedAboutUp(90f);
            Assert.AreEqual(1f, rot.X, 1e-5f); Assert.AreEqual(0f, rot.Z, 1e-5f);
            Assert.AreEqual(5f, new CamVec3(3f, 4f, 0f).Magnitude, 1e-6f);
            var h = new CamVec3(0f, 5f, 0f).HorizontalOr(CamVec3.Right);
            Assert.AreEqual(1f, h.X, 1e-6f);
        }
    }
}

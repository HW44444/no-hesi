using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Crash
{
    /// <summary>The swing-twist split the ragdoll uses to open its joint limits around the pose it is released in.</summary>
    public class JointLimitMathTests
    {
        struct Q { public float X, Y, Z, W; }

        static Q AxisAngle(float ax, float ay, float az, float deg)
        {
            float len = MathUtil.Sqrt(ax * ax + ay * ay + az * az);
            float half = deg * MathUtil.Deg2Rad * 0.5f, s = MathUtil.Sin(half) / len;
            return new Q { X = ax * s, Y = ay * s, Z = az * s, W = MathUtil.Cos(half) };
        }

        static Q Mul(Q a, Q b) => new Q
        {
            X = a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
            Y = a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
            Z = a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
            W = a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z,
        };

        static void Split(Q q, out float twist, out float swingY, out float swingZ)
            => JointLimitMath.SwingTwistX(q.X, q.Y, q.Z, q.W, out twist, out swingY, out swingZ);

        [Test]
        public void Identity_HasNoTwistAndNoSwing()
        {
            Split(new Q { W = 1f }, out float t, out float y, out float z);
            Assert.AreEqual(0f, t, 1e-5f); Assert.AreEqual(0f, y, 1e-5f); Assert.AreEqual(0f, z, 1e-5f);
            JointLimitMath.SwingTwistX(0f, 0f, 0f, 0f, out t, out y, out z);
            Assert.AreEqual(0f, t + y + z, 1e-6f, "a zero quaternion is treated as no rotation");
        }

        [TestCase(35f)]
        [TestCase(-20f)]
        [TestCase(120f)]
        [TestCase(-135f)]
        [TestCase(179f)]
        public void PureTwist_IsAllTwist(float deg)
        {
            Split(AxisAngle(1f, 0f, 0f, deg), out float t, out float y, out float z);
            Assert.AreEqual(deg, t, 1e-3f);
            Assert.AreEqual(0f, y, 1e-3f);
            Assert.AreEqual(0f, z, 1e-3f);
        }

        [TestCase(0f, 1f, 30f)]
        [TestCase(1f, 0f, -48f)]
        [TestCase(1f, 1f, 60f)]
        [TestCase(-2f, 1f, 150f)]
        public void PureSwing_IsItsRotationVector(float ay, float az, float deg)
        {
            Split(AxisAngle(0f, ay, az, deg), out float t, out float y, out float z);
            float len = MathUtil.Sqrt(ay * ay + az * az);
            Assert.AreEqual(0f, t, 1e-3f, "no twist");
            Assert.AreEqual(deg * ay / len, y, 1e-3f);
            Assert.AreEqual(deg * az / len, z, 1e-3f);
            Assert.AreEqual(MathUtil.Abs(deg), MathUtil.Sqrt(y * y + z * z), 1e-3f, "the swing angle is the norm");
        }

        [Test]
        public void SwingTimesTwist_IsRecovered()
        {
            for (float twist = -150f; twist <= 150f; twist += 37f)
                for (float swing = 5f; swing <= 140f; swing += 27f)
                    for (float dir = 0f; dir < 360f; dir += 45f)
                    {
                        float ay = MathUtil.Cos(dir * MathUtil.Deg2Rad), az = MathUtil.Sin(dir * MathUtil.Deg2Rad);
                        var q = Mul(AxisAngle(0f, ay, az, swing), AxisAngle(1f, 0f, 0f, twist));
                        Split(q, out float t, out float y, out float z);
                        string at = "twist " + twist + " swing " + swing + " dir " + dir;
                        Assert.AreEqual(twist, t, 2e-2f, at);
                        Assert.AreEqual(swing * ay, y, 2e-2f, at);
                        Assert.AreEqual(swing * az, z, 2e-2f, at);
                    }
        }

        [Test]
        public void NegatedAndScaledQuaternion_GiveTheSameAnswer()
        {
            var q = Mul(AxisAngle(0f, 0.3f, 1f, 50f), AxisAngle(1f, 0f, 0f, -70f));
            Split(q, out float t, out float y, out float z);
            Split(new Q { X = -q.X, Y = -q.Y, Z = -q.Z, W = -q.W }, out float t2, out float y2, out float z2);
            Assert.AreEqual(t, t2, 1e-3f); Assert.AreEqual(y, y2, 1e-3f); Assert.AreEqual(z, z2, 1e-3f);
            Split(new Q { X = q.X * 3f, Y = q.Y * 3f, Z = q.Z * 3f, W = q.W * 3f }, out t2, out y2, out z2);
            Assert.AreEqual(t, t2, 1e-3f); Assert.AreEqual(y, y2, 1e-3f); Assert.AreEqual(z, z2, 1e-3f);
        }

        [Test]
        public void TheInverseRotation_HasTheSameSwingAngle_AndTheOppositeTwist()
        {
            // The engine measures the parent relative to the child (the inverse). The swing's size is the same either way;
            // how it splits between the two cone axes is not, which is why the ragdoll decomposes the engine's quaternion.
            var q = Mul(AxisAngle(0f, 1f, 0.4f, 40f), AxisAngle(1f, 0f, 0f, 65f));
            Split(q, out float t, out float y, out float z);
            Split(new Q { X = -q.X, Y = -q.Y, Z = -q.Z, W = q.W }, out float ti, out float yi, out float zi);
            Assert.AreEqual(-t, ti, 1e-3f);
            Assert.AreEqual(MathUtil.Sqrt(y * y + z * z), MathUtil.Sqrt(yi * yi + zi * zi), 1e-3f);
            Assert.Greater(MathUtil.Abs(MathUtil.Abs(y) - MathUtil.Abs(yi)), 1f, "the split differs once there is twist");
        }

        [Test]
        public void HalfTurnSwing_HasNoTwistPart()
        {
            Split(AxisAngle(0f, 1f, 0f, 180f), out float t, out float y, out float z);
            Assert.AreEqual(0f, t, 1e-3f);
            Assert.AreEqual(180f, MathUtil.Abs(y), 1e-2f);
            Assert.AreEqual(0f, z, 1e-2f);
        }

        // ---- cone ----

        [Test]
        public void Cone_PoseInside_NeedsNoOpening()
        {
            Assert.AreEqual(1f, JointLimitMath.ConeOpenFactor(0f, 0f, 40f, 20f, 3f), 1e-6f);
            Assert.AreEqual(1f, JointLimitMath.ConeOpenFactor(39f, 0f, 40f, 20f, 3f), 1e-6f);
            Assert.AreEqual(1f, JointLimitMath.ConeOpenFactor(20f, 15f, 40f, 20f, 3f), 1e-6f, "(0.5)² + (0.75)² < 1");
            Assert.AreEqual(1f, JointLimitMath.ConeOpenFactor(-20f, -15f, 40f, 20f, 3f), 1e-6f, "signs do not matter");
        }

        [Test]
        public void Cone_TheRidingHips_AreOutsideTheOldLimits_AndInsideTheNewOnes()
        {
            // Sitting right back, the mounted hips swing about 28.6° sideways and 18.4° about the thigh's own axis. Each
            // angle alone is within the old limits of 40 / 20, but the cone is an ELLIPSE and the pose is 1.17 times
            // outside it; with 40 / 35 it is inside.
            Assert.AreEqual(1.165f, JointLimitMath.ConeOpenFactor(28.6f, 18.4f, 40f, 20f, 0f), 0.01f);
            Assert.AreEqual(1f, JointLimitMath.ConeOpenFactor(28.6f, 18.4f, 40f, 35f, 3f), 1e-6f);
            // The shoulders reaching for the bars (36° / 44°) against 80 / 40 and against 80 / 70.
            Assert.Greater(JointLimitMath.ConeOpenFactor(36.2f, 44.1f, 80f, 40f, 0f), 1.15f);
            Assert.AreEqual(1f, JointLimitMath.ConeOpenFactor(36.2f, 44.1f, 80f, 70f, 3f), 1e-6f);
        }

        [Test]
        public void Cone_OpenedByTheFactor_ContainsThePoseWithTheMargin()
        {
            float[][] cases =
            {
                new[] { 48f, 31f, 35f, 30f }, new[] { 53f, 10f, 45f, 30f }, new[] { 60f, 63f, 80f, 40f },
                new[] { 5f, 82f, 80f, 40f }, new[] { 12f, 0f, 5f, 5f }, new[] { 0f, 9f, 5f, 5f },
            };
            foreach (var c in cases)
            {
                const float margin = 3f;
                float k = JointLimitMath.ConeOpenFactor(c[0], c[1], c[2], c[3], margin);
                Assert.Greater(k, 1f);
                // Push the pose 'margin' further out along its own direction: it is then exactly on the opened ellipse.
                float angle = MathUtil.Sqrt(c[0] * c[0] + c[1] * c[1]);
                float a = c[0] * (angle + margin) / angle, b = c[1] * (angle + margin) / angle;
                float on = MathUtil.Sqrt((a / (c[2] * k)) * (a / (c[2] * k)) + (b / (c[3] * k)) * (b / (c[3] * k)));
                Assert.AreEqual(1f, on, 1e-4f, c[0] + "/" + c[1] + " in " + c[2] + "/" + c[3]);
                // And the pose itself is strictly inside.
                float inside = MathUtil.Sqrt((c[0] / (c[2] * k)) * (c[0] / (c[2] * k)) + (c[1] / (c[3] * k)) * (c[1] / (c[3] * k)));
                Assert.Less(inside, 1f);
            }
        }

        [Test]
        public void Cone_FactorGrowsWithThePose_AndSurvivesZeroLimits()
        {
            float prev = 0f;
            for (float a = 0f; a <= 170f; a += 5f)
            {
                float k = JointLimitMath.ConeOpenFactor(a, a * 0.5f, 40f, 20f, 3f);
                Assert.GreaterOrEqual(k, prev - 1e-5f);
                Assert.GreaterOrEqual(k, 1f);
                prev = k;
            }
            float zero = JointLimitMath.ConeOpenFactor(10f, 10f, 0f, 0f, 3f);
            Assert.IsFalse(float.IsNaN(zero) || float.IsInfinity(zero));
            Assert.Greater(zero, 1f);
        }
    }
}

using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Crash
{
    public class TwoBoneIkTests
    {
        static PhysicsVec3 V(float x, float y, float z) => new PhysicsVec3(x, y, z);

        [TestCase(0.3f, 0.28f, 0.45f)]
        [TestCase(0.44f, 0.44f, 0.6f)]
        [TestCase(0.44f, 0.44f, 0.2f)]
        [TestCase(0.3f, 0.5f, 0.55f)]
        public void ReachableTarget_PreservesBothBoneLengths(float a, float b, float dist)
        {
            var root = V(0f, 1f, 0f);
            var target = root + V(0.1f, -0.6f, 0.4f) * (dist / V(0.1f, -0.6f, 0.4f).Magnitude);
            var pole = root + V(0f, 0f, 1f);
            var joint = TwoBoneIk.Solve(root, target, pole, a, b);
            Assert.AreEqual(a, (joint - root).Magnitude, 1e-4f);
            Assert.AreEqual(b, (target - joint).Magnitude, 1e-4f);
        }

        [Test]
        public void Joint_BendsTowardsThePole()
        {
            var root = V(0f, 0f, 0f);
            var target = V(0f, -0.5f, 0f);
            var forwardPole = V(0f, -0.25f, 1f);
            var backPole = V(0f, -0.25f, -1f);
            var jf = TwoBoneIk.Solve(root, target, forwardPole, 0.4f, 0.4f);
            var jb = TwoBoneIk.Solve(root, target, backPole, 0.4f, 0.4f);
            Assert.Greater(jf.Z, 0.1f);
            Assert.Less(jb.Z, -0.1f);
            Assert.AreEqual(jf.Y, jb.Y, 1e-5f, "same bend amount, mirrored");
        }

        [Test]
        public void UnreachableTarget_StraightLineTowardsIt()
        {
            var root = V(0f, 0f, 0f);
            var target = V(0f, 0f, 5f);
            var joint = TwoBoneIk.Solve(root, target, V(0f, 1f, 2f), 0.4f, 0.4f);
            Assert.AreEqual(0.4f, joint.Magnitude, 1e-4f);
            Assert.AreEqual(0.4f, joint.Z, 1e-3f, "along the chain direction");
            Assert.Less(MathUtil.Abs(joint.Y), 0.03f);
        }

        [Test]
        public void TargetAtTheRoot_StillGivesAFiniteJoint()
        {
            var root = V(1f, 2f, 3f);
            var joint = TwoBoneIk.Solve(root, root, root + V(0f, 0f, 1f), 0.4f, 0.4f);
            Assert.IsFalse(float.IsNaN(joint.X) || float.IsNaN(joint.Y) || float.IsNaN(joint.Z));
            Assert.AreEqual(0.4f, (joint - root).Magnitude, 1e-4f);
        }

        [Test]
        public void PoleOnTheChainLine_FallsBackToAPerpendicular()
        {
            var root = V(0f, 0f, 0f);
            var target = V(0f, -0.5f, 0f);
            var joint = TwoBoneIk.Solve(root, target, V(0f, -2f, 0f), 0.4f, 0.4f);
            Assert.AreEqual(0.4f, joint.Magnitude, 1e-4f);
            Assert.AreEqual(0.4f, (target - joint).Magnitude, 1e-4f);
        }

        [Test]
        public void Stable_AcrossThousandsOfMovingTargets()
        {
            var root = V(0f, 1f, 0f);
            var pole = V(0.3f, 1f, 1f);
            PhysicsVec3 Target(int k)
            {
                float t = k * 0.001f;
                return V(0.2f + 0.05f * MathUtil.Sin(t * 7f), 0.6f + 0.05f * MathUtil.Cos(t * 5f), 0.4f + 0.03f * MathUtil.Sin(t * 3f));
            }
            PhysicsVec3 prev = TwoBoneIk.Solve(root, Target(0), pole, 0.3f, 0.28f);
            for (int k = 1; k < 5000; k++)
            {
                var j = TwoBoneIk.Solve(root, Target(k), pole, 0.3f, 0.28f);
                Assert.Less((j - prev).Magnitude, 0.01f, "the elbow must move smoothly; step " + k);
                prev = j;
            }
        }

        [Test]
        public void CrashVec_Helpers()
        {
            Assert.AreEqual(0f, CrashVec.Dot(V(1f, 0f, 0f), V(0f, 1f, 0f)), 1e-6f);
            var c = CrashVec.Cross(V(1f, 0f, 0f), V(0f, 1f, 0f));
            Assert.AreEqual(1f, c.Z, 1e-6f);
            Assert.AreEqual(1f, CrashVec.Normalized(V(0f, 0f, 9f)).Z, 1e-6f);
            Assert.AreEqual(0f, CrashVec.Normalized(PhysicsVec3.Zero).Magnitude, 1e-6f);
            foreach (var d in new[] { V(0f, 1f, 0f), V(1f, 0f, 0f), V(0f, 0f, 1f), V(0.3f, 0.9f, 0.2f) })
            {
                var p = CrashVec.AnyPerpendicular(d);
                Assert.AreEqual(1f, p.Magnitude, 1e-5f);
                Assert.AreEqual(0f, CrashVec.Dot(p, d), 1e-5f);
            }
        }
    }

    public class RiderPoseModelTests
    {
        readonly RiderPoseModel model = new RiderPoseModel();

        [Test]
        public void WeightForward_LeansTheTorsoForward_AndSlidesThePelvisForward()
        {
            var neutral = model.Compute(0f, 0f, 20f);
            var forward = model.Compute(1f, 0f, 20f);
            Assert.Greater(forward.TorsoPitchDeg, neutral.TorsoPitchDeg);
            Assert.Greater(forward.PelvisOffset.Z, neutral.PelvisOffset.Z);
            Assert.AreEqual(0f, forward.PelvisOffset.Y, 1e-6f, "no tuck drop when forward");
        }

        [Test]
        public void WeightBack_TucksLowAndBack()
        {
            var neutral = model.Compute(0f, 0f, 20f);
            var back = model.Compute(-1f, 0f, 20f);
            Assert.Less(back.TorsoPitchDeg, neutral.TorsoPitchDeg);
            Assert.Less(back.PelvisOffset.Z, neutral.PelvisOffset.Z);
            Assert.Less(back.PelvisOffset.Y, neutral.PelvisOffset.Y, "lower");
            Assert.AreEqual(-RiderPoseModel.Settings.Default.TuckDropM, back.PelvisOffset.Y, 1e-6f);
        }

        [Test]
        public void TorsoPitch_IsMonotonicInWeight()
        {
            float prev = -999f;
            for (float w = -1f; w <= 1f; w += 0.05f)
            {
                var o = model.Compute(w, 0f, 20f);
                Assert.GreaterOrEqual(o.TorsoPitchDeg, prev - 1e-5f);
                prev = o.TorsoPitchDeg;
            }
        }

        [Test]
        public void Lean_HangsTheTorsoIn_AndCounterRollsTheHead()
        {
            var right = model.Compute(0f, 50f, 25f);
            var left = model.Compute(0f, -50f, 25f);
            Assert.AreEqual(15f, right.TorsoRollDeg, 1e-4f, "30 % hang-off");
            Assert.AreEqual(-right.TorsoRollDeg, left.TorsoRollDeg, 1e-5f);
            // World head roll = bike lean + torso roll + head roll should equal 40 % of the lean.
            float worldHeadRoll = 50f + right.TorsoRollDeg + right.HeadRollDeg;
            Assert.AreEqual(20f, worldHeadRoll, 1e-4f);
            Assert.Greater(right.HeadYawDeg, 0f, "looks into the corner");
            Assert.AreEqual(-right.HeadYawDeg, left.HeadYawDeg, 1e-5f);
        }

        [Test]
        public void Head_LooksAhead()
        {
            var o = model.Compute(0.5f, 0f, 20f);
            Assert.Less(o.HeadPitchDeg, 0f, "pitches back relative to the torso");
            Assert.AreEqual(-o.TorsoPitchDeg * 0.85f, o.HeadPitchDeg, 1e-5f);
        }

        [Test]
        public void HighSpeed_AutoTucks_UnlessTheRiderSitsBack()
        {
            var slow = model.Compute(0f, 0f, 20f);
            var fast = model.Compute(0f, 0f, 60f);
            var half = model.Compute(0f, 0f, 47.5f);
            Assert.Greater(fast.TorsoPitchDeg, slow.TorsoPitchDeg);
            Assert.Greater(half.TorsoPitchDeg, slow.TorsoPitchDeg);
            Assert.Less(half.TorsoPitchDeg, fast.TorsoPitchDeg);
            Assert.AreEqual(model.Compute(-1f, 0f, 20f).TorsoPitchDeg, model.Compute(-1f, 0f, 60f).TorsoPitchDeg, 1e-5f, "sitting back cancels the tuck");
        }

        [Test]
        public void Inputs_AreClamped_AndOutputsBounded()
        {
            var a = model.Compute(5f, 0f, 0f);
            var b = model.Compute(1f, 0f, 0f);
            Assert.AreEqual(a.TorsoPitchDeg, b.TorsoPitchDeg, 1e-6f);
            for (float w = -1f; w <= 1f; w += 0.25f)
                for (float lean = -60f; lean <= 60f; lean += 20f)
                    for (float v = 0f; v <= 90f; v += 30f)
                    {
                        var o = model.Compute(w, lean, v);
                        Assert.LessOrEqual(MathUtil.Abs(o.TorsoPitchDeg), 75f);
                        Assert.LessOrEqual(MathUtil.Abs(o.TorsoRollDeg), 60f);
                        Assert.LessOrEqual(MathUtil.Abs(o.HeadRollDeg), 90f);
                    }
        }

        [Test]
        public void CustomSettings_AreHonoured()
        {
            var s = RiderPoseModel.Settings.Default;
            s.BaseTorsoPitchDeg = 10f; s.ForwardPitchDeg = 5f; s.HangOffFraction = 0f;
            var m = new RiderPoseModel(s);
            Assert.AreEqual(15f, m.Compute(1f, 30f, 10f).TorsoPitchDeg, 1e-5f);
            Assert.AreEqual(0f, m.Compute(1f, 30f, 10f).TorsoRollDeg, 1e-5f);
        }
    }
}

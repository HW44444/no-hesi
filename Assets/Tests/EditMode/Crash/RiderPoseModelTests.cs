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

        // ---- SolveAbove: the middle joint kept clear of the road ----
        static readonly PhysicsVec3 Up = new PhysicsVec3(0f, 1f, 0f);

        [Test]
        public void SolveAbove_WithNothingInTheWay_IsSolve()
        {
            var root = V(0.1f, 0.8f, -0.1f);
            var target = V(0.3f, 0.4f, -0.2f);
            var pole = root + V(0.15f, 0.2f, 0.6f);
            var plain = TwoBoneIk.Solve(root, target, pole, 0.43f, 0.42f);
            var floored = TwoBoneIk.SolveAbove(root, target, pole, 0.43f, 0.42f, Up, 0.1f);
            var noFloor = TwoBoneIk.SolveAbove(root, target, pole, 0.43f, 0.42f, Up, float.NegativeInfinity);
            Assert.AreEqual(plain.X, floored.X, 1e-6f); Assert.AreEqual(plain.Y, floored.Y, 1e-6f); Assert.AreEqual(plain.Z, floored.Z, 1e-6f);
            Assert.AreEqual(plain.X, noFloor.X, 1e-6f); Assert.AreEqual(plain.Y, noFloor.Y, 1e-6f); Assert.AreEqual(plain.Z, noFloor.Z, 1e-6f);
        }

        [Test]
        public void SolveAbove_LiftsTheJointExactlyToTheFloor_KeepingTheBoneLengthsAndThePoleSide()
        {
            // A leg lying low: hip and foot 0.25 m up, the pole asks for a knee out to +Z and DOWN, under a floor at 0.15.
            var root = V(0f, 0.25f, 0f);
            var target = V(0.6f, 0.25f, 0f);
            var pole = V(0.3f, -0.5f, 0.4f);
            const float a = 0.43f, b = 0.42f;
            var plain = TwoBoneIk.Solve(root, target, pole, a, b);
            Assert.Less(plain.Y, 0.15f, "the pole's own choice is under the floor");
            var joint = TwoBoneIk.SolveAbove(root, target, pole, a, b, Up, 0.15f);
            Assert.AreEqual(0.15f, joint.Y, 1e-4f, "turned up just far enough, no further");
            Assert.AreEqual(a, (joint - root).Magnitude, 1e-4f);
            Assert.AreEqual(b, (target - joint).Magnitude, 1e-4f);
            Assert.Greater(joint.Z, 0.05f, "still on the side the pole asked for");
            var mirrored = TwoBoneIk.SolveAbove(root, target, V(0.3f, -0.5f, -0.4f), a, b, Up, 0.15f);
            Assert.AreEqual(-joint.Z, mirrored.Z, 1e-4f, "and on the other side for the other pole");
            Assert.AreEqual(joint.Y, mirrored.Y, 1e-4f);
        }

        [Test]
        public void SolveAbove_WhenTheFloorCannotBeCleared_GoesAsHighAsTheChainAllows()
        {
            var root = V(0f, 0.1f, 0f);
            var target = V(0.6f, 0.1f, 0f);
            var joint = TwoBoneIk.SolveAbove(root, target, V(0.3f, -1f, 0.2f), 0.43f, 0.42f, Up, 5f);
            Assert.AreEqual(0.43f, (joint - root).Magnitude, 1e-4f);
            Assert.AreEqual(0.42f, (target - joint).Magnitude, 1e-4f);
            Assert.AreEqual(0f, joint.Z, 1e-4f, "straight up over the chain: the top of the circle");
            Assert.Greater(joint.Y, 0.35f);
        }

        [Test]
        public void SolveAbove_VerticalChain_AndStraightChain_AreLeftAlone()
        {
            // Vertical chain: the whole circle is at one height, nothing can be gained by turning.
            var root = V(0f, 1f, 0f);
            var target = V(0f, 0.4f, 0f);
            var pole = V(0f, 0.7f, 1f);
            var plain = TwoBoneIk.Solve(root, target, pole, 0.4f, 0.4f);
            var joint = TwoBoneIk.SolveAbove(root, target, pole, 0.4f, 0.4f, Up, 2f);
            Assert.AreEqual(plain.Z, joint.Z, 1e-6f);
            Assert.AreEqual(plain.Y, joint.Y, 1e-6f);
            // Fully stretched: the joint is on the line, there is no circle to turn on.
            var far = TwoBoneIk.SolveAbove(V(0f, 0f, 0f), V(2f, 0f, 0f), V(1f, -1f, 0f), 0.4f, 0.4f, Up, 1f);
            Assert.IsFalse(float.IsNaN(far.X + far.Y + far.Z));
            Assert.AreEqual(0.4f, far.Magnitude, 1e-3f);
        }

        [Test]
        public void SolveAbove_IsContinuous_AsTheFloorComesUp()
        {
            var root = V(0f, 0.3f, 0f);
            var target = V(0.55f, 0.2f, 0.1f);
            var pole = V(0.3f, -0.4f, 0.5f);
            PhysicsVec3 prev = TwoBoneIk.SolveAbove(root, target, pole, 0.43f, 0.42f, Up, -1f);
            for (float floor = -1f; floor <= 0.6f; floor += 0.005f)
            {
                var j = TwoBoneIk.SolveAbove(root, target, pole, 0.43f, 0.42f, Up, floor);
                Assert.IsFalse(float.IsNaN(j.X + j.Y + j.Z));
                // On a circle of radius r a height step h moves the point at most √(2·r·h) sideways (right at the top): 6 cm here.
                Assert.Less((j - prev).Magnitude, 0.07f, "no jump at floor " + floor);
                Assert.LessOrEqual(j.Y - prev.Y, 0.005f + 1e-4f, "the joint rises no faster than the floor does");
                Assert.AreEqual(0.43f, (j - root).Magnitude, 1e-3f);
                Assert.GreaterOrEqual(j.Y, prev.Y - 1e-5f, "a higher floor never lowers the joint");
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

        // ---- bars in reach ----
        // The ragdoll's default geometry in the bike's side view, relative to the torso pivot (up, forward), metres:
        // shoulders 0.43 from the pivot, shoulder 0.09 inboard of the hand, arm 0.30 + 0.27.
        const float ShoulderRadius = 0.43f, Lateral = 0.09f, Arm = 0.57f;

        static float ShoulderToHand(float pitchDeg, float handUp, float handForward)
        {
            float up = ShoulderRadius * MathUtil.Cos(pitchDeg * MathUtil.Deg2Rad), fwd = ShoulderRadius * MathUtil.Sin(pitchDeg * MathUtil.Deg2Rad);
            return MathUtil.Sqrt((handUp - up) * (handUp - up) + (handForward - fwd) * (handForward - fwd) + Lateral * Lateral);
        }

        [Test]
        public void WeightBack_TheBarsAreOutOfReach_UntilTheTorsoComesForward()
        {
            // Rider weight −1 with the default pose and bike: pivot 0.07 lower and 0.10 further back, torso at 18°.
            var pose = new RiderPoseModel().Compute(-1f, 0f, 20f);
            Assert.AreEqual(18f, pose.TorsoPitchDeg, 1e-3f);
            const float handUp = 0.14f, handForward = 0.722f;
            Assert.Greater(ShoulderToHand(pose.TorsoPitchDeg, handUp, handForward), Arm + 0.05f, "the wheelie pose as modelled leaves the gloves 8 cm short of the bars");

            float maxReach = 0.97f * Arm;
            float pitch = RiderPoseModel.TorsoPitchForReach(pose.TorsoPitchDeg, ShoulderRadius, handUp, handForward, Lateral, maxReach);
            Assert.Greater(pitch, pose.TorsoPitchDeg, "pitched forward");
            Assert.AreEqual(maxReach, ShoulderToHand(pitch, handUp, handForward), 1e-3f, "exactly as far as the arms need, no further");
            Assert.Less(pitch, 40f, "still sitting back: about the neutral torso angle, arms nearly straight");
        }

        [Test]
        public void NeutralAndForward_AlreadyReach_AndAreLeftAlone()
        {
            var model = new RiderPoseModel();
            // Neutral: pivot at the seat; forward: 0.10 further forward.
            var neutral = model.Compute(0f, 0f, 20f);
            Assert.Less(ShoulderToHand(neutral.TorsoPitchDeg, 0.07f, 0.622f), 0.97f * Arm);
            Assert.AreEqual(neutral.TorsoPitchDeg, RiderPoseModel.TorsoPitchForReach(neutral.TorsoPitchDeg, ShoulderRadius, 0.07f, 0.622f, Lateral, 0.97f * Arm), 1e-5f);
            var forward = model.Compute(1f, 0f, 20f);
            Assert.AreEqual(forward.TorsoPitchDeg, RiderPoseModel.TorsoPitchForReach(forward.TorsoPitchDeg, ShoulderRadius, 0.07f, 0.522f, Lateral, 0.97f * Arm), 1e-5f);
        }

        [Test]
        public void TorsoPitchForReach_IsMonotonic_AndHandlesTheLimits()
        {
            // The further back the pivot, the further forward the torso must come; never backwards.
            float prev = -100f;
            for (float back = 0f; back <= 0.25f; back += 0.01f)
            {
                float pitch = RiderPoseModel.TorsoPitchForReach(18f, ShoulderRadius, 0.14f, 0.62f + back, Lateral, 0.97f * Arm);
                Assert.GreaterOrEqual(pitch, prev - 1e-4f, "pivot back " + back);
                Assert.GreaterOrEqual(pitch, 18f - 1e-4f);
                Assert.IsFalse(float.IsNaN(pitch));
                prev = pitch;
            }
            // Out of reach at every pitch: point the shoulders straight at the bars (hand 1 up and 1 forward of the pivot = 45°).
            Assert.AreEqual(45f, RiderPoseModel.TorsoPitchForReach(10f, 0.4f, 1f, 1f, 0f, 0.5f), 1e-3f);
            // Reach shorter than the sideways offset alone: the same.
            Assert.AreEqual(45f, RiderPoseModel.TorsoPitchForReach(10f, 0.4f, 1f, 1f, 0.6f, 0.5f), 1e-3f);
            // Reachable at any pitch (long arms): untouched.
            Assert.AreEqual(-30f, RiderPoseModel.TorsoPitchForReach(-30f, 0.4f, 0.2f, 0.2f, 0f, 2f), 1e-6f);
            // Degenerate geometry: untouched.
            Assert.AreEqual(12f, RiderPoseModel.TorsoPitchForReach(12f, 0f, 0.2f, 0.2f, 0f, 0.5f), 1e-6f);
            Assert.AreEqual(12f, RiderPoseModel.TorsoPitchForReach(12f, 0.4f, 0f, 0f, 0f, 0.5f), 1e-6f);
            // Leaning too far over the front is pulled back the same way.
            float over = RiderPoseModel.TorsoPitchForReach(170f, ShoulderRadius, 0.14f, 0.722f, Lateral, 0.97f * Arm);
            Assert.Less(over, 170f);
            Assert.AreEqual(0.97f * Arm, ShoulderToHand(over, 0.14f, 0.722f), 1e-3f);
        }

        [Test]
        public void WithTorsoPitch_KeepsTheHeadLookingAhead_AndTheRest()
        {
            var model = new RiderPoseModel();
            var o = model.Compute(-1f, 30f, 20f);
            var moved = model.WithTorsoPitch(o, 31.5f);
            Assert.AreEqual(31.5f, moved.TorsoPitchDeg, 1e-6f);
            Assert.AreEqual(-31.5f * model.Config.HeadLookAhead, moved.HeadPitchDeg, 1e-5f);
            Assert.AreEqual(o.TorsoRollDeg, moved.TorsoRollDeg, 1e-6f);
            Assert.AreEqual(o.HeadRollDeg, moved.HeadRollDeg, 1e-6f);
            Assert.AreEqual(o.PelvisOffset.Z, moved.PelvisOffset.Z, 1e-6f);
            Assert.AreEqual(model.Config.MaxTorsoPitchDeg, model.WithTorsoPitch(o, 500f).TorsoPitchDeg, 1e-6f, "capped like Compute");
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

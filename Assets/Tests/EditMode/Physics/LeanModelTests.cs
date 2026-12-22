using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Physics
{
    public class LeanModelTests
    {
        static BikeSpec Spec() => new BikeSpec();

        static LeanResponseSimulator Sim(BikeSpec spec, out LeanModel model)
        {
            model = new LeanModel(spec);
            return new LeanResponseSimulator(spec, model);
        }

        [TestCase(20f, 0.5f)]
        [TestCase(30f, 0.3f)]
        [TestCase(15f, 1f)]
        [TestCase(45f, -0.7f)]
        public void SteadyState_ConvergesToKinematicTarget(float speed, float steer)
        {
            var spec = Spec();
            var sim = Sim(spec, out var model);
            sim.Reset(speed);
            float lean = sim.Run(steer, 5f);
            float target = model.TargetLeanDeg(steer, speed, 1f);
            Assert.AreEqual(target, lean, 1.5f, "lean should settle on the target");
            Assert.AreEqual(LeanModel.CurvatureFromLean(lean, speed), sim.Curvature, 0.0015f, "path curvature should match the kinematic lean curvature");
            Assert.Less(System.Math.Abs(sim.LeanRateDegS), 1f, "should be settled");
        }

        [TestCase(1f)]
        [TestCase(-1f)]
        public void Countersteer_WheelFlicksAway_WhileTheRollStartsTheCommandedWayAtOnce(float steer)
        {
            // Design §6.3 and a real motorcycle: the front wheel goes the other way for a moment, the roll does not.
            var spec = Spec();
            var sim = Sim(spec, out var model);
            sim.Reset(30f);
            sim.Step(steer);
            Assert.Less(sim.LastOutput.SteerAngleDeg * steer, 0f, "the first steer angle opposes the input");
            Assert.Greater(sim.LastOutput.RollTorqueNm * steer, 0f, "the roll torque is towards the commanded side from the first step");
            float minLean = 0f, sumRate = sim.LeanRateDegS * steer; int n = 1;
            while (sim.Time < 0.08f)
            {
                sim.Step(steer);
                sumRate += sim.LeanRateDegS * steer; n++;
                minLean = MathUtil.Min(minLean, sim.LeanDeg * steer);
            }
            Assert.Greater(sumRate / n, 5f, "the lean rate follows the steer from the start: no wrong-way phase, no dead time");
            Assert.GreaterOrEqual(minLean, -0.05f, "the bike never leans the wrong way");
            Assert.Greater(sim.LeanDeg * steer, 1f, "80 ms after the input the bike is already leaning into the turn");
            while (sim.Time < 0.6f) sim.Step(steer);
            Assert.Greater(sim.LastOutput.SteerAngleDeg * steer, 0f, "the flick has decayed: the steer angle is into the turn");
            float lean = sim.Run(steer, 3f);
            Assert.AreEqual(model.TargetLeanDeg(steer, 30f, 1f), lean, 1.5f);
        }

        [Test]
        public void Countersteer_WrongWayLeanPulseIsAnOption_OffByDefault()
        {
            Assert.AreEqual(0f, LeanModel.Settings.Default.CountersteerLeanRad, 1e-6f);
            var spec = Spec();
            var sim = Sim(spec, out var model);
            var cfg = model.Config; cfg.CountersteerLeanRad = 0.3f; model.Config = cfg;
            sim.Reset(30f);
            float minLean = 0f;
            while (sim.Time < 0.12f) { sim.Step(1f); minLean = MathUtil.Min(minLean, sim.LeanDeg); }
            Assert.Less(minLean, -0.15f, "with the option on the bike dips the other way first");
            Assert.Less(sim.LastOutput.CountersteerPulseDeg, 0f);
            Assert.Greater(sim.Run(1f, 3f), 40f, "and still settles into the turn");
        }

        [Test]
        public void CommandLag_SmoothsTheTargetWithoutDelayingIt()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            model.Reset();
            var first = model.Step(new LeanModel.Input { Steer = 1f, SpeedMs = 30f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.Greater(first.EffectiveTargetLeanDeg, 0.1f * first.TargetLeanDeg, "the lagged target moves on the very first step");
            Assert.Less(first.EffectiveTargetLeanDeg, 0.3f * first.TargetLeanDeg, "but not all the way");
            LeanModel.Output o = first;
            for (int k = 0; k < 7; k++) o = model.Step(new LeanModel.Input { Steer = 1f, SpeedMs = 30f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.AreEqual(1f - MathUtil.Exp(-1f), o.EffectiveTargetLeanDeg / o.TargetLeanDeg, 0.02f, "63 % after one time constant (0.08 s)");
            model.Reset();
            var slow = model.Step(new LeanModel.Input { Steer = 1f, SpeedMs = 5f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.AreEqual(slow.TargetLeanDeg * slow.StabilityBlend, slow.EffectiveTargetLeanDeg, 1e-3f, "below the countersteer speed there is no lag (only the walking-mode fade)");
            model.ResetWithSteer(0.5f);
            var settled = model.Step(new LeanModel.Input { Steer = 0.5f, SpeedMs = 30f, LeanDeg = 20f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.AreEqual(settled.TargetLeanDeg, settled.EffectiveTargetLeanDeg, 1e-3f, "ResetWithSteer starts on the target: a settled bike sees no transient");
        }

        [Test]
        public void Countersteer_FrontWheelFlicksOppositeAtSpeed_ButDirectAtWalkingPace()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            model.Reset();
            var o = model.Step(new LeanModel.Input { Steer = 1f, SpeedMs = 30f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.Less(o.SteerAngleDeg, 0f, "first steer angle at speed opposes the input");
            model.Reset();
            o = model.Step(new LeanModel.Input { Steer = 1f, SpeedMs = 1f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.Greater(o.SteerAngleDeg, 5f, "walking pace steers directly");
            Assert.AreEqual(1f, o.DirectSteerBlend, 1e-3f);
        }

        [Test]
        public void Countersteer_FadesOutBelowThreshold()
        {
            var spec = Spec();
            var sim = Sim(spec, out var model);
            sim.Reset(6f);
            float sumRate = 0f; int n = 0;
            while (sim.Time < 0.08f) { sim.Step(1f); sumRate += sim.LeanRateDegS; n++; }
            Assert.Greater(sumRate / n, 0f, "below the countersteer speed the lean follows the steer at once");
        }

        [Test]
        public void TargetLean_NeverExceedsMax_AndIsReducedByGrip()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            for (float v = 0f; v <= 100f; v += 2.5f)
            {
                for (float s = -1f; s <= 1f; s += 0.25f)
                {
                    Assert.LessOrEqual(System.Math.Abs(model.TargetLeanDeg(s, v, 1f)), spec.maxLeanDeg + 1e-3f);
                    Assert.LessOrEqual(System.Math.Abs(model.TargetLeanDeg(s, v, 0.5f)), spec.maxLeanDeg * MathUtil.Sqrt(0.5f) + 1e-3f);
                    Assert.LessOrEqual(System.Math.Abs(model.TargetLeanDeg(s, v, 2f)), spec.maxLeanDeg * MathUtil.Sqrt(1.5f) + 1e-3f);
                }
            }
            Assert.AreEqual(spec.maxLeanDeg, model.TargetLeanDeg(1f, 25f, 1f), 0.01f, "full lean is reached at the full-lean speed");
            Assert.AreEqual(-spec.maxLeanDeg, model.TargetLeanDeg(-1f, 25f, 1f), 0.01f);
        }

        [Test]
        public void TargetLean_FollowsDesignSpeedCurve()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            Assert.AreEqual(0.25f, model.FullSteerLeanFraction(0f), 1e-4f);
            Assert.AreEqual(0.6f, model.FullSteerLeanFraction(11.1f), 1e-4f);
            Assert.AreEqual(1f, model.FullSteerLeanFraction(25f), 1e-4f);
            Assert.AreEqual(1f, model.FullSteerLeanFraction(80f), 1e-4f);
            float prev = -1f;
            for (float v = 0f; v <= 25f; v += 0.5f)
            {
                float t = model.TargetLeanDeg(1f, v, 1f);
                Assert.GreaterOrEqual(t, prev - 1e-4f, "target must be monotonic in speed up to full-lean speed");
                prev = t;
            }
            prev = 0f;
            for (float s = 0f; s <= 1f; s += 0.05f)
            {
                float t = model.TargetLeanDeg(s, 20f, 1f);
                Assert.GreaterOrEqual(t, prev - 1e-4f, "target must be monotonic in steer");
                prev = t;
            }
            Assert.Less(model.TargetLeanDeg(1f, 80f, 1f), model.TargetLeanDeg(1f, 27f, 1f), "high speed needs deliberate input");
            Assert.Greater(model.TargetLeanDeg(0.7f, 27.78f, 1f), 45f, "45 degrees is reachable at 100 km/h");
        }

        static LeanModel.Settings Expert()
        {
            var cfg = LeanModel.Settings.Default;
            cfg.LowSpeedAssist = 0f;
            return cfg;
        }

        [Test]
        public void WalkingMode_IsTheDefault_TheBikeIsHeldUpBelowTheStabilitySpeed()
        {
            // Design §6.2: below 15 km/h the lean target is zero and the bars steer the wheel directly, so the bike can be
            // ridden away from a stop without falling over.
            Assert.AreEqual(1f, LeanModel.Settings.Default.LowSpeedAssist, 1e-6f);
            var spec = Spec();
            foreach (float v in new[] { 0f, 0.5f, 1f, 2f, 3f, 4f, 5f, 6f })
            {
                var sim = Sim(spec, out _);
                sim.Reset(v, 6f);
                float lean = sim.Run(0f, 5f);
                Assert.AreEqual(0f, lean, 0.3f, $"no input at {v} m/s: the bike comes upright and stays there");
                sim.Reset(v, 0f);
                float maxAbs = 0f;
                while (sim.Time < 5f) { sim.Step(1f); maxAbs = MathUtil.Max(maxAbs, MathUtil.Abs(sim.LeanDeg)); }
                Assert.Less(maxAbs, spec.maxLeanDeg * 0.6f, $"full steer at {v} m/s never throws the bike over");
            }
            var model = new LeanModel(spec);
            model.Reset();
            var o = model.Step(new LeanModel.Input { Steer = 1f, SpeedMs = 0f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.AreEqual(0f, o.EffectiveTargetLeanDeg, 1e-4f, "lean target zero at standstill");
            Assert.AreEqual(spec.maxSteerDeg * spec.steerResponse, o.SteerAngleDeg, 1e-3f, "the bars turn the front wheel directly");
            Assert.AreEqual(0f, o.RollTorqueNm, 1e-3f, "and steering a stationary bike does not push it over");
        }

        [Test]
        public void WalkingMode_IsTheRidersBalance_NotAMagicHand_ADeepLeanAtAStopStillGoesOver()
        {
            var spec = Spec();
            var sim = Sim(spec, out var model);
            float saveable = MathUtil.Asin(model.Config.LowSpeedTorqueLimit) * MathUtil.Rad2Deg;      // about 37 degrees
            sim.Reset(0f, saveable - 8f);
            Assert.AreEqual(0f, sim.Run(0f, 5f), 0.5f, "a moderate lean at a stop is caught");
            sim.Reset(0f, saveable + 8f);
            Assert.Greater(sim.Run(0f, 5f), 60f, "past what the rider can hold, the stopped bike falls even in walking mode");
            var o = model.Step(new LeanModel.Input { SpeedMs = 0f, LeanDeg = 60f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.AreEqual(-model.Config.LowSpeedTorqueLimit * model.Mgh, o.RollTorqueNm, 1e-2f, "torque saturates at the low-speed limit at standstill");
            o = model.Step(new LeanModel.Input { SpeedMs = 30f, LeanDeg = 60f, LeanRateDegS = 200f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.AreEqual(-model.Config.TorqueLimit * model.Mgh, o.RollTorqueNm, 1e-2f, "and at the design's 2.2 m·g·h at speed");
        }

        [Test]
        public void ExpertMode_LowSpeed_DivergesWithoutInput()
        {
            var spec = Spec();
            var model = new LeanModel(spec, Expert());
            var sim = new LeanResponseSimulator(spec, model);
            sim.Reset(2f, 2f);
            float lean = sim.Run(0f, 6f);
            Assert.Greater(lean, 30f, "an unbalanced bike at walking pace falls over");
            sim.Reset(1.5f, -2f);
            lean = sim.Run(0f, 6f);
            Assert.Less(lean, -30f);
        }

        [Test]
        public void ExpertMode_TheFallIsPacedByGravity_NotByTheControllersDamper()
        {
            // The same pendulum under gravity alone, as the reference.
            var spec = Spec();
            var model = new LeanModel(spec, Expert());
            var sim = new LeanResponseSimulator(spec, model);
            float mgh = model.Mgh, inertia = sim.RollInertia;
            float th = 2f * MathUtil.Deg2Rad, w = 0f, tGravity = 0f;
            while (th < 30f * MathUtil.Deg2Rad) { w += mgh * MathUtil.Sin(th) / inertia * 0.01f; th += w * 0.01f; tGravity += 0.01f; }

            sim.Reset(1.5f, 2f);
            float tFall = -1f;
            while (sim.Time < 6f) { sim.Step(0f); if (sim.LeanDeg > 30f) { tFall = sim.Time; break; } }
            Assert.Greater(tFall, 0f);
            Assert.GreaterOrEqual(tFall, tGravity * 0.99f, "never faster than gravity (LowSpeedInstability is 0)");
            Assert.LessOrEqual(tFall, tGravity * 1.35f, $"within a third of the free pendulum's {tGravity:0.00} s; was {tFall:0.00} s");

            // With the damper left at full strength (the old behaviour) the same fall takes several times as long.
            var cfg = Expert(); cfg.LowSpeedDamping = 1f; model.Config = cfg;
            sim.Reset(1.5f, 2f);
            float tDamped = 6f;
            while (sim.Time < 6f) { sim.Step(0f); if (sim.LeanDeg > 30f) { tDamped = sim.Time; break; } }
            Assert.Greater(tDamped, tFall * 2f, "the damping fade is what makes the fall real");
        }

        [TestCase(2f)]
        [TestCase(1.5f)]
        [TestCase(1.2f)]
        public void ExpertMode_SteerFeedbackKeepsItUpright(float speed)
        {
            var spec = Spec();
            var sim = new LeanResponseSimulator(spec, new LeanModel(spec, Expert()));
            sim.Reset(speed, 2f);
            float maxAbs = 0f;
            while (sim.Time < 10f)
            {
                sim.Step(LeanModel.BalanceSteer(sim.LeanDeg, sim.LeanRateDegS, speed));   // steer into the fall
                if (System.Math.Abs(sim.LeanDeg) > maxAbs) maxAbs = System.Math.Abs(sim.LeanDeg);
            }
            Assert.Less(maxAbs, 10f);
            Assert.Less(System.Math.Abs(sim.LeanDeg), 2f);
        }

        [Test]
        public void FootDown_HoldsAStoppedBikeUp_ButNotPastWhatLegsCanHold()
        {
            var spec = Spec();
            var model = new LeanModel(spec, Expert());            // no controller at a stop: only the rider's feet
            var sim = new LeanResponseSimulator(spec, model);
            Assert.AreEqual(1f, model.FootDownWeight(0f), 1e-6f);
            Assert.AreEqual(0f, model.FootDownWeight(model.Config.FootDownSpeedMs), 1e-6f);
            Assert.AreEqual(0f, model.FootDownWeight(5f), 1e-6f);
            foreach (float start in new[] { 2f, -10f, 15f })
            {
                sim.Reset(0f, start);
                float lean = sim.Run(0f, 5f);
                Assert.AreEqual(0f, lean, 0.5f, $"stopped at {start} deg of lean: the rider's feet bring it upright");
            }
            float holdable = MathUtil.Asin(model.Config.FootDownMaxTorque) * MathUtil.Rad2Deg;
            sim.Reset(0f, holdable + 5f);
            Assert.Greater(sim.Run(0f, 5f), 45f, "past what legs can hold, a stopped bike still goes over");
            sim.Reset(1.5f, 2f);
            Assert.Greater(sim.Run(0f, 5f), 45f, "rolling at walking pace the feet are up: expert mode still needs balancing");

            var cfg = Expert(); cfg.FootDownSpeedMs = 0f; model.Config = cfg;
            sim.Reset(0f, 2f);
            Assert.Greater(sim.Run(0f, 6f), 45f, "0 switches the feet off");
            var air = model.Step(new LeanModel.Input { SpeedMs = 0f, LeanDeg = 5f, GripMultiplier = 1f, Grounded = false, Dt = 0.01f });
            Assert.AreEqual(0f, air.FootDown, 1e-6f, "no feet on the ground in the air");
        }

        [Test]
        public void BalanceSteer_HelpsAtWalkingPace_AndIsSilentAtSpeed()
        {
            Assert.AreEqual(0.08f * 5f + 0.02f * 10f, LeanModel.BalanceSteer(5f, 10f, 1f), 1e-5f, "steer into the fall below the fade");
            Assert.AreEqual(1f, LeanModel.BalanceSteer(40f, 0f, 0f), 1e-6f, "clamped");
            Assert.AreEqual(0.5f * 0.4f, LeanModel.BalanceSteer(5f, 0f, 3f), 1e-5f, "half faded at 3 m/s");
            Assert.AreEqual(0f, LeanModel.BalanceSteer(5f, 10f, 4f), 1e-6f, "at speed the same sign would be a lean command: silent");
            Assert.AreEqual(0f, LeanModel.BalanceSteer(-30f, -50f, -40f), 1e-6f, "either direction of travel");
        }

        [Test]
        public void BalanceSteer_NeverSteersTheBikeIntoALeanAtAnySpeed()
        {
            // The helper used by scripted riders (PlayMode rig, scenario runner). Un-faded it is a positive feedback loop at
            // speed (steer follows lean, lean target follows steer) and runs every catalog bike to full lean.
            foreach (var id in BikeCatalog.Ids)
            {
                var spec = BikeCatalog.Get(id);
                for (float v = 0f; v <= 80f; v += v < 8f ? 0.5f : 4f)
                {
                    var sim = Sim(spec, out _);
                    sim.Reset(v, 1f);
                    float late = 0f;
                    while (sim.Time < 8f)
                    {
                        sim.Step(LeanModel.BalanceSteer(sim.LeanDeg, sim.LeanRateDegS, v));
                        if (sim.Time > 3f) late = MathUtil.Max(late, MathUtil.Abs(sim.LeanDeg));
                    }
                    Assert.Less(late, 2f, $"{id} at {v} m/s");
                }
            }
            var raw = Sim(Spec(), out _);
            raw.Reset(20f, 1f);
            float runaway = 0f;
            while (raw.Time < 4f) { raw.Step(MathUtil.Clamp(0.08f * raw.LeanDeg + 0.02f * raw.LeanRateDegS, -1f, 1f)); runaway = MathUtil.Max(runaway, MathUtil.Abs(raw.LeanDeg)); }
            Assert.Greater(runaway, 20f, "the un-faded law is the runaway this guards against");
        }

        [TestCase(25f, 0.6f)]
        [TestCase(15f, 1f)]
        [TestCase(40f, 0.8f)]
        public void Damping_OvershootBelow15Percent(float speed, float steer)
        {
            var spec = Spec();
            var sim = Sim(spec, out var model);
            sim.Reset(speed);
            float maxLean = 0f;
            while (sim.Time < 4f)
            {
                sim.Step(steer);
                if (sim.LeanDeg > maxLean) maxLean = sim.LeanDeg;
            }
            float final = sim.LeanDeg;
            Assert.Greater(final, 5f);
            Assert.LessOrEqual(maxLean, final * 1.15f, "overshoot must stay below 15%");
            Assert.AreEqual(model.TargetLeanDeg(steer, speed, 1f), final, 1.5f);
        }

        [Test]
        public void Response_Reaches45DegreesAt100KmhWithinDesignWindow()
        {
            var spec = Spec();
            var sim = Sim(spec, out var model);
            float v = Units.KmhToMs(100f);
            float steer = 0f;
            for (float s = 0f; s <= 1f; s += 0.001f) { if (model.TargetLeanDeg(s, v, 1f) >= 45f) { steer = s; break; } }
            Assert.Greater(steer, 0f);
            sim.Reset(v);
            float t45 = -1f;
            while (sim.Time < 3f)
            {
                sim.Step(steer);
                if (t45 < 0f && sim.LeanDeg >= 44.5f) t45 = sim.Time;
            }
            // Design §16.1 scenario 5: 0.45–0.60 s.
            Assert.GreaterOrEqual(t45, 0.45f, "too snappy");
            Assert.LessOrEqual(t45, 0.60f, "too slow");
        }

        [Test]
        public void Stability_ThousandsOfStepsWithSweptInput_StaysBoundedAndFinite()
        {
            var spec = Spec();
            foreach (float v in new[] { 3f, 8f, 15f, 30f, 50f, 80f })
            {
                var sim = Sim(spec, out _);
                sim.Reset(v);
                for (int i = 0; i < 5000; i++)
                {
                    float steer = MathUtil.Sin(sim.Time * 0.9f) + 0.3f * MathUtil.Sin(sim.Time * 7f);
                    sim.Step(MathUtil.Clamp(steer, -1f, 1f));
                    Assert.IsFalse(float.IsNaN(sim.LeanDeg) || float.IsInfinity(sim.LeanDeg), $"v={v} step {i}");
                    if (v >= 8f) Assert.LessOrEqual(System.Math.Abs(sim.LeanDeg), spec.maxLeanDeg + 5f, $"v={v} step {i}");
                }
            }
        }

        [Test]
        public void SteerAngle_FollowsLeanGeometryAtSpeed()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            model.ResetWithSteer(0.5f);
            LeanModel.Output o = default;
            for (int i = 0; i < 50; i++)
                o = model.Step(new LeanModel.Input { Steer = 0.5f, SpeedMs = 30f, LeanDeg = 30f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            float expected = MathUtil.Atan(spec.wheelbaseM * LeanModel.CurvatureFromLean(30f, 30f)) * MathUtil.Rad2Deg;
            Assert.AreEqual(expected, o.SteerAngleDeg, 0.05f);
            Assert.Greater(o.SteerAngleDeg, 0f);
            Assert.Less(o.SteerAngleDeg, 3f, "steady steer angle at speed is small");
            Assert.AreEqual(0f, o.DirectSteerBlend, 1e-3f);
        }

        [Test]
        public void YawAssist_PushesTowardsKinematicYawRate()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            model.ResetWithSteer(0.5f);
            var o = model.Step(new LeanModel.Input { Steer = 0.5f, SpeedMs = 30f, LeanDeg = 20f, YawRateDegS = 0f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.Greater(o.YawTorqueNm, 0f, "leaning right with no yaw rate -> yaw torque to the right");
            float desired = o.DesiredYawRateDegS;
            Assert.Greater(desired, 0f);
            o = model.Step(new LeanModel.Input { Steer = 0.5f, SpeedMs = 30f, LeanDeg = 20f, YawRateDegS = desired, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.AreEqual(0f, o.YawTorqueNm, 1e-3f);
            o = model.Step(new LeanModel.Input { Steer = 0.5f, SpeedMs = 30f, LeanDeg = -20f, YawRateDegS = 0f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.Less(o.YawTorqueNm, 0f);
            Assert.LessOrEqual(System.Math.Abs(o.YawTorqueNm), model.Config.YawAssistLimit * model.Mgh + 1e-3f);
        }

        [Test]
        public void RollTorque_IsLimited_AndReducedInTheAir()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            model.ResetWithSteer(1f);
            var o = model.Step(new LeanModel.Input { Steer = 1f, SpeedMs = 30f, LeanDeg = -50f, LeanRateDegS = -200f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            float limit = model.Config.TorqueLimit * model.Mgh;
            Assert.AreEqual(limit, o.RollTorqueNm, limit * 0.01f, "saturates at the torque limit");
            var air = model.Step(new LeanModel.Input { Steer = 1f, SpeedMs = 30f, LeanDeg = -50f, LeanRateDegS = -200f, GripMultiplier = 1f, Grounded = false, Dt = 0.01f });
            Assert.AreEqual(limit * model.Config.AirborneAuthority, air.RollTorqueNm, limit * 0.01f);
            Assert.AreEqual(0f, air.YawTorqueNm, 1e-3f);
        }

        [Test]
        public void RollTorque_FadesWithTyreSlip_SoGravityWinsWhenSliding()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            LeanModel.Input Leaned(float slip) => new LeanModel.Input { Steer = 0f, SpeedMs = 40f, LeanDeg = 55f, LeanRateDegS = 30f, GripMultiplier = 1f, Grounded = true, FrontSlip = slip, RearSlip = slip, Dt = 0.01f };
            model.Reset();
            var gripping = model.Step(Leaned(0.8f));
            Assert.AreEqual(1f, gripping.GripAuthority, 1e-6f, "below the fade start the controller has full authority");
            Assert.Less(gripping.RollTorqueNm, -0.5f * model.Mgh, "a gripping tyre rights a 55° lean hard");
            model.Reset();
            var halfway = model.Step(Leaned(0.5f * (model.Config.GripFadeSlipStart + model.Config.GripFadeSlipEnd)));
            Assert.AreEqual(0.5f, halfway.GripAuthority, 1e-4f);
            Assert.GreaterOrEqual(halfway.RollTorqueNm, gripping.RollTorqueNm, "half the authority: no more righting torque than with grip (both may sit at the saturation limit)");
            Assert.Less(halfway.RollTorqueNm, 0f);
            model.Reset();
            var mildGrip = model.Step(new LeanModel.Input { SpeedMs = 40f, LeanDeg = 5f, LeanRateDegS = 0f, GripMultiplier = 1f, Grounded = true, FrontSlip = 0.3f, RearSlip = 0.3f, Dt = 0.01f });
            model.Reset();
            var mildHalf = model.Step(new LeanModel.Input { SpeedMs = 40f, LeanDeg = 5f, LeanRateDegS = 0f, GripMultiplier = 1f, Grounded = true, FrontSlip = 1.7f, RearSlip = 1.7f, Dt = 0.01f });
            Assert.Less(MathUtil.Abs(mildGrip.RollTorqueNm), model.Config.TorqueLimit * model.Mgh * 0.99f, "unsaturated case");
            Assert.AreEqual(0.5f * mildGrip.RollTorqueNm, mildHalf.RollTorqueNm, MathUtil.Abs(mildGrip.RollTorqueNm) * 0.02f, "torque scales with the authority when unsaturated");
            model.Reset();
            var sliding = model.Step(Leaned(model.Config.GripFadeSlipEnd + 0.5f));
            Assert.AreEqual(0f, sliding.GripAuthority, 1e-6f);
            Assert.AreEqual(0f, sliding.RollTorqueNm, 1e-3f, "sliding tyres produce no righting moment: the bike falls under gravity");
            Assert.AreEqual(0f, sliding.YawTorqueNm, 1e-3f, "...and no camber thrust");
            Assert.AreEqual(1f, model.GripAuthority(0.2f, 0.3f), 1e-6f);
            Assert.AreEqual(0f, model.GripAuthority(0.2f, model.Config.GripFadeSlipEnd + 1f), 1e-6f, "the worse tyre decides");
        }

        [Test]
        public void RearSlip_CountsForTheFadeOnlyWhenLeaned_AWheelspinLaunchKeepsTheBikeBalanced()
        {
            var model = new LeanModel(Spec());
            float spinning = model.Config.GripFadeSlipEnd + 2f;
            Assert.AreEqual(1f, model.GripAuthority(0.3f, spinning, 0f), 1e-6f, "upright wheelspin: the front still balances the bike");
            Assert.AreEqual(1f, model.GripAuthority(0.3f, spinning, 2f), 1e-6f, "a couple of degrees of lean changes nothing");
            Assert.AreEqual(0f, model.GripAuthority(0.3f, spinning, model.Config.RearSlipLeanFullDeg), 1e-6f, "leaned over, a sliding rear lets the bike down");
            Assert.AreEqual(0f, model.GripAuthority(0.3f, spinning, -45f), 1e-6f, "either side");
            float half = model.GripAuthority(0.3f, 2f * model.Config.GripFadeSlipStart, 0.5f * model.Config.RearSlipLeanFullDeg);
            Assert.AreEqual(1f, half, 1e-4f, "half the lean weight on twice the fade-start slip sits exactly at the start of the fade");
            Assert.AreEqual(0f, model.GripAuthority(spinning, 0.1f, 0f), 1e-6f, "a sliding FRONT takes the balance away at any lean");

            // Through Step (expert mode, where the bars balance the bike): a launch with the rear spinning, upright, keeps the
            // balancing torque the rider's steer asks for.
            model.Config = Expert();
            model.Reset();
            var launchGrip = model.Step(new LeanModel.Input { Steer = 0.4f, SpeedMs = 1f, LeanDeg = 1f, GripMultiplier = 1f, Grounded = true, FrontSlip = 0.1f, RearSlip = 0.2f, Dt = 0.01f });
            model.Reset();
            var launchSpin = model.Step(new LeanModel.Input { Steer = 0.4f, SpeedMs = 1f, LeanDeg = 1f, GripMultiplier = 1f, Grounded = true, FrontSlip = 0.1f, RearSlip = spinning, Dt = 0.01f });
            Assert.AreEqual(launchGrip.RollTorqueNm, launchSpin.RollTorqueNm, MathUtil.Abs(launchGrip.RollTorqueNm) * 1e-3f + 1e-3f);
            Assert.AreNotEqual(0f, launchSpin.RollTorqueNm);

            var cfg = model.Config; cfg.RearSlipLeanFullDeg = 0f; model.Config = cfg;
            Assert.AreEqual(0f, model.GripAuthority(0.3f, spinning, 0f), 1e-6f, "0 = the rear always counts in full");
        }

        [Test]
        public void LowSpeedInstability_DefaultsToZero_RealGravityAloneToppesTheBike()
        {
            Assert.AreEqual(0f, LeanModel.Settings.Default.LowSpeedInstability, 1e-6f, "no scripted fall torque on top of gravity");
            var spec = Spec();
            var model = new LeanModel(spec, Expert());
            var sim = new LeanResponseSimulator(spec, model);
            sim.Reset(1.5f, 2f);
            float lean = sim.Run(0f, 6f);
            Assert.Greater(lean, 45f, "gravity in the plant topples an unbalanced bike at walking pace");
            var cfg = model.Config; cfg.LowSpeedInstability = 0.6f; model.Config = cfg;
            sim.Reset(1.5f, 2f);
            float t45 = -1f;
            while (sim.Time < 6f) { sim.Step(0f); if (sim.LeanDeg > 45f) { t45 = sim.Time; break; } }
            cfg.LowSpeedInstability = 0f; model.Config = cfg;
            sim.Reset(1.5f, 2f);
            float t45Physical = -1f;
            while (sim.Time < 6f) { sim.Step(0f); if (sim.LeanDeg > 45f) { t45Physical = sim.Time; break; } }
            Assert.Greater(t45, 0f); Assert.Greater(t45Physical, 0f);
            Assert.Less(t45, t45Physical, "the knob only makes the fall faster than physics, never slower");
        }

        [Test]
        public void ExpertMode_InvertsTheBarAboveThirtyKmh_AndNotBelow()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            var cfg = model.Config; cfg.InvertSteerAtSpeed = true; model.Config = cfg;
            Assert.AreEqual(1f, model.SteerMappingSign(2f), 1e-6f, "walking pace: direct");
            Assert.AreEqual(-1f, model.SteerMappingSign(20f), 1e-6f, "72 km/h: pushed bar");
            Assert.AreEqual(0f, model.SteerMappingSign(cfg.InvertSteerSpeedMs), 1e-4f, "zero crossing at the inversion speed");
            model.Reset();
            var fast = model.Step(new LeanModel.Input { Steer = 1f, SpeedMs = 25f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.AreEqual(-1f, fast.MappedSteer, 1e-6f);
            Assert.Less(fast.TargetLeanDeg, 0f, "pushing the right bar leans the bike left at speed");
            model.Reset();
            var slow = model.Step(new LeanModel.Input { Steer = 1f, SpeedMs = 2f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.AreEqual(1f, slow.MappedSteer, 1e-6f);
            Assert.Greater(slow.SteerAngleDeg, 0f, "direct steering at walking pace is unchanged");
            cfg.InvertSteerAtSpeed = false; model.Config = cfg;
            Assert.AreEqual(1f, model.SteerMappingSign(25f), 1e-6f, "off by default: nothing changes");
        }

        [Test]
        public void RollingBackwards_YawAssistIsWithdrawn_AndTheGeometryMirrors()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            model.Reset();
            var fwd = model.Step(new LeanModel.Input { Steer = 0f, SpeedMs = 12f, LeanDeg = 10f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            model.Reset();
            var back = model.Step(new LeanModel.Input { Steer = 0f, SpeedMs = -12f, LeanDeg = 10f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.Greater(fwd.DesiredYawRateDegS, 0f, "forward with a right lean: turn right");
            Assert.Less(back.DesiredYawRateDegS, 0f, "backwards the kinematic yaw flips");
            Assert.Greater(fwd.YawTorqueNm, 0f);
            Assert.AreEqual(0f, back.YawTorqueNm, 1e-6f, "no camber thrust while reversing");
            Assert.AreEqual(fwd.StabilityBlend, back.StabilityBlend, 1e-6f, "the fades use |v|");
            Assert.AreEqual(-fwd.SteerAngleDeg, back.SteerAngleDeg, 1e-4f, "the lean-following steer mirrors in reverse");
        }

        [Test]
        public void SelfRighting_IsProgressiveAndOpposesLean()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            float prev = 0f;
            for (float lean = 0f; lean <= spec.maxLeanDeg; lean += 2f)
            {
                float sr = model.SelfRighting(lean);
                Assert.LessOrEqual(sr, 0f);
                Assert.LessOrEqual(sr, prev + 1e-5f, "magnitude grows with lean");
                Assert.AreEqual(-model.SelfRighting(-lean), sr, 1e-5f, "odd symmetry");
                prev = sr;
            }
            Assert.AreEqual(-(model.Config.SelfRightingLinear + model.Config.SelfRightingCubic) * spec.selfRightingGain, model.SelfRighting(spec.maxLeanDeg), 1e-4f);
            float half = -model.SelfRighting(spec.maxLeanDeg * 0.5f);
            Assert.Less(half, -model.SelfRighting(spec.maxLeanDeg) * 0.5f, "cubic shape: less than linear at half lean");
        }

        [Test]
        public void StabilityAssist_LimitsLeanAndAddsRighting()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            var s = model.Config; s.StabilityAssist = true; model.Config = s;
            Assert.AreEqual(50f, model.MaxLeanDeg, 1e-3f);
            Assert.LessOrEqual(System.Math.Abs(model.TargetLeanDeg(1f, 40f, 1f)), 50f + 1e-3f);
            var plain = new LeanModel(spec);
            Assert.Greater(-model.SelfRighting(30f), -plain.SelfRighting(30f));
        }

        [Test]
        public void StabilityAssist_OnlyCapsTheLean_ItNeverWeakensTheSteering()
        {
            // Design §3.3: "limits lean to 50°. Disables nothing else."
            foreach (var spec in BikeCatalog.All)
            {
                var plain = new LeanModel(spec);
                var assisted = new LeanModel(spec);
                var s = assisted.Config; s.StabilityAssist = true; assisted.Config = s;
                for (float v = 2f; v <= 85f; v += 3f)
                    for (float steer = 0.2f; steer <= 1f; steer += 0.2f)
                    {
                        float free = plain.TargetLeanDeg(steer, v, 1f);
                        Assert.AreEqual(MathUtil.Min(50f, free), assisted.TargetLeanDeg(steer, v, 1f), 1e-3f, $"{spec.id} steer {steer:0.0} at {v} m/s");
                    }
            }
        }

        [Test]
        public void LateralComShift_FollowsLeanSign()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            var o = model.Step(new LeanModel.Input { SpeedMs = 20f, LeanDeg = 40f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.Greater(o.LateralComShiftM, 0f);
            Assert.AreEqual(model.Config.HangOffFraction * spec.cgHeightM * MathUtil.Sin(40f * MathUtil.Deg2Rad), o.LateralComShiftM, 1e-4f);
            o = model.Step(new LeanModel.Input { SpeedMs = 20f, LeanDeg = -40f, GripMultiplier = 1f, Grounded = true, Dt = 0.01f });
            Assert.Less(o.LateralComShiftM, 0f);
        }
        // ------------------------------------------------------------------ friction-limited lean

        static float HoldableLean(BikeSpec spec, float wetness, float surfaceGrip, bool warm, out TireModel tyre)
        {
            tyre = new TireModel(spec);
            if (warm) tyre.SetWarmup01(1f);
            return tyre.HoldableLeanDeg(wetness, surfaceGrip, LeanModel.Settings.Default.GripLeanUtilisation);
        }

        [Test]
        public void GripLeanLimit_AHeldSteerInputNeverAsksTheTyresForMoreThanTheyHave()
        {
            // The controller steers to the kinematic radius of the lean, so the tyres must supply g·tan(lean). For every
            // catalog bike, tyre tier, speed and condition the settled full-steer target stays inside the friction at that lean.
            foreach (var id in BikeCatalog.Ids)
            for (int tier = 0; tier <= UpgradeCatalog.MaxLevel; tier++)
            {
                var spec = UpgradeCatalog.ApplyOne(BikeCatalog.Get(id), UpgradeCategory.Tires, tier);
                foreach (var (wetness, surface, warm, name) in new[] { (0f, 1f, true, "dry warm"), (0f, 1f, false, "dry cold"), (1f, 1f, true, "wet"), (1f, 1f, false, "wet cold"), (1f, 0.85f, false, "wet paint") })
                {
                    float limit = HoldableLean(spec, wetness, surface, warm, out var tyre);
                    for (float kmh = 20f; kmh <= 320f; kmh += 10f)
                    {
                        var model = new LeanModel(spec);
                        model.ResetWithSteer(1f);
                        LeanModel.Output o = default;
                        for (int k = 0; k < 3; k++)
                            o = model.Step(new LeanModel.Input { Steer = 1f, SpeedMs = Units.KmhToMs(kmh), GripMultiplier = 1f, GripLeanLimitDeg = limit, Grounded = true, Dt = 0.01f });
                        float need = MathUtil.Tan(o.TargetLeanDeg * MathUtil.Deg2Rad);
                        // The peak of the curves the WheelColliders are really given, front and rear, stiffness included.
                        float front = tyre.Evaluate(tyre.FrontReferenceLoadN, tyre.FrontReferenceLoadN, o.TargetLeanDeg, wetness, surface, spec.frontTireStiffness, 0f, 0f).Sideways.PeakValue;
                        float rear = tyre.Evaluate(tyre.RearReferenceLoadN, tyre.RearReferenceLoadN, o.TargetLeanDeg, wetness, surface, spec.rearTireStiffness, 0f, 0f).Sideways.PeakValue;
                        float have = MathUtil.Min(front, rear);
                        Assert.LessOrEqual(need, 0.95f * have, $"{id} tyres {tier} {name} {kmh} km/h: target {o.TargetLeanDeg:0.0} deg needs mu {need:0.00}, the tyre has {have:0.00}");
                        Assert.LessOrEqual(o.EffectiveTargetLeanDeg, o.LeanLimitDeg + 1e-3f);
                        Assert.LessOrEqual(o.LeanLimitDeg, limit + 1e-3f);
                    }
                }
            }
        }

        [Test]
        public void GripLeanLimit_WithoutIt_TheDesignCurveAsksForMoreThanTheTyreHas()
        {
            // Documents why the limit exists: the stock bike's full-steer target at 90 km/h is the mechanical 58 degrees,
            // which needs tan(58) = 1.6 g from a tyre whose edge grip there is under 0.9.
            var spec = Spec();
            var model = new LeanModel(spec);
            var tyre = new TireModel(spec);
            tyre.SetWarmup01(1f);
            float target = model.TargetLeanDeg(1f, 25f, 1f);
            Assert.AreEqual(spec.maxLeanDeg, target, 0.01f);
            Assert.Greater(MathUtil.Tan(target * MathUtil.Deg2Rad), 1.5f * tyre.FrictionCoefficient(tyre.RearReferenceLoadN, tyre.RearReferenceLoadN, target, 0f, 1f));
            float limit = tyre.HoldableLeanDeg(0f, 1f, model.Config.GripLeanUtilisation);
            Assert.AreEqual(limit, model.TargetLeanDeg(1f, 25f, 1f, limit), 1e-3f, "with the limit the same input commands what the tyre can hold");
            Assert.AreEqual(-limit, model.TargetLeanDeg(-1f, 25f, 1f, limit), 1e-3f);
            Assert.AreEqual(model.TargetLeanDeg(0.3f, 25f, 1f), model.TargetLeanDeg(0.3f, 25f, 1f, limit), 1e-4f, "small inputs are untouched");
            Assert.AreEqual(LeanModel.MinLeanLimitDeg, model.LeanLimitDeg(1f, 1f), 1e-4f, "on ice the bike can still be steered a little");
            Assert.AreEqual(model.LeanLimitDeg(1f), model.LeanLimitDeg(1f, 0f), 1e-4f, "0 = no friction limit known");
        }

        [Test]
        public void GripLeanLimit_FollowsAChangeOfGripSmoothly_AndThePlantSettlesOnIt()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            model.ResetWithSteer(1f);
            LeanModel.Input In(float limit) => new LeanModel.Input { Steer = 1f, SpeedMs = 25f, GripMultiplier = 1f, GripLeanLimitDeg = limit, Grounded = true, Dt = 0.01f };
            var o = model.Step(In(47f));
            Assert.AreEqual(47f, o.LeanLimitDeg, 1e-3f, "the first value is taken as is");
            o = model.Step(In(37f));                                       // a painted line for one step
            Assert.Greater(o.LeanLimitDeg, 46.5f, "one step on a slippery patch barely moves the limit");
            for (int k = 0; k < 24; k++) o = model.Step(In(37f));          // 0.25 s on it: one time constant
            Assert.AreEqual(37f + 10f * MathUtil.Exp(-1f), o.LeanLimitDeg, 0.3f);
            for (int k = 0; k < 200; k++) o = model.Step(In(37f));
            Assert.AreEqual(37f, o.LeanLimitDeg, 0.01f);
            Assert.AreEqual(37f, o.TargetLeanDeg, 0.01f);
            o = model.Step(In(0f));
            Assert.AreEqual(spec.maxLeanDeg, o.LeanLimitDeg, 1e-3f, "no limit supplied: back to the spec's own");

            var sim = Sim(spec, out var m2);
            var cfg = sim.Config; cfg.GripLeanLimitDeg = 40f; sim.Config = cfg;
            sim.Reset(30f);
            float max = 0f;
            while (sim.Time < 4f) { sim.Step(1f); max = MathUtil.Max(max, sim.LeanDeg); }
            Assert.AreEqual(40f, sim.LeanDeg, 1f, "full steer settles on the friction limit");
            Assert.Less(max, 40f * 1.1f, "without overshooting it by much");
        }

        [Test]
        public void StabilityAssist_AndFrictionLimit_TheSmallerOneWins()
        {
            var spec = Spec();
            var model = new LeanModel(spec);
            var s = model.Config; s.StabilityAssist = true; model.Config = s;
            Assert.AreEqual(50f, model.LeanLimitDeg(1f, 55f), 1e-3f);
            Assert.AreEqual(44f, model.LeanLimitDeg(1f, 44f), 1e-3f);
        }

        // ------------------------------------------------------------------ rate loop vs the rigid body

        static float RollInertiaCm(BikeSpec spec) => 25f * spec.TotalMassKg / 275f;      // MotorcycleBuilder's default tensor

        /// <summary>Steps the model against a body that rolls freely about its own centre of mass (tyres sliding sideways:
        /// the lightest plant the roll torque can meet). Returns the largest number of consecutive steps on which the
        /// roll rate changed sign, and the largest |torque| / limit after the first few steps.</summary>
        static int FreeBodyAlternations(BikeSpec spec, float speed, bool supplyInertia, out float lateTorqueFraction, out float finalRate)
        {
            var model = new LeanModel(spec);
            float inertia = RollInertiaCm(spec);
            float lean = 0.5f, rate = 20f, prev = rate;
            int run = 0, worst = 0;
            lateTorqueFraction = 0f;
            model.Reset();
            for (int k = 0; k < 400; k++)
            {
                var o = model.Step(new LeanModel.Input { SpeedMs = speed, LeanDeg = lean, LeanRateDegS = rate, GripMultiplier = 1f, Grounded = true, RollInertiaKgM2 = supplyInertia ? inertia : 0f, Dt = 0.01f });
                rate += o.RollTorqueNm / inertia * 0.01f * MathUtil.Rad2Deg;
                lean += rate * 0.01f;
                if (rate * prev < 0f && MathUtil.Abs(rate - prev) > 1f) { run++; if (run > worst) worst = run; } else run = 0;
                prev = rate;
                if (k > 10) lateTorqueFraction = MathUtil.Max(lateTorqueFraction, MathUtil.Abs(o.RollTorqueNm) / (model.Config.TorqueLimit * model.Mgh));
            }
            finalRate = rate;
            return worst;
        }

        [Test]
        public void RateLoop_DoesNotChatterAgainstTheRigidBodysOwnInertia_AnyBikeAnyHandlingTierAtTopSpeed()
        {
            foreach (var id in BikeCatalog.Ids)
            {
                for (int tier = 0; tier <= 3; tier++)
                {
                    var spec = UpgradeCatalog.ApplyOne(BikeCatalog.Get(id), UpgradeCategory.Handling, tier);
                    var model = new LeanModel(spec);
                    float top = Units.KmhToMs(spec.topSpeedKmh);
                    float inertia = RollInertiaCm(spec);
                    foreach (float v in new[] { 10f, 30f, top })
                    {
                        float stepGain = MathUtil.Min(model.NominalRateGain(v), model.MaxRateGain(inertia, 0.01f)) * model.Mgh * 0.01f / inertia;
                        Assert.LessOrEqual(stepGain, model.Config.RateLoopMaxStepGain + 1e-4f, $"{id} tier {tier} at {v} m/s: per-step loop gain");
                        int alternations = FreeBodyAlternations(spec, v, true, out float lateTorque, out float finalRate);
                        Assert.LessOrEqual(alternations, 1, $"{id} tier {tier} at {v} m/s: the roll rate must not flip sign step after step");
                        Assert.Less(lateTorque, 0.5f, $"{id} tier {tier} at {v} m/s: the torque must not sit on its limit");
                        Assert.Less(MathUtil.Abs(finalRate), 0.5f, $"{id} tier {tier} at {v} m/s: settles");
                    }
                }
            }
        }

        [Test]
        public void RateLoop_Unbounded_IsTheLimitCycleTheBoundRemoves()
        {
            // The fastest bike with the Handling upgrade (+ lean damping): without the plant's inertia the nominal gain is
            // more than twice the dead-beat gain at top speed and the loop bangs between the torque limits every step.
            var spec = UpgradeCatalog.ApplyOne(BikeCatalog.Get(BikeCatalog.Hyperion1400R), UpgradeCategory.Handling, 3);
            var model = new LeanModel(spec);
            float top = Units.KmhToMs(spec.topSpeedKmh);
            float inertia = RollInertiaCm(spec);
            Assert.Greater(model.NominalRateGain(top) * model.Mgh * 0.01f / inertia, 2f, "nominal per-step gain is past the stability limit");
            int alternations = FreeBodyAlternations(spec, top, false, out float lateTorque, out _);
            Assert.Greater(alternations, 50, "unbounded: sign flips every step");
            Assert.Greater(lateTorque, 0.99f, "at the torque limit");
            Assert.IsTrue(float.IsPositiveInfinity(model.MaxRateGain(0f, 0.01f)), "no inertia supplied = no bound (stand-alone use of the model)");
            var o = model.Step(new LeanModel.Input { SpeedMs = top, LeanRateDegS = 10f, GripMultiplier = 1f, Grounded = true, RollInertiaKgM2 = inertia, Dt = 0.01f });
            Assert.AreEqual(model.MaxRateGain(inertia, 0.01f), o.RateGain, 1e-4f, "the applied gain is the bound");
            Assert.Less(o.RateGain, model.NominalRateGain(top));
        }
    }
}

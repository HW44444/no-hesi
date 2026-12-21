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
        public void Countersteer_InitialLeanRateOpposesSteer_ThenSettlesWithIt(float steer)
        {
            var spec = Spec();
            var sim = Sim(spec, out var model);
            sim.Reset(30f);
            float sumRate = 0f; int n = 0;
            while (sim.Time < 0.08f) { sim.Step(steer); sumRate += sim.LeanRateDegS; n++; }
            float meanEarlyRate = sumRate / n;
            Assert.Less(meanEarlyRate * steer, 0f, "mean lean rate in the first 80 ms must be opposite to the steer");
            Assert.Less(sim.LeanDeg * steer, 0f, "the bike briefly leans the other way");
            Assert.Greater(System.Math.Abs(sim.LeanDeg), 0.5f, "the counter-lean must be visible");
            while (sim.Time < 0.4f) sim.Step(steer);
            Assert.Greater(sim.LeanRateDegS * steer, 0f, "after the pulse the lean rate follows the steer");
            Assert.Greater(sim.LeanDeg * steer, 10f);
            float lean = sim.Run(steer, 3f);
            Assert.AreEqual(model.TargetLeanDeg(steer, 30f, 1f), lean, 1.5f);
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

        [Test]
        public void LowSpeed_DivergesWithoutInput()
        {
            var spec = Spec();
            var sim = Sim(spec, out _);
            sim.Reset(2f, 2f);
            float lean = sim.Run(0f, 6f);
            Assert.Greater(lean, 30f, "an unbalanced bike at walking pace falls over");
            sim.Reset(0f, -2f);
            lean = sim.Run(0f, 6f);
            Assert.Less(lean, -30f);
        }

        [TestCase(2f)]
        [TestCase(0f)]
        [TestCase(1f)]
        public void LowSpeed_SteerFeedbackKeepsItUpright(float speed)
        {
            var spec = Spec();
            var sim = Sim(spec, out _);
            sim.Reset(speed, 2f);
            float maxAbs = 0f;
            while (sim.Time < 10f)
            {
                float steer = MathUtil.Clamp(0.08f * sim.LeanDeg + 0.02f * sim.LeanRateDegS, -1f, 1f);   // steer into the fall
                sim.Step(steer);
                if (System.Math.Abs(sim.LeanDeg) > maxAbs) maxAbs = System.Math.Abs(sim.LeanDeg);
            }
            Assert.Less(maxAbs, 10f);
            Assert.Less(System.Math.Abs(sim.LeanDeg), 2f);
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

            // Through Step: a launch with the rear spinning, upright, keeps the balancing torque the rider's steer asks for.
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
            var sim = Sim(spec, out var model);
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
    }
}

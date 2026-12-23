using System.Collections;
using System.Collections.Generic;
using NoHesi.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode
{
    /// <summary>
    /// Scene-level physics scenarios (design.md §16, physics area): run inside Unity's PlayMode test runner.
    /// Each test builds flat ground and a bike from code and destroys them afterwards.
    /// </summary>
    public class MotorcycleScenarioTests
    {
        GameObject ground;
        MotorcycleController bike;
        ScriptedInputSource input;
        BikeTestRig.TestWeather weather;
        StraightRoad road;

        /// <summary>A straight road along +Z through the origin that is, or is not, a bridge (for the crosswind).</summary>
        sealed class StraightRoad : IRoadNetwork
        {
            public bool OnBridge;
            public RoadSample Sample(Vector3 worldPosition) => new RoadSample
            {
                Valid = true, DistanceAlong = worldPosition.z, Center = new Vector3(0f, 0f, worldPosition.z),
                Forward = Vector3.forward, Right = Vector3.right, Up = Vector3.up, LaneWidth = 3.5f, LaneCount = 3, NearestLane = 1,
                LateralOffset = worldPosition.x, LaneCountAhead = 3, OnBridge = OnBridge,
            };
            public RoadSample SampleAt(float distanceAlong) => Sample(new Vector3(0f, 0f, distanceAlong));
            public float GeneratedLength => 100000f;
            public void EnsureGenerated(float distanceAlong) { }
            public void ReleaseBefore(float distanceAlong) { }
            public void GetUpcomingEvents(float distanceAlong, float lookaheadM, List<RoadEvent> results) { }
            public void GetCenterline(float distanceAlong, float behindM, float aheadM, float stepM, List<Vector3> results) { }
        }

        [SetUp]
        public void SetUp()
        {
            ground = BikeTestRig.CreateFlatGround();
            Physics.gravity = new Vector3(0f, -9.81f, 0f);
        }

        [TearDown]
        public void TearDown()
        {
            if (ReferenceEquals(GameServices.Get<IWeatherState>(), weather)) GameServices.Unregister<IWeatherState>();
            weather = null;
            if (ReferenceEquals(GameServices.Get<IRoadNetwork>(), road)) GameServices.Unregister<IRoadNetwork>();
            road = null;
            if (bike != null) BikeTestRig.Destroy(bike.gameObject);
            BikeTestRig.Destroy(ground);
            bike = null; input = null; ground = null;
        }

        void Spawn(float speedMs, float rollDeg = 0f, BikeSpec spec = null)
        {
            bike = BikeTestRig.CreateBike(spec ?? new BikeSpec(), new Vector3(0f, 0.05f, 0f));
            input = BikeTestRig.AttachScriptedInput(bike);
            // Quaternion.Euler(0,0,-x) leans RIGHT (+ in telemetry)
            bike.ResetTo(new Vector3(0f, 0.05f, 0f), Quaternion.Euler(0f, 0f, -rollDeg), speedMs);
        }

        // 1 ---------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario1_StraightLineAcceleration_Reaches27MsWithin4Seconds()
        {
            Spawn(0f);
            yield return BikeTestRig.SimulateSeconds(0.5f);          // settle on the suspension
            float maxSpeed = 0f;
            float maxLean = 0f;
            yield return BikeTestRig.SimulateSeconds(4f, t =>
            {
                input.Next = new RiderInput { Throttle = 1f, Steer = BikeTestRig.BalanceSteer(bike.Telemetry) };
                maxSpeed = Mathf.Max(maxSpeed, bike.Telemetry.SpeedMs);
                maxLean = Mathf.Max(maxLean, Mathf.Abs(bike.Telemetry.LeanDeg));
                return true;
            });
            Assert.GreaterOrEqual(maxSpeed, 27f, "full throttle should reach 27 m/s (~97 km/h) within 4 s; reached " + maxSpeed);
            Assert.Less(maxLean, 5f, "the bike should stay upright while accelerating; max lean " + maxLean);
            Assert.Greater(bike.Telemetry.Gear, 0);
            Assert.Greater(bike.Telemetry.DistanceM, 40f, "odometer should accumulate");
        }

        // 2 ---------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario2_EmergencyBraking_From30MsStopsWithin60Metres()
        {
            Spawn(30f);
            input.Next = new RiderInput { Throttle = 0.3f };
            yield return BikeTestRig.SimulateSeconds(0.3f);           // let the velocity change land and the suspension settle
            Vector3 start = bike.transform.position;
            float startSpeed = bike.Telemetry.SpeedMs;
            Assert.Greater(startSpeed, 27f, "bike should be doing ~30 m/s before braking; was " + startSpeed);
            float stopTime = -1f, maxLeanBraking = 0f;
            yield return BikeTestRig.SimulateSeconds(8f, t =>
            {
                input.Next = new RiderInput { FrontBrake = 1f, RearBrake = 0.5f, Steer = BikeTestRig.BalanceSteer(bike.Telemetry) };
                maxLeanBraking = Mathf.Max(maxLeanBraking, Mathf.Abs(bike.Telemetry.LeanDeg));
                if (bike.Telemetry.SpeedMs < 1f) { stopTime = t; return false; }
                return true;
            });
            float distance = Vector3.Distance(start, bike.transform.position);
            Assert.Greater(stopTime, 0f, "the bike must come to a stop");
            // The Core 1-D model's prediction for the same inputs on the same (cold) tyres is the yardstick: about 49 m.
            float predicted = new LongitudinalSimulator(bike.Spec).BrakingDistance(startSpeed, 1f, 0.5f, false);
            Assert.That(distance, Is.InRange(0.75f * predicted, 1.3f * predicted), "stopping distance from " + startSpeed + " m/s: " + distance + " m, model " + predicted + " m");
            Assert.Less(maxLeanBraking, 10f, "the bike stays upright under braking; max lean " + maxLeanBraking);
        }

        // 3 ---------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario3a_LowSpeedBalance_ExpertMode_SteerFeedbackKeepsItWithin20Degrees()
        {
            Spawn(1.5f, 1f);
            bike.lean.lowSpeedAssist = 0f;                           // expert: no walking mode, the rider balances with the bars
            float maxLean = 0f;
            yield return BikeTestRig.SimulateSeconds(5f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput
                {
                    Steer = BikeTestRig.BalanceSteer(tm, 0.1f, 0.025f),
                    Throttle = BikeTestRig.HoldSpeedThrottle(1.5f, tm.SpeedMs, 0.3f, 0.05f),
                };
                maxLean = Mathf.Max(maxLean, Mathf.Abs(tm.LeanDeg));
                return true;
            });
            Assert.Less(maxLean, 20f, "balanced bike at walking pace stays within 20 degrees; max " + maxLean);
            Assert.Less(Mathf.Abs(bike.Telemetry.LeanDeg), 20f);
        }

        [UnityTest]
        public IEnumerator Scenario3b_LowSpeedBalance_ExpertMode_NoInputFallsPast45DegreesAtThePaceOfGravity()
        {
            Spawn(1.5f, 2f);
            bike.lean.lowSpeedAssist = 0f;
            float timeToFall = -1f;
            yield return BikeTestRig.SimulateSeconds(6f, t =>
            {
                input.Next = RiderInput.None;
                if (Mathf.Abs(bike.Telemetry.LeanDeg) > 45f) { timeToFall = t; return false; }
                return true;
            });
            Assert.Greater(timeToFall, 0f, "an unbalanced bike at walking pace must fall over within 6 s; lean was " + bike.Telemetry.LeanDeg);
            Assert.Greater(timeToFall, 0.5f, "...but not instantly");
            Assert.Less(timeToFall, 3f, "and at the pace of gravity (about 1.1 s from 2 degrees for the pendulum), not sinking through the controller's damper; took " + timeToFall + " s");
        }

        [UnityTest]
        public IEnumerator Scenario3c_WalkingMode_Default_TheBikeStaysUpWithNoInput_RollingAndStopped()
        {
            // Design §6.2: below 15 km/h the bike is held up so it can be ridden away from a stop.
            Spawn(1.5f, 4f);
            float maxLean = 0f;
            yield return BikeTestRig.SimulateSeconds(4f, t =>
            {
                input.Next = new RiderInput { Throttle = BikeTestRig.HoldSpeedThrottle(1.5f, bike.Telemetry.SpeedMs, 0.3f, 0.05f) };
                if (t > 1f) maxLean = Mathf.Max(maxLean, Mathf.Abs(bike.Telemetry.LeanDeg));
                return true;
            });
            Assert.Less(maxLean, 3f, "walking pace, no steer: upright; max lean after 1 s " + maxLean);
            yield return BikeTestRig.SimulateSeconds(4f, t => { input.Next = new RiderInput { FrontBrake = 0.4f, RearBrake = 0.4f }; return true; });
            Assert.Less(Mathf.Abs(bike.Telemetry.SpeedMs), 0.3f, "braked to a stop");
            Assert.Less(Mathf.Abs(bike.Telemetry.LeanDeg), 3f, "and it stays up at a stop; lean " + bike.Telemetry.LeanDeg);
            yield return BikeTestRig.SimulateSeconds(1.5f, t => { input.Next = new RiderInput { Steer = 1f }; return true; });
            Assert.Less(Mathf.Abs(bike.Telemetry.LeanDeg), 6f, "turning the bars of a stopped bike does not push it over; lean " + bike.Telemetry.LeanDeg);
            Assert.Greater(bike.Telemetry.SteerDeg, 10f, "the bars steer the front wheel directly");
        }

        // 4 ---------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario4_HighSpeedCornering_SteadyLeanAndYawRate()
        {
            Spawn(30f);
            input.Next = new RiderInput { Throttle = 0.3f };
            yield return BikeTestRig.SimulateSeconds(0.5f);
            // Apply steer and let the lean build up.
            yield return BikeTestRig.SimulateSeconds(1.5f, t =>
            {
                input.Next = new RiderInput { Steer = 0.5f, Throttle = BikeTestRig.HoldSpeedThrottle(30f, bike.Telemetry.SpeedMs) };
                return true;
            });
            float minLean = float.MaxValue, maxLean = float.MinValue, minYaw = float.MaxValue, maxSlip = 0f, yawSum = 0f;
            int steps = 0;
            yield return BikeTestRig.SimulateSeconds(3f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { Steer = 0.5f, Throttle = BikeTestRig.HoldSpeedThrottle(30f, tm.SpeedMs) };
                minLean = Mathf.Min(minLean, tm.LeanDeg);
                maxLean = Mathf.Max(maxLean, tm.LeanDeg);
                minYaw = Mathf.Min(minYaw, tm.YawRateDegS);
                yawSum += tm.YawRateDegS;
                maxSlip = Mathf.Max(maxSlip, Mathf.Max(tm.FrontSlip, tm.RearSlip));
                steps++;
                return true;
            });
            Assert.Greater(steps, 250);
            float target = bike.LastLeanOutput.TargetLeanDeg;
            Assert.That(target, Is.InRange(35f, 45f), "steer 0.5 at 30 m/s commands about 39 degrees; target " + target);
            Assert.GreaterOrEqual(minLean, target - 6f, "the lean holds on its target; min " + minLean + ", target " + target);
            Assert.LessOrEqual(maxLean, target + 6f, "max " + maxLean + ", target " + target);
            Assert.Greater(minYaw, 0f, "turning right = positive yaw rate throughout; min " + minYaw);
            // The yaw rate is the heading rate about the world vertical: in a steady corner it is g·tan(lean)/v.
            float kinematicYaw = MathUtil.Gravity * Mathf.Tan(bike.Telemetry.LeanDeg * Mathf.Deg2Rad) / bike.Telemetry.SpeedMs * Mathf.Rad2Deg;
            Assert.AreEqual(kinematicYaw, yawSum / steps, 0.25f * kinematicYaw, "the bike turns at the radius of its lean; mean yaw rate " + yawSum / steps);
            Assert.Less(maxSlip, 1.2f, "inside the grip: the tyres are not sliding in a steady corner; max combined slip " + maxSlip);
            Assert.Greater(bike.Telemetry.SpeedMs, 20f, "speed should be held through the corner");
        }

        // 5 ---------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario5_Countersteering_FrontWheelFlicksAway_AndTheBikeRollsIntoTheTurnAtOnce()
        {
            // Design §6.3 / scenario 6: a steer step makes the FRONT WHEEL turn the other way for a moment; the roll itself
            // starts the commanded way at once, as on a real motorcycle (no wrong-way lean, no input dead time).
            Spawn(30f);
            input.Next = new RiderInput { Throttle = 0.3f };
            yield return BikeTestRig.SimulateSeconds(0.5f);
            float minSteer = float.MaxValue, minRate = float.MaxValue, minLean = float.MaxValue, leanAt02 = 0f;
            yield return BikeTestRig.SimulateSeconds(0.2f, t =>
            {
                input.Next = new RiderInput { Steer = 1f, Throttle = 0.3f };
                minSteer = Mathf.Min(minSteer, bike.Telemetry.SteerDeg);
                minRate = Mathf.Min(minRate, bike.Telemetry.LeanRateDegS);
                minLean = Mathf.Min(minLean, bike.Telemetry.LeanDeg);
                leanAt02 = bike.Telemetry.LeanDeg;
                return true;
            });
            float maxRateLater = float.MinValue;
            yield return BikeTestRig.SimulateSeconds(0.5f, t =>
            {
                input.Next = new RiderInput { Steer = 1f, Throttle = 0.3f };
                maxRateLater = Mathf.Max(maxRateLater, bike.Telemetry.LeanRateDegS);
                return true;
            });
            Assert.Less(minSteer, -0.2f, "the front wheel flicks LEFT on a right steer step; min steer angle " + minSteer);
            Assert.Greater(minRate, -8f, "the roll never goes the wrong way by more than noise; min lean rate " + minRate);
            Assert.Greater(minLean, -1f, "no wrong-way lean; min " + minLean);
            Assert.Greater(leanAt02, 3f, "0.2 s after the input the bike is already leaning into the turn; lean " + leanAt02);
            Assert.Greater(maxRateLater, 20f, "and keeps rolling right; max rate " + maxRateLater);
            Assert.Greater(bike.Telemetry.LeanDeg, 15f);
            Assert.Greater(bike.Telemetry.SteerDeg, 0f, "the flick has decayed: steady steer is into the turn");
        }

        // 6 ---------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario6_MaximumLean_FullSteerAt40Ms_HoldsTheGripLimitWithoutSliding()
        {
            var spec = new BikeSpec();
            Spawn(40f, 0f, spec);
            input.Next = new RiderInput { Throttle = 0.4f };
            yield return BikeTestRig.SimulateSeconds(0.5f);
            float maxLean = 0f, finalLean = 0f, lateSlip = 0f, minAuthority = 1f;
            yield return BikeTestRig.SimulateSeconds(4f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { Steer = 1f, Throttle = BikeTestRig.HoldSpeedThrottle(40f, tm.SpeedMs) };
                maxLean = Mathf.Max(maxLean, Mathf.Abs(tm.LeanDeg));
                finalLean = tm.LeanDeg;
                if (t > 2f) lateSlip = Mathf.Max(lateSlip, Mathf.Max(tm.FrontSlip, tm.RearSlip));
                minAuthority = Mathf.Min(minAuthority, bike.LastLeanOutput.GripAuthority);
                return true;
            });
            // Full stick on tyres that are still cold: the command is the friction limit (about 44 degrees), below both the
            // design curve at this speed (48) and the mechanical limit (58), and the tyres hold it.
            float target = bike.LastLeanOutput.TargetLeanDeg;
            float holdable = bike.Tires.HoldableLeanDeg(0f, 1f, bike.lean.gripLeanUtilisation);
            Assert.AreEqual(holdable, bike.LastLeanOutput.LeanLimitDeg, 1.5f, "the lean limit in force is what the tyres can hold");
            Assert.LessOrEqual(target, holdable + 1.5f, "full steer commands no more than that; target " + target + ", holdable " + holdable);
            Assert.Less(holdable, spec.maxLeanDeg, "on the stock tyre the grip, not the mechanical limit, decides");
            Assert.LessOrEqual(maxLean, spec.maxLeanDeg + 3f, "lean must never exceed the spec limit (+3 deg tolerance); max " + maxLean);
            Assert.LessOrEqual(maxLean, target + 5f, "nor overshoot the command by much; max " + maxLean + ", target " + target);
            Assert.AreEqual(target, finalLean, 4f, "and it settles on the command; final " + finalLean);
            Assert.Less(lateSlip, 1.2f, "holding a full steer input must not slide the tyres; max combined slip in the last 2 s " + lateSlip);
            Assert.Greater(minAuthority, 0.9f, "the roll controller never loses the tyres; min grip authority " + minAuthority);
        }

        // 7 ---------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario7a_TyreTraction_LoadsAtRestArePositiveAndSumToWeight()
        {
            var spec = new BikeSpec();
            Spawn(0f, 0f, spec);
            yield return BikeTestRig.SimulateSeconds(1.5f, t =>
            {
                input.Next = new RiderInput { Steer = BikeTestRig.BalanceSteer(bike.Telemetry) };
                return true;
            });
            var tm = bike.Telemetry;
            Assert.IsTrue(tm.FrontGrounded && tm.RearGrounded);
            Assert.Greater(tm.FrontLoadN, 0f);
            Assert.Greater(tm.RearLoadN, 0f);
            float weight = spec.TotalMassKg * MathUtil.Gravity;
            Assert.AreEqual(weight, tm.FrontLoadN + tm.RearLoadN, weight * 0.15f, "axle loads should sum to the weight at rest");
            Assert.AreEqual(spec.cgRearFraction, tm.FrontLoadN / (tm.FrontLoadN + tm.RearLoadN), 0.12f, "front share follows the CoM position");
        }

        [UnityTest]
        public IEnumerator Scenario7b_TyreTraction_WetHalfGripRaisesRearSlipUnderFullThrottle()
        {
            // Dry reference
            Spawn(3f);
            float dryMaxSlip = 0f;
            yield return BikeTestRig.SimulateSeconds(2f, t =>
            {
                input.Next = new RiderInput { Throttle = 1f, Steer = BikeTestRig.BalanceSteer(bike.Telemetry) };
                dryMaxSlip = Mathf.Max(dryMaxSlip, bike.Telemetry.RearSlip);
                return true;
            });
            float drySpeed = bike.Telemetry.SpeedMs;
            BikeTestRig.Destroy(bike.gameObject);
            yield return null;

            // Wet, on a slippery surface (wet paint), through a stub weather service. Rain reaches the tyre once, through
            // the wetness blend (tireGripDry -> tireGripWet); the weather multiplier only limits the lean; the surface
            // type (0.6 of asphalt) multiplies on top.
            weather = BikeTestRig.TestWeather.Wet(0.5f);
            weather.SurfaceTypeGrip = 0.6f;
            GameServices.Register<IWeatherState>(weather);
            Spawn(3f);
            yield return null;
            float wetMaxSlip = 0f;
            yield return BikeTestRig.SimulateSeconds(2f, t =>
            {
                input.Next = new RiderInput { Throttle = 1f, Steer = BikeTestRig.BalanceSteer(bike.Telemetry) };
                wetMaxSlip = Mathf.Max(wetMaxSlip, bike.Telemetry.RearSlip);
                return true;
            });
            Assert.AreEqual(0.5f, bike.CurrentGripMultiplier, 1e-3f, "grip multiplier is read from the weather service");
            Assert.AreEqual(1f, bike.Telemetry.Wetness, 1e-3f);
            Assert.Less(bike.Telemetry.SurfaceGrip, 0.6f, "available friction should be well below dry");
            Assert.AreEqual(0.6f, bike.LastSurfaceTypeGrip, 1e-3f, "the tyre is handed the surface-type factor only: the weather multiplier inside the sample is stripped, rain is counted once");
            Assert.Greater(bike.Telemetry.SurfaceGrip, 0.6f * bike.Spec.tireGripWet * 0.6f, "not the wet blend AND the weather multiplier on top of each other; mu " + bike.Telemetry.SurfaceGrip);
            Assert.Greater(wetMaxSlip, dryMaxSlip, "rear slip rises on a wet, low-grip surface");
            Assert.Greater(wetMaxSlip, 0.5f, "the rear tyre should spin up appreciably; max combined slip " + wetMaxSlip);
            Assert.Less(bike.Telemetry.SpeedMs, drySpeed, "wheelspin costs acceleration");
        }

        // Additional physics checks ---------------------------------------------------------------
        [UnityTest]
        public IEnumerator StraightLine_HoldsHeadingAt100KmhWithLeanUnder2Degrees()
        {
            Spawn(Units.KmhToMs(100f));
            input.Next = new RiderInput { Throttle = 0.3f };
            yield return BikeTestRig.SimulateSeconds(1f);
            float maxLean = 0f;
            Vector3 start = bike.transform.position;
            yield return BikeTestRig.SimulateSeconds(10f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { Throttle = BikeTestRig.HoldSpeedThrottle(Units.KmhToMs(100f), tm.SpeedMs) };
                maxLean = Mathf.Max(maxLean, Mathf.Abs(tm.LeanDeg));
                return true;
            });
            Assert.Less(maxLean, 2f, "a bike with no steer input tracks straight at 100 km/h; max lean " + maxLean);
            Vector3 travelled = bike.transform.position - start;
            Assert.Less(Mathf.Abs(travelled.x), 0.05f * travelled.z, "no lateral drift");
        }

        [UnityTest]
        public IEnumerator PowerWheelie_FrontWheelLiftsUnderFullThrottleWithWeightBack()
        {
            Spawn(6f);
            input.Next = new RiderInput { Throttle = 0.2f };
            yield return BikeTestRig.SimulateSeconds(0.5f);
            float liftTime = -1f, maxPitch = 0f;
            yield return BikeTestRig.SimulateSeconds(3f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { Throttle = 1f, RiderWeight = -1f, Steer = BikeTestRig.BalanceSteer(tm) };
                maxPitch = Mathf.Max(maxPitch, tm.PitchDeg);
                if (!tm.FrontGrounded && tm.RearGrounded && tm.PitchDeg > 5f) { liftTime = t; return false; }
                return true;
            });
            Assert.Greater(liftTime, 0f, "full throttle in first with the rider back lifts the front wheel (emergent, no scripted pitch); max pitch " + maxPitch);

            // Keep it up for a moment: the speed is measured along the road, not along the pitched frame, so it does not
            // drop by cos(pitch) while the wheel is in the air (speedo, police minimum speed, wheelie distance).
            float worstSpeedError = 0f, pitchSeen = 0f, maxLean = 0f;
            yield return BikeTestRig.SimulateSeconds(0.6f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { Throttle = tm.PitchDeg < 30f ? 1f : 0.2f, RiderWeight = -1f };
                Vector3 v = bike.Velocity;
                float ground = new Vector3(v.x, 0f, v.z).magnitude;
                if (tm.PitchDeg > 10f && ground > 3f)
                {
                    worstSpeedError = Mathf.Max(worstSpeedError, Mathf.Abs(tm.SpeedMs - ground) / ground);
                    pitchSeen = Mathf.Max(pitchSeen, tm.PitchDeg);
                }
                maxLean = Mathf.Max(maxLean, Mathf.Abs(tm.LeanDeg));
                return true;
            });
            Assert.Greater(pitchSeen, 10f, "the wheelie developed; pitch " + pitchSeen);
            Assert.Less(worstSpeedError, 0.02f, "telemetry speed stays within 2 % of the ground speed at " + pitchSeen + " deg of pitch; worst error " + worstSpeedError);
            Assert.Less(maxLean, 10f, "and the bike stays in line; max lean " + maxLean);
        }

        [UnityTest]
        public IEnumerator ResetTo_SetsPoseAndSpeed_AndCrashDisablesDrive()
        {
            Spawn(0f);
            yield return BikeTestRig.SimulateSeconds(0.2f);
            bike.ResetTo(new Vector3(10f, 0.05f, 20f), Quaternion.Euler(0f, 90f, 0f), 20f);
            yield return BikeTestRig.SimulateSeconds(0.05f);
            Assert.AreEqual(20f, bike.Telemetry.SpeedMs, 2f, "ResetTo sets the forward speed");
            Assert.Less(Vector3.Distance(bike.transform.position, new Vector3(10f, 0.05f, 20f)), 2f);
            Assert.Greater(bike.Telemetry.Gear, 0);
            bike.SetCrashed(true);
            yield return BikeTestRig.SimulateSeconds(1f, t => { input.Next = new RiderInput { Throttle = 1f, Steer = 1f }; return true; });
            Assert.IsTrue(bike.IsCrashed);
            Assert.AreEqual(0f, bike.Telemetry.ThrottleApplied, 1e-4f, "no drive while crashed");
            Assert.AreEqual(0f, bike.RearWheel.motorTorque, 1e-4f);
            Assert.AreEqual(1f, bike.LastInput.Throttle, 1e-4f, "LastInput still reports the raw input");
            bike.ResetTo(Vector3.up * 0.05f, Quaternion.identity, 0f);
            Assert.IsFalse(bike.IsCrashed, "ResetTo clears the crashed state");
        }

        [UnityTest]
        public IEnumerator ResetTo_AtSpeed_FirstTelemetryIsSane_NoAccelerationSpike_NoSkid_NoStaleWheelieInfo()
        {
            Spawn(0f);
            yield return BikeTestRig.SimulateSeconds(0.2f);
            bike.SetWheelieInfo(48f, -5f, true);                     // what a looped-out previous run leaves behind
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(bike.Telemetry.WheelieActive);

            int steps = 0;
            float firstSpeed = -1f, maxAccel = 0f, maxSlip = 0f;
            bool firstWheelie = true;
            float firstMargin = 1f;
            System.Action<MotorcycleTelemetry> watch = t =>
            {
                if (steps == 0) { firstSpeed = t.SpeedMs; firstWheelie = t.WheelieActive; firstMargin = t.BalanceMarginDeg; }
                steps++;
                maxAccel = Mathf.Max(maxAccel, Mathf.Abs(t.LongitudinalAccel));
                maxSlip = Mathf.Max(maxSlip, Mathf.Max(t.FrontSlip, t.RearSlip));
            };
            bike.ResetTo(new Vector3(0f, 0.05f, 0f), Quaternion.identity, 30f);
            Assert.AreEqual(30f, bike.Velocity.magnitude, 0.01f, "the velocity is set at once, not one simulation later");
            Assert.Greater(bike.SpinUpStepsLeft, 0, "the wheels are spun up to the road speed");
            bike.TelemetryUpdated += watch;
            yield return BikeTestRig.SimulateSeconds(0.3f, t => { input.Next = new RiderInput { Throttle = 0.25f, Steer = BikeTestRig.BalanceSteer(bike.Telemetry) }; return true; });
            bike.TelemetryUpdated -= watch;

            Assert.AreEqual(30f, firstSpeed, 0.5f, "the very first telemetry after the reset reports the speed");
            Assert.IsFalse(firstWheelie, "no phantom wheelie from the previous run");
            Assert.AreEqual(0f, firstMargin, 1e-4f);
            Assert.Less(maxAccel, 40f, "no ±v/dt spike in LongitudinalAccel (that would be 3000 m/s²); max " + maxAccel);
            Assert.Greater(bike.Telemetry.SpeedMs, 29f, "no wheel-lock skid at the start; speed after 0.3 s " + bike.Telemetry.SpeedMs);
            Assert.Less(maxSlip, 1.5f, "the tyres roll from the first step; max combined slip " + maxSlip);
            Assert.AreEqual(0, bike.SpinUpStepsLeft);
            Assert.Greater(bike.RearWheel.rpm, 0.8f * 30f / bike.Spec.wheelRadiusM / Units.RpmToRadS, "rear wheel at road speed; rpm " + bike.RearWheel.rpm);
        }

        [UnityTest]
        public IEnumerator Suspension_RestsWithSag_AndTravelLeftBothWays()
        {
            Spawn(0f);
            yield return BikeTestRig.SimulateSeconds(1.5f, t => { input.Next = new RiderInput { Steer = BikeTestRig.BalanceSteer(bike.Telemetry) }; return true; });
            var tm = bike.Telemetry;
            // The builder sets JointSpring.targetPosition to 1 - sag/travel (manual: 1 = extended), so each end rests 'sag' into
            // its travel: about 0.34 front and 0.20 rear on the stock spec. If the target runs the other way in this Unity
            // version the wheels park at 1 - that (0.66 / 0.80) and this fails: tick BuildSettings.targetPositionZeroIsExtended.
            var spec = bike.Spec;
            float weight = spec.TotalMassKg * MathUtil.Gravity;
            float front = ChassisGeometry.StaticSagM(weight * spec.cgRearFraction, spec.frontSpringN, spec.frontTravelM) / spec.frontTravelM;
            float rear = ChassisGeometry.StaticSagM(weight * (1f - spec.cgRearFraction), spec.rearSpringN, spec.rearTravelM) / spec.rearTravelM;
            Assert.Less(front, 0.4f, "test premise: the expected rest points are well away from the mirrored ones");
            Assert.Less(rear, 0.4f);
            Assert.AreEqual(front, tm.SuspensionFront01, 0.1f, "front rests at sag/travel = " + front + ", not at the mirrored " + (1f - front) + "; was " + tm.SuspensionFront01);
            Assert.AreEqual(rear, tm.SuspensionRear01, 0.1f, "rear rests at sag/travel = " + rear + ", not at the mirrored " + (1f - rear) + "; was " + tm.SuspensionRear01);
        }

        [UnityTest]
        public IEnumerator Aerodynamics_WingletsLoadTheFront_AndPositiveLiftUnloadsIt()
        {
            // Mean front load over the last 0.4 s of a steady 60 m/s run, for a winglet spec and a lifting one.
            float[] meanFrontLoad = new float[2];
            float[] coefficients = { -0.03f, 0.02f };
            float speed = 0f;
            for (int run = 0; run < 2; run++)
            {
                Spawn(60f, 0f, new BikeSpec { liftCoefficient = coefficients[run] });
                bike.SetTyreWarmup(1f);
                float sum = 0f; int n = 0;
                yield return BikeTestRig.SimulateSeconds(1.2f, t =>
                {
                    input.Next = new RiderInput { Throttle = BikeTestRig.HoldSpeedThrottle(60f, bike.Telemetry.SpeedMs) };
                    if (t > 0.8f) { sum += bike.Telemetry.FrontLoadN; n++; }
                    return true;
                });
                meanFrontLoad[run] = sum / Mathf.Max(1, n);
                speed = bike.Telemetry.SpeedMs;
                float expected = 0.5f * bike.airDensity * coefficients[run] * speed * speed;
                Assert.AreEqual(expected, bike.LastLiftForceN, 0.15f * Mathf.Abs(expected), "0.5·ρ·C_L·v² at the front: " + bike.LastLiftForceN + " N at " + speed + " m/s");
                if (run == 0) Assert.Less(bike.LastLiftForceN, -30f, "winglets push down");
                else
                {
                    Assert.Greater(bike.LastLiftForceN, 20f, "a positive coefficient lifts");
                    bike.aerodynamicLift = false;
                    yield return new WaitForFixedUpdate();
                    yield return new WaitForFixedUpdate();
                    Assert.AreEqual(0f, bike.LastLiftForceN, 1e-4f, "the Inspector toggle removes the term");
                }
                BikeTestRig.Destroy(bike.gameObject);
                bike = null;
                yield return null;
            }
            // The force acts at the front axle (liftPointWheelbaseFraction 1), so the whole difference lands on the front tyre.
            float expectedDifference = 0.5f * 1.2f * (coefficients[1] - coefficients[0]) * speed * speed;      // about 108 N at 60 m/s
            float difference = meanFrontLoad[0] - meanFrontLoad[1];
            Assert.Greater(meanFrontLoad[0], meanFrontLoad[1], "winglets load the front, lift unloads it: " + meanFrontLoad[0] + " N vs " + meanFrontLoad[1] + " N");
            Assert.AreEqual(expectedDifference, difference, 0.5f * expectedDifference, "by about the difference of the two aerodynamic forces; was " + difference + " N, expected " + expectedDifference + " N");
        }

        [UnityTest]
        public IEnumerator Crosswind_BlowsOnBridgesOnly_AndStaysASmallCorrection()
        {
            road = new StraightRoad { OnBridge = false };
            GameServices.Register<IRoadNetwork>(road);
            Spawn(40f);
            float maxWind = 0f;
            yield return BikeTestRig.SimulateSeconds(2f, t =>
            {
                input.Next = new RiderInput { Throttle = BikeTestRig.HoldSpeedThrottle(40f, bike.Telemetry.SpeedMs), Steer = BikeTestRig.BalanceSteer(bike.Telemetry) };
                maxWind = Mathf.Max(maxWind, Mathf.Abs(bike.CurrentCrosswindMs));
                return true;
            });
            Assert.AreEqual(0f, maxWind, 1e-5f, "no wind off the bridge");

            road.OnBridge = true;
            float maxLean = 0f;
            yield return BikeTestRig.SimulateSeconds(8f, t =>
            {
                input.Next = new RiderInput { Throttle = BikeTestRig.HoldSpeedThrottle(40f, bike.Telemetry.SpeedMs), Steer = BikeTestRig.BalanceSteer(bike.Telemetry) };
                maxWind = Mathf.Max(maxWind, Mathf.Abs(bike.CurrentCrosswindMs));
                maxLean = Mathf.Max(maxLean, Mathf.Abs(bike.Telemetry.LeanDeg));
                return true;
            });
            Assert.Greater(maxWind, 1f, "the wind picks up on the bridge; peak " + maxWind);
            Assert.LessOrEqual(maxWind, bike.crosswindMaxMs + 1e-3f, "never more than the 4 m/s of the design");
            Assert.Less(maxLean, 12f, "a gust is never more than a small correction; max lean " + maxLean);

            road.OnBridge = false;
            yield return BikeTestRig.SimulateSeconds(bike.crosswindFadeS + 0.2f, t => { input.Next = new RiderInput { Throttle = 0.2f, Steer = BikeTestRig.BalanceSteer(bike.Telemetry) }; return true; });
            Assert.AreEqual(0f, bike.CurrentCrosswindMs, 1e-4f, "and dies away after it");
        }

        [UnityTest]
        public IEnumerator Telemetry_EventFiresEveryStep_AndRiderOffsetMovesCentreOfMass()
        {
            Spawn(0f);
            int events = 0;
            bike.TelemetryUpdated += t => events++;
            yield return BikeTestRig.SimulateSeconds(0.5f);
            Assert.GreaterOrEqual(events, 45, "TelemetryUpdated should fire once per physics step");
            float neutralZ = bike.CentreOfMassLocal.z;
            bike.ApplyRiderOffset(new Vector3(0f, -0.05f, -0.2f));
            yield return BikeTestRig.SimulateSeconds(0.05f);
            Assert.AreEqual(neutralZ - 0.2f, bike.CentreOfMassLocal.z, 1e-3f, "ApplyRiderOffset moves the centre of mass 1:1");
            float maxPitchRate = float.MinValue;
            yield return BikeTestRig.SimulateSeconds(0.08f, t =>
            {
                bike.AddPitchTorque(1500f);                      // + = nose up, one-shot: queued again every step
                maxPitchRate = Mathf.Max(maxPitchRate, bike.Telemetry.PitchRateDegS);
                return true;
            });
            Assert.Greater(maxPitchRate, 1f, "a positive pitch torque rotates the nose UP (the front suspension extends); max pitch rate " + maxPitchRate);
            Assert.IsNotNull(bike.RiderAnchor);
            Assert.IsNotNull(bike.FrontWheel);
            Assert.IsNotNull(bike.RearWheel);
            Assert.AreEqual(Layers.Bike, bike.gameObject.layer);
            Assert.AreSame(bike, GameServices.Player);
        }
        // ABS, driveline, surface and frame checks -------------------------------------------------
        [UnityTest]
        public IEnumerator Abs_FullFrontBrakeInTheWet_TheWheelNeverStaysLocked_AndTheBikeStopsUpright()
        {
            weather = BikeTestRig.TestWeather.Wet(0.62f);
            GameServices.Register<IWeatherState>(weather);
            Spawn(30f);
            input.Next = new RiderInput { Throttle = 0.3f };
            yield return BikeTestRig.SimulateSeconds(0.4f);
            float lockedS = 0f, longestLockS = 0f, minBrake = 1f, maxLean = 0f, stopTime = -1f;
            int recoveries = 0; bool above = false;
            yield return BikeTestRig.SimulateSeconds(15f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { FrontBrake = 1f };
                // Telemetry slip is the forward slip over the friction peak's 0.2: 2.5 = half-locked, 5 = locked.
                if (tm.SpeedMs > 3f)
                {
                    if (tm.FrontSlip > 2.5f) { lockedS += Time.fixedDeltaTime; longestLockS = Mathf.Max(longestLockS, lockedS); } else lockedS = 0f;
                    if (tm.FrontSlip > 0.8f) above = true; else if (above && tm.FrontSlip < 0.3f) { above = false; recoveries++; }
                    minBrake = Mathf.Min(minBrake, tm.FrontBrakeApplied);
                }
                maxLean = Mathf.Max(maxLean, Mathf.Abs(tm.LeanDeg));
                if (tm.SpeedMs < 1f) { stopTime = t; return false; }
                return true;
            });
            Assert.Greater(stopTime, 0f, "the bike stops");
            Assert.Less(minBrake, 0.6f, "the lever asks for more than the wet road gives: the ABS has to let go; least brake applied " + minBrake);
            Assert.Less(longestLockS, 0.3f, "the front wheel never stays locked; longest lock " + longestLockS + " s");
            Assert.Greater(recoveries, 1, "the slip comes back down after each release");
            Assert.Less(maxLean, 15f, "and the bike stays up; max lean " + maxLean);
        }

        [UnityTest]
        public IEnumerator Shift_WithoutQuickshifter_DoesNotKickTheRearTyre()
        {
            // The starter bike has no quickshifter: full throttle through the 1-2 upshift, then closed throttle and brakes
            // through the automatic downshift. Neither may spike the rear slip (the old clutch dump did both).
            Spawn(8f, 0f, BikeCatalog.Get(BikeCatalog.Vespo400));
            bike.SetTyreWarmup(1f);
            bool wasShifting = false; float sinceShift = 10f, slipAfterShift = 0f; int shifts = 0, startGear = 0;
            yield return BikeTestRig.SimulateSeconds(0.3f, t => { input.Next = new RiderInput { Throttle = 0.5f }; return true; });
            startGear = bike.Telemetry.Gear;
            yield return BikeTestRig.SimulateSeconds(8f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { Throttle = 1f };
                if (wasShifting && !tm.IsShifting) { sinceShift = 0f; shifts++; }
                wasShifting = tm.IsShifting;
                sinceShift += Time.fixedDeltaTime;
                if (sinceShift < 0.5f) slipAfterShift = Mathf.Max(slipAfterShift, tm.RearSlip);
                return shifts < 1 || sinceShift < 0.5f;
            });
            Assert.GreaterOrEqual(shifts, 1, "the automatic box shifted up from gear " + startGear);
            Assert.Less(slipAfterShift, 1f, "no torque surge when the clutch comes back after an upshift; max rear slip " + slipAfterShift);
            int gearBefore = bike.Telemetry.Gear; shifts = 0; sinceShift = 10f; slipAfterShift = 0f; wasShifting = false;
            yield return BikeTestRig.SimulateSeconds(8f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { FrontBrake = 0.35f };
                if (wasShifting && !tm.IsShifting) { sinceShift = 0f; shifts++; }
                wasShifting = tm.IsShifting;
                sinceShift += Time.fixedDeltaTime;
                if (sinceShift < 0.5f) slipAfterShift = Mathf.Max(slipAfterShift, tm.RearSlip);
                return tm.SpeedMs > 4f;
            });
            Assert.GreaterOrEqual(shifts, 1, "and back down from gear " + gearBefore);
            Assert.Less(slipAfterShift, 1f, "no back-torque chirp after a downshift; max rear slip " + slipAfterShift);
        }

        [UnityTest]
        public IEnumerator Driveline_EngineInertiaRidesOnTheRearWheelWhileTheClutchIsLocked()
        {
            Spawn(20f);
            float bareMass = bike.RearWheel.mass;
            Assert.AreEqual(Mathf.Max(1f, bike.Spec.rearWheelMassKg), bareMass, 1e-3f, "bare wheel during the post-reset spin-up");
            yield return BikeTestRig.SimulateSeconds(0.5f, t => { input.Next = new RiderInput { Throttle = 0.3f }; return true; });
            Assert.IsTrue(bike.Engine.ClutchLocked);
            float ratio = bike.Spec.OverallRatio(bike.Telemetry.Gear);
            float reflected = bike.Spec.engineInertia * ratio * ratio;
            Assert.AreEqual(reflected, bike.ReflectedEngineInertia, 0.02f * reflected, "engine inertia x ratio² in gear " + bike.Telemetry.Gear);
            float r = bike.RearWheel.radius;
            Assert.AreEqual(bareMass + 2f * reflected / (r * r), bike.RearWheel.mass, 0.05f, "carried as wheel mass (I = ½·m·r²)");
            float speedBefore = bike.Telemetry.SpeedMs;
            Assert.Greater(bike.RearWheel.rpm, 0.9f * speedBefore / r / Units.RpmToRadS, "changing the wheel's mass did not stop it; rpm " + bike.RearWheel.rpm);
            yield return BikeTestRig.SimulateSeconds(0.3f, t => { input.Next = new RiderInput { Clutch = 1f }; return true; });
            Assert.AreEqual(0f, bike.ReflectedEngineInertia, 1e-6f, "clutch pulled: the engine is disconnected");
            Assert.AreEqual(bareMass, bike.RearWheel.mass, 1e-3f);
            bike.reflectEngineInertia = false;
            yield return BikeTestRig.SimulateSeconds(0.5f, t => { input.Next = new RiderInput { Throttle = 0.3f }; return true; });
            Assert.AreEqual(bareMass, bike.RearWheel.mass, 1e-3f, "the Inspector toggle leaves the wheel alone");
        }

        [UnityTest]
        public IEnumerator TractionControl_WorksOnABareBike_WithNoSaveSystemBesideIt()
        {
            // ECU tier 3 fits traction control; the controller itself feeds the rear slip to its engine model.
            var spec = UpgradeCatalog.ApplyOne(BikeCatalog.Get(BikeCatalog.Raiton1000R), UpgradeCategory.Ecu, 3);
            Assert.Greater(spec.tractionControlSlip, 0f);
            weather = BikeTestRig.TestWeather.Slick(0.4f);
            GameServices.Register<IWeatherState>(weather);
            Spawn(10f, 0f, spec);
            float maxCut = 0f;
            yield return BikeTestRig.SimulateSeconds(1.5f, t =>
            {
                input.Next = new RiderInput { Throttle = 1f };
                maxCut = Mathf.Max(maxCut, bike.Engine.TractionControlCut);
                return true;
            });
            Assert.Greater(maxCut, 0.1f, "full throttle on a slippery road: the traction control cuts in; max cut " + maxCut);
            bike.tractionControl = false;
            yield return BikeTestRig.SimulateSeconds(0.6f, t => { input.Next = new RiderInput { Throttle = 1f }; return true; });
            Assert.AreEqual(0f, bike.Engine.TractionControlCut, 1e-4f, "the switch turns it off");
            Assert.IsFalse(bike.Engine.TractionControlEnabled);
            bike.SetSpec(spec.Clone());
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(bike.Engine.TractionControlEnabled, "and a re-spec keeps the switch where the rider put it");
        }

        [UnityTest]
        public IEnumerator Surface_ASheleteredDeckIsDrierThanTheWeather_AndTheTyreKnows()
        {
            // Rain (weather grip 0.62, wetness 1) and a tunnel deck at 35 % of that wetness: the sample is the local truth.
            weather = BikeTestRig.TestWeather.Wet(0.62f);
            GameServices.Register<IWeatherState>(weather);
            Spawn(20f);
            yield return BikeTestRig.SimulateSeconds(0.3f, t => { input.Next = new RiderInput { Throttle = 0.3f }; return true; });
            float openMu = bike.Telemetry.SurfaceGrip, openLimit = bike.LastLeanOutput.LeanLimitDeg;
            Assert.AreEqual(1f, bike.Telemetry.Wetness, 1e-3f);
            Assert.AreEqual(0.62f, bike.LocalWeatherGripMultiplier, 1e-3f);
            weather.LocalWetnessScale = 0.35f;
            yield return BikeTestRig.SimulateSeconds(1.5f, t => { input.Next = new RiderInput { Throttle = 0.3f }; return true; });
            Assert.AreEqual(0.35f, bike.Telemetry.Wetness, 1e-3f, "local wetness, not max(weather, local)");
            Assert.AreEqual(0.62f, bike.CurrentGripMultiplier, 1e-3f, "the weather's own multiplier is unchanged");
            Assert.AreEqual(Mathf.Lerp(1f, 0.62f, 0.35f), bike.LocalWeatherGripMultiplier, 1e-3f);
            Assert.AreEqual(1f, bike.LastSurfaceTypeGrip, 1e-3f, "asphalt is asphalt: the surface factor is 1, not 1.40");
            Assert.Greater(bike.Telemetry.SurfaceGrip, openMu * 1.15f, "more grip under cover; mu " + bike.Telemetry.SurfaceGrip + " vs " + openMu);
            Assert.Greater(bike.LastLeanOutput.LeanLimitDeg, openLimit + 3f, "and more usable lean; limit " + bike.LastLeanOutput.LeanLimitDeg + " vs " + openLimit);
        }

        [UnityTest]
        public IEnumerator FrameBox_ClearsTheRoadAtTheLeanLimit_OnEveryCatalogBike()
        {
            foreach (var id in BikeCatalog.Ids)
            {
                var spec = BikeCatalog.Get(id);
                bike = BikeTestRig.CreateBike(spec, new Vector3(0f, 0.05f, 0f));
                var box = bike.GetComponent<BoxCollider>();
                float bottom = box.center.y - 0.5f * box.size.y;
                Assert.AreEqual(MotorcycleBuilder.FrameBottomM(spec, bike.BuildSettings), bottom, 1e-4f, id);
                float clearance = ChassisGeometry.FrameEdgeClearanceM(bottom, box.size.x, spec.maxLeanDeg, ChassisGeometry.CorneringCompressionM(spec, spec.maxLeanDeg));
                Assert.Greater(clearance, 0.005f, id + ": the frame box's lower edge is above the road at the spec's maximum lean; clearance " + clearance + " m");
                Assert.GreaterOrEqual(box.size.y, bike.BuildSettings.frameMinHeightM - 1e-4f, id);
                Assert.AreEqual(bike.BuildSettings.frameFriction, box.material.dynamicFriction, 1e-4f, id);
                BikeTestRig.Destroy(bike.gameObject);
                bike = null;
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator Wheels_StayOnTheRoad_AfterAResetAMassChangeAndARiderShift()
        {
            // Unity 6 can drop WheelColliders through the ground after an edit of their Rigidbody.
            Spawn(16.7f);
            Vector3 builtCentre = bike.Body.centerOfMass;
            bike.SetBodyMass(bike.Spec.TotalMassKg);                 // what the crash system does when a run starts
            yield return BikeTestRig.SimulateSeconds(1f, t => { input.Next = new RiderInput { Throttle = 0.15f, RiderWeight = -0.3f }; return true; });
            Assert.IsTrue(bike.Telemetry.FrontGrounded && bike.Telemetry.RearGrounded, "both wheels touch the road");
            Assert.Greater(bike.transform.position.y, -0.1f, "the bike rides on the road, not in it");
            Assert.AreEqual(0, bike.WheelRevivals, "the contact guard was not needed");
            Assert.AreEqual(0f, (bike.Body.centerOfMass - builtCentre).magnitude, 1e-5f, "riding never edits the Rigidbody's centre of mass");
            bike.SetBodyMass(bike.Spec.massKg);
            yield return BikeTestRig.SimulateSeconds(0.5f, t => { input.Next = new RiderInput { Throttle = 0.15f }; return true; });
            Assert.IsTrue(bike.Telemetry.FrontGrounded && bike.Telemetry.RearGrounded, "and still do after a mass change on the move");
        }
    }
}

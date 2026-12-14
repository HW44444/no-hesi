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
            Assert.Less(maxLean, 15f, "the bike should stay upright while accelerating");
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
            float stopTime = -1f;
            yield return BikeTestRig.SimulateSeconds(8f, t =>
            {
                input.Next = new RiderInput { FrontBrake = 1f, RearBrake = 0.5f, Steer = BikeTestRig.BalanceSteer(bike.Telemetry) };
                if (bike.Telemetry.SpeedMs < 1f) { stopTime = t; return false; }
                return true;
            });
            float distance = Vector3.Distance(start, bike.transform.position);
            Assert.Greater(stopTime, 0f, "the bike must come to a stop");
            Assert.Less(distance, 60f, "stopping distance from 30 m/s: " + distance);
            Assert.Greater(distance, 25f, "a plausible stopping distance (not teleporting): " + distance);
            Assert.Less(Mathf.Abs(bike.Telemetry.LeanDeg), 30f, "no fall during braking");
        }

        // 3 ---------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario3a_LowSpeedBalance_SteerFeedbackKeepsItWithin20Degrees()
        {
            Spawn(1.5f, 1f);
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
        public IEnumerator Scenario3b_LowSpeedBalance_NoInputFallsPast45DegreesWithin6Seconds()
        {
            Spawn(1.5f, 2f);
            float timeToFall = -1f;
            yield return BikeTestRig.SimulateSeconds(6f, t =>
            {
                input.Next = RiderInput.None;
                if (Mathf.Abs(bike.Telemetry.LeanDeg) > 45f) { timeToFall = t; return false; }
                return true;
            });
            Assert.Greater(timeToFall, 0f, "an unbalanced bike at walking pace must fall over within 6 s; lean was " + bike.Telemetry.LeanDeg);
            Assert.Greater(timeToFall, 0.5f, "...but not instantly");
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
                input.Next = new RiderInput { Steer = 0.6f, Throttle = BikeTestRig.HoldSpeedThrottle(30f, bike.Telemetry.SpeedMs) };
                return true;
            });
            float minLean = float.MaxValue, maxLean = float.MinValue, minYaw = float.MaxValue;
            int steps = 0;
            yield return BikeTestRig.SimulateSeconds(3f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { Steer = 0.6f, Throttle = BikeTestRig.HoldSpeedThrottle(30f, tm.SpeedMs) };
                minLean = Mathf.Min(minLean, tm.LeanDeg);
                maxLean = Mathf.Max(maxLean, tm.LeanDeg);
                minYaw = Mathf.Min(minYaw, tm.YawRateDegS);
                steps++;
                return true;
            });
            Assert.Greater(steps, 250);
            Assert.GreaterOrEqual(minLean, 25f, "sustained right lean should stay above 25 degrees; min " + minLean);
            Assert.LessOrEqual(maxLean, 55f, "sustained lean should stay below 55 degrees; max " + maxLean);
            Assert.Greater(minYaw, 0f, "turning right = positive yaw rate throughout; min " + minYaw);
            Assert.Greater(bike.Telemetry.SpeedMs, 20f, "speed should be held through the corner");
        }

        // 5 ---------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario5_Countersteering_InitialLeanRateOpposesSteer()
        {
            Spawn(30f);
            input.Next = new RiderInput { Throttle = 0.3f };
            yield return BikeTestRig.SimulateSeconds(0.5f);
            float minRate = float.MaxValue, maxRateLater = float.MinValue;
            yield return BikeTestRig.SimulateSeconds(0.2f, t =>
            {
                input.Next = new RiderInput { Steer = 1f, Throttle = 0.3f };
                minRate = Mathf.Min(minRate, bike.Telemetry.LeanRateDegS);
                return true;
            });
            yield return BikeTestRig.SimulateSeconds(0.5f, t =>
            {
                input.Next = new RiderInput { Steer = 1f, Throttle = 0.3f };
                maxRateLater = Mathf.Max(maxRateLater, bike.Telemetry.LeanRateDegS);
                return true;
            });
            Assert.Less(minRate, -2f, "within 0.2 s of a right steer step the lean rate should briefly go LEFT; min " + minRate);
            Assert.Greater(maxRateLater, 20f, "then the bike leans right; max rate " + maxRateLater);
            Assert.Greater(bike.Telemetry.LeanDeg, 15f);
        }

        // 6 ---------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario6_MaximumLean_FullSteerAt40MsNeverExceedsSpecPlus3()
        {
            var spec = new BikeSpec();
            Spawn(40f, 0f, spec);
            input.Next = new RiderInput { Throttle = 0.4f };
            yield return BikeTestRig.SimulateSeconds(0.5f);
            float maxLean = 0f, finalLean = 0f;
            yield return BikeTestRig.SimulateSeconds(4f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = new RiderInput { Steer = 1f, Throttle = BikeTestRig.HoldSpeedThrottle(40f, tm.SpeedMs) };
                maxLean = Mathf.Max(maxLean, Mathf.Abs(tm.LeanDeg));
                finalLean = tm.LeanDeg;
                return true;
            });
            Assert.LessOrEqual(maxLean, spec.maxLeanDeg + 3f, "lean must never exceed the spec limit (+3 deg tolerance); max " + maxLean);
            Assert.Greater(finalLean, 25f, "full steer at 40 m/s produces a deep lean; final " + finalLean);
            Assert.IsFalse(bike.IsCrashed);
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
            // The builder sets JointSpring.targetPosition to 1 - sag/travel (manual: 1 = extended). If this reads ~0 or ~1 the
            // target runs the other way in this Unity version: tick MotorcycleBuilder.BuildSettings.targetPositionZeroIsExtended.
            Assert.That(tm.SuspensionFront01, Is.InRange(0.08f, 0.85f), "front rests inside its travel: " + tm.SuspensionFront01);
            Assert.That(tm.SuspensionRear01, Is.InRange(0.08f, 0.85f), "rear rests inside its travel: " + tm.SuspensionRear01);
        }

        [UnityTest]
        public IEnumerator Aerodynamics_WingletsLoadTheFront_AndPositiveLiftUnloadsIt()
        {
            var winglets = new BikeSpec { liftCoefficient = -0.03f };
            Spawn(60f, 0f, winglets);
            yield return BikeTestRig.SimulateSeconds(0.5f, t => { input.Next = new RiderInput { Throttle = BikeTestRig.HoldSpeedThrottle(60f, bike.Telemetry.SpeedMs), Steer = BikeTestRig.BalanceSteer(bike.Telemetry) }; return true; });
            float v = bike.Telemetry.SpeedMs;
            float expected = 0.5f * bike.airDensity * -0.03f * v * v;
            Assert.AreEqual(expected, bike.LastLiftForceN, 0.15f * Mathf.Abs(expected), "downforce 0.5·ρ·C_L·v² at the front: " + bike.LastLiftForceN + " N at " + v + " m/s");
            Assert.Less(bike.LastLiftForceN, -30f);
            float frontLoadWinglets = bike.Telemetry.FrontLoadN;
            BikeTestRig.Destroy(bike.gameObject);
            yield return null;

            Spawn(60f, 0f, new BikeSpec { liftCoefficient = 0.02f });
            yield return BikeTestRig.SimulateSeconds(0.5f, t => { input.Next = new RiderInput { Throttle = BikeTestRig.HoldSpeedThrottle(60f, bike.Telemetry.SpeedMs), Steer = BikeTestRig.BalanceSteer(bike.Telemetry) }; return true; });
            Assert.Greater(bike.LastLiftForceN, 20f, "a positive coefficient lifts");
            bike.aerodynamicLift = false;
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(0f, bike.LastLiftForceN, 1e-4f, "the Inspector toggle removes the term");
            Assert.Greater(frontLoadWinglets, 0f);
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
            float neutralZ = bike.Body.centerOfMass.z;
            bike.ApplyRiderOffset(new Vector3(0f, -0.05f, -0.2f));
            yield return BikeTestRig.SimulateSeconds(0.05f);
            Assert.AreEqual(neutralZ - 0.2f, bike.Body.centerOfMass.z, 1e-3f, "ApplyRiderOffset moves the centre of mass 1:1");
            bike.AddPitchTorque(500f);
            yield return BikeTestRig.SimulateSeconds(0.02f);
            Assert.IsNotNull(bike.RiderAnchor);
            Assert.IsNotNull(bike.FrontWheel);
            Assert.IsNotNull(bike.RearWheel);
            Assert.AreEqual(Layers.Bike, bike.gameObject.layer);
            Assert.AreSame(bike, GameServices.Player);
        }
    }
}

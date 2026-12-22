using System.Collections;
using System.Collections.Generic;
using NoHesi.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode
{
    /// <summary>
    /// Crash scenarios 12 and 13 (crash brief) on the real Rigidbody + WheelCollider bike with the CrashSystem and a
    /// procedurally built RiderRagdoll, plus the low-speed fall and the ragdoll's own wiring. Everything is built in
    /// code and destroyed after. Runs inside Unity's PlayMode test runner; compile-checked only outside it.
    /// </summary>
    public class CrashScenarioTests
    {
        GameObject ground;
        GameObject wall;
        MotorcycleController bike;
        CrashSystem crash;
        ScriptedInputSource input;
        readonly List<CrashInfo> crashes = new List<CrashInfo>();
        readonly List<string> notifications = new List<string>();

        [SetUp]
        public void SetUp()
        {
            ground = BikeTestRig.CreateFlatGround(2000f);
            Physics.gravity = new Vector3(0f, -9.81f, 0f);
            crashes.Clear();
            notifications.Clear();
            RunEvents.Crashed += OnCrashed;
            RunEvents.Notification += OnNotification;
        }

        [TearDown]
        public void TearDown()
        {
            RunEvents.Crashed -= OnCrashed;
            RunEvents.Notification -= OnNotification;
            if (crash != null && crash.Ragdoll != null) BikeTestRig.Destroy(crash.Ragdoll.gameObject);
            if (bike != null) BikeTestRig.Destroy(bike.gameObject);
            BikeTestRig.Destroy(ground, wall);
            bike = null; crash = null; input = null; ground = null; wall = null;
        }

        void OnCrashed(CrashInfo c) => crashes.Add(c);
        void OnNotification(string s) => notifications.Add(s);

        void Spawn(float speedMs, BikeSpec spec = null)
        {
            var pos = new Vector3(0f, 0.05f, 0f);
            bike = BikeTestRig.CreateBike(spec ?? new BikeSpec(), pos);
            input = BikeTestRig.AttachScriptedInput(bike);
            crash = bike.gameObject.AddComponent<CrashSystem>();
            bike.ResetTo(pos, Quaternion.identity, speedMs);
        }

        static RiderInput Cruise(MotorcycleTelemetry t, float targetMs) => new RiderInput
        {
            Throttle = BikeTestRig.HoldSpeedThrottle(targetMs, t.SpeedMs),
            Steer = BikeTestRig.BalanceSteer(t),
        };

        static float PitchRateDegS(Rigidbody body) => -Vector3.Dot(body.angularVelocity, body.transform.right) * Mathf.Rad2Deg;

        /// <summary>The bike with a real WheelieSystem and a real CrashSystem on it, added in the bootstrap's order.</summary>
        WheelieSystem SpawnWithWheelie(float speedMs)
        {
            var pos = new Vector3(0f, 0.05f, 0f);
            bike = BikeTestRig.CreateBike(new BikeSpec(), pos);
            input = BikeTestRig.AttachScriptedInput(bike);
            var wheelie = bike.gameObject.AddComponent<WheelieSystem>();
            wheelie.syncAssistWithSettings = false;
            crash = bike.gameObject.AddComponent<CrashSystem>();
            bike.ResetTo(pos, Quaternion.identity, speedMs);
            return wheelie;
        }

        static RiderInput LiftInput(MotorcycleTelemetry t) => new RiderInput { Throttle = 1f, RiderWeight = -1f, Steer = BikeTestRig.BalanceSteer(t) };

        static Vector3 VelocityOf(Rigidbody body) => body.GetPointVelocity(body.worldCenterOfMass);

        /// <summary>World height of the lowest point of a body part's collider, from its shape (a disabled collider has no bounds).</summary>
        static float LowestPointY(RiderRagdoll ragdoll, RiderRagdoll.Part part)
        {
            var col = ragdoll.GetCollider(part);
            Transform bone = ragdoll.GetBone(part);
            if (col is SphereCollider sphere) return bone.TransformPoint(sphere.center).y - sphere.radius;
            var capsule = (CapsuleCollider)col;
            Vector3 axis = capsule.direction == 0 ? bone.right : capsule.direction == 1 ? bone.up : bone.forward;
            float half = Mathf.Max(0f, capsule.height * 0.5f - capsule.radius);
            Vector3 centre = bone.TransformPoint(capsule.center);
            return Mathf.Min((centre + axis * half).y, (centre - axis * half).y) - capsule.radius;
        }

        static float LowestPointY(RiderRagdoll ragdoll, out RiderRagdoll.Part lowest)
        {
            float min = float.MaxValue;
            lowest = RiderRagdoll.Part.Pelvis;
            for (int i = 0; i < RiderRagdoll.PartCount; i++)
            {
                float y = LowestPointY(ragdoll, (RiderRagdoll.Part)i);
                if (y < min) { min = y; lowest = (RiderRagdoll.Part)i; }
            }
            return min;
        }

        /// <summary>Stands the bike still, leaned over, with its tyres on the road: the rigidbody stays dynamic (the
        /// WheelColliders keep reporting their ground contact) but cannot move.</summary>
        void HoldLeaned(float leanRightDeg)
        {
            bike.ResetTo(Vector3.zero, Quaternion.Euler(0f, 0f, -leanRightDeg), 0f);
            bike.Body.constraints = RigidbodyConstraints.FreezeAll;
            input.Next = new RiderInput();
        }

        // 12 --------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario12_HighSpeedCollision_ReleasesRiderAndStopsTheBike()
        {
            Spawn(35f);
            // A 1 m tall, 6 m wide static block on the Environment layer 25 m ahead: the frame box (0.33–0.88 m) hits it.
            wall = PrimitiveFactory.Box("Wall", null, new Vector3(0f, 0.5f, 25f), new Vector3(6f, 1f, 1f), PrimitiveFactory.Lit(Color.grey), true, Layers.Environment);
            yield return new WaitForFixedUpdate();
            Assert.IsNotNull(crash.Ragdoll, "the crash system builds a ragdoll when none is bound");
            Assert.IsTrue(crash.Ragdoll.IsMounted);
            Assert.IsFalse(crash.Ragdoll.IsReleased);

            float crashTime = -1f;
            yield return BikeTestRig.SimulateSeconds(3f, t =>
            {
                input.Next = Cruise(bike.Telemetry, 35f);
                if (crashes.Count > 0) { crashTime = t; return false; }
                return true;
            });
            Assert.Greater(crashTime, 0f, "the bike must crash into the wall");
            Assert.AreEqual(1, crashes.Count, "Crashed raised exactly once");
            var info = crashes[0];
            Assert.AreEqual(CrashCause.Collision, info.Cause);
            Assert.Greater(info.Severity, 0.6f, "severity " + info.Severity);
            Assert.Greater(info.SpeedMs, 25f, "the pre-impact speed is reported; got " + info.SpeedMs);
            Assert.AreEqual("Environment", info.ObjectTag);
            Assert.IsTrue(crash.HasCrashed);
            Assert.AreEqual(info.Cause, crash.LastCrash.Cause);
            Assert.AreEqual(info.Severity, crash.LastCrash.Severity, 1e-6f);
            Assert.IsTrue(bike.IsCrashed, "the controller was told");
            Assert.IsTrue(crash.Ragdoll.IsReleased, "the rider is released");
            Assert.AreEqual(1, notifications.Count, "one cause toast");

            yield return BikeTestRig.SimulateSeconds(2f);
            Assert.Less(bike.Velocity.magnitude, 10f, "bike speed 2 s after the crash: " + bike.Velocity.magnitude);
            Assert.IsTrue(crash.BrakesLocked, "brakes lock after the delay");
            float separation = Vector3.Distance(crash.Ragdoll.Pelvis.worldCenterOfMass, bike.Body.worldCenterOfMass);
            Assert.Greater(separation, 2f, "pelvis distance from the bike: " + separation);
            Assert.AreEqual(1, crashes.Count, "still exactly one Crashed event");
            Assert.Greater(crash.Ragdoll.ImpactCount, 0, "body parts reported impacts for the audio");
            for (int i = 0; i < RiderRagdoll.PartCount; i++)
                Assert.IsFalse(crash.Ragdoll.IgnoresBike((RiderRagdoll.Part)i), (RiderRagdoll.Part)i + " is clear of the bike and collides with it again");
        }

        // 13 --------------------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Scenario13_ScriptedLoopOut_SeparatesRider_BikeKeepsRotatingBackwards_EndsOnItsSide()
        {
            var spec = new BikeSpec();
            Spawn(0f, spec);
            const float pitch0 = 70f;
            // Unity: a positive rotation about X pitches the nose DOWN, so nose-up is Euler(-pitch). The root origin
            // sits on the ground at mid-wheelbase; raising it by wb/2·sin(pitch) keeps the rear wheel at its static sag.
            var rot = Quaternion.Euler(-pitch0, 0f, 0f);
            var pos = new Vector3(0f, 0.05f + 0.5f * spec.wheelbaseM * Mathf.Sin(pitch0 * Mathf.Deg2Rad), 0f);
            bike.ResetTo(pos, rot, 0f);
            bike.Body.AddForce(Vector3.forward * 8f, ForceMode.VelocityChange);
            input.Next = new RiderInput { Throttle = 0f };
            yield return new WaitForFixedUpdate();
            Assert.Greater(bike.Telemetry.PitchDeg, 60f, "starts pitched up; pitch " + bike.Telemetry.PitchDeg);
            var ragdoll = crash.Ragdoll;
            Assert.IsNotNull(ragdoll);
            Assert.IsTrue(ragdoll.IsMounted);
            float separation0 = Vector3.Distance(ragdoll.Pelvis.worldCenterOfMass, bike.Body.worldCenterOfMass);
            float comHeight0 = bike.Body.worldCenterOfMass.y;

            // The Wheelie area calls the loop-out; the crash system must process it without raising it again.
            var t0 = bike.Telemetry;
            RunEvents.RaiseCrashed(new CrashInfo
            {
                Cause = CrashCause.LoopOut, SpeedMs = t0.SpeedMs, PitchDeg = t0.PitchDeg, LeanDeg = t0.LeanDeg,
                WasWheelie = true, Severity = 0.7f, ObjectTag = "LoopOut",
            });
            Assert.AreEqual(1, crashes.Count, "the external event is not re-raised");
            Assert.IsTrue(crash.HasCrashed);
            Assert.AreEqual(CrashCause.LoopOut, crash.LastCrash.Cause);
            Assert.IsTrue(crash.LastCrash.WasWheelie);
            Assert.AreEqual(0.7f, crash.LastCrash.Severity, 1e-6f, "the severity the event announced is kept, not recomputed");
            Assert.IsTrue(ragdoll.IsReleased, "the ragdoll is released at once");
            Assert.IsTrue(bike.IsCrashed);
            Assert.IsNull(ragdoll.transform.parent, "the ragdoll has left the bike hierarchy");
            Assert.IsTrue(ragdoll.IgnoresBike(RiderRagdoll.Part.Pelvis), "still sitting in the bike's volume: no collision with it yet");

            float rotated = 0f, minRate = float.MaxValue;
            yield return BikeTestRig.SimulateSeconds(0.3f, t =>
            {
                float rate = PitchRateDegS(bike.Body);
                rotated += rate * Time.fixedDeltaTime;
                minRate = Mathf.Min(minRate, rate);
                return true;
            });
            Assert.Greater(rotated, 15f, "the bike keeps rotating backwards over 0.3 s; integrated " + rotated + " deg");
            Assert.Greater(minRate, -30f, "the nose-up rate never reverses beyond contact jitter; min " + minRate);

            yield return BikeTestRig.SimulateSeconds(1.7f);
            float separation2 = Vector3.Distance(ragdoll.Pelvis.worldCenterOfMass, bike.Body.worldCenterOfMass);
            Assert.Greater(separation2, separation0 + 0.5f, "the rider moves away from the bike: " + separation0 + " -> " + separation2);

            yield return BikeTestRig.SimulateSeconds(2f);
            // The start pose (70° nose up, centre of mass about 0.9 m high) already has the bike's up axis well off vertical,
            // so the end state is judged on something only a bike that has gone over satisfies: it lies down.
            float upDot = Vector3.Dot(bike.transform.up, Vector3.up);
            float comHeight = bike.Body.worldCenterOfMass.y;
            Assert.Greater(comHeight0, 0.75f, "the bike started balanced on its tail; centre of mass at " + comHeight0);
            Assert.Less(comHeight, 0.6f, "within 4 s the bike lies on its side or back, not on its tail; centre of mass at " + comHeight);
            Assert.Less(upDot, 0.5f, "and not on its wheels; up·worldUp " + upDot);
            Assert.AreEqual(1, crashes.Count, "still one Crashed event");
        }

        // Leaving the road is announced by the world-bounds rule itself ("OFF THE ROAD"), not as a dropped bike as well ---
        [UnityTest]
        public IEnumerator ACrashOfTheWorldBoundsRule_IsNotAlsoAnnouncedAsADroppedBike()
        {
            Spawn(15f);
            yield return BikeTestRig.SimulateSeconds(0.2f);
            notifications.Clear();
            RunEvents.RaiseCrashed(new CrashInfo { Cause = CrashCause.Fall, SpeedMs = 15f, Severity = 0.6f, ObjectTag = CrashInfo.WorldBoundsTag });
            Assert.IsTrue(crash.HasCrashed);
            Assert.AreEqual(0, notifications.Count);
        }

        // The real hand-over: WheelieSystem (order 50) calls the loop-out, CrashSystem (order 60) processes it ---------
        [UnityTest]
        public IEnumerator LoopOut_CalledByTheRealWheelieSystem_IsRaisedOnce_AndThrowsTheRiderOffTheBack()
        {
            var wheelie = SpawnWithWheelie(8f);
            input.Next = new RiderInput { Throttle = 0.25f };
            yield return BikeTestRig.SimulateSeconds(0.3f);
            Assert.IsTrue(crash.Ragdoll.IsMounted);
            float crashTime = -1f, maxPitch = 0f, seatVerticalSpeed = 0f;
            yield return BikeTestRig.SimulateSeconds(5f, t =>
            {
                var tm = bike.Telemetry;
                input.Next = LiftInput(tm);
                maxPitch = Mathf.Max(maxPitch, tm.PitchDeg);
                if (crashes.Count > 0) { crashTime = t; return false; }
                // What the seat itself is doing (a bike going over backwards takes it down and back): the rider leaves with it.
                seatVerticalSpeed = bike.Body.GetPointVelocity(crash.Ragdoll.Pelvis.transform.position).y;
                return true;
            });
            Assert.Greater(crashTime, 0f, "full throttle with the rider back loops out within 5 s; max pitch " + maxPitch);
            Assert.AreEqual(1, crashes.Count, "one Crashed event: the wheelie system raises it, the crash system does not raise it again");
            Assert.AreEqual(CrashCause.LoopOut, crashes[0].Cause);
            Assert.IsTrue(wheelie.LoopOutRaised);
            Assert.IsTrue(crash.HasCrashed, "the crash system processed the wheelie system's event");
            Assert.AreEqual(CrashCause.LoopOut, crash.LastCrash.Cause);
            Assert.AreEqual(crashes[0].Severity, crash.LastCrash.Severity, 1e-6f, "the ragdoll and the tumble use the severity every listener was told");
            Assert.IsTrue(crash.LastCrash.WasWheelie);
            Assert.IsTrue(crash.Ragdoll.IsReleased, "the rider is released");
            Assert.IsTrue(bike.IsCrashed);
            Assert.AreEqual(1, notifications.FindAll(n => n == "Looped out!").Count, "one cause toast");

            // Released at 60–80° of pitch: the throw must be backwards along the road, not along the bike's own −forward
            // (which points into the asphalt there). One physics step has run since the release.
            Vector3 heading = MotorcycleController.HeadingOf(bike.transform);
            Vector3 pelvisVelocity = VelocityOf(crash.Ragdoll.Pelvis);
            float falling = Vector3.Dot(pelvisVelocity - bike.Velocity, heading);
            Assert.Less(falling, -1f, "the rider drops behind the bike; relative speed along the heading " + falling);
            // The launch adds 0.5 m/s downwards to 0.75 of what the seat was doing. Built from the bike's own axes it would add
            // about 4 m/s straight down.
            Assert.Greater(pelvisVelocity.y, 0.75f * seatVerticalSpeed - 1.5f, "and is not driven into the road; vertical speed " + pelvisVelocity.y + " with the seat at " + seatVerticalSpeed);

            yield return BikeTestRig.SimulateSeconds(1f, t => { input.Next = LiftInput(bike.Telemetry); return true; });
            Assert.AreEqual(1, crashes.Count, "no second Crashed event");
            Assert.Less(Vector3.Dot(crash.Ragdoll.Pelvis.worldCenterOfMass - bike.Body.worldCenterOfMass, heading), -0.5f, "a second later the rider is behind the bike");
        }

        [UnityTest]
        public IEnumerator LoopOut_FlaggedSilentlyByTheWheelieSystem_IsAdoptedAndRaisedOnceAsALoopOut()
        {
            var wheelie = SpawnWithWheelie(8f);
            wheelie.raiseCrashOnLoopOut = false;          // it only calls SetCrashed(true): the crash system must name and raise it
            input.Next = new RiderInput { Throttle = 0.25f };
            yield return BikeTestRig.SimulateSeconds(0.3f);
            float crashTime = -1f;
            yield return BikeTestRig.SimulateSeconds(5f, t =>
            {
                input.Next = LiftInput(bike.Telemetry);
                if (crashes.Count > 0) { crashTime = t; return false; }
                return true;
            });
            Assert.Greater(crashTime, 0f, "the silent loop-out is adopted");
            Assert.IsTrue(wheelie.LoopOutRaised);
            Assert.AreEqual(1, crashes.Count, "exactly one Crashed event, raised by the crash system");
            Assert.AreEqual(CrashCause.LoopOut, crashes[0].Cause, "named from the wheelie system's own state, not guessed from the pitch");
            Assert.IsTrue(crashes[0].WasWheelie);
            Assert.Greater(crashes[0].Severity, 0f);
            Assert.AreEqual(crashes[0].Severity, crash.LastCrash.Severity, 1e-6f);
            Assert.IsTrue(crash.Ragdoll.IsReleased);
            yield return BikeTestRig.SimulateSeconds(1f, t => { input.Next = LiftInput(bike.Telemetry); return true; });
            Assert.AreEqual(1, crashes.Count, "and never a second one");
        }

        // Low-speed fall ---------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator LowSpeedFall_LeanSeventyFive_IsAMinorCrash()
        {
            Spawn(0f);
            var pos = new Vector3(0f, 0.3f, 0f);
            bike.ResetTo(pos, Quaternion.Euler(0f, 0f, -75f), 3f);   // 75° to the right (telemetry +)
            input.Next = new RiderInput();
            float crashTime = -1f;
            yield return BikeTestRig.SimulateSeconds(1f, t =>
            {
                if (crashes.Count > 0) { crashTime = t; return false; }
                return true;
            });
            Assert.Greater(crashTime, 0f, "a 75° lean is a fall");
            Assert.LessOrEqual(crashTime, 0.1f, "detected at once");
            Assert.AreEqual(CrashCause.Fall, crashes[0].Cause);
            Assert.Less(crashes[0].Severity, 0.35f, "severity " + crashes[0].Severity);
            Assert.Greater(crashes[0].Severity, 0f);
            Assert.Greater(crashes[0].LeanDeg, 60f);
            Assert.IsTrue(crash.Ragdoll.IsReleased);
            yield return BikeTestRig.SimulateSeconds(1f);
            Assert.AreEqual(1, crashes.Count);
        }

        // Loss of grip ends in a fall, not a held drift ----------------------------------------------
        [UnityTest]
        public IEnumerator SlickSurface_FullSteerAtSpeed_LowSidesInsteadOfDriftingAtTheLeanLimit()
        {
            // A quarter of the dry grip under the tyres (a wet steel plate) with nothing telling the lean model about it:
            // full steer at 35 m/s asks for about 1.2 g of cornering from tyres that have 0.3. They slide, the roll
            // controller loses its authority with them (LeanModel.GripAuthority) and gravity takes the bike down.
            var slick = BikeTestRig.TestWeather.Slick(0.25f);
            GameServices.Register<IWeatherState>(slick);
            try
            {
                Spawn(35f);
                bike.lean.limitLeanToGrip = false;       // the rider ignores the grip: by default the lean target is clamped to what the tyres hold
                float crashTime = -1f, minAuthority = 1f;
                yield return BikeTestRig.SimulateSeconds(6f, t =>
                {
                    input.Next = new RiderInput { Steer = 1f, Throttle = 0.2f };
                    minAuthority = Mathf.Min(minAuthority, bike.LastLeanOutput.GripAuthority);
                    if (crashes.Count > 0) { crashTime = t; return false; }
                    return true;
                });
                Assert.Less(minAuthority, 0.5f, "the sliding tyres took the roll controller's authority away; min " + minAuthority);
                Assert.Greater(crashTime, 0f, "without grip the bike falls; it must not be held at the lean limit by the roll torque");
                var cause = crashes[0].Cause;
                Assert.IsTrue(cause == CrashCause.LowSide || cause == CrashCause.ExtremeLean || cause == CrashCause.Fall, "a loss-of-grip crash, got " + cause);
                Assert.IsTrue(crash.Ragdoll.IsReleased);
            }
            finally
            {
                if (ReferenceEquals(GameServices.Get<IWeatherState>(), slick)) GameServices.Unregister<IWeatherState>();
            }
        }

        // Rider body contact (design §8.2) ---------------------------------------------------------
        [UnityTest]
        public IEnumerator RiderHeadClipsAnObject_WhileTheBikeMisses_IsACollisionCrash()
        {
            Spawn(20f);
            yield return new WaitForFixedUpdate();
            var ragdoll = crash.Ragdoll;
            Assert.IsNotNull(ragdoll);
            Assert.IsFalse(ragdoll.GetCollider(RiderRagdoll.Part.Head).enabled, "the mounted body never pushes anything: the head is a swept sensor, not a live collider");
            Assert.IsTrue(ragdoll.mountedContactSensors);
            // A beam across the road at helmet height, 20 m ahead: far above the frame box (top at 0.88 m) and the wheels.
            float headY = ragdoll.Head.position.y;
            Assert.Greater(headY, 1.05f, "the helmet is well above the frame; head at " + headY);
            wall = PrimitiveFactory.Box("Beam", null, new Vector3(0f, headY + 0.1f, 20f), new Vector3(6f, 0.2f, 0.2f), PrimitiveFactory.Lit(Color.grey), true, Layers.Environment);

            float crashTime = -1f;
            yield return BikeTestRig.SimulateSeconds(3f, t =>
            {
                input.Next = Cruise(bike.Telemetry, 20f);
                if (crashes.Count > 0) { crashTime = t; return false; }
                return true;
            });
            Assert.Greater(crashTime, 0f, "clipping the beam with the helmet ends the run");
            Assert.AreEqual(CrashCause.Collision, crashes[0].Cause);
            Assert.AreEqual("Environment", crashes[0].ObjectTag);
            Assert.Greater(crashes[0].Severity, 0.2f, "severity from the speed: " + crashes[0].Severity);
            Assert.AreEqual(0f, crashes[0].ImpulseNs, 1e-3f, "the frame itself was never hit");
            Assert.Less(crashes[0].ImpactAngleDeg, 30f, "straight into the face of the beam: head-on; angle " + crashes[0].ImpactAngleDeg);
            Assert.Greater(ragdoll.MountedContactCount, 0);
            Assert.IsTrue(ragdoll.IsReleased);
            Assert.IsTrue(ragdoll.GetCollider(RiderRagdoll.Part.Head).enabled, "solid once released");
            // The bike was not touched, so it gets no collision kick: it carries on upright and falls over by itself.
            // (A head-on kick would be at least 1.5 rad/s nose-down plus a roll.)
            Assert.Less(bike.Body.angularVelocity.magnitude, 0.75f, "the riderless bike is not flipped; angular velocity " + bike.Body.angularVelocity);
            Assert.Greater(Vector3.Dot(bike.Velocity, Vector3.forward), 15f, "and keeps going");
            yield return BikeTestRig.SimulateSeconds(0.5f);
            Assert.AreEqual(1, crashes.Count, "exactly one Crashed event");
        }

        [UnityTest]
        public IEnumerator RiderBrushesAWallAtAShallowAngle_IsScoredAsGlancing_NotHeadOn()
        {
            Spawn(20f);
            yield return new WaitForFixedUpdate();
            // A wall above the frame (bottom edge at 1.0 m; the frame box tops out at 0.88 m), closing on the bike's line at
            // 5°: its inner face reaches the torso (radius 0.15 m) about 20 m down the road.
            const float closingDeg = 5f;
            var rot = Quaternion.Euler(0f, -closingDeg, 0f);
            Vector3 onInnerFace = new Vector3(0.15f, 1.3f, 20f);
            wall = PrimitiveFactory.Box("SlantedWall", null, onInnerFace + rot * new Vector3(0.25f, 0f, 0f), new Vector3(0.5f, 0.6f, 60f), PrimitiveFactory.Lit(Color.grey), true, Layers.Environment);
            wall.transform.rotation = rot;

            float crashTime = -1f;
            yield return BikeTestRig.SimulateSeconds(3f, t =>
            {
                input.Next = Cruise(bike.Telemetry, 20f);
                if (crashes.Count > 0) { crashTime = t; return false; }
                return true;
            });
            Assert.Greater(crashTime, 0f, "the rider's body touches the wall");
            Assert.AreEqual(CrashCause.Collision, crashes[0].Cause);
            Assert.AreEqual(0f, crashes[0].ImpulseNs, 1e-3f, "the frame passes underneath");
            Assert.Greater(crashes[0].ImpactAngleDeg, 60f, "brushing along a wall is a glancing impact (the angle comes from the surface that was touched, not from the collider's bounding box); angle " + crashes[0].ImpactAngleDeg);
            float headOn = CrashSeverity.Severity01(CrashCause.Collision, crashes[0].SpeedMs, 0f, 0f, crashes[0].LeanDeg, false, crash.Protection01);
            Assert.Less(crashes[0].Severity, headOn * 0.75f, "and is scored well below the same speed head-on: " + crashes[0].Severity + " vs " + headOn);
        }

        // Wheelie landings (design §7.6) ------------------------------------------------------------
        /// <summary>Puts the bike on its rear wheel, nose up, moving horizontally at 'speedMs' with the throttle shut: the
        /// front falls and lands about half a second later at well over 60°/s.</summary>
        void SpawnNoseUp(float speedMs, float pitchDeg, float leanRightDeg)
        {
            Spawn(0f);
            var rot = Quaternion.Euler(-pitchDeg, 0f, -leanRightDeg);
            var pos = new Vector3(0f, 0.05f + 0.5f * bike.Spec.wheelbaseM * Mathf.Sin(pitchDeg * Mathf.Deg2Rad), 0f);
            bike.ResetTo(pos, rot, speedMs);
            // ResetTo sets the velocity along the bike's (pitched) forward axis; make it horizontal again.
            bike.Body.AddForce(Vector3.forward * speedMs - rot * Vector3.forward * speedMs, ForceMode.VelocityChange);
        }

        [UnityTest]
        public IEnumerator DroppedWheelie_Upright_IsAHardLanding_ShakesTheBars_AndIsNotACrash()
        {
            SpawnNoseUp(20f, 30f, 0f);
            input.Next = new RiderInput();
            var judged = new List<LandingQuality>();
            crash.LandingJudged += judged.Add;
            float jitterSeen = 0f;
            yield return BikeTestRig.SimulateSeconds(2f, t =>
            {
                input.Next = new RiderInput { Steer = BikeTestRig.BalanceSteer(bike.Telemetry) };
                jitterSeen = Mathf.Max(jitterSeen, bike.LandingJitterLeftS);
                return true;
            });
            Assert.AreEqual(0, crashes.Count, "landing upright and straight is survivable");
            Assert.Greater(judged.Count, 0, "the landing was judged");
            Assert.GreaterOrEqual((int)crash.LastLandingQuality, (int)LandingQuality.Hard, "a dropped 30° wheelie lands at over 60°/s; rate " + crash.Detector.Landing.LastTouchdownRateDegS);
            Assert.Greater(crash.Detector.Landing.LastTouchdownRateDegS, 60f);
            Assert.Greater(jitterSeen, 0.05f, "the bars shook");
            Assert.IsTrue(bike.Telemetry.FrontGrounded);
        }

        [UnityTest]
        public IEnumerator DroppedWheelie_LeanedTwentyFiveDegrees_WashesTheFrontOut()
        {
            // 25° is past the landing rule's 20° but short of the leans the slip-based rules need (30° / 35° / 50°), so the
            // landing is the only thing that can end this run.
            SpawnNoseUp(20f, 30f, 25f);
            float crashTime = -1f;
            yield return BikeTestRig.SimulateSeconds(2f, t =>
            {
                input.Next = new RiderInput { Steer = 0.42f };      // a lean target of about 26° at 20 m/s: hold the lean on the way down
                if (crashes.Count > 0) { crashTime = t; return false; }
                return true;
            });
            Assert.Greater(crashTime, 0f, "landing leaned past 20° at over 60°/s is a crash");
            Assert.AreEqual(CrashCause.LowSide, crashes[0].Cause, "the front washes out");
            Assert.IsTrue(crashes[0].WasWheelie);
            Assert.Greater(Mathf.Abs(crashes[0].LeanDeg), 20f);
            Assert.IsTrue(crash.Ragdoll.IsReleased);
        }

        // Release pose vs joint limits ---------------------------------------------------------------
        [UnityTest]
        public IEnumerator Release_FromTheTuck_StartsInsideWidenedTwistLimits_ThatCloseToTheAnatomicalOnes()
        {
            Spawn(60f);                                             // above the auto-tuck speed: torso pitched far forward
            yield return BikeTestRig.SimulateSeconds(0.3f, t => { input.Next = new RiderInput { Throttle = 0.5f, RiderWeight = 1f, Steer = BikeTestRig.BalanceSteer(bike.Telemetry) }; return true; });
            yield return null;
            var ragdoll = crash.Ragdoll;
            float spineTwist = ragdoll.JointTwistDeg(RiderRagdoll.Part.Torso);
            Assert.Greater(spineTwist, ragdoll.spineTwistHighDeg, "the tucked spine is bent forward past its anatomical limit: " + spineTwist);
            Assert.AreEqual(ragdoll.spineTwistHighDeg, ragdoll.CurrentTwistHighDeg(RiderRagdoll.Part.Torso), 1e-3f, "anatomical limits while mounted");

            RunEvents.RaiseCrashed(new CrashInfo { Cause = CrashCause.LowSide, SpeedMs = bike.Telemetry.SpeedMs, Severity = 0.8f, ObjectTag = "Test" });
            Assert.IsTrue(ragdoll.IsReleased);
            Assert.IsTrue(ragdoll.LimitsSettling, "the limits start widened");
            Assert.GreaterOrEqual(ragdoll.CurrentTwistHighDeg(RiderRagdoll.Part.Torso), spineTwist, "the spine limit contains the released pose");
            Assert.AreEqual(ragdoll.spineTwistLowDeg, ragdoll.CurrentTwistLowDeg(RiderRagdoll.Part.Torso), 1e-3f, "only the side the pose is past is opened");
            var spine = ragdoll.GetBone(RiderRagdoll.Part.Torso).GetComponent<CharacterJoint>();
            Assert.AreEqual(-ragdoll.CurrentTwistHighDeg(RiderRagdoll.Part.Torso), spine.lowTwistLimit.limit, 1e-3f, "the joint gets the limits in the engine's (parent-relative, opposite) sign");
            Assert.AreEqual(-ragdoll.spineTwistLowDeg, spine.highTwistLimit.limit, 1e-3f);
            float neckTwist = ragdoll.JointTwistDeg(RiderRagdoll.Part.Head);
            Assert.Less(neckTwist, 0f, "the head is tipped back to look up the road: " + neckTwist);
            Assert.LessOrEqual(ragdoll.CurrentTwistLowDeg(RiderRagdoll.Part.Head), neckTwist, "and its limit contains that too");
            float wide = ragdoll.CurrentTwistHighDeg(RiderRagdoll.Part.Torso);
            // Severity 0.8 → looseness between the crash system's two ends → angular damping between stiff and limp.
            float looseness = Mathf.Lerp(crash.loosenessAtMinSeverity, crash.loosenessAtMaxSeverity, 0.8f);
            Assert.AreEqual(looseness, ragdoll.jointLooseness, 1e-4f);
            Assert.AreEqual(Mathf.Lerp(ragdoll.stiffAngularDrag, ragdoll.limpAngularDrag, looseness), ragdoll.CurrentAngularDamping, 1e-4f, "the severity reaches the body: this is what makes it stiff or limp");
            Assert.Greater(ragdoll.CurrentAngularDamping, ragdoll.limpAngularDrag);

            yield return BikeTestRig.SimulateSeconds(0.1f);
            Assert.Less(ragdoll.CurrentTwistHighDeg(RiderRagdoll.Part.Torso), wide, "closing");
            Assert.Greater(ragdoll.CurrentTwistHighDeg(RiderRagdoll.Part.Torso), ragdoll.spineTwistHighDeg, "at a bounded rate, not in one frame");
            yield return BikeTestRig.SimulateSeconds(2f);
            Assert.IsFalse(ragdoll.LimitsSettling);
            Assert.AreEqual(ragdoll.spineTwistHighDeg, ragdoll.CurrentTwistHighDeg(RiderRagdoll.Part.Torso), 1e-3f, "back at the anatomical limit");
            Assert.AreEqual(ragdoll.spineTwistLowDeg, ragdoll.CurrentTwistLowDeg(RiderRagdoll.Part.Torso), 1e-3f);
        }

        // Ragdoll wiring ---------------------------------------------------------------------------
        [UnityTest]
        public IEnumerator Ragdoll_IsBuiltOnTheRiderLayer_MassMatchesTheSpec_AndSitsOnTheBike()
        {
            var spec = new BikeSpec { riderMassKg = 80f };
            Spawn(10f, spec);
            yield return new WaitForFixedUpdate();
            var ragdoll = crash.Ragdoll;
            Assert.IsNotNull(ragdoll);
            var bodies = ragdoll.GetComponentsInChildren<Rigidbody>();
            Assert.AreEqual(RiderRagdoll.PartCount, bodies.Length, "11 body parts");
            float mass = 0f;
            bool headFound = false;
            foreach (var b in bodies)
            {
                mass += b.mass;
                Assert.AreEqual(Layers.Rider, b.gameObject.layer, b.name + " must be on the Rider layer");
                Assert.IsTrue(b.isKinematic, b.name + " is kinematic while mounted");
                if (b.name.Contains("Head")) headFound = true;
            }
            Assert.IsTrue(headFound, "a body named Head exists for the camera/audio");
            Assert.AreEqual(80f, mass, 0.05f, "masses sum to spec.riderMassKg");
            Assert.AreEqual(80f, ragdoll.TotalMassKg, 1e-3f);
            Assert.IsNotNull(ragdoll.Head);
            Assert.AreSame(ragdoll.Head, ragdoll.GetBone(RiderRagdoll.Part.Head));
            Assert.IsNotNull(ragdoll.Pelvis);
            Assert.AreEqual(RiderRagdoll.PartCount - 1, ragdoll.GetComponentsInChildren<CharacterJoint>().Length, "10 joints");
            // Nothing on the mounted rider is a live collider: not the body parts, and not the visual primitives' own
            // colliders, which only disappear at the end of the frame they were made in and would otherwise sit, kinematic,
            // inside the bike's frame box for the first physics step.
            foreach (var c in ragdoll.GetComponentsInChildren<Collider>(true))
                Assert.IsFalse(c.enabled, c.name + " must not be a live collider while mounted");
            foreach (var r in ragdoll.GetComponentsInChildren<Renderer>(true))
                Assert.AreEqual(Layers.Rider, r.gameObject.layer, r.name + " is drawn on the Rider layer with its bone");
            Assert.AreEqual(0, crashes.Count, "building the rider on the bike is not a collision");
            Assert.Less(Mathf.Abs(bike.Velocity.y), 1.5f, "and does not shove the bike; vertical speed " + bike.Velocity.y);
            Assert.AreEqual(ragdoll.limpAngularDrag, ragdoll.CurrentAngularDamping, 1e-6f);

            // Mounted pose: pelvis on the seat anchor, hands on the bars, feet on the pegs, head above the seat.
            yield return null;
            float pelvisToAnchor = Vector3.Distance(ragdoll.Pelvis.transform.position, bike.RiderAnchor.position);
            Assert.Less(pelvisToAnchor, 0.2f, "pelvis near the seat anchor: " + pelvisToAnchor);
            Vector3 barR = bike.transform.TransformPoint(new Vector3(0.30f, spec.seatHeightM + 0.17f, spec.wheelbaseM * 0.33f));
            var lowerArmR = ragdoll.GetBone(RiderRagdoll.Part.LowerArmR);
            Vector3 handR = lowerArmR.TransformPoint(new Vector3(0f, ragdoll.lowerArmLength * ragdoll.bodyScale, 0f));
            Assert.Less(Vector3.Distance(handR, barR), 0.08f, "right hand on the right bar: " + Vector3.Distance(handR, barR));
            Vector3 pegL = bike.transform.TransformPoint(new Vector3(-0.31f, 0.40f, -0.20f));
            var lowerLegL = ragdoll.GetBone(RiderRagdoll.Part.LowerLegL);
            Vector3 footL = lowerLegL.TransformPoint(new Vector3(0f, ragdoll.lowerLegLength * ragdoll.bodyScale, 0f));
            Assert.Less(Vector3.Distance(footL, pegL), 0.08f, "left foot on the left peg: " + Vector3.Distance(footL, pegL));
            Assert.Greater(ragdoll.Head.position.y, bike.RiderAnchor.position.y + 0.3f, "head above the seat");
            Assert.Less(Vector3.Distance(ragdoll.Head.position, bike.HeadAnchor.position), 0.45f, "head near the bike's head anchor");
        }

        [UnityTest]
        public IEnumerator MountedPose_TorsoFollowsRiderWeight()
        {
            Spawn(15f);
            yield return new WaitForFixedUpdate();
            var ragdoll = crash.Ragdoll;
            input.Next = new RiderInput { Throttle = 0.2f, RiderWeight = 1f };
            yield return BikeTestRig.SimulateSeconds(0.6f, t => { input.Next = new RiderInput { Throttle = 0.2f, RiderWeight = 1f, Steer = BikeTestRig.BalanceSteer(bike.Telemetry) }; return true; });
            yield return null;
            float headForward = bike.transform.InverseTransformPoint(ragdoll.Head.position).z;
            float pelvisForward = bike.transform.InverseTransformPoint(ragdoll.Pelvis.transform.position).z;
            float pelvisHeight = bike.transform.InverseTransformPoint(ragdoll.Pelvis.transform.position).y;

            yield return BikeTestRig.SimulateSeconds(0.6f, t => { input.Next = new RiderInput { Throttle = 0.2f, RiderWeight = -1f, Steer = BikeTestRig.BalanceSteer(bike.Telemetry) }; return true; });
            yield return null;
            float headBack = bike.transform.InverseTransformPoint(ragdoll.Head.position).z;
            float pelvisBack = bike.transform.InverseTransformPoint(ragdoll.Pelvis.transform.position).z;
            float pelvisTucked = bike.transform.InverseTransformPoint(ragdoll.Pelvis.transform.position).y;

            Assert.Greater(headForward, headBack + 0.1f, "head further forward with the weight forward: " + headForward + " vs " + headBack);
            Assert.Greater(pelvisForward, pelvisBack + 0.1f, "pelvis slides forward/back");
            Assert.Less(pelvisTucked, pelvisHeight - 0.03f, "the tuck lowers the pelvis");
            // The wheelie pose: sat right back, the bars must still be in the arms' reach, with the elbows not locked.
            for (int side = 0; side < 2; side++)
            {
                float sx = side == 0 ? -1f : 1f;
                Vector3 bar = bike.transform.TransformPoint(new Vector3(sx * 0.30f, bike.Spec.seatHeightM + 0.17f, bike.Spec.wheelbaseM * 0.33f));
                var lowerArm = ragdoll.GetBone(side == 0 ? RiderRagdoll.Part.LowerArmL : RiderRagdoll.Part.LowerArmR);
                Vector3 hand = lowerArm.TransformPoint(new Vector3(0f, ragdoll.lowerArmLength * ragdoll.bodyScale, 0f));
                Assert.Less(Vector3.Distance(hand, bar), 0.02f, "weight back: hand on the bar, not hanging short of it; off by " + Vector3.Distance(hand, bar));
                float elbow = ragdoll.JointTwistDeg(side == 0 ? RiderRagdoll.Part.LowerArmL : RiderRagdoll.Part.LowerArmR);
                Assert.Greater(elbow, 10f, "and the elbow is still bent (not at its hyperextension limit); flexion " + elbow);
            }
            Assert.IsFalse(ragdoll.IsReleased);
            Assert.AreEqual(0, crashes.Count);
        }

        [UnityTest]
        public IEnumerator ResetTo_AfterACrash_RemountsTheRiderAndRearms()
        {
            Spawn(0f);
            var pos = new Vector3(0f, 0.3f, 0f);
            bike.ResetTo(pos, Quaternion.Euler(0f, 0f, 75f), 3f);
            yield return BikeTestRig.SimulateSeconds(0.5f);
            Assert.AreEqual(1, crashes.Count);
            Assert.IsTrue(crash.Ragdoll.IsReleased);
            Assert.Less(bike.Body.mass, bike.Spec.TotalMassKg - 1f, "the rider's mass left the bike");
            Assert.AreEqual(bike.BuildSettings.pitchInertia * bike.Body.mass / 275f, bike.Body.inertiaTensor.x, 0.05f, "the inertia tensor follows the mass");

            bike.ResetTo(new Vector3(0f, 0.05f, 50f), Quaternion.identity, 10f);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(crash.HasCrashed, "re-armed");
            Assert.IsTrue(crash.Ragdoll.IsMounted, "rider re-mounted");
            Assert.IsFalse(crash.Ragdoll.IsReleased);
            Assert.AreEqual(bike.Spec.TotalMassKg, bike.Body.mass, 0.01f, "mass restored");
            Assert.AreEqual(bike.BuildSettings.pitchInertia * bike.Spec.TotalMassKg / 275f, bike.Body.inertiaTensor.x, 0.05f, "and the inertia with it");
            Assert.Less(Vector3.Distance(crash.Ragdoll.Pelvis.transform.position, bike.RiderAnchor.position), 0.3f);
            Assert.AreEqual(crash.Ragdoll.limpAngularDrag, crash.Ragdoll.CurrentAngularDamping, 1e-6f, "the crash's angular damping is gone again");
            Assert.AreEqual(0, crash.Ragdoll.IgnoredOverlapCount);
            Assert.AreEqual(1f, crash.Ragdoll.CurrentSwingOpenFactor(RiderRagdoll.Part.Head), 1e-6f, "anatomical swing limits while mounted");
            input.Next = new RiderInput { Throttle = 0.3f };
            yield return BikeTestRig.SimulateSeconds(1.5f, t => { input.Next = Cruise(bike.Telemetry, 10f); return true; });
            Assert.AreEqual(1, crashes.Count, "riding on after the reset does not crash");
            Assert.Less(Mathf.Abs(bike.Telemetry.LeanDeg), 10f);
        }

        // A ResetTo while riding (no crash in between) ------------------------------------------------
        [UnityTest]
        public IEnumerator ResetTo_DuringAWheelie_DoesNotJudgeTheOldWheelieAgainstTheNewPose()
        {
            SpawnNoseUp(20f, 30f, 0f);
            input.Next = new RiderInput();
            yield return BikeTestRig.SimulateSeconds(0.25f);
            Assert.IsFalse(bike.Telemetry.FrontGrounded, "still in the air; pitch " + bike.Telemetry.PitchDeg);
            Assert.Greater(bike.Telemetry.DistanceM, 2f);
            Assert.AreEqual(0, crashes.Count);

            // Teleported mid-wheelie onto its wheels, leaned past the landing rule's 20°: the landing judge's airborne time
            // and nose-down rate belong to the old place and must not be turned into a landing (or a washout) here.
            var judged = new List<LandingQuality>();
            crash.LandingJudged += judged.Add;
            bike.ResetTo(new Vector3(0f, 0f, 200f), Quaternion.Euler(0f, 0f, -24f), 20f);
            yield return BikeTestRig.SimulateSeconds(0.6f, t =>
            {
                input.Next = new RiderInput { Steer = 0.42f, Throttle = BikeTestRig.HoldSpeedThrottle(20f, bike.Telemetry.SpeedMs) };
                return true;
            });
            Assert.AreEqual(0, judged.Count, "no landing was judged after the teleport");
            Assert.AreEqual(LandingQuality.None, crash.LastLandingQuality);
            Assert.AreEqual(0, crashes.Count, "and nothing ended the run");
            Assert.IsTrue(crash.Ragdoll.IsMounted);
        }

        // Deep lean: nothing under the road, and the release fits the pose ----------------------------
        [UnityTest]
        public IEnumerator DeepLean_NoBodyPartIsPosedUnderTheRoad_AndTheReleaseStartsInsideItsJointLimits()
        {
            Spawn(0f);
            yield return new WaitForFixedUpdate();
            var ragdoll = crash.Ragdoll;
            ragdoll.poseSmoothing = 1000f;                           // the pose follows the lean at once instead of easing into it
            foreach (float lean in new[] { 60f, -60f, 50f })
            {
                HoldLeaned(lean);
                yield return BikeTestRig.SimulateSeconds(0.1f);
                yield return null;                                   // LateUpdate poses the rider
                yield return null;
                Assert.AreEqual(0, crashes.Count, "standing leaned at " + lean + "° is not a crash");
                Assert.IsTrue(bike.Telemetry.FrontGrounded && bike.Telemetry.RearGrounded, "both tyres on the road at " + lean + "°");
                float low = LowestPointY(ragdoll, out var part);
                Assert.Greater(low, 0.005f, "at " + lean + "° lean the " + part + " would be released under the road surface; lowest point " + low);
            }

            // Leaned 60° to the right: the head is held level (rolled about 54° against the torso), far outside the neck's
            // sideways limit. The release must open the swing cone around the pose, not only the twist.
            HoldLeaned(60f);
            yield return BikeTestRig.SimulateSeconds(0.1f);
            yield return null;
            yield return null;
            ragdoll.JointSwingDeg(RiderRagdoll.Part.Head, out float neckSwing1, out float neckSwing2);
            Assert.Greater(neckSwing1, ragdoll.neckSwing1Deg, "the level head is past the neck's sideways limit: " + neckSwing1);
            Assert.AreEqual(1f, ragdoll.CurrentSwingOpenFactor(RiderRagdoll.Part.Head), 1e-6f, "anatomical cone while mounted");

            RunEvents.RaiseCrashed(new CrashInfo { Cause = CrashCause.LowSide, SpeedMs = 0f, LeanDeg = 60f, Severity = 0.5f, ObjectTag = "Test" });
            Assert.IsTrue(ragdoll.IsReleased);
            Assert.IsTrue(ragdoll.LimitsSettling);
            float open = ragdoll.CurrentSwingOpenFactor(RiderRagdoll.Part.Head);
            Assert.Greater(open, 1f, "the neck's cone starts opened");
            var neck = ragdoll.GetBone(RiderRagdoll.Part.Head).GetComponent<CharacterJoint>();
            Assert.AreEqual(ragdoll.neckSwing1Deg * open, neck.swing1Limit.limit, 1e-3f);
            Assert.AreEqual(ragdoll.neckSwing2Deg * open, neck.swing2Limit.limit, 1e-3f);
            float inside = Mathf.Sqrt(Mathf.Pow(neckSwing1 / neck.swing1Limit.limit, 2f) + Mathf.Pow(neckSwing2 / neck.swing2Limit.limit, 2f));
            Assert.Less(inside, 1f, "and contains the released pose (ellipse measure " + inside + ")");
            for (int i = 1; i < RiderRagdoll.PartCount; i++)
            {
                var p = (RiderRagdoll.Part)i;
                var joint = ragdoll.GetBone(p).GetComponent<CharacterJoint>();
                ragdoll.JointSwingDeg(p, out float s1, out float s2);
                float measure = Mathf.Sqrt(Mathf.Pow(s1 / joint.swing1Limit.limit, 2f) + Mathf.Pow(s2 / joint.swing2Limit.limit, 2f));
                Assert.LessOrEqual(measure, 1f + 1e-3f, p + " is released inside its swing cone; swing " + s1 + " / " + s2 + " in " + joint.swing1Limit.limit + " / " + joint.swing2Limit.limit);
                float twist = ragdoll.JointTwistDeg(p);
                Assert.That(twist, Is.InRange(ragdoll.CurrentTwistLowDeg(p) - 1e-3f, ragdoll.CurrentTwistHighDeg(p) + 1e-3f), p + " is released inside its twist limits");
            }

            // Nothing is fired off by leftover overlap, and nothing ends up under the road.
            float maxSpeed = 0f;
            yield return BikeTestRig.SimulateSeconds(0.3f, t =>
            {
                for (int i = 0; i < RiderRagdoll.PartCount; i++)
                    maxSpeed = Mathf.Max(maxSpeed, VelocityOf(ragdoll.GetBody((RiderRagdoll.Part)i)).magnitude);
                return true;
            });
            Assert.Less(maxSpeed, 9f, "a standing-start low-side: no body part is shot out of an overlap; fastest part " + maxSpeed + " m/s");
            yield return BikeTestRig.SimulateSeconds(2f);
            Assert.IsFalse(ragdoll.LimitsSettling, "the cones and twist limits have closed");
            Assert.AreEqual(1f, ragdoll.CurrentSwingOpenFactor(RiderRagdoll.Part.Head), 1e-6f);
            Assert.AreEqual(ragdoll.neckSwing1Deg, neck.swing1Limit.limit, 1e-3f, "back at the anatomical limit");
            for (int i = 0; i < RiderRagdoll.PartCount; i++)
                Assert.Greater(ragdoll.GetBody((RiderRagdoll.Part)i).worldCenterOfMass.y, -0.05f, (RiderRagdoll.Part)i + " rests on the road, not under it");
        }

        [UnityTest]
        public IEnumerator DamageVisual_DeformsOnCrash_AndRestoresOnReset()
        {
            var pos = new Vector3(0f, 0.3f, 0f);
            bike = BikeTestRig.CreateBike(new BikeSpec(), pos, true);
            input = BikeTestRig.AttachScriptedInput(bike);
            crash = bike.gameObject.AddComponent<CrashSystem>();
            var damage = bike.gameObject.AddComponent<BikeDamageVisual>();
            yield return null;
            Assert.IsNotNull(damage.Sparks, "spark system built in code");
            var fairing = bike.transform.Find("BodyVisuals/Fairing");
            Assert.IsNotNull(fairing);
            Vector3 pristine = fairing.localScale;

            bike.ResetTo(pos, Quaternion.Euler(0f, 0f, -75f), 3f);
            yield return BikeTestRig.SimulateSeconds(0.5f);
            Assert.AreEqual(1, crashes.Count);
            Assert.IsTrue(damage.IsDeformed);
            Assert.Greater(damage.AppliedSeverity, 0f);
            Assert.Less(fairing.localScale.y, pristine.y, "the fairing is squashed");

            bike.ResetTo(new Vector3(0f, 0.05f, 20f), Quaternion.identity, 5f);
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.IsFalse(damage.IsDeformed);
            Assert.AreEqual(pristine.y, fairing.localScale.y, 1e-5f, "restored");
        }
    }
}

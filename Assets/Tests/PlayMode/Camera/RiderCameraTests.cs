using System.Collections;
using NoHesi.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode
{
    /// <summary>
    /// Camera scenarios on the real bike: the chase camera stays behind the accelerating bike within 2–7 m and in
    /// front of obstacles, the toggle blends to first person within 0.1 m of the HeadAnchor without losing the bike,
    /// respawns cut, the crash view carries on from the riding pose and orbits the rider, and the effect values behave.
    /// Everything (ground, bike, camera) is built in code and destroyed afterwards. Runs inside Unity's
    /// PlayMode test runner; compile-checked only outside it.
    /// </summary>
    public class RiderCameraTests
    {
        GameObject ground;
        MotorcycleController bike;
        ScriptedInputSource input;
        GameObject cameraGo;
        RiderCamera rider;

        [SetUp]
        public void SetUp()
        {
            GameServices.Clear();
            ground = BikeTestRig.CreateFlatGround(3000f);
            Physics.gravity = new Vector3(0f, -9.81f, 0f);
            var pos = new Vector3(0f, 0.05f, 0f);
            bike = BikeTestRig.CreateBike(new BikeSpec(), pos);
            input = BikeTestRig.AttachScriptedInput(bike);
            bike.ResetTo(pos, Quaternion.identity, 5f);

            cameraGo = new GameObject("TestRiderCamera");
            cameraGo.SetActive(false);
            rider = cameraGo.AddComponent<RiderCamera>();
            rider.startMode = CameraMode.ThirdPerson;
            rider.loadModeFromSettings = false;
            rider.persistModeToSettings = false;
            rider.createMinimapCamera = false;
            rider.collisionEnabled = false;
            cameraGo.SetActive(true);
        }

        [TearDown]
        public void TearDown()
        {
            if (cameraGo != null) BikeTestRig.Destroy(cameraGo);
            if (bike != null) BikeTestRig.Destroy(bike.gameObject);
            BikeTestRig.Destroy(ground);
            if (NoHesi.UI.UiRoot.Current != null) Object.DestroyImmediate(NoHesi.UI.UiRoot.Current.gameObject);     // created by the helmet overlay
            cameraGo = null; rider = null; bike = null; input = null; ground = null;
            GameServices.Clear();
        }

        static RiderInput Ride(MotorcycleTelemetry t, float throttle) => new RiderInput { Throttle = throttle, RiderWeight = 1f, Steer = BikeTestRig.BalanceSteer(t) };

        /// <summary>Advances rendered frames (the camera runs in LateUpdate) for a number of seconds, driving the bike each frame.</summary>
        IEnumerator Frames(float seconds, float throttle, System.Func<float, bool> perFrame = null)
        {
            float start = Time.time;
            while (Time.time - start < seconds)
            {
                input.Next = Ride(bike.Telemetry, throttle);
                yield return null;
                if (perFrame != null && !perFrame(Time.time - start)) yield break;
            }
        }

        [UnityTest]
        public IEnumerator ChaseCamera_StaysBehindTheBike_Within2To7m_WhileAccelerating()
        {
            Assert.AreEqual(CameraMode.ThirdPerson, rider.Mode);
            yield return Frames(0.4f, 0.4f);                       // settle the snap + first blend
            Assert.IsNotNull(rider.Player, "camera resolved the bike through GameServices");

            float minDot = 1f, minDist = float.MaxValue, maxDist = 0f, topSpeed = 0f;
            int frames = 0;
            yield return Frames(3f, 0.75f, t =>
            {
                var cam = cameraGo.transform.position;
                var bikePos = bike.Transform.position;
                var toBike = bikePos - cam;
                toBike.y = 0f;
                var fwd = bike.Transform.forward; fwd.y = 0f;
                if (toBike.sqrMagnitude > 1e-4f && fwd.sqrMagnitude > 1e-4f)
                {
                    float dot = Vector3.Dot(toBike.normalized, fwd.normalized);
                    minDot = Mathf.Min(minDot, dot);
                }
                float dist = Vector3.Distance(cam, bikePos);
                minDist = Mathf.Min(minDist, dist);
                maxDist = Mathf.Max(maxDist, dist);
                topSpeed = Mathf.Max(topSpeed, bike.Telemetry.SpeedMs);
                frames++;
                return true;
            });

            Assert.Greater(frames, 10, "frames rendered");
            Assert.Greater(topSpeed, 15f, "the bike accelerated");
            Assert.Greater(minDot, 0.8f, $"camera stayed behind the bike (min dot {minDot:0.00})");
            Assert.Greater(minDist, 2f, $"never closer than 2 m (min {minDist:0.00})");
            Assert.Less(maxDist, 7f, $"never further than 7 m (max {maxDist:0.00})");
            Assert.GreaterOrEqual(rider.Camera.fieldOfView, 65f - 0.01f, "design §4.2: 65° base");
            Assert.LessOrEqual(rider.Camera.fieldOfView, 78f + 0.01f);
        }

        [UnityTest]
        public IEnumerator Toggle_SwitchesToFirstPerson_Within0p1mOfHeadAnchor()
        {
            yield return Frames(0.4f, 0.3f);
            int modeChanges = 0;
            CameraMode lastMode = rider.Mode;
            System.Action<CameraMode> onMode = m => { modeChanges++; lastMode = m; };
            RiderCamera.ModeChanged += onMode;
            try
            {
                input.Next = Ride(bike.Telemetry, 0.3f);
                input.Next.CameraToggle = true;                    // consumed by the controller's next Read()
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                yield return Frames(0.6f, 0.3f);                   // > 0.35 s blend
                Assert.AreEqual(CameraMode.FirstPerson, rider.Mode);
                Assert.AreEqual(1, modeChanges, "toggle fired exactly once");
                Assert.AreEqual(CameraMode.FirstPerson, lastMode);
                Assert.IsFalse(rider.IsBlending);

                float dist = Vector3.Distance(cameraGo.transform.position, bike.HeadAnchor.position);
                Assert.Less(dist, 0.1f, $"camera within 0.1 m of the HeadAnchor (was {dist:0.000})");
                Assert.IsNotNull(rider.Overlay);
                Assert.IsTrue(rider.Overlay.Visible, "helmet overlay shown in first person");
                Assert.GreaterOrEqual(rider.Camera.fieldOfView, 75f - 0.01f);

                // Toggle back: blends to the chase pose and hides the overlay.
                input.Next = Ride(bike.Telemetry, 0.3f);
                input.Next.CameraToggle = true;
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                yield return Frames(0.6f, 0.3f);
                Assert.AreEqual(CameraMode.ThirdPerson, rider.Mode);
                Assert.AreEqual(2, modeChanges);
                Assert.IsFalse(rider.Overlay.Visible);
                float chaseDist = Vector3.Distance(cameraGo.transform.position, bike.Transform.position);
                Assert.Greater(chaseDist, 2f); Assert.Less(chaseDist, 7f);
            }
            finally { RiderCamera.ModeChanged -= onMode; }
        }

        [UnityTest]
        public IEnumerator MotionBlur_HigherInFirstPerson_ZeroInCrashView_AndDriverPublishesIt()
        {
            yield return Frames(2.5f, 0.8f);
            Assert.Greater(bike.Telemetry.SpeedMs, 17f, "above the 60 km/h blur threshold");
            float third = rider.MotionBlurIntensity;
            Assert.Greater(third, 0f);
            Assert.AreEqual(third, MotionBlurDriver.Current, 0.01f, "static value mirrors the camera");

            rider.SetMode(CameraMode.FirstPerson, instant: true);
            yield return Frames(0.2f, 0.8f);
            float first = rider.MotionBlurIntensity;
            Assert.Greater(first, third, "first person blurs more at the same speed");
            Assert.LessOrEqual(first, 0.6f + 1e-3f);

            bike.SetCrashed(true);
            yield return Frames(0.3f, 0f);
            Assert.IsTrue(rider.IsCrashView, "crash view follows IPlayerMotorcycle.IsCrashed");
            Assert.AreEqual(0f, rider.MotionBlurIntensity, 1e-5f, "no blur during the crash view");
            Assert.IsFalse(rider.Overlay.Visible);
            Assert.IsTrue(float.IsFinite(cameraGo.transform.position.x));
        }

        [UnityTest]
        public IEnumerator CrashView_OrbitsTheBikeFocus_AndReleasesOnReset()
        {
            yield return Frames(1.5f, 0.6f);
            var camBefore = cameraGo.transform.position;
            bike.SetCrashed(true);
            yield return Frames(0.2f, 0f);
            Assert.IsTrue(rider.IsCrashView);
            Assert.Less(Vector3.Distance(camBefore, cameraGo.transform.position), 10f, "free flight continues from the current pose");
            yield return Frames(3f, 0f);
            float focusDist = Vector3.Distance(cameraGo.transform.position, rider.CrashFocus);
            Assert.Less(focusDist, 9f, "orbiting close to the focus");
            Assert.Greater(focusDist, 2f);
            Assert.Less(rider.Camera.fieldOfView, 60f, "slow zoom narrowed the FOV");

            bike.ResetTo(new Vector3(0f, 0.05f, 300f), Quaternion.identity, 5f);
            yield return null;
            yield return null;
            Assert.IsFalse(rider.IsCrashView, "ResetTo clears the crashed flag and the camera returns");
            Assert.Less(Vector3.Distance(cameraGo.transform.position, bike.Transform.position), 7f, "with a cut, not a flight across the level");
            yield return Frames(0.8f, 0.3f);
            float chaseDist = Vector3.Distance(cameraGo.transform.position, bike.Transform.position);
            Assert.Less(chaseDist, 7f);
        }

        [UnityTest]
        public IEnumerator Toggle_AtSpeed_NeverLosesTheBike()
        {
            bike.ResetTo(new Vector3(0f, 0.05f, -1200f), Quaternion.identity, 55f);
            yield return Frames(0.5f, 0.6f);
            Assert.Greater(bike.Telemetry.SpeedMs, 45f);
            for (int toggle = 0; toggle < 2; toggle++)
            {
                rider.ToggleMode();
                Assert.IsTrue(rider.IsBlending);
                float maxDist = 0f;
                yield return Frames(0.5f, 0.6f, t =>
                {
                    maxDist = Mathf.Max(maxDist, Vector3.Distance(cameraGo.transform.position, bike.Transform.position));
                    return true;
                });
                Assert.IsFalse(rider.IsBlending);
                Assert.Less(maxDist, 5.5f, $"the blend travels with the bike (furthest {maxDist:0.0} m)");
            }
        }

        [UnityTest]
        public IEnumerator Respawn_WhileRiding_Cuts()
        {
            yield return Frames(0.5f, 0.3f);
            bike.ResetTo(new Vector3(200f, 0.05f, 400f), Quaternion.Euler(0f, 90f, 0f), 5f);
            yield return null;
            yield return null;
            Assert.Less(Vector3.Distance(cameraGo.transform.position, bike.Transform.position), 5f, "the camera is at the new place at once");
            Assert.Less(cameraGo.transform.position.x, bike.Transform.position.x - 1f, "behind the bike, which now heads east");
        }

        [UnityTest]
        public IEnumerator Pause_HoldsThePicture()
        {
            yield return Frames(1f, 0.8f);
            float timeScale = Time.timeScale;
            try
            {
                Time.timeScale = 0f;
                yield return null;                                  // the frame that still carried a delta
                var pos = cameraGo.transform.position; var rot = cameraGo.transform.rotation;
                for (int i = 0; i < 3; i++) yield return null;
                Assert.Less(Vector3.Distance(pos, cameraGo.transform.position), 1e-3f);
                Assert.Less(Quaternion.Angle(rot, cameraGo.transform.rotation), 0.05f);
            }
            finally { Time.timeScale = timeScale; }
        }

        [UnityTest]
        public IEnumerator ChaseCamera_StaysInFrontOfAnObstacle_AndLetsOutAgain()
        {
            bike.ResetTo(new Vector3(0f, 0.05f, 0f), Quaternion.identity, 0f);
            bike.Body.collisionDetectionMode = CollisionDetectionMode.Discrete;   // kinematic bodies cannot be continuous-dynamic
            bike.Body.isKinematic = true;                           // a parked bike: only the camera moves
            rider.collisionEnabled = true;
            yield return Frames(0.3f, 0f);
            float free = Vector3.Distance(cameraGo.transform.position, bike.Transform.position);
            var forwardBefore = cameraGo.transform.forward;

            var truck = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                truck.layer = Layers.Environment;
                truck.transform.position = new Vector3(0f, 1.5f, -2.5f);
                truck.transform.localScale = new Vector3(3f, 3f, 1f);   // its front face is 2 m behind the bike's middle
                Physics.SyncTransforms();
                yield return null;
                yield return null;
                Assert.Greater(cameraGo.transform.position.z, -2f, "on the bike's side of the obstacle");
                Assert.Less(cameraGo.transform.position.z, 0f, "still behind the bike");
                Assert.Less(Vector3.Angle(forwardBefore, cameraGo.transform.forward), 1f, "being pulled in does not swing the view");
            }
            finally { BikeTestRig.Destroy(truck); }
            yield return Frames(1.2f, 0f);
            Assert.AreEqual(free, Vector3.Distance(cameraGo.transform.position, bike.Transform.position), 0.05f, "back out once the way is clear");
        }

        [UnityTest]
        public IEnumerator CrashView_BeganInACorner_LevelsOutWithoutASnap()
        {
            bike.ResetTo(new Vector3(0f, 0.05f, 0f), Quaternion.Euler(0f, 0f, -45f), 20f);      // leaned right
            yield return Frames(0.12f, 0.3f);
            float RollDeg() => Mathf.Asin(Mathf.Clamp(-cameraGo.transform.right.y, -1f, 1f)) * Mathf.Rad2Deg;
            float before = RollDeg();
            Assert.Greater(before, 12f, "the chase view rolls with the lean");
            bike.SetCrashed(true);
            yield return null;
            Assert.IsTrue(rider.IsCrashView);
            Assert.Greater(RollDeg(), before * 0.4f, "the horizon is not level again within one frame");
            yield return Frames(1.5f, 0f);
            Assert.Less(Mathf.Abs(RollDeg()), 2f, "level once the crash is being watched");
        }

        [UnityTest]
        public IEnumerator CrashCamera_DoesNotFlyThroughAWall()
        {
            rider.collisionEnabled = true;
            bike.ResetTo(new Vector3(0f, 0.05f, 0f), Quaternion.identity, 60f);     // the free flight alone would carry 10 m
            yield return Frames(0.3f, 0.3f);
            float wallZ = bike.Transform.position.z + 4f;
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                wall.layer = Layers.Environment;
                wall.transform.position = new Vector3(0f, 5f, wallZ + 0.5f);
                wall.transform.localScale = new Vector3(60f, 10f, 1f);
                Physics.SyncTransforms();
                bike.SetCrashed(true);                              // the bike runs on into the wall, the camera flies after it
                float maxZ = float.MinValue;
                yield return Frames(2.5f, 0f, t => { maxZ = Mathf.Max(maxZ, cameraGo.transform.position.z); return true; });
                Assert.IsTrue(rider.IsCrashView);
                Assert.Less(maxZ, wallZ, "neither the free flight nor the orbit goes through the wall");
            }
            finally { BikeTestRig.Destroy(wall); }
        }

        [UnityTest]
        public IEnumerator CrashView_OrbitsTheRider_ShakenBySeverity()
        {
            var crash = bike.gameObject.AddComponent<CrashSystem>();
            yield return new WaitForFixedUpdate();
            var ragdoll = crash.Ragdoll;
            try
            {
                rider.SetMode(CameraMode.FirstPerson, instant: true);
                yield return Frames(1f, 0.5f);
                RunEvents.RaiseCrashed(new CrashInfo { Cause = CrashCause.Collision, Severity = 0.8f, SpeedMs = 20f });
                yield return Frames(0.1f, 0f);
                Assert.IsTrue(bike.IsCrashed, "the crash system follows an announced crash");
                Assert.IsTrue(rider.IsCrashHeadCam, "first person: the helmet view tumbles with the rider for a moment");
                Assert.AreEqual(0.8f, rider.ImpactShake.Severity01, 1e-4f);
                Assert.AreEqual(UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly, ragdoll.Head.GetComponentInChildren<Renderer>(true).shadowCastingMode);
                yield return Frames(rider.crash.headCamS + 1.2f, 0f);
                Assert.IsFalse(rider.IsCrashHeadCam, "then the camera detaches, so the crash is readable (design §4.3)");
                Vector3 pelvis = ragdoll.Pelvis.transform.TransformPoint(ragdoll.Pelvis.centerOfMass);
                Assert.Less(Vector3.Distance(rider.CrashFocus, pelvis), rider.crash.focusBikePullM + 0.1f, "the rider is the subject, however far the bike is");
                float dist = Vector3.Distance(cameraGo.transform.position, pelvis);
                Assert.Greater(dist, 2f);
                Assert.Less(dist, 12f, "in shot although the rider may still be sliding");
                Assert.AreEqual(0f, rider.ImpactShake.Envelope01, 1e-6f, "the shake is over");
                Assert.AreNotEqual(UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly, ragdoll.Head.GetComponentInChildren<Renderer>(true).shadowCastingMode, "seen from outside, the rider has a head");
            }
            finally { if (ragdoll != null) BikeTestRig.Destroy(ragdoll.gameObject); }
        }

        [UnityTest]
        public IEnumerator DisableAndEnable_KeepsFollowingTheTelemetry()
        {
            rider.SetMode(CameraMode.FirstPerson, instant: true);
            yield return Frames(0.3f, 0.5f);
            Assert.IsTrue(rider.Overlay.Visible);
            rider.enabled = false;
            Assert.IsFalse(rider.Overlay.Visible, "no visor on a camera that is off");
            Assert.AreEqual(0f, MotionBlurDriver.Current, 1e-6f);
            yield return null;
            rider.enabled = true;
            yield return Frames(1f, 0.8f);
            Assert.AreSame(bike, rider.Player);
            Assert.IsTrue(rider.Overlay.Visible);
            Assert.AreEqual(Mathf.Abs(bike.Telemetry.SpeedMs), rider.CurrentSpeedMs, 0.5f, "live values, not the ones from before");
            input.Next = Ride(bike.Telemetry, 0.3f);
            input.Next.CameraToggle = true;
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            yield return Frames(0.1f, 0.3f);
            Assert.AreEqual(CameraMode.ThirdPerson, rider.Mode, "the toggle reaches the camera again");
        }

        [UnityTest]
        public IEnumerator SwitchingWhileRiding_DoesNotWriteTheSaveFile()
        {
            var save = new CountingSave();
            var run = new StubRun { IsRunning = true };
            GameServices.Register<ISaveService>(save);
            GameServices.Register<IRunClock>(run);
            rider.persistModeToSettings = true;
            rider.ToggleMode();
            yield return Frames(0.2f, 0.3f);
            Assert.AreEqual(CameraMode.FirstPerson, save.Data.settings.cameraMode, "the setting changes at once");
            Assert.AreEqual(0, save.Saves, "no file write in the middle of the ride");
            run.IsRunning = false;
            yield return null;
            yield return null;
            Assert.AreEqual(1, save.Saves, "written once the run is over");
        }

        sealed class CountingSave : ISaveService
        {
            public int Saves;
            public SaveData Data { get; } = new SaveData();
            public void Save() { Saves++; }
            public void Load() { }
            public void ResetAll() { }
        }

        sealed class StubRun : IRunClock
        {
            public bool IsRunning { get; set; }
            public float ElapsedS => 0f;
            public float DistanceM => 0f;
            public float MinimumSpeedMs => 0f;
            public float PoliceThreat => 0f;
            public float Difficulty01 => 0f;
            public long RunMoney => 0;
        }

        [UnityTest]
        public IEnumerator FirstPerson_EyeRidesTheMountedRidersHead_AndTheHeadIsHiddenFromTheView()
        {
            // The crash system builds and mounts the rider ragdoll on the bike (design §4.1: the anchor is the head bone).
            var crash = bike.gameObject.AddComponent<CrashSystem>();
            yield return new WaitForFixedUpdate();
            var ragdoll = crash.Ragdoll;
            Assert.IsNotNull(ragdoll);
            try
            {
                yield return Frames(0.3f, 0.3f);
                Assert.IsTrue(ragdoll.IsMounted);
                var headRenderers = ragdoll.Head.GetComponentsInChildren<Renderer>(true);
                Assert.Greater(headRenderers.Length, 0);
                var modeBefore = headRenderers[0].shadowCastingMode;

                rider.SetMode(CameraMode.FirstPerson, instant: true);
                yield return Frames(0.3f, 0.3f);
                Assert.IsTrue(rider.EyeOnRiderHead, "the eye follows the ragdoll head while the rider is mounted");
                var sphere = (SphereCollider)ragdoll.GetCollider(RiderRagdoll.Part.Head);
                Vector3 headCentre = ragdoll.Head.TransformPoint(sphere.center);
                float dist = Vector3.Distance(cameraGo.transform.position, headCentre);
                Assert.Less(dist, 0.12f, $"camera within 0.12 m of the centre of the head (was {dist:0.000})");
                foreach (var r in headRenderers) Assert.AreEqual(UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly, r.shadowCastingMode, "the helmet cannot block the helmet view");
                Assert.AreEqual(CameraMode.FirstPerson, GameServices.Get<NoHesi.Audio.ICameraViewSource>().Mode, "the audio wind mix reads the live view mode");
                Assert.Greater(rider.Tuck01, 0.5f, "weight forward counts as tucked");

                rider.SetMode(CameraMode.ThirdPerson, instant: true);
                yield return Frames(0.2f, 0.3f);
                Assert.IsFalse(rider.EyeOnRiderHead);
                Assert.AreEqual(modeBefore, headRenderers[0].shadowCastingMode, "the head is drawn again in third person");
            }
            finally
            {
                if (ragdoll != null) BikeTestRig.Destroy(ragdoll.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator VisorDroplets_FollowTheWeatherService()
        {
            var weather = BikeTestRig.TestWeather.Wet();
            weather.VisorDroplets = 0.45f;
            GameServices.Register<IWeatherState>(weather);
            rider.SetMode(CameraMode.FirstPerson, instant: true);
            yield return Frames(0.3f, 0.3f);
            Assert.AreEqual(0.45f, rider.VisorDropletAmount, 1e-4f);
            Assert.AreEqual(0.45f, rider.Overlay.DropletAmount, 1e-4f);
            Assert.IsNotNull(rider.Overlay.DropletTexture);
            // The overlay is UI Toolkit: a visor frame element and a droplet element in the HUD layer of the UiRoot.
            Assert.IsTrue(rider.Overlay.IsAttached, "the overlay joined the UI panel");
            Assert.IsNotNull(rider.Overlay.VisorElement);
            Assert.IsNotNull(rider.Overlay.DropletElement);
            Assert.AreSame(NoHesi.UI.UiRoot.Current.HudLayer, rider.Overlay.VisorElement.parent.parent, "below the HUD in the HUD layer");
            Assert.AreEqual(0, NoHesi.UI.UiRoot.Current.HudLayer.IndexOf(rider.Overlay.VisorElement.parent));
            // Individual droplets accumulate with the rain, bounded by the design's peak coverage.
            yield return Frames(1.5f, 0.3f);
            Assert.Greater(rider.Overlay.Droplets.Count, 5, "droplets landed on the visor");
            Assert.LessOrEqual(rider.Overlay.Droplets.Coverage, 0.20f * 0.45f + 0.01f, "coverage follows the rain amount");
            Assert.AreEqual(1f, rider.Overlay.Aperture, 1e-4f, "the default helmet has the standard aperture");
            Assert.Less(rider.Overlay.VisorElement.HalfHeight, rider.Overlay.VisorElement.HalfWidth, "visor openings are wider than tall");
            GameServices.Unregister<IWeatherState>();
        }
    }
}

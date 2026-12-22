using System.Collections;
using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Scenes;
using NoHesi.Progression;
using NoHesi.Scenes;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode
{
    /// <summary>
    /// Integration test of the gameplay bootstrap: an empty scene, one GameObject with GameplayBootstrap (traffic,
    /// city, rain and audio off so the test stays light), three seconds of full throttle. The player must move
    /// forward along the road, the HUD must exist, every core service must be registered and nothing may log an
    /// error. Runs only inside Unity's PlayMode test runner (compile-checked here).
    /// </summary>
    public class GameplayBootstrapTests
    {
        readonly List<GameObject> before = new List<GameObject>();
        GameObject bootstrapGo;
        GameplayBootstrap bootstrap;
        SaveSystem save;
        string savePath;

        [SetUp]
        public void SetUp()
        {
            Physics.gravity = new Vector3(0f, -9.81f, 0f);
            Time.timeScale = 1f;
            SceneTestUtil.Snapshot(before);
            // A save system on a temp file so the test never touches the player's real save.
            save = SceneTestUtil.CreateTempSave("nohesi_bootstrap_test_", out savePath, false);
        }

        [TearDown]
        public void TearDown()
        {
            // Everything the bootstrap created lives at the scene root; destroyed at once so the next test starts clean.
            SceneTestUtil.DestroyScene(bootstrapGo, before, save, savePath);
            bootstrap = null; bootstrapGo = null; save = null;
        }

        GameplayBootstrap SpawnBootstrap(bool camera, bool ui, bool crash, bool wheelie, bool police)
        {
            bootstrapGo = new GameObject("GameplayBootstrap");
            bootstrapGo.SetActive(false);
            bootstrap = bootstrapGo.AddComponent<GameplayBootstrap>();
            bootstrap.seed = 4242;
            bootstrap.enableTraffic = false;
            bootstrap.enableCity = false;
            bootstrap.enableRainEffects = false;
            bootstrap.enableAudio = false;
            bootstrap.enableMotionBlurVolume = false;
            bootstrap.enableCamera = camera;
            bootstrap.enableUi = ui;
            bootstrap.enableCrash = crash;
            bootstrap.enableDamageVisual = false;
            bootstrap.enableWheelie = wheelie;
            bootstrap.enablePolice = police;
            bootstrap.enableDifficultyApplier = police;
            bootstrap.forceWeather = true;
            bootstrap.forcedWeather = WeatherKind.Clear;
            bootstrap.forceTimeOfDay = true;
            bootstrap.forcedTimeOfDay = TimeOfDayPreset.Day;
            bootstrap.autoWeather = false;
            bootstrap.bikeVisuals = false;
            bootstrap.startSpeedKmh = 60f;
            bootstrapGo.SetActive(true);   // Awake → Build
            return bootstrap;
        }

        [UnityTest]
        public IEnumerator FullThrottleForThreeSeconds_MovesThePlayerForward_WithHudAndNoErrors()
        {
            SpawnBootstrap(camera: true, ui: true, crash: true, wheelie: true, police: true);
            yield return null;   // Start → StartRun
            Assert.IsTrue(bootstrap.RunStarted, "the run starts from Start");
            Assert.IsNotNull(bootstrap.Bike, "bike built");
            Assert.IsNotNull(bootstrap.Road, "road built");
            Assert.IsNotNull(bootstrap.Director, "run director built");
            Assert.IsNotNull(bootstrap.Hud, "HUD built");
            Assert.IsNull(bootstrap.Traffic, "traffic disabled by the toggle");
            Assert.IsNull(bootstrap.City, "city disabled by the toggle");
            Assert.IsNull(bootstrap.Audio, "audio disabled by the toggle");
            Assert.AreSame(bootstrap.Bike, GameServices.Player, "player registered");
            Assert.AreSame(bootstrap.Road, GameServices.Road, "road registered");
            Assert.AreSame(bootstrap.Weather, GameServices.Weather, "weather registered");
            Assert.AreSame(bootstrap.Director, GameServices.Run, "run clock registered");
            Assert.IsNotNull(GameServices.Input, "input registered");
            Assert.IsNotNull(GameServices.Save, "save registered");
            Assert.AreEqual(WeatherKind.Clear, bootstrap.ResolvedWeather);
            Assert.AreEqual(TimeOfDayPreset.Day, bootstrap.ResolvedTimeOfDay);
            Assert.AreEqual(4242, bootstrap.ResolvedSeed);

            var startSample = bootstrap.Road.Sample(bootstrap.Bike.transform.position);
            Assert.IsTrue(startSample.Valid, "the bike starts on the road");
            float startDistance = startSample.DistanceAlong;
            Assert.Less(Mathf.Abs(startDistance - bootstrap.startDistanceM), 5f, "spawned at the start distance");

            var input = new ScriptedInputSource { Next = new RiderInput { Throttle = 1f, RiderWeight = 0.3f } };
            bootstrap.Bike.SetInputSource(input);
            yield return BikeTestRig.SimulateSeconds(3f, _ =>
            {
                var t = bootstrap.Bike.Telemetry;
                input.Next = new RiderInput { Throttle = 1f, RiderWeight = 0.3f, Steer = BikeTestRig.BalanceSteer(t) };
                return true;
            });

            var endSample = bootstrap.Road.Sample(bootstrap.Bike.transform.position);
            Assert.IsTrue(endSample.Valid, "still on the road after 3 s");
            float travelled = endSample.DistanceAlong - startDistance;
            Assert.Greater(travelled, 40f, "3 s of full throttle from 60 km/h covers well over 40 m (got " + travelled.ToString("0.0") + " m)");
            Assert.Greater(bootstrap.Bike.Telemetry.SpeedMs, Units.KmhToMs(60f) - 2f, "the bike did not slow down");
            Assert.IsFalse(bootstrap.Bike.IsCrashed, "no crash on a straight launch");
            Assert.Less(Mathf.Abs(bootstrap.Bike.Telemetry.LeanDeg), 15f, "upright");
            Assert.IsTrue(bootstrap.Director.IsRunning, "run still going");
            Assert.Greater(bootstrap.Director.DistanceM, 30f, "the run director counted the distance");
            Assert.IsNotNull(bootstrap.Hud.Root, "HUD root exists");
            Assert.IsTrue(bootstrap.Hud.IsBuilt, "HUD built its elements");
            Assert.IsNotNull(bootstrap.Tracker, "player tracker exists");
            Assert.IsTrue(bootstrap.Tracker.HasPlayer && bootstrap.Tracker.HasRoad, "tracker resolved its services");
            Assert.Greater(bootstrap.Road.EndDistance, endSample.DistanceAlong + 500f, "road streamed ahead of the player");
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator MinimalBootstrap_BuildsBikeAndRoadOnly_AndRollsAtTheStartSpeed()
        {
            SpawnBootstrap(camera: false, ui: false, crash: false, wheelie: false, police: false);
            yield return null;
            Assert.IsNull(bootstrap.RiderCam);
            Assert.IsNull(bootstrap.Hud);
            Assert.IsNull(bootstrap.Crash);
            Assert.IsNull(bootstrap.Wheelie);
            Assert.IsNull(bootstrap.Police);
            Assert.IsNotNull(bootstrap.Bike);
            Assert.IsNotNull(bootstrap.Director);
            float v0 = bootstrap.Bike.Telemetry.SpeedMs;
            Assert.Less(Mathf.Abs(v0 - Units.KmhToMs(60f)), 2f, "spawned rolling at 60 km/h");

            var input = new ScriptedInputSource();
            bootstrap.Bike.SetInputSource(input);
            yield return BikeTestRig.SimulateSeconds(1f, _ =>
            {
                input.Next = new RiderInput { Throttle = 0.3f, Steer = BikeTestRig.BalanceSteer(bootstrap.Bike.Telemetry) };
                return true;
            });
            Assert.Greater(bootstrap.Bike.Telemetry.SpeedMs, 5f, "still rolling");
            Assert.IsFalse(bootstrap.Bike.IsCrashed);
            LogAssert.NoUnexpectedReceived();
        }

        // ------------------------------------------------------------------ off-road rule (design §2.4 / §9.2)

        const float StreetDistanceM = 400f;

        /// <summary>
        /// A gameplay scene whose road is a short highway lead-in followed by a two-lane city street (no intersections),
        /// with the bike turned into a static prop the test can place anywhere and a short off-road grace period.
        /// </summary>
        void SpawnOnAStreet()
        {
            SpawnBootstrap(camera: false, ui: false, crash: false, wheelie: false, police: false);
            bootstrap.Road.SetPlan(new List<RoadSegmentPlan>
            {
                RoadSegmentPlan.Straight(300f, 2),
                RoadSegmentPlan.Street(RoadSegmentKind.CityStreet, 800f, 0f, 2, 0f)
            });
            BootstrapUtil.MakeStatic(bootstrap.Bike);
            bootstrap.Tracker.offRoadGraceS = 0.5f;
            Assert.AreEqual(RoadSegmentKind.CityStreet, bootstrap.Road.SegmentKindAt(StreetDistanceM), "the test stands on the street");
            Assert.IsTrue(bootstrap.Road.HasOncomingTrafficAt(StreetDistanceM));
        }

        IEnumerator HoldBikeAt(Vector3 position, float seconds)
        {
            float t = 0f;
            while (t < seconds)
            {
                bootstrap.Bike.transform.position = position;
                t += Time.deltaTime;
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator OncomingLaneOfAStreet_IsNotOffTheRoad()
        {
            SpawnOnAStreet();
            yield return null;
            var road = bootstrap.Road;
            var tracker = bootstrap.Tracker;
            for (int lane = 0; lane < road.OppositeLaneCount(StreetDistanceM); lane++)
            {
                Vector3 pos = road.OppositeLaneCenter(StreetDistanceM, lane) + Vector3.up * 0.3f;
                yield return HoldBikeAt(pos, 2f);   // four grace periods
                var sample = road.Sample(pos);
                Assert.Less(tracker.OffsetFromCentreline, 0f, "oncoming lane " + lane + " is left of the centreline");
                Assert.Greater(Mathf.Abs(sample.LateralOffset), sample.LaneCount * sample.LaneWidth * 0.5f + tracker.offRoadMarginM,
                    "measured from the player's own carriageway this lane lies beyond the old limit, which ended the run here");
                Assert.AreEqual(0f, tracker.Model.OffRoadTimerS, 1e-4f, "no off-road time accumulates in oncoming lane " + lane);
                Assert.IsFalse(tracker.CrashRaised, "riding in oncoming lane " + lane + " is not a crash");
            }
            Assert.IsFalse(bootstrap.Bike.IsCrashed);
            // The centre line itself (the flat median between the two directions), for completeness.
            var centre = road.SampleAt(StreetDistanceM);
            Vector3 centreline = centre.Center - centre.Right * (centre.LaneCount * centre.LaneWidth * 0.5f + road.medianHalfWidth);
            yield return HoldBikeAt(centreline + Vector3.up * 0.3f, 1f);
            Assert.AreEqual(0f, tracker.OffsetFromCentreline, 0.05f);
            Assert.IsFalse(tracker.CrashRaised);
        }

        [UnityTest]
        public IEnumerator TwentyMetresOffTheCarriageway_EndsTheRunAsACrash_AfterTheGrace()
        {
            SpawnOnAStreet();
            yield return null;
            Assert.IsTrue(bootstrap.Director.IsRunning, "run started");
            var road = bootstrap.Road;
            var tracker = bootstrap.Tracker;
            int crashes = 0;
            CrashInfo info = default;
            System.Action<CrashInfo> onCrash = c => { crashes++; info = c; };
            RunEvents.Crashed += onCrash;

            var s = road.SampleAt(StreetDistanceM);
            Vector3 off = s.Center + s.Right * (s.LaneCount * s.LaneWidth * 0.5f + 20f) + Vector3.up * 0.3f;
            yield return HoldBikeAt(off, 0.25f);
            Assert.IsFalse(tracker.CrashRaised, "inside the grace period nothing happens");
            Assert.Greater(tracker.Model.OffRoadTimerS, 0f, "but the clock is running");
            yield return HoldBikeAt(off, 1f);
            RunEvents.Crashed -= onCrash;

            Assert.IsTrue(tracker.CrashRaised, "off the drivable surface for longer than the grace period");
            Assert.AreEqual(1, crashes, "one crash event");
            Assert.AreEqual(CrashCause.Fall, info.Cause);
            Assert.IsTrue(bootstrap.Bike.IsCrashed, "the bike is taken out of the rider's hands");

            // The run director ends the run through its usual crash path (after its crash delay).
            float waited = 0f;
            while (!bootstrap.Director.IsEnded && waited < 8f) { waited += Time.deltaTime; yield return null; }
            Assert.IsTrue(bootstrap.Director.IsEnded, "the run ended");
            Assert.AreEqual(RunEndReason.Crashed, bootstrap.Director.Summary.endReason);
        }

        [UnityTest]
        public IEnumerator FallingBelowTheFloor_IsAnImmediateCrash()
        {
            SpawnOnAStreet();
            yield return null;
            var s = bootstrap.Road.SampleAt(StreetDistanceM);
            yield return HoldBikeAt(s.Center + Vector3.up * (bootstrap.floorY - 5f), 0.1f);
            Assert.IsTrue(bootstrap.Tracker.CrashRaised, "below the floor: no grace period");
        }
    }
}

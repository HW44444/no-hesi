using System.Collections;
using NoHesi.Audio;
using NoHesi.Core;
using NoHesi.Core.Police;
using NoHesi.Environment;
using NoHesi.Police;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode.Police
{
    /// <summary>Stand-in player with scripted telemetry so the police logic can be exercised without the physics bike.</summary>
    public sealed class StubPlayer : MonoBehaviour, IPlayerMotorcycle
    {
        public float speedMs;
        public bool crashed;
        public float distanceAlong = 250f;
        public int lane = 2;
        public BikeSpec spec = new BikeSpec();
        MotorcycleTelemetry telemetry;

        public Transform Transform => transform;
        public Rigidbody Body => null;
        public MotorcycleTelemetry Telemetry => telemetry;
        public BikeSpec Spec => spec;
        public Vector3 Velocity => transform.forward * speedMs;
        public bool IsCrashed => crashed;
        public void ResetTo(Vector3 position, Quaternion rotation, float speed) { transform.SetPositionAndRotation(position, rotation); speedMs = speed; }

        void Awake() { GameServices.Register<IPlayerMotorcycle>(this); }
        void OnDestroy() { if (ReferenceEquals(GameServices.Get<IPlayerMotorcycle>(), this)) GameServices.Unregister<IPlayerMotorcycle>(); }

        void FixedUpdate()
        {
            distanceAlong += speedMs * Time.fixedDeltaTime;
            var road = GameServices.Road;
            bool placed = false;
            if (road != null)
            {
                var s = road.SampleAt(distanceAlong);
                if (s.Valid)
                {
                    transform.SetPositionAndRotation(s.LaneCenter(Mathf.Min(lane, s.LaneCount - 1)), Quaternion.LookRotation(s.Forward, s.Up));
                    placed = true;
                }
            }
            if (!placed) transform.position += transform.forward * speedMs * Time.fixedDeltaTime;
            telemetry.SpeedMs = speedMs;
            telemetry.DistanceM += speedMs * Time.fixedDeltaTime;
            telemetry.IsCrashed = crashed;
            telemetry.FrontGrounded = telemetry.RearGrounded = true;
        }
    }

    /// <summary>Pursuit scenarios: a procedural road, a stub player and the PoliceSystem + RunDirector pair.</summary>
    public class PoliceSystemPlayTests
    {
        GameObject roadGo, playerGo, systemsGo;
        RoadNetwork road;
        StubPlayer player;
        RunDirector director;
        PoliceSystem police;
        RunSummary ended;
        float lastThreatEvent = -1f;
        int threatEvents;

        [SetUp]
        public void SetUp()
        {
            Time.fixedDeltaTime = BikeTestRig.FixedStep;
            roadGo = new GameObject("Road");
            road = roadGo.AddComponent<RoadNetwork>();
            road.autoTrackPlayer = true;
            road.initialAheadM = 1200f;

            playerGo = new GameObject("StubPlayer");
            player = playerGo.AddComponent<StubPlayer>();
            var start = road.SampleAt(250f);
            player.distanceAlong = 250f;
            player.lane = start.LaneCount - 1;
            player.transform.SetPositionAndRotation(start.LaneCenter(player.lane), Quaternion.LookRotation(start.Forward, start.Up));

            systemsGo = new GameObject("Systems");
            systemsGo.SetActive(false);
            director = systemsGo.AddComponent<RunDirector>();
            director.autoStart = false; director.notify = false; director.handlePause = false; director.handleRestart = false;
            director.rules.gracePeriodS = 1f;
            director.rules.baseMinSpeedMs = 20f;
            director.rules.capMinSpeedMs = 30f;
            director.rules.stationaryLimitS = 120f;
            director.rules.slowLimitEarlyS = 120f;
            director.rules.slowLimitLateS = 120f;
            director.caughtDelayS = 0f;
            police = systemsGo.AddComponent<PoliceSystem>();
            police.maxPursuers = 3;
            police.pursuit.spawnBehindMinM = 120f;
            police.pursuit.spawnBehindMaxM = 200f;
            systemsGo.SetActive(true);
            director.ApplyTuning();

            ended = null; lastThreatEvent = -1f; threatEvents = 0;
            RunEvents.RunEnded += OnEnded;
            RunEvents.PoliceThreatChanged += OnThreat;
        }

        [TearDown]
        public void TearDown()
        {
            RunEvents.RunEnded -= OnEnded;
            RunEvents.PoliceThreatChanged -= OnThreat;
            Time.timeScale = 1f;
            BikeTestRig.Destroy(systemsGo, playerGo, roadGo);
            road = null; player = null; director = null; police = null;
        }

        void OnEnded(RunSummary s) { ended = s; }
        void OnThreat(float t) { lastThreatEvent = t; threatEvents++; }

        [UnityTest]
        public IEnumerator SlowRider_RaisesThreat_DispatchesAPatrolCar_WithSirenAndLights_ThenCatches()
        {
            player.speedMs = 8f;    // 29 km/h, well under the 20 m/s minimum
            director.StartRun();
            yield return BikeTestRig.SimulateSeconds(0.2f);
            Assert.AreEqual(0f, director.PoliceThreat, 1e-3f, "no threat during grace");

            float spawnedAt = -1f;
            yield return BikeTestRig.SimulateSeconds(20f, time =>
            {
                if (police.ActivePursuers > 0) { spawnedAt = time; return false; }
                return true;
            });
            Assert.Greater(spawnedAt, 0f, "a patrol car is dispatched once the threat reaches tier 2");
            Assert.GreaterOrEqual(director.PoliceThreat, police.Model.Settings.Tier2Threshold - 0.05f);
            Assert.GreaterOrEqual(director.PursuitTier, 2);
            Assert.Greater(threatEvents, 3, "PoliceThreatChanged is raised as the meter moves");
            Assert.AreEqual(director.PoliceThreat, lastThreatEvent, 0.05f);

            var car = police.GetVehicle(0);
            Assert.IsNotNull(car);
            Assert.IsTrue(car.IsActive);
            Assert.IsTrue(car.SirenOn, "the siren is on");
            Assert.AreEqual(Layers.Police, car.gameObject.layer);
            var registry = GameServices.Get<ISirenSourceRegistry>();
            Assert.IsNotNull(registry, "a siren registry exists for the Audio area");
            Assert.AreEqual(1, registry.Sources.Count);
            var ps = road.Sample(player.transform.position);
            var cs = road.Sample(car.transform.position);
            float behind = ps.DistanceAlong - cs.DistanceAlong;
            Assert.GreaterOrEqual(behind, 60f, "spawned behind the player; gap " + behind);
            Assert.LessOrEqual(behind, 230f);
            Assert.AreEqual(ps.NearestLane, cs.NearestLane, "in the player's lane");

            // The car closes in and, with the rider still slow, the run ends Caught.
            yield return BikeTestRig.SimulateSeconds(60f, _ => ended == null);
            Assert.IsNotNull(ended, "a slow rider with a patrol car on their tail is caught");
            Assert.AreEqual(RunEndReason.Caught, ended.endReason);
            Assert.Greater(ended.policeThreatAtEnd, 0.4f);
        }

        [UnityTest]
        public IEnumerator FastRider_NeverSeesAPatrolCar_AndPursuersWithdrawWhenThreatFalls()
        {
            player.speedMs = 8f;
            director.StartRun();
            yield return BikeTestRig.SimulateSeconds(25f, _ => police.ActivePursuers == 0);
            Assert.Greater(police.ActivePursuers, 0);
            // Rider accelerates well above the minimum: the deficit term decays, the car cannot keep up, pursuers withdraw.
            player.speedMs = 45f;
            yield return BikeTestRig.SimulateSeconds(5f, _ => police.IsPursuing);
            Assert.AreEqual(0, police.EngagedPursuers, "the chase breaks off once the threat falls");
            yield return BikeTestRig.SimulateSeconds(40f, _ => police.ActivePursuers > 0);
            Assert.AreEqual(0, police.ActivePursuers, "withdrawing cars drop back and despawn");
            Assert.Less(director.PoliceThreat, police.pursuit.despawnThreat + 0.05f);
            Assert.IsNull(ended, "and the rider is never caught");
            var registry = GameServices.Get<ISirenSourceRegistry>();
            Assert.AreEqual(0, registry.Sources.Count, "sirens unregistered");
        }

        [UnityTest]
        public IEnumerator Crash_PinsThreatAtOne_AndEndsTheRunCrashed()
        {
            player.speedMs = 30f;
            director.rules.crashResolutionDelayS = 0.5f;
            director.ApplyTuning();
            director.StartRun();
            yield return BikeTestRig.SimulateSeconds(2f);
            Assert.Less(director.PoliceThreat, 0.1f);
            player.crashed = true;
            RunEvents.RaiseCrashed(new CrashInfo { Cause = CrashCause.Collision, SpeedMs = 30f, Severity = 0.9f, ObjectTag = Tags.Traffic });
            yield return BikeTestRig.SimulateSeconds(0.05f);
            Assert.AreEqual(1f, police.Threat, 1e-3f, "a crash pins the meter at 1");
            yield return BikeTestRig.SimulateSeconds(2f, _ => ended == null);
            Assert.IsNotNull(ended);
            Assert.AreEqual(RunEndReason.Crashed, ended.endReason);
            Assert.AreEqual(CrashCause.Collision, ended.crashCause);
            Assert.AreEqual(Tags.Traffic, ended.crashObjectTag);
            Assert.AreEqual(1f, ended.policeThreatAtEnd, 1e-3f);
        }
    }
}

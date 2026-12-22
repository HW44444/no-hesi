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
        BoxCollider bikeBox;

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
            bikeBox = null;
            road = null; player = null; director = null; police = null;
        }

        /// <summary>Gives the stub rider a body the size of the bike, so contact with a patrol car shows.</summary>
        void GiveTheRiderABody()
        {
            var rb = playerGo.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            bikeBox = playerGo.AddComponent<BoxCollider>();
            bikeBox.center = new Vector3(0f, 0.7f, 0f);
            bikeBox.size = new Vector3(0.8f, 1.2f, 2.1f);
        }

        void AssertNoContact(float time)
        {
            for (int i = 0; i < police.PoolSize; i++)
            {
                var car = police.GetVehicle(i);
                if (car == null || !car.IsActive) continue;
                bool touching = Physics.ComputePenetration(car.Box, car.Body.position, car.Body.rotation, bikeBox, playerGo.transform.position, playerGo.transform.rotation, out _, out float depth) && depth > 0.02f;
                Assert.IsFalse(touching, "patrol car " + i + " is " + depth + " m inside the bike at " + time + " s");
            }
        }

        void OnEnded(RunSummary s) { ended = s; }
        void OnThreat(float t) { lastThreatEvent = t; threatEvents++; }

        [UnityTest]
        public IEnumerator SlowRider_RaisesThreat_DispatchesAPatrolCar_AndIsCaughtAtFullThreat()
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

            // With the rider still slow the meter fills and the run ends Caught; not a moment before.
            float highest = 0f;
            yield return BikeTestRig.SimulateSeconds(60f, _ =>
            {
                if (ended == null) highest = director.PoliceThreat;
                return ended == null;
            });
            Assert.IsNotNull(ended, "a full meter ends the run");
            Assert.AreEqual(RunEndReason.Caught, ended.endReason);
            Assert.Greater(highest, 0.98f, "the bar was full when the run ended");
            Assert.AreEqual(1f, ended.policeThreatAtEnd, 1e-3f);
            Assert.Greater(ended.minimumSpeedMs, 19f, "the summary knows the speed that was not held");
            Assert.AreEqual(director.ElapsedS - director.rules.gracePeriodS, ended.belowMinimumS, 0.1f, "and for how long");
        }

        [UnityTest]
        public IEnumerator PursuitCar_OnTheRidersTail_Catches_WhenTheThreatRuleIsOff()
        {
            director.caughtAtFullThreat = false;
            player.speedMs = 10f;
            GiveTheRiderABody();
            director.StartRun();
            float close = 0f, gapAtEnd = float.PositiveInfinity;
            yield return BikeTestRig.SimulateSeconds(60f, time =>
            {
                AssertNoContact(time);
                float nearest = float.PositiveInfinity;
                for (int i = 0; i < police.PoolSize; i++)
                {
                    var b = police.GetBrain(i);
                    if (b.IsEngaged && b.BumperGapM >= 0f) nearest = Mathf.Min(nearest, b.BumperGapM);
                }
                if (nearest <= police.pursuit.catchDistanceM) close += Time.fixedDeltaTime;
                if (ended == null) { gapAtEnd = nearest; return true; }
                return false;
            });
            Assert.IsNotNull(ended, "a car that sits behind a slow rider catches them");
            Assert.AreEqual(RunEndReason.Caught, ended.endReason);
            Assert.LessOrEqual(gapAtEnd, police.pursuit.catchDistanceM + 0.1f);
            Assert.GreaterOrEqual(close, police.pursuit.catchHoldS - 0.05f, "only after the hold time");
        }

        [UnityTest]
        public IEnumerator PursuitCars_NeverTouchTheRider_EvenWhenTheyBrakeHard()
        {
            director.caughtAtFullThreat = false;
            director.rules.baseMinSpeedMs = 45f;
            director.rules.capMinSpeedMs = 45f;
            director.ApplyTuning();
            GiveTheRiderABody();
            player.speedMs = 30f;
            director.StartRun();
            // Cruise until a car is on the bumper, then brake as hard as a bike can. The cars keep going whether or not
            // the run has ended by then.
            bool braking = false;
            float brakedFor = 0f;
            yield return BikeTestRig.SimulateSeconds(60f, time =>
            {
                AssertNoContact(time);
                for (int i = 0; i < police.PoolSize && !braking; i++)
                {
                    var b = police.GetBrain(i);
                    braking = b.IsActive && b.GapToPlayerM > 0f && b.BumperGapM < police.pursuit.catchDistanceM;
                }
                if (!braking) return true;
                player.speedMs = Mathf.Max(6f, player.speedMs - 10f * Time.fixedDeltaTime);
                brakedFor += Time.fixedDeltaTime;
                return brakedFor < 12f;
            });
            Assert.IsTrue(braking, "a patrol car reached the rider's bumper");
        }

        [UnityTest]
        public IEnumerator AfterTheRun_TheCarsPullUpBehindTheRider_AndTheSirensStop()
        {
            player.speedMs = 8f;
            GiveTheRiderABody();
            director.StartRun();
            yield return BikeTestRig.SimulateSeconds(60f, _ => ended == null);
            Assert.IsNotNull(ended);
            Assert.Greater(police.ActivePursuers, 0);
            float before = police.GetBrain(0).DistanceAlong;
            player.speedMs = 0f;
            yield return BikeTestRig.SimulateSeconds(1f, time => { AssertNoContact(time); return true; });
            Assert.Greater(police.GetBrain(0).DistanceAlong, before + 1f, "the cars do not freeze on the road");
            yield return BikeTestRig.SimulateSeconds(20f, time => { AssertNoContact(time); return true; });
            Assert.AreEqual(0f, director.PoliceThreat, 1e-4f, "the threat has faded out");
            Assert.AreEqual(0f, lastThreatEvent, 1e-4f, "and says so");
            for (int i = 0; i < police.PoolSize; i++)
            {
                var car = police.GetVehicle(i);
                if (!car.IsActive) continue;
                Assert.IsFalse(car.SirenOn);
                Assert.AreEqual(0f, car.SpeedMs, 0.5f, "stopped at the scene");
            }
            Assert.AreEqual(1f, ended.policeThreatAtEnd, 1e-3f, "the summary keeps the value of the catch");
        }

        [UnityTest]
        public IEnumerator PursuitCars_NeverJumpSideways_WhereLanesComeAndGo()
        {
            director.caughtAtFullThreat = false;
            player.speedMs = 18f;
            director.StartRun();
            float worst = 0f;
            float limit = police.pursuit.evadeLanesPerS * 4f + 1.5f;    // the fastest lane change on 4 m lanes, plus the road's own curvature
            yield return BikeTestRig.SimulateSeconds(60f, _ =>
            {
                for (int i = 0; i < police.PoolSize; i++)
                {
                    var car = police.GetVehicle(i);
                    if (car == null || !car.IsActive) continue;
                    var s = road.SampleAt(car.DistanceAlong);
                    if (s.Valid) worst = Mathf.Max(worst, Mathf.Abs(Vector3.Dot(car.Velocity, s.Right)));
                }
                return ended == null;
            });
            Assert.Greater(worst, 0f);
            Assert.Less(worst, limit, "m/s sideways");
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

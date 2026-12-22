using System.Collections;
using NoHesi.Core;
using NoHesi.Core.Traffic;
using NoHesi.Environment;
using NoHesi.Traffic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode.Traffic
{
    /// <summary>The proximity detectors against real vehicles: a close pass pays once, a touched one never, and only a real gap is a lane split.</summary>
    public class TrafficProximityPlayTests
    {
        GameObject roadGo, managerGo, playerGo, box;
        RoadNetwork road;
        TrafficManager manager;
        TrafficTestPlayer player;
        int nearMisses, laneSplits;
        NearMissInfo lastMiss;
        LaneSplitInfo lastSplit;

        [SetUp]
        public void SetUp()
        {
            GameServices.Clear();
            Physics.autoSimulation = true;
            nearMisses = laneSplits = 0;
            RunEvents.NearMiss += OnNearMiss;
            RunEvents.LaneSplit += OnLaneSplit;
            roadGo = new GameObject("RoadNetwork");
            road = roadGo.AddComponent<RoadNetwork>();
            road.autoTrackPlayer = false;
            road.SetPlan(new[] { RoadSegmentPlan.Straight(1500f, 3) });
            road.EnsureGenerated(1200f);
            playerGo = new GameObject("Player");
            player = playerGo.AddComponent<TrafficTestPlayer>();
            managerGo = new GameObject("TrafficManager");
            managerGo.SetActive(false);
            manager = managerGo.AddComponent<TrafficManager>();
            manager.spawnAutomatically = false;
            manager.prewarmVehicles = 4;
            manager.difficultyOverride = 0f;
            manager.brain.mistakeRateAtMin = 0f;
            managerGo.AddComponent<NearMissDetector>();
            managerGo.AddComponent<LaneSplitDetector>();
            managerGo.SetActive(true);
        }

        [TearDown]
        public void TearDown()
        {
            RunEvents.NearMiss -= OnNearMiss;
            RunEvents.LaneSplit -= OnLaneSplit;
            if (box != null) Object.Destroy(box);
            if (managerGo != null) Object.Destroy(managerGo);
            if (playerGo != null) Object.Destroy(playerGo);
            if (roadGo != null) Object.Destroy(roadGo);
            GameServices.Clear();
        }

        void OnNearMiss(NearMissInfo n) { nearMisses++; lastMiss = n; }
        void OnLaneSplit(LaneSplitInfo l) { laneSplits++; lastSplit = l; }

        void PlacePlayer(float distance, int lane, float rightOfLaneCentre, float speed)
        {
            var s = road.SampleAt(distance);
            player.ResetTo(s.LaneCenter(lane) + s.Right * rightOfLaneCentre, Quaternion.LookRotation(s.Forward, s.Up), speed);
        }

        [UnityTest]
        public IEnumerator AReportedPoliceCar_IsAVehicleToTheDrivers_ForOneStep_AndTheyMakeWayForItsSiren()
        {
            PlacePlayer(400f, 0, 0f, 0f);
            var car = manager.SpawnSpecific(VehicleArchetypeId.Sedan, 140f, 1, 25f);
            float police = 100f;
            for (int i = 0; i < 500; i++)
            {
                manager.ReportPoliceCar(new PoliceCarReport { DistanceAlong = police, SpeedMs = 25f, Lane = 1f, TargetLane = 1, LengthM = 4.9f, WidthM = 1.9f, BrakeMs2 = 9f, Siren = true });
                yield return new WaitForFixedUpdate();
                police += 25f * Time.fixedDeltaTime;
                if (i == 10) Assert.IsTrue(car.Brain.LaneCount == 3 && manager.Registry.Count == 3, "the car, the player and the police car");
            }
            Assert.AreEqual(1, car.Brain.YieldCount);
            Assert.AreEqual(2, car.Brain.Lane, "out of the way, to the right");
            yield return new WaitForFixedUpdate(); yield return new WaitForFixedUpdate();
            Assert.AreEqual(2, manager.Registry.Count, "no report, no police car");
        }

        [UnityTest]
        public IEnumerator AClosePassPaysOnceAndTheCarDoesNotSlamOnTheBrakes()
        {
            var car = manager.SpawnSpecific(VehicleArchetypeId.Sedan, 140f, 1, 25f);
            PlacePlayer(100f, 1, car.Archetype.HalfWidth + 0.35f + 0.3f, 45f);
            float slowest = car.SpeedMs;
            for (int i = 0; i < 400; i++) { yield return new WaitForFixedUpdate(); slowest = Mathf.Min(slowest, car.SpeedMs); }
            Assert.Greater(manager.PlayerDistance, car.DistanceAlong + 20f, "the player went past");
            Assert.AreEqual(1, nearMisses);
            Assert.AreEqual(0.3f, lastMiss.GapM, 0.05f);
            Assert.AreEqual(20f, lastMiss.ClosingSpeedMs, 1.5f);
            Assert.Greater(slowest, 24f, "at most a startle tap");
        }

        [UnityTest]
        public IEnumerator APassWithContactPaysNothing()
        {
            var car = manager.SpawnSpecific(VehicleArchetypeId.Sedan, 140f, 1, 25f);
            PlacePlayer(100f, 1, car.Archetype.HalfWidth + 0.35f + 0.3f, 45f);
            // A part of the bike keeps touching the car's side during the whole pass.
            box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.layer = Layers.Bike;
            box.transform.localScale = Vector3.one * 0.3f;
            var body = box.AddComponent<Rigidbody>();
            body.useGravity = false;
            for (int i = 0; i < 400; i++)
            {
                body.position = car.Body.position + car.Right * (car.Archetype.HalfWidth + 0.1f) + Vector3.up * 0.7f;
                yield return new WaitForFixedUpdate();
            }
            Assert.Greater(manager.PlayerDistance, car.DistanceAlong + 20f);
            Assert.Greater(car.LastPlayerContactTime, 0f, "contact seen");
            Assert.AreEqual(0, nearMisses);
        }

        [UnityTest]
        public IEnumerator RidingBetweenTwoCarsSideBySideIsALaneSplit()
        {
            manager.SpawnSpecific(VehicleArchetypeId.Sedan, 140f, 0, 25f);
            manager.SpawnSpecific(VehicleArchetypeId.Sedan, 140f, 1, 25f);
            PlacePlayer(100f, 0, 1.8f, 45f);
            for (int i = 0; i < 400; i++) yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, laneSplits);
            Assert.AreEqual(2, nearMisses, "both cars were passed within reach");
        }

        [UnityTest]
        public IEnumerator ALaneSplitInAWheelie_IsAsLongAsOneOnBothWheels()
        {
            var lengths = new float[2];
            for (int k = 0; k < 2; k++)
            {
                player.pitchDeg = k * 45f;
                float start = 100f + 500f * k;
                manager.SpawnSpecific(VehicleArchetypeId.Sedan, start + 40f, 0, 25f);
                manager.SpawnSpecific(VehicleArchetypeId.Sedan, start + 40f, 1, 25f);
                PlacePlayer(start, 0, 1.8f, 45f);
                for (int i = 0; i < 400; i++) yield return new WaitForFixedUpdate();
                Assert.AreEqual(k + 1, laneSplits);
                lengths[k] = lastSplit.LengthM;
            }
            Assert.AreEqual(lengths[0], lengths[1], 0.1f * lengths[0], "metres along the road, not along the pitched-up bike");
        }

        [UnityTest]
        public IEnumerator StaggeredCarsAreNotALaneSplit()
        {
            manager.SpawnSpecific(VehicleArchetypeId.Sedan, 140f, 0, 25f);
            manager.SpawnSpecific(VehicleArchetypeId.Sedan, 146f, 1, 25f);   // 1.2 m of road between the first one's nose and the second one's tail
            PlacePlayer(100f, 0, 1.8f, 45f);
            for (int i = 0; i < 400; i++) yield return new WaitForFixedUpdate();
            Assert.AreEqual(0, laneSplits);
        }
    }
}

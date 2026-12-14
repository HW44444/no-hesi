using System.Collections;
using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Core.Traffic;
using NoHesi.Environment;
using NoHesi.Traffic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode.Traffic
{
    /// <summary>
    /// Scenario 15: on a 3 -> 2 lane drop every vehicle spawned in the dropping lane has merged before the
    /// drop point and no two vehicles ever overlap (bumper gaps stay above 2 m).
    /// </summary>
    public class TrafficLaneDropPlayTests
    {
        const float TaperStartM = 420f;   // -150 start + 450 m straight + (300/2 - 60/2)
        const float PassedM = 480f;

        GameObject roadGo, managerGo, playerGo;
        RoadNetwork road;
        TrafficManager manager;
        TrafficTestPlayer player;
        readonly List<TrafficVehicle> droppers = new List<TrafficVehicle>();

        [SetUp]
        public void SetUp()
        {
            GameServices.Clear();
            Physics.autoSimulation = true;
            roadGo = new GameObject("RoadNetwork");
            road = roadGo.AddComponent<RoadNetwork>();
            road.autoTrackPlayer = false;
            road.SetPlan(new[]
            {
                RoadSegmentPlan.Straight(450f, 3),
                RoadSegmentPlan.LaneDrop(300f, 3, LaneSide.Right),
                RoadSegmentPlan.Straight(900f, 2)
            });
            road.EnsureGenerated(1400f);

            playerGo = new GameObject("Player");
            player = playerGo.AddComponent<TrafficTestPlayer>();
            var start = road.SampleAt(-100f);
            player.ResetTo(start.Center, Quaternion.LookRotation(start.Forward, start.Up), 22f);

            managerGo = new GameObject("TrafficManager");
            managerGo.SetActive(false);
            manager = managerGo.AddComponent<TrafficManager>();
            manager.spawnAutomatically = false;
            manager.prewarmVehicles = 8;
            manager.difficultyOverride = 0.3f;
            manager.oncomingEnabled = false;
            managerGo.SetActive(true);
        }

        [TearDown]
        public void TearDown()
        {
            droppers.Clear();
            if (managerGo != null) Object.Destroy(managerGo);
            if (playerGo != null) Object.Destroy(playerGo);
            if (roadGo != null) Object.Destroy(roadGo);
            GameServices.Clear();
        }

        [UnityTest]
        public IEnumerator VehiclesInDroppingLaneMergeBeforeTheDropAndNeverOverlap()
        {
            yield return null;
            Assert.AreEqual(3, road.SampleAt(400f).LaneCount, "three lanes before the taper");
            Assert.AreEqual(2, road.SampleAt(500f).LaneCount, "two lanes after the drop");

            for (int i = 0; i < 8; i++)
            {
                float d = 20f + i * 40f;
                var v = manager.SpawnSpecific(VehicleArchetypeId.Sedan, d, 2, 25f);
                Assert.IsNotNull(v, "sedan spawned at " + d);
                Assert.AreEqual(2, v.Brain.Lane);
                droppers.Add(v);
            }
            for (int i = 0; i < 5; i++) Assert.IsNotNull(manager.SpawnSpecific(VehicleArchetypeId.CompactCar, 10f + i * 55f, 1, 28f));
            for (int i = 0; i < 3; i++) Assert.IsNotNull(manager.SpawnSpecific(VehicleArchetypeId.SportsCar, 40f + i * 80f, 0, 34f));
            Assert.AreEqual(droppers.Count + 5 + 3, manager.ActiveCount);

            float dt = Time.fixedDeltaTime;
            int maxSteps = Mathf.CeilToInt(45f / dt);
            bool allPassed = false;
            for (int step = 0; step < maxSteps && !allPassed; step++)
            {
                yield return new WaitForFixedUpdate();
                allPassed = true;
                for (int i = 0; i < droppers.Count; i++)
                {
                    var v = droppers[i];
                    Assert.IsTrue(v.IsActive, "dropper " + i + " still active");
                    if (v.DistanceAlong >= TaperStartM)
                    {
                        Assert.LessOrEqual(v.Brain.Lane, 1, "dropper " + i + " left lane 2 before the taper at d=" + v.DistanceAlong.ToString("F0"));
                        Assert.LessOrEqual(v.Brain.TargetLane, 1, "dropper " + i + " not heading back into the ending lane");
                        Assert.AreNotEqual(TrafficState.Merging, v.Brain.State, "dropper " + i + " finished merging before the taper");
                    }
                    if (v.DistanceAlong < PassedM) allPassed = false;
                }
                AssertNoOverlap();
            }
            Assert.IsTrue(allPassed, "every dropper passed the drop within 45 s");
            for (int i = 0; i < droppers.Count; i++)
            {
                var s = road.SampleAt(droppers[i].DistanceAlong);
                Assert.AreEqual(2, s.LaneCount);
                float lateral = Vector3.Dot(droppers[i].Body.position - s.Center, s.Right);
                Assert.Less(Mathf.Abs(lateral), s.LaneWidth, "dropper " + i + " sits inside the two remaining lanes");
            }
        }

        void AssertNoOverlap()
        {
            var all = manager.Active;
            for (int i = 0; i < all.Count; i++)
            {
                var a = all[i];
                if (!a.IsActive) continue;
                for (int j = i + 1; j < all.Count; j++)
                {
                    var b = all[j];
                    if (!b.IsActive) continue;
                    Vector3 delta = b.Body.position - a.Body.position;
                    float longitudinal = Mathf.Abs(Vector3.Dot(delta, a.Forward));
                    float lateral = Mathf.Abs(Vector3.Dot(delta, a.Right));
                    float sideClearance = (a.Archetype.WidthM + b.Archetype.WidthM) * 0.5f + 0.2f;
                    if (lateral >= sideClearance) continue;
                    float gap = longitudinal - (a.Archetype.LengthM + b.Archetype.LengthM) * 0.5f;
                    Assert.Greater(gap, 2f, "vehicles " + a.Id + " and " + b.Id + " keep more than 2 m bumper gap (lateral " + lateral.ToString("F2") + " m)");
                }
            }
        }
    }
}

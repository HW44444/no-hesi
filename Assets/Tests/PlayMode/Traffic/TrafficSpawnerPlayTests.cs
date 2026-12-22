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
    /// <summary>The automatic spawner on an open highway: density, no vehicle appearing in view, no overlapping bodies.</summary>
    public class TrafficSpawnerPlayTests
    {
        GameObject roadGo, managerGo, playerGo;

        [TearDown]
        public void TearDown()
        {
            if (managerGo != null) Object.Destroy(managerGo);
            if (playerGo != null) Object.Destroy(playerGo);
            if (roadGo != null) Object.Destroy(roadGo);
            GameServices.Clear();
        }

        [UnityTest]
        public IEnumerator FillsTheRoadOnceAndThenOnlySpawnsOutOfView()
        {
            GameServices.Clear();
            Physics.autoSimulation = true;
            roadGo = new GameObject("RoadNetwork");
            var road = roadGo.AddComponent<RoadNetwork>();
            road.autoTrackPlayer = false;
            road.SetPlan(new[] { RoadSegmentPlan.Straight(600f, 3), RoadSegmentPlan.LaneDrop(300f, 3, LaneSide.Left), RoadSegmentPlan.Straight(2600f, 2) });
            road.EnsureGenerated(3000f);
            playerGo = new GameObject("Player");
            var player = playerGo.AddComponent<TrafficTestPlayer>();
            var start = road.SampleAt(120f);
            player.ResetTo(start.LaneCenter(1) + start.Right * (start.LaneWidth * 0.5f), Quaternion.LookRotation(start.Forward, start.Up), 45f);

            managerGo = new GameObject("TrafficManager");
            managerGo.SetActive(false);
            var manager = managerGo.AddComponent<TrafficManager>();
            manager.difficultyOverride = 0.5f;
            managerGo.SetActive(true);

            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            int ahead = 0;
            for (int i = 0; i < manager.Active.Count; i++) if (manager.Active[i].DistanceAlong > manager.PlayerDistance) ahead++;
            Assert.Greater(ahead, 8, "the road is populated from the first step");

            var known = new HashSet<int>();
            for (int i = 0; i < manager.Active.Count; i++) known.Add(manager.Active[i].Id);
            var now = new HashSet<int>();
            int spawned = 0;
            int steps = Mathf.CeilToInt(30f / Time.fixedDeltaTime);
            for (int step = 0; step < steps; step++)
            {
                yield return new WaitForFixedUpdate();
                now.Clear();
                var all = manager.Active;
                for (int i = 0; i < all.Count; i++)
                {
                    var v = all[i];
                    now.Add(v.Id);
                    float offset = v.DistanceAlong - manager.PlayerDistance;
                    if (!known.Contains(v.Id))
                    {
                        spawned++;
                        Assert.IsTrue(offset > manager.spawn.spawnAheadMaxM - 2f || offset < -manager.spawn.spawnBehindMinM + 2f, v.Archetype.Name + " appeared " + offset.ToString("F0") + " m from the player");
                    }
                    if (step % 5 == 0) for (int j = i + 1; j < all.Count; j++) AssertApart(v, all[j]);
                }
                var swap = known; known = now; now = swap;
            }
            Assert.Greater(spawned, 0, "replacements arrive");
            Assert.LessOrEqual(manager.BuiltCount, manager.maxVehicles);
        }

        static void AssertApart(TrafficVehicle a, TrafficVehicle b)
        {
            Vector3 delta = b.Body.position - a.Body.position;
            float gap = Mathf.Abs(Vector3.Dot(delta, a.Forward)) - (a.Archetype.LengthM + b.Archetype.LengthM) * 0.5f;
            float side = Mathf.Abs(Vector3.Dot(delta, a.Right)) - (a.Archetype.WidthM + b.Archetype.WidthM) * 0.5f;
            Assert.IsTrue(gap > 0f || side > 0f, a.Archetype.Name + " and " + b.Archetype.Name + " overlap at " + a.DistanceAlong.ToString("F0") + " m");
        }
    }
}

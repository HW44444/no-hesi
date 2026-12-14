using System.Collections;
using NoHesi.Core;
using NoHesi.Environment;
using NoHesi.Traffic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode.Traffic
{
    /// <summary>
    /// Design §9.2: oncoming traffic exists on city streets and boulevards only; a highway's other carriageway
    /// stays empty behind its median barrier. The manager tests the road archetype at the spawn point ahead.
    /// </summary>
    public class TrafficOncomingPlayTests
    {
        GameObject roadGo, managerGo, playerGo;
        RoadNetwork road;
        TrafficManager manager;
        TrafficTestPlayer player;

        void Build(RoadSegmentPlan[] plan, float generateTo)
        {
            GameServices.Clear();
            Physics.autoSimulation = true;
            roadGo = new GameObject("RoadNetwork");
            road = roadGo.AddComponent<RoadNetwork>();
            road.autoTrackPlayer = false;
            road.SetPlan(plan);
            road.EnsureGenerated(generateTo);

            playerGo = new GameObject("Player");
            player = playerGo.AddComponent<TrafficTestPlayer>();
            var start = road.SampleAt(-100f);
            player.ResetTo(start.Center, Quaternion.LookRotation(start.Forward, start.Up), 30f);

            managerGo = new GameObject("TrafficManager");
            managerGo.SetActive(false);
            manager = managerGo.AddComponent<TrafficManager>();
            manager.prewarmVehicles = 24;
            manager.difficultyOverride = 0.5f;
            manager.oncomingEnabled = true;
            manager.oncomingOnStreetsOnly = true;
            managerGo.SetActive(true);
        }

        [TearDown]
        public void TearDown()
        {
            if (managerGo != null) Object.Destroy(managerGo);
            if (playerGo != null) Object.Destroy(playerGo);
            if (roadGo != null) Object.Destroy(roadGo);
            GameServices.Clear();
        }

        int Oncoming(out TrafficVehicle first)
        {
            int n = 0;
            first = null;
            var active = manager.Active;
            for (int i = 0; i < active.Count; i++)
            {
                if (!active[i].IsOncoming) continue;
                if (first == null) first = active[i];
                n++;
            }
            return n;
        }

        [UnityTest]
        public IEnumerator NoOncomingTrafficOnTheHighway()
        {
            Build(new[] { RoadSegmentPlan.Straight(450f, 2), RoadSegmentPlan.Straight(1600f, 2) }, 1800f);
            yield return null;
            Assert.IsFalse(road.HasOncomingTrafficAt(400f));
            int steps = Mathf.CeilToInt(8f / Time.fixedDeltaTime);
            for (int i = 0; i < steps; i++)
            {
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(0, Oncoming(out _), "an oncoming vehicle spawned on the median-separated highway");
            }
            Assert.Greater(manager.ActiveCount, 3, "same-direction traffic still spawns");

            // The gate is what keeps the carriageway empty: without it the same road fills up.
            manager.oncomingOnStreetsOnly = false;
            bool any = false;
            for (int i = 0; i < steps && !any; i++)
            {
                yield return new WaitForFixedUpdate();
                any = Oncoming(out _) > 0;
            }
            Assert.IsTrue(any, "with the archetype gate off the oncoming carriageway is populated");
        }

        [UnityTest]
        public IEnumerator OncomingTrafficAppearsOnCityStreets()
        {
            Build(new[]
            {
                RoadSegmentPlan.Straight(450f, 2),                                        // −150 .. 300
                RoadSegmentPlan.Ramp(200f, 0.002f, 3f, 2),                                // 300 .. 500
                RoadSegmentPlan.Street(RoadSegmentKind.CityStreet, 400f, 0f, 2, 110f),    // 500 .. 900
                RoadSegmentPlan.Street(RoadSegmentKind.CityStreet, 400f, 0f, 2, 110f),    // 900 .. 1300
                RoadSegmentPlan.Ramp(200f, -0.002f, 3f, 2),                               // 1300 .. 1500
                RoadSegmentPlan.Straight(600f, 2)
            }, 2000f);
            yield return null;
            Assert.IsTrue(road.HasOncomingTrafficAt(700f));
            Assert.IsFalse(road.HasOncomingTrafficAt(100f));

            TrafficVehicle first = null;
            int steps = Mathf.CeilToInt(14f / Time.fixedDeltaTime);
            for (int i = 0; i < steps && first == null; i++)
            {
                yield return new WaitForFixedUpdate();
                Oncoming(out first);
            }
            Assert.IsNotNull(first, "oncoming traffic spawns once the spawn point ahead reaches the city street");
            Assert.That(first.DistanceAlong, Is.InRange(495f, 1300f), "spawned on the street, not on the highway or the ramp");
            Assert.IsTrue(first.IsOncoming);
            float before = first.DistanceAlong;
            for (int i = 0; i < 50; i++) yield return new WaitForFixedUpdate();
            if (first.IsActive && first.IsOncoming) Assert.Less(first.DistanceAlong, before, "it drives toward the player");
        }
    }
}

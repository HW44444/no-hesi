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
    /// <summary>Scenario 14: a forced lane change signals for at least 1.2 s before moving and ends in the neighbouring lane centre.</summary>
    public class TrafficLaneChangePlayTests
    {
        GameObject roadGo, vehicleRoot;
        RoadNetwork road;
        TrafficVehicle vehicle;

        [SetUp]
        public void SetUp()
        {
            GameServices.Clear();
            Physics.autoSimulation = true;
            roadGo = new GameObject("RoadNetwork");
            road = roadGo.AddComponent<RoadNetwork>();
            road.autoTrackPlayer = false;
            road.SetPlan(new[] { RoadSegmentPlan.Straight(1500f, 3) });
            road.EnsureGenerated(1200f);
            vehicleRoot = new GameObject("TrafficVehicles");
        }

        [TearDown]
        public void TearDown()
        {
            if (vehicle != null) Object.Destroy(vehicle.gameObject);
            if (vehicleRoot != null) Object.Destroy(vehicleRoot);
            if (roadGo != null) Object.Destroy(roadGo);
            GameServices.Clear();
        }

        [UnityTest]
        public IEnumerator ForcedLaneChangeSignalsBeforeMovingAndEndsInNeighbourLaneCentre()
        {
            yield return null;
            var settings = new BrainTuning().ToSettings();
            vehicle = TrafficVehicle.Create(VehicleCatalog.Get(VehicleArchetypeId.Sedan), vehicleRoot.transform, 1, settings, 0);
            vehicle.Spawn(50f, 1, 25f, 25f, 3, false, 777);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(1, vehicle.Brain.Lane, "spawned in the middle lane");
            Assert.IsTrue(vehicle.Brain.RequestLaneChange(0), "lane change accepted");

            float signalStart = -1f, moveStart = -1f;
            float t = 0f, dt = Time.fixedDeltaTime;
            bool arrived = false;
            float finalError = float.PositiveInfinity;
            for (int step = 0; step < 600 && !arrived; step++)
            {
                yield return new WaitForFixedUpdate();
                t += dt;
                var o = vehicle.LastOutput;
                if (signalStart < 0f && o.Signal == TrafficSignal.Left) signalStart = t;
                if (moveStart < 0f && o.LateralBlend > 0f)
                {
                    moveStart = t;
                    Assert.GreaterOrEqual(signalStart, 0f, "signal came on before the lateral move");
                    Assert.GreaterOrEqual(moveStart - signalStart, 1.2f - dt * 1.5f, "signalled at least 1.2 s before moving");
                }
                if (moveStart >= 0f)
                {
                    var s = road.SampleAt(vehicle.DistanceAlong);
                    Assert.IsTrue(s.Valid, "vehicle still on the generated road");
                    var target = s.LaneCenter(0);
                    finalError = Vector3.Distance(vehicle.Body.position, target);
                    if (!vehicle.Brain.IsChangingLane && vehicle.Brain.Lane == 0 && finalError < 0.35f) arrived = true;
                    Assert.LessOrEqual(t - moveStart, 4f + dt, "lane change finished within 4 s of starting to move");
                }
            }
            Assert.GreaterOrEqual(signalStart, 0f, "left signal observed");
            Assert.GreaterOrEqual(moveStart, 0f, "lateral motion observed");
            Assert.IsTrue(arrived, "ended within 0.35 m of the lane 0 centre (last error " + finalError.ToString("F2") + " m)");
            Assert.AreEqual(0, vehicle.Brain.Lane);
            Assert.AreEqual(TrafficSignal.None, vehicle.LastOutput.Signal, "signal cancelled after the change");
            Assert.Greater(vehicle.SpeedMs, 20f, "kept cruising speed through the change");
        }
    }
}

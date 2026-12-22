using System;
using NoHesi.Core;
using NoHesi.Core.Traffic;
using NUnit.Framework;

namespace NoHesi.Tests.Traffic
{
    /// <summary>
    /// Random dense mixed traffic over lane drops and gains: no two bodies may ever overlap. The seeds are scenes that
    /// once failed: two motorcycles taking the same lane line, a merger running off the end of its lane beside the
    /// vehicle that did not let it in, and a forced merge in front of a faster vehicle.
    /// </summary>
    public class TrafficOverlapTests
    {
        static readonly (int before, int after, bool left)[] Layouts =
        {
            (2, 2, false), (3, 3, false), (4, 4, false), (3, 2, false), (3, 2, true), (2, 1, false),
            (2, 1, true), (4, 3, false), (4, 3, true), (2, 3, false), (2, 3, true), (3, 4, true)
        };

        static TrafficSimHarness Scene(int seed)
        {
            var layout = Layouts[seed % Layouts.Length];
            var r = new Random(seed * 7919 + 13);
            float difficulty = (float)r.NextDouble();
            var sim = new TrafficSimHarness { LanesBefore = layout.before, LanesAfter = layout.after, DropOnLeft = layout.left, Difficulty = difficulty };
            if (layout.after != layout.before) { sim.DropTaperStart = 700f; sim.DropMidpoint = 730f; }
            var ids = (VehicleArchetypeId[])Enum.GetValues(typeof(VehicleArchetypeId));
            int s = seed * 31;
            for (int lane = 0; lane < layout.before; lane++)
            {
                float d = 600f - (float)r.NextDouble() * 40f, leaderSpeed = 0f, leaderLength = 0f;
                bool first = true;
                while (d > 0f)
                {
                    var id = ids[r.Next(ids.Length)];
                    var a = VehicleCatalog.Get(id);
                    float v = 14f + (float)r.NextDouble() * 20f;
                    // A fair start: one second behind the leader plus room to brake down to its speed.
                    if (!first) d -= (leaderLength + a.LengthM) * 0.5f + 4f + v + Math.Max(0f, (v * v - leaderSpeed * leaderSpeed) / (2f * a.ComfortBrakeMs2)) + (float)r.NextDouble() * 25f;
                    if (d <= 0f) break;
                    sim.Add(id, d, lane, v, ++s, v * (0.8f + 0.5f * (float)r.NextDouble()));
                    leaderSpeed = v; leaderLength = a.LengthM; first = false;
                }
            }
            return sim;
        }

        [TestCase(3624, 45f, TestName = "NoOverlap_TwoBikesTakeTheSameLine_2Lanes")]
        [TestCase(1371, 50f, TestName = "NoOverlap_FasterBikeJoinsTheLineBehindASlowerOne")]
        [TestCase(556, 10f, TestName = "NoOverlap_BikePullsOutInFrontOfAFasterOne")]
        [TestCase(1107, 20f, TestName = "NoOverlap_SemiNobodyLetsIn_3To2")]
        [TestCase(1805, 20f, TestName = "NoOverlap_PickupNobodyLetsIn_2To1")]
        [TestCase(339, 20f, TestName = "NoOverlap_ForcedMergeBesideAClosingTruck")]
        [TestCase(1384, 30f, TestName = "NoOverlap_ForcedMergeInFrontOfASemi_LeftDrop")]
        [TestCase(2837, 20f, TestName = "NoOverlap_ForcedMergeOfABikeInFrontOfASemi")]
        [TestCase(3102, 25f, TestName = "NoOverlap_FastFilteringBikeMovesInBehindSlowMergers")]
        [TestCase(3296, 20f, TestName = "NoOverlap_ForcedMergeOfASmartCar_4To3")]
        [TestCase(688, 80f, TestName = "NoOverlap_DriftingBikeClosingOnAFilteringOne")]
        [TestCase(1115, 60f, TestName = "NoOverlap_RandomScene_LeftGain")]
        [TestCase(1202, 60f, TestName = "NoOverlap_RandomScene_4Lanes")]
        public void NoTwoVehiclesOverlap(int seed, float seconds)
        {
            var sim = Scene(seed);
            int steps = (int)(seconds / 0.02f);
            for (int k = 0; k < steps; k++)
            {
                sim.Step(0.02f);
                if (sim.AnyCollision(out int a, out int b))
                    Assert.Fail($"{sim.Vehicles[a].Archetype.Name} {a} overlaps {sim.Vehicles[b].Archetype.Name} {b} at t={sim.Time:F1} s, d={sim.Vehicles[a].Distance:F0} m");
            }
            foreach (var v in sim.Vehicles) Assert.Greater(v.Speed, 1f, v.Archetype.Name + " " + v.Id + " got stuck");
        }
    }
}

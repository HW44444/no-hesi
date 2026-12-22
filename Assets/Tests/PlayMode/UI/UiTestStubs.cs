using System.Collections.Generic;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Tests.PlayMode.UI
{
    /// <summary>Player stand-in with scriptable telemetry so the HUD can be tested without the physics area.</summary>
    public sealed class HudTestPlayer : MonoBehaviour, IPlayerMotorcycle
    {
        public MotorcycleTelemetry telemetry;
        public BikeSpec spec = new BikeSpec();
        public bool crashed;

        public Transform Transform => transform;
        public Rigidbody Body => null;
        public MotorcycleTelemetry Telemetry => telemetry;
        public BikeSpec Spec => spec;
        public Vector3 Velocity => transform.forward * telemetry.SpeedMs;
        public bool IsCrashed => crashed;

        public void ResetTo(Vector3 position, Quaternion rotation, float speedMs)
        {
            transform.SetPositionAndRotation(position, rotation);
            telemetry.SpeedMs = speedMs;
        }
    }

    /// <summary>In-memory save (a new game) for menu tests; counts the writes.</summary>
    public sealed class MemorySaveService : ISaveService
    {
        public SaveData data = Economy.NewGame();
        public int saves;
        public SaveData Data => data;
        public void Save() { saves++; }
        public void Load() { }
        public void ResetAll() { data = Economy.NewGame(); }
    }

    /// <summary>Run clock stand-in (no RunDirector needed).</summary>
    public sealed class StubRunClock : IRunClock
    {
        public bool IsRunning { get; set; } = true;
        public float ElapsedS { get; set; }
        public float DistanceM { get; set; }
        public float MinimumSpeedMs { get; set; }
        public float PoliceThreat { get; set; }
        public float Difficulty01 { get; set; }
        public long RunMoney { get; set; }
    }
    /// <summary>
    /// Straight road along +z (distance along = world z) with scripted features, for the HUD's upcoming strip and
    /// minimap. Like the real network it reports a feature the player is inside at 0 m, and a lane drop's side
    /// only through a sample near the taper (<see cref="RoadSample.LaneDropsOnLeft"/> looks 150 m ahead).
    /// </summary>
    public sealed class StubRoad : IRoadNetwork
    {
        public struct Feature { public float Start, End; public string Kind; public float Magnitude; public bool DropsOnLeft; }

        public readonly List<Feature> features = new List<Feature>();
        public float sideLookaheadM = 150f;
        public int sampleAtCalls;

        public float GeneratedLength => 100000f;
        public void EnsureGenerated(float distanceAlong) { }
        public void ReleaseBefore(float distanceAlong) { }

        public RoadSample Sample(Vector3 worldPosition) => Make(worldPosition.z);
        public RoadSample SampleAt(float distanceAlong) { sampleAtCalls++; return Make(distanceAlong); }

        RoadSample Make(float along)
        {
            var s = new RoadSample
            {
                Valid = true, DistanceAlong = along, Center = new Vector3(0f, 0f, along), Forward = Vector3.forward, Right = Vector3.right,
                Up = Vector3.up, LaneWidth = 3.6f, LaneCount = 3, LaneCountAhead = 3,
            };
            for (int i = 0; i < features.Count; i++)
            {
                var f = features[i];
                if (f.Kind != "LaneDrop" || f.End < along || f.Start > along + sideLookaheadM) continue;
                s.LaneDropsOnLeft = f.DropsOnLeft;
                break;
            }
            return s;
        }

        public void GetUpcomingEvents(float distanceAlong, float lookaheadM, List<RoadEvent> results)
        {
            results.Clear();
            for (int i = 0; i < features.Count; i++)
            {
                var f = features[i];
                if (f.End <= distanceAlong || f.Start >= distanceAlong + lookaheadM) continue;
                results.Add(new RoadEvent { DistanceAheadM = Mathf.Max(0f, f.Start - distanceAlong), Kind = f.Kind, Magnitude = f.Magnitude });
            }
        }

        public void GetCenterline(float distanceAlong, float behindM, float aheadM, float stepM, List<Vector3> results)
        {
            results.Clear();
            for (float d = distanceAlong - behindM; d <= distanceAlong + aheadM; d += Mathf.Max(1f, stepM)) results.Add(new Vector3(0f, 0f, d));
        }
    }
}

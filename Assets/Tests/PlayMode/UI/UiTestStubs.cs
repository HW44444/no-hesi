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
}

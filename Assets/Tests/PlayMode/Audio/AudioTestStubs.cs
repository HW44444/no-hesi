using System.Collections.Generic;
using NoHesi.Audio;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Tests.PlayMode.Audio
{
    /// <summary>Scripted player stand-in: tests write the telemetry and velocity the audio components read.</summary>
    public sealed class AudioTestPlayer : MonoBehaviour, IPlayerMotorcycle
    {
        public MotorcycleTelemetry telemetry;
        public Vector3 velocity;
        public BikeSpec spec = new BikeSpec();
        public bool crashed;

        public Transform Transform => transform;
        public Rigidbody Body => null;
        public MotorcycleTelemetry Telemetry => telemetry;
        public BikeSpec Spec => spec;
        public Vector3 Velocity => velocity;
        public bool IsCrashed => crashed;

        public void ResetTo(Vector3 position, Quaternion rotation, float speedMs)
        {
            transform.SetPositionAndRotation(position, rotation);
            velocity = rotation * Vector3.forward * speedMs;
        }

        void Awake() { GameServices.Register<IPlayerMotorcycle>(this); }
        void OnDestroy() { if (ReferenceEquals(GameServices.Get<IPlayerMotorcycle>(), this)) GameServices.Unregister<IPlayerMotorcycle>(); }
    }

    /// <summary>Fake pursuit vehicle siren for PoliceAudio tests.</summary>
    public sealed class FakeSiren : MonoBehaviour, ISirenSource
    {
        public bool on = true;
        public float intensity = 0.5f;
        public bool SirenOn => on;
        public float Intensity => intensity;
        public Transform Transform => transform;
    }

    /// <summary>In-memory save service exposing a settings block for AudioSettingsApplier tests.</summary>
    public sealed class FakeSaveService : ISaveService
    {
        public SaveData data = new SaveData();
        public SaveData Data => data;
        public void Save() { }
        public void Load() { }
        public void ResetAll() { data = new SaveData(); }
    }

    /// <summary>Fixed weather for rain tests.</summary>
    public sealed class FakeWeather : IWeatherState
    {
        public float rain, wetness;
        public WeatherKind Kind => rain > 0f ? WeatherKind.Rain : WeatherKind.Clear;
        public float RainIntensity => rain;
        public float Wetness => wetness;
        public float VisorDroplets => rain;
        public float Visibility => 1f - 0.5f * rain;
        public float TimeOfDay01 => 0.5f;
        public bool IsNight => false;
        public float GripMultiplier => 1f - 0.3f * wetness;
        public SurfaceState SurfaceAt(Vector3 worldPosition) => new SurfaceState { Wetness = wetness };
    }

    /// <summary>Endless straight road that is a tunnel or not, for the tunnel acoustics.</summary>
    public sealed class FakeRoad : IRoadNetwork
    {
        public bool tunnel;
        public float GeneratedLength => 10000f;
        public RoadSample Sample(Vector3 worldPosition) => SampleAt(worldPosition.z);
        public RoadSample SampleAt(float distanceAlong) => new RoadSample
        {
            Valid = true, DistanceAlong = distanceAlong, Center = Vector3.forward * distanceAlong,
            Forward = Vector3.forward, Right = Vector3.right, Up = Vector3.up, LaneWidth = 3.6f, LaneCount = 3, LaneCountAhead = 3, InTunnel = tunnel,
        };
        public void EnsureGenerated(float distanceAlong) { }
        public void ReleaseBefore(float distanceAlong) { }
        public void GetUpcomingEvents(float distanceAlong, float lookaheadM, List<RoadEvent> results) { results.Clear(); }
        public void GetCenterline(float distanceAlong, float behindM, float aheadM, float stepM, List<Vector3> results) { results.Clear(); }
    }
}

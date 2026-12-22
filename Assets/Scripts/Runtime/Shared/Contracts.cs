using System.Collections.Generic;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Produces the player's intent each frame. Implemented by LegacyInputSource (keyboard/gamepad) and by test drivers.
    /// <para>
    /// One-shot buttons (ShiftUp, ShiftDown, CameraToggle, WheelieAssistToggle, Pause, Restart, UnitsToggle) are
    /// latched by the source when pressed and stay set until one <see cref="Read"/> delivers them.
    /// </para>
    /// </summary>
    public interface IRiderInputSource
    {
        /// <summary>
        /// The latest input without consuming anything: axes, hold buttons and the one-shot buttons that are still
        /// waiting for a Read. A one-shot can show here for several frames, so callers that act on it detect the
        /// rising edge themselves (RunDirector for Pause / Restart, HUD and camera when no bike is consuming).
        /// </summary>
        RiderInput Current { get; }
        /// <summary>
        /// Returns the input and consumes the one-shot buttons, so exactly one Read sees each press. The motorcycle
        /// controller calls it once per physics step and republishes the result as its LastInput for the systems
        /// that follow it in the step. While the game is paused no physics step runs, so whoever owns the pause
        /// (RunDirector, or the PauseMenuController without a director) calls Read from Update instead. Nobody else
        /// should call it: a second reader would swallow presses meant for the bike.
        /// </summary>
        RiderInput Read();
    }

    /// <summary>One sample of the road at a world position or distance. Everything is in world space.</summary>
    public struct RoadSample
    {
        public bool Valid;
        public float DistanceAlong;      // metres from the start of the road network
        public Vector3 Center;           // road centreline point at that distance (centre of the player's travel direction carriageway)
        public Vector3 Forward;          // unit tangent in the direction of travel
        public Vector3 Right;            // unit right vector (horizontal)
        public Vector3 Up;               // road normal
        public float LaneWidth;          // metres
        public int LaneCount;            // lanes in the direction of travel at this point (1..4)
        public int NearestLane;          // 0 = leftmost lane
        public float LateralOffset;      // signed metres from carriageway centre (+ = right)
        public float Curvature;          // 1/m, + = turning right
        public float GradeDeg;           // slope, + = uphill
        public SurfaceState Surface;
        public bool InTunnel;
        public bool OnBridge;
        public int SegmentIndex;
        public int LaneCountAhead;       // lanes 150 m ahead (so AI can anticipate reductions)
        public bool LaneDropsOnLeft;     // which side the upcoming reduction removes

        /// <summary>World position of the centre of a lane at this sample.</summary>
        public Vector3 LaneCenter(int lane)
        {
            lane = Mathf.Clamp(lane, 0, Mathf.Max(0, LaneCount - 1));
            float offset = (lane - (LaneCount - 1) * 0.5f) * LaneWidth;
            return Center + Right * offset;
        }
    }

    /// <summary>Upcoming road feature for the HUD "next turn" indicator and minimap.</summary>
    public struct RoadEvent
    {
        public float DistanceAheadM;
        public string Kind;          // "LeftCurve", "RightCurve", "LaneDrop", "Tunnel", "Bridge", "Overpass"
        public float Magnitude;      // curvature or lanes removed
    }

    /// <summary>Procedural road network that the traffic, police, camera and HUD query.</summary>
    public interface IRoadNetwork
    {
        /// <summary>Samples the road nearest to a world position.</summary>
        RoadSample Sample(Vector3 worldPosition);
        /// <summary>Samples the road at a distance along the network.</summary>
        RoadSample SampleAt(float distanceAlong);
        /// <summary>Length of road currently generated ahead of the furthest requested distance.</summary>
        float GeneratedLength { get; }
        /// <summary>Guarantees road exists up to this distance (streaming). Called by the player tracker.</summary>
        void EnsureGenerated(float distanceAlong);
        /// <summary>Releases road more than this far behind.</summary>
        void ReleaseBefore(float distanceAlong);
        /// <summary>Upcoming features within lookahead metres from distanceAlong.</summary>
        void GetUpcomingEvents(float distanceAlong, float lookaheadM, List<RoadEvent> results);
        /// <summary>Points for the minimap, sampled every stepM from -behindM to +aheadM around distanceAlong.</summary>
        void GetCenterline(float distanceAlong, float behindM, float aheadM, float stepM, List<Vector3> results);
    }

    public enum WeatherKind { Clear, Overcast, Rain }
    public enum TimeOfDayPreset { Day, Sunset, Night, Sunrise }

    /// <summary>Current weather and surface conditions as seen by physics, audio, VFX and HUD.</summary>
    public interface IWeatherState
    {
        WeatherKind Kind { get; }
        float RainIntensity { get; }       // 0..1 effective (base weather × player-speed scaling)
        float Wetness { get; }             // 0..1 road wetness (lags rain)
        float VisorDroplets { get; }       // 0..1
        float Visibility { get; }          // 0..1 (1 = clear)
        float TimeOfDay01 { get; }         // 0 = midnight, 0.5 = noon
        bool IsNight { get; }
        /// <summary>Grip multiplier for the tyre model at the player's position (includes wetness).</summary>
        float GripMultiplier { get; }
        SurfaceState SurfaceAt(Vector3 worldPosition);
    }

    /// <summary>The player's bike as seen by other systems.</summary>
    public interface IPlayerMotorcycle
    {
        Transform Transform { get; }
        Rigidbody Body { get; }
        MotorcycleTelemetry Telemetry { get; }
        BikeSpec Spec { get; }
        Vector3 Velocity { get; }
        bool IsCrashed { get; }
        /// <summary>Resets the bike upright at a pose with a given forward speed (used by tests and run start).</summary>
        void ResetTo(Vector3 position, Quaternion rotation, float speedMs);
    }

    /// <summary>Run-level clock and distance; implemented by the RunDirector.</summary>
    public interface IRunClock
    {
        bool IsRunning { get; }
        float ElapsedS { get; }
        float DistanceM { get; }
        float MinimumSpeedMs { get; }
        float PoliceThreat { get; }   // 0..1
        float Difficulty01 { get; }   // 0..1 overall difficulty ramp
        long RunMoney { get; }
    }

    /// <summary>Persistence facade implemented by the SaveSystem.</summary>
    public interface ISaveService
    {
        SaveData Data { get; }
        void Save();
        void Load();
        void ResetAll();
    }
}

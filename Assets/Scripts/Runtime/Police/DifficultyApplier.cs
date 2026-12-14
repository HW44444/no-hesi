using System;
using NoHesi.Core.Police;
using UnityEngine;

namespace NoHesi.Police
{
    /// <summary>
    /// Publishes the difficulty ramp's derived parameters (<see cref="DifficultyOutputs"/>) for anything that
    /// wants them and pushes them into other areas' settings where they expose any. Findings at the time of
    /// writing: TrafficManager, RoadNetwork and WeatherSystem all read IRunClock.Difficulty01 themselves and
    /// derive density, speed variation, headways, mistake rates, lane-drop frequency, curvature and rain
    /// probability from it with the design §11 tables; none of them exposes a runtime-settable multiplier
    /// (their policies are built once from Inspector tuning). The ramp therefore reaches them through
    /// IRunClock.Difficulty01, which the RunDirector serves from the same DifficultyRamp, and this component
    /// exposes the derived values for the HUD, debugging and any later consumer.
    /// </summary>
    [DefaultExecutionOrder(-60)]
    [DisallowMultipleComponent]
    public sealed class DifficultyApplier : MonoBehaviour
    {
        [Tooltip("Used only when no RunDirector is present (derives the outputs from IRunClock.Difficulty01).")] public DifficultyTuning fallbackTuning = new DifficultyTuning();
        [Tooltip("Changed is raised when the difficulty moved by more than this since the last event.")] public float changeThreshold = 0.01f;
        [Tooltip("Log the outputs each time Changed fires (debug).")] public bool logChanges = false;

        DifficultyOutputs outputs;
        DifficultySettings fallback;
        float lastRaised = -1f;
        RunDirector director;

        /// <summary>Current derived parameters.</summary>
        public DifficultyOutputs Outputs => outputs;
        public float Difficulty01 => outputs.Difficulty01;
        /// <summary>Raised when the difficulty moved by more than changeThreshold.</summary>
        public event Action<DifficultyOutputs> Changed;

        void Awake()
        {
            fallback = fallbackTuning.ToSettings(1f);
            DifficultyRamp.Derive(fallback, 0f, ref outputs);
            GameServices.Register<DifficultyApplier>(this);
        }

        void Start()
        {
            director = GameServices.Get<RunDirector>();
        }

        void OnDestroy()
        {
            if (ReferenceEquals(GameServices.Get<DifficultyApplier>(), this)) GameServices.Unregister<DifficultyApplier>();
        }

        void FixedUpdate()
        {
            if (director == null) director = GameServices.Get<RunDirector>();
            if (director != null) outputs = director.Ramp.Outputs;
            else
            {
                float d = GameServices.TryGet<IRunClock>(out var run) ? Mathf.Clamp01(run.Difficulty01) : 0f;
                DifficultyRamp.Derive(fallback, d, ref outputs);
            }
            if (lastRaised < 0f || Mathf.Abs(outputs.Difficulty01 - lastRaised) > changeThreshold)
            {
                lastRaised = outputs.Difficulty01;
                Changed?.Invoke(outputs);
                if (logChanges) Debug.Log($"[Difficulty] {outputs.Difficulty01:0.000} density {outputs.TrafficDensityPerKmPerLane:0.0}/km/lane drops {outputs.LaneDropsPerKm:0.00}/km headway {outputs.HeadwayScale:0.00} σ {outputs.SpeedVariation:0.00} vmin ×{outputs.MinSpeedMultiplier:0.00}");
            }
        }
    }
}

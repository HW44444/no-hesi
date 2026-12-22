using System;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Publishes the camera's motion-blur intensity as a static value (<see cref="Current"/>) that the
    /// Scenes area's MotionBlurVolumeBinder copies into a URP Volume motion-blur override, and provides the cheap fallback: when the
    /// settings disable motion blur (or the Low tier is active) a camera-space speed-line particle effect
    /// streams past the camera at very high speeds instead. The emitter is a child of the camera in local
    /// simulation space so the lines are always framed. Allocation-free after Awake.
    /// </summary>
    [DefaultExecutionOrder(305)]
    public sealed class MotionBlurDriver : MonoBehaviour
    {
        [Header("Speed lines (fallback when blur is disabled)")]
        [Tooltip("Emit camera-space speed lines when the post-process blur is disabled in the settings.")] public bool speedLinesFallback = true;
        [Tooltip("Also emit speed lines when blur is enabled (for a stronger sense of speed on all tiers).")] public bool speedLinesAlways = false;
        [Tooltip("Speed at which the lines start (m/s). 55 = 198 km/h.")] public float speedLinesStartMs = 55f;
        [Tooltip("Speed at which the emission is at its maximum (m/s).")] public float speedLinesFullMs = 85f;
        [Tooltip("Particles per second at full speed.")] public float maxEmission = 350f;
        [Tooltip("Line travel speed towards the camera (m/s, camera space).")] public float lineSpeedMs = 70f;
        [Tooltip("Line lifetime (s).")] public float lineLifetimeS = 0.3f;
        [Tooltip("Line thickness (m).")] public float lineWidthM = 0.025f;
        [Tooltip("Stretched-billboard velocity scale (longer lines at higher values).")] public float lineStretch = 0.06f;
        [Tooltip("Spawn box centre ahead of the camera (m).")] public float spawnDistanceM = 14f;
        [Tooltip("Spawn box size (m): width, height, depth.")] public Vector3 spawnBoxM = new Vector3(16f, 9f, 8f);
        [Tooltip("Colour of the lines (alpha = intensity).")] public Color lineColor = new Color(1f, 1f, 1f, 0.22f);
        [Tooltip("Scale of the emission in third person (lines read as debris near the lens; keep it lower).")] [Range(0f, 1f)] public float thirdPersonEmissionScale = 0.5f;

        /// <summary>Motion-blur intensity 0..1 the URP Volume override should use this frame.</summary>
        public static float Current { get; private set; }
        /// <summary>Whether the settings allow the post-process blur at all (false → the fallback speed lines run).</summary>
        public static bool BlurEnabled { get; private set; } = true;
        /// <summary>Raised when Current changes by more than a hair.</summary>
        public static event Action<float> Changed;

        /// <summary>Called by RiderCamera every frame; may also be called by anything else that owns the camera.</summary>
        public static void Report(float intensity, bool enabled)
        {
            intensity = Mathf.Clamp01(intensity);
            BlurEnabled = enabled;
            if (Mathf.Abs(intensity - Current) > 0.002f)
            {
                Current = intensity;
                Changed?.Invoke(intensity);
            }
            else Current = intensity;
        }

        public ParticleSystem SpeedLines { get; private set; }
        public float EmissionRate { get; private set; }

        RiderCamera rider;
        ParticleSystem.EmissionModule emission;
        Material lineMaterial;
        bool emitting;

        void Awake()
        {
            rider = GetComponent<RiderCamera>();
            BuildSpeedLines();
        }

        void OnDestroy()
        {
            // The RiderCamera on this object is usually destroyed first and has already cleared Current.
            var current = RiderCamera.Current;
            if (current == null || current == rider) Report(0f, BlurEnabled);
            if (lineMaterial != null) Destroy(lineMaterial);
        }

        void BuildSpeedLines()
        {
            var go = new GameObject("SpeedLines");
            go.layer = Layers.Default;
            go.transform.SetParent(transform, false);
            SpeedLines = go.AddComponent<ParticleSystem>();
            SpeedLines.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = SpeedLines.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.loop = true;
            main.playOnAwake = false;
            main.startLifetime = lineLifetimeS;
            main.startSpeed = 0f;
            main.startSize = lineWidthM;
            main.startColor = lineColor;
            main.maxParticles = Mathf.CeilToInt(maxEmission * lineLifetimeS) + 16;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.gravityModifier = 0f;

            emission = SpeedLines.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;

            var shape = SpeedLines.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.position = new Vector3(0f, 0f, spawnDistanceM);
            shape.scale = spawnBoxM;

            var vel = SpeedLines.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.Local;
            vel.x = 0f; vel.y = 0f; vel.z = -Mathf.Abs(lineSpeedMs);

            var col = SpeedLines.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = lineStretch;
            r.lengthScale = 1.5f;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            lineMaterial = CameraMaterials.Particle(lineColor);
            r.sharedMaterial = lineMaterial;
        }

        void LateUpdate()
        {
            float speed = rider != null ? rider.CurrentSpeedMs : (GameServices.Player != null ? GameServices.Player.Velocity.magnitude : 0f);
            bool crashView = rider != null && rider.IsCrashView;
            bool wantLines = !crashView && (speedLinesAlways || (speedLinesFallback && !BlurEnabled));
            float t = wantLines ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(speedLinesStartMs, speedLinesFullMs, speed)) : 0f;
            float scale = rider != null && rider.Mode == Core.CameraMode.ThirdPerson ? thirdPersonEmissionScale : 1f;
            EmissionRate = maxEmission * t * scale;
            emission.rateOverTime = EmissionRate;
            bool shouldEmit = EmissionRate > 0.5f;
            if (shouldEmit && !emitting) { SpeedLines.Play(true); emitting = true; }
            else if (!shouldEmit && emitting) { SpeedLines.Stop(true, ParticleSystemStopBehavior.StopEmitting); emitting = false; }
        }
    }
}

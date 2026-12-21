using System;
using System.Collections;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Tests.PlayMode
{
    /// <summary>
    /// Shared helpers for PlayMode physics tests: flat ground, a bike with scripted input, a fixed-step
    /// simulation coroutine and a stub weather service. Other areas' PlayMode tests reuse this.
    /// Lean sign reminder: Quaternion.Euler(0, 0, -deg) leans the bike to the RIGHT (telemetry +).
    /// </summary>
    public static class BikeTestRig
    {
        public const float FixedStep = 0.01f;

        /// <summary>Flat ground centred on the origin, top surface at y = 0, layer Road.</summary>
        public static GameObject CreateFlatGround(float size = 600f)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "TestGround";
            go.layer = Layers.Road;
            try { go.tag = Tags.Road; } catch (UnityException) { }
            go.transform.position = new Vector3(0f, -0.5f, 0f);
            go.transform.localScale = new Vector3(size, 1f, size);
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null) mr.sharedMaterial = PrimitiveFactory.Lit(new Color(0.25f, 0.25f, 0.27f));
            return go;
        }

        /// <summary>Builds a bike at a position, upright and at rest, with no visuals by default (faster tests).</summary>
        public static MotorcycleController CreateBike(BikeSpec spec, Vector3 position, bool withVisuals = false)
        {
            Time.fixedDeltaTime = FixedStep;
            var controller = MotorcycleBuilder.Build(spec ?? new BikeSpec(), null, withVisuals);
            controller.drawGizmos = false;
            controller.ResetTo(position, Quaternion.identity, 0f);
            return controller;
        }

        /// <summary>Attaches a scripted input source and returns it; set its Next field to drive the bike.</summary>
        public static ScriptedInputSource AttachScriptedInput(MotorcycleController controller)
        {
            var src = new ScriptedInputSource();
            controller.SetInputSource(src);
            return src;
        }

        /// <summary>Runs the physics for a number of seconds (one WaitForFixedUpdate per step).</summary>
        public static IEnumerator SimulateSeconds(float seconds)
        {
            int steps = Mathf.CeilToInt(seconds / Time.fixedDeltaTime);
            for (int i = 0; i < steps; i++) yield return new WaitForFixedUpdate();
        }

        /// <summary>Runs the physics for a number of seconds, calling 'perStep' after every step with the elapsed time.
        /// The callback may return false to stop early.</summary>
        public static IEnumerator SimulateSeconds(float seconds, Func<float, bool> perStep)
        {
            int steps = Mathf.CeilToInt(seconds / Time.fixedDeltaTime);
            for (int i = 0; i < steps; i++)
            {
                yield return new WaitForFixedUpdate();
                if (perStep != null && !perStep((i + 1) * Time.fixedDeltaTime)) yield break;
            }
        }

        /// <summary>Steer-into-the-fall balance reflex for scripted riders (LeanModel.BalanceSteer): active at walking pace,
        /// where the bars push the bike upright in expert mode, and faded out above it, where the same steer would be a lean
        /// command (positive feedback) and the lean controller holds the bike upright with the bars centred.</summary>
        public static float BalanceSteer(MotorcycleTelemetry t, float angleGain = 0.08f, float rateGain = 0.02f)
            => LeanModel.BalanceSteer(t.LeanDeg, t.LeanRateDegS, t.SpeedMs, angleGain, rateGain);

        /// <summary>Throttle to hold a target speed (proportional, biased to overcome drag).</summary>
        public static float HoldSpeedThrottle(float targetMs, float speedMs, float gain = 0.25f, float bias = 0.12f)
            => Mathf.Clamp01(bias + gain * (targetMs - speedMs));

        public static void Destroy(params UnityEngine.Object[] objects)
        {
            foreach (var o in objects) if (o != null) UnityEngine.Object.Destroy(o);
        }

        /// <summary>Stub weather for traction tests. Register with GameServices.Register&lt;IWeatherState&gt;(stub).</summary>
        public sealed class TestWeather : IWeatherState
        {
            public WeatherKind Kind { get; set; } = WeatherKind.Clear;
            public float RainIntensity { get; set; }
            public float Wetness { get; set; }
            public float VisorDroplets { get; set; }
            public float Visibility { get; set; } = 1f;
            public float TimeOfDay01 { get; set; } = 0.5f;
            public bool IsNight { get; set; }
            public float GripMultiplier { get; set; } = 1f;
            public SurfaceType Surface { get; set; } = SurfaceType.Asphalt;
            /// <summary>Grip of the surface itself (paint, metal plate, ice) relative to dry asphalt. The sample's
            /// GripMultiplier is this × the weather multiplier, the way the real SurfaceProvider builds it.</summary>
            public float SurfaceTypeGrip { get; set; } = 1f;
            /// <summary>How wet the surface under the bike is relative to the weather (1 = open road, 0.35 = a tunnel deck).
            /// The sample's wetness and the weather part of its grip are scaled with it, as SurfaceProvider does.</summary>
            public float LocalWetnessScale { get; set; } = 1f;

            public SurfaceState SurfaceAt(Vector3 worldPosition) => new SurfaceState
            {
                Type = Surface,
                Wetness = Wetness * LocalWetnessScale,
                GripMultiplier = Mathf.Lerp(1f, GripMultiplier, LocalWetnessScale) * SurfaceTypeGrip,
                Roughness = 0.1f,
            };

            public static TestWeather Dry() => new TestWeather();
            /// <summary>Dry weather on a slippery surface: the lean limit stays where it is, the tyres have 'surfaceGrip' of their dry grip.</summary>
            public static TestWeather Slick(float surfaceGrip) => new TestWeather { SurfaceTypeGrip = surfaceGrip };
            public static TestWeather Wet(float gripMultiplier = 0.5f) => new TestWeather { Kind = WeatherKind.Rain, RainIntensity = 1f, Wetness = 1f, GripMultiplier = gripMultiplier, VisorDroplets = 0.5f, Visibility = 0.6f };
        }
    }
}

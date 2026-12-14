using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Scenes
{
    /// <summary>
    /// Constant weather state the ScenarioRunner registers in place of the live WeatherSystem while a wet scenario
    /// runs: the tyre model reads GameServices.Weather every physics step, so the swap takes effect on the next
    /// step and the road is "fully wet" immediately instead of after the WeatherSystem's wetting time constant.
    /// </summary>
    public sealed class ScenarioWeather : IWeatherState
    {
        public WeatherKind Kind { get; set; } = WeatherKind.Rain;
        public float RainIntensity { get; set; } = 1f;
        public float Wetness { get; set; } = 1f;
        public float VisorDroplets { get; set; } = 0.5f;
        public float Visibility { get; set; } = 0.6f;
        public float TimeOfDay01 { get; set; } = 0.5f;
        public bool IsNight { get; set; }
        public float GripMultiplier { get; set; } = 0.62f;
        public SurfaceType Surface { get; set; } = SurfaceType.Asphalt;
        public float Roughness { get; set; } = 0.1f;

        public SurfaceState SurfaceAt(Vector3 worldPosition) => new SurfaceState
        {
            Type = Surface,
            Wetness = Wetness,
            GripMultiplier = GripMultiplier,
            Roughness = Roughness
        };

        /// <summary>Fully wet asphalt with the design's wet grip floor (0.62 of dry).</summary>
        public static ScenarioWeather Wet(float gripMultiplier = 0.62f, float wetness = 1f)
            => new ScenarioWeather { Kind = WeatherKind.Rain, RainIntensity = 1f, Wetness = Mathf.Clamp01(wetness), GripMultiplier = Mathf.Clamp(gripMultiplier, 0.05f, 1f) };
    }
}

using System.Collections;
using NoHesi.Core;
using NoHesi.Environment;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode.Environment
{
    /// <summary>Weather, rain effects and city dressing running in a scene with a stub player.</summary>
    public class WeatherPlayTests
    {
        GameObject weatherGo, playerGo, roadGo, rainGo, cityGo;
        WeatherSystem weather;
        TestPlayerStub player;

        [SetUp]
        public void SetUp()
        {
            GameServices.Clear();
            playerGo = new GameObject("Player");
            player = playerGo.AddComponent<TestPlayerStub>();
            weatherGo = new GameObject("Weather");
            weather = weatherGo.AddComponent<WeatherSystem>();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in new[] { cityGo, rainGo, roadGo, weatherGo, playerGo }) if (go != null) Object.Destroy(go);
            GameServices.Clear();
        }

        [UnityTest]
        public IEnumerator RainIntensityIncreasesWithPlayerSpeed()
        {
            weather.autoWeather = false;
            weather.continuousTime = false;
            weather.initialWeather = WeatherKind.Rain;
            weather.initialRainStrength = 0.4f;
            weather.ApplyModelSettings();
            weather.SetWeather(WeatherKind.Rain, 0.4f, true);
            Assert.IsTrue(ReferenceEquals(GameServices.Weather, weather), "registered as IWeatherState");

            player.velocity = Vector3.zero;
            for (int i = 0; i < 5; i++) yield return new WaitForFixedUpdate();
            float atRest = weather.RainIntensity;
            Assert.AreEqual(0.4f, atRest, 0.02f, "factor 1 at rest");

            player.velocity = Vector3.forward * 30f;
            for (int i = 0; i < 5; i++) yield return new WaitForFixedUpdate();
            float slow = weather.RainIntensity;
            Assert.Greater(slow, atRest);

            player.velocity = Vector3.forward * 80f;
            for (int i = 0; i < 5; i++) yield return new WaitForFixedUpdate();
            float fast = weather.RainIntensity;
            Assert.Greater(fast, slow);
            Assert.AreEqual(1f, fast, 0.02f, "0.4 × 2.5 clamps to 1");
            Assert.Greater(weather.VisorDroplets, 0.9f);
            Assert.Less(weather.Visibility, 0.5f);
            Assert.AreEqual(WeatherKind.Rain, weather.Kind);
            Assert.That(weather.GripMultiplier, Is.InRange(0.62f, 1f));

            // Wetness rises over time while it rains, independent of speed.
            float w0 = weather.Wetness;
            for (int i = 0; i < 200; i++) yield return new WaitForFixedUpdate();
            Assert.Greater(weather.Wetness, w0 - 1e-4f);
        }

        [UnityTest]
        public IEnumerator TimeOfDayPresetsDriveLightsAndFog()
        {
            weather.autoWeather = false;
            weather.ApplyModelSettings();
            weather.SetPreset(TimeOfDayPreset.Day);
            yield return null;
            Assert.IsFalse(weather.IsNight);
            Assert.AreEqual(0.5f, weather.TimeOfDay01, 1e-3f);
            Assert.IsTrue(weather.SunLight.enabled);
            Assert.Greater(weather.SunLight.intensity, 1f);
            Assert.IsTrue(RenderSettings.fog);
            Assert.AreEqual(FogMode.Linear, RenderSettings.fogMode);
            Assert.Greater(RenderSettings.fogEndDistance, 900f);
            float dayFog = RenderSettings.fogEndDistance;
            Color dayBackground = weather.BackgroundColor;

            weather.SetPreset(TimeOfDayPreset.Night);
            yield return null;
            Assert.IsTrue(weather.IsNight);
            Assert.IsFalse(weather.SunLight.enabled, "sun off at night");
            Assert.IsTrue(weather.MoonLight.enabled);
            Assert.Less(RenderSettings.fogEndDistance, dayFog);
            Assert.Less(weather.BackgroundColor.grayscale, dayBackground.grayscale);
            Assert.Greater(weather.NeonFactor, 0.99f);

            weather.SetPreset(TimeOfDayPreset.Sunset);
            yield return null;
            Assert.AreEqual(DayState.Sunset, weather.DayState);
            Assert.IsFalse(weather.IsNight);

            // Continuous progression moves the clock.
            weather.continuousTime = true;
            weather.minutesPerDay = 1f;
            weather.ApplyModelSettings();
            float t0 = weather.TimeOfDay01;
            for (int i = 0; i < 30; i++) yield return null;
            Assert.AreNotEqual(t0, weather.TimeOfDay01);
        }

        [UnityTest]
        public IEnumerator RainEffectsFollowThePlayerAndScaleEmission()
        {
            weather.autoWeather = false;
            weather.continuousTime = false;
            weather.ApplyModelSettings();
            weather.SetWeather(WeatherKind.Clear, 0f, true);
            rainGo = new GameObject("RainEffects");
            var fx = rainGo.AddComponent<RainEffects>();
            player.ResetTo(new Vector3(5f, 0f, 40f), Quaternion.identity, 0f);
            yield return null;
            yield return null;
            Assert.IsNotNull(fx.RainSystem);
            Assert.AreEqual(0f, fx.RainRate, 1e-3f, "no rain when clear");
            Assert.AreEqual(0f, fx.SprayRate, 1e-3f);

            weather.SetWeather(WeatherKind.Rain, 1f, true);
            player.velocity = Vector3.forward * 40f;
            for (int i = 0; i < 3; i++) yield return new WaitForFixedUpdate();
            yield return null;
            Assert.Greater(fx.RainRate, 100f, "rain emission scales with intensity");
            Assert.Greater(fx.SprayRate, 10f, "spray scales with speed × wetness");
            var expected = player.transform.position + player.velocity * fx.leadSeconds;
            Assert.Less((fx.RainSystem.transform.position - expected).magnitude, player.velocity.magnitude * 0.1f + 1f, "rain volume follows the player");
            Assert.AreEqual(ParticleSystemRenderMode.Stretch, fx.RainSystem.GetComponent<ParticleSystemRenderer>().renderMode);

            // Static vehicle spray helper hands out pooled emitters and releases stale ones.
            var wheelGo = new GameObject("TrafficWheel");
            try
            {
                RainEffects.VehicleSpray(wheelGo.transform, 30f);
                Assert.AreEqual(1, RainEffects.ActiveVehicleSprays);
                RainEffects.VehicleSpray(wheelGo.transform, 30f);
                Assert.AreEqual(1, RainEffects.ActiveVehicleSprays, "same wheel reuses its emitter");
                Assert.AreEqual(1, wheelGo.transform.childCount);
                float until = Time.time + fx.vehicleSprayTimeoutS + 0.3f;
                while (Time.time < until) yield return null;
                Assert.AreEqual(0, RainEffects.ActiveVehicleSprays, "released after the timeout");
                Assert.AreEqual(0, wheelGo.transform.childCount);
            }
            finally
            {
                Object.Destroy(wheelGo);
            }
        }

        [UnityTest]
        public IEnumerator CityDressesBuiltSegmentsAndStreamsWithTheRoad()
        {
            roadGo = new GameObject("Road");
            var road = roadGo.AddComponent<RoadNetwork>();
            cityGo = new GameObject("City");
            var city = cityGo.AddComponent<CityGenerator>();
            weather.autoWeather = false;
            weather.continuousTime = false;
            weather.ApplyModelSettings();
            weather.SetPreset(TimeOfDayPreset.Night);
            player.ResetTo(Vector3.zero, Quaternion.identity, 0f);
            road.EnsureGenerated(600f);
            yield return null;
            yield return null;
            Assert.AreEqual(road.LiveSegmentCount, city.LiveSegmentCount, "every built segment is dressed");
            Assert.IsTrue(city.NeonOn, "neon on at night");
            int lamps = 0, buildings = 0;
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) if (l.type == LightType.Point) lamps++;
            foreach (var g in Object.FindObjectsByType<LODGroup>(FindObjectsSortMode.None)) buildings++;
            Assert.Greater(lamps, 5, "pooled street lights exist");
            Assert.Greater(buildings, 5, "buildings with LOD groups exist");
            yield return new WaitForSeconds(0.5f);
            Assert.Greater(city.ActiveLampLights, 0, "nearby lamps lit at night");
            Assert.LessOrEqual(city.ActiveLampLights, city.maxActiveLamps);

            weather.SetPreset(TimeOfDayPreset.Day);
            yield return null;
            yield return new WaitForSeconds(0.5f);
            Assert.IsFalse(city.NeonOn, "neon off by day");
            Assert.AreEqual(0, city.ActiveLampLights);

            // Moving far ahead releases dressing behind and dresses new segments.
            var far = road.SampleAt(1500f);
            player.transform.position = far.Center + Vector3.up * 0.5f;
            for (int i = 0; i < 40; i++) yield return null;
            Assert.AreEqual(road.LiveSegmentCount, city.LiveSegmentCount);
            Assert.IsFalse(road.IsSegmentLive(0));
        }
    }
}

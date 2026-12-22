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
            Assert.AreEqual(0.4f / 3f, atRest, 0.01f, "R_app = 0.4 at rest, normalised by the 3.0 peak");
            float clearAtRest = weather.Visibility;

            player.velocity = Vector3.forward * 30f;
            for (int i = 0; i < 5; i++) yield return new WaitForFixedUpdate();
            float slow = weather.RainIntensity;
            Assert.Greater(slow, atRest);

            player.velocity = Vector3.forward * 80f;
            for (int i = 0; i < 5; i++) yield return new WaitForFixedUpdate();
            float fast = weather.RainIntensity;
            Assert.Greater(fast, slow);
            Assert.AreEqual(0.4f * 2.93f / 3f, fast, 0.01f, "a 0.4 storm does not saturate, even at 288 km/h");
            Assert.AreEqual(fast, weather.VisorDroplets, 1e-4f);
            Assert.Less(weather.Visibility, clearAtRest, "speed costs visibility");
            Assert.AreEqual(WeatherKind.Rain, weather.Kind);
            Assert.That(weather.GripMultiplier, Is.InRange(0.62f, 1f));

            // Wetness rises over time while it rains, independent of speed.
            float w0 = weather.Wetness;
            for (int i = 0; i < 200; i++) yield return new WaitForFixedUpdate();
            Assert.Greater(weather.Wetness, w0, "a 0.4 storm goes on soaking the road past 0.4");
        }

        [UnityTest]
        public IEnumerator FogNeverStepsAtNightfallOrAtATunnelPortal()
        {
            weather.autoWeather = false;
            weather.continuousTime = false;
            weather.ApplyModelSettings();
            weather.SetWeather(WeatherKind.Clear, 0f, true);
            // Nightfall (the sun passes −5°) in steps of a tenth of a second of a 72-minute day.
            float previous = -1f, dt = 0.1f / (72f * 60f);
            for (float t = 0.755f; t < 0.765f; t += dt * 10f)
            {
                weather.SetTimeOfDay(t);
                if (previous > 0f) Assert.Less(Mathf.Abs(RenderSettings.fogEndDistance - previous), 6f, "fog step at " + t);
                previous = RenderSettings.fogEndDistance;
            }

            // A tunnel in a downpour: the rain stops at once, the fog opens up over about a second.
            weather.SetPreset(TimeOfDayPreset.Day);
            roadGo = new GameObject("Road");
            var road = roadGo.AddComponent<RoadNetwork>();
            road.autoTrackPlayer = false;
            road.SetPlan(new System.Collections.Generic.List<RoadSegmentPlan> { RoadSegmentPlan.Straight(300f, 2), RoadSegmentPlan.Tunnel(400f, 2), RoadSegmentPlan.Straight(300f, 2) });
            player.ResetTo(road.SampleAt(100f).Center + Vector3.up, Quaternion.identity, 0f);
            weather.SetWeather(WeatherKind.Rain, 1f, true);
            yield return new WaitForFixedUpdate();
            yield return null;
            float outside = RenderSettings.fogEndDistance;
            float ambientOutside = RenderSettings.ambientLight.grayscale;
            player.ResetTo(road.SampleAt(300f).Center + Vector3.up, Quaternion.identity, 0f);
            yield return new WaitForFixedUpdate();
            yield return null;
            Assert.IsTrue(weather.PlayerInTunnel);
            Assert.AreEqual(0f, weather.RainIntensity);
            Assert.Greater(weather.OpenAirRainIntensity, 0.3f, "it still rains outside");
            Assert.Less(RenderSettings.fogEndDistance, Mathf.Lerp(outside, 1300f, 0.4f), "no jump in the first frames");
            yield return new WaitForSeconds(3f);
            Assert.Greater(RenderSettings.fogEndDistance, outside * 1.2f, "the view opens up inside");
            Assert.Greater(weather.Tunnel01, 0.95f);
            Assert.Less(RenderSettings.ambientLight.grayscale, ambientOutside * 0.6f, "a tunnel is dark at noon");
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
            // The sun stands in the west (azimuth about 270°, −X) and its light travels east; the moon is opposite.
            Assert.Less(-weather.SunLight.transform.forward.x, -0.9f, "the sun is in the west at sunset");
            Assert.Less(weather.SunLight.transform.forward.y, 0f, "and shines downwards");
            Assert.Greater(-weather.MoonLight.transform.forward.x, 0.9f);
            weather.SetPreset(TimeOfDayPreset.Sunrise);
            Assert.Greater(-weather.SunLight.transform.forward.x, 0.9f, "it rises in the east");
            foreach (var g in new[] { weather.sunColor, weather.ambientColor, weather.fogColor, weather.skyTint }) Assert.LessOrEqual(g.colorKeys.Length, 8);
            Assert.Greater(weather.sunColor.Evaluate(0.5f).b, 0.85f, "white at noon: the gradient was accepted");
            Assert.Less(weather.sunColor.Evaluate(0.74f).b, 0.5f, "orange-magenta at sunset");
            weather.SetPreset(TimeOfDayPreset.Sunset);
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
            Assert.LessOrEqual(fx.RainRate * fx.DropLifetimeS, fx.ActiveRainBudget + 1f, "the emission never asks for more drops than the budget");
            Assert.Greater(fx.SprayRate, 10f, "spray scales with speed × wetness");
            // The volume leads the bike by the distance ridden while a drop falls to eye height.
            Assert.AreEqual(1.05f, fx.FallToEyeS, 0.03f);
            var expected = player.transform.position + player.velocity * (fx.FallToEyeS * fx.velocityBackFactor + fx.leadSeconds);
            Assert.Less((fx.RainSystem.transform.position - expected).magnitude, player.velocity.magnitude * 0.1f + 1f, "rain volume follows the player");
            Assert.AreEqual(ParticleSystemRenderMode.Stretch, fx.RainSystem.GetComponent<ParticleSystemRenderer>().renderMode);

            // Static vehicle spray helper hands out pooled emitters and releases stale ones.
            player.velocity = Vector3.zero;
            var bodyGo = new GameObject("TrafficBody");
            bodyGo.transform.SetPositionAndRotation(player.transform.position + new Vector3(3f, 0f, 30f), Quaternion.Euler(0f, 90f, 0f));
            var wheelGo = new GameObject("TrafficWheel");
            wheelGo.transform.SetParent(bodyGo.transform, false);
            wheelGo.transform.localPosition = new Vector3(0.8f, 0.35f, -2f);
            try
            {
                for (int i = 0; i < 6; i++)
                {
                    // The wheel mesh spins about its axle; the cone keeps trailing the body.
                    wheelGo.transform.localRotation = Quaternion.Euler(i * 57f, 0f, 90f);
                    RainEffects.VehicleSpray(wheelGo.transform, 30f);
                    var emitter = RainEffects.VehicleSprayOf(wheelGo.transform);
                    Assert.IsNotNull(emitter);
                    Assert.Less((emitter.transform.position - wheelGo.transform.position).magnitude, 1e-3f, "at the wheel");
                    Assert.Less(Vector3.Dot(emitter.transform.forward, bodyGo.transform.forward), -0.8f, "backwards");
                    Assert.Greater(emitter.transform.forward.y, 0.3f, "and up");
                }
                Assert.AreEqual(1, RainEffects.ActiveVehicleSprays);
                RainEffects.VehicleSpray(wheelGo.transform, 30f);
                Assert.AreEqual(1, RainEffects.ActiveVehicleSprays, "same wheel reuses its emitter");
                Assert.AreEqual(0, wheelGo.transform.childCount, "the emitter is not parented to the spinning wheel");
                float until = Time.time + fx.vehicleSprayTimeoutS + 0.3f;
                while (Time.time < until) yield return null;
                Assert.AreEqual(0, RainEffects.ActiveVehicleSprays, "released after the timeout");
                // A vehicle out of sight does not take an emitter from the pool.
                bodyGo.transform.position += Vector3.forward * (fx.vehicleSprayMaxDistanceM + 50f);
                RainEffects.VehicleSpray(wheelGo.transform, 30f);
                Assert.AreEqual(0, RainEffects.ActiveVehicleSprays);
            }
            finally
            {
                Object.Destroy(bodyGo);
            }
        }

        [UnityTest]
        public IEnumerator DropCountFollowsTheStormAndTheSpeedWithoutSaturating()
        {
            weather.autoWeather = false;
            weather.continuousTime = false;
            weather.ApplyModelSettings();
            rainGo = new GameObject("RainEffects");
            var fx = rainGo.AddComponent<RainEffects>();
            player.ResetTo(Vector3.zero, Quaternion.identity, 0f);
            int budget = 0;
            var counts = new int[3];
            for (int k = 0; k < 3; k++)
            {
                weather.SetWeather(WeatherKind.Rain, k == 0 ? 0.3f : 1f, true);
                player.velocity = Vector3.forward * (k == 2 ? 80f : 0f);
                yield return new WaitForSeconds(2.5f);
                counts[k] = fx.RainSystem.particleCount;
                budget = fx.RainSystem.main.maxParticles;
            }
            Assert.Greater(counts[0], 20, "a drizzle is visible");
            Assert.Greater(counts[1], counts[0] * 1.5f, "a downpour shows clearly more drops than a drizzle");
            Assert.Greater(counts[2], counts[1] * 1.5f, "and riding fast into it more still");
            Assert.Less(counts[1], budget * 0.7f, "a downpour at a standstill does not fill the budget");

            // At speed the drops around eye height are around the rider, not behind.
            var particles = new ParticleSystem.Particle[budget];
            int n = fx.RainSystem.GetParticles(particles), ahead = 0, behind = 0;
            Vector3 eye = player.transform.position + Vector3.up * fx.eyeHeightM;
            for (int i = 0; i < n; i++)
            {
                Vector3 world = fx.RainSystem.transform.TransformPoint(particles[i].position);
                if (Mathf.Abs(world.y - eye.y) > 1.5f) continue;
                if (world.z > eye.z) ahead++; else behind++;
            }
            Assert.Greater(ahead, behind, "most of the rain at eye height is in front of the rider at 288 km/h");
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
            Assert.AreEqual(road.LiveSegmentCount, city.LiveSegmentCount + city.WaitingSegmentCount, "every built segment is dressed or waits for the player to come closer");
            var liveSegments = new System.Collections.Generic.List<int>();
            road.GetLiveSegments(liveSegments);
            int near = 0;
            foreach (int i in liveSegments) if (road.Spline.SegmentStart(i) <= city.dressAheadM) near++;
            Assert.AreEqual(near, city.LiveSegmentCount, "nothing beyond the fog is dressed");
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
            yield return new WaitForSeconds(0.5f);
            Assert.AreEqual(road.LiveSegmentCount, city.LiveSegmentCount + city.WaitingSegmentCount);
            Assert.IsFalse(road.IsSegmentLive(0));
            road.GetLiveSegments(liveSegments);
            near = 0;
            foreach (int i in liveSegments) if (road.Spline.SegmentStart(i) <= 1500f + city.dressAheadM - 5f) near++;
            Assert.GreaterOrEqual(city.LiveSegmentCount, near, "dressing keeps up with the player");
        }

        [UnityTest]
        public IEnumerator TunnelsAreLitByDayAndLaneDropsAreSigned()
        {
            weather.autoWeather = false;
            weather.continuousTime = false;
            weather.ApplyModelSettings();
            weather.SetPreset(TimeOfDayPreset.Day);
            roadGo = new GameObject("Road");
            var road = roadGo.AddComponent<RoadNetwork>();
            road.autoTrackPlayer = false;
            road.SetPlan(new System.Collections.Generic.List<RoadSegmentPlan>
            {
                RoadSegmentPlan.Straight(300f, 3), RoadSegmentPlan.LaneDrop(300f, 3, LaneSide.Right), RoadSegmentPlan.Tunnel(400f, 2), RoadSegmentPlan.Straight(300f, 2)
            });
            cityGo = new GameObject("City");
            var city = cityGo.AddComponent<CityGenerator>();
            player.ResetTo(Vector3.zero, Quaternion.identity, 0f);
            road.EnsureGenerated(1100f);
            yield return null;
            Assert.AreEqual(3, city.LiveBoardCount, "arrow boards announce the lane reduction");
            yield return new WaitForSeconds(0.4f);
            Assert.AreEqual(0, city.ActiveLampLights, "no lamps on the open road by day");
            player.ResetTo(road.SampleAt(650f).Center + Vector3.up, Quaternion.identity, 0f);
            yield return new WaitForSeconds(0.4f);
            Assert.Greater(city.ActiveLampLights, 4, "sodium lights burn in the tunnel at noon");
            Assert.LessOrEqual(city.ActiveLampLights, city.maxActiveLamps);
        }
    }
}

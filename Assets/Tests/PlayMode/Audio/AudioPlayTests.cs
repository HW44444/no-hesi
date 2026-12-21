using System.Collections;
using NoHesi.Audio;
using NoHesi.Core;
using NoHesi.Core.Audio;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode.Audio
{
    /// <summary>
    /// Scene-level checks for the audio MonoBehaviours. Everything is built in code; assertions read source
    /// volumes/pitches and model state rather than AudioSource.isPlaying, which is unreliable when the test
    /// host has no audio device.
    /// </summary>
    public class AudioPlayTests
    {
        GameObject playerGo, audioGo, extraGo;
        AudioTestPlayer player;
        FakeWeather weather;
        FakeSaveService save;

        [SetUp]
        public void SetUp()
        {
            Time.fixedDeltaTime = 0.01f;
            AudioMix.Reset();
            playerGo = new GameObject("TestPlayer");
            playerGo.layer = Layers.Bike;
            player = playerGo.AddComponent<AudioTestPlayer>();
            player.spec = new BikeSpec { idleRpm = 1300f, redlineRpm = 14500f, manufacturerStyle = "litre sport" };
            audioGo = new GameObject("AudioUnderTest");
            weather = new FakeWeather();
            GameServices.Register<IWeatherState>(weather);
            save = new FakeSaveService();
            GameServices.Register<ISaveService>(save);
        }

        [TearDown]
        public void TearDown()
        {
            if (audioGo != null) Object.Destroy(audioGo);
            if (extraGo != null) Object.Destroy(extraGo);
            if (playerGo != null) Object.Destroy(playerGo);
            if (ReferenceEquals(GameServices.Get<IWeatherState>(), weather)) GameServices.Unregister<IWeatherState>();
            if (ReferenceEquals(GameServices.Get<ISaveService>(), save)) GameServices.Unregister<ISaveService>();
            AudioMix.Reset();
            AudioListener.volume = 1f;
        }

        static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
        static IEnumerator Seconds(float s) { float t = 0f; while (t < s) { t += Time.deltaTime; yield return null; } }

        // ------------------------------------------------------------------ clip cache

        [UnityTest]
        public IEnumerator ProceduralAudio_CachesClipsByNameAndBoundsSamples()
        {
            var a = ProceduralAudio.CreateLoop("test_loop_a", (b, sr) => SynthClips.WindLoop(b, sr), 0.5f, 22050);
            var b2 = ProceduralAudio.CreateLoop("test_loop_a", (b, sr) => SynthClips.WindLoop(b, sr), 0.5f, 22050);
            Assert.AreSame(a, b2, "same name returns the cached clip");
            Assert.AreEqual(1, a.channels);
            Assert.AreEqual(22050, a.frequency);
            Assert.AreEqual(Mathf.RoundToInt(0.5f * 22050), a.samples);
            var data = new float[a.samples];
            a.GetData(data, 0);
            float peak = 0f;
            for (int i = 0; i < data.Length; i++) { Assert.LessOrEqual(Mathf.Abs(data[i]), 1f); peak = Mathf.Max(peak, Mathf.Abs(data[i])); }
            Assert.Greater(peak, 0.3f);
            var authored = AudioClip.Create("authored", 128, 1, 22050, false);
            ProceduralAudio.Override("test_loop_a", authored);
            Assert.AreSame(authored, ProceduralAudio.Get("test_loop_a"), "override is the asset swap point");
            ProceduralAudio.Override("test_loop_a", null);
            Assert.AreSame(a, ProceduralAudio.Get("test_loop_a"));
            Object.Destroy(authored);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ProceduralAudio_WarmAllBuildsEveryStandardClipOnce()
        {
            ProceduralAudio.WarmAll();
            int count = ProceduralAudio.CachedCount;
            Assert.GreaterOrEqual(count, 22);
            ProceduralAudio.WarmAll();
            Assert.AreEqual(count, ProceduralAudio.CachedCount, "warming twice generates nothing new");
            Assert.IsNotNull(ProceduralAudio.Get(AudioClipNames.EngineLow));
            Assert.IsNotNull(ProceduralAudio.Get(AudioClipNames.SirenWail));
            yield return null;
        }

        // ------------------------------------------------------------------ engine

        [UnityTest]
        public IEnumerator EngineAudio_PitchAndGainFollowTelemetry()
        {
            var engine = audioGo.AddComponent<EngineAudio>();
            engine.synthesis = EngineAudio.SynthesisMode.Loops;        // the pre-rendered layer path (Low preset fallback)
            player.telemetry.Rpm = 3000f; player.telemetry.ThrottleApplied = 0.2f; player.telemetry.Gear = 1;
            yield return Frames(30);
            Assert.IsTrue(engine.HasPlayer);
            Assert.IsFalse(engine.UsingRealTimeSynthesis);
            var low = engine.Layer(EngineSoundModel.LayerLow);
            Assert.IsNotNull(low.clip);
            float pitchLow = low.pitch, cutoffLow = engine.Lowpass.cutoffFrequency, midLow = engine.Layer(EngineSoundModel.LayerMid).volume;
            Assert.Greater(low.volume, 0.01f, "engine audible at low rpm");
            player.telemetry.Rpm = 12000f; player.telemetry.ThrottleApplied = 1f;
            yield return Frames(60);
            Assert.Greater(low.pitch, pitchLow * 2f, "pitch follows rpm");
            Assert.LessOrEqual(low.pitch, 3f, "inside Unity's pitch range");
            Assert.Greater(engine.Lowpass.cutoffFrequency, cutoffLow * 2f, "low-pass opens with throttle");
            Assert.Greater(engine.Layer(EngineSoundModel.LayerMid).volume, midLow, "harmonics brighten with throttle");
            Assert.Greater(engine.Layer(EngineSoundModel.LayerIntake).volume, 0.05f, "intake noise at full throttle");
            Assert.Less(AudioMix.EnvironmentDuck, 0.95f, "environment bed ducks under a screaming engine");
            Assert.AreEqual(EngineCharacter.InlineFour, EngineSoundModel.CharacterFromStyle(player.spec.manufacturerStyle));
            Assert.AreEqual(2f, engine.Model.Config.FiringsPerRev, 1e-4f);
        }

        [UnityTest]
        public IEnumerator EngineAudio_ShiftDipsGainThenRecovers()
        {
            var engine = audioGo.AddComponent<EngineAudio>();
            engine.synthesis = EngineAudio.SynthesisMode.Loops;
            player.telemetry.Rpm = 9000f; player.telemetry.ThrottleApplied = 0.8f; player.telemetry.Gear = 2;
            yield return Frames(60);
            var low = engine.Layer(EngineSoundModel.LayerLow);
            float before = low.volume;
            player.telemetry.IsShifting = true; player.telemetry.Gear = 3;
            yield return Frames(2);
            Assert.Less(low.volume, before * 0.6f, "gain dips during the shift");
            player.telemetry.IsShifting = false;
            yield return Frames(90);
            Assert.AreEqual(before, low.volume, 0.05f, "gain recovers");
        }

        [UnityTest]
        public IEnumerator EngineAudio_WithoutPlayer_StaysSilentAndDoesNotThrow()
        {
            Object.Destroy(playerGo); playerGo = null;
            yield return null;
            var engine = audioGo.AddComponent<EngineAudio>();
            yield return Frames(10);
            Assert.IsFalse(engine.HasPlayer);
            Assert.AreEqual(0f, engine.Layer(0).volume, 1e-6f);
            Assert.AreEqual(0f, engine.SynthFilter.Synth.TargetGain, 0f, "the real-time voice is muted as well");
        }

        [UnityTest]
        public IEnumerator EngineAudio_RealTimeSynthesis_IsTheDefault_FollowsTelemetry_AndFallsBackToLoopsOnTheLowPreset()
        {
            player.spec.manufacturerStyle = "entry twin";
            var engine = audioGo.AddComponent<EngineAudio>();
            player.telemetry.Rpm = 3000f; player.telemetry.ThrottleApplied = 0.2f; player.telemetry.Gear = 1;
            yield return Frames(30);
            Assert.IsTrue(engine.UsingRealTimeSynthesis, "Medium preset: the per-cylinder generator runs");
            var filter = engine.SynthFilter;
            Assert.IsNotNull(filter);
            Assert.AreEqual(EngineCharacter.Twin, filter.Character, "the bike's layout picks the cylinder count and firing order");
            Assert.AreEqual(2, filter.Synth.CurrentVoice.Cylinders);
            Assert.AreEqual(3000f / 60f * 1f, filter.Synth.TargetFiringHz, 0.5f, "RPM/60 · cylinders/2");
            float gainLow = filter.Synth.TargetGain;
            Assert.Greater(gainLow, 0.01f);
            for (int i = 0; i < EngineSoundModel.LayerCount; i++) Assert.AreEqual(0f, engine.Layer(i).volume, 1e-6f, "the loop layers are silent while the generator plays");

            player.telemetry.Rpm = 9000f; player.telemetry.ThrottleApplied = 1f;
            yield return Frames(60);
            Assert.AreEqual(9000f / 60f, filter.Synth.TargetFiringHz, 0.5f, "pitch follows rpm");
            Assert.Greater(filter.Synth.TargetGain, gainLow * 1.2f, "louder on the throttle");
            Assert.Less(AudioMix.EnvironmentDuck, 0.95f, "the side-chain duck works on this path too");

            // Low quality preset: the cheaper pre-rendered loops take over, live.
            save.data.settings.graphicsTier = GraphicsTier.Low;
            yield return Frames(5);
            Assert.IsFalse(engine.UsingRealTimeSynthesis);
            Assert.AreEqual(0f, filter.Synth.TargetGain, 0f);
            Assert.Greater(engine.Layer(EngineSoundModel.LayerLow).volume, 0.01f);
            save.data.settings.graphicsTier = GraphicsTier.Ultra;
            yield return Frames(5);
            Assert.IsTrue(engine.UsingRealTimeSynthesis);
        }

        // ------------------------------------------------------------------ weather one-shots

        [UnityTest]
        public IEnumerator WeatherAudio_ThunderFollowsTheFlashByDistance_AndVisorTicksOnlyInFirstPerson()
        {
            var wa = audioGo.AddComponent<WeatherAudio>();
            wa.viewMode = AudioViewMode.ThirdPerson;
            weather.rain = 1f;
            yield return Seconds(0.5f);
            Assert.AreEqual(0, wa.TicksPlayed, "no visor ticks in third person");

            // A strike 343 m away is heard one second after its flash, not with it.
            wa.OnLightning(343f);
            yield return null;
            Assert.AreEqual(0, wa.ThunderPlayed, "silent at the flash");
            Assert.AreEqual(1, wa.Model.PendingThunder);
            float waited = 0f;
            while (wa.ThunderPlayed == 0 && waited < 3f) { waited += Time.deltaTime; yield return null; }
            Assert.AreEqual(1, wa.ThunderPlayed);
            Assert.AreEqual(1f, waited, 0.15f, "distance / 343 m/s");
            Assert.Greater(wa.LastThunderGain, 0.5f, "a near strike is loud");
            Assert.Greater(wa.LastThunderCutoffHz, 3000f, "and bright");

            wa.viewMode = AudioViewMode.FirstPerson;
            yield return Seconds(2f);
            Assert.Greater(wa.TicksPlayed, 3, "individual droplet ticks on the visor in first person");
            int ticks = wa.TicksPlayed;
            weather.rain = 0f;
            yield return Seconds(0.5f);
            Assert.AreEqual(ticks, wa.TicksPlayed, "no rain, no ticks");
            Assert.IsNotNull(ProceduralAudio.Get(AudioClipNames.Thunder));
            Assert.IsNotNull(ProceduralAudio.Get(AudioClipNames.DropletTick));
        }

        // ------------------------------------------------------------------ bike

        [UnityTest]
        public IEnumerator BikeAudio_WindRisesWithSpeed_FirstPersonLouderAndMuffled()
        {
            var bike = audioGo.AddComponent<BikeAudio>();
            bike.viewMode = AudioViewMode.ThirdPerson;
            player.velocity = Vector3.zero;
            yield return Frames(30);
            Assert.Less(bike.WindSource.volume, 0.01f);
            player.velocity = Vector3.forward * 60f;
            yield return Frames(90);
            float thirdVol = bike.WindSource.volume, thirdCut = bike.WindSource.GetComponent<AudioLowPassFilter>().cutoffFrequency;
            Assert.Greater(thirdVol, 0.3f);
            bike.viewMode = AudioViewMode.FirstPerson;
            yield return Frames(90);
            Assert.IsTrue(bike.FirstPerson);
            Assert.Greater(bike.WindSource.volume, thirdVol);
            Assert.Less(bike.WindSource.GetComponent<AudioLowPassFilter>().cutoffFrequency, thirdCut, "helmet muffling");
            Assert.LessOrEqual(bike.WindSource.GetComponent<AudioLowPassFilter>().cutoffFrequency, bike.wind.helmetCutoffHz + 1f);
        }

        [UnityTest]
        public IEnumerator BikeAudio_ViewFallsBackToSavedCameraMode()
        {
            var bike = audioGo.AddComponent<BikeAudio>();
            save.data.settings.cameraMode = CameraMode.FirstPerson;
            yield return Frames(3);
            Assert.IsTrue(bike.FirstPerson);
            save.data.settings.cameraMode = CameraMode.ThirdPerson;
            yield return Frames(3);
            Assert.IsFalse(bike.FirstPerson);
        }

        [UnityTest]
        public IEnumerator BikeAudio_SquealOnlyAboveSlipThreshold_HissWhenWet()
        {
            var bike = audioGo.AddComponent<BikeAudio>();
            player.velocity = Vector3.forward * 30f;
            player.telemetry.SpeedMs = 30f; player.telemetry.FrontGrounded = true; player.telemetry.RearGrounded = true;
            player.telemetry.FrontLoadN = 1300f; player.telemetry.RearLoadN = 1300f;
            player.telemetry.RearSlip = 0.1f;
            yield return Frames(60);
            Assert.Less(bike.SquealSource.volume, 0.01f, "no squeal below threshold");
            Assert.Greater(bike.RollSource.volume, 0.05f, "rolling noise at 30 m/s");
            player.telemetry.RearSlip = 0.6f;
            yield return Frames(60);
            Assert.Greater(bike.SquealSource.volume, 0.1f, "squeal above threshold");
            Assert.Less(bike.HissSource.volume, 0.01f);
            weather.wetness = 1f;
            yield return Frames(120);
            Assert.Less(bike.SquealSource.volume, 0.05f, "wet: squeal gone");
            Assert.Greater(bike.HissSource.volume, 0.1f, "wet: hiss instead");
        }

        [UnityTest]
        public IEnumerator BikeAudio_RainFollowsWeatherAndStopsWhenDry()
        {
            var bike = audioGo.AddComponent<BikeAudio>();
            weather.rain = 0f;
            yield return Frames(10);
            Assert.Less(bike.RainSource.volume, 0.01f);
            weather.rain = 1f;
            yield return Frames(10);
            Assert.Greater(bike.RainSource.volume, 0.2f);
            weather.rain = 0f;
            yield return Frames(10);
            Assert.Less(bike.RainSource.volume, 0.01f);
        }

        // ------------------------------------------------------------------ crash

        [UnityTest]
        public IEnumerator CrashAudio_PlaysImpactOnCrashEvent_AndScrapesWhileSliding()
        {
            var crash = audioGo.AddComponent<CrashAudio>();
            yield return Frames(3);
            Assert.AreEqual(0, crash.ImpactsPlayed);
            RunEvents.RaiseCrashed(new CrashInfo { Cause = CrashCause.Collision, Severity = 0.9f, SpeedMs = 40f });
            Assert.AreEqual(1, crash.ImpactsPlayed);
            Assert.Greater(crash.LastImpactGain, 0.8f);
            player.crashed = true; player.telemetry.IsCrashed = true; player.velocity = Vector3.forward * 12f;
            yield return Frames(90);
            Assert.Greater(crash.ScrapeSource.volume, 0.1f, "scrape while sliding");
            player.velocity = Vector3.forward * 1f;
            yield return Frames(120);
            Assert.Less(crash.ScrapeSource.volume, 0.02f, "scrape stops below 2 m/s");
            player.velocity = Vector3.forward * 12f; player.crashed = false; player.telemetry.IsCrashed = false;
            yield return Frames(90);
            Assert.Less(crash.ScrapeSource.volume, 0.02f, "no scrape when not crashed");
        }

        [UnityTest]
        public IEnumerator CrashAudio_RelayImpulsesPlaySecondaryImpacts_WithThresholdAndSuppression()
        {
            var crash = audioGo.AddComponent<CrashAudio>();
            yield return Frames(3);
            var relay = playerGo.GetComponent<CollisionImpulseRelay>();
            Assert.IsNotNull(relay, "relay attached to the player's root");
            relay.Report(10f, Vector3.zero, Tags.Traffic);
            Assert.AreEqual(0, crash.ImpactsPlayed, "below the impulse threshold");
            relay.Report(3000f, Vector3.zero, Tags.Traffic);
            Assert.AreEqual(1, crash.ImpactsPlayed);
            RunEvents.RaiseCrashed(new CrashInfo { Severity = 0.5f });
            Assert.AreEqual(2, crash.ImpactsPlayed);
            relay.Report(3000f, Vector3.zero, Tags.Traffic);
            Assert.AreEqual(2, crash.ImpactsPlayed, "relay suppressed right after the crash event");
            yield return new WaitForSeconds(crash.crashSuppressS + crash.tuning.impactCooldownS + 0.1f);
            relay.Report(3000f, Vector3.zero, Tags.Traffic);
            Assert.AreEqual(3, crash.ImpactsPlayed);
        }

        [UnityTest]
        public IEnumerator CrashAudio_TracksRiderBodiesAndThudsOnSharpStops()
        {
            var crash = audioGo.AddComponent<CrashAudio>();
            extraGo = new GameObject("RiderLimb");
            extraGo.layer = Layers.Rider;
            extraGo.transform.position = playerGo.transform.position + Vector3.up * 2f;
            var col = extraGo.AddComponent<SphereCollider>();
            col.radius = 0.2f;
            var rb = extraGo.AddComponent<Rigidbody>();
            rb.useGravity = false;
            yield return new WaitForFixedUpdate();
            RunEvents.RaiseCrashed(new CrashInfo { Severity = 0.7f });
            Assert.GreaterOrEqual(crash.TrackedRiderBodies, 1, "rider-layer rigidbody cached at crash time");
            rb.AddForce(Vector3.down * 9f, ForceMode.VelocityChange);
            for (int i = 0; i < 5; i++) yield return new WaitForFixedUpdate();
            Assert.AreEqual(0, crash.ThudsPlayed, "steady motion is silent");
            rb.AddForce(Vector3.up * 9f, ForceMode.VelocityChange);   // sharp stop
            for (int i = 0; i < 5; i++) yield return new WaitForFixedUpdate();
            Assert.GreaterOrEqual(crash.ThudsPlayed, 1, "sharp velocity change thuds");
            RunEvents.RaiseRunStarted();
            Assert.AreEqual(0, crash.TrackedRiderBodies, "run start clears the cached bodies");
        }

        // ------------------------------------------------------------------ police

        [UnityTest]
        public IEnumerator PoliceAudio_DistantSirenFollowsThreat_AndPublishesMuffle()
        {
            var police = audioGo.AddComponent<PoliceAudio>();
            yield return Frames(3);
            Assert.IsNotNull(GameServices.Get<ISirenSourceRegistry>(), "registry created when absent");
            RunEvents.RaisePoliceThreatChanged(0f);
            yield return Frames(30);
            Assert.Less(police.DistantWail.volume + police.DistantYelp.volume, 0.01f);
            Assert.Greater(AudioMix.GlobalLowpassHz, 20000f);
            RunEvents.RaisePoliceThreatChanged(1f);
            yield return new WaitForSeconds(2f);
            Assert.Greater(police.DistantWail.volume + police.DistantYelp.volume, 0.1f, "distant siren audible at full threat");
            Assert.Less(AudioMix.GlobalLowpassHz, 5000f, "global low-pass published above threat 0.7");
            RunEvents.RaisePoliceThreatChanged(0f);
            yield return new WaitForSeconds(2.5f);
            Assert.Less(police.DistantWail.volume + police.DistantYelp.volume, 0.02f);
            Assert.Greater(AudioMix.GlobalLowpassHz, 20000f);
        }

        [UnityTest]
        public IEnumerator PoliceAudio_AssignsPursuitSlotsToRegisteredSirens()
        {
            var police = audioGo.AddComponent<PoliceAudio>();
            yield return Frames(2);
            var registry = GameServices.Get<ISirenSourceRegistry>();
            extraGo = new GameObject("PursuitCar");
            extraGo.transform.position = new Vector3(20f, 0f, 30f);
            var siren = extraGo.AddComponent<FakeSiren>();
            siren.intensity = 0.3f;
            registry.Register(siren);
            yield return Frames(3);
            Assert.AreEqual(1, police.ActivePursuitSirens);
            siren.on = false;
            yield return Frames(3);
            Assert.AreEqual(0, police.ActivePursuitSirens, "siren off = silent slot");
            siren.on = true;
            registry.Unregister(siren);
            yield return Frames(3);
            Assert.AreEqual(0, police.ActivePursuitSirens, "unregistered emitter releases its slot");
        }

        // ------------------------------------------------------------------ world

        [UnityTest]
        public IEnumerator WorldAudio_WithoutTraffic_IsSilent_AndNearMissWhooshes()
        {
            var world = audioGo.AddComponent<WorldAudio>();
            yield return Frames(30);
            Assert.Less(world.HumSource.volume, 0.01f, "no TrafficManager: no hum");
            Assert.AreEqual(0, world.ActiveDrones);
            Assert.AreEqual(0f, world.LastWhooshGain);
            RunEvents.RaiseNearMiss(new NearMissInfo { GapM = 0.5f, ClosingSpeedMs = 30f, PlayerSpeedMs = 45f, VehicleType = "Sedan" });
            Assert.Greater(world.LastWhooshGain, 0.3f, "near miss plays a whoosh");
            yield return Frames(2);
        }

        // ------------------------------------------------------------------ settings & rig

        [UnityTest]
        public IEnumerator AudioSettingsApplier_AppliesSavedVolumesLive()
        {
            save.data.settings.masterVolume = 0.5f;
            save.data.settings.engineVolume = 0.25f;
            save.data.settings.musicVolume = 0.75f;
            var applier = audioGo.AddComponent<AudioSettingsApplier>();
            applier.reapplyIntervalS = 0.05f;
            yield return Frames(2);
            Assert.AreEqual(0.5f, AudioListener.volume, 1e-4f);
            Assert.AreEqual(0.25f, AudioMix.Level(AudioChannel.Engine), 1e-4f);
            Assert.AreEqual(0.75f, AudioMix.Level(AudioChannel.Music), 1e-4f);
            save.data.settings.masterVolume = 1f;
            yield return new WaitForSeconds(0.2f);
            Assert.AreEqual(1f, AudioListener.volume, 1e-4f, "settings re-read on the interval");
            applier.masterOnListener = false;
            applier.Apply(0.5f, 1f, 1f);
            Assert.AreEqual(0.5f, AudioMix.Level(AudioChannel.Engine), 1e-4f, "master folded into channels when not on the listener");
        }

        [UnityTest]
        public IEnumerator AudioRig_CreatesEveryComponent()
        {
            var rig = AudioRig.Create(playerGo.transform);
            extraGo = rig.Root;
            yield return Frames(3);
            Assert.IsNotNull(rig.Settings); Assert.IsNotNull(rig.World); Assert.IsNotNull(rig.Police); Assert.IsNotNull(rig.Crash);
            Assert.IsNotNull(rig.Weather, "thunder and visor ticks are part of the rig");
            Assert.IsNotNull(rig.Engine); Assert.IsNotNull(rig.Bike);
            Assert.AreSame(playerGo, rig.Engine.gameObject, "engine audio lives on the bike");
            Assert.IsTrue(rig.Engine.HasPlayer);
            Assert.IsNotNull(playerGo.GetComponent<CollisionImpulseRelay>());
        }
    }
}

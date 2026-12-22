using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>
    /// Applies the player's volume settings (GameSettingsData master / engine / environment / effects / UI /
    /// music, design §14 mix) to the mix. No AudioMixer
    /// asset can be authored here, so volumes are plain AudioSource scaling through <see cref="AudioMix"/>:
    /// the master goes on AudioListener.volume, the engine and music channels are multiplied into their sources.
    /// Re-reads GameServices.Save on an interval so the settings screen takes effect live; call <see cref="Apply"/>
    /// for an immediate update.
    /// </summary>
    public sealed class AudioSettingsApplier : MonoBehaviour
    {
        [Tooltip("Seconds between re-reads of the saved settings (0 = only on enable and explicit Apply).")] public float reapplyIntervalS = 0.5f;
        [Tooltip("Master volume on AudioListener.volume (off: multiplied into every channel instead).")] public bool masterOnListener = true;
        [Tooltip("Environment bed trim: multiplied with the player's environment volume setting.")] [Range(0f, 1f)] public float environmentLevel = 1f;
        [Tooltip("Effects trim: multiplied with the player's effects volume setting.")] [Range(0f, 1f)] public float effectsLevel = 1f;
        [Tooltip("UI trim: multiplied with the player's UI volume setting.")] [Range(0f, 1f)] public float uiLevel = 1f;
        [Tooltip("Volumes used when no save service is registered.")] public float fallbackMaster = 0.8f, fallbackEngine = 0.9f, fallbackMusic = 0.5f;

        float timer;

        public float AppliedMaster { get; private set; } = 1f;

        void OnEnable() { Apply(); }

        void Update()
        {
            if (reapplyIntervalS <= 0f) return;
            timer -= Time.unscaledDeltaTime;
            if (timer > 0f) return;
            timer = reapplyIntervalS;
            Apply();
        }

        /// <summary>Applies the saved settings (or the fallbacks) now.</summary>
        public void Apply()
        {
            var save = GameServices.Save;
            var data = save != null && save.Data != null ? save.Data.settings : null;
            if (data != null) Apply(data);
            else Apply(fallbackMaster, fallbackEngine, fallbackMusic);
        }

        public void Apply(GameSettingsData settings)
        {
            if (settings == null) { Apply(); return; }
            Apply(settings.masterVolume, settings.engineVolume, settings.musicVolume, settings.environmentVolume, settings.effectsVolume, settings.uiVolume);
        }

        /// <summary>Applies explicit volumes; the three channels without an argument play at their trim level.</summary>
        public void Apply(float master, float engine, float music) => Apply(master, engine, music, 1f, 1f, 1f);

        public void Apply(float master, float engine, float music, float environment, float effects, float ui)
        {
            master = Mathf.Clamp01(master);
            AudioMix.MasterOnListener = masterOnListener;
            AudioMix.Set(AudioChannel.Master, master);
            AudioMix.Set(AudioChannel.Engine, engine);
            AudioMix.Set(AudioChannel.Music, music);
            AudioMix.Set(AudioChannel.Environment, environmentLevel * Mathf.Clamp01(environment));
            AudioMix.Set(AudioChannel.Effects, effectsLevel * Mathf.Clamp01(effects));
            AudioMix.Set(AudioChannel.Ui, uiLevel * Mathf.Clamp01(ui));
            AppliedMaster = master;
            if (masterOnListener) AudioListener.volume = master;
            else if (!Mathf.Approximately(AudioListener.volume, 1f)) AudioListener.volume = 1f;
        }
    }

    /// <summary>
    /// One-call setup for a scene bootstrap: warms the clip cache, puts the settings applier, world, weather, police and
    /// crash audio on an "Audio" object, and the engine and bike audio on the bike (or on the same object when
    /// the bike is not created yet; they find the player through GameServices). Adds an AudioListener to the
    /// main camera if the scene has none.
    /// </summary>
    public static class AudioRig
    {
        public sealed class Components
        {
            public GameObject Root;
            public AudioSettingsApplier Settings;
            public EngineAudio Engine;
            public BikeAudio Bike;
            public WorldAudio World;
            public WeatherAudio Weather;
            public PoliceAudio Police;
            public CrashAudio Crash;
        }

        public static Components Create(Transform bike = null, Transform parent = null, bool warmClips = true)
        {
            if (warmClips) ProceduralAudio.WarmAll();
            var root = new GameObject("Audio");
            if (parent != null) root.transform.SetParent(parent, false);
            var c = new Components { Root = root };
            c.Settings = root.AddComponent<AudioSettingsApplier>();
            c.World = root.AddComponent<WorldAudio>();
            c.Weather = root.AddComponent<WeatherAudio>();
            c.Police = root.AddComponent<PoliceAudio>();
            c.Crash = root.AddComponent<CrashAudio>();
            var bikeHost = bike != null ? bike.gameObject : root;
            c.Engine = bikeHost.AddComponent<EngineAudio>();
            c.Bike = bikeHost.AddComponent<BikeAudio>();
            EnsureListener();       // none yet when the camera is built after the audio: the bootstrap calls it again
            return c;
        }

        /// <summary>
        /// Adds an AudioListener to the main camera when the scene has none (one-time lookup, allocation accepted at bootstrap)
        /// and puts the master stage (<see cref="ListenerMix"/>: tunnel reverb and limiter) on whichever listener there is.
        /// </summary>
        public static AudioListener EnsureListener()
        {
            var existing = UnityEngine.Object.FindFirstObjectByType<AudioListener>();
            if (existing == null)
            {
                var cam = Camera.main;
                if (cam == null) return null;
                existing = cam.gameObject.AddComponent<AudioListener>();
            }
            ListenerMix.Attach(existing);
            return existing;
        }
    }
}

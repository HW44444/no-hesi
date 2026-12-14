using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>
    /// Applies the player's volume settings (GameSettingsData master/engine/music) to the mix. No AudioMixer
    /// asset can be authored here, so volumes are plain AudioSource scaling through <see cref="AudioMix"/>:
    /// the master goes on AudioListener.volume, the engine and music channels are multiplied into their sources.
    /// Re-reads GameServices.Save on an interval so the settings screen takes effect live; call <see cref="Apply"/>
    /// for an immediate update.
    /// </summary>
    public sealed class AudioSettingsApplier : MonoBehaviour
    {
        [Tooltip("Seconds between re-reads of the saved settings (0 = only on enable and explicit Apply).")] public float reapplyIntervalS = 0.5f;
        [Tooltip("Master volume on AudioListener.volume (off: multiplied into every channel instead).")] public bool masterOnListener = true;
        [Tooltip("Environment bed level relative to master (no dedicated setting exists).")] [Range(0f, 1f)] public float environmentLevel = 1f;
        [Tooltip("Effects level relative to master (no dedicated setting exists).")] [Range(0f, 1f)] public float effectsLevel = 1f;
        [Tooltip("UI level relative to master (no dedicated setting exists).")] [Range(0f, 1f)] public float uiLevel = 1f;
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
            Apply(settings.masterVolume, settings.engineVolume, settings.musicVolume);
        }

        public void Apply(float master, float engine, float music)
        {
            master = Mathf.Clamp01(master);
            AudioMix.MasterOnListener = masterOnListener;
            AudioMix.Set(AudioChannel.Master, master);
            AudioMix.Set(AudioChannel.Engine, engine);
            AudioMix.Set(AudioChannel.Music, music);
            AudioMix.Set(AudioChannel.Environment, environmentLevel);
            AudioMix.Set(AudioChannel.Effects, effectsLevel);
            AudioMix.Set(AudioChannel.Ui, uiLevel);
            AppliedMaster = master;
            if (masterOnListener) AudioListener.volume = master;
            else if (!Mathf.Approximately(AudioListener.volume, 1f)) AudioListener.volume = 1f;
        }
    }

    /// <summary>
    /// One-call setup for a scene bootstrap: warms the clip cache, puts the settings applier, world, police and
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
            c.Police = root.AddComponent<PoliceAudio>();
            c.Crash = root.AddComponent<CrashAudio>();
            var bikeHost = bike != null ? bike.gameObject : root;
            c.Engine = bikeHost.AddComponent<EngineAudio>();
            c.Bike = bikeHost.AddComponent<BikeAudio>();
            EnsureListener();
            return c;
        }

        /// <summary>Adds an AudioListener to the main camera when the scene has none (one-time lookup, allocation accepted at bootstrap).</summary>
        public static AudioListener EnsureListener()
        {
            var existing = UnityEngine.Object.FindFirstObjectByType<AudioListener>();
            if (existing != null) return existing;
            var cam = Camera.main;
            if (cam == null) return null;
            return cam.gameObject.AddComponent<AudioListener>();
        }
    }
}

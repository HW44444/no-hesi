using System.Collections.Generic;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>
    /// A vehicle that can run a siren (pursuit police cars). The Police area implements this on its
    /// pursuit vehicles and registers them with the <see cref="ISirenSourceRegistry"/> service; PoliceAudio
    /// spatialises a wail/yelp loop on each registered source. Audio compiles without the Police area.
    /// </summary>
    public interface ISirenSource
    {
        bool SirenOn { get; }
        /// <summary>0..1 urgency; above the yelp threshold the pattern switches from wail to yelp.</summary>
        float Intensity { get; }
        Transform Transform { get; }
    }

    /// <summary>Registry of live siren emitters. PoliceAudio creates and registers the default implementation if none exists.</summary>
    public interface ISirenSourceRegistry
    {
        IReadOnlyList<ISirenSource> Sources { get; }
        void Register(ISirenSource source);
        void Unregister(ISirenSource source);
    }

    /// <summary>Default list-backed registry; allocation-free after warm-up.</summary>
    public sealed class SirenSourceRegistry : ISirenSourceRegistry
    {
        readonly List<ISirenSource> sources = new List<ISirenSource>(16);
        public IReadOnlyList<ISirenSource> Sources => sources;
        public void Register(ISirenSource source) { if (source != null && !sources.Contains(source)) sources.Add(source); }
        public void Unregister(ISirenSource source) { sources.Remove(source); }
        public void Clear() { sources.Clear(); }
    }

    /// <summary>
    /// Optional service the Camera area can register so wind/rain audio knows the live view mode without a
    /// save round-trip. When absent, BikeAudio falls back to the saved GameSettingsData.cameraMode.
    /// </summary>
    public interface ICameraViewSource
    {
        CameraMode Mode { get; }
        /// <summary>0..1 how far the rider is tucked (reduces wind), 0 when unknown.</summary>
        float Tuck01 { get; }
    }

    /// <summary>Mix channels (design §14). Volumes are plain AudioSource scaling: no AudioMixer asset exists.</summary>
    public enum AudioChannel { Master = 0, Engine = 1, Environment = 2, Effects = 3, Music = 4, Ui = 5 }

    /// <summary>
    /// Process-wide mix state shared by every audio component: channel volumes (set by AudioSettingsApplier),
    /// the environment-bed duck driven by the engine (side-chain, design §14), the global threat low-pass
    /// that PoliceAudio publishes (sources without a filter of their own get it through <see cref="MuffledSource"/>)
    /// and how far the rider is inside a tunnel.
    /// </summary>
    public static class AudioMix
    {
        const int ChannelCount = 6;
        static readonly float[] volumes = { 1f, 1f, 1f, 1f, 1f, 1f };

        /// <summary>Multiplier applied to the environment bed (wind/rain/traffic); the engine side-chain lowers it at high rpm.</summary>
        public static float EnvironmentDuck = 1f;
        /// <summary>Low-pass cutoff every non-siren component clamps its own filter to (22 kHz = none). Written by PoliceAudio.</summary>
        public static float GlobalLowpassHz = 22000f;
        /// <summary>0 in the open .. 1 inside a tunnel, smoothed over the portal. Written by BikeAudio; the listener's reverb and the thunder read it.</summary>
        public static float Tunnel01 = 0f;
        /// <summary>True while the master volume is applied through AudioListener.volume (so channel levels must not include it twice).</summary>
        public static bool MasterOnListener = true;

        public static float Get(AudioChannel c) => volumes[(int)c];
        public static void Set(AudioChannel c, float v) { volumes[(int)c] = Mathf.Clamp01(v); }

        /// <summary>Effective level for a channel: channel × master (master omitted when it lives on the listener).</summary>
        public static float Level(AudioChannel c)
        {
            float v = volumes[(int)c];
            if (c != AudioChannel.Master && !MasterOnListener) v *= volumes[0];
            return v;
        }

        /// <summary>Environment level including the engine duck.</summary>
        public static float EnvironmentLevel => Level(AudioChannel.Environment) * EnvironmentDuck;

        public static void Reset()
        {
            for (int i = 0; i < ChannelCount; i++) volumes[i] = 1f;
            EnvironmentDuck = 1f; GlobalLowpassHz = 22000f; Tunnel01 = 0f; MasterOnListener = true;
        }
    }
}

using NoHesi.Core.Audio;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>
    /// What the whole mix goes through at the AudioListener: the tunnel echo (design §5.3 / §14), an
    /// AudioReverbFilter that fades in with <see cref="AudioMix.Tunnel01"/>, and after it the Core
    /// <see cref="OutputLimiter"/>, which keeps the sum of engine, wind, traffic and sirens from clipping. There is
    /// no AudioMixer asset, so this object is the master bus. <see cref="AudioRig.EnsureListener"/> adds it.
    /// UI sounds bypass it.
    /// </summary>
    // Filters on one object run in component order. Required components are added before this one, so the limiter
    // (this component's OnAudioFilterRead) sits behind the reverb and holds the sum of both.
    [RequireComponent(typeof(AudioListener), typeof(AudioReverbFilter))]
    [DisallowMultipleComponent]
    public sealed class ListenerMix : MonoBehaviour
    {
        [Header("Limiter")]
        [Tooltip("Limit the summed output so several loud sources together cannot clip.")] public bool limiterEnabled = true;
        [Tooltip("Peak level (0..1) above which the mix is turned down; quieter mixes pass untouched.")] [Range(0.3f, 0.98f)] public float limiterThreshold = 0.8f;
        [Tooltip("Time constant of the gain coming down (s).")] public float limiterAttackS = 0.002f;
        [Tooltip("Time constant of the gain recovering (s). Short values pump.")] public float limiterReleaseS = 0.25f;

        [Header("Tunnel reverb")]
        [Tooltip("Reverb on everything inside tunnels.")] public bool tunnelReverb = true;
        [Tooltip("Reverb level inside a tunnel (0..1).")] [Range(0f, 1f)] public float tunnelWet = 0.6f;
        [Tooltip("Level left of the direct sound inside a tunnel (0..1): the reverb adds energy of its own.")] [Range(0f, 1f)] public float tunnelDry = 0.85f;
        [Tooltip("Reverberation time (s) of a concrete tube.")] [Range(0.1f, 10f)] public float tunnelDecayS = 2.8f;
        [Tooltip("High-frequency decay relative to that (0.1..2); below 1 the tail gets duller.")] [Range(0.1f, 2f)] public float tunnelDecayHfRatio = 0.55f;
        [Tooltip("Delay of the first wall reflections (s).")] [Range(0f, 0.3f)] public float tunnelReflectionsDelayS = 0.025f;
        [Tooltip("Tunnel amounts below this switch the reverb filter off, so it costs nothing in the open.")] [Range(0f, 0.1f)] public float tunnelCutoff01 = 0.004f;

        readonly OutputLimiter limiter = new OutputLimiter();
        AudioReverbFilter reverb;
        volatile int sampleRate = 48000;
        volatile bool limiting;
        float appliedTunnel = -1f;

        public OutputLimiter Limiter => limiter;
        /// <summary>The tunnel reverb filter; disabled outside tunnels.</summary>
        public AudioReverbFilter Reverb => reverb;

        /// <summary>Puts the master stage on a listener once (null is ignored).</summary>
        public static ListenerMix Attach(AudioListener listener)
        {
            if (listener == null) return null;
            var mix = listener.GetComponent<ListenerMix>();
            return mix != null ? mix : listener.gameObject.AddComponent<ListenerMix>();
        }

        void Awake()
        {
            reverb = GetComponent<AudioReverbFilter>();
            reverb.enabled = false;
            reverb.reverbPreset = AudioReverbPreset.User;
        }

        void OnEnable()
        {
            AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
            OnAudioConfigurationChanged(false);
            appliedTunnel = -1f;
            limiter.Reset();
            Apply();
        }

        void OnDisable()
        {
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            limiting = false;
            if (reverb != null) reverb.enabled = false;
        }

        void OnAudioConfigurationChanged(bool deviceWasChanged) { sampleRate = Mathf.Max(8000, AudioSettings.outputSampleRate); }

        void LateUpdate() { Apply(); }

        void Apply()
        {
            limiter.Configure(limiterThreshold, limiterAttackS, limiterReleaseS);
            limiting = limiterEnabled;

            float tunnel = tunnelReverb ? Mathf.Clamp01(AudioMix.Tunnel01) : 0f;
            bool on = tunnel > tunnelCutoff01;
            if (reverb.enabled != on) { reverb.enabled = on; appliedTunnel = -1f; }
            if (!on || Mathf.Abs(tunnel - appliedTunnel) < 0.002f) return;
            appliedTunnel = tunnel;
            reverb.dryLevel = MixMath.GainToMillibels(Mathf.Lerp(1f, tunnelDry, tunnel));
            reverb.room = MixMath.GainToMillibels(tunnelWet * tunnel);
            reverb.roomHF = -600f;
            reverb.decayTime = tunnelDecayS;
            reverb.decayHFRatio = tunnelDecayHfRatio;
            reverb.reflectionsLevel = -300f;
            reverb.reflectionsDelay = tunnelReflectionsDelayS;
            reverb.reverbLevel = 0f;
            reverb.reverbDelay = 0.04f;
            reverb.diffusion = 70f;
            reverb.density = 100f;
        }

        // Audio thread. No allocation, no Unity API.
        void OnAudioFilterRead(float[] data, int channels)
        {
            if (limiting) limiter.Process(data, channels, sampleRate);
        }
    }
}

using System;
using NoHesi.Core;
using NoHesi.Core.Audio;
using NoHesi.Environment;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>Inspector mirror of <see cref="WeatherAudioModel.Settings"/>.</summary>
    [Serializable]
    public sealed class WeatherAudioTuning
    {
        static readonly WeatherAudioModel.Settings D = WeatherAudioModel.Settings.Default;
        [Header("Thunder")]
        [Tooltip("Speed of sound (m/s): thunder follows its flash by distance / this. Design §5.6.")] public float speedOfSoundMs = D.SpeedOfSoundMs;
        [Tooltip("Strike distance (m) at and below which thunder plays at the near gain.")] public float nearDistanceM = D.NearDistanceM;
        [Tooltip("Strike distance (m) at and beyond which thunder plays at the far gain.")] public float farDistanceM = D.FarDistanceM;
        [Tooltip("Gain of a near strike (0..1).")] [Range(0f, 1f)] public float nearGain = D.NearGain;
        [Tooltip("Gain of a distant strike (0..1).")] [Range(0f, 1f)] public float farGain = D.FarGain;
        [Tooltip("Low-pass cutoff of a near crack (Hz).")] public float nearCutoffHz = D.NearCutoffHz;
        [Tooltip("Low-pass cutoff of a distant rumble (Hz).")] public float farCutoffHz = D.FarCutoffHz;
        [Tooltip("Lowest playback pitch of a strike.")] public float pitchMin = D.PitchMin;
        [Tooltip("Highest playback pitch of a strike.")] public float pitchMax = D.PitchMax;
        [Header("Visor droplet ticks (first person)")]
        [Tooltip("Ticks per second at full rain.")] public float ticksPerSecondAtFull = D.TicksPerSecondAtFull;
        [Tooltip("Rain amount (IWeatherState.VisorDroplets) below which no tick plays.")] [Range(0f, 1f)] public float tickMinAmount = D.TickMinAmount;
        [Tooltip("Quietest tick (0..1).")] [Range(0f, 1f)] public float tickGainMin = D.TickGainMin;
        [Tooltip("Loudest tick (0..1).")] [Range(0f, 1f)] public float tickGainMax = D.TickGainMax;
        [Tooltip("Most ticks started in one frame.")] [Range(1, 8)] public int maxTicksPerStep = D.MaxTicksPerStep;

        public WeatherAudioModel.Settings ToSettings() => new WeatherAudioModel.Settings
        {
            SpeedOfSoundMs = speedOfSoundMs,
            NearDistanceM = nearDistanceM, FarDistanceM = Mathf.Max(nearDistanceM + 1f, farDistanceM),
            NearGain = nearGain, FarGain = farGain, NearCutoffHz = nearCutoffHz, FarCutoffHz = farCutoffHz,
            PitchMin = Mathf.Min(pitchMin, pitchMax), PitchMax = Mathf.Max(pitchMin, pitchMax),
            TicksPerSecondAtFull = ticksPerSecondAtFull, TickMinAmount = tickMinAmount,
            TickGainMin = Mathf.Min(tickGainMin, tickGainMax), TickGainMax = Mathf.Max(tickGainMin, tickGainMax),
            MaxTicksPerStep = maxTicksPerStep,
        };
    }

    /// <summary>
    /// Weather one-shots: thunder for every lightning strike of the <see cref="WeatherSystem"/>, delayed by the
    /// strike's distance over the speed of sound and duller the further away it was (design §5.6), and the
    /// individual ticks of rain droplets on the visor in first person (design §14). The timing lives in the Core
    /// <see cref="WeatherAudioModel"/>; this component subscribes to WeatherSystem.LightningStruck and plays what
    /// the model reports from a small pool of sources. Works without a weather system (silent).
    /// </summary>
    public sealed class WeatherAudio : MonoBehaviour
    {
        [Header("Levels")]
        [Tooltip("Thunder level before the Environment channel.")] public float thunderGain = 0.9f;
        [Tooltip("Visor tick level before the Environment channel.")] public float tickGain = 0.3f;
        [Tooltip("Thunder level left inside a tunnel (0..1).")] [Range(0f, 1f)] public float thunderTunnelFactor = 0.35f;
        [Tooltip("Thunder low-pass cutoff inside a tunnel (Hz): only the rumble gets through the rock.")] public float thunderTunnelCutoffHz = 500f;
        [Tooltip("Thunderclaps that can overlap (a new strike restarts the oldest voice).")] [Range(1, 4)] public int thunderVoices = 2;
        [Tooltip("Playback pitches of the tick voices; each tick picks one at random.")] public float[] tickPitches = { 0.85f, 1f, 1.22f };

        [Header("View")]
        [Tooltip("Auto: ticks only while the camera reports first person (ICameraViewSource, else the saved camera mode).")] public AudioViewMode viewMode = AudioViewMode.Auto;
        [Tooltip("Seed of the pitch / gain / pan variation.")] public int seed = 31;

        [Header("Model")]
        public WeatherAudioTuning tuning = new WeatherAudioTuning();

        WeatherAudioModel model;
        WeatherSystem subscribedTo;
        AudioSource[] thunderSources;
        AudioLowPassFilter[] thunderFilters;
        AudioSource[] tickSources;
        AudioClip tickClip;
        int nextThunderVoice;
        bool built;

        public WeatherAudioModel Model => model;
        /// <summary>True while subscribed to a WeatherSystem's LightningStruck event.</summary>
        public bool IsSubscribed => subscribedTo != null;
        public int ThunderPlayed { get; private set; }
        public int TicksPlayed { get; private set; }
        public float LastThunderGain { get; private set; }
        public float LastThunderCutoffHz { get; private set; }

        void Awake() { Build(); }

        void Build()
        {
            if (built) return;
            built = true;
            int variants = tickPitches != null && tickPitches.Length > 0 ? tickPitches.Length : 1;
            model = new WeatherAudioModel(tuning.ToSettings(), variants, seed);
            int voices = Mathf.Clamp(thunderVoices, 1, 4);
            thunderSources = new AudioSource[voices];
            thunderFilters = new AudioLowPassFilter[voices];
            for (int i = 0; i < voices; i++)
            {
                thunderSources[i] = AudioSourceFactory.Create(transform, "Thunder" + i, null, false, 0f);
                thunderFilters[i] = thunderSources[i].gameObject.AddComponent<AudioLowPassFilter>();
                thunderFilters[i].lowpassResonanceQ = 1f;
            }
            tickSources = new AudioSource[variants];
            for (int i = 0; i < variants; i++)
            {
                tickSources[i] = MuffledSource.Attach(AudioSourceFactory.Create(transform, "VisorTick" + i, null, false, 0f));
                tickSources[i].pitch = tickPitches != null && i < tickPitches.Length ? Mathf.Clamp(tickPitches[i], 0.3f, 3f) : 1f;
            }
        }

        void OnEnable()
        {
            Subscribe();
            ProceduralAudio.ClipsRestored += FetchClips;
            FetchClips();
        }

        void OnDisable()
        {
            Unsubscribe();
            ProceduralAudio.ClipsRestored -= FetchClips;
        }

        void FetchClips()
        {
            tickClip = ProceduralAudio.DropletTick();
            var thunder = ProceduralAudio.Thunder();
            for (int i = 0; i < thunderSources.Length; i++) AudioSourceFactory.SetClip(thunderSources[i], thunder);
        }

        void Subscribe()
        {
            var ws = GameServices.Weather as WeatherSystem;
            if (ReferenceEquals(ws, subscribedTo)) return;
            Unsubscribe();
            if (ws == null) return;
            ws.LightningStruck += OnLightning;
            subscribedTo = ws;
        }

        void Unsubscribe()
        {
            if (subscribedTo != null) subscribedTo.LightningStruck -= OnLightning;
            subscribedTo = null;
        }

        /// <summary>A lightning strike at this distance (m): its thunder is queued (WeatherSystem.LightningStruck calls this).</summary>
        public void OnLightning(float distanceM)
        {
            if (!built) Build();
            model.OnLightning(distanceM);
        }

        bool FirstPerson()
        {
            if (viewMode == AudioViewMode.FirstPerson) return true;
            if (viewMode == AudioViewMode.ThirdPerson) return false;
            var view = GameServices.Get<ICameraViewSource>();
            if (view != null) return view.Mode == CameraMode.FirstPerson;
            var save = GameServices.Save;
            return save != null && save.Data != null && save.Data.settings != null && save.Data.settings.cameraMode == CameraMode.FirstPerson;
        }

        void LateUpdate()
        {
            // The weather system may be created after this component, or replaced with the scene.
            if (subscribedTo == null || !ReferenceEquals(GameServices.Weather, subscribedTo)) Subscribe();
            model.Config = tuning.ToSettings();
            var weather = GameServices.Weather;
            float droplets = weather != null ? weather.VisorDroplets : 0f;
            model.Step(Time.deltaTime, droplets, FirstPerson());
            float env = AudioMix.EnvironmentLevel;

            for (int i = 0; i < model.DueThunderCount; i++)
            {
                var th = model.DueThunder(i);
                int v = nextThunderVoice;
                nextThunderVoice = (nextThunderVoice + 1) % thunderSources.Length;
                float tunnel = AudioMix.Tunnel01;
                LastThunderGain = Mathf.Clamp01(th.Gain * thunderGain * Mathf.Lerp(1f, thunderTunnelFactor, tunnel));
                LastThunderCutoffHz = Mathf.Min(Mathf.Lerp(th.CutoffHz, Mathf.Min(th.CutoffHz, thunderTunnelCutoffHz), tunnel), AudioMix.GlobalLowpassHz);
                thunderFilters[v].cutoffFrequency = LastThunderCutoffHz;
                var src = thunderSources[v];
                src.pitch = Mathf.Clamp(th.Pitch, 0.3f, 3f);
                src.volume = Mathf.Clamp01(LastThunderGain * env);
                src.Stop();
                src.Play();
                ThunderPlayed++;
            }

            for (int i = 0; i < model.DueTickCount; i++)
            {
                var tick = model.DueTick(i);
                var src = tickSources[Mathf.Clamp(tick.Variant, 0, tickSources.Length - 1)];
                src.panStereo = tick.Pan;
                src.PlayOneShot(tickClip, Mathf.Clamp01(tick.Gain * tickGain * env));
                TicksPlayed++;
            }
        }
    }
}

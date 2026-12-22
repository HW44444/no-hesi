using NoHesi.Core;
using NoHesi.Core.Audio;
using NoHesi.Environment;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>Which view the wind/rain audio assumes.</summary>
    public enum AudioViewMode { Auto, ThirdPerson, FirstPerson }

    /// <summary>
    /// Everything on the bike that is not the engine: wind (speed-cubed gain, speed-opened low-pass, flutter, and in
    /// first person the helmet's muffling and its 180 Hz resonance), tyre rolling noise, dry squeal / wet hiss from
    /// slip × load, the front wheel spinning down in a wheelie and chirping as it lands, suspension bump thuds and the
    /// rain-on-helmet bed from <see cref="IWeatherState"/>. Bumps and touchdowns are detected in FixedUpdate, where the
    /// suspension telemetry changes, and played with the next frame. Also publishes how far the rider is inside a tunnel
    /// (<see cref="AudioMix.Tunnel01"/>). All sources are non-spatial: they describe what the rider hears.
    /// Models: <see cref="WindModel"/>, <see cref="TyreSoundModel"/>.
    /// </summary>
    public sealed class BikeAudio : MonoBehaviour
    {
        [Header("Levels")]
        [Tooltip("Wind bed level before the Environment channel.")] public float windGain = 0.85f;
        [Tooltip("Helmet resonance level in first person (a 180 Hz boom that follows the wind), before the Environment channel.")] public float helmetResonanceGain = 0.5f;
        [Tooltip("Tyre rolling bed level.")] public float rollGain = 0.45f;
        [Tooltip("Dry squeal level.")] public float squealGain = 0.4f;
        [Tooltip("Wet hiss level.")] public float hissGain = 0.5f;
        [Tooltip("Suspension bump one-shot level.")] public float bumpGain = 0.6f;
        [Tooltip("Level of the free front wheel spinning down while it is off the ground.")] public float wheelSpinGain = 0.6f;
        [Tooltip("Level of the front tyre's chirp when it touches down slower than the road.")] public float touchdownChirpGain = 0.5f;
        [Tooltip("Rain-on-helmet bed level at full rain intensity.")] public float rainGain = 0.6f;
        [Tooltip("Shape of the rain level over the apparent rain intensity: level = intensity ^ this. 0.5 = the physical one (many drops add up like noise): a downpour is 58 % at a standstill, 73 % at 100 km/h and 100 % at 300 km/h. 1 = proportional: quiet until the bike is fast.")] [Range(0.1f, 2f)] public float rainLevelExponent = 0.5f;
        [Tooltip("Rain level multiplier in first person (drops hit the visor).")] public float rainFirstPersonBoost = 1.5f;
        [Tooltip("Rain level left inside tunnels (design: tunnel entry cuts the rain): what still drums on the portal and the tyres bring in.")] [Range(0f, 1f)] public float rainTunnelFactor = 0.1f;
        [Tooltip("Smoothing rate of the rain level (1/s).")] public float rainSmoothing = 8f;
        [Tooltip("Rain low-pass cutoff in third person (Hz).")] public float rainCutoffHz = 9000f;
        [Tooltip("Rain low-pass cutoff in first person: the helmet dulls the crackle (Hz).")] public float rainHelmetCutoffHz = 5000f;
        [Tooltip("Seconds between road samples used for the tunnel check (only when the weather service does not report the tunnel itself).")] public float roadSampleIntervalS = 0.1f;
        [Tooltip("How fast the tunnel amount follows that check (1/s).")] public float tunnelSmoothing = 3f;

        [Header("View")]
        [Tooltip("Auto = ICameraViewSource service if registered, else the saved cameraMode setting.")] public AudioViewMode viewMode = AudioViewMode.Auto;

        [Header("Models")]
        public WindTuning wind = new WindTuning();
        public TyreSoundTuning tyres = new TyreSoundTuning();

        IPlayerMotorcycle player;
        WindModel windModel;
        TyreSoundModel tyreModel;
        AudioSource windSrc, helmetSrc, rollSrc, squealSrc, hissSrc, spinSrc, rainSrc;
        OneShotPool bumps;
        AudioLowPassFilter windLowpass, rainLowpass;
        AudioClip bumpClip, chirpClip;
        float pendingBump, pendingChirp;      // strongest since the last frame
        float roadTimer, tunnel01, rainLevelSmooth;
        bool inTunnel;
        bool built;

        public WindModel Wind => windModel;
        public TyreSoundModel Tyres => tyreModel;
        public AudioSource WindSource => windSrc;
        public AudioSource RollSource => rollSrc;
        public AudioSource SquealSource => squealSrc;
        public AudioSource HissSource => hissSrc;
        public AudioSource RainSource => rainSrc;
        public AudioSource HelmetSource => helmetSrc;
        public AudioSource WheelSpinSource => spinSrc;
        public int BumpsPlayed { get; private set; }
        public int ChirpsPlayed { get; private set; }
        public bool FirstPerson { get; private set; }
        /// <summary>0 in the open .. 1 inside a tunnel, smoothed (what <see cref="AudioMix.Tunnel01"/> gets).</summary>
        public float Tunnel01 => tunnel01;

        void Awake() { Build(); }

        void OnEnable()
        {
            if (player == null) player = GameServices.Player;
            ProceduralAudio.ClipsRestored += FetchAndPlay;
            FetchAndPlay();
        }

        void OnDisable()
        {
            ProceduralAudio.ClipsRestored -= FetchAndPlay;
            AudioSourceFactory.Stop(windSrc); AudioSourceFactory.Stop(helmetSrc); AudioSourceFactory.Stop(rollSrc); AudioSourceFactory.Stop(squealSrc);
            AudioSourceFactory.Stop(hissSrc); AudioSourceFactory.Stop(spinSrc); AudioSourceFactory.Stop(rainSrc);
            pendingBump = pendingChirp = 0f;
            tunnel01 = 0f; AudioMix.Tunnel01 = 0f;
        }

        /// <summary>Takes the current clips (overrides, or rebuilt after an audio device change) and starts the loops.</summary>
        void FetchAndPlay()
        {
            bumpClip = ProceduralAudio.SuspensionBump();
            chirpClip = ProceduralAudio.TyreChirp();
            AudioSourceFactory.PlayLoop(windSrc, ProceduralAudio.Wind());
            AudioSourceFactory.PlayLoop(helmetSrc, ProceduralAudio.HelmetBoom());
            AudioSourceFactory.PlayLoop(rollSrc, ProceduralAudio.TyreRoll());
            AudioSourceFactory.PlayLoop(squealSrc, ProceduralAudio.Squeal());
            AudioSourceFactory.PlayLoop(hissSrc, ProceduralAudio.Hiss());
            AudioSourceFactory.PlayLoop(spinSrc, ProceduralAudio.WheelWhirr());
            AudioSourceFactory.PlayLoop(rainSrc, ProceduralAudio.Rain());
        }

        void Build()
        {
            if (built) return;
            built = true;
            windModel = new WindModel(wind.ToSettings());
            tyreModel = new TyreSoundModel(tyres.ToSettings());
            var windGo = new GameObject("Wind");
            windGo.transform.SetParent(transform, false);
            windSrc = AudioSourceFactory.Add(windGo, null, true, 0f, priority: AudioSourceFactory.PriorityBike);
            windLowpass = windGo.AddComponent<AudioLowPassFilter>();
            windLowpass.cutoffFrequency = windModel.Config.CutoffMinHz;
            windLowpass.lowpassResonanceQ = 1f;
            helmetSrc = Loop("HelmetResonance");
            rollSrc = Loop("TyreRoll");
            squealSrc = Loop("TyreSqueal");
            hissSrc = Loop("TyreHiss");
            spinSrc = Loop("FrontWheelSpin");
            bumps = new OneShotPool(transform, "Suspension", 3);
            var rainGo = new GameObject("Rain");
            rainGo.transform.SetParent(transform, false);
            rainSrc = AudioSourceFactory.Add(rainGo, null, true, 0f, priority: AudioSourceFactory.PriorityBed);
            rainLowpass = rainGo.AddComponent<AudioLowPassFilter>();
            rainLowpass.cutoffFrequency = rainCutoffHz;
            rainLowpass.lowpassResonanceQ = 1f;
        }

        AudioSource Loop(string sourceName) => MuffledSource.Attach(AudioSourceFactory.Create(transform, sourceName, null, true, 0f, priority: AudioSourceFactory.PriorityBike));

        TyreSoundModel.Input TyreInput(in MotorcycleTelemetry t) => new TyreSoundModel.Input
        {
            SpeedMs = t.SpeedMs, FrontSlip = t.FrontSlip, RearSlip = t.RearSlip,
            FrontLoadN = t.FrontLoadN, RearLoadN = t.RearLoadN,
            Wetness = t.Wetness,                 // under the wheels: a tunnel deck is drier than the weather says, and the grip follows it
            FrontGrounded = t.FrontGrounded, RearGrounded = t.RearGrounded,
            SuspensionFront01 = t.SuspensionFront01, SuspensionRear01 = t.SuspensionRear01,
            FrontWheelSpeedMs = t.FrontWheelSpeedMs,
        };

        void FixedUpdate()
        {
            // The controller (execution order -100) has published this step's telemetry already.
            if (player == null) return;
            tyreModel.StepContact(TyreInput(player.Telemetry), Time.fixedDeltaTime);
            if (tyreModel.BumpTriggered) pendingBump = Mathf.Max(pendingBump, tyreModel.BumpGain);
            if (tyreModel.ChirpTriggered) pendingChirp = Mathf.Max(pendingChirp, tyreModel.ChirpGain);
        }

        /// <summary>Tunnel amount: the weather system's own (smoothed over the portal), else a road sample every few frames.</summary>
        void UpdateTunnel(WeatherSystem weatherSystem, float dt)
        {
            if (weatherSystem != null) tunnel01 = weatherSystem.Tunnel01;
            else
            {
                roadTimer -= dt;
                if (roadTimer <= 0f)
                {
                    roadTimer = Mathf.Max(0.02f, roadSampleIntervalS);
                    var road = GameServices.Road;
                    inTunnel = false;
                    if (road != null && player.Transform != null)
                    {
                        var sample = road.Sample(player.Transform.position);
                        inTunnel = sample.Valid && sample.InTunnel;
                    }
                }
                tunnel01 = MathUtil.Damp(tunnel01, inTunnel ? 1f : 0f, tunnelSmoothing, dt);
            }
            AudioMix.Tunnel01 = tunnel01;
        }

        bool ResolveFirstPerson(out float tuck)
        {
            tuck = 0f;
            if (viewMode == AudioViewMode.FirstPerson) return true;
            if (viewMode == AudioViewMode.ThirdPerson) return false;
            var view = GameServices.Get<ICameraViewSource>();
            if (view != null) { tuck = Mathf.Clamp01(view.Tuck01); return view.Mode == CameraMode.FirstPerson; }
            var save = GameServices.Save;
            if (save != null && save.Data != null && save.Data.settings != null) return save.Data.settings.cameraMode == CameraMode.FirstPerson;
            return false;
        }

        void LateUpdate()
        {
            if (player == null) { player = GameServices.Player; if (player == null) { Silence(); return; } }
            float dt = Time.deltaTime;
            var t = player.Telemetry;
            FirstPerson = ResolveFirstPerson(out float tuck);
            float env = AudioMix.EnvironmentLevel;
            float cutoffCap = AudioMix.GlobalLowpassHz;

            // ---- wind
            float speed = player.Velocity.magnitude;
            windModel.Step(speed, FirstPerson, tuck, dt);
            windSrc.volume = Mathf.Clamp01(windModel.Gain * windGain * env);
            windSrc.pitch = windModel.Pitch;
            windSrc.panStereo = windModel.Pan;
            windLowpass.cutoffFrequency = Mathf.Min(windModel.CutoffHz, cutoffCap);
            helmetSrc.volume = Mathf.Clamp01(windModel.ResonanceGain * helmetResonanceGain * env);

            // ---- tyres
            tyreModel.Step(TyreInput(t), dt);
            float fx = AudioMix.Level(AudioChannel.Effects);
            rollSrc.volume = Mathf.Clamp01(tyreModel.RollGain * rollGain * env);
            rollSrc.pitch = tyreModel.RollPitch;
            squealSrc.volume = Mathf.Clamp01(tyreModel.SquealGain * squealGain * fx);
            squealSrc.pitch = tyreModel.SquealPitch;
            hissSrc.volume = Mathf.Clamp01(tyreModel.HissGain * hissGain * fx);
            spinSrc.volume = Mathf.Clamp01(tyreModel.FrontSpinGain * wheelSpinGain * fx);
            spinSrc.pitch = tyreModel.FrontSpinPitch;
            if (pendingBump > 0f)
            {
                bumps.Play(bumpClip, pendingBump * bumpGain * fx, Mathf.Lerp(1.1f, 0.85f, pendingBump));
                BumpsPlayed++;
                pendingBump = 0f;
            }
            if (pendingChirp > 0f)
            {
                bumps.Play(chirpClip, pendingChirp * touchdownChirpGain * fx, Mathf.Lerp(0.9f, 1.15f, pendingChirp));
                ChirpsPlayed++;
                pendingChirp = 0f;
            }

            // ---- rain: the shower outside, cut by the tunnel over the portal (RainIntensity itself is already 0 in there, in one step)
            var weather = GameServices.Weather;
            var weatherSystem = weather as WeatherSystem;
            UpdateTunnel(weatherSystem, dt);
            float rain = weatherSystem != null ? weatherSystem.OpenAirRainIntensity : (weather != null ? weather.RainIntensity : 0f);
            float rainLevel = WeatherAudioModel.RainBedLevel(rain, rainLevelExponent) * rainGain * (FirstPerson ? rainFirstPersonBoost : 1f) * Mathf.Lerp(1f, rainTunnelFactor, tunnel01);
            rainLevelSmooth = MathUtil.Damp(rainLevelSmooth, rainLevel, rainSmoothing, dt);
            rainSrc.volume = Mathf.Clamp01(rainLevelSmooth * env);
            rainSrc.pitch = Mathf.Lerp(0.9f, 1.15f, Mathf.Clamp01(speed / 60f));
            rainLowpass.cutoffFrequency = Mathf.Min(FirstPerson ? rainHelmetCutoffHz : rainCutoffHz, cutoffCap);
        }

        void Silence()
        {
            windSrc.volume = 0f; helmetSrc.volume = 0f; spinSrc.volume = 0f; rollSrc.volume = 0f; squealSrc.volume = 0f; hissSrc.volume = 0f; rainSrc.volume = 0f;
        }
    }
}

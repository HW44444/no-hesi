using NoHesi.Core;
using NoHesi.Core.Audio;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>Which view the wind/rain audio assumes.</summary>
    public enum AudioViewMode { Auto, ThirdPerson, FirstPerson }

    /// <summary>
    /// Everything on the bike that is not the engine: wind (speed-cubed gain, speed-opened low-pass, helmet
    /// muffling and flutter in first person), tyre rolling noise, dry squeal / wet hiss from slip × load,
    /// suspension bump thuds and the rain-on-helmet bed from <see cref="IWeatherState"/>. All sources are
    /// non-spatial: they describe what the rider hears. Models: <see cref="WindModel"/>, <see cref="TyreSoundModel"/>.
    /// </summary>
    public sealed class BikeAudio : MonoBehaviour
    {
        [Header("Levels")]
        [Tooltip("Wind bed level before the Environment channel.")] public float windGain = 0.9f;
        [Tooltip("Tyre rolling bed level.")] public float rollGain = 0.45f;
        [Tooltip("Dry squeal level.")] public float squealGain = 0.7f;
        [Tooltip("Wet hiss level.")] public float hissGain = 0.5f;
        [Tooltip("Suspension bump one-shot level.")] public float bumpGain = 0.6f;
        [Tooltip("Rain-on-helmet bed level at full rain intensity.")] public float rainGain = 0.6f;
        [Tooltip("Rain level multiplier in first person (drops hit the visor).")] public float rainFirstPersonBoost = 1.5f;
        [Tooltip("Rain level multiplier inside tunnels (design: tunnel entry cuts the rain).")] [Range(0f, 1f)] public float rainTunnelFactor = 0.15f;
        [Tooltip("Rain low-pass cutoff in third person (Hz).")] public float rainCutoffHz = 9000f;
        [Tooltip("Rain low-pass cutoff in first person: the helmet dulls the crackle (Hz).")] public float rainHelmetCutoffHz = 5000f;
        [Tooltip("Seconds between road samples used for the tunnel check.")] public float roadSampleIntervalS = 0.1f;

        [Header("View")]
        [Tooltip("Auto = ICameraViewSource service if registered, else the saved cameraMode setting.")] public AudioViewMode viewMode = AudioViewMode.Auto;

        [Header("Models")]
        public WindTuning wind = new WindTuning();
        public TyreSoundTuning tyres = new TyreSoundTuning();

        IPlayerMotorcycle player;
        WindModel windModel;
        TyreSoundModel tyreModel;
        AudioSource windSrc, rollSrc, squealSrc, hissSrc, bumpSrc, rainSrc;
        AudioLowPassFilter windLowpass, rainLowpass;
        AudioClip bumpClip;
        float roadTimer;
        bool inTunnel;
        bool built;

        public WindModel Wind => windModel;
        public TyreSoundModel Tyres => tyreModel;
        public AudioSource WindSource => windSrc;
        public AudioSource RollSource => rollSrc;
        public AudioSource SquealSource => squealSrc;
        public AudioSource HissSource => hissSrc;
        public AudioSource RainSource => rainSrc;
        public bool FirstPerson { get; private set; }
        public bool InTunnel => inTunnel;

        void Awake() { Build(); }

        void OnEnable()
        {
            if (player == null) player = GameServices.Player;
            AudioSourceFactory.EnsurePlaying(windSrc);
            AudioSourceFactory.EnsurePlaying(rollSrc);
            AudioSourceFactory.EnsurePlaying(squealSrc);
            AudioSourceFactory.EnsurePlaying(hissSrc);
            AudioSourceFactory.EnsurePlaying(rainSrc);
        }

        void OnDisable()
        {
            AudioSourceFactory.Stop(windSrc); AudioSourceFactory.Stop(rollSrc); AudioSourceFactory.Stop(squealSrc);
            AudioSourceFactory.Stop(hissSrc); AudioSourceFactory.Stop(rainSrc);
        }

        void Build()
        {
            if (built) return;
            built = true;
            windModel = new WindModel(wind.ToSettings());
            tyreModel = new TyreSoundModel(tyres.ToSettings());
            var windGo = new GameObject("Wind");
            windGo.transform.SetParent(transform, false);
            windSrc = AudioSourceFactory.Add(windGo, ProceduralAudio.Wind(), true, 0f);
            windLowpass = windGo.AddComponent<AudioLowPassFilter>();
            windLowpass.cutoffFrequency = windModel.Config.CutoffMinHz;
            windLowpass.lowpassResonanceQ = 1f;
            rollSrc = AudioSourceFactory.Create(transform, "TyreRoll", ProceduralAudio.TyreRoll(), true, 0f);
            squealSrc = AudioSourceFactory.Create(transform, "TyreSqueal", ProceduralAudio.Squeal(), true, 0f);
            hissSrc = AudioSourceFactory.Create(transform, "TyreHiss", ProceduralAudio.Hiss(), true, 0f);
            bumpSrc = AudioSourceFactory.Create(transform, "SuspensionBumps", null, false, 0f);
            bumpClip = ProceduralAudio.SuspensionBump();
            var rainGo = new GameObject("Rain");
            rainGo.transform.SetParent(transform, false);
            rainSrc = AudioSourceFactory.Add(rainGo, ProceduralAudio.Rain(), true, 0f);
            rainLowpass = rainGo.AddComponent<AudioLowPassFilter>();
            rainLowpass.cutoffFrequency = rainCutoffHz;
            rainLowpass.lowpassResonanceQ = 1f;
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

            // ---- tyres
            var weather = GameServices.Weather;
            float wetness = weather != null ? weather.Wetness : t.Wetness;
            var tin = new TyreSoundModel.Input
            {
                SpeedMs = t.SpeedMs, FrontSlip = t.FrontSlip, RearSlip = t.RearSlip,
                FrontLoadN = t.FrontLoadN, RearLoadN = t.RearLoadN, Wetness = wetness,
                FrontGrounded = t.FrontGrounded, RearGrounded = t.RearGrounded,
                SuspensionFront01 = t.SuspensionFront01, SuspensionRear01 = t.SuspensionRear01,
            };
            tyreModel.Step(tin, dt);
            float fx = AudioMix.Level(AudioChannel.Effects);
            rollSrc.volume = Mathf.Clamp01(tyreModel.RollGain * rollGain * env);
            rollSrc.pitch = tyreModel.RollPitch;
            squealSrc.volume = Mathf.Clamp01(tyreModel.SquealGain * squealGain * fx);
            squealSrc.pitch = tyreModel.SquealPitch;
            hissSrc.volume = Mathf.Clamp01(tyreModel.HissGain * hissGain * fx);
            if (tyreModel.BumpTriggered && bumpClip != null)
            {
                bumpSrc.pitch = Mathf.Lerp(1.1f, 0.85f, tyreModel.BumpGain);
                bumpSrc.PlayOneShot(bumpClip, tyreModel.BumpGain * bumpGain * fx);
            }

            // ---- rain
            float rain = weather != null ? Mathf.Clamp01(weather.RainIntensity) : 0f;
            roadTimer -= dt;
            if (roadTimer <= 0f)
            {
                roadTimer = Mathf.Max(0.02f, roadSampleIntervalS);
                var road = GameServices.Road;
                if (road != null && player.Transform != null)
                {
                    var sample = road.Sample(player.Transform.position);
                    inTunnel = sample.Valid && sample.InTunnel;
                }
                else inTunnel = false;
            }
            float rainLevel = rain * rainGain * (FirstPerson ? rainFirstPersonBoost : 1f) * (inTunnel ? rainTunnelFactor : 1f);
            rainSrc.volume = Mathf.Clamp01(rainLevel * env);
            rainSrc.pitch = Mathf.Lerp(0.9f, 1.15f, Mathf.Clamp01(speed / 60f));
            rainLowpass.cutoffFrequency = Mathf.Min(FirstPerson ? rainHelmetCutoffHz : rainCutoffHz, cutoffCap);
        }

        void Silence()
        {
            windSrc.volume = 0f; rollSrc.volume = 0f; squealSrc.volume = 0f; hissSrc.volume = 0f; rainSrc.volume = 0f;
        }
    }
}

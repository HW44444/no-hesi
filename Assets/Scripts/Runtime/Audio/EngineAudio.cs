using NoHesi.Core;
using NoHesi.Core.Audio;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>
    /// The player's engine (design §14). By default it is synthesised in real time: an <see cref="EngineSynthFilter"/>
    /// streams the Core <see cref="EngineSynth"/> through OnAudioFilterRead (a per-cylinder pulse train with the
    /// bike's cylinder count and firing order, a resonant airbox band-pass and intake noise), driven every frame by
    /// <see cref="EngineSoundModel"/> from the bike's telemetry. On the Low quality preset (or when chosen in the
    /// Inspector) the cheaper fallback plays instead: four pre-rendered looping layers (low saw, mid harmonics,
    /// intake noise, exhaust rumble) pitched and gained by the same model behind one AudioLowPassFilter.
    /// Both paths share the one-shot gear clacks, exhaust pops, the limiter stutter and the environment duck.
    /// Non-spatial (spatial blend 0) and doppler-free because it is the listener's own bike.
    /// Add to the bike (or anywhere): it finds the controller on its parents or GameServices.Player.
    /// </summary>
    public sealed class EngineAudio : MonoBehaviour
    {
        /// <summary>How the engine tone is produced.</summary>
        public enum SynthesisMode
        {
            /// <summary>Real-time synthesis, except on the Low quality preset where the pre-rendered loops play.</summary>
            Auto,
            /// <summary>Always the real-time per-cylinder generator.</summary>
            RealTime,
            /// <summary>Always the four pre-rendered pitched loops.</summary>
            Loops,
        }

        [Header("Synthesis")]
        [Tooltip("Auto: real-time per-cylinder synthesis (OnAudioFilterRead), pre-rendered pitched loops on the Low quality preset. RealTime / Loops force one path.")] public SynthesisMode synthesis = SynthesisMode.Auto;
        [Tooltip("Level of the real-time voice (before the Engine channel volume and masterGain).")] public float synthGain = 1.1f;
        [Tooltip("Level of the real-time intake noise relative to intakeLayerGain.")] public float synthIntakeGain = 0.8f;

        [Header("Levels")]
        [Tooltip("Overall engine level before the Engine channel volume.")] public float masterGain = 0.85f;
        [Tooltip("Multiplier on the low saw layer.")] public float lowLayerGain = 1f;
        [Tooltip("Multiplier on the mid harmonic layer.")] public float midLayerGain = 0.8f;
        [Tooltip("Multiplier on the sub-octave rumble layer.")] public float rumbleLayerGain = 0.9f;
        [Tooltip("Multiplier on the intake noise layer.")] public float intakeLayerGain = 0.6f;
        [Tooltip("Gear clack one-shot level.")] public float clackGain = 0.5f;
        [Tooltip("Exhaust pop one-shot level.")] public float popGain = 0.6f;
        [Tooltip("Clutch chirp level on a gear change without a quickshifter.")] public float clutchChirpGain = 0.18f;
        [Tooltip("Pitch of the clutch chirp (the touchdown chirp of a tyre, played lower).")] [Range(0.3f, 2f)] public float clutchChirpPitch = 0.75f;
        [Tooltip("Sources the clacks, chirps and pops take in turn, so overlapping ones keep their own pitch.")] [Range(1, 8)] public int oneShotVoices = 4;
        [Tooltip("Spatial blend of the engine sources (0 = player's own bike).")] [Range(0f, 1f)] public float spatialBlend = 0f;
        [Tooltip("Side-chain: how much the environment bed is ducked at full throttle and redline (0.3 ≈ −3 dB).")] [Range(0f, 1f)] public float environmentDuck = 0.3f;
        [Tooltip("Play the engine even while the bike reports crashed (it keeps idling until the run ends).")] public bool runWhileCrashed = true;

        [Header("Model")]
        public EngineSoundTuning tuning = new EngineSoundTuning();

        MotorcycleController controller;
        IPlayerMotorcycle player;
        EngineSoundModel model;
        AudioSource[] layers;
        OneShotPool oneShots;
        AudioLowPassFilter lowpass;
        AudioClip clackClip, popClip, chirpClip;
        EngineSynthFilter synthFilter;
        AudioSource synthSource;
        bool usingSynth;
        float idleRpm = 1300f, redlineRpm = 14500f;
        string builtForStyle;
        bool built;

        public EngineSoundModel Model => model;
        public AudioSource Layer(int index) => layers != null && index >= 0 && index < layers.Length ? layers[index] : null;
        public AudioLowPassFilter Lowpass => lowpass;
        public bool HasPlayer => player != null;
        /// <summary>True while the real-time generator produces the engine tone (false: the loop layers do).</summary>
        public bool UsingRealTimeSynthesis => usingSynth;
        public EngineSynthFilter SynthFilter => synthFilter;

        void Awake()
        {
            Build();
        }

        void OnEnable()
        {
            ProceduralAudio.ClipsRestored += FetchAndPlay;
            Resolve();
            usingSynth = WantsRealTime();
            FetchAndPlay();
        }

        /// <summary>Takes the current clips (an override may have replaced one, a device change may have rebuilt them) and starts the active path.</summary>
        void FetchAndPlay()
        {
            clackClip = ProceduralAudio.GearClack();
            popClip = ProceduralAudio.ExhaustPop();
            chirpClip = ProceduralAudio.TyreChirp();
            AudioSourceFactory.SetClip(layers[EngineSoundModel.LayerIntake], ProceduralAudio.Intake());
            AudioSourceFactory.SetClip(synthSource, ProceduralAudio.EngineSynthCarrier());
            FetchTonalLayers();
            StartPath();
        }

        void OnDisable()
        {
            ProceduralAudio.ClipsRestored -= FetchAndPlay;
            AudioMix.EnvironmentDuck = 1f;          // no engine, nothing to duck the environment under
            if (layers != null) for (int i = 0; i < layers.Length; i++) AudioSourceFactory.Stop(layers[i]);
            if (synthFilter != null) synthFilter.Mute();
            AudioSourceFactory.Stop(synthSource);
        }

        /// <summary>Real-time synthesis unless the mode forces the loops or (Auto) the saved quality preset is Low.</summary>
        bool WantsRealTime()
        {
            if (synthesis == SynthesisMode.RealTime) return true;
            if (synthesis == SynthesisMode.Loops) return false;
            var save = GameServices.Save;
            return save == null || save.Data == null || save.Data.settings == null || save.Data.settings.graphicsTier != GraphicsTier.Low;
        }

        /// <summary>Starts the sources of the active path and stops the other one's.</summary>
        void StartPath()
        {
            if (layers == null) return;
            if (usingSynth)
            {
                for (int i = 0; i < layers.Length; i++) { layers[i].volume = 0f; AudioSourceFactory.Stop(layers[i]); }
                AudioSourceFactory.EnsurePlaying(synthSource);
            }
            else
            {
                if (synthFilter != null) synthFilter.Mute();
                AudioSourceFactory.Stop(synthSource);
                for (int i = 0; i < layers.Length; i++) AudioSourceFactory.EnsurePlaying(layers[i]);
            }
        }

        void Build()
        {
            if (built) return;
            built = true;
            var engineGo = new GameObject("EngineSources");
            engineGo.transform.SetParent(transform, false);
            layers = new AudioSource[EngineSoundModel.LayerCount];
            layers[EngineSoundModel.LayerLow] = AudioSourceFactory.Add(engineGo, null, true, spatialBlend, 2f, 60f, 0f, AudioSourceFactory.PriorityBike);
            layers[EngineSoundModel.LayerMid] = AudioSourceFactory.Add(engineGo, null, true, spatialBlend, 2f, 60f, 0f, AudioSourceFactory.PriorityBike);
            layers[EngineSoundModel.LayerRumble] = AudioSourceFactory.Add(engineGo, null, true, spatialBlend, 2f, 60f, 0f, AudioSourceFactory.PriorityBike);
            layers[EngineSoundModel.LayerIntake] = AudioSourceFactory.Add(engineGo, ProceduralAudio.Intake(), true, spatialBlend, 2f, 60f, 0f, AudioSourceFactory.PriorityBike);
            lowpass = engineGo.AddComponent<AudioLowPassFilter>();
            lowpass.cutoffFrequency = 1000f;
            lowpass.lowpassResonanceQ = 1f;
            synthSource = AudioSourceFactory.Create(transform, "EngineSynth", ProceduralAudio.EngineSynthCarrier(), true, spatialBlend, 2f, 60f, 0f, AudioSourceFactory.PriorityBike);
            synthSource.volume = 1f;                 // the generator applies every gain itself
            synthFilter = synthSource.gameObject.AddComponent<EngineSynthFilter>();
            oneShots = new OneShotPool(transform, "EngineOneShot", oneShotVoices, spatialBlend, 2f, 60f);
            RebuildModel(null);
        }

        void RebuildModel(BikeSpec spec)
        {
            string style = spec != null ? spec.manufacturerStyle : null;
            if (spec != null) { idleRpm = spec.idleRpm; redlineRpm = spec.redlineRpm; }
            var character = EngineSoundModel.CharacterFromStyle(style);
            model = new EngineSoundModel(idleRpm, redlineRpm, tuning.ToSettings(character));
            builtForStyle = style ?? string.Empty;
            synthFilter.SetCharacter(character);
            FetchTonalLayers();
        }

        /// <summary>The tonal layers are rendered at the character's reference fundamental (cached per reference).</summary>
        void FetchTonalLayers()
        {
            float refHz = model.Config.ReferenceHz;
            AssignClip(layers[EngineSoundModel.LayerLow], ProceduralAudio.EngineLow(refHz));
            AssignClip(layers[EngineSoundModel.LayerMid], ProceduralAudio.EngineMid(refHz));
            AssignClip(layers[EngineSoundModel.LayerRumble], ProceduralAudio.ExhaustRumble(refHz));
        }

        void AssignClip(AudioSource src, AudioClip clip)
        {
            if (src.clip == clip) return;
            bool wasPlaying = src.isPlaying;
            src.clip = clip;
            if (!usingSynth && (wasPlaying || isActiveAndEnabled)) AudioSourceFactory.EnsurePlaying(src);
        }

        void Resolve()
        {
            if (controller == null) controller = GetComponentInParent<MotorcycleController>();
            if (controller != null) player = controller;
            else if (player == null) player = GameServices.Player;
            if (player != null && player.Spec != null && (player.Spec.manufacturerStyle ?? string.Empty) != builtForStyle) RebuildModel(player.Spec);
            else if (player != null && player.Spec != null && (player.Spec.idleRpm != idleRpm || player.Spec.redlineRpm != redlineRpm)) RebuildModel(player.Spec);
        }

        void LateUpdate()
        {
            if (player == null) { Resolve(); if (player == null) { Silence(); return; } }
            var t = player.Telemetry;
            bool running = runWhileCrashed || !t.IsCrashed;
            var input = new EngineSoundModel.Input
            {
                Rpm = running ? t.Rpm : idleRpm,
                Throttle = running ? t.ThrottleApplied : 0f,
                IsShifting = t.IsShifting,
                Gear = t.Gear,
                RevLimiterCut = t.RevLimiterCut,
                Quickshifter01 = player.Spec != null ? player.Spec.quickshifter : 0f,
            };
            float dt = Time.deltaTime;
            model.Step(input, dt);

            float channel = AudioMix.Level(AudioChannel.Engine) * masterGain;
            bool wantSynth = WantsRealTime();
            if (wantSynth != usingSynth) { usingSynth = wantSynth; StartPath(); }
            float cutoff = Mathf.Min(model.LowpassCutoffHz, AudioMix.GlobalLowpassHz);
            if (usingSynth)
            {
                // One voice: the model's overall level (throttle, shift dip, limiter stutter), its intake gain and its low-pass.
                synthFilter.Synth.SetTargets(input.Rpm, input.Throttle, model.RpmFraction(input.Rpm),
                    model.OverallLevel * synthGain * channel, model.IntakeGain * intakeLayerGain * synthIntakeGain * channel, cutoff);
            }
            else
            {
                Apply(EngineSoundModel.LayerLow, lowLayerGain, channel);
                Apply(EngineSoundModel.LayerMid, midLayerGain, channel);
                Apply(EngineSoundModel.LayerRumble, rumbleLayerGain, channel);
                Apply(EngineSoundModel.LayerIntake, intakeLayerGain, channel);
                lowpass.cutoffFrequency = cutoff;
            }

            var ev = model.LastEvents;
            if (ev.ShiftClack)
            {
                oneShots.Play(clackClip, clackGain * channel);
                if (ev.ClutchChirp > 0f) oneShots.Play(chirpClip, ev.ClutchChirp * clutchChirpGain * channel, clutchChirpPitch);
            }
            if (ev.Pop) oneShots.Play(popClip, ev.PopGain * popGain * channel, Mathf.Lerp(0.9f, 1.15f, ev.PopGain));

            // Side-chain: the environment bed ducks under a screaming engine.
            float r = model.RpmFraction(input.Rpm);
            AudioMix.EnvironmentDuck = 1f - environmentDuck * r * Mathf.Clamp01(input.Throttle);
        }

        void Apply(int layer, float mul, float channel)
        {
            var src = layers[layer];
            src.pitch = Mathf.Clamp(model.LayerPitch(layer), 0.05f, 3f);
            src.volume = Mathf.Clamp01(model.LayerGain(layer) * mul * channel);
        }

        void Silence()
        {
            if (layers == null) return;
            for (int i = 0; i < layers.Length; i++) layers[i].volume = 0f;
            if (synthFilter != null) synthFilter.Mute();
            AudioMix.EnvironmentDuck = 1f;
        }
    }
}

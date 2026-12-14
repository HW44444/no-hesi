using NoHesi.Core;
using NoHesi.Core.Audio;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>
    /// The player's engine: four looping procedural layers (low saw, mid harmonics, intake noise, exhaust
    /// rumble) pitched and gained every frame by <see cref="EngineSoundModel"/> from the bike's telemetry,
    /// behind one AudioLowPassFilter that opens with throttle, plus one-shot gear clacks, exhaust pops and the
    /// limiter stutter. Non-spatial (spatial blend 0) and doppler-free because it is the listener's own bike.
    /// Add to the bike (or anywhere): it finds the controller on its parents or GameServices.Player.
    /// </summary>
    public sealed class EngineAudio : MonoBehaviour
    {
        [Header("Levels")]
        [Tooltip("Overall engine level before the Engine channel volume.")] public float masterGain = 0.85f;
        [Tooltip("Multiplier on the low saw layer.")] public float lowLayerGain = 1f;
        [Tooltip("Multiplier on the mid harmonic layer.")] public float midLayerGain = 0.8f;
        [Tooltip("Multiplier on the sub-octave rumble layer.")] public float rumbleLayerGain = 0.9f;
        [Tooltip("Multiplier on the intake noise layer.")] public float intakeLayerGain = 0.6f;
        [Tooltip("Gear clack one-shot level.")] public float clackGain = 0.5f;
        [Tooltip("Exhaust pop one-shot level.")] public float popGain = 0.6f;
        [Tooltip("Spatial blend of the engine sources (0 = player's own bike).")] [Range(0f, 1f)] public float spatialBlend = 0f;
        [Tooltip("Side-chain: how much the environment bed is ducked at full throttle and redline (0.3 ≈ −3 dB).")] [Range(0f, 1f)] public float environmentDuck = 0.3f;
        [Tooltip("Play the engine even while the bike reports crashed (it keeps idling until the run ends).")] public bool runWhileCrashed = true;

        [Header("Model")]
        public EngineSoundTuning tuning = new EngineSoundTuning();

        MotorcycleController controller;
        IPlayerMotorcycle player;
        EngineSoundModel model;
        AudioSource[] layers;
        AudioSource oneShots;
        AudioLowPassFilter lowpass;
        AudioClip clackClip, popClip;
        float idleRpm = 1300f, redlineRpm = 14500f;
        string builtForStyle;
        bool built;

        public EngineSoundModel Model => model;
        public AudioSource Layer(int index) => layers != null && index >= 0 && index < layers.Length ? layers[index] : null;
        public AudioLowPassFilter Lowpass => lowpass;
        public bool HasPlayer => player != null;

        void Awake()
        {
            Build();
        }

        void OnEnable()
        {
            Resolve();
            if (layers != null) for (int i = 0; i < layers.Length; i++) AudioSourceFactory.EnsurePlaying(layers[i]);
        }

        void OnDisable()
        {
            if (layers != null) for (int i = 0; i < layers.Length; i++) AudioSourceFactory.Stop(layers[i]);
        }

        void Build()
        {
            if (built) return;
            built = true;
            var engineGo = new GameObject("EngineSources");
            engineGo.transform.SetParent(transform, false);
            layers = new AudioSource[EngineSoundModel.LayerCount];
            layers[EngineSoundModel.LayerLow] = AudioSourceFactory.Add(engineGo, null, true, spatialBlend, 2f, 60f);
            layers[EngineSoundModel.LayerMid] = AudioSourceFactory.Add(engineGo, null, true, spatialBlend, 2f, 60f);
            layers[EngineSoundModel.LayerRumble] = AudioSourceFactory.Add(engineGo, null, true, spatialBlend, 2f, 60f);
            layers[EngineSoundModel.LayerIntake] = AudioSourceFactory.Add(engineGo, ProceduralAudio.Intake(), true, spatialBlend, 2f, 60f);
            lowpass = engineGo.AddComponent<AudioLowPassFilter>();
            lowpass.cutoffFrequency = 1000f;
            lowpass.lowpassResonanceQ = 1f;
            oneShots = AudioSourceFactory.Create(transform, "EngineOneShots", null, false, spatialBlend, 2f, 60f);
            clackClip = ProceduralAudio.GearClack();
            popClip = ProceduralAudio.ExhaustPop();
            RebuildModel(null);
        }

        void RebuildModel(BikeSpec spec)
        {
            string style = spec != null ? spec.manufacturerStyle : null;
            if (spec != null) { idleRpm = spec.idleRpm; redlineRpm = spec.redlineRpm; }
            var character = EngineSoundModel.CharacterFromStyle(style);
            model = new EngineSoundModel(idleRpm, redlineRpm, tuning.ToSettings(character));
            builtForStyle = style ?? string.Empty;
            // The tonal layers are rendered at the character's reference fundamental (cached per reference).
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
            if (wasPlaying || isActiveAndEnabled) AudioSourceFactory.EnsurePlaying(src);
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
            };
            float dt = Time.deltaTime;
            model.Step(input, dt);

            float channel = AudioMix.Level(AudioChannel.Engine) * masterGain;
            Apply(EngineSoundModel.LayerLow, lowLayerGain, channel);
            Apply(EngineSoundModel.LayerMid, midLayerGain, channel);
            Apply(EngineSoundModel.LayerRumble, rumbleLayerGain, channel);
            Apply(EngineSoundModel.LayerIntake, intakeLayerGain, channel);
            lowpass.cutoffFrequency = Mathf.Min(model.LowpassCutoffHz, AudioMix.GlobalLowpassHz);

            var ev = model.LastEvents;
            if (ev.ShiftClack && clackClip != null)
            {
                oneShots.pitch = 1f;
                oneShots.PlayOneShot(clackClip, clackGain * channel);
            }
            if (ev.Pop && popClip != null)
            {
                oneShots.pitch = Mathf.Lerp(0.9f, 1.15f, ev.PopGain);
                oneShots.PlayOneShot(popClip, ev.PopGain * popGain * channel);
            }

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
            AudioMix.EnvironmentDuck = 1f;
        }
    }
}

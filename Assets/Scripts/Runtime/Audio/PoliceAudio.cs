using NoHesi.Core;
using NoHesi.Core.Audio;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>
    /// Sirens. A distant 2D siren fades in with the police threat (tier 1 and up, read from
    /// RunEvents.PoliceThreatChanged and IRunClock.PoliceThreat), and a pool of 3D wail/yelp pairs follows the
    /// pursuit vehicles that the Police area registers in <see cref="ISirenSourceRegistry"/> (created here
    /// when absent). While the rider is being caught (threat held at 1) the distant siren swells to a crescendo.
    /// Also publishes the global threat low-pass (<see cref="AudioMix.GlobalLowpassHz"/>): the components with their own
    /// filter clamp it to that, every other source gets it through <see cref="MuffledSource"/>, so at threat > 0.7
    /// everything but the sirens dulls.
    /// Model: <see cref="SirenModel"/>.
    /// </summary>
    public sealed class PoliceAudio : MonoBehaviour
    {
        [Header("Levels")]
        [Tooltip("Distant siren level before the Effects channel.")] public float distantGain = 1f;
        [Tooltip("Pursuit siren level before 3D attenuation.")] public float pursuitGain = 1f;
        [Tooltip("Pooled 3D siren slots (one per pursuing vehicle).")] public int pursuitPoolSize = 6;
        [Tooltip("Pursuit siren minimum distance (m).")] public float sirenMinDistanceM = 6f;
        [Tooltip("Pursuit siren maximum distance (m).")] public float sirenMaxDistanceM = 250f;
        [Tooltip("Doppler level on pursuit sirens.")] public float sirenDoppler = 1f;
        [Tooltip("Crossfade rate between wail and yelp (1/s).")] public float patternFade = 6f;
        [Tooltip("Publish the global threat low-pass to AudioMix (design: low-pass everything but sirens at threat > 0.7).")] public bool publishGlobalLowpass = true;

        [Header("Model")]
        public SirenTuning tuning = new SirenTuning();

        SirenModel model;
        SirenSourceRegistry ownRegistry;
        AudioSource distantWail, distantYelp;
        AudioSource[] slotWail, slotYelp;
        ISirenSource[] slotSource;
        bool[] slotYelping;
        int[] slotSettle;
        float eventThreat;
        bool built;

        public SirenModel Model => model;
        public AudioSource DistantWail => distantWail;
        public AudioSource DistantYelp => distantYelp;
        public int ActivePursuitSirens { get; private set; }
        public float Threat => model != null ? model.Threat : 0f;

        void Awake()
        {
            Build();
            if (GameServices.Get<ISirenSourceRegistry>() == null)
            {
                ownRegistry = new SirenSourceRegistry();
                GameServices.Register<ISirenSourceRegistry>(ownRegistry);
            }
        }

        void OnDestroy()
        {
            if (ownRegistry != null && ReferenceEquals(GameServices.Get<ISirenSourceRegistry>(), ownRegistry)) GameServices.Unregister<ISirenSourceRegistry>();
            if (publishGlobalLowpass) PublishLowpass(22000f);
        }

        void OnEnable()
        {
            RunEvents.PoliceThreatChanged += OnThreat;
            RunEvents.RunStarted += OnRunStarted;
            ProceduralAudio.ClipsRestored += FetchAndPlay;
            FetchAndPlay();
        }

        void FetchAndPlay()
        {
            var wail = ProceduralAudio.SirenWail();
            var yelp = ProceduralAudio.SirenYelp();
            AudioSourceFactory.PlayLoop(distantWail, wail); AudioSourceFactory.PlayLoop(distantYelp, yelp);
            for (int i = 0; i < slotWail.Length; i++) { AudioSourceFactory.PlayLoop(slotWail[i], wail); AudioSourceFactory.PlayLoop(slotYelp[i], yelp); }
        }

        static void PublishLowpass(float cutoffHz)
        {
            if (AudioMix.GlobalLowpassHz == cutoffHz) return;
            AudioMix.GlobalLowpassHz = cutoffHz;
            MuffledSource.ApplyAll(cutoffHz);
        }

        void OnDisable()
        {
            RunEvents.PoliceThreatChanged -= OnThreat;
            RunEvents.RunStarted -= OnRunStarted;
            ProceduralAudio.ClipsRestored -= FetchAndPlay;
            AudioSourceFactory.Stop(distantWail); AudioSourceFactory.Stop(distantYelp);
            for (int i = 0; i < slotWail.Length; i++) { AudioSourceFactory.Stop(slotWail[i]); AudioSourceFactory.Stop(slotYelp[i]); }
            if (publishGlobalLowpass) PublishLowpass(22000f);
        }

        void Build()
        {
            if (built) return;
            built = true;
            model = new SirenModel(tuning.ToSettings());
            var distantGo = new GameObject("DistantSiren");
            distantGo.transform.SetParent(transform, false);
            distantWail = AudioSourceFactory.Add(distantGo, null, true, 0f, priority: AudioSourceFactory.PrioritySiren);
            distantYelp = AudioSourceFactory.Add(distantGo, null, true, 0f, priority: AudioSourceFactory.PrioritySiren);
            int n = Mathf.Clamp(pursuitPoolSize, 1, 16);
            slotWail = new AudioSource[n]; slotYelp = new AudioSource[n]; slotSource = new ISirenSource[n]; slotYelping = new bool[n]; slotSettle = new int[n];
            for (int i = 0; i < n; i++)
            {
                var go = new GameObject("PursuitSiren" + i);
                go.transform.SetParent(transform, false);
                slotWail[i] = AudioSourceFactory.Add(go, null, true, 1f, sirenMinDistanceM, sirenMaxDistanceM, sirenDoppler, AudioSourceFactory.PrioritySiren);
                slotYelp[i] = AudioSourceFactory.Add(go, null, true, 1f, sirenMinDistanceM, sirenMaxDistanceM, sirenDoppler, AudioSourceFactory.PrioritySiren);
            }
        }

        void OnThreat(float t) { eventThreat = Mathf.Clamp01(t); }
        void OnRunStarted() { eventThreat = 0f; model.Reset(); }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            float threat = eventThreat;
            var run = GameServices.Run;
            if (run != null) threat = Mathf.Max(threat, Mathf.Clamp01(run.PoliceThreat));
            model.SetThreat(threat);
            model.Step(dt);
            float fx = AudioMix.Level(AudioChannel.Effects);

            // ---- distant siren (2D)
            float dg = model.DistantGain * distantGain * fx;
            bool yelping = model.DistantPattern == SirenModel.Pattern.Yelp;
            float k = 1f - Mathf.Exp(-patternFade * dt);
            distantWail.volume = Mathf.Lerp(distantWail.volume, yelping ? 0f : dg, k);
            distantYelp.volume = Mathf.Lerp(distantYelp.volume, yelping ? dg : 0f, k);
            distantWail.pitch = model.DistantPitch;
            distantYelp.pitch = model.DistantPitch;

            // ---- pursuit sirens (3D on emitters)
            var registry = GameServices.Get<ISirenSourceRegistry>();
            int n = slotWail.Length;
            int active = 0;
            // Release slots whose emitter vanished or went silent.
            for (int s = 0; s < n; s++)
            {
                var src = slotSource[s];
                if (src == null) continue;
                bool present = false;
                if (registry != null)
                {
                    var list = registry.Sources;
                    for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], src)) { present = true; break; }
                }
                if (!present || src.Transform == null) slotSource[s] = null;
            }
            // Assign free slots to unassigned emitters with their siren on.
            if (registry != null)
            {
                var list = registry.Sources;
                for (int i = 0; i < list.Count; i++)
                {
                    var src = list[i];
                    if (src == null || !src.SirenOn || src.Transform == null) continue;
                    bool has = false;
                    for (int s = 0; s < n; s++) if (ReferenceEquals(slotSource[s], src)) { has = true; break; }
                    if (has) continue;
                    for (int s = 0; s < n; s++) if (slotSource[s] == null) { slotSource[s] = src; slotYelping[s] = false; slotSettle[s] = 2; break; }
                }
            }
            for (int s = 0; s < n; s++)
            {
                var src = slotSource[s];
                float gain = 0f;
                if (src != null)
                {
                    gain = model.PursuitGainFor(src.SirenOn, src.Intensity) * pursuitGain * fx;
                    AudioSourceFactory.Follow(slotWail[s], src.Transform.position, sirenDoppler, ref slotSettle[s]);
                    slotYelp[s].dopplerLevel = slotWail[s].dopplerLevel;       // same object, same motion
                    slotYelping[s] = model.PatternFor(src.Intensity, slotYelping[s]) == SirenModel.Pattern.Yelp;
                    if (gain > 0.001f) active++;
                }
                slotWail[s].volume = Mathf.Lerp(slotWail[s].volume, slotYelping[s] ? 0f : gain, k);
                slotYelp[s].volume = Mathf.Lerp(slotYelp[s].volume, slotYelping[s] ? gain : 0f, k);
            }
            ActivePursuitSirens = active;

            if (publishGlobalLowpass) PublishLowpass(model.GlobalCutoffHz);
        }
    }
}

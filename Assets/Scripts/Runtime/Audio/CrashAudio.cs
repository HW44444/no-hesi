using System;
using NoHesi.Core;
using NoHesi.Core.Audio;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>
    /// Relays the bike root's collision impulses to listeners (CrashAudio) without the Crash area, and remembers when
    /// and how fast the frame was last sliding on something. Added to the player's root object at runtime by CrashAudio;
    /// harmless if another system adds it too.
    /// </summary>
    public sealed class CollisionImpulseRelay : MonoBehaviour
    {
        /// <summary>(impulse magnitude N·s, contact point, other object's tag) for every OnCollisionEnter.</summary>
        public event Action<float, Vector3, string> Impact;

        public float LastImpulseNs { get; private set; }
        public Vector3 LastPoint { get; private set; }
        /// <summary>Time.fixedTime of the last physics step in which the frame touched something (the wheels do not count), and its sliding speed there (m/s).</summary>
        public float LastContactTime { get; private set; } = float.NegativeInfinity;
        public float LastSlideSpeedMs { get; private set; }

        void OnCollisionEnter(Collision c)
        {
            float impulse = c.impulse.magnitude;
            Vector3 point = c.contactCount > 0 ? c.GetContact(0).point : transform.position;
            LastImpulseNs = impulse;
            LastPoint = point;
            Touch(c);
            Impact?.Invoke(impulse, point, c.collider != null ? c.collider.tag : string.Empty);
        }

        void OnCollisionStay(Collision c) { Touch(c); }

        void Touch(Collision c)
        {
            Vector3 v = c.relativeVelocity;
            if (c.contactCount > 0) v = Vector3.ProjectOnPlane(v, c.GetContact(0).normal);     // along the surface: a drop on the spot does not scrape
            float speed = v.magnitude;
            // Several contacts in one step (road and barrier): the fastest is the one that is heard.
            if (LastContactTime == Time.fixedTime && speed < LastSlideSpeedMs) return;
            ReportContact(speed);
        }

        /// <summary>Notes a sliding contact in this physics step (tests and other systems can inject one without physics).</summary>
        public void ReportContact(float slideSpeedMs)
        {
            LastContactTime = Time.fixedTime;
            LastSlideSpeedMs = slideSpeedMs;
        }

        /// <summary>Lets tests and other systems inject an impulse without physics.</summary>
        public void Report(float impulseNs, Vector3 point, string otherTag)
        {
            LastImpulseNs = impulseNs; LastPoint = point;
            Impact?.Invoke(impulseNs, point, otherTag ?? string.Empty);
        }
    }

    /// <summary>
    /// Crash sounds: the impact one-shot scaled by CrashInfo.Severity when RunEvents.Crashed fires, secondary
    /// impacts from the bike root's collision impulses (<see cref="CollisionImpulseRelay"/>), a metal scrape
    /// loop while the crashed bike's frame slides on something faster than 2 m/s, and ragdoll thuds from sharp velocity
    /// changes of the rigidbodies found on the Rider layer at crash time. A collision impulse is held for two physics
    /// steps first: the crash system raises the crash of the same hit one step after the callback, and that has a sound
    /// of its own. No reference to the Crash area.
    /// Model: <see cref="ImpactAudioModel"/>.
    /// </summary>
    public sealed class CrashAudio : MonoBehaviour
    {
        [Header("Levels")]
        [Tooltip("Crash impact one-shot level.")] public float impactGain = 1f;
        [Tooltip("Secondary (non-crash) collision impact level.")] public float bumpGain = 0.7f;
        [Tooltip("Scrape loop level.")] public float scrapeGain = 0.8f;
        [Tooltip("Ragdoll body thud level.")] public float thudGain = 0.7f;
        [Tooltip("Seconds after the crash event during which relay impulses are ignored (the crash impact already played).")] public float crashSuppressS = 0.3f;
        [Tooltip("Seconds after the last frame contact during which the scrape keeps sounding (bridges the bounces of a tumbling bike).")] public float contactMemoryS = 0.08f;
        [Tooltip("Sources the impacts take in turn, so a second hit does not bend the pitch of the first.")] [Range(1, 8)] public int impactVoices = 3;
        [Tooltip("Sources the body thuds take in turn.")] [Range(1, 8)] public int thudVoices = 4;
        [Tooltip("Radius (m) around the bike searched for Rider-layer rigidbodies when a crash fires.")] public float riderSearchRadiusM = 12f;
        [Tooltip("Most ragdoll bodies tracked for thuds.")] public int maxRiderBodies = 16;
        [Tooltip("Add a CollisionImpulseRelay to the player's root if it has none.")] public bool attachRelay = true;

        [Header("Model")]
        public ImpactAudioTuning tuning = new ImpactAudioTuning();

        IPlayerMotorcycle player;
        CollisionImpulseRelay relay;
        ImpactAudioModel model;
        AudioSource scrapeSrc;
        OneShotPool impacts, thuds;
        AudioClip impactClip, thudClip;
        Rigidbody[] riderBodies;
        Collider[] overlap;
        int riderBodyCount;
        float suppress;
        bool built;

        public ImpactAudioModel Model => model;
        public AudioSource ScrapeSource => scrapeSrc;
        public float LastImpactGain { get; private set; }
        public int ImpactsPlayed { get; private set; }
        public int ThudsPlayed { get; private set; }
        public int TrackedRiderBodies => riderBodyCount;

        void Awake() { Build(); }

        void OnEnable()
        {
            RunEvents.Crashed += OnCrashed;
            RunEvents.RunStarted += OnRunStarted;
            ProceduralAudio.ClipsRestored += FetchAndPlay;
            Resolve();
            FetchAndPlay();
        }

        void FetchAndPlay()
        {
            impactClip = ProceduralAudio.Impact();
            thudClip = ProceduralAudio.BodyThud();
            AudioSourceFactory.PlayLoop(scrapeSrc, ProceduralAudio.Scrape());
        }

        void OnDisable()
        {
            RunEvents.Crashed -= OnCrashed;
            RunEvents.RunStarted -= OnRunStarted;
            ProceduralAudio.ClipsRestored -= FetchAndPlay;
            if (relay != null) relay.Impact -= OnRelayImpact;
            relay = null;
            AudioSourceFactory.Stop(scrapeSrc);
        }

        void Build()
        {
            if (built) return;
            built = true;
            int n = Mathf.Clamp(maxRiderBodies, 1, 64);
            model = new ImpactAudioModel(n, tuning.ToSettings());
            riderBodies = new Rigidbody[n];
            overlap = new Collider[n * 4];
            impacts = new OneShotPool(transform, "Impact", impactVoices);
            thuds = new OneShotPool(transform, "RiderThud", thudVoices);
            scrapeSrc = MuffledSource.Attach(AudioSourceFactory.Create(transform, "Scrape", null, true, 0f));
        }

        void Resolve()
        {
            if (player == null) player = GameServices.Player;
            if (player == null || relay != null || !attachRelay) return;
            var root = player.Transform;
            if (root == null) return;
            relay = root.GetComponent<CollisionImpulseRelay>();
            if (relay == null) relay = root.gameObject.AddComponent<CollisionImpulseRelay>();
            relay.Impact += OnRelayImpact;
        }

        void OnRunStarted()
        {
            model.Reset();
            model.ClearBodies();
            riderBodyCount = 0;
            suppress = 0f;
            scrapeSrc.volume = 0f;
        }

        void OnCrashed(CrashInfo info)
        {
            var shot = model.CrashImpact(info.Severity);
            PlayImpact(shot.Gain * impactGain, shot.Pitch);
            suppress = crashSuppressS;
            model.DiscardHeldImpact();          // the impulse of this very hit, reported one physics step ago
            CacheRiderBodies();
        }

        void OnRelayImpact(float impulseNs, Vector3 point, string otherTag)
        {
            if (suppress <= 0f) model.HoldImpact(impulseNs);
        }

        void PlayImpact(float gain, float pitch)
        {
            if (impactClip == null) return;
            LastImpactGain = Mathf.Clamp01(gain);
            impacts.Play(impactClip, LastImpactGain * AudioMix.Level(AudioChannel.Effects), pitch);
            ImpactsPlayed++;
        }

        /// <summary>Finds the rigidbodies on the Rider layer near the bike (ragdoll limbs) and starts thud tracking on them.</summary>
        public void CacheRiderBodies()
        {
            riderBodyCount = 0;
            model.ClearBodies();
            Vector3 center = player != null && player.Transform != null ? player.Transform.position : transform.position;
            int hits = Physics.OverlapSphereNonAlloc(center, riderSearchRadiusM, overlap, Layers.Mask(Layers.Rider), QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits && riderBodyCount < riderBodies.Length; i++)
            {
                var rb = overlap[i] != null ? overlap[i].attachedRigidbody : null;
                if (rb == null || rb.isKinematic) continue;
                bool dup = false;
                for (int k = 0; k < riderBodyCount; k++) if (riderBodies[k] == rb) { dup = true; break; }
                if (!dup) riderBodies[riderBodyCount++] = rb;
            }
            for (int i = 0; i < overlap.Length; i++) overlap[i] = null;
        }

        void FixedUpdate()
        {
            // Runs before the crash system (execution order 60), which is why the hold is two steps and not one.
            var held = model.StepHeldImpact();
            if (held.Fired) PlayImpact(held.Gain * bumpGain, held.Pitch);
            for (int i = 0; i < riderBodyCount; i++)
            {
                var rb = riderBodies[i];
                if (rb == null) continue;
                var v = rb.GetPointVelocity(rb.worldCenterOfMass);   // not Rigidbody.velocity: obsolete in Unity 6, absent as linearVelocity in 2021 refs
                var shot = model.BodyVelocity(i, v.x, v.y, v.z);
                if (shot.Fired && thudClip != null)
                {
                    thuds.Play(thudClip, shot.Gain * thudGain * AudioMix.Level(AudioChannel.Effects), shot.Pitch);
                    ThudsPlayed++;
                }
            }
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (suppress > 0f) suppress -= dt;
            if (player == null || relay == null) Resolve();
            bool scraping = false; float slide = 0f;
            if (player != null)
            {
                scraping = player.IsCrashed || player.Telemetry.IsCrashed;
                if (relay != null)
                {
                    // Metal on something: a riderless bike still rolling on its tyres, or one in the air, makes no scrape.
                    scraping &= Time.fixedTime - relay.LastContactTime <= contactMemoryS;
                    slide = relay.LastSlideSpeedMs;
                }
                else slide = player.Velocity.magnitude;        // attachRelay is off: nothing better to go by
            }
            model.Step(scraping, slide, dt);
            scrapeSrc.volume = Mathf.Clamp01(model.ScrapeGain * scrapeGain * AudioMix.Level(AudioChannel.Effects));
            scrapeSrc.pitch = model.ScrapePitch;
        }
    }
}

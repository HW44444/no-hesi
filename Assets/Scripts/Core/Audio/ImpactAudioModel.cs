using System;

namespace NoHesi.Core.Audio
{
    /// <summary>
    /// Crash and impact audio decisions: the level/pitch of the impact one-shot from crash severity or a
    /// collision impulse (held for a few physics steps, because the crash event of the same hit follows the
    /// collision callback one step later and takes its place), the scrape loop level while the downed bike slides, and a per-body thud detector
    /// that fires on sharp velocity changes (ragdoll limbs hitting the ground). Allocation-free.
    /// </summary>
    public sealed class ImpactAudioModel
    {
        [Serializable]
        public struct Settings
        {
            /// <summary>Impact gain at severity 0 and 1 (the crash event), and the pitch range (heavy = lower).</summary>
            public float CrashGainMin, CrashGainMax;
            public float CrashPitchHeavy, CrashPitchLight;
            /// <summary>Collision impulse (N·s) below which secondary impacts are silent and at which they reach full gain.</summary>
            public float ImpulseMinNs, ImpulseFullNs;
            /// <summary>Minimum spacing between secondary impact sounds (s).</summary>
            public float ImpactCooldownS;
            /// <summary>Physics steps a collision impulse is held before it sounds. The crash event for the same hit arrives in the next step, so at least 2.</summary>
            public int ImpactHoldSteps;
            /// <summary>Slide speed (m/s) below which the scrape is silent and at which it reaches full gain.</summary>
            public float ScrapeMinSpeedMs, ScrapeFullSpeedMs;
            public float ScrapeMaxGain;
            public float ScrapePitchMin, ScrapePitchMax;
            /// <summary>Velocity change (m/s) over one step that triggers a body thud and the change that gives full gain.</summary>
            public float ThudDeltaVMin, ThudDeltaVFull;
            /// <summary>Minimum spacing between thuds from one body (s) and across all bodies (s).</summary>
            public float ThudCooldownS, ThudGlobalCooldownS;
            /// <summary>Scrape smoothing (1/s).</summary>
            public float Smoothing;

            public static Settings Default => new Settings
            {
                CrashGainMin = 0.45f, CrashGainMax = 1f,
                CrashPitchHeavy = 0.75f, CrashPitchLight = 1.15f,
                ImpulseMinNs = 150f, ImpulseFullNs = 4000f,
                ImpactCooldownS = 0.15f, ImpactHoldSteps = 2,
                ScrapeMinSpeedMs = 2f, ScrapeFullSpeedMs = 20f,
                ScrapeMaxGain = 0.8f,
                ScrapePitchMin = 0.8f, ScrapePitchMax = 1.3f,
                ThudDeltaVMin = 2.5f, ThudDeltaVFull = 10f,
                ThudCooldownS = 0.25f, ThudGlobalCooldownS = 0.06f,
                Smoothing = 10f,
            };
        }

        public struct OneShot
        {
            public bool Fired;
            public float Gain;
            public float Pitch;
        }

        readonly Settings cfg;
        readonly float[] bodyCooldown;
        readonly float[] bodyVx, bodyVy, bodyVz;
        readonly bool[] bodyHasPrev;
        float impactCooldown, globalThudCooldown;
        float scrapeGain, scrapePitch;
        float heldImpulse;
        int heldSteps;

        public ImpactAudioModel(int maxBodies) : this(maxBodies, Settings.Default) { }

        public ImpactAudioModel(int maxBodies, Settings settings)
        {
            cfg = settings;
            maxBodies = Math.Max(1, maxBodies);
            bodyCooldown = new float[maxBodies];
            bodyVx = new float[maxBodies]; bodyVy = new float[maxBodies]; bodyVz = new float[maxBodies];
            bodyHasPrev = new bool[maxBodies];
            Reset();
        }

        public Settings Config => cfg;
        public int BodyCapacity => bodyCooldown.Length;
        public float ScrapeGain => scrapeGain;
        public float ScrapePitch => scrapePitch;

        public void Reset()
        {
            for (int i = 0; i < bodyCooldown.Length; i++) { bodyCooldown[i] = 0f; bodyHasPrev[i] = false; bodyVx[i] = bodyVy[i] = bodyVz[i] = 0f; }
            impactCooldown = 0f; globalThudCooldown = 0f; scrapeGain = 0f; scrapePitch = cfg.ScrapePitchMin;
            DiscardHeldImpact();
        }

        /// <summary>Impact one-shot for the crash event (severity 0..1). Always fires.</summary>
        public OneShot CrashImpact(float severity)
        {
            severity = MathUtil.Clamp01(severity);
            return new OneShot
            {
                Fired = true,
                Gain = MathUtil.Lerp(cfg.CrashGainMin, cfg.CrashGainMax, severity),
                Pitch = MathUtil.Lerp(cfg.CrashPitchLight, cfg.CrashPitchHeavy, severity),
            };
        }

        /// <summary>Secondary impact from a collision impulse; silent below the threshold or within the cooldown.</summary>
        public OneShot CollisionImpact(float impulseNs)
        {
            var r = default(OneShot);
            if (impactCooldown > 0f || impulseNs < cfg.ImpulseMinNs) return r;
            float t = MathUtil.InverseLerp(cfg.ImpulseMinNs, cfg.ImpulseFullNs, impulseNs);
            impactCooldown = cfg.ImpactCooldownS;
            r.Fired = true;
            r.Gain = MathUtil.Clamp01(0.2f + 0.8f * t);
            r.Pitch = MathUtil.Lerp(cfg.CrashPitchLight, cfg.CrashPitchHeavy, t);
            return r;
        }

        /// <summary>
        /// A collision callback: the impulse waits <see cref="Settings.ImpactHoldSteps"/> physics steps for a crash event
        /// (<see cref="DiscardHeldImpact"/>) before <see cref="StepHeldImpact"/> plays it. The strongest of several counts.
        /// </summary>
        public void HoldImpact(float impulseNs)
        {
            if (impulseNs < cfg.ImpulseMinNs) return;
            if (heldSteps <= 0) { heldImpulse = impulseNs; heldSteps = Math.Max(1, cfg.ImpactHoldSteps); }
            else if (impulseNs > heldImpulse) heldImpulse = impulseNs;
        }

        /// <summary>The held impulse belongs to a crash that has its own sound.</summary>
        public void DiscardHeldImpact() { heldImpulse = 0f; heldSteps = 0; }

        /// <summary>One physics step: returns the held impact when its wait is over.</summary>
        public OneShot StepHeldImpact()
        {
            if (heldSteps <= 0 || --heldSteps > 0) return default;
            float impulse = heldImpulse;
            heldImpulse = 0f;
            return CollisionImpact(impulse);
        }

        /// <summary>Unsmoothed scrape gain for a slide: 0 unless the crashed bike's frame is on something and faster than the minimum.</summary>
        public float TargetScrapeGain(bool scraping, float slideSpeedMs)
        {
            if (!scraping) return 0f;
            float t = MathUtil.InverseLerp(cfg.ScrapeMinSpeedMs, cfg.ScrapeFullSpeedMs, MathUtil.Abs(slideSpeedMs));
            return cfg.ScrapeMaxGain * t;
        }

        /// <summary>Advances cooldowns and the scrape loop level.</summary>
        public void Step(bool scraping, float slideSpeedMs, float dt)
        {
            dt = MathUtil.Max(0f, dt);
            if (impactCooldown > 0f) impactCooldown -= dt;
            if (globalThudCooldown > 0f) globalThudCooldown -= dt;
            for (int i = 0; i < bodyCooldown.Length; i++) if (bodyCooldown[i] > 0f) bodyCooldown[i] -= dt;
            scrapeGain = MathUtil.Damp(scrapeGain, TargetScrapeGain(scraping, slideSpeedMs), cfg.Smoothing, dt);
            float t = MathUtil.InverseLerp(cfg.ScrapeMinSpeedMs, cfg.ScrapeFullSpeedMs, MathUtil.Abs(slideSpeedMs));
            scrapePitch = MathUtil.Lerp(cfg.ScrapePitchMin, cfg.ScrapePitchMax, t);
        }

        /// <summary>Forgets the previous velocity of every body (call when a new set of bodies is cached).</summary>
        public void ClearBodies()
        {
            for (int i = 0; i < bodyCooldown.Length; i++) { bodyHasPrev[i] = false; bodyCooldown[i] = 0f; }
        }

        /// <summary>
        /// Feeds a body's current velocity; fires a thud when the velocity changed by more than the threshold
        /// since the previous call for this body index (sharp decelerations = ground contact).
        /// </summary>
        public OneShot BodyVelocity(int bodyIndex, float vx, float vy, float vz)
        {
            var r = default(OneShot);
            if (bodyIndex < 0 || bodyIndex >= bodyCooldown.Length) return r;
            if (bodyHasPrev[bodyIndex])
            {
                float dx = vx - bodyVx[bodyIndex], dy = vy - bodyVy[bodyIndex], dz = vz - bodyVz[bodyIndex];
                float dv = MathUtil.Sqrt(dx * dx + dy * dy + dz * dz);
                if (dv >= cfg.ThudDeltaVMin && bodyCooldown[bodyIndex] <= 0f && globalThudCooldown <= 0f)
                {
                    float t = MathUtil.InverseLerp(cfg.ThudDeltaVMin, cfg.ThudDeltaVFull, dv);
                    bodyCooldown[bodyIndex] = cfg.ThudCooldownS;
                    globalThudCooldown = cfg.ThudGlobalCooldownS;
                    r.Fired = true;
                    r.Gain = MathUtil.Clamp01(0.25f + 0.75f * t);
                    r.Pitch = MathUtil.Lerp(1.15f, 0.8f, t);
                }
            }
            bodyVx[bodyIndex] = vx; bodyVy[bodyIndex] = vy; bodyVz[bodyIndex] = vz;
            bodyHasPrev[bodyIndex] = true;
            return r;
        }
    }
}

using System;

namespace NoHesi.Core.Audio
{
    /// <summary>
    /// Tyre audio: rolling noise versus speed (and wetness, which adds spray hiss) and the slip squeal that
    /// appears above a slip threshold, scaled by slip excess × load. On wet roads the squeal is replaced by
    /// a hiss. Also detects suspension bumps from the rate of change of the suspension compression.
    /// </summary>
    public sealed class TyreSoundModel
    {
        [Serializable]
        public struct Settings
        {
            /// <summary>Speed (m/s) at which the rolling noise reaches full gain.</summary>
            public float RollFullSpeedMs;
            /// <summary>Rolling gain exponent on normalised speed (1 = linear, 2 = quadratic).</summary>
            public float RollExponent;
            /// <summary>Rolling noise pitch at rest and at full speed.</summary>
            public float RollPitchMin, RollPitchMax;
            /// <summary>Extra rolling gain at full wetness (spray).</summary>
            public float WetRollBoost;
            /// <summary>Combined slip ratio below which there is no squeal (dry).</summary>
            public float SquealSlipThreshold;
            /// <summary>Slip ratio at which the squeal reaches full gain for nominal load.</summary>
            public float SquealSlipFull;
            /// <summary>Load (N) taken as nominal for a single wheel.</summary>
            public float NominalLoadN;
            /// <summary>Squeal needs at least this ground speed (m/s): a spinning wheel at rest does not scream.</summary>
            public float SquealMinSpeedMs;
            /// <summary>Squeal pitch at threshold and at full slip.</summary>
            public float SquealPitchMin, SquealPitchMax;
            /// <summary>Wetness above which the squeal crossfades to hiss (fully hiss at 1).</summary>
            public float WetCrossfadeStart;
            /// <summary>Smoothing (1/s) for gains going up and going down.</summary>
            public float AttackRate, ReleaseRate;
            /// <summary>Suspension compression rate (fraction of travel per second) that triggers a bump.</summary>
            public float BumpRateThreshold;
            /// <summary>Rate at which the bump gain reaches 1.</summary>
            public float BumpRateFull;
            /// <summary>Minimum seconds between bumps on one wheel.</summary>
            public float BumpCooldownS;

            public static Settings Default => new Settings
            {
                RollFullSpeedMs = 60f,
                RollExponent = 1.5f,
                RollPitchMin = 0.6f, RollPitchMax = 1.5f,
                WetRollBoost = 0.5f,
                SquealSlipThreshold = 0.2f,
                SquealSlipFull = 0.6f,
                NominalLoadN = 1300f,
                SquealMinSpeedMs = 1.5f,
                SquealPitchMin = 0.85f, SquealPitchMax = 1.25f,
                WetCrossfadeStart = 0.2f,
                AttackRate = 30f, ReleaseRate = 10f,
                BumpRateThreshold = 2.5f,
                BumpRateFull = 8f,
                BumpCooldownS = 0.12f,
            };
        }

        public struct Input
        {
            public float SpeedMs;
            public float FrontSlip, RearSlip;
            public float FrontLoadN, RearLoadN;
            public float Wetness;              // 0..1
            public bool FrontGrounded, RearGrounded;
            public float SuspensionFront01, SuspensionRear01;
        }

        readonly Settings cfg;
        float rollGain, rollPitch, squealGain, squealPitch, hissGain;
        float prevFront, prevRear;
        bool hasPrev;
        float frontCooldown, rearCooldown;
        float bumpGain;
        bool bump;

        public TyreSoundModel() : this(Settings.Default) { }
        public TyreSoundModel(Settings settings) { cfg = settings; Reset(); }

        public Settings Config => cfg;
        public float RollGain => rollGain;
        public float RollPitch => rollPitch;
        public float SquealGain => squealGain;
        public float SquealPitch => squealPitch;
        public float HissGain => hissGain;
        /// <summary>True on the step a suspension bump fired; its gain is <see cref="BumpGain"/>.</summary>
        public bool BumpTriggered => bump;
        public float BumpGain => bumpGain;

        public void Reset()
        {
            rollGain = 0f; rollPitch = cfg.RollPitchMin; squealGain = 0f; squealPitch = cfg.SquealPitchMin; hissGain = 0f;
            prevFront = prevRear = 0f; hasPrev = false; frontCooldown = rearCooldown = 0f; bumpGain = 0f; bump = false;
        }

        /// <summary>Unsmoothed rolling gain for a speed and wetness (0..1).</summary>
        public float TargetRollGain(float speedMs, float wetness)
        {
            float x = MathUtil.Clamp01(MathUtil.Abs(speedMs) / MathUtil.Max(1f, cfg.RollFullSpeedMs));
            float g = MathUtil.Pow(x, MathUtil.Max(0.1f, cfg.RollExponent));
            return MathUtil.Clamp01(g * (1f + cfg.WetRollBoost * MathUtil.Clamp01(wetness)));
        }

        /// <summary>Unsmoothed squeal gain for one wheel: zero below the slip threshold, then (slip excess × load/nominal), clamped.</summary>
        public float TargetSquealGain(float slip, float loadN, float speedMs, bool grounded)
        {
            if (!grounded || loadN <= 0f || MathUtil.Abs(speedMs) < cfg.SquealMinSpeedMs) return 0f;
            float excess = MathUtil.InverseLerp(cfg.SquealSlipThreshold, cfg.SquealSlipFull, MathUtil.Abs(slip));
            if (excess <= 0f) return 0f;
            float loadScale = MathUtil.Clamp(loadN / MathUtil.Max(1f, cfg.NominalLoadN), 0.25f, 1.5f);
            return MathUtil.Clamp01(excess * loadScale);
        }

        /// <summary>Squeal/hiss crossfade: 0 = all squeal (dry), 1 = all hiss (wet).</summary>
        public float WetMix(float wetness) => MathUtil.InverseLerp(cfg.WetCrossfadeStart, 1f, MathUtil.Clamp01(wetness));

        public void Step(in Input input, float dt)
        {
            dt = MathUtil.Max(0f, dt);
            bump = false; bumpGain = 0f;
            float x = MathUtil.Clamp01(MathUtil.Abs(input.SpeedMs) / MathUtil.Max(1f, cfg.RollFullSpeedMs));
            bool anyGround = input.FrontGrounded || input.RearGrounded;
            float rollTarget = anyGround ? TargetRollGain(input.SpeedMs, input.Wetness) : 0f;
            rollGain = Approach(rollGain, rollTarget, dt);
            rollPitch = MathUtil.Lerp(cfg.RollPitchMin, cfg.RollPitchMax, x);

            float f = TargetSquealGain(input.FrontSlip, input.FrontLoadN, input.SpeedMs, input.FrontGrounded);
            float r = TargetSquealGain(input.RearSlip, input.RearLoadN, input.SpeedMs, input.RearGrounded);
            float total = MathUtil.Clamp01(f + r);
            float wet = WetMix(input.Wetness);
            squealGain = Approach(squealGain, total * (1f - wet), dt);
            hissGain = Approach(hissGain, total * wet, dt);
            // The two share one "slip energy" budget: never let the crossfade sum above 1 while one is still releasing.
            if (squealGain + hissGain > 1f) hissGain = 1f - squealGain;
            float slipMax = MathUtil.Max(MathUtil.Abs(input.FrontSlip), MathUtil.Abs(input.RearSlip));
            float slipT = MathUtil.InverseLerp(cfg.SquealSlipThreshold, cfg.SquealSlipFull, slipMax);
            squealPitch = MathUtil.Lerp(cfg.SquealPitchMin, cfg.SquealPitchMax, slipT);

            // ---- suspension bumps: compression rate (fraction of travel / s) above threshold
            if (frontCooldown > 0f) frontCooldown -= dt;
            if (rearCooldown > 0f) rearCooldown -= dt;
            if (hasPrev && dt > 1e-5f)
            {
                float fr = (input.SuspensionFront01 - prevFront) / dt;
                float rr = (input.SuspensionRear01 - prevRear) / dt;
                float g = 0f;
                if (input.FrontGrounded && frontCooldown <= 0f && fr > cfg.BumpRateThreshold)
                {
                    g = MathUtil.Max(g, MathUtil.InverseLerp(cfg.BumpRateThreshold, cfg.BumpRateFull, fr));
                    frontCooldown = cfg.BumpCooldownS;
                }
                if (input.RearGrounded && rearCooldown <= 0f && rr > cfg.BumpRateThreshold)
                {
                    g = MathUtil.Max(g, MathUtil.InverseLerp(cfg.BumpRateThreshold, cfg.BumpRateFull, rr));
                    rearCooldown = cfg.BumpCooldownS;
                }
                if (g > 0f) { bump = true; bumpGain = MathUtil.Clamp(0.25f + 0.75f * g, 0f, 1f); }
            }
            prevFront = input.SuspensionFront01; prevRear = input.SuspensionRear01; hasPrev = true;
        }

        float Approach(float current, float target, float dt)
        {
            float rate = target > current ? cfg.AttackRate : cfg.ReleaseRate;
            return MathUtil.Damp(current, target, rate, dt);
        }
    }
}

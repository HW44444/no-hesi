using System;

namespace NoHesi.Core.Audio
{
    /// <summary>
    /// Tyre audio: rolling noise per grounded wheel versus speed (and wetness, which adds spray hiss) and the slip
    /// squeal that appears as a tyre reaches its friction peak, scaled by slip excess × load. On wet roads the squeal
    /// is replaced by a hiss. With the front wheel in the air (a wheelie, a crest) its share of the rolling noise
    /// drops out and the free wheel is heard spinning down; touching down again chirps by the speed it has lost.
    /// <see cref="Step"/> drives the continuous levels once per frame; <see cref="StepContact"/> detects suspension
    /// bumps and the touchdown and must be fed once per physics step (the suspension telemetry only changes there).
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
            /// <summary>Share of the rolling noise the front wheel makes (0..1); the rear makes the rest.</summary>
            public float FrontRollShare;
            /// <summary>
            /// Normalised slip (telemetry FrontSlip / RearSlip: 1 = the friction peak, a real slip ratio of about 20 %)
            /// below which there is no squeal (dry). Just under 1, where the tyre has ~98 % of its grip, warns of the limit.
            /// </summary>
            public float SquealSlipThreshold;
            /// <summary>Normalised slip at which the squeal reaches full gain for nominal load (the tyre is sliding).</summary>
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
            /// <summary>Gain of the free front wheel's whirr at <see cref="SpinFullSpeedMs"/> and its pitch at rest and at that speed.</summary>
            public float SpinMaxGain, SpinFullSpeedMs, SpinPitchMin, SpinPitchMax;
            /// <summary>Seconds the front wheel must be off the ground before it counts as airborne (skips over bumps do not).</summary>
            public float AirborneMinS;
            /// <summary>Touchdown chirp: difference between road and wheel speed (m/s) where it starts and where it is loudest.</summary>
            public float ChirpMinMismatchMs, ChirpFullMismatchMs;

            public static Settings Default => new Settings
            {
                RollFullSpeedMs = 60f,
                RollExponent = 1.5f,
                RollPitchMin = 0.6f, RollPitchMax = 1.5f,
                WetRollBoost = 0.5f,
                FrontRollShare = 0.4f,
                SquealSlipThreshold = 0.85f,
                SquealSlipFull = 1.8f,
                NominalLoadN = 1300f,
                SquealMinSpeedMs = 1.5f,
                SquealPitchMin = 0.85f, SquealPitchMax = 1.25f,
                WetCrossfadeStart = 0.2f,
                AttackRate = 30f, ReleaseRate = 10f,
                BumpRateThreshold = 2.5f,
                BumpRateFull = 8f,
                BumpCooldownS = 0.12f,
                SpinMaxGain = 0.6f, SpinFullSpeedMs = 50f, SpinPitchMin = 0.25f, SpinPitchMax = 1.6f,
                AirborneMinS = 0.12f,
                ChirpMinMismatchMs = 2f, ChirpFullMismatchMs = 14f,
            };
        }

        public struct Input
        {
            public float SpeedMs;
            public float FrontSlip, RearSlip;  // normalised: 1 = friction peak
            public float FrontLoadN, RearLoadN;
            public float Wetness;              // 0..1
            public bool FrontGrounded, RearGrounded;
            public float SuspensionFront01, SuspensionRear01;
            public float FrontWheelSpeedMs;    // rim speed of the front wheel (rolling: equal to the road speed)
        }

        readonly Settings cfg;
        float rollGain, rollPitch, squealGain, squealPitch, hissGain;
        float prevFront, prevRear;
        bool hasPrev;
        float frontCooldown, rearCooldown;
        float bumpGain;
        bool bump;
        float spinGain, spinPitch;
        float airS, airWheelMs;
        float chirpGain;

        public TyreSoundModel() : this(Settings.Default) { }
        public TyreSoundModel(Settings settings) { cfg = settings; Reset(); }

        public Settings Config => cfg;
        public float RollGain => rollGain;
        public float RollPitch => rollPitch;
        public float SquealGain => squealGain;
        public float SquealPitch => squealPitch;
        public float HissGain => hissGain;
        /// <summary>Gain of the airborne front wheel's whirr (0 while it is on the road).</summary>
        public float FrontSpinGain => spinGain;
        public float FrontSpinPitch => spinPitch;
        /// <summary>True once the front wheel has been off the ground for longer than a skip over a bump.</summary>
        public bool FrontAirborne => airS >= cfg.AirborneMinS;
        /// <summary>True on the <see cref="StepContact"/> in which the airborne front wheel touched down at the wrong speed.</summary>
        public bool ChirpTriggered => chirpGain > 0f;
        public float ChirpGain => chirpGain;
        /// <summary>True on the <see cref="StepContact"/> in which a suspension bump fired; its gain is <see cref="BumpGain"/>.</summary>
        public bool BumpTriggered => bump;
        public float BumpGain => bumpGain;

        public void Reset()
        {
            rollGain = 0f; rollPitch = cfg.RollPitchMin; squealGain = 0f; squealPitch = cfg.SquealPitchMin; hissGain = 0f;
            prevFront = prevRear = 0f; hasPrev = false; frontCooldown = rearCooldown = 0f; bumpGain = 0f; bump = false;
            spinGain = 0f; spinPitch = cfg.SpinPitchMin; airS = 0f; airWheelMs = 0f; chirpGain = 0f;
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
            float x = MathUtil.Clamp01(MathUtil.Abs(input.SpeedMs) / MathUtil.Max(1f, cfg.RollFullSpeedMs));
            float frontShare = MathUtil.Clamp01(cfg.FrontRollShare);
            float contact = (input.FrontGrounded ? frontShare : 0f) + (input.RearGrounded ? 1f - frontShare : 0f);
            float rollTarget = contact * TargetRollGain(input.SpeedMs, input.Wetness);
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

            // ---- free front wheel: heard only while it is off the road, slowing down with it
            float spin = MathUtil.Clamp01(MathUtil.Abs(input.FrontWheelSpeedMs) / MathUtil.Max(1f, cfg.SpinFullSpeedMs));
            spinGain = Approach(spinGain, FrontAirborne && !input.FrontGrounded ? cfg.SpinMaxGain * spin : 0f, dt);
            spinPitch = MathUtil.Lerp(cfg.SpinPitchMin, cfg.SpinPitchMax, spin);
        }

        /// <summary>
        /// One physics step: suspension bumps (compression rate above the threshold) and the front wheel's touchdown.
        /// Feeding it per rendered frame would divide a 100 Hz change by the frame time, so its sensitivity would
        /// depend on the frame rate. Read <see cref="BumpTriggered"/> / <see cref="ChirpTriggered"/> after each call.
        /// </summary>
        public void StepContact(in Input input, float dt)
        {
            dt = MathUtil.Max(0f, dt);
            bump = false; bumpGain = 0f; chirpGain = 0f;
            if (!input.FrontGrounded)
            {
                airS += dt;
                airWheelMs = MathUtil.Abs(input.FrontWheelSpeedMs);     // the contact spins the wheel up within a step: keep the speed it had in the air
            }
            else
            {
                if (FrontAirborne)
                {
                    float mismatch = MathUtil.Abs(MathUtil.Abs(input.SpeedMs) - airWheelMs);
                    float c = MathUtil.InverseLerp(cfg.ChirpMinMismatchMs, cfg.ChirpFullMismatchMs, mismatch);
                    if (c > 0f) chirpGain = (0.25f + 0.75f * c) * (1f - 0.8f * WetMix(input.Wetness));
                }
                airS = 0f;
            }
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

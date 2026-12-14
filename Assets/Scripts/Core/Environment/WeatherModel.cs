using System;

namespace NoHesi.Core
{
    /// <summary>Core mirror of the runtime WeatherKind enum (same order).</summary>
    public enum WeatherKindCore { Clear, Overcast, Rain }

    /// <summary>
    /// Weather state machine: Clear / Overcast / Rain with timed transitions. Cloud cover (Overcast01)
    /// and the base rain strength ramp linearly over the transition duration so a storm builds up
    /// (clouds first, then rain) and clears again. Optional automatic changes pick a new target every
    /// few minutes with a rain probability that rises with difficulty.
    /// </summary>
    [Serializable]
    public sealed class WeatherModel
    {
        public float TransitionMinS = 20f;
        public float TransitionMaxS = 60f;
        public float ChangeIntervalMinS = 90f;
        public float ChangeIntervalMaxS = 240f;
        public float RainProbabilityAtMinDifficulty = 0.15f;
        public float RainProbabilityAtMaxDifficulty = 0.4f;
        public float RainStrengthMin = 0.3f;
        public float RainStrengthMax = 1f;
        /// <summary>Probability that a non-rain change picks Overcast rather than Clear.</summary>
        public float OvercastProbability = 0.35f;
        public bool AutoChange = true;

        Random rng;
        float timeToChange;
        float transitionRateCloud;   // per second
        float transitionRateRain;

        public WeatherKindCore TargetKind { get; private set; }
        /// <summary>Rain strength the target weather settles at.</summary>
        public float TargetRain { get; private set; }
        public float Overcast01 { get; private set; }
        public float BaseRain { get; private set; }
        public float TransitionDurationS { get; private set; }

        /// <summary>Dominant weather as other systems see it.</summary>
        public WeatherKindCore Kind
        {
            get
            {
                if (BaseRain > 0.05f) return WeatherKindCore.Rain;
                if (Overcast01 > 0.5f) return WeatherKindCore.Overcast;
                return WeatherKindCore.Clear;
            }
        }

        public bool InTransition => MathUtil.Abs(Overcast01 - TargetOvercast) > 1e-3f || MathUtil.Abs(BaseRain - TargetRain) > 1e-3f;
        float TargetOvercast => TargetKind == WeatherKindCore.Clear ? 0f : 1f;

        public WeatherModel(int seed = 1)
        {
            Reseed(seed);
            SetKind(WeatherKindCore.Clear, 0f, true);
        }

        public void Reseed(int seed)
        {
            rng = new Random(seed);
            timeToChange = Range(ChangeIntervalMinS, ChangeIntervalMaxS);
        }

        float Range(float a, float b) => a + (b - a) * (float)rng.NextDouble();

        /// <summary>Starts a transition to a weather kind. rainStrength is used for Rain (0..1).</summary>
        public void SetKind(WeatherKindCore kind, float rainStrength, bool immediate = false, float durationS = -1f)
        {
            TargetKind = kind;
            TargetRain = kind == WeatherKindCore.Rain ? MathUtil.Clamp(rainStrength <= 0f ? RainStrengthMax : rainStrength, 0.05f, 1f) : 0f;
            TransitionDurationS = durationS > 0f ? durationS : Range(TransitionMinS, TransitionMaxS);
            float d = MathUtil.Max(0.1f, TransitionDurationS);
            // Clouds move at full rate; rain builds over the second half of the transition and clears over the first half.
            transitionRateCloud = 1f / d;
            transitionRateRain = MathUtil.Max(MathUtil.Max(TargetRain, BaseRain), 0.05f) / (d * 0.5f);
            if (immediate)
            {
                Overcast01 = TargetOvercast;
                BaseRain = TargetRain;
            }
            timeToChange = Range(ChangeIntervalMinS, ChangeIntervalMaxS);
        }

        /// <summary>Advances the weather. difficulty01 biases automatic changes towards rain.</summary>
        public void Step(float dt, float difficulty01)
        {
            if (dt <= 0f) return;
            float targetCloud = TargetOvercast;
            Overcast01 = MathUtil.MoveTowards(Overcast01, targetCloud, transitionRateCloud * dt);
            // Rain only starts once the sky is mostly overcast and stops before it clears.
            bool rainMayGrow = Overcast01 >= 0.5f;
            float rainTarget = rainMayGrow || TargetRain < BaseRain ? TargetRain : BaseRain;
            BaseRain = MathUtil.MoveTowards(BaseRain, rainTarget, transitionRateRain * dt);

            if (!AutoChange) return;
            timeToChange -= dt;
            if (timeToChange > 0f || InTransition) return;
            float rainP = MathUtil.Lerp(RainProbabilityAtMinDifficulty, RainProbabilityAtMaxDifficulty, MathUtil.Clamp01(difficulty01));
            float roll = (float)rng.NextDouble();
            if (TargetKind == WeatherKindCore.Rain)
            {
                // Storms end: clear or linger as overcast.
                SetKind(roll < OvercastProbability ? WeatherKindCore.Overcast : WeatherKindCore.Clear, 0f);
            }
            else if (roll < rainP) SetKind(WeatherKindCore.Rain, Range(RainStrengthMin, RainStrengthMax));
            else if (roll < rainP + OvercastProbability) SetKind(WeatherKindCore.Overcast, 0f);
            else SetKind(WeatherKindCore.Clear, 0f);
        }
    }
}

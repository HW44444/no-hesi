using System;

namespace NoHesi.Core.Scenes
{
    /// <summary>
    /// Weighted selection used by the gameplay bootstrap to roll the run's time of day and weather from
    /// Inspector weights. Pure and deterministic: the caller supplies the roll (0..1), so the same seed
    /// always yields the same conditions and a run can be reproduced from its seed.
    /// </summary>
    public static class WeightedChoice
    {
        /// <summary>Sum of the non-negative weights (negative entries count as 0).</summary>
        public static float Total(float[] weights)
        {
            if (weights == null) return 0f;
            float total = 0f;
            for (int i = 0; i < weights.Length; i++) if (weights[i] > 0f) total += weights[i];
            return total;
        }

        /// <summary>
        /// Index selected by a roll in [0, 1). Entry i owns the interval [cum(i-1), cum(i)) / total.
        /// A roll of exactly 1 (or above) returns the last positive entry; with no positive weight index 0.
        /// </summary>
        public static int Pick(float[] weights, float roll01)
        {
            if (weights == null || weights.Length == 0) return 0;
            float total = Total(weights);
            if (total <= 0f) return 0;
            float r = MathUtil.Clamp(roll01, 0f, 1f) * total;
            float cum = 0f;
            int lastPositive = 0;
            for (int i = 0; i < weights.Length; i++)
            {
                if (weights[i] <= 0f) continue;
                lastPositive = i;
                cum += weights[i];
                if (r < cum) return i;
            }
            return lastPositive;
        }

        /// <summary>Probability of entry i under these weights (for tests and the debug readout).</summary>
        public static float Probability(float[] weights, int index)
        {
            float total = Total(weights);
            if (total <= 0f || weights == null || index < 0 || index >= weights.Length || weights[index] <= 0f) return 0f;
            return weights[index] / total;
        }
    }

    /// <summary>
    /// Seeded source of rolls for <see cref="WeightedChoice"/>. One instance per run; the seed is stored in the
    /// run summary so a run's conditions can be replayed.
    /// </summary>
    public sealed class SeededRoller
    {
        Random rng;
        int seed;

        public int Seed => seed;

        public SeededRoller(int seed) { Reset(seed); }

        public void Reset(int newSeed)
        {
            seed = newSeed;
            rng = new Random(newSeed);
        }

        /// <summary>Uniform roll in [0, 1).</summary>
        public float NextRoll() => (float)rng.NextDouble();

        /// <summary>Picks an index from the weights with the next roll.</summary>
        public int Pick(float[] weights) => WeightedChoice.Pick(weights, NextRoll());

        /// <summary>Uniform float in [min, max).</summary>
        public float Range(float min, float max) => min + (max - min) * NextRoll();

        /// <summary>Derives a seed for a sub-system (road, traffic, weather) so one run seed fixes everything.</summary>
        public int DeriveSeed(int salt)
        {
            unchecked
            {
                int h = seed * 1000003 + salt * 7919 + 17;
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                return h == 0 ? salt + 1 : h;
            }
        }
    }
}

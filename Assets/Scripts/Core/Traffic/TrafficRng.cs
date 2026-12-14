using System;

namespace NoHesi.Core.Traffic
{
    /// <summary>
    /// Small deterministic xorshift32 generator used by every traffic decision so that a run seed
    /// reproduces the same traffic. A struct so brains can embed it without allocation; copy
    /// semantics are intentional (pass by ref to advance a shared stream).
    /// </summary>
    public struct TrafficRng
    {
        uint state;

        public TrafficRng(int seed)
        {
            // Scramble the seed so that nearby seeds give unrelated streams; never allow zero.
            uint s = (uint)seed * 2654435761u + 0x9E3779B9u;
            s ^= s >> 16; s *= 0x85EBCA6Bu; s ^= s >> 13;
            state = s == 0u ? 0x1234567u : s;
        }

        public uint NextUInt()
        {
            uint x = state;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            state = x;
            return x;
        }

        /// <summary>Uniform in [0, 1).</summary>
        public float NextFloat() => (NextUInt() >> 8) * (1f / 16777216f);

        public float Range(float min, float max) => min + (max - min) * NextFloat();

        public int RangeInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            return minInclusive + (int)(NextUInt() % (uint)(maxExclusive - minInclusive));
        }

        public bool Chance(float probability) => probability > 0f && NextFloat() < probability;

        /// <summary>Standard normal sample (Box–Muller, one value per call).</summary>
        public float Gaussian()
        {
            float u1 = 1f - NextFloat();
            float u2 = NextFloat();
            return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }

        /// <summary>Derives an independent seed for a child stream (vehicle brains).</summary>
        public int NextSeed() => (int)(NextUInt() ^ 0x5bd1e995u);
    }
}

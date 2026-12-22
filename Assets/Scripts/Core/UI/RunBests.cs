using System;

namespace NoHesi.Core.UI
{
    /// <summary>Personal bests a finished run can beat (design §2.5 "Personal bests that were beaten").</summary>
    [Flags]
    public enum BeatenBests
    {
        None = 0,
        Distance = 1,
        TopSpeed = 2,
        WheelieDistance = 4,
        WheelieTime = 8,
        Payout = 16,
        Combo = 32,
    }

    /// <summary>The save's personal bests as they stood before a run was credited.</summary>
    public struct BestsSnapshot
    {
        public bool Valid;
        public float TopSpeedMs;
        public float WheelieM;
        public float WheelieS;
        public long Money;
        public int Combo;

        public static BestsSnapshot From(PlayerStats stats)
        {
            if (stats == null) return default;
            return new BestsSnapshot
            {
                Valid = true,
                TopSpeedMs = stats.topSpeedMs,
                WheelieM = stats.bestWheelieM,
                WheelieS = stats.bestWheelieS,
                Money = stats.bestMoney,
                Combo = stats.bestNearMissCombo,
            };
        }
    }

    /// <summary>
    /// Works out which personal bests a run beat. The save is credited (and its bests overwritten) before the
    /// summary screen is built, so the screen compares the run against a snapshot taken when the run started.
    /// </summary>
    public static class RunBests
    {
        /// <summary>Most labels <see cref="Labels"/> can write.</summary>
        public const int MaxLabels = 6;

        /// <summary>
        /// Bests beaten by the run. Distance comes from the summary's own flag (set where the run is credited);
        /// the others need a valid snapshot and a strictly larger value. A combo counts from a chain of two.
        /// </summary>
        public static BeatenBests Beaten(RunSummary s, in BestsSnapshot before)
        {
            if (s == null) return BeatenBests.None;
            var b = BeatenBests.None;
            if (s.IsNewBestDistance) b |= BeatenBests.Distance;
            if (!before.Valid) return b;
            if (s.topSpeedMs > before.TopSpeedMs + 0.05f) b |= BeatenBests.TopSpeed;
            if (s.wheelieCount > 0 && s.longestWheelieM > before.WheelieM + 0.05f) b |= BeatenBests.WheelieDistance;
            if (s.wheelieCount > 0 && s.longestWheelieS > before.WheelieS + 0.005f) b |= BeatenBests.WheelieTime;
            if (s.moneyTotal > 0 && s.moneyTotal > before.Money) b |= BeatenBests.Payout;
            if (s.bestCombo >= 2 && s.bestCombo > before.Combo) b |= BeatenBests.Combo;
            return b;
        }

        /// <summary>Writes the badge texts (literals) in display order; returns how many. A longer and a longer-lasting wheelie share one badge.</summary>
        public static int Labels(BeatenBests beaten, string[] into)
        {
            if (into == null) return 0;
            int n = 0;
            if ((beaten & BeatenBests.Distance) != 0 && n < into.Length) into[n++] = "NEW BEST DISTANCE";
            if ((beaten & BeatenBests.TopSpeed) != 0 && n < into.Length) into[n++] = "NEW TOP SPEED";
            if ((beaten & BeatenBests.WheelieDistance) != 0 && n < into.Length) into[n++] = "NEW LONGEST WHEELIE";
            else if ((beaten & BeatenBests.WheelieTime) != 0 && n < into.Length) into[n++] = "NEW LONGEST WHEELIE TIME";
            if ((beaten & BeatenBests.Combo) != 0 && n < into.Length) into[n++] = "NEW BEST COMBO";
            if ((beaten & BeatenBests.Payout) != 0 && n < into.Length) into[n++] = "NEW BEST PAYOUT";
            return n;
        }
    }
}

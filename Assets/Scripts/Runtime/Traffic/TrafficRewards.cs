using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Traffic
{
    /// <summary>
    /// Shared reward plumbing for the proximity detectors: the Progression area's <see cref="Economy"/>
    /// formulas (design §9.5/§9.6/§12.1) and one combo chain shared by near misses and lane splits.
    /// The combo resets when a run starts: the detectors call <see cref="ResetCombo"/> from their own
    /// RunStarted handlers, which are subscribed per scene (a static subscription here would be dropped
    /// by RunEvents.ClearAll on scene teardown and never come back).
    /// </summary>
    public static class TrafficRewards
    {
        static readonly ComboTracker combo = new ComboTracker();

        public static ComboTracker Combo => combo;

        /// <summary>Clears the shared combo chain (called by every detector at run start; idempotent).</summary>
        public static void ResetCombo() => combo.Reset();

        /// <summary>Money for a near miss, advancing the shared combo. nowS is the game time of the event.</summary>
        public static long NearMissReward(ref NearMissInfo info, float nowS, bool duringWheelie)
        {
            float multiplier = combo.Register(nowS);
            info.Reward = Economy.Default.Reward(in info, multiplier, duringWheelie);
            return info.Reward;
        }

        /// <summary>Money for a lane split, advancing the shared combo.</summary>
        public static long LaneSplitReward(ref LaneSplitInfo info, float nowS)
        {
            float multiplier = combo.Register(nowS);
            info.Reward = Economy.Default.Reward(in info, multiplier);
            return info.Reward;
        }

        /// <summary>Seconds left on the combo chain, for the HUD.</summary>
        public static float ComboRemaining => combo.Remaining(Time.time);
    }
}

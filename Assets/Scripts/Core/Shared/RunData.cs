using System;

namespace NoHesi.Core
{
    public enum RunEndReason { None, Crashed, Caught, Quit }

    public enum CrashCause { Collision, LoopOut, LowSide, HighSide, ExtremeLean, Fall }

    /// <summary>Everything the run summary screen and the economy need about a finished run.</summary>
    [Serializable]
    public sealed class RunSummary
    {
        public RunEndReason endReason;
        public CrashCause crashCause;
        public float distanceM;
        public float durationS;
        public float topSpeedMs;
        public float averageSpeedMs;
        public int nearMisses;
        public int laneSplits;
        public int wheelieCount;
        public int loopOuts;
        public float longestWheelieM;
        public float longestWheelieS;
        public float totalWheelieM;
        public float maxWheelieAngleDeg;
        public float maxLeanDeg;
        public float policeThreatAtEnd;
        public string bikeId;

        // Money breakdown (all in whole currency units)
        public long moneyDistance;
        public long moneyWheelies;
        public long moneyNearMisses;
        public long moneyLaneSplits;
        public long moneyLongRunBonus;
        public long moneyTotal;

        public bool IsNewBestDistance;

        /// <summary>Added for the save's lastRun record (design §12.6): the run seed the road/traffic/weather were rolled from.</summary>
        public int seed;
    }

    public struct CrashInfo
    {
        public CrashCause Cause;
        public float SpeedMs;
        public float ImpulseNs;
        public float ImpactAngleDeg;   // 0 = head-on, 90 = glancing
        public float LeanDeg;
        public float PitchDeg;
        public bool WasWheelie;
        public float Severity;         // 0..1, drives camera/audio/ragdoll force
        public string ObjectTag;
    }

    public struct NearMissInfo
    {
        public float GapM;
        public float ClosingSpeedMs;
        public float PlayerSpeedMs;
        public string VehicleType;
        public long Reward;
    }

    public struct LaneSplitInfo
    {
        public float GapM;             // lateral gap between the two vehicles
        public float PlayerSpeedMs;
        public float LengthM;          // distance travelled while between vehicles
        public long Reward;
    }

    public struct WheelieResult
    {
        public float DistanceM;
        public float DurationS;
        public float MaxAngleDeg;
        public float AverageBalanceErrorDeg;   // lower is cleaner
        public float LandingPitchRateDegS;     // nose-down rate at touchdown, lower is smoother
        public float LandingQuality;           // 0..1
        public bool LoopedOut;
        public long Reward;
        // ---- Added by Progression (Economy.Reward uses them; 0 = unknown and falls back to MaxAngleDeg / no speed bonus / 47°) ----
        public float AverageAngleDeg;          // mean pitch angle while the front wheel was up (θ_avg in design §7.9)
        public float AverageSpeedMs;           // mean ground speed during the wheelie (v_avg in design §7.9)
        public float BalancePointDeg;          // the bike's balance point at the time (θ_b in design §7.9)
        // ---- Added by Wheelie ----
        public bool Crashed;                   // ended by a crash that was not a loop-out (never landed): pays nothing
    }

    /// <summary>
    /// Process-wide gameplay events. Static so that pure Core systems (economy, stats)
    /// can subscribe without a scene reference. Runtime raises, anybody listens.
    /// Always clear subscriptions on scene teardown (see RunEvents.ClearAll).
    /// </summary>
    public static class RunEvents
    {
        public static event Action RunStarted;
        public static event Action<RunSummary> RunEnded;
        public static event Action<CrashInfo> Crashed;
        public static event Action<NearMissInfo> NearMiss;
        public static event Action<LaneSplitInfo> LaneSplit;
        public static event Action WheelieStarted;
        public static event Action<WheelieResult> WheelieEnded;
        public static event Action<float> PoliceThreatChanged;   // 0..1
        public static event Action<long> MoneyChanged;           // new wallet balance
        public static event Action<string> Notification;         // short HUD toast text

        public static void RaiseRunStarted() => RunStarted?.Invoke();
        public static void RaiseRunEnded(RunSummary s) => RunEnded?.Invoke(s);
        public static void RaiseCrashed(CrashInfo c) => Crashed?.Invoke(c);
        public static void RaiseNearMiss(NearMissInfo n) => NearMiss?.Invoke(n);
        public static void RaiseLaneSplit(LaneSplitInfo l) => LaneSplit?.Invoke(l);
        public static void RaiseWheelieStarted() => WheelieStarted?.Invoke();
        public static void RaiseWheelieEnded(WheelieResult w) => WheelieEnded?.Invoke(w);
        public static void RaisePoliceThreatChanged(float t) => PoliceThreatChanged?.Invoke(t);
        public static void RaiseMoneyChanged(long m) => MoneyChanged?.Invoke(m);
        public static void RaiseNotification(string text) => Notification?.Invoke(text);

        public static void ClearAll()
        {
            RunStarted = null; RunEnded = null; Crashed = null; NearMiss = null; LaneSplit = null;
            WheelieStarted = null; WheelieEnded = null; PoliceThreatChanged = null; MoneyChanged = null; Notification = null;
        }
    }
}

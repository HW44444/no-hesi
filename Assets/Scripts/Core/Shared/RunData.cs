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

        /// <summary>
        /// Appended for the summary's "near misses with best combo" line (design §2.5): the longest chain of near misses
        /// and lane splits of the run (the ComboTracker's best streak; 0 or 1 = no chain). Filled by Economy.BuildSummary.
        /// </summary>
        public int bestCombo;

        /// <summary>Appended for the summary's cause line (design §2.5 "at 236 km/h"): ground speed at the crash, m/s (0 = no crash or unknown). From CrashInfo.SpeedMs of the crash that ended the run.</summary>
        public float crashSpeedMs;
        /// <summary>Appended with crashSpeedMs: CrashInfo.ObjectTag of that crash ("Traffic", "Police", "Environment", ...; "" = none).</summary>
        public string crashObjectTag = "";

        /// <summary>Appended for the summary's cause line (design §2.5 "Caught — below 140 km/h for 11 s"): the minimum speed in force when the run ended, m/s (0 = none).</summary>
        public float minimumSpeedMs;
        /// <summary>Appended with minimumSpeedMs: seconds the rider had spent below the minimum since the police last had nothing on them (0 = was not below it).</summary>
        public float belowMinimumS;
    }

    public struct CrashInfo
    {
        /// <summary>ObjectTag of a crash raised by the world-bounds rule: the bike left the road or fell out of the world
        /// (Cause Fall without it is a bike that tipped over on the road).</summary>
        public const string WorldBoundsTag = "World";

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
        public int VehicleId;            // TrafficVehicle.Id of the passed vehicle; only meaningful when SideSign is not 0
        public float SideSign;           // side it was passed on, seen from the bike: -1 left, +1 right, 0 = not known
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
    /// <para>
    /// Lifetime: a subscription lives until its owner removes it. Scene objects subscribe in OnEnable and
    /// unsubscribe in OnDisable; objects that survive scene changes (the SaveSystem) therefore stay subscribed
    /// across them. Nothing clears the events when a scene unloads. <see cref="ClearAll"/> is for test tear-down
    /// and for the start of a play session only.
    /// </para>
    /// <para>
    /// Delivery: every handler is called, in subscription order, even when an earlier one throws, so one broken
    /// listener cannot keep the run payout, the summary screen or the crash sequence from happening. A thrown
    /// exception goes to <see cref="HandlerFailed"/> (the Runtime routes it to the Unity console); with no sink
    /// installed (plain dotnet tests) the first exception is rethrown after all handlers have run. Raising
    /// allocates nothing; subscribing and unsubscribing copy the handler array.
    /// </para>
    /// </summary>
    public static class RunEvents
    {
        static Action[] runStarted = Array.Empty<Action>();
        static Action<RunSummary>[] runEnded = Array.Empty<Action<RunSummary>>();
        static Action<CrashInfo>[] crashed = Array.Empty<Action<CrashInfo>>();
        static Action<NearMissInfo>[] nearMiss = Array.Empty<Action<NearMissInfo>>();
        static Action<LaneSplitInfo>[] laneSplit = Array.Empty<Action<LaneSplitInfo>>();
        static Action[] wheelieStarted = Array.Empty<Action>();
        static Action<WheelieResult>[] wheelieEnded = Array.Empty<Action<WheelieResult>>();
        static Action<float>[] policeThreatChanged = Array.Empty<Action<float>>();
        static Action<long>[] moneyChanged = Array.Empty<Action<long>>();
        static Action<string>[] notification = Array.Empty<Action<string>>();

        public static event Action RunStarted { add => Add(ref runStarted, value); remove => Remove(ref runStarted, value); }
        public static event Action<RunSummary> RunEnded { add => Add(ref runEnded, value); remove => Remove(ref runEnded, value); }
        public static event Action<CrashInfo> Crashed { add => Add(ref crashed, value); remove => Remove(ref crashed, value); }
        public static event Action<NearMissInfo> NearMiss { add => Add(ref nearMiss, value); remove => Remove(ref nearMiss, value); }
        public static event Action<LaneSplitInfo> LaneSplit { add => Add(ref laneSplit, value); remove => Remove(ref laneSplit, value); }
        public static event Action WheelieStarted { add => Add(ref wheelieStarted, value); remove => Remove(ref wheelieStarted, value); }
        public static event Action<WheelieResult> WheelieEnded { add => Add(ref wheelieEnded, value); remove => Remove(ref wheelieEnded, value); }
        /// <summary>Police threat 0..1.</summary>
        public static event Action<float> PoliceThreatChanged { add => Add(ref policeThreatChanged, value); remove => Remove(ref policeThreatChanged, value); }
        /// <summary>New wallet balance.</summary>
        public static event Action<long> MoneyChanged { add => Add(ref moneyChanged, value); remove => Remove(ref moneyChanged, value); }
        /// <summary>Short HUD toast text.</summary>
        public static event Action<string> Notification { add => Add(ref notification, value); remove => Remove(ref notification, value); }

        /// <summary>
        /// Sink for an exception thrown by a handler. The Runtime installs Debug.LogException at the start of a play
        /// session; null (the default, and what the dotnet tests run with) rethrows the first exception of a raise
        /// once every handler has been called.
        /// </summary>
        public static Action<Exception> HandlerFailed;

        public static void RaiseRunStarted() => Invoke(runStarted);
        public static void RaiseRunEnded(RunSummary s) => Invoke(runEnded, s);
        public static void RaiseCrashed(CrashInfo c) => Invoke(crashed, c);
        public static void RaiseNearMiss(NearMissInfo n) => Invoke(nearMiss, n);
        public static void RaiseLaneSplit(LaneSplitInfo l) => Invoke(laneSplit, l);
        public static void RaiseWheelieStarted() => Invoke(wheelieStarted);
        public static void RaiseWheelieEnded(WheelieResult w) => Invoke(wheelieEnded, w);
        public static void RaisePoliceThreatChanged(float t) => Invoke(policeThreatChanged, t);
        public static void RaiseMoneyChanged(long m) => Invoke(moneyChanged, m);
        public static void RaiseNotification(string text) => Invoke(notification, text);

        /// <summary>Number of handlers currently subscribed across all events (leak checks in tests and diagnostics).</summary>
        public static int SubscriberCount =>
            runStarted.Length + runEnded.Length + crashed.Length + nearMiss.Length + laneSplit.Length +
            wheelieStarted.Length + wheelieEnded.Length + policeThreatChanged.Length + moneyChanged.Length + notification.Length;

        /// <summary>
        /// Drops every subscription. For test tear-down and the start of a play session; never call it on a scene
        /// change, because listeners that live across scenes (the SaveSystem's run payout) would go deaf.
        /// </summary>
        public static void ClearAll()
        {
            runStarted = Array.Empty<Action>();
            runEnded = Array.Empty<Action<RunSummary>>();
            crashed = Array.Empty<Action<CrashInfo>>();
            nearMiss = Array.Empty<Action<NearMissInfo>>();
            laneSplit = Array.Empty<Action<LaneSplitInfo>>();
            wheelieStarted = Array.Empty<Action>();
            wheelieEnded = Array.Empty<Action<WheelieResult>>();
            policeThreatChanged = Array.Empty<Action<float>>();
            moneyChanged = Array.Empty<Action<long>>();
            notification = Array.Empty<Action<string>>();
        }

        // ------------------------------------------------------------------ handler lists (copy on write)

        // The arrays are never mutated in place: a raise iterates the array it started with, so a handler may
        // subscribe or unsubscribe (itself or others) while the event is being raised, exactly as with a C# event.
        static void Add<T>(ref T[] list, T handler) where T : Delegate
        {
            if (handler == null) return;
            var parts = handler.GetInvocationList();
            var old = list;
            var grown = new T[old.Length + parts.Length];
            Array.Copy(old, grown, old.Length);
            for (int i = 0; i < parts.Length; i++) grown[old.Length + i] = (T)parts[i];
            list = grown;
        }

        static void Remove<T>(ref T[] list, T handler) where T : Delegate
        {
            if (handler == null) return;
            var parts = handler.GetInvocationList();
            // Like Delegate.Remove: each handler takes out its most recent subscription.
            for (int p = parts.Length - 1; p >= 0; p--)
            {
                var old = list;
                int at = -1;
                for (int i = old.Length - 1; i >= 0; i--)
                    if (old[i].Equals(parts[p])) { at = i; break; }
                if (at < 0) continue;
                if (old.Length == 1) { list = Array.Empty<T>(); continue; }
                var shrunk = new T[old.Length - 1];
                Array.Copy(old, 0, shrunk, 0, at);
                Array.Copy(old, at + 1, shrunk, at, old.Length - at - 1);
                list = shrunk;
            }
        }

        static void Invoke(Action[] handlers)
        {
            Exception first = null;
            for (int i = 0; i < handlers.Length; i++)
            {
                try { handlers[i](); }
                catch (Exception e) { Report(e, ref first); }
            }
            if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        }

        static void Invoke<T>(Action<T>[] handlers, T arg)
        {
            Exception first = null;
            for (int i = 0; i < handlers.Length; i++)
            {
                try { handlers[i](arg); }
                catch (Exception e) { Report(e, ref first); }
            }
            if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
        }

        static void Report(Exception e, ref Exception first)
        {
            var sink = HandlerFailed;
            if (sink == null) { if (first == null) first = e; return; }
            // A sink that throws must not break delivery either; its own failure is the one that surfaces.
            try { sink(e); }
            catch (Exception sinkFailure) { if (first == null) first = sinkFailure; }
        }
    }
}

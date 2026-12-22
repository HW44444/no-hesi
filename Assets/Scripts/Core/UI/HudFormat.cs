using System;

namespace NoHesi.Core.UI
{
    /// <summary>
    /// Pure formatting helpers for the HUD and menus: speed / distance / money / time text, gear labels,
    /// shop rating bars and run-end descriptions. Everything here is engine-independent and unit-tested;
    /// the UI controllers only decide *when* to call these (coalesced at 30 Hz so strings are only built
    /// when a displayed value actually changes).
    /// </summary>
    public static class HudFormat
    {
        static readonly string[] gearLabels = { "N", "1", "2", "3", "4", "5", "6", "7", "8", "9" };
        [ThreadStatic] static char[] scratch;

        /// <summary>Rounded display speed (km/h or mph) for a signed ground speed in m/s. Always ≥ 0.</summary>
        public static int SpeedValue(float speedMs, SpeedUnit unit)
        {
            float v = Units.DisplaySpeed(MathUtil.Abs(speedMs), unit);
            if (float.IsNaN(v) || float.IsInfinity(v)) return 0;
            return (int)MathUtil.Floor(v + 0.5f);
        }

        /// <summary>Display distance in tenths of the unit (12.4 km → 124), floored so the odometer never shows distance not yet ridden.</summary>
        public static int DistanceTenths(float meters, SpeedUnit unit)
        {
            float v = Units.DisplayDistance(MathUtil.Max(0f, meters), unit) * 10f;
            if (float.IsNaN(v) || float.IsInfinity(v)) return 0;
            return (int)MathUtil.Floor(v + 1e-4f);
        }

        /// <summary>"12.4" for 12 400 m in km mode. One allocation; call only when the tenths value changed.</summary>
        public static string FormatDistance(float meters, SpeedUnit unit) => FormatTenths(DistanceTenths(meters, unit));

        /// <summary>Formats an integer number of tenths as "whole.tenth" ("124" → "12.4").</summary>
        public static string FormatTenths(int tenths)
        {
            if (tenths < 0) tenths = 0;
            var buf = Scratch();
            int n = WriteInt(buf, 0, tenths / 10, false);
            buf[n++] = '.';
            buf[n++] = (char)('0' + tenths % 10);
            return new string(buf, 0, n);
        }

        /// <summary>"$12,450" with thousands separators; negative values as "-$5". One allocation.</summary>
        public static string FormatMoney(long amount, string symbol = "$")
        {
            var buf = Scratch();
            int n = 0;
            if (amount < 0) { buf[n++] = '-'; amount = -amount; }
            if (symbol != null) for (int i = 0; i < symbol.Length && n < buf.Length - 1; i++) buf[n++] = symbol[i];
            n = WriteLong(buf, n, amount, true);
            return new string(buf, 0, n);
        }

        /// <summary>"+$385" / "-$20" reward deltas.</summary>
        public static string FormatMoneyDelta(long delta, string symbol = "$")
        {
            if (delta < 0) return FormatMoney(delta, symbol);
            return "+" + FormatMoney(delta, symbol);
        }

        /// <summary>"5:10" or "1:02:03" for a duration in seconds (floored to whole seconds).</summary>
        public static string FormatDuration(float seconds)
        {
            if (seconds < 0f || float.IsNaN(seconds)) seconds = 0f;
            int total = (int)MathUtil.Floor(seconds);
            int h = total / 3600, m = (total / 60) % 60, s = total % 60;
            var buf = Scratch();
            int n = 0;
            if (h > 0)
            {
                n = WriteInt(buf, n, h, false);
                buf[n++] = ':';
                buf[n++] = (char)('0' + m / 10);
                buf[n++] = (char)('0' + m % 10);
            }
            else n = WriteInt(buf, n, m, false);
            buf[n++] = ':';
            buf[n++] = (char)('0' + s / 10);
            buf[n++] = (char)('0' + s % 10);
            return new string(buf, 0, n);
        }

        /// <summary>Gear label: 0 → "N", 1..9 → digit. Cached strings, never allocates.</summary>
        public static string GearLabel(int gear)
        {
            if (gear < 0) gear = 0;
            if (gear >= gearLabels.Length) gear = gearLabels.Length - 1;
            return gearLabels[gear];
        }

        /// <summary>Shop rating 0..10 → bar fill fraction 0..1.</summary>
        public static float Rating01(float rating) => MathUtil.Clamp01(rating / 10f);

        /// <summary>Percent 0..100 as an int for a 0..1 fraction.</summary>
        public static int Percent(float fraction01) => (int)MathUtil.Floor(MathUtil.Clamp01(fraction01) * 100f + 0.5f);

        /// <summary>Top speed text: "299 km/h".</summary>
        public static string FormatSpeedWithUnit(float speedMs, SpeedUnit unit)
        {
            var buf = Scratch();
            int n = WriteInt(buf, 0, SpeedValue(speedMs, unit), false);
            buf[n++] = ' ';
            string label = Units.SpeedLabel(unit);
            for (int i = 0; i < label.Length; i++) buf[n++] = char.ToLowerInvariant(label[i]);
            return new string(buf, 0, n);
        }

        /// <summary>Distance text with unit: "12.4 km".</summary>
        public static string FormatDistanceWithUnit(float meters, SpeedUnit unit) => FormatDistance(meters, unit) + " " + Units.DistanceLabel(unit);

        /// <summary>Feet per metre (short distances in MPH mode).</summary>
        public const float FeetPerMeter = 3.28084f;
        /// <summary>Kilometre mode: distances below this many metres are written in whole metres.</summary>
        public const float ShortDistanceMaxM = 1000f;
        /// <summary>Mile mode: distances below this many miles are written in whole feet.</summary>
        public const float ShortDistanceMaxMiles = 0.5f;

        /// <summary>
        /// Distance text for lengths that are usually far below a kilometre (wheelies): whole metres ("95 m") or,
        /// in MPH mode, whole feet ("312 ft"), rounded to nearest; from 1 km / half a mile up it falls back to the
        /// odometer form ("1.2 km", "0.6 mi"). The tenths-of-a-kilometre form would read "0.0 km" for a 95 m wheelie.
        /// </summary>
        public static string FormatShortDistance(float meters, SpeedUnit unit)
        {
            if (float.IsNaN(meters) || float.IsInfinity(meters) || meters < 0f) meters = 0f;
            bool mph = unit == SpeedUnit.Mph;
            if (mph ? Units.MetersToMiles(meters) >= ShortDistanceMaxMiles : meters >= ShortDistanceMaxM) return FormatDistanceWithUnit(meters, unit);
            int whole = (int)MathUtil.Floor((mph ? meters * FeetPerMeter : meters) + 0.5f);
            var buf = Scratch();
            int n = WriteInt(buf, 0, whole, false);
            buf[n++] = ' ';
            if (mph) { buf[n++] = 'f'; buf[n++] = 't'; } else buf[n++] = 'm';
            return new string(buf, 0, n);
        }

        /// <summary>
        /// "12" or, when the run had a chain of at least two, "12  (best combo 5)": the near-miss row of the run
        /// summary (design §2.5). <paramref name="bestCombo"/> is the longest near-miss / lane-split chain.
        /// </summary>
        public static string FormatCountWithCombo(int count, int bestCombo)
        {
            if (count < 0) count = 0;
            var buf = Scratch();
            int n = WriteInt(buf, 0, count, false);
            if (bestCombo >= 2)
            {
                const string mid = "  (best combo ";
                for (int i = 0; i < mid.Length; i++) buf[n++] = mid[i];
                n = WriteInt(buf, n, bestCombo, false);
                buf[n++] = ')';
            }
            return new string(buf, 0, n);
        }

        /// <summary>Short player-facing cause for the run end ("Looped out", "Rear-ended traffic", "Caught by police").</summary>
        public static string EndReasonTitle(RunEndReason reason, CrashCause cause)
        {
            switch (reason)
            {
                case RunEndReason.Caught: return "CAUGHT";
                case RunEndReason.Quit: return "RUN ABANDONED";
                case RunEndReason.Crashed:
                    switch (cause)
                    {
                        case CrashCause.LoopOut: return "LOOPED OUT";
                        case CrashCause.LowSide: return "LOW-SIDED";
                        case CrashCause.HighSide: return "HIGH-SIDED";
                        case CrashCause.ExtremeLean: return "WASHED OUT";
                        case CrashCause.Fall: return "WENT DOWN";
                        default: return "CRASHED";
                    }
                default: return "RUN OVER";
            }
        }

        /// <summary>One-line description for the summary screen (design §2.5), built from the summary fields.</summary>
        public static string EndReasonDescription(RunSummary s, SpeedUnit unit)
        {
            if (s == null) return "";
            // Speed at the crash; a summary without one (older callers) quotes the top speed instead.
            bool hasCrashSpeed = s.crashSpeedMs > 0f;
            string at = hasCrashSpeed ? " at " + FormatSpeedWithUnit(s.crashSpeedMs, unit) : "";
            string speedNote = hasCrashSpeed ? at : ", top speed " + FormatSpeedWithUnit(s.topSpeedMs, unit);
            switch (s.endReason)
            {
                case RunEndReason.Caught:
                    if (s.belowMinimumS > 0f && s.minimumSpeedMs > 0f)
                        return "Caught below " + FormatSpeedWithUnit(s.minimumSpeedMs, unit) + " for " + Math.Max(1, (int)MathUtil.Round(s.belowMinimumS)) + " s, after " + FormatDistanceWithUnit(s.distanceM, unit);
                    return "Caught by the police after " + FormatDistanceWithUnit(s.distanceM, unit) + " (threat " + Percent(s.policeThreatAtEnd) + "%)";
                case RunEndReason.Quit:
                    return "Quit to the menu after " + FormatDistanceWithUnit(s.distanceM, unit);
                case RunEndReason.Crashed:
                    switch (s.crashCause)
                    {
                        case CrashCause.LoopOut: return "Looped out of a wheelie at " + Degrees(s.maxWheelieAngleDeg) + (hasCrashSpeed ? " and " + FormatSpeedWithUnit(s.crashSpeedMs, unit) : "") + " after " + FormatDistanceWithUnit(s.distanceM, unit);
                        case CrashCause.LowSide: return "Lost the front at " + Degrees(s.maxLeanDeg) + " of lean" + (hasCrashSpeed ? " and " + FormatSpeedWithUnit(s.crashSpeedMs, unit) : speedNote);
                        case CrashCause.HighSide: return "High-sided under power" + speedNote;
                        case CrashCause.ExtremeLean: return "Leaned past the limit (" + Degrees(s.maxLeanDeg) + ")" + speedNote;
                        case CrashCause.Fall:
                            // One cause, two events: leaving the road (the world-bounds rule tags it) and a bike that tips over on it.
                            return (s.crashObjectTag == CrashInfo.WorldBoundsTag ? "Left the road" : "Dropped the bike") + at + " after " + FormatDistanceWithUnit(s.distanceM, unit);
                        default: return CollisionPhrase(s.crashObjectTag) + at + " after " + FormatDistanceWithUnit(s.distanceM, unit) + (hasCrashSpeed ? "" : speedNote);
                    }
                default:
                    return "Run ended after " + FormatDistanceWithUnit(s.distanceM, unit);
            }
        }

        /// <summary>What a collision hit, from CrashInfo.ObjectTag (the Runtime Tags / CrashSystem names). No tag = unknown object.</summary>
        static string CollisionPhrase(string objectTag)
        {
            switch (objectTag)
            {
                case "Traffic": return "Hit traffic";
                case "Police": return "Hit a police car";
                case "Environment": return "Hit the roadside";
                default: return "Crashed";
            }
        }

        static string Degrees(float deg)
        {
            var buf = Scratch();
            int n = WriteInt(buf, 0, (int)MathUtil.Floor(MathUtil.Abs(deg) + 0.5f), false);
            buf[n++] = '°';
            return new string(buf, 0, n);
        }

        static char[] Scratch() => scratch ?? (scratch = new char[64]);

        static int WriteInt(char[] buf, int pos, int value, bool separators) => WriteLong(buf, pos, value, separators);

        /// <summary>Writes a non-negative integer into the buffer, optionally with thousands separators. Returns the new position.</summary>
        internal static int WriteLong(char[] buf, int pos, long value, bool separators)
        {
            if (value < 0) value = 0;
            if (value == 0) { buf[pos++] = '0'; return pos; }
            int digits = 0;
            long tmp = value;
            while (tmp > 0) { digits++; tmp /= 10; }
            int seps = separators ? (digits - 1) / 3 : 0;
            int end = pos + digits + seps;
            int i = end - 1;
            int written = 0;
            while (value > 0)
            {
                if (separators && written > 0 && written % 3 == 0) buf[i--] = ',';
                buf[i--] = (char)('0' + value % 10);
                value /= 10;
                written++;
            }
            return end;
        }
    }

    /// <summary>
    /// Caches the string form of small non-negative integers so a value that changes every frame
    /// (speed digits, rpm, distances) never allocates. Values outside the range fall back to ToString().
    /// </summary>
    public sealed class IntStringCache
    {
        readonly string[] cache;

        public IntStringCache(int maxInclusive)
        {
            if (maxInclusive < 0) maxInclusive = 0;
            cache = new string[maxInclusive + 1];
        }

        public int Capacity => cache.Length;

        public string Get(int value)
        {
            if (value < 0 || value >= cache.Length) return value.ToString();
            var s = cache[value];
            if (s == null) { s = value.ToString(); cache[value] = s; }
            return s;
        }

        /// <summary>Fills the whole cache up front (warm-up, so the first display of a value does not allocate).</summary>
        public void Prewarm()
        {
            for (int i = 0; i < cache.Length; i++) if (cache[i] == null) cache[i] = i.ToString();
        }
    }
}

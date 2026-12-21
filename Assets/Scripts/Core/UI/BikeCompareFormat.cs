using System.Globalization;

namespace NoHesi.Core.UI
{
    /// <summary>
    /// Text for the shop's comparison of a bike against the selected one (design §13.2) and for the garage's
    /// stat values. A comparison is a list of terms ("+153 hp", "0–100 −2.7 s", …), each tagged better / worse /
    /// neutral so the UI can colour it. Only called when a screen is built, never per frame.
    /// </summary>
    public static class BikeCompareFormat
    {
        /// <summary>Terms a comparison can have: power, torque, mass, 0–100, top speed, braking, lean response.</summary>
        public const int MaxTerms = 7;

        // Differences smaller than these read as "the same".
        const float PowerEpsHp = 0.5f, TorqueEpsNm = 0.5f, MassEpsKg = 0.5f, TimeEpsS = 0.05f, SpeedEps = 0.5f, BrakeEpsM = 0.05f, TauEpsS = 0.005f;

        /// <summary>
        /// Fills <paramref name="texts"/> and <paramref name="better"/> (+1 = the candidate is better, −1 = worse)
        /// with one entry per stat that differs; returns how many were written (0 = identical bikes).
        /// Both arrays need <see cref="MaxTerms"/> elements.
        /// </summary>
        public static int Terms(in BikeStatsDelta d, SpeedUnit unit, string[] texts, int[] better)
        {
            int n = 0;
            n = Add(texts, better, n, MathUtil.Abs(d.PowerHp) >= PowerEpsHp, Signed(d.PowerHp, "0") + " hp", d.PowerHp > 0f);
            n = Add(texts, better, n, MathUtil.Abs(d.TorqueNm) >= TorqueEpsNm, Signed(d.TorqueNm, "0") + " Nm", d.TorqueNm > 0f);
            n = Add(texts, better, n, MathUtil.Abs(d.MassKg) >= MassEpsKg, Signed(d.MassKg, "0") + " kg", d.MassKg < 0f);
            n = Add(texts, better, n, MathUtil.Abs(d.ZeroTo100S) >= TimeEpsS, ZeroToLabel(unit) + " " + Signed(d.ZeroTo100S, "0.0") + " s", d.ZeroTo100S < 0f);
            float top = unit == SpeedUnit.Mph ? d.TopSpeedKmh * 0.621371f : d.TopSpeedKmh;
            n = Add(texts, better, n, MathUtil.Abs(top) >= SpeedEps, "top " + Signed(top, "0") + (unit == SpeedUnit.Mph ? " mph" : " km/h"), top > 0f);
            n = Add(texts, better, n, MathUtil.Abs(d.Braking100To0M) >= BrakeEpsM, "braking " + Signed(d.Braking100To0M, "0.0") + " m", d.Braking100To0M < 0f);
            n = Add(texts, better, n, MathUtil.Abs(d.TauLeanS) >= TauEpsS, "lean " + Signed(d.TauLeanS, "0.00") + " s", d.TauLeanS < 0f);
            return n;
        }

        static int Add(string[] texts, int[] better, int n, bool differs, string text, bool isBetter)
        {
            if (!differs || texts == null || better == null || n >= texts.Length || n >= better.Length) return n;
            texts[n] = text;
            better[n] = isBetter ? 1 : -1;
            return n + 1;
        }

        /// <summary>"0–100" in km/h mode, "0–62" in mph mode (the same sprint).</summary>
        public static string ZeroToLabel(SpeedUnit unit) => unit == SpeedUnit.Mph ? "0–62" : "0–100";

        /// <summary>"+12", "−3.5" (a real minus sign), "0" for zero.</summary>
        public static string Signed(float value, string format)
        {
            string body = MathUtil.Abs(value).ToString(format, CultureInfo.InvariantCulture);
            bool zero = true;
            for (int i = 0; i < body.Length; i++) if (body[i] >= '1' && body[i] <= '9') { zero = false; break; }
            if (zero) return body;
            return (value < 0f ? "−" : "+") + body;
        }

        /// <summary>Value text beside a garage stat bar ("198 hp", "3.0 s", "299 km/h", "38.4 m", "0.29 s", "7 / 10").</summary>
        public static string StatValue(in BikeStats s, BikeStat stat, SpeedUnit unit)
        {
            var inv = CultureInfo.InvariantCulture;
            switch (stat)
            {
                case BikeStat.Power: return s.PowerHp.ToString("0", inv) + " hp";
                case BikeStat.Torque: return s.TorqueNm.ToString("0", inv) + " Nm";
                case BikeStat.Weight: return s.MassKg.ToString("0", inv) + " kg";
                case BikeStat.Acceleration: return ZeroToLabel(unit) + " in " + s.ZeroTo100S.ToString("0.0", inv) + " s";
                case BikeStat.TopSpeed: return unit == SpeedUnit.Mph ? (s.TopSpeedKmh * 0.621371f).ToString("0", inv) + " mph" : s.TopSpeedKmh.ToString("0", inv) + " km/h";
                case BikeStat.Braking: return s.Braking100To0M.ToString("0.0", inv) + " m";
                case BikeStat.Handling: return s.HandlingRating.ToString("0.#", inv) + " / 10";
                case BikeStat.LeanResponse: return s.TauLeanS.ToString("0.00", inv) + " s";
                default: return s.WheelieRating.ToString("0.#", inv) + " / 10  ·  balance " + s.BalancePointDeg.ToString("0", inv) + "°";
            }
        }
    }

    /// <summary>
    /// Two-step confirmation for costly actions (design §13.2 "purchase confirmation"): the first press on a
    /// key arms it, a second press on the same key within the timeout confirms; pressing another key re-arms
    /// on that one, and the arm lapses after the timeout.
    /// </summary>
    public sealed class ConfirmLatch
    {
        string pending;
        float pendingAt;

        /// <summary>Seconds the confirmation stays armed.</summary>
        public float TimeoutS = 3f;

        /// <summary>Key waiting for its second press (null when nothing is armed or it has lapsed).</summary>
        public string Pending(float now) => pending != null && now - pendingAt <= TimeoutS && now >= pendingAt ? pending : null;

        /// <summary>Registers a press. Returns true when this press confirms (the action should run now).</summary>
        public bool Press(string key, float now)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (Pending(now) == key) { pending = null; return true; }
            pending = key;
            pendingAt = now;
            return false;
        }

        /// <summary>True once an armed confirmation has lapsed and should be shown as idle again (clears it).</summary>
        public bool Expire(float now)
        {
            if (pending == null || Pending(now) != null) return false;
            pending = null;
            return true;
        }

        public void Clear() { pending = null; }
    }
}

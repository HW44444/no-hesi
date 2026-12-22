using NoHesi.Core;
using NoHesi.Core.UI;
using NUnit.Framework;

namespace NoHesi.Tests.UI
{
    public class HudFormatTests
    {
        [TestCase(100f / 3.6f, SpeedUnit.Kmh, 100)]
        [TestCase(0f, SpeedUnit.Kmh, 0)]
        [TestCase(-20f, SpeedUnit.Kmh, 72)]
        [TestCase(44.704f, SpeedUnit.Mph, 100)]
        [TestCase(83.3333f, SpeedUnit.Kmh, 300)]
        [TestCase(27.7778f, SpeedUnit.Mph, 62)]
        public void SpeedValue_RoundsToDisplayUnit(float ms, SpeedUnit unit, int expected) => Assert.AreEqual(expected, HudFormat.SpeedValue(ms, unit));

        [Test] public void SpeedValue_NaN_IsZero() => Assert.AreEqual(0, HudFormat.SpeedValue(float.NaN, SpeedUnit.Kmh));

        [Test]
        public void SpeedValue_IsMonotonic()
        {
            int prev = -1;
            for (float v = 0f; v < 100f; v += 0.05f)
            {
                int s = HudFormat.SpeedValue(v, SpeedUnit.Mph);
                Assert.GreaterOrEqual(s, prev);
                prev = s;
            }
        }

        [TestCase(12400f, SpeedUnit.Kmh, 124)]
        [TestCase(0f, SpeedUnit.Kmh, 0)]
        [TestCase(999f, SpeedUnit.Kmh, 9)]
        [TestCase(1609.344f, SpeedUnit.Mph, 10)]
        [TestCase(-50f, SpeedUnit.Kmh, 0)]
        public void DistanceTenths_FloorsToTenth(float m, SpeedUnit unit, int expected) => Assert.AreEqual(expected, HudFormat.DistanceTenths(m, unit));

        [Test] public void FormatDistance_Text() { Assert.AreEqual("12.4", HudFormat.FormatDistance(12400f, SpeedUnit.Kmh)); Assert.AreEqual("0.0", HudFormat.FormatDistance(0f, SpeedUnit.Kmh)); Assert.AreEqual("143.2 km", HudFormat.FormatDistanceWithUnit(143200f, SpeedUnit.Kmh)); Assert.AreEqual("1.0 mi", HudFormat.FormatDistanceWithUnit(1609.344f, SpeedUnit.Mph)); }

        [TestCase(0L, "$0")]
        [TestCase(5L, "$5")]
        [TestCase(999L, "$999")]
        [TestCase(1000L, "$1,000")]
        [TestCase(12450L, "$12,450")]
        [TestCase(1234567L, "$1,234,567")]
        [TestCase(-5L, "-$5")]
        [TestCase(1000000000000L, "$1,000,000,000,000")]
        public void FormatMoney_Separators(long amount, string expected) => Assert.AreEqual(expected, HudFormat.FormatMoney(amount));

        [Test] public void FormatMoney_CustomSymbol() => Assert.AreEqual("€1,500", HudFormat.FormatMoney(1500, "€"));
        [Test] public void FormatMoneyDelta_Signs() { Assert.AreEqual("+$385", HudFormat.FormatMoneyDelta(385)); Assert.AreEqual("-$20", HudFormat.FormatMoneyDelta(-20)); Assert.AreEqual("+$0", HudFormat.FormatMoneyDelta(0)); }

        [TestCase(0f, "0:00")]
        [TestCase(59.9f, "0:59")]
        [TestCase(310f, "5:10")]
        [TestCase(3723f, "1:02:03")]
        [TestCase(-4f, "0:00")]
        public void FormatDuration_Text(float s, string expected) => Assert.AreEqual(expected, HudFormat.FormatDuration(s));

        [Test]
        public void GearLabel_Cached()
        {
            Assert.AreEqual("N", HudFormat.GearLabel(0));
            Assert.AreEqual("6", HudFormat.GearLabel(6));
            Assert.AreEqual("N", HudFormat.GearLabel(-3));
            Assert.AreEqual("9", HudFormat.GearLabel(40));
            Assert.AreSame(HudFormat.GearLabel(3), HudFormat.GearLabel(3));
        }

        [Test] public void Rating_And_Percent() { Assert.AreEqual(0.75f, HudFormat.Rating01(7.5f), 1e-6f); Assert.AreEqual(1f, HudFormat.Rating01(14f)); Assert.AreEqual(0f, HudFormat.Rating01(-1f)); Assert.AreEqual(80, HudFormat.Percent(0.8f)); Assert.AreEqual(100, HudFormat.Percent(3f)); Assert.AreEqual(0, HudFormat.Percent(-1f)); }

        [Test] public void SpeedWithUnit() { Assert.AreEqual("299 km/h", HudFormat.FormatSpeedWithUnit(83.0556f, SpeedUnit.Kmh)); Assert.AreEqual("62 mph", HudFormat.FormatSpeedWithUnit(27.7778f, SpeedUnit.Mph)); }

        [Test]
        public void EndReason_Titles()
        {
            Assert.AreEqual("CAUGHT", HudFormat.EndReasonTitle(RunEndReason.Caught, CrashCause.Collision));
            Assert.AreEqual("LOOPED OUT", HudFormat.EndReasonTitle(RunEndReason.Crashed, CrashCause.LoopOut));
            Assert.AreEqual("CRASHED", HudFormat.EndReasonTitle(RunEndReason.Crashed, CrashCause.Collision));
            Assert.AreEqual("RUN ABANDONED", HudFormat.EndReasonTitle(RunEndReason.Quit, CrashCause.Collision));
        }

        [Test]
        public void EndReason_Descriptions()
        {
            var s = new RunSummary { endReason = RunEndReason.Crashed, crashCause = CrashCause.LoopOut, distanceM = 12400f, maxWheelieAngleDeg = 61.4f, topSpeedMs = 50f };
            Assert.AreEqual("Looped out of a wheelie at 61° after 12.4 km", HudFormat.EndReasonDescription(s, SpeedUnit.Kmh));
            s.endReason = RunEndReason.Caught; s.policeThreatAtEnd = 1f;
            Assert.AreEqual("Caught by the police after 12.4 km (threat 100%)", HudFormat.EndReasonDescription(s, SpeedUnit.Kmh));
            s.minimumSpeedMs = 140f / 3.6f; s.belowMinimumS = 11.2f;
            Assert.AreEqual("Caught below 140 km/h for 11 s, after 12.4 km", HudFormat.EndReasonDescription(s, SpeedUnit.Kmh), "design §2.5: which speed, and for how long");
            s.endReason = RunEndReason.Crashed; s.crashCause = CrashCause.Collision;
            s.crashObjectTag = "Traffic";
            Assert.AreEqual("Hit traffic after 12.4 km, top speed 180 km/h", HudFormat.EndReasonDescription(s, SpeedUnit.Kmh).Replace("KM/H", "km/h"), "no crash speed recorded: the top speed is quoted");
            Assert.AreEqual("", HudFormat.EndReasonDescription(null, SpeedUnit.Kmh));
        }

        [Test]
        public void EndReason_Descriptions_QuoteTheCrashSpeed_AndWhatWasHit()
        {
            // Design §2.5: "Rear-ended a box truck at 236 km/h", not the run's top speed.
            var s = new RunSummary { endReason = RunEndReason.Crashed, crashCause = CrashCause.Collision, distanceM = 12400f, topSpeedMs = 80f, crashSpeedMs = 50f, maxLeanDeg = 47f, maxWheelieAngleDeg = 61f };
            string Text() => HudFormat.EndReasonDescription(s, SpeedUnit.Kmh).ToLowerInvariant();
            s.crashObjectTag = "Traffic";
            Assert.AreEqual("hit traffic at 180 km/h after 12.4 km", Text());
            s.crashObjectTag = "Police";
            Assert.AreEqual("hit a police car at 180 km/h after 12.4 km", Text());
            s.crashObjectTag = "Environment";
            Assert.AreEqual("hit the roadside at 180 km/h after 12.4 km", Text(), "a barrier is not traffic");
            s.crashObjectTag = null;
            Assert.AreEqual("crashed at 180 km/h after 12.4 km", Text());
            s.crashCause = CrashCause.LowSide;
            Assert.AreEqual("lost the front at 47° of lean and 180 km/h", Text());
            s.crashCause = CrashCause.LoopOut;
            Assert.AreEqual("looped out of a wheelie at 61° and 180 km/h after 12.4 km", Text());
            s.crashCause = CrashCause.Fall;
            s.crashObjectTag = "";
            Assert.AreEqual("dropped the bike at 180 km/h after 12.4 km", Text(), "tipped over on the road");
            s.crashObjectTag = CrashInfo.WorldBoundsTag;
            Assert.AreEqual("left the road at 180 km/h after 12.4 km", Text());
            s.crashSpeedMs = 0f;
            Assert.AreEqual("left the road after 12.4 km", Text());
        }

        [Test]
        public void IntStringCache_ReturnsSameInstances()
        {
            var c = new IntStringCache(400);
            Assert.AreEqual(401, c.Capacity);
            Assert.AreEqual("0", c.Get(0));
            Assert.AreEqual("400", c.Get(400));
            Assert.AreSame(c.Get(123), c.Get(123));
            Assert.AreEqual("401", c.Get(401));
            Assert.AreEqual("-1", c.Get(-1));
            c.Prewarm();
            for (int i = 0; i <= 400; i++) Assert.AreEqual(i.ToString(), c.Get(i));
        }
    
        // ---- short distances (wheelies) ----

        [TestCase(0f, "0 m")]
        [TestCase(40f, "40 m")]
        [TestCase(94.6f, "95 m")]
        [TestCase(999.4f, "999 m")]
        [TestCase(1000f, "1.0 km")]
        [TestCase(1234f, "1.2 km")]
        [TestCase(-5f, "0 m")]
        [TestCase(float.NaN, "0 m")]
        public void ShortDistance_Metric(float meters, string expected) => Assert.AreEqual(expected, HudFormat.FormatShortDistance(meters, SpeedUnit.Kmh));

        [TestCase(0f, "0 ft")]
        [TestCase(95f, "312 ft")]
        [TestCase(30.48f, "100 ft")]
        [TestCase(800f, "2625 ft")]
        [TestCase(804.672f, "0.5 mi")]
        [TestCase(3218.7f, "2.0 mi")]
        public void ShortDistance_Imperial(float meters, string expected) => Assert.AreEqual(expected, HudFormat.FormatShortDistance(meters, SpeedUnit.Mph));

        [Test]
        public void ShortDistance_AWheelieNeverReadsAsZeroKilometres()
        {
            // The odometer form floors to tenths of a kilometre: the reason the summary needs its own formatter.
            Assert.AreEqual("0.0 km", HudFormat.FormatDistanceWithUnit(95f, SpeedUnit.Kmh));
            Assert.AreEqual("95 m", HudFormat.FormatShortDistance(95f, SpeedUnit.Kmh));
            Assert.AreEqual("195 m", HudFormat.FormatShortDistance(40f + 60f + 95f, SpeedUnit.Kmh));
        }

        [Test]
        public void CountWithCombo()
        {
            Assert.AreEqual("12", HudFormat.FormatCountWithCombo(12, 0));
            Assert.AreEqual("12", HudFormat.FormatCountWithCombo(12, 1), "a single trick is not a combo");
            Assert.AreEqual("12  (best combo 5)", HudFormat.FormatCountWithCombo(12, 5));
            Assert.AreEqual("0", HudFormat.FormatCountWithCombo(-3, 0));
            Assert.AreEqual("140  (best combo 37)", HudFormat.FormatCountWithCombo(140, 37));
        }
}
}

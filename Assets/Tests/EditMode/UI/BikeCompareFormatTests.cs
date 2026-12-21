using NoHesi.Core;
using NoHesi.Core.UI;
using NUnit.Framework;

namespace NoHesi.Tests.UI
{
    /// <summary>Shop comparison against the selected bike and the purchase confirmation latch (design §13.2).</summary>
    public class BikeCompareFormatTests
    {
        [Test]
        public void Terms_ListEveryDifferenceWithItsDirection()
        {
            var d = new BikeStatsDelta { PowerHp = 153f, TorqueNm = 76f, MassKg = 33f, ZeroTo100S = -2.71f, TopSpeedKmh = 134f, Braking100To0M = -3.5f, TauLeanS = 0.012f };
            var texts = new string[BikeCompareFormat.MaxTerms]; var better = new int[BikeCompareFormat.MaxTerms];
            int n = BikeCompareFormat.Terms(d, SpeedUnit.Kmh, texts, better);
            Assert.AreEqual(7, n);
            CollectionAssert.AreEqual(new[] { "+153 hp", "+76 Nm", "+33 kg", "0–100 −2.7 s", "top +134 km/h", "braking −3.5 m", "lean +0.01 s" }, texts);
            CollectionAssert.AreEqual(new[] { 1, 1, -1, 1, 1, 1, -1 }, better, "more power, quicker, faster and shorter are better; heavier and slower to lean are worse");

            n = BikeCompareFormat.Terms(d, SpeedUnit.Mph, texts, better);
            Assert.AreEqual("0–62 −2.7 s", texts[3]);
            Assert.AreEqual("top +83 mph", texts[4]);
        }

        [Test]
        public void Terms_SkipWhatIsTheSame_AndIdenticalBikesHaveNone()
        {
            var texts = new string[BikeCompareFormat.MaxTerms]; var better = new int[BikeCompareFormat.MaxTerms];
            Assert.AreEqual(0, BikeCompareFormat.Terms(default, SpeedUnit.Kmh, texts, better));
            var d = new BikeStatsDelta { PowerHp = 0.2f, MassKg = -12f, ZeroTo100S = 0.01f, TauLeanS = -0.03f };
            int n = BikeCompareFormat.Terms(d, SpeedUnit.Kmh, texts, better);
            Assert.AreEqual(2, n);
            Assert.AreEqual("−12 kg", texts[0]); Assert.AreEqual(1, better[0], "lighter is better");
            Assert.AreEqual("lean −0.03 s", texts[1]); Assert.AreEqual(1, better[1]);
            // Short arrays are never overrun.
            Assert.AreEqual(1, BikeCompareFormat.Terms(new BikeStatsDelta { PowerHp = 5f, TorqueNm = 5f }, SpeedUnit.Kmh, new string[1], new int[1]));
            Assert.AreEqual(0, BikeCompareFormat.Terms(new BikeStatsDelta { PowerHp = 5f }, SpeedUnit.Kmh, null, null));
        }

        [Test]
        public void Terms_OfTheRealRoster_AgainstTheStarterBike()
        {
            var a = BikeStatsCalculator.Compute(BikeCatalog.Get(BikeCatalog.Vespo400));
            var b = BikeStatsCalculator.Compute(BikeCatalog.Get(BikeCatalog.Raiton1000R));
            var texts = new string[BikeCompareFormat.MaxTerms]; var better = new int[BikeCompareFormat.MaxTerms];
            int n = BikeCompareFormat.Terms(BikeStatsCalculator.Delta(b, a), SpeedUnit.Kmh, texts, better);
            Assert.GreaterOrEqual(n, 6);
            Assert.AreEqual("+153 hp", texts[0]);
            Assert.AreEqual("+76 Nm", texts[1]);
            Assert.AreEqual("+33 kg", texts[2]);
            StringAssert.StartsWith("0–100 −", texts[3]);
            Assert.AreEqual("top +134 km/h", texts[4]);
        }

        [Test]
        public void Signed_UsesARealMinus_AndNoSignForZero()
        {
            Assert.AreEqual("+12", BikeCompareFormat.Signed(12.4f, "0"));
            Assert.AreEqual("−3.5", BikeCompareFormat.Signed(-3.5f, "0.0"));
            Assert.AreEqual("0", BikeCompareFormat.Signed(0f, "0"));
            Assert.AreEqual("0.0", BikeCompareFormat.Signed(-0.04f, "0.0"), "rounds to zero: no sign");
        }

        [Test]
        public void StatValue_ReadsNaturally()
        {
            var s = new BikeStats { PowerHp = 198f, TorqueNm = 113f, MassKg = 201f, ZeroTo100S = 2.97f, TopSpeedKmh = 299f, Braking100To0M = 38.44f, TauLeanS = 0.29f, HandlingRating = 8f, WheelieRating = 7f, BalancePointDeg = 47f };
            Assert.AreEqual("198 hp", BikeCompareFormat.StatValue(s, BikeStat.Power, SpeedUnit.Kmh));
            Assert.AreEqual("113 Nm", BikeCompareFormat.StatValue(s, BikeStat.Torque, SpeedUnit.Kmh));
            Assert.AreEqual("201 kg", BikeCompareFormat.StatValue(s, BikeStat.Weight, SpeedUnit.Kmh));
            Assert.AreEqual("0–100 in 3.0 s", BikeCompareFormat.StatValue(s, BikeStat.Acceleration, SpeedUnit.Kmh));
            Assert.AreEqual("0–62 in 3.0 s", BikeCompareFormat.StatValue(s, BikeStat.Acceleration, SpeedUnit.Mph));
            Assert.AreEqual("299 km/h", BikeCompareFormat.StatValue(s, BikeStat.TopSpeed, SpeedUnit.Kmh));
            Assert.AreEqual("186 mph", BikeCompareFormat.StatValue(s, BikeStat.TopSpeed, SpeedUnit.Mph));
            Assert.AreEqual("38.4 m", BikeCompareFormat.StatValue(s, BikeStat.Braking, SpeedUnit.Kmh));
            Assert.AreEqual("8 / 10", BikeCompareFormat.StatValue(s, BikeStat.Handling, SpeedUnit.Kmh));
            Assert.AreEqual("0.29 s", BikeCompareFormat.StatValue(s, BikeStat.LeanResponse, SpeedUnit.Kmh));
            Assert.AreEqual("7 / 10  ·  balance 47°", BikeCompareFormat.StatValue(s, BikeStat.Wheelie, SpeedUnit.Kmh));
        }

        [Test]
        public void ConfirmLatch_NeedsASecondPressOnTheSameKeyWithinTheTimeout()
        {
            var latch = new ConfirmLatch { TimeoutS = 2f };
            Assert.IsNull(latch.Pending(0f));
            Assert.IsFalse(latch.Press("hyperion1400r", 10f), "the first press only arms");
            Assert.AreEqual("hyperion1400r", latch.Pending(10.5f));
            Assert.IsTrue(latch.Press("hyperion1400r", 11f), "the second press confirms");
            Assert.IsNull(latch.Pending(11f), "confirming disarms");

            Assert.IsFalse(latch.Press("corsav4s", 20f));
            Assert.IsFalse(latch.Press("raiton1000r", 20.5f), "another bike re-arms on that bike");
            Assert.AreEqual("raiton1000r", latch.Pending(20.6f));
            Assert.IsFalse(latch.Expire(21f), "still armed");
            Assert.IsNull(latch.Pending(23f), "lapsed after the timeout");
            Assert.IsTrue(latch.Expire(23f), "reported once so the button can be reset");
            Assert.IsFalse(latch.Expire(23.1f));
            Assert.IsFalse(latch.Press("raiton1000r", 23.2f), "a late press starts over");
            latch.Clear();
            Assert.IsNull(latch.Pending(23.3f));
            Assert.IsFalse(latch.Press("", 0f)); Assert.IsFalse(latch.Press(null, 0f));
        }
    }
}

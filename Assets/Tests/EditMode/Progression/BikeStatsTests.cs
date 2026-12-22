using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Progression
{
    /// <summary>Measured bike numbers for the garage bars and the shop's comparison against the selected bike (design §12.3 / §13.2).</summary>
    public class BikeStatsTests
    {
        [Test]
        public void Roster_MeasuredNumbersMatchTheDesignTable()
        {
            // design §12.3: 0–100 km/h and braking 100–0 per bike, in roster order.
            float[] zeroTo100 = { 5.8f, 4.3f, 3.4f, 3.0f, 2.9f, 3.1f };
            float[] braking = { 42f, 40f, 39f, 38f, 36f, 41f };
            float[] tauLean = { 0.26f, 0.30f, 0.32f, 0.34f, 0.33f, 0.42f };
            var ids = BikeCatalog.Ids;
            for (int i = 0; i < ids.Count; i++)
            {
                var spec = BikeCatalog.Get(ids[i]);
                var s = BikeStatsCalculator.Compute(spec);
                Assert.AreEqual(spec.peakPowerHp, s.PowerHp, 0f, ids[i]);
                Assert.AreEqual(spec.peakTorqueNm, s.TorqueNm, 0f);
                Assert.AreEqual(spec.massKg, s.MassKg, 0f);
                Assert.AreEqual(spec.topSpeedKmh, s.TopSpeedKmh, 0f);
                Assert.AreEqual(zeroTo100[i], s.ZeroTo100S, 0.6f, ids[i] + " 0–100");
                Assert.AreEqual(braking[i], s.Braking100To0M, 3f, ids[i] + " braking");
                Assert.AreEqual(tauLean[i], s.TauLeanS, 0.042f, ids[i] + " τ_lean");
                foreach (BikeStat stat in System.Enum.GetValues(typeof(BikeStat)))
                {
                    float bar = s.Bar(stat);
                    Assert.GreaterOrEqual(bar, 0f, ids[i] + " " + stat); Assert.LessOrEqual(bar, 1f, ids[i] + " " + stat);
                    Assert.IsFalse(string.IsNullOrEmpty(BikeStatsCalculator.Name(stat)));
                }
                Assert.Greater(s.Bar(BikeStat.LeanResponse), 0.15f, "the bar scale shows the roster's lean response");
                Assert.Less(s.Bar(BikeStat.LeanResponse), 0.85f, "with room for the upgrades");
            }
            Assert.AreEqual(9, System.Enum.GetValues(typeof(BikeStat)).Length, "nine stat bars (design §13.2)");
            Assert.AreEqual(9, BikeStatsCalculator.StatCount);
        }

        [Test]
        public void TauLean_RisesFromTheLightTwinToTheHyperbike()
        {
            float Tau(string id) => BikeStatsCalculator.TauLean(BikeCatalog.Get(id));
            float vespo = Tau("vespo400"), kestrel = Tau("kestrel650"), strada = Tau("strada900"), raiton = Tau("raiton1000r"), corsa = Tau("corsav4s"), hyperion = Tau("hyperion1400r");
            Assert.Less(vespo, kestrel); Assert.Less(kestrel, strada); Assert.Less(strada, corsa); Assert.Less(corsa, raiton); Assert.Less(raiton, hyperion);
            Assert.Greater(hyperion, vespo * 1.4f, "the hyperbike is clearly slower to flick, not a few percent");
        }

        [Test]
        public void Bars_OrderTheRosterSensibly()
        {
            var entry = BikeStatsCalculator.Compute(BikeCatalog.Get(BikeCatalog.Vespo400));
            var litre = BikeStatsCalculator.Compute(BikeCatalog.Get(BikeCatalog.Raiton1000R));
            var hyper = BikeStatsCalculator.Compute(BikeCatalog.Get(BikeCatalog.Hyperion1400R));
            Assert.Greater(litre.Bar(BikeStat.Power), entry.Bar(BikeStat.Power));
            Assert.Greater(litre.Bar(BikeStat.Acceleration), entry.Bar(BikeStat.Acceleration), "quicker = fuller bar");
            Assert.Greater(litre.Bar(BikeStat.TopSpeed), entry.Bar(BikeStat.TopSpeed));
            Assert.Greater(entry.Bar(BikeStat.Weight), hyper.Bar(BikeStat.Weight), "lighter = fuller bar");
            Assert.Greater(hyper.Bar(BikeStat.Torque), litre.Bar(BikeStat.Torque));
            Assert.Greater(entry.Bar(BikeStat.LeanResponse), hyper.Bar(BikeStat.LeanResponse), "the light twin flicks quicker than the hyperbike");
            Assert.AreEqual(BikeCatalog.Get(BikeCatalog.Vespo400).ratingHandling / 10f, entry.Bar(BikeStat.Handling), 1e-6f);
            Assert.AreEqual(BikeCatalog.Get(BikeCatalog.Vespo400).ratingWheelie / 10f, entry.Bar(BikeStat.Wheelie), 1e-6f);
        }

        [Test]
        public void Delta_IsCandidateMinusReference()
        {
            var a = BikeStatsCalculator.Compute(BikeCatalog.Get(BikeCatalog.Vespo400));
            var b = BikeStatsCalculator.Compute(BikeCatalog.Get(BikeCatalog.Hyperion1400R));
            var d = BikeStatsCalculator.Delta(b, a);
            Assert.AreEqual(160f, d.PowerHp, 1e-3f);
            Assert.AreEqual(121f, d.TorqueNm, 1e-3f);
            Assert.AreEqual(64f, d.MassKg, 1e-3f);
            Assert.Less(d.ZeroTo100S, -2f, "the hyperbike is seconds quicker to 100");
            Assert.AreEqual(147f, d.TopSpeedKmh, 1e-3f);
            Assert.AreEqual(b.Braking100To0M - a.Braking100To0M, d.Braking100To0M, 1e-5f);
            Assert.Greater(d.TauLeanS, 0f, "and slower to lean");
            var same = BikeStatsCalculator.Delta(a, a);
            Assert.AreEqual(0f, same.PowerHp); Assert.AreEqual(0f, same.ZeroTo100S); Assert.AreEqual(0f, same.TauLeanS);
        }

        [Test]
        public void Upgrades_MoveTheMeasuredNumbers()
        {
            var stock = BikeCatalog.Get(BikeCatalog.Vespo400);
            var s0 = BikeStatsCalculator.Compute(stock);
            var engine = BikeStatsCalculator.Compute(UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Engine, 3));
            Assert.Less(engine.ZeroTo100S, s0.ZeroTo100S - 0.2f, "+18 % torque is quicker to 100");
            Assert.Greater(engine.TopSpeedKmh, s0.TopSpeedKmh);
            var tyres = BikeStatsCalculator.Compute(UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Tires, 3));
            Assert.Less(tyres.Braking100To0M, s0.Braking100To0M - 0.5f, "more grip stops shorter");
            var brakes = BikeStatsCalculator.Compute(UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Brakes, 3));
            Assert.Less(brakes.Braking100To0M, s0.Braking100To0M - 2f, "the race brakes stop shorter");
            Assert.Greater(brakes.Bar(BikeStat.Braking), s0.Bar(BikeStat.Braking) + 0.08f, "and the garage bar shows it");
            var ecu = BikeStatsCalculator.Compute(UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Ecu, 2));
            Assert.Less(ecu.ZeroTo100S, s0.ZeroTo100S - 0.1f, "no shift cut on the way to 100");
            Assert.Greater(engine.Bar(BikeStat.Wheelie), s0.Bar(BikeStat.Wheelie), "more thrust lifts more easily");
            var suspension = BikeStatsCalculator.Compute(UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Suspension, 3));
            Assert.Less(suspension.TauLeanS, s0.TauLeanS * 0.9f, "race suspension leans quicker");
            var handling = BikeStatsCalculator.Compute(UpgradeCatalog.ApplyOne(stock, UpgradeCategory.Handling, 3));
            Assert.Less(handling.TauLeanS, s0.TauLeanS, "race geometry leans quicker");
            Assert.Less(handling.MassKg, s0.MassKg);
            Assert.Greater(handling.Bar(BikeStat.Handling), s0.Bar(BikeStat.Handling) + 0.05f, "the Handling bar moves with the Handling track");
        }

        [Test]
        public void CacheKey_ChangesWithTheBikeAndEveryUpgradeLevel_AndNullsAreSafe()
        {
            var u = new BikeUpgradeState { bikeId = "vespo400" };
            string k0 = BikeStatsCalculator.CacheKey("vespo400", u);
            Assert.AreEqual("vespo400:000000", k0);
            Assert.AreEqual(k0, BikeStatsCalculator.CacheKey("vespo400", null));
            for (int c = 0; c < UpgradeCatalog.CategoryCount; c++)
            {
                var v = new BikeUpgradeState { bikeId = "vespo400" };
                v.SetLevel((UpgradeCategory)c, 2);
                Assert.AreNotEqual(k0, BikeStatsCalculator.CacheKey("vespo400", v), ((UpgradeCategory)c).ToString());
            }
            Assert.AreNotEqual(k0, BikeStatsCalculator.CacheKey("kestrel650", u));
            Assert.AreEqual(":000000", BikeStatsCalculator.CacheKey(null, null));
            var none = BikeStatsCalculator.Compute(null);
            Assert.AreEqual(0f, none.PowerHp);
            Assert.AreEqual(0f, none.Bar(BikeStat.Power));
        }
    }
}

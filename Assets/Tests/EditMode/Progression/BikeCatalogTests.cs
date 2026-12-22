using System.Collections.Generic;
using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Progression
{
    public class BikeCatalogTests
    {
        static readonly string[] DesignIds = { "vespo400", "kestrel650", "strada900", "raiton1000r", "corsav4s", "hyperion1400r" };

        [Test]
        public void Roster_HasSixBikesWithUniqueDesignIds()
        {
            Assert.AreEqual(6, BikeCatalog.Count);
            var seen = new HashSet<string>();
            foreach (var b in BikeCatalog.All)
            {
                Assert.IsTrue(seen.Add(b.id), "duplicate id " + b.id);
                Assert.IsFalse(string.IsNullOrEmpty(b.displayName));
                Assert.IsFalse(string.IsNullOrEmpty(b.description));
            }
            foreach (var id in DesignIds) Assert.IsTrue(BikeCatalog.Contains(id), id);
            Assert.AreEqual(BikeCatalog.StarterBikeId, BikeCatalog.Ids[0]);
        }

        [Test]
        public void Get_ReturnsClones_AndUnknownIsNull()
        {
            var a = BikeCatalog.Get("raiton1000r");
            var b = BikeCatalog.Get("RAITON1000R");
            Assert.IsNotNull(a); Assert.IsNotNull(b);
            Assert.AreNotSame(a, b);
            Assert.AreNotSame(a.torqueCurve, b.torqueCurve);
            Assert.AreNotSame(a.gearRatios, b.gearRatios);
            a.massKg = 1f; a.gearRatios[0] = 99f; a.torqueCurve.keysY[0] = 0f;
            var c = BikeCatalog.Get("raiton1000r");
            Assert.AreEqual(201f, c.massKg);
            Assert.AreEqual(2.58f, c.gearRatios[0], 1e-6f);
            Assert.AreEqual(0.55f, c.torqueCurve.keysY[0], 1e-6f);
            Assert.IsNull(BikeCatalog.Get("nope"));
            Assert.IsNull(BikeCatalog.Get(null));
            Assert.AreEqual(-1, BikeCatalog.IndexOf(""));
        }

        [Test]
        public void Prices_AreOrderedAndMatchDesign()
        {
            Assert.AreEqual(0, BikeCatalog.PriceOf("vespo400"));
            Assert.AreEqual(9500, BikeCatalog.PriceOf("kestrel650"));
            Assert.AreEqual(22000, BikeCatalog.PriceOf("strada900"));
            Assert.AreEqual(48000, BikeCatalog.PriceOf("raiton1000r"));
            Assert.AreEqual(85000, BikeCatalog.PriceOf("corsav4s"));
            Assert.AreEqual(140000, BikeCatalog.PriceOf("hyperion1400r"));
            var all = BikeCatalog.All;
            for (int i = 1; i < all.Count; i++) Assert.Greater(all[i].price, all[i - 1].price);
        }

        [TestCase("vespo400", 45f, 37f, 168f, 165f)]
        [TestCase("kestrel650", 72f, 64f, 190f, 205f)]
        [TestCase("strada900", 118f, 93f, 196f, 240f)]
        [TestCase("raiton1000r", 198f, 113f, 201f, 299f)]
        [TestCase("corsav4s", 214f, 124f, 198f, 305f)]
        [TestCase("hyperion1400r", 205f, 158f, 232f, 312f)]
        public void HeadlineNumbers_MatchDesignTable(string id, float hp, float nm, float kg, float topKmh)
        {
            var s = BikeCatalog.Get(id);
            Assert.AreEqual(hp, s.peakPowerHp, 0.01f);
            Assert.AreEqual(nm, s.peakTorqueNm, 0.01f);
            Assert.AreEqual(kg, s.massKg, 0.01f);
            Assert.AreEqual(topKmh, s.topSpeedKmh, 0.01f);
        }

        [Test]
        public void TorqueCurve_PeakPowerMatchesListedPower_WithinFivePercent()
        {
            foreach (var s in BikeCatalog.All)
            {
                float p = BikeCatalog.CurvePeakPowerWatts(s, out float atRpm);
                float hp = p / Units.HpToWatts;
                Assert.AreEqual(s.peakPowerHp, hp, s.peakPowerHp * 0.05f, s.id + " curve peak " + hp + " hp @ " + atRpm);
                Assert.Greater(atRpm, s.redlineRpm * 0.6f, s.id + " power peak should be in the upper rev range");
                Assert.LessOrEqual(atRpm, s.redlineRpm);
            }
        }

        [Test]
        public void TorqueCurve_IsNormalisedPeakOne_InsideRevRange_AndPositive()
        {
            foreach (var s in BikeCatalog.All)
            {
                float max = 0f;
                for (int i = 0; i < s.torqueCurve.KeyCount; i++)
                {
                    Assert.Greater(s.torqueCurve.keysY[i], 0.3f, s.id);
                    Assert.LessOrEqual(s.torqueCurve.keysY[i], 1f + 1e-6f, s.id);
                    if (i > 0) Assert.Greater(s.torqueCurve.keysX[i], s.torqueCurve.keysX[i - 1], s.id + " keys must be sorted");
                    max = MathUtil.Max(max, s.torqueCurve.keysY[i]);
                }
                Assert.AreEqual(1f, max, 1e-6f, s.id + " peak torque key must be exactly 1");
                Assert.GreaterOrEqual(s.torqueCurve.MaxX, s.redlineRpm - 1f, s.id + " curve must extend to the redline");
                Assert.LessOrEqual(s.torqueCurve.MinX, s.idleRpm + 500f, s.id + " curve must start near idle");
            }
        }

        [Test]
        public void TorqueCurveShapes_SportBikePeaksHigh_HyperbikeIsFlat()
        {
            var raiton = BikeCatalog.Get("raiton1000r");
            var hyper = BikeCatalog.Get("hyperion1400r");
            // 600/1000-class: peak torque sits in the top third of the rev range.
            float raitonPeakRpm = 0f, raitonPeak = 0f;
            for (int i = 0; i < raiton.torqueCurve.KeyCount; i++) if (raiton.torqueCurve.keysY[i] > raitonPeak) { raitonPeak = raiton.torqueCurve.keysY[i]; raitonPeakRpm = raiton.torqueCurve.keysX[i]; }
            Assert.Greater(raitonPeakRpm / raiton.redlineRpm, 0.6f);
            // Hyperbike: at least 85 % of peak torque from 3000 rpm to 10000 rpm.
            for (float rpm = 3000f; rpm <= 10000f; rpm += 500f) Assert.GreaterOrEqual(hyper.torqueCurve.Evaluate(rpm), 0.85f, "hyperbike flat torque at " + rpm);
            // The litre bike is far weaker low down than the hyperbike.
            Assert.Less(raiton.torqueCurve.Evaluate(3000f), hyper.torqueCurve.Evaluate(3000f));
        }

        [Test]
        public void TopSpeedEstimate_DragLimited_WithinTwoPercentOfListed()
        {
            foreach (var s in BikeCatalog.All)
            {
                float est = Units.MsToKmh(BikeCatalog.EstimateTopSpeedMs(s));
                Assert.AreEqual(s.topSpeedKmh, est, s.topSpeedKmh * 0.02f, s.id + " drag-limited top speed " + est + " km/h vs listed " + s.topSpeedKmh);
            }
        }

        [Test]
        public void TopSpeedEstimate_SolvesThePowerBalance_AndIsMonotonicInPower()
        {
            var s = BikeCatalog.Get("strada900");
            float v = BikeCatalog.EstimateTopSpeedMs(s);
            float need = 0.5f * BikeCatalog.AirDensity * s.dragCdA * v * v * v + s.rollingResistance * s.TotalMassKg * MathUtil.Gravity * v;
            Assert.AreEqual(s.PeakPowerWatts * s.drivelineEfficiency, need, 5f);
            var more = s.Clone(); more.peakPowerHp *= 1.2f;
            Assert.Greater(BikeCatalog.EstimateTopSpeedMs(more), v);
            var draggy = s.Clone(); draggy.dragCdA *= 1.2f;
            Assert.Less(BikeCatalog.EstimateTopSpeedMs(draggy), v);
            Assert.AreEqual(0f, BikeCatalog.EstimateTopSpeedMs(null));
        }

        [Test]
        public void TopGear_ReachesTopSpeedNearThePowerPeak()
        {
            foreach (var s in BikeCatalog.All)
            {
                float vTop = Units.KmhToMs(s.topSpeedKmh);
                float rpm = s.GroundSpeedToRpm(vTop, s.GearCount);
                BikeCatalog.CurvePeakPowerWatts(s, out float peakRpm);
                Assert.AreEqual(peakRpm, rpm, s.redlineRpm * 0.08f, s.id + " top gear rpm at top speed " + rpm + " vs power peak " + peakRpm);
                Assert.LessOrEqual(rpm, s.redlineRpm, s.id + " must not be limiter-bound in top");
            }
        }

        [Test]
        public void GroundSpeedToRpm_IsConsistentWithRatios_AndGearsAreDescending()
        {
            foreach (var s in BikeCatalog.All)
            {
                Assert.AreEqual(6, s.GearCount, s.id);
                for (int g = 2; g <= s.GearCount; g++) Assert.Less(s.gearRatios[g - 1], s.gearRatios[g - 2], s.id + " gear " + g);
                float v = 20f;
                for (int g = 1; g <= s.GearCount; g++)
                {
                    float expected = v / s.wheelRadiusM * s.OverallRatio(g) * 60f / MathUtil.TwoPi;
                    Assert.AreEqual(expected, s.GroundSpeedToRpm(v, g), expected * 1e-4f, s.id + " gear " + g);
                    if (g > 1) Assert.Less(s.GroundSpeedToRpm(v, g), s.GroundSpeedToRpm(v, g - 1));
                }
                Assert.AreEqual(0f, s.OverallRatio(0));
                Assert.AreEqual(0f, s.OverallRatio(7));
            }
        }

        [Test]
        public void FirstGear_TopsOutBetween60And160Kmh()
        {
            foreach (var s in BikeCatalog.All)
            {
                float wheelRadS = Units.RpmToRadPerSec(s.redlineRpm) / s.OverallRatio(1);
                float kmh = Units.MsToKmh(wheelRadS * s.wheelRadiusM);
                Assert.GreaterOrEqual(kmh, 60f, s.id + " 1st gear top " + kmh);
                Assert.LessOrEqual(kmh, 160f, s.id + " 1st gear top " + kmh);
            }
        }

        [Test]
        public void Geometry_BalancePointMatchesListedWheelieCharacter()
        {
            float[] design = { 52f, 50f, 48f, 47f, 46f, 45f };
            var all = BikeCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                Assert.AreEqual(design[i], all[i].balancePointDeg, 0.01f, all[i].id);
                Assert.AreEqual(all[i].balancePointDeg, BikeCatalog.GeometryBalanceAngleDeg(all[i]), 0.5f, all[i].id + " geometry atan(a/h)");
                Assert.Greater(all[i].cgRearFraction, 0.3f); Assert.Less(all[i].cgRearFraction, 0.7f);
            }
        }

        [Test]
        public void PhysicalRanges_ArePlausible()
        {
            foreach (var s in BikeCatalog.All)
            {
                Assert.Greater(s.massKg, 150f); Assert.Less(s.massKg, 260f);
                Assert.Greater(s.wheelbaseM, 1.3f); Assert.Less(s.wheelbaseM, 1.55f);
                Assert.Greater(s.wheelRadiusM, 0.28f); Assert.Less(s.wheelRadiusM, 0.34f);
                Assert.Greater(s.idleRpm, 900f); Assert.Less(s.idleRpm, 1600f);
                Assert.Greater(s.redlineRpm, 9000f); Assert.LessOrEqual(s.redlineRpm, 15500f);
                Assert.Greater(s.dragCdA, 0.3f); Assert.Less(s.dragCdA, 0.55f);
                Assert.Greater(s.dragCdAUpright, s.dragCdA);
                Assert.Greater(s.tireGripDry, s.tireGripWet);
                Assert.Greater(s.frontBrakeTorqueNm, s.rearBrakeTorqueNm);
                Assert.Greater(s.maxLeanDeg, 50f); Assert.LessOrEqual(s.maxLeanDeg, 60f);
                Assert.Greater(s.rearSpringN, s.frontSpringN);
                Assert.Greater(s.engineBrakingNm, 0f); Assert.Less(s.engineBrakingNm, s.peakTorqueNm * 0.3f);
                Assert.GreaterOrEqual(s.quickshifter, 0f); Assert.LessOrEqual(s.quickshifter, 1f);
                Assert.IsTrue(s.ratingAcceleration >= 1f && s.ratingAcceleration <= 10f);
            }
        }

        [Test]
        public void Ranking_PowerAndBrakingFollowTheClassLadder()
        {
            var vespo = BikeCatalog.Get("vespo400"); var hyper = BikeCatalog.Get("hyperion1400r"); var corsa = BikeCatalog.Get("corsav4s"); var raiton = BikeCatalog.Get("raiton1000r");
            Assert.Less(vespo.PeakPowerWatts / vespo.TotalMassKg, raiton.PeakPowerWatts / raiton.TotalMassKg);
            Assert.Greater(corsa.frontBrakeTorqueNm / corsa.TotalMassKg, hyper.frontBrakeTorqueNm / hyper.TotalMassKg, "the superbike out-brakes the heavy hyperbike");
            Assert.Greater(hyper.peakTorqueNm, corsa.peakTorqueNm);
            Assert.Less(hyper.leanRateDegPerS, vespo.leanRateDegPerS, "heavy bike rolls slower");
            Assert.Less(corsa.liftCoefficient, 0f, "winglets produce downforce");
            Assert.Less(vespo.wheelieEase, hyper.wheelieEase);
        }

        [Test]
        public void LongitudinalModel_ReachesTheListedTopSpeed_InTopGear_WithTheAutomaticGearbox()
        {
            // The 1-D simulator (engine, gearbox, grip, drag of a rider who tucks by himself) must really get there: the run
            // director takes the bike's minimum-speed cap from the listed figure.
            foreach (var s in BikeCatalog.All)
            {
                float top = SaveSerializerTestUtil.TopSpeedKmh(s, out int gear);
                Assert.AreEqual(s.topSpeedKmh, top, s.topSpeedKmh * 0.015f, s.id + " simulated top speed " + top + " in gear " + gear);
                Assert.AreEqual(s.GearCount, gear, s.id + ": the automatic box finds top gear");
            }
        }

        [TestCase("vespo400", 1, -1f)]          // "needs first gear and your weight back to lift the front"
        [TestCase("kestrel650", 1, -1f)]        // "enough torque to lift in first with your weight back"
        [TestCase("strada900", 1, 0f)]          // "power-wheelies in first"
        [TestCase("raiton1000r", 1, 0f)]        // "wheelie in first and second, third with your weight back"
        [TestCase("raiton1000r", 2, 0f)]
        [TestCase("raiton1000r", 3, -1f)]
        [TestCase("corsav4s", 3, -1f)]          // "the lift comes in third with your weight back"
        [TestCase("hyperion1400r", 2, 0f)]      // "lifts in second with a neutral rider"
        public void FrontWheel_LiftsInTheGearsTheDescriptionNames(string id, int gear, float riderWeight)
        {
            float ratio = BikeStatsCalculator.PeakLiftRatio(BikeCatalog.Get(id), gear, riderWeight);
            Assert.Greater(ratio, 1.02f, id + " gear " + gear + " rider " + riderWeight + ": thrust over lift threshold");
        }

        [Test]
        public void FrontWheel_StaysDownWhereTheDescriptionSaysItNeedsHelp()
        {
            float Ratio(string id, int gear, float w) => BikeStatsCalculator.PeakLiftRatio(BikeCatalog.Get(id), gear, w);
            Assert.Less(Ratio("vespo400", 1, 0f), 1f, "the starter bike does not power-wheelie with a neutral rider");
            Assert.Less(Ratio("vespo400", 2, -1f), 1f, "nor in second");
            Assert.Less(Ratio("kestrel650", 1, 0f), 1f);
            Assert.Less(Ratio("raiton1000r", 3, 0f), 1f, "third needs the weight back");
            Assert.AreEqual(0f, BikeStatsCalculator.PeakLiftRatio(null, 1, 0f));
            Assert.AreEqual(0f, BikeStatsCalculator.PeakLiftRatio(BikeCatalog.Get("vespo400"), 0, 0f), "neutral");
        }

        [Test]
        public void StarterBike_PinnedInFirstWithTheWeightBack_ActuallyRises()
        {
            // The wheelie model's own pitch equation, driven by the real engine torque, second by second from 35 km/h.
            float PeakPitch(float riderWeight)
            {
                var spec = BikeCatalog.Get(BikeCatalog.StarterBikeId);
                var balance = new BalancePointModel(spec);
                float v = Units.KmhToMs(35f), pitch = 0f, rate = 0f, peak = 0f;
                for (int i = 0; i < 150; i++)
                {
                    float force = spec.EngineTorque(spec.GroundSpeedToRpm(v, 1), 1f) * spec.OverallRatio(1) * spec.drivelineEfficiency / spec.wheelRadiusM;
                    if (spec.GroundSpeedToRpm(v, 1) > spec.redlineRpm * 0.95f) force = 0f;
                    balance.Step(ref pitch, ref rate, force, 0f, v, riderWeight, 0.01f);
                    if (pitch <= 0f) { pitch = 0f; rate = MathUtil.Max(0f, rate); }
                    v += (force - balance.DragForceN(v, riderWeight)) / spec.TotalMassKg * 0.01f;
                    peak = MathUtil.Max(peak, pitch);
                }
                return peak;
            }
            Assert.Greater(PeakPitch(-1f), 5f, "weight back: the front comes up");
            Assert.AreEqual(0f, PeakPitch(0f), 1e-4f, "neutral: it stays down");
        }

        [Test]
        public void CanonicalId_IsTheCatalogSpelling()
        {
            Assert.AreEqual("kestrel650", BikeCatalog.CanonicalId("KESTREL650"));
            Assert.AreEqual("kestrel650", BikeCatalog.CanonicalId("kestrel650"));
            Assert.IsNull(BikeCatalog.CanonicalId("nope"));
            Assert.IsNull(BikeCatalog.CanonicalId(null));
        }

        [Test]
        public void LongitudinalModel_AccelerationLadder_IsInDesignOrder()
        {
            float Time(string id) => new LongitudinalSimulator(BikeCatalog.Get(id)).TimeToSpeed(0f, Units.KmhToMs(100f));
            float vespo = Time("vespo400"), kestrel = Time("kestrel650"), strada = Time("strada900"), raiton = Time("raiton1000r");
            Assert.Greater(vespo, kestrel);
            Assert.Greater(kestrel, strada);
            Assert.Greater(strada, raiton);
            Assert.Greater(vespo, 4.5f, "entry bike 0-100 " + vespo);
            Assert.Less(vespo, 7.5f, "entry bike 0-100 " + vespo);
            Assert.Less(raiton, 3.6f, "litre bike 0-100 " + raiton);
        }
    }
}

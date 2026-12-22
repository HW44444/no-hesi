using NoHesi.Core;
using NoHesi.Core.Traffic;
using NUnit.Framework;

namespace NoHesi.Tests.Traffic
{
    public class VehicleCatalogTests
    {
        [Test]
        public void NineArchetypesWithMatchingIds()
        {
            Assert.AreEqual(9, VehicleCatalog.Count);
            for (int i = 0; i < VehicleCatalog.Count; i++)
            {
                var a = VehicleCatalog.Get(i);
                Assert.AreEqual((VehicleArchetypeId)i, a.Id);
                Assert.AreSame(a, VehicleCatalog.Get(a.Id));
                Assert.IsFalse(string.IsNullOrEmpty(a.Name));
            }
        }

        [Test]
        public void DimensionsMassAndSpeedsAreSane()
        {
            for (int i = 0; i < VehicleCatalog.Count; i++)
            {
                var a = VehicleCatalog.Get(i);
                Assert.That(a.LengthM, Is.InRange(1.5f, 20f), a.Name);
                Assert.That(a.WidthM, Is.InRange(0.5f, 3f), a.Name);
                Assert.That(a.HeightM, Is.InRange(0.8f, 4.5f), a.Name);
                Assert.Greater(a.LengthM, a.WidthM, a.Name);
                Assert.That(a.MassKg, Is.InRange(150f, 20000f), a.Name);
                Assert.Less(a.CruiseSpeedMinMs, a.CruiseSpeedMeanMs, a.Name);
                Assert.Less(a.CruiseSpeedMeanMs, a.CruiseSpeedMaxMs, a.Name);
                Assert.Greater(a.MaxAccelMs2, 0f, a.Name);
                Assert.Greater(a.ComfortBrakeMs2, 0f, a.Name);
                Assert.Greater(a.EmergencyBrakeMs2, a.ComfortBrakeMs2, a.Name);
                Assert.That(a.LaneChangeWillingness, Is.InRange(0f, 1f), a.Name);
                Assert.Greater(a.LaneChangeDurationS, 1f, a.Name);
                Assert.That(a.FollowHeadwayS, Is.InRange(1f, 3f), a.Name);
                Assert.Greater(a.MistakeProbabilityScale, 0f, a.Name);
                Assert.GreaterOrEqual(a.MergeLookaheadM, 150f, a.Name);
                Assert.That(a.WheelRadiusM, Is.InRange(0.2f, 0.6f), a.Name);
                Assert.Greater(a.SpawnWeight, 0f, a.Name);
                Assert.IsNotNull(a.Palette, a.Name);
                Assert.Greater(a.Palette.Length, 0, a.Name);
                foreach (var c in a.Palette)
                {
                    Assert.That(c.R, Is.InRange(0f, 1f)); Assert.That(c.G, Is.InRange(0f, 1f)); Assert.That(c.B, Is.InRange(0f, 1f));
                }
            }
        }

        [Test]
        public void DesignTableNumbersAreReproduced()
        {
            var semi = VehicleCatalog.Get(VehicleArchetypeId.SemiTruck);
            Assert.AreEqual(18f, semi.LengthM, 1e-4f);
            Assert.AreEqual(18000f, semi.MassKg);
            Assert.AreEqual(Units.KmhToMs(80f), semi.CruiseSpeedMinMs, 1e-4f);
            Assert.AreEqual(Units.KmhToMs(95f), semi.CruiseSpeedMaxMs, 1e-4f);
            Assert.AreEqual(0.8f, semi.MaxAccelMs2, 1e-4f);
            Assert.AreEqual(4f, semi.EmergencyBrakeMs2, 1e-4f);
            Assert.AreEqual(LanePreference.Right, semi.PreferredLane);
            Assert.AreEqual(3, semi.MinLanesForVoluntaryChange, "semis never change lane voluntarily on a 2-lane road");
            Assert.AreEqual(2.6f, semi.FollowHeadwayS, 1e-4f);

            var sports = VehicleCatalog.Get(VehicleArchetypeId.SportsCar);
            Assert.AreEqual(LanePreference.Left, sports.PreferredLane);
            Assert.AreEqual(1.4f, sports.FollowHeadwayS, 1e-4f);
            Assert.Greater(sports.LaneChangeWillingness, VehicleCatalog.Get(VehicleArchetypeId.Sedan).LaneChangeWillingness);

            var moto = VehicleCatalog.Get(VehicleArchetypeId.Motorcycle);
            Assert.AreEqual(0.8f, moto.WidthM, 1e-4f);
            Assert.AreEqual(VehicleClass.Bike, moto.Class);
            Assert.IsTrue(moto.LaneSplits, "design §9.1: motorcycles lane-split occasionally");
            for (int i = 0; i < VehicleCatalog.Count; i++) if ((VehicleArchetypeId)i != VehicleArchetypeId.Motorcycle) Assert.IsFalse(VehicleCatalog.Get(i).LaneSplits, VehicleCatalog.Get(i).Name);
        }

        [Test]
        public void SpawnWeightsSumPositiveAndScaleWithDifficulty()
        {
            Assert.Greater(VehicleCatalog.TotalSpawnWeight(0f, 3), 0f);
            Assert.Greater(VehicleCatalog.TotalSpawnWeight(1f, 1), 0f);
            float s0 = VehicleCatalog.SpawnWeight(VehicleArchetypeId.SportsCar, 0f, 3);
            float s1 = VehicleCatalog.SpawnWeight(VehicleArchetypeId.SportsCar, 1f, 3);
            Assert.AreEqual(3f, s1 / s0, 1e-4f, "sports cars ×3 at max difficulty");
            float t0 = VehicleCatalog.SpawnWeight(VehicleArchetypeId.BoxTruck, 0f, 3);
            float t1 = VehicleCatalog.SpawnWeight(VehicleArchetypeId.BoxTruck, 1f, 3);
            Assert.AreEqual(2f, t1 / t0, 1e-4f, "trucks ×2 at max difficulty");
            Assert.AreEqual(0f, VehicleCatalog.SpawnWeight(VehicleArchetypeId.SemiTruck, 0.5f, 1), "no semis on single-lane roads");
            Assert.AreEqual(0f, VehicleCatalog.SpawnWeight(VehicleArchetypeId.SemiTruck, 0.5f, 2, isStreet: true), "design §9.1: city streets exclude semis");
            Assert.Greater(VehicleCatalog.SpawnWeight(VehicleArchetypeId.BoxTruck, 0.5f, 2, isStreet: true), 0f, "box trucks deliver in town");
            float prev = 0f;
            for (float d = 0f; d <= 1f; d += 0.1f)
            {
                float w = VehicleCatalog.SpawnWeight(VehicleArchetypeId.Motorcycle, d, 3);
                Assert.GreaterOrEqual(w, prev); prev = w;
            }
        }

        [Test]
        public void PickRespectsWeightsAndNeverReturnsSemisOnOneLane()
        {
            var rng = new TrafficRng(7);
            var counts = new int[VehicleCatalog.Count];
            for (int i = 0; i < 20000; i++) counts[(int)VehicleCatalog.Pick(ref rng, 0.3f, 3).Id]++;
            float total = VehicleCatalog.TotalSpawnWeight(0.3f, 3);
            for (int i = 0; i < VehicleCatalog.Count; i++)
            {
                float expected = 20000f * VehicleCatalog.SpawnWeight((VehicleArchetypeId)i, 0.3f, 3) / total;
                Assert.AreEqual(expected, counts[i], expected * 0.2f + 25f, ((VehicleArchetypeId)i).ToString());
            }
            for (int i = 0; i < 5000; i++) Assert.AreNotEqual(VehicleArchetypeId.SemiTruck, VehicleCatalog.Pick(ref rng, 1f, 1).Id);
            for (int i = 0; i < 5000; i++) Assert.AreNotEqual(VehicleArchetypeId.SemiTruck, VehicleCatalog.Pick(ref rng, 1f, 2, isStreet: true).Id);
        }

        [Test]
        public void SpawnLanePreferencesTrucksRightSportsLeft()
        {
            var rng = new TrafficRng(3);
            int truckRight = 0, sportsLeft = 0;
            var semi = VehicleCatalog.Get(VehicleArchetypeId.SemiTruck);
            var sports = VehicleCatalog.Get(VehicleArchetypeId.SportsCar);
            for (int i = 0; i < 2000; i++)
            {
                int l = VehicleCatalog.PickSpawnLane(semi, 3, ref rng);
                Assert.That(l, Is.InRange(0, 2));
                if (l == 2) truckRight++;
                int s = VehicleCatalog.PickSpawnLane(sports, 3, ref rng);
                Assert.That(s, Is.InRange(0, 2));
                if (s == 0) sportsLeft++;
            }
            Assert.Greater(truckRight, 1400);
            Assert.Greater(sportsLeft, 1200);
            Assert.AreEqual(0, VehicleCatalog.PickSpawnLane(semi, 1, ref rng));
            Assert.AreEqual(2, VehicleCatalog.PreferredLaneIndex(semi, 3));
            Assert.AreEqual(0, VehicleCatalog.PreferredLaneIndex(sports, 3));
            Assert.AreEqual(-1, VehicleCatalog.PreferredLaneIndex(VehicleCatalog.Get(VehicleArchetypeId.Sedan), 3));
        }

        [Test]
        public void CarsRollOutOfATurnAndMotorcyclesLeanIntoIt()
        {
            // Right-hand bend, 36 m/s on 1/300 m: 4.3 m/s². Positive roll tips the body to the left.
            float lateral = 36f * 36f / 300f;
            Assert.AreEqual(lateral * 0.45f, VehicleAttitude.RollDeg(VehicleClass.Car, lateral, 0.45f, 4f, 45f), 1e-3f);
            Assert.AreEqual(4f, VehicleAttitude.RollDeg(VehicleClass.Truck, 20f, 0.45f, 4f, 45f), "clamped");
            Assert.AreEqual(-23.8f, VehicleAttitude.RollDeg(VehicleClass.Bike, lateral, 0.45f, 4f, 45f), 0.2f, "into the bend by the balancing angle");
            Assert.AreEqual(23.8f, VehicleAttitude.RollDeg(VehicleClass.Bike, -lateral, 0.45f, 4f, 45f), 0.2f);
            Assert.AreEqual(-45f, VehicleAttitude.RollDeg(VehicleClass.Bike, 50f, 0.45f, 4f, 45f), 1e-3f);
        }

        [Test]
        public void FindByNameIsCaseInsensitive()
        {
            Assert.AreEqual(VehicleArchetypeId.BoxTruck, VehicleCatalog.Find("boxtruck").Id);
            Assert.AreEqual(VehicleArchetypeId.BoxTruck, VehicleCatalog.Find("Box truck").Id);
            Assert.IsNull(VehicleCatalog.Find("Hovercraft"));
            Assert.IsNull(VehicleCatalog.Find(null));
        }
    }
}

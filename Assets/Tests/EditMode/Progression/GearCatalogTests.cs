using System.Collections.Generic;
using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Progression
{
    public class GearCatalogTests
    {
        [Test]
        public void EverySlot_HasTheRequiredNumberOfItems()
        {
            Assert.GreaterOrEqual(GearCatalog.CountBySlot(GearSlot.Helmet), 4);
            Assert.GreaterOrEqual(GearCatalog.CountBySlot(GearSlot.Jacket), 4);
            Assert.GreaterOrEqual(GearCatalog.CountBySlot(GearSlot.Pants), 3);
            Assert.GreaterOrEqual(GearCatalog.CountBySlot(GearSlot.Gloves), 3);
            Assert.GreaterOrEqual(GearCatalog.CountBySlot(GearSlot.Boots), 3);
            Assert.GreaterOrEqual(GearCatalog.CountBySlot(GearSlot.FullOutfit), 3);
            var list = new List<GearItem>();
            GearCatalog.GetBySlot(GearSlot.Helmet, list);
            Assert.AreEqual(GearCatalog.CountBySlot(GearSlot.Helmet), list.Count);
            foreach (var g in list) Assert.AreEqual(GearSlot.Helmet, g.slot);
        }

        [Test]
        public void Ids_AreUnique_PrefixedBySlot_AndLookupsWork()
        {
            var seen = new HashSet<string>();
            foreach (var g in GearCatalog.All)
            {
                Assert.IsTrue(seen.Add(g.id), "duplicate id " + g.id);
                string prefix = g.slot == GearSlot.FullOutfit ? "outfit." : g.slot.ToString().ToLowerInvariant() + ".";
                StringAssert.StartsWith(prefix, g.id);
                Assert.AreSame(g, GearCatalog.Get(g.id));
                Assert.IsFalse(string.IsNullOrEmpty(g.name));
                Assert.IsFalse(string.IsNullOrEmpty(g.description));
                Assert.GreaterOrEqual(g.price, 0);
                StringAssert.IsMatch("^#[0-9A-Fa-f]{6}$", g.colorHex, g.id);
                StringAssert.IsMatch("^#[0-9A-Fa-f]{6}$", g.accentHex, g.id);
                Assert.GreaterOrEqual(g.protectionRating, 0f); Assert.LessOrEqual(g.protectionRating, 1f);
                Assert.GreaterOrEqual(g.dragBonus, -0.1f); Assert.LessOrEqual(g.dragBonus, 0.05f);
            }
            Assert.IsNull(GearCatalog.Get("helmet.doesnotexist"));
            Assert.IsNull(GearCatalog.Get(null));
            Assert.IsFalse(GearCatalog.Contains(""));
        }

        [Test]
        public void Defaults_AreFree_OnePerWearableSlot()
        {
            for (int slot = 0; slot < GearCatalog.WearableSlotCount; slot++)
            {
                var item = GearCatalog.Get(GearCatalog.DefaultFor((GearSlot)slot));
                Assert.IsNotNull(item, ((GearSlot)slot).ToString());
                Assert.AreEqual((GearSlot)slot, item.slot);
                Assert.AreEqual(0, item.price, item.id + " must be free");
            }
            Assert.AreEqual("", GearCatalog.DefaultFor(GearSlot.FullOutfit));
            Assert.IsTrue(GearCatalog.IsWearable(GearSlot.Boots));
            Assert.IsFalse(GearCatalog.IsWearable(GearSlot.FullOutfit));
        }

        [Test]
        public void DesignPrices_ArePresent()
        {
            Assert.AreEqual(800, GearCatalog.Get("helmet.neon").price);
            Assert.AreEqual(1200, GearCatalog.Get("helmet.retro").price);
            Assert.AreEqual(2500, GearCatalog.Get("helmet.carbon").price);
            Assert.AreEqual(3000, GearCatalog.Get("helmet.chrome").price);
            Assert.AreEqual(2000, GearCatalog.Get("jacket.racehump").price);
            Assert.AreEqual(600, GearCatalog.Get("jacket.denim").price);
            Assert.AreEqual(1500, GearCatalog.Get("pants.race").price);
            Assert.AreEqual(400, GearCatalog.Get("gloves.neon").price);
            Assert.AreEqual(600, GearCatalog.Get("boots.race").price);
            Assert.AreEqual(5000, GearCatalog.Get("outfit.vicenights").price);
            Assert.AreEqual(8000, GearCatalog.Get("outfit.purerace").price);
            Assert.AreEqual(4000, GearCatalog.Get("outfit.stealth").price);
        }

        [Test]
        public void FullOutfits_OccupyEveryWearableSlot_ExactlyOnce()
        {
            var outfits = new List<GearItem>();
            GearCatalog.GetBySlot(GearSlot.FullOutfit, outfits);
            foreach (var outfit in outfits)
            {
                Assert.IsTrue(outfit.IsOutfit);
                Assert.AreEqual(GearCatalog.WearableSlotCount, outfit.pieceIds.Count, outfit.id);
                var slots = new HashSet<GearSlot>();
                foreach (var pieceId in outfit.pieceIds)
                {
                    var piece = GearCatalog.Get(pieceId);
                    Assert.IsNotNull(piece, outfit.id + " references unknown piece " + pieceId);
                    Assert.IsFalse(piece.IsOutfit);
                    Assert.IsTrue(slots.Add(piece.slot), outfit.id + " has two pieces for " + piece.slot);
                }
                Assert.AreEqual(GearCatalog.WearableSlotCount, slots.Count);
            }
            foreach (var g in GearCatalog.All) if (!g.IsOutfit) Assert.AreEqual(0, g.pieceIds.Count, g.id);
        }

        [Test]
        public void Protection_RaceGearBeatsCasualGear_AndHelmetDominates()
        {
            Assert.Greater(GearCatalog.Get("helmet.carbon").protectionRating, GearCatalog.Get("helmet.retro").protectionRating);
            Assert.Greater(GearCatalog.Get("jacket.racehump").protectionRating, GearCatalog.Get("jacket.denim").protectionRating);
            Assert.Greater(GearCatalog.Get("boots.race").protectionRating, GearCatalog.Get("boots.hitops").protectionRating);
            float sum = 0f;
            foreach (var w in GearCatalog.ProtectionWeights) sum += w;
            Assert.AreEqual(1f, sum, 1e-5f);
            Assert.AreEqual(GearCatalog.WearableSlotCount, GearCatalog.ProtectionWeights.Length);
            Assert.Greater(GearCatalog.ProtectionWeights[(int)GearSlot.Helmet], GearCatalog.ProtectionWeights[(int)GearSlot.Gloves]);
        }

        [Test]
        public void Drag_RaceKitIsSlipperier_OpenFaceIsDraggier()
        {
            Assert.Less(GearCatalog.Get("helmet.carbon").dragBonus, 0f);
            Assert.Greater(GearCatalog.Get("helmet.retro").dragBonus, 0f);
            Assert.Less(GearCatalog.Get("jacket.racehump").dragBonus, GearCatalog.Get("jacket.black").dragBonus);
            Assert.Greater(GearCatalog.Get("helmet.retro").visorAperture, 1f);
            Assert.Less(GearCatalog.Get("helmet.carbon").visorAperture, 1f);
            Assert.AreEqual(1f, GearCatalog.Get("jacket.black").visorAperture);
        }
    }
}

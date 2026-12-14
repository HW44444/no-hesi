using System.Collections;
using System.IO;
using NoHesi;
using NoHesi.Core;
using NoHesi.Progression;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode.Progression
{
    /// <summary>
    /// Design scenario 16 for the Progression area (save/load): a SaveSystem pointed at a temp file
    /// saves, is destroyed, a fresh one loads the file and the documents compare equal; corrupt files
    /// are backed up and replaced; a RunEnded event credits the run and writes the file.
    /// Everything is built in code and removed in teardown.
    /// </summary>
    public class SaveSystemPlayModeTests
    {
        string path;
        GameObject current;

        [SetUp]
        public void SetUp()
        {
            path = Path.Combine(Application.temporaryCachePath, "nohesi_test_" + System.Guid.NewGuid().ToString("N") + ".json");
            DeleteFiles();
        }

        [TearDown]
        public void TearDown()
        {
            if (current != null) Object.DestroyImmediate(current);
            current = null;
            GameServices.Unregister<ISaveService>();
            RunEvents.ClearAll();
            DeleteFiles();
        }

        void DeleteFiles()
        {
            foreach (var p in new[] { path, path + ".bak", path + ".tmp" })
            {
                try { if (File.Exists(p)) File.Delete(p); } catch (IOException) { }
            }
        }

        /// <summary>Creates a SaveSystem on an inactive object so the path is set before Awake runs.</summary>
        SaveSystem Create(bool loadOnAwake)
        {
            var go = new GameObject("SaveSystem (test)");
            go.SetActive(false);
            var s = go.AddComponent<SaveSystem>();
            s.SavePath = path;
            s.loadOnAwake = loadOnAwake;
            s.persistAcrossScenes = false;
            s.notifyOnRecovery = false;
            go.SetActive(true);
            current = go;
            return s;
        }

        IEnumerator DestroyCurrent()
        {
            Object.Destroy(current);
            current = null;
            yield return null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator SaveLoad_RoundTripsThroughAFreshSaveSystem()
        {
            var a = Create(true);
            yield return null;
            Assert.AreSame(a, SaveSystem.Instance);
            Assert.AreSame(a, GameServices.Save);
            Assert.IsTrue(a.LastLoadWasFresh, "no file yet → new game");
            Assert.AreEqual(0, a.Data.money);
            Assert.AreEqual(BikeCatalog.StarterBikeId, a.Data.selectedBikeId);

            // Mutate through the economy like the shop would.
            a.Data.money = 60000;
            Assert.AreEqual(PurchaseResult.Success, a.Economy.BuyBike(a.Data, "raiton1000r"));
            Assert.AreEqual(PurchaseResult.Success, a.Economy.BuyUpgrade(a.Data, "raiton1000r", UpgradeCategory.Engine));
            Assert.AreEqual(PurchaseResult.Success, a.Economy.BuyGear(a.Data, "helmet.neon"));
            a.Data.settings.cameraMode = CameraMode.FirstPerson;
            a.Data.settings.masterVolume = 0.37f;
            a.Data.stats.runs = 7;
            a.Data.stats.totalDistanceM = 123456.5f;
            long moneyAfter = a.Data.money;
            string expected = a.ToJsonText();

            long raised = -1;
            RunEvents.MoneyChanged += m => raised = m;
            a.Save();
            Assert.AreEqual("", a.LastError);
            Assert.IsTrue(File.Exists(path), "save file written");
            Assert.IsFalse(File.Exists(path + ".tmp"), "temp file replaced");
            Assert.AreEqual(moneyAfter, raised, "Save raises MoneyChanged with the wallet");
            Assert.AreEqual(expected, File.ReadAllText(path));

            yield return DestroyCurrent();
            Assert.IsNull(SaveSystem.Instance);
            Assert.IsNull(GameServices.Save);

            var b = Create(true);
            yield return null;
            Assert.IsFalse(b.LastLoadWasFresh);
            Assert.IsFalse(b.LastLoadRecoveredFromCorruption);
            Assert.AreEqual(moneyAfter, b.Data.money);
            Assert.AreEqual("raiton1000r", b.Data.selectedBikeId);
            Assert.IsTrue(b.Data.OwnsBike("raiton1000r"));
            Assert.AreEqual(1, b.Data.GetUpgrades("raiton1000r").engine);
            Assert.AreEqual("helmet.neon", b.Data.GetEquipped(GearSlot.Helmet));
            Assert.AreEqual(CameraMode.FirstPerson, b.Data.settings.cameraMode);
            Assert.AreEqual(0.37f, b.Data.settings.masterVolume, 0f);
            Assert.AreEqual(7, b.Data.stats.runs);
            Assert.AreEqual(123456.5f, b.Data.stats.totalDistanceM, 0f);
            Assert.AreEqual(expected, b.ToJsonText(), "the reloaded document serialises identically");

            // A second save keeps the previous file as .bak.
            b.Data.money += 1;
            b.Save();
            Assert.IsTrue(File.Exists(path + ".bak"));
            Assert.AreEqual(expected, File.ReadAllText(path + ".bak"));
        }

        [UnityTest]
        public IEnumerator CorruptFile_IsBackedUpAndReplacedByAFreshSave()
        {
            File.WriteAllText(path, "{\"version\": 1, \"money\": 999999, \"ownedBikeIds\": [\"hyperion1400r\"");   // truncated
            var s = Create(true);
            yield return null;
            Assert.IsTrue(s.LastLoadRecoveredFromCorruption);
            Assert.AreEqual(0, s.Data.money);
            Assert.AreEqual(BikeCatalog.StarterBikeId, s.Data.selectedBikeId);
            Assert.IsTrue(File.Exists(path + ".bak"), "corrupt file kept as .bak");
            Assert.IsFalse(File.Exists(path), "corrupt file moved away");
            s.Save();
            Assert.IsTrue(File.Exists(path));
            Assert.IsNotNull(SaveSerializer.Deserialize(File.ReadAllText(path)));
        }

        [UnityTest]
        public IEnumerator RunEnded_CreditsTheRunAndWritesTheFile()
        {
            var s = Create(true);
            yield return null;
            var stats = new RunStats { BikeId = BikeCatalog.StarterBikeId, EndReason = RunEndReason.Crashed };
            for (int i = 0; i < 600; i++) stats.Advance(0.1f, 30f, 10f);     // 1.8 km in 60 s
            s.Economy.RecordNearMiss(stats, new NearMissInfo { GapM = 0.3f, ClosingSpeedMs = 20f }, 10f);
            var summary = s.Economy.BuildSummary(stats);
            Assert.Greater(summary.moneyTotal, 0);

            RunEvents.RaiseRunEnded(summary);
            yield return null;
            Assert.AreEqual(summary.moneyTotal, s.Data.money);
            Assert.AreEqual(1, s.Data.stats.runs);
            Assert.AreEqual(1, s.Data.stats.totalCrashes);
            Assert.IsTrue(summary.IsNewBestDistance);
            Assert.IsTrue(File.Exists(path));
            var onDisk = SaveSerializer.Deserialize(File.ReadAllText(path));
            Assert.IsNotNull(onDisk);
            Assert.AreEqual(summary.moneyTotal, onDisk.money);
            Assert.AreEqual(1800f, onDisk.stats.bestDistanceM, 2f);

            // ResetAll starts over and persists the empty game.
            s.ResetAll();
            Assert.AreEqual(0, SaveSerializer.Deserialize(File.ReadAllText(path)).money);
        }

        [UnityTest]
        public IEnumerator ShopService_UsesTheSaveSystem_AndPersistsPurchases()
        {
            var s = Create(true);
            yield return null;
            s.Data.money = 10000;
            var shop = new ShopService();
            Assert.AreSame(s, shop.Save);
            Assert.AreEqual(BikeCatalog.Count, shop.Bikes.Count);
            Assert.AreEqual(UpgradeCatalog.CategoryCount, shop.Upgrades.Count);
            Assert.AreEqual(GearCatalog.All.Count, shop.Gear.Count);
            Assert.IsTrue(shop.TryGetBikeRow("kestrel650", out var row));
            Assert.IsTrue(row.Affordable); Assert.IsFalse(row.Owned);
            Assert.AreEqual(PurchaseResult.Success, shop.BuyBike("kestrel650"));
            Assert.AreEqual(500, shop.Money);
            Assert.AreEqual("kestrel650", shop.InspectedBikeId);
            Assert.AreEqual(PurchaseResult.InsufficientFunds, shop.BuyUpgrade(UpgradeCategory.Engine));
            Assert.IsTrue(File.Exists(path), "a successful purchase saved");
            var onDisk = SaveSerializer.Deserialize(File.ReadAllText(path));
            Assert.IsTrue(onDisk.OwnsBike("kestrel650"));
            Assert.AreEqual("kestrel650", CurrentBikeProvider.GetSelectedSpec().id);
        }
    }
}

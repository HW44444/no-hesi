using System.Collections;
using System.IO;
using NoHesi;
using NoHesi.Core;
using NoHesi.Police;
using NoHesi.Progression;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace NoHesi.Tests.PlayMode.Progression
{
    /// <summary>
    /// Design scenario 16 for the Progression area (save/load): a SaveSystem pointed at a temp file
    /// saves, is destroyed, a fresh one loads the file and the documents compare equal; a damaged file is replaced by the
    /// backup or a new game and announced; a failed write is announced; a RunEnded event, or quitting during a run,
    /// credits the run and writes the file. The file handling itself is tested in EditMode (SaveFileStoreTests).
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
            // At once, not at the end of the frame: the next test starts in this one and would find the dying root.
            if (NoHesi.UI.UiRoot.Current != null) Object.DestroyImmediate(NoHesi.UI.UiRoot.Current.gameObject);
            CatalogAsset.Active = null;
            GameServices.Unregister<ISaveService>();
            RunEvents.ClearAll();
            DeleteFiles();
        }

        void DeleteFiles()
        {
            foreach (var p in new[] { path, path + ".bak", path + ".tmp", path + ".corrupt" })
            {
                try { if (File.Exists(p)) File.Delete(p); } catch (IOException) { }
            }
        }

        /// <summary>Creates a SaveSystem on an inactive object so the path is set before Awake runs.</summary>
        SaveSystem Create(bool loadOnAwake, System.Action<SaveSystem> configure = null)
        {
            var go = new GameObject("SaveSystem (test)");
            go.SetActive(false);
            var s = go.AddComponent<SaveSystem>();
            s.SavePath = path;
            s.loadOnAwake = loadOnAwake;
            s.persistAcrossScenes = false;
            s.fileAttempts = 1;
            configure?.Invoke(s);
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
        public IEnumerator CorruptFile_WithoutABackup_StartsANewGame_KeepsTheFile_AndTellsThePlayerOnce()
        {
            string damaged = "{\"version\": 1, \"money\": 999999, \"ownedBikeIds\": [\"hyperion1400r\"";   // truncated
            File.WriteAllText(path, damaged);
            var s = Create(true);
            yield return null;
            Assert.AreEqual(SaveLoadOutcome.ResetAfterCorruption, s.LastLoadOutcome);
            Assert.IsTrue(s.LastLoadRecoveredFromCorruption);
            Assert.AreEqual(0, s.Data.money);
            Assert.AreEqual(BikeCatalog.StarterBikeId, s.Data.selectedBikeId);
            Assert.AreEqual(damaged, File.ReadAllText(s.CorruptPath), "the damaged file is kept");
            Assert.IsFalse(File.Exists(path), "and moved out of the way");
            Assert.IsTrue(s.RecoveryNoticePending);
            Assert.IsTrue(s.ConsumeRecoveryNotice(out string message));
            Assert.AreEqual(s.recoveryMessage, message);
            Assert.IsFalse(s.ConsumeRecoveryNotice(out _), "only once");
            s.Save();
            Assert.IsTrue(File.Exists(path));
            Assert.IsNotNull(SaveSerializer.Deserialize(File.ReadAllText(path)));
        }

        [UnityTest]
        public IEnumerator CorruptFile_WithABackup_RestoresThePreviousSave()
        {
            var a = Create(true);
            yield return null;
            a.Data.money = 1000; a.Save();
            a.Data.money = 2000; a.Save();
            yield return DestroyCurrent();
            File.WriteAllText(path, "");                      // a power cut left an empty file
            var b = Create(true);
            yield return null;
            Assert.AreEqual(SaveLoadOutcome.RecoveredFromBackup, b.LastLoadOutcome);
            Assert.AreEqual(1000, b.Data.money, "one save earlier, not a new game");
            Assert.IsTrue(b.ConsumeRecoveryNotice(out string title, out string message));
            Assert.AreEqual(b.backupMessage, message);
            Assert.AreEqual(b.backupTitle, title, "nothing was reset here");
        }

        [UnityTest]
        public IEnumerator FailedWrite_IsAnnounced_AndSavedIsNotRaised()
        {
            var s = Create(true);
            yield return null;
            int saved = 0, failed = 0; string toast = "";
            s.Saved += _ => saved++;
            s.SaveFailed += _ => failed++;
            RunEvents.Notification += m => toast = m;
            Directory.CreateDirectory(s.TempPath);            // the temp file cannot be created
            try
            {
                s.Save(); s.Save();
                Assert.AreEqual(0, saved); Assert.AreEqual(2, failed);
                Assert.IsNotEmpty(s.LastError);
                Assert.AreEqual(s.saveFailedMessage, toast);
                toast = "";
                s.Save();
                Assert.AreEqual("", toast, "announced once, not on every attempt");
            }
            finally { Directory.Delete(s.TempPath); }
            s.Save();
            Assert.AreEqual(1, saved); Assert.AreEqual("", s.LastError);
        }

        [UnityTest]
        public IEnumerator SettingsScreen_OnlySaysSaved_WhenTheWriteSucceeded()
        {
            var s = Create(true);
            var uiGo = new GameObject("UiRoot");
            var ui = uiGo.AddComponent<NoHesi.UI.UiRoot>();
            var go = new GameObject("Settings");
            var settings = go.AddComponent<NoHesi.UI.SettingsController>();
            settings.saveDebounceS = 0f;
            yield return null;
            settings.Show();
            yield return null;
            UnityEngine.UIElements.Button cycle = null;
            foreach (var item in ui.Navigation.Active.Items) if (cycle == null && item is UnityEngine.UIElements.Button b) cycle = b;
            Assert.IsNotNull(cycle, "a cycle row (units, quality, ...)");
            Directory.CreateDirectory(s.TempPath);            // the temp file cannot be created
            try
            {
                ((System.Action)cycle.userData)();
                yield return null; yield return null;
                StringAssert.Contains("could not be saved", settings.StatusText);
            }
            finally { Directory.Delete(s.TempPath); }
            ((System.Action)cycle.userData)();
            yield return null; yield return null;
            Assert.AreEqual("Saved", settings.StatusText);
            Object.DestroyImmediate(go);
        }

        [UnityTest]
        public IEnumerator QuittingDuringARun_CreditsAndSavesIt()
        {
            var s = Create(true);
            yield return null;
            var go = new GameObject("RunDirector (test)");
            try
            {
                var run = go.AddComponent<RunDirector>();
                run.autoStart = false; run.handlePause = false; run.handleRestart = false;
                run.StartRun();
                for (int i = 0; i < 5; i++) yield return new WaitForFixedUpdate();
                Assert.IsTrue(run.IsRunning);
                Assert.Greater(run.ElapsedS, 0f);
                RunEvents.RaiseWheelieEnded(new WheelieResult { DistanceM = 100f, DurationS = 4f, MaxAngleDeg = 40f, LandingQuality = 1f, Reward = 321 });
                current.SendMessage("OnApplicationQuit");
                Assert.IsTrue(run.IsEnded);
                Assert.AreEqual(1, s.Data.stats.runs);
                Assert.AreEqual("quit", s.Data.lastRun.cause);
                Assert.AreEqual(run.Summary.moneyTotal, s.Data.money);
                Assert.GreaterOrEqual(s.Data.money, 321 / 2, "the wheelie was paid (halved in chill mode)");
                Assert.AreEqual(s.Data.money, SaveSerializer.Deserialize(File.ReadAllText(path)).money, "and written");
                current.SendMessage("OnApplicationQuit");
                Assert.AreEqual(1, s.Data.stats.runs, "a finished run is not credited twice");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [UnityTest]
        public IEnumerator EconomyTuning_PricesTheTrafficEvents_AndIsWithdrawnWithTheSaveSystem()
        {
            var nearMiss = new NearMissInfo { GapM = 0.6f, ClosingSpeedMs = 5f };
            var s = Create(true, x => x.economyTuning.nearMissBase = 60f);
            yield return null;
            Assert.AreSame(s.Economy, Economy.Default);
            NoHesi.Traffic.TrafficRewards.ResetCombo();
            var priced = nearMiss;
            Assert.AreEqual(60, NoHesi.Traffic.TrafficRewards.NearMissReward(ref priced, 0f, false));
            s.economyTuning.nearMissBase = 80f;
            s.ApplyEconomyTuning();
            Assert.AreEqual(80, Economy.Default.Reward(nearMiss));
            yield return DestroyCurrent();
            Assert.AreEqual(25, Economy.Default.Reward(nearMiss), "the design defaults are back");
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
            Assert.AreEqual("kestrel650", shop.InspectedBikeId, "the upgrade tab follows the new bike");
            Assert.AreEqual(PurchaseResult.InsufficientFunds, shop.BuyUpgrade(UpgradeCategory.Engine));
            Assert.IsTrue(File.Exists(path), "a successful purchase saved");
            var onDisk = SaveSerializer.Deserialize(File.ReadAllText(path));
            Assert.IsTrue(onDisk.OwnsBike("kestrel650"));
            Assert.AreEqual("kestrel650", CurrentBikeProvider.GetSelectedSpec().id);
            s.Data.money = 760;
            Assert.AreEqual(PurchaseResult.Success, shop.BuyUpgrade(UpgradeCategory.Engine));
            Assert.AreEqual(1, s.Data.GetUpgrades("kestrel650").engine);
            Assert.AreEqual(0, s.Data.GetUpgrades(BikeCatalog.StarterBikeId).engine, "nothing went to the old bike");
            Assert.AreEqual(PurchaseResult.InvalidId, shop.BuyBike("nope"));
            Assert.AreEqual(PurchaseResult.InvalidId, shop.BuyUpgrade("nope", UpgradeCategory.Engine));
        }

        [UnityTest]
        public IEnumerator ShopService_WithACatalogAsset_ChargesThePriceItShows()
        {
            var s = Create(true);
            yield return null;
            var asset = CatalogAsset.CreateFromCore();
            asset.FindAsset("kestrel650").spec.price = 5000;
            CatalogAsset.Active = asset;
            s.Data.money = 6000;
            var shop = new ShopService();
            Assert.IsTrue(shop.TryGetBikeRow("kestrel650", out var row));
            Assert.AreEqual(5000, row.Price); Assert.IsTrue(row.Affordable);
            Assert.AreEqual(PurchaseResult.Success, shop.BuyBike("kestrel650"));
            Assert.AreEqual(1000, shop.Money);
            Assert.AreEqual(UpgradeCatalog.Price(5000, UpgradeCategory.Tires, 1), shop.GetUpgradeRow(UpgradeCategory.Tires).NextPrice);
            Assert.AreEqual(PurchaseResult.Success, shop.BuyUpgrade(UpgradeCategory.Tires));
            Assert.AreEqual(1000 - UpgradeCatalog.Price(5000, UpgradeCategory.Tires, 1), shop.Money);
            for (int i = 0; i < asset.bikes.Count; i++) Object.DestroyImmediate(asset.bikes[i]);
            Object.DestroyImmediate(asset);
        }
    }
}

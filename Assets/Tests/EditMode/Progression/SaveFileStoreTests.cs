using System;
using System.IO;
using System.Threading;
using NoHesi.Core;
using NUnit.Framework;

namespace NoHesi.Tests.Progression
{
    /// <summary>The save file on disk (design §12.6): atomic writes, the backup, and every way a load can go wrong.</summary>
    public class SaveFileStoreTests
    {
        string dir, path;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), "nohesi_store_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            path = Path.Combine(dir, "nohesi_save.json");
        }

        [TearDown]
        public void TearDown() { try { Directory.Delete(dir, true); } catch (IOException) { } }

        SaveFileStore Store() => new SaveFileStore(path) { Attempts = 3, RetryDelayMs = 1 };

        static string Text(long money, int version = SaveData.CurrentVersion)
        {
            var d = Economy.NewGame();
            d.money = money; d.version = version;
            return SaveSerializer.Serialize(d);
        }

        const string Truncated = "{\"version\": 2, \"money\": 999999, \"ownedBikeIds\": [\"hyperion1400r\"";

        [Test]
        public void NoFiles_IsANewGame()
        {
            var store = Store();
            Assert.AreEqual(SaveLoadOutcome.NewGame, store.Load(out var data));
            Assert.AreEqual(0, data.money);
            Assert.AreEqual("", store.LastError);
            Assert.AreEqual(0, Directory.GetFiles(dir).Length, "loading writes nothing");
        }

        [Test]
        public void Write_ThenLoad_AndThePreviousSaveIsTheBackup()
        {
            path = Path.Combine(dir, "sub", "nohesi_save.json");
            var store = Store();
            Assert.IsTrue(store.Write(Text(100)), store.LastError);
            Assert.IsFalse(File.Exists(store.BackupPath));
            Assert.IsTrue(store.Write(Text(200)), store.LastError);
            Assert.AreEqual(Text(200), File.ReadAllText(path));
            Assert.AreEqual(Text(100), File.ReadAllText(store.BackupPath));
            Assert.IsFalse(File.Exists(store.TempPath));
            Assert.AreNotEqual(0xEF, File.ReadAllBytes(path)[0], "no byte order mark");
            Assert.AreEqual(SaveLoadOutcome.Loaded, Store().Load(out var data));
            Assert.AreEqual(200, data.money);
        }

        [TestCase(Truncated)]
        [TestCase("")]
        [TestCase("\0\0\0\0\0\0\0\0")]
        public void DamagedSave_LoadsTheBackup_AndNeverOverwritesIt(string damaged)
        {
            var store = Store();
            store.Write(Text(100)); store.Write(Text(200));
            File.WriteAllText(path, damaged);

            Assert.AreEqual(SaveLoadOutcome.RecoveredFromBackup, store.Load(out var data));
            Assert.AreEqual(100, data.money, "the state one save earlier");
            Assert.AreEqual(damaged, File.ReadAllText(store.CorruptPath), "the damaged file is kept for inspection");
            Assert.AreEqual(Text(100), File.ReadAllText(store.BackupPath), "the good backup is still there");

            Assert.IsTrue(store.Write(Text(150)), store.LastError);
            Assert.AreEqual(Text(100), File.ReadAllText(store.BackupPath), "and the first save after it does not replace it with bad data");
            Assert.AreEqual(SaveLoadOutcome.Loaded, Store().Load(out data));
            Assert.AreEqual(150, data.money);
        }

        [Test]
        public void DamagedSave_WithoutAUsableBackup_StartsOver_AndKeepsTheFile()
        {
            File.WriteAllText(path, Truncated);
            var store = Store();
            Assert.AreEqual(SaveLoadOutcome.ResetAfterCorruption, store.Load(out var data));
            Assert.AreEqual(0, data.money);
            Assert.AreEqual(BikeCatalog.StarterBikeId, data.selectedBikeId);
            Assert.AreEqual(Truncated, File.ReadAllText(store.CorruptPath));
            Assert.IsFalse(File.Exists(path));
            File.WriteAllText(path, Truncated); File.WriteAllText(store.BackupPath, "also broken");
            Assert.AreEqual(SaveLoadOutcome.ResetAfterCorruption, store.Load(out _), "a second damaged file replaces the first");
        }

        [Test]
        public void MissingSave_IsRestoredFromTheBackup()
        {
            var store = Store();
            store.Write(Text(100)); store.Write(Text(200));
            File.Delete(path);
            Assert.AreEqual(SaveLoadOutcome.RecoveredFromBackup, store.Load(out var data));
            Assert.AreEqual(100, data.money);
        }

        [Test]
        public void WriteCutOffBeforeTheSwap_TheFinishedTempFileIsTheNewestState()
        {
            // The process died after the temp file was flushed and the old save had been removed or renamed.
            var store = Store();
            store.Write(Text(100)); store.Write(Text(200));
            File.Delete(path);
            File.WriteAllText(store.TempPath, Text(300));
            Assert.AreEqual(SaveLoadOutcome.RecoveredFromBackup, store.Load(out var data));
            Assert.AreEqual(300, data.money);
            Assert.AreEqual(Text(300), File.ReadAllText(path), "the swap is finished");

            // Died while writing the temp file: the save itself is intact and wins; the torn temp file is ignored.
            File.WriteAllText(store.TempPath, Text(400).Substring(0, 50));
            Assert.AreEqual(SaveLoadOutcome.Loaded, store.Load(out data));
            Assert.AreEqual(300, data.money);
            File.Delete(path);
            Assert.AreEqual(SaveLoadOutcome.RecoveredFromBackup, store.Load(out data));
            Assert.AreEqual(100, data.money, "torn temp file, no save: the backup");
        }

        [Test]
        public void SaveThatCannotBeOpened_IsNotTreatedAsDamaged_AndIsNeverWrittenOver()
        {
            Directory.CreateDirectory(dir);
            string healthy = Text(5000);
            File.WriteAllText(path, healthy);
            var store = Store();
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.AreEqual(SaveLoadOutcome.Unreadable, store.Load(out var data));
                Assert.IsNotNull(data, "the game still runs");
                Assert.IsTrue(store.WritesBlocked);
                Assert.IsNotEmpty(store.LastError);
            }
            Assert.IsFalse(store.Write(Text(0)), "saving is off for the session, also after the lock has gone");
            Assert.IsNotEmpty(store.LastError);
            Assert.AreEqual(healthy, File.ReadAllText(path));
            Assert.IsFalse(File.Exists(store.CorruptPath));
            Assert.AreEqual(SaveLoadOutcome.Loaded, store.Load(out var again), "the next start finds everything");
            Assert.AreEqual(5000, again.money);
            Assert.IsFalse(store.WritesBlocked);
        }

        [Test]
        public void BlockedSave_CanBeReplacedWhenThePlayerStartsOver()
        {
            File.WriteAllText(path, Text(5000));
            var store = Store();
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) store.Load(out _);
            store.AllowWrites();
            Assert.IsTrue(store.Write(Text(0)), store.LastError);
            Assert.AreEqual(Text(5000), File.ReadAllText(store.BackupPath));
        }

        [Test]
        public void ShortLock_IsWaitedOut()
        {
            File.WriteAllText(path, Text(5000));
            var store = new SaveFileStore(path) { Attempts = 200, RetryDelayMs = 5 };
            var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var release = new Thread(() => { Thread.Sleep(40); held.Dispose(); });
            release.Start();
            Assert.AreEqual(SaveLoadOutcome.Loaded, store.Load(out var data));
            release.Join();
            Assert.AreEqual(5000, data.money);
        }

        [Test]
        public void FailedWrite_ReportsIt_AndLeavesTheOldSaveAlone()
        {
            var store = Store();
            store.Write(Text(100));
            Directory.CreateDirectory(store.TempPath);          // the temp file cannot be created
            Assert.IsFalse(store.Write(Text(200)));
            Assert.IsNotEmpty(store.LastError);
            Assert.AreEqual(Text(100), File.ReadAllText(path));
            Directory.Delete(store.TempPath);
            Assert.IsTrue(store.Write(Text(200)));
            Assert.AreEqual("", store.LastError, "cleared by the next success");
        }

        [Test]
        public void SaveOfANewerBuild_IsKeptAside_AndThisBuildWritesItsOwnVersion()
        {
            string newer = "{\"version\": 9, \"money\": 700, \"ownedBikeIds\": [\"vespo400\", \"future3000\"], \"nitro\": {\"level\": 4}}";
            File.WriteAllText(path, newer);
            var store = Store();
            Assert.AreEqual(SaveLoadOutcome.Loaded, store.Load(out var data));
            Assert.AreEqual(700, data.money);
            Assert.AreEqual(SaveData.CurrentVersion, data.version);
            string aside = Path.Combine(dir, "nohesi_save.v9.json");
            Assert.AreEqual(aside, store.NewerVersionPath(9));
            Assert.AreEqual(newer, File.ReadAllText(aside));
            store.Write(SaveSerializer.Serialize(data)); store.Write(SaveSerializer.Serialize(data));
            Assert.AreEqual(SaveLoadOutcome.Loaded, Store().Load(out _));
            Assert.AreEqual(newer, File.ReadAllText(aside), "starting the old build again does not replace the copy with the stripped save");
        }
    }
}

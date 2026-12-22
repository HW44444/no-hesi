using System;
using System.IO;
using System.Text;
using System.Threading;

namespace NoHesi.Core
{
    /// <summary>What <see cref="SaveFileStore.Load"/> found on disk.</summary>
    public enum SaveLoadOutcome
    {
        /// <summary>The save was read.</summary>
        Loaded,
        /// <summary>No save, no backup: a new game.</summary>
        NewGame,
        /// <summary>The save was damaged or missing; the unfinished write or the backup of the previous save was used instead.</summary>
        RecoveredFromBackup,
        /// <summary>The save was damaged and there was no usable backup: a new game.</summary>
        ResetAfterCorruption,
        /// <summary>The save exists but could not be opened (locked, no permission). It is left alone and nothing is written over it.</summary>
        Unreadable,
    }

    /// <summary>
    /// The save file on disk (design §12.6) and the files around it. Rules:
    ///  * a write goes to the temp file, is flushed to the disk and then swapped in; the previous save becomes the backup;
    ///  * a damaged save is moved to the corrupt file, never onto the backup, and the backup is loaded;
    ///  * a save that merely cannot be opened is not a damaged one: it is retried, then left alone, and writing is
    ///    blocked so the session cannot replace it with a stand-in;
    ///  * a save written by a newer build is copied aside before this build writes its own, older format.
    /// Plain System.IO, no engine types, so the recovery paths are tested under dotnet. Never throws.
    /// </summary>
    public sealed class SaveFileStore
    {
        public readonly string Path;
        public readonly string BackupPath;
        public readonly string TempPath;
        public readonly string CorruptPath;
        bool corruptInPlace;       // the damaged save could not be moved aside

        /// <summary>Attempts to open the save, and to swap a new one in, before giving up on a file another program holds.</summary>
        public int Attempts = 5;
        /// <summary>Pause between the attempts (ms). The calling thread waits.</summary>
        public int RetryDelayMs = 60;

        /// <summary>Message of the last failure ("" after a success).</summary>
        public string LastError { get; private set; } = "";
        /// <summary>True after a load that could not open an existing save: <see cref="Write"/> refuses until <see cref="AllowWrites"/>.</summary>
        public bool WritesBlocked { get; private set; }

        public SaveFileStore(string path, string backupSuffix = ".bak", string tempSuffix = ".tmp", string corruptSuffix = ".corrupt")
        {
            Path = path;
            BackupPath = path + (string.IsNullOrEmpty(backupSuffix) ? ".bak" : backupSuffix);
            TempPath = path + (string.IsNullOrEmpty(tempSuffix) ? ".tmp" : tempSuffix);
            CorruptPath = path + (string.IsNullOrEmpty(corruptSuffix) ? ".corrupt" : corruptSuffix);
        }

        /// <summary>Where a save of a newer format version is kept: "nohesi_save.json" → "nohesi_save.v3.json".</summary>
        public string NewerVersionPath(int version)
        {
            string ext = System.IO.Path.GetExtension(Path);
            return Path.Substring(0, Path.Length - ext.Length) + ".v" + version + ext;
        }

        /// <summary>Lifts the write block: the player chose to start over, so the unreadable save may be replaced.</summary>
        public void AllowWrites() { WritesBlocked = false; }

        // ------------------------------------------------------------------ load

        /// <summary>Reads the save, or the best substitute. <paramref name="data"/> is always usable.</summary>
        public SaveLoadOutcome Load(out SaveData data)
        {
            LastError = "";
            WritesBlocked = false;
            corruptInPlace = false;
            data = null;

            string text = null;
            bool exists = File.Exists(Path);
            if (exists && !TryRead(Path, out text, out exists))
            {
                WritesBlocked = true;
                data = LoadSubstitute() ?? Economy.NewGame();
                return SaveLoadOutcome.Unreadable;
            }
            if (exists)
            {
                data = SaveSerializer.Deserialize(text, out int version);
                if (data != null)
                {
                    if (version > SaveData.CurrentVersion) KeepNewerVersion(version);
                    return SaveLoadOutcome.Loaded;
                }
                MoveAsideCorrupt();
            }

            data = LoadSubstitute();
            if (data != null) return SaveLoadOutcome.RecoveredFromBackup;
            data = Economy.NewGame();
            return exists ? SaveLoadOutcome.ResetAfterCorruption : SaveLoadOutcome.NewGame;
        }

        /// <summary>The finished temp file of a write that was cut off before the swap (the newest state), else the backup, else null.</summary>
        SaveData LoadSubstitute()
        {
            var unfinished = TryDeserialize(TempPath);
            if (unfinished == null) return TryDeserialize(BackupPath);
            // Finish the swap now, or the next write would reuse the temp file while it is the only copy of this state.
            try { if (!File.Exists(Path)) File.Move(TempPath, Path); }
            catch (Exception e) { LastError = e.Message; }
            return unfinished;
        }

        SaveData TryDeserialize(string path)
        {
            if (!File.Exists(path)) return null;
            string keep = LastError;
            bool read = TryRead(path, out string text, out _);
            LastError = keep;
            return read ? SaveSerializer.Deserialize(text) : null;
        }

        /// <summary>Reads a file, retrying while something else holds it. False when it stays unreadable; exists turns false when it vanished.</summary>
        bool TryRead(string path, out string text, out bool exists)
        {
            text = null;
            exists = true;
            for (int attempt = 1; ; attempt++)
            {
                try { text = File.ReadAllText(path); return true; }
                catch (FileNotFoundException) { exists = false; return true; }
                catch (DirectoryNotFoundException) { exists = false; return true; }
                catch (Exception e)
                {
                    LastError = e.Message;
                    if (attempt >= Attempts) return false;
                    Wait();
                }
            }
        }

        void MoveAsideCorrupt()
        {
            try
            {
                if (File.Exists(CorruptPath)) File.Delete(CorruptPath);
                File.Move(Path, CorruptPath);
            }
            catch (Exception e)
            {
                // Left where it is. The next write must not turn it into the backup: see Swap.
                LastError = e.Message;
                corruptInPlace = true;
            }
        }

        void KeepNewerVersion(int version)
        {
            try { File.Copy(Path, NewerVersionPath(version), true); }
            catch (Exception e)
            {
                // Without the copy this build's first write would destroy what only the newer one understands.
                LastError = e.Message;
                WritesBlocked = true;
            }
        }

        // ------------------------------------------------------------------ write

        /// <summary>Writes the text atomically; the previous save becomes the backup. False (with LastError set) when it could not.</summary>
        public bool Write(string text)
        {
            if (WritesBlocked)
            {
                if (LastError.Length == 0) LastError = "The save file could not be opened; it is left untouched.";
                return false;
            }
            LastError = "";
            try
            {
                string dir = System.IO.Path.GetDirectoryName(Path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var bytes = new UTF8Encoding(false).GetBytes(text ?? "");
                using (var stream = new FileStream(TempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);        // on the disk before the swap, or a power cut leaves an empty file under the good name
                }
                for (int attempt = 1; ; attempt++)
                {
                    try { Swap(); break; }
                    catch (Exception e) when (attempt < Attempts && (e is IOException || e is UnauthorizedAccessException)) { Wait(); }
                }
                corruptInPlace = false;
                return true;
            }
            catch (Exception e)
            {
                LastError = string.IsNullOrEmpty(e.Message) ? e.GetType().Name : e.Message;
                // The temp file is only rubbish while the old save is still there; otherwise it is the only copy.
                try { if (File.Exists(Path) && File.Exists(TempPath)) File.Delete(TempPath); } catch (Exception) { }
                return false;
            }
        }

        void Swap()
        {
            if (!File.Exists(Path)) { File.Move(TempPath, Path); return; }
            if (corruptInPlace)
            {
                File.Delete(Path);
                File.Move(TempPath, Path);
                return;
            }
            try { File.Replace(TempPath, Path, BackupPath, true); return; }
            catch (PlatformNotSupportedException) { }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            // Not supported here, or it stopped half way (the old save may already have been renamed to the backup).
            if (File.Exists(Path))
            {
                File.Copy(Path, BackupPath, true);
                File.Delete(Path);
            }
            File.Move(TempPath, Path);
        }

        void Wait() { if (RetryDelayMs > 0) Thread.Sleep(RetryDelayMs); }
    }
}

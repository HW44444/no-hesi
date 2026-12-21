using System;
using System.IO;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Progression
{
    /// <summary>
    /// Persistence service (design.md §12.6). A DontDestroyOnLoad singleton that owns the live
    /// <see cref="SaveData"/>, reads/writes <c>persistentDataPath/nohesi_save.json</c> through
    /// <see cref="SaveSerializer"/>, writes atomically (temp file, then replace with a .bak of the
    /// previous file), recovers from corrupt files (renamed to .bak, fresh save, and a notice that stays pending
    /// until the main menu or the HUD shows it to the player) and
    /// auto-saves after every run. Registers itself as <see cref="ISaveService"/> in Awake. Works with no
    /// inspector wiring: <see cref="EnsureExists"/> creates one at runtime.
    /// </summary>
    [DefaultExecutionOrder(-450)]
    public sealed class SaveSystem : MonoBehaviour, ISaveService
    {
        public static SaveSystem Instance { get; private set; }

        /// <summary>Returns the live instance, finding or creating one if necessary.</summary>
        public static SaveSystem EnsureExists()
        {
            if (Instance != null) return Instance;
            var existing = FindFirstObjectByType<SaveSystem>();
            if (existing != null) return existing;
            var go = new GameObject("SaveSystem");
            return go.AddComponent<SaveSystem>();
        }

        [Header("File")]
        [Tooltip("File name inside Application.persistentDataPath. Ignored when SavePath is set explicitly (tests).")]
        public string fileName = "nohesi_save.json";
        [Tooltip("Suffix of the backup written beside the save: the previous file on every save, or the corrupt file on a failed load.")]
        public string backupSuffix = ".bak";
        [Tooltip("Suffix of the temporary file written before the atomic replace.")]
        public string tempSuffix = ".tmp";
        [Tooltip("Indent the JSON so the file is human-readable (slightly larger).")]
        public bool prettyJson = true;

        [Header("Behaviour")]
        [Tooltip("Load the save file in Awake. Turn off to point SavePath somewhere else first.")]
        public bool loadOnAwake = true;
        [Tooltip("Apply RunEvents.RunEnded summaries to the wallet and stats and save immediately.")]
        public bool autoSaveOnRunEnd = true;
        [Tooltip("Write the save when the application quits.")]
        public bool saveOnQuit = true;
        [Tooltip("Write the save when the application is paused or loses focus (alt-tab safe).")]
        public bool saveOnPause = true;
        [Tooltip("Keep this object alive across scene loads (singleton).")]
        public bool persistAcrossScenes = true;
        [Tooltip("Add a RiderAssistApplier beside this component: it carries the saved assists (automatic gearbox, ABS, stability, traction control) into the player's bike in every scene.")]
        public bool applyAssistSettings = true;
        [Tooltip("Tell the player when a corrupt save had to be replaced: the notice stays pending until a screen shows it (the main menu's banner, or a HUD toast), because the load happens in the boot scene where nothing can display it.")]
        public bool notifyOnRecovery = true;
        [Tooltip("Text of the recovery notice.")]
        public string recoveryMessage = "Save file was damaged and has been reset (backup kept).";

        string savePathOverride;
        Economy economy = Economy.Default;

        /// <summary>Full path of the save file. Settable (before Load) so tests can use a temp file.</summary>
        public string SavePath
        {
            get => string.IsNullOrEmpty(savePathOverride) ? Path.Combine(Application.persistentDataPath, fileName) : savePathOverride;
            set => savePathOverride = value;
        }

        public string BackupPath => SavePath + backupSuffix;
        public string TempPath => SavePath + tempSuffix;

        /// <summary>The money/catalog logic used to credit runs. Defaults to <see cref="Economy.Default"/>.</summary>
        public Economy Economy { get => economy; set => economy = value ?? Economy.Default; }

        public SaveData Data { get; private set; }
        public bool IsLoaded { get; private set; }
        /// <summary>True when the last Load found no file and started a new game.</summary>
        public bool LastLoadWasFresh { get; private set; }
        /// <summary>True when the last Load found a corrupt file, backed it up and started fresh.</summary>
        public bool LastLoadRecoveredFromCorruption { get; private set; }
        /// <summary>Message of the last IO failure ("" when the last operation succeeded).</summary>
        public string LastError { get; private set; } = "";
        public int SaveCount { get; private set; }
        /// <summary>True while the "save was damaged and reset" notice has not been shown to the player yet.</summary>
        public bool RecoveryNoticePending { get; private set; }

        /// <summary>
        /// Hands the pending recovery notice to the screen that is about to show it (design §12.6: a corrupt
        /// file is renamed .bak, a fresh save is created and the player is told). Returns true exactly once per
        /// recovery; the main menu and the HUD both call this, so whichever the player reaches first tells them.
        /// </summary>
        public bool ConsumeRecoveryNotice(out string message)
        {
            message = recoveryMessage;
            if (!RecoveryNoticePending) return false;
            RecoveryNoticePending = false;
            return true;
        }

        public event Action<SaveData> Loaded;
        public event Action<SaveData> Saved;

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            Data = Economy.NewGame();
            GameServices.Register<ISaveService>(this);
            if (persistAcrossScenes && transform.parent == null) DontDestroyOnLoad(gameObject);
            if (applyAssistSettings && GetComponent<RiderAssistApplier>() == null) gameObject.AddComponent<RiderAssistApplier>();
            if (loadOnAwake) Load();
        }

        void OnEnable() { RunEvents.RunEnded += OnRunEnded; }
        void OnDisable() { RunEvents.RunEnded -= OnRunEnded; }

        void OnDestroy()
        {
            if (Instance != this) return;
            Instance = null;
            if (GameServices.Get<ISaveService>() == (ISaveService)this) GameServices.Unregister<ISaveService>();
        }

        void OnApplicationQuit() { if (saveOnQuit && IsLoaded) Save(); }
        void OnApplicationPause(bool paused) { if (paused && saveOnPause && IsLoaded) Save(); }

        // ------------------------------------------------------------------ ISaveService

        /// <summary>Reads the file. Missing file → new game. Unreadable or corrupt file → backed up as .bak, new game, never throws.</summary>
        public void Load()
        {
            LastError = "";
            LastLoadWasFresh = false;
            LastLoadRecoveredFromCorruption = false;
            string path = SavePath;
            SaveData loaded = null;
            bool fileExists = false;
            try
            {
                fileExists = File.Exists(path);
                if (fileExists)
                {
                    string text = File.ReadAllText(path);
                    loaded = SaveSerializer.Deserialize(text);
                }
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Debug.LogWarning("[SaveSystem] Could not read " + path + ": " + e.Message);
            }

            if (loaded != null)
            {
                Data = loaded;
            }
            else
            {
                Data = Economy.NewGame();
                if (fileExists)
                {
                    LastLoadRecoveredFromCorruption = true;
                    BackupCorruptFile(path);
                    Debug.LogWarning("[SaveSystem] Save file was corrupt; a fresh save was created and the old file kept as " + BackupPath);
                    if (notifyOnRecovery) RecoveryNoticePending = true;
                }
                else LastLoadWasFresh = true;
            }
            IsLoaded = true;
            RunEvents.RaiseMoneyChanged(Data.money);
            Loaded?.Invoke(Data);
        }

        /// <summary>Writes atomically: temp file first, then replace (previous file becomes .bak). Never throws; failures land in LastError.</summary>
        public void Save()
        {
            if (Data == null) Data = Economy.NewGame();
            Economy.EnsureValid(Data);
            LastError = "";
            string path = SavePath, temp = TempPath, bak = BackupPath;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(temp, SaveSerializer.Serialize(Data, prettyJson));
                if (File.Exists(path))
                {
                    try { File.Replace(temp, path, bak, true); }
                    catch (PlatformNotSupportedException) { CopyDeleteMove(temp, path, bak); }
                    catch (IOException) { CopyDeleteMove(temp, path, bak); }
                }
                else File.Move(temp, path);
                SaveCount++;
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Debug.LogError("[SaveSystem] Could not write " + path + ": " + e.Message);
                try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception) { }
            }
            RunEvents.RaiseMoneyChanged(Data.money);
            Saved?.Invoke(Data);
        }

        /// <summary>Starts a new game and writes it (the previous file becomes the .bak).</summary>
        public void ResetAll()
        {
            Data = Economy.NewGame();
            IsLoaded = true;
            Save();
        }

        // ------------------------------------------------------------------ run credit

        /// <summary>Credits a finished run (wallet, stats, personal bests) and saves. Called automatically on RunEvents.RunEnded.</summary>
        public void ApplyRunSummary(RunSummary summary)
        {
            if (summary == null) return;
            if (Data == null) Data = Economy.NewGame();
            economy.ApplyRunToSave(Data, summary);
            Save();
        }

        void OnRunEnded(RunSummary summary)
        {
            if (autoSaveOnRunEnd) ApplyRunSummary(summary);
        }

        // ------------------------------------------------------------------ helpers

        static void CopyDeleteMove(string temp, string path, string bak)
        {
            File.Copy(path, bak, true);
            File.Delete(path);
            File.Move(temp, path);
        }

        void BackupCorruptFile(string path)
        {
            try
            {
                string bak = BackupPath;
                if (File.Exists(bak)) File.Delete(bak);
                File.Move(path, bak);
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Debug.LogWarning("[SaveSystem] Could not back up the corrupt save: " + e.Message);
                try { File.Delete(path); } catch (Exception) { }
            }
        }

        /// <summary>Serialised form of the live data (debug/inspection).</summary>
        public string ToJsonText() => SaveSerializer.Serialize(Data ?? Economy.NewGame(), prettyJson);
    }
}

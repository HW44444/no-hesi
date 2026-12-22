using System;
using System.IO;
using NoHesi.Core;
using NoHesi.Police;
using UnityEngine;

namespace NoHesi.Progression
{
    /// <summary>
    /// Persistence service (design.md §12.6). A DontDestroyOnLoad singleton that owns the live
    /// <see cref="SaveData"/> and auto-saves after every run, on quit and on pause. The files are handled by the Core
    /// <see cref="SaveFileStore"/> (atomic writes, backup of the previous save, recovery from damaged files, no writing over
    /// a save that could not be opened); this component decides when to read and write and what the player is told: a load
    /// notice stays pending until the main menu or the HUD shows it, a failed write is announced as a notification.
    /// It also installs the <see cref="Core.Economy"/> built from its Inspector tuning as the one everything prices with.
    /// Registers itself as <see cref="ISaveService"/> in Awake. Works with no inspector wiring:
    /// <see cref="EnsureExists"/> creates one at runtime.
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
        [Tooltip("Suffix of the backup beside the save: the previous file on every save. Loaded when the save itself is damaged or missing.")]
        public string backupSuffix = ".bak";
        [Tooltip("Suffix of the temporary file written before the atomic replace.")]
        public string tempSuffix = ".tmp";
        [Tooltip("Suffix a damaged save is renamed to, so it never replaces the good backup.")]
        public string corruptSuffix = ".corrupt";
        [Tooltip("Attempts to open or replace the save while another program (antivirus, cloud sync) holds it.")]
        public int fileAttempts = 5;
        [Tooltip("Pause between those attempts (ms). The game waits meanwhile.")]
        public int fileRetryDelayMs = 60;
        [Tooltip("Indent the JSON so the file is human-readable (slightly larger).")]
        public bool prettyJson = true;

        [Header("Behaviour")]
        [Tooltip("Load the save file in Awake. Turn off to point SavePath somewhere else first.")]
        public bool loadOnAwake = true;
        [Tooltip("Apply RunEvents.RunEnded summaries to the wallet and stats and save immediately.")]
        public bool autoSaveOnRunEnd = true;
        [Tooltip("Write the save when the application quits.")]
        public bool saveOnQuit = true;
        [Tooltip("End a run that is still going when the application quits, so its money and statistics are credited like those of a run quit from the menu.")]
        public bool creditRunOnQuit = true;
        [Tooltip("Write the save when the application is paused or loses focus (alt-tab safe).")]
        public bool saveOnPause = true;
        [Tooltip("Keep this object alive across scene loads (singleton).")]
        public bool persistAcrossScenes = true;
        [Tooltip("Add a RiderAssistApplier beside this component: it carries the saved assists (automatic gearbox, ABS, stability, traction control) into the player's bike in every scene.")]
        public bool applyAssistSettings = true;
        [Tooltip("Tell the player when the save could not be loaded normally: the notice stays pending until a screen shows it (the main menu's banner, or a HUD toast), because the load happens in the boot scene where nothing can display it.")]
        public bool notifyOnRecovery = true;
        [Tooltip("Notice when the damaged save had no usable backup and a new game was started.")]
        public string recoveryMessage = "The save file was damaged and there was no usable backup. A new game was started; the damaged file was kept.";
        [Tooltip("Notice when the backup of the previous save was loaded instead of a damaged or missing one.")]
        public string backupMessage = "The save file was damaged or missing. The previous save was restored; the last changes may be lost.";
        [Tooltip("Notice when the save exists but could not be opened: it is left untouched and nothing is saved until the game is restarted.")]
        public string unreadableMessage = "The save file could not be opened (is another program using it?). It was left untouched, and progress will not be saved until you restart the game.";
        [Tooltip("Title of the notice when a new game was started.")]
        public string recoveryTitle = "SAVE FILE RESET";
        [Tooltip("Title of the notice when the backup was loaded.")]
        public string backupTitle = "PREVIOUS SAVE RESTORED";
        [Tooltip("Title of the notice when the save could not be opened.")]
        public string unreadableTitle = "SAVE FILE NOT OPENED";
        [Tooltip("Notification when writing the save fails. Raised once, then again only after a write has succeeded in between.")]
        public string saveFailedMessage = "COULD NOT SAVE YOUR PROGRESS";

        [Header("Economy")]
        [Tooltip("Money for distance, milestones, wheelies, near misses and lane splits (design §12.1). Read in Awake; call ApplyEconomyTuning after changing it while playing.")]
        public EconomyTuning economyTuning = new EconomyTuning();

        string savePathOverride;
        Economy economy = Economy.Default;
        bool ownsDefaultEconomy;
        SaveFileStore store;
        string noticeTitle = "", noticeMessage = "";
        bool saveFailureAnnounced;

        /// <summary>Full path of the save file. Settable (before Load) so tests can use a temp file.</summary>
        public string SavePath
        {
            get => string.IsNullOrEmpty(savePathOverride) ? Path.Combine(Application.persistentDataPath, fileName) : savePathOverride;
            set => savePathOverride = value;
        }

        public string BackupPath => SavePath + backupSuffix;
        public string TempPath => SavePath + tempSuffix;

        /// <summary>The damaged save after a recovery.</summary>
        public string CorruptPath => SavePath + corruptSuffix;

        /// <summary>The money/catalog logic in force. Setting it (null = the design defaults) also makes it <see cref="Core.Economy.Default"/>,
        /// which the traffic detectors and the combo chains price with.</summary>
        public Economy Economy
        {
            get => economy;
            set
            {
                Economy.Default = value;
                economy = Economy.Default;
                ownsDefaultEconomy = true;
            }
        }

        /// <summary>Rebuilds the economy from <see cref="economyTuning"/>. A run in progress keeps the one it started with for its distance money.</summary>
        public void ApplyEconomyTuning() { Economy = new Economy((economyTuning ?? (economyTuning = new EconomyTuning())).ToSettings()); }

        public SaveData Data { get; private set; }
        public bool IsLoaded { get; private set; }
        /// <summary>True when the last Load found no file and started a new game.</summary>
        public bool LastLoadWasFresh => LastLoadOutcome == SaveLoadOutcome.NewGame;
        /// <summary>What the last Load found.</summary>
        public SaveLoadOutcome LastLoadOutcome { get; private set; } = SaveLoadOutcome.NewGame;
        /// <summary>True when the save was damaged or missing at the last Load and the backup, or failing that a new game, took its place.</summary>
        public bool LastLoadRecoveredFromCorruption => LastLoadOutcome == SaveLoadOutcome.RecoveredFromBackup || LastLoadOutcome == SaveLoadOutcome.ResetAfterCorruption;
        /// <summary>True while saving is off because the existing save could not be opened (see <see cref="unreadableMessage"/>).</summary>
        public bool SavingBlocked => store != null && store.WritesBlocked;
        /// <summary>Message of the last IO failure ("" when the last operation succeeded).</summary>
        public string LastError { get; private set; } = "";
        public int SaveCount { get; private set; }
        /// <summary>True while the notice about an abnormal load has not been shown to the player yet.</summary>
        public bool RecoveryNoticePending { get; private set; }

        /// <summary>
        /// Hands the pending load notice (previous save restored, new game, or save not readable) to the screen that is about
        /// to show it. Returns true exactly once per load; the main menu and the HUD both call this, so whichever the player
        /// reaches first tells them.
        /// </summary>
        public bool ConsumeRecoveryNotice(out string message) => ConsumeRecoveryNotice(out _, out message);

        /// <summary>The same with the title that says which of the three cases it was, for a screen with room for one.</summary>
        public bool ConsumeRecoveryNotice(out string title, out string message)
        {
            title = noticeTitle;
            message = noticeMessage;
            if (!RecoveryNoticePending) return false;
            RecoveryNoticePending = false;
            return true;
        }

        public event Action<SaveData> Loaded;
        /// <summary>Raised after a write that succeeded.</summary>
        public event Action<SaveData> Saved;
        /// <summary>Raised after a write that failed, with the reason (also in <see cref="LastError"/>).</summary>
        public event Action<string> SaveFailed;

        void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            Data = Economy.NewGame();
            ApplyEconomyTuning();
            GameServices.Register<ISaveService>(this);
            if (persistAcrossScenes && transform.parent == null) DontDestroyOnLoad(gameObject);
            if (applyAssistSettings && GetComponent<RiderAssistApplier>() == null) gameObject.AddComponent<RiderAssistApplier>();
            if (loadOnAwake) Load();
        }

        void OnEnable() { if (Instance == this) RunEvents.RunEnded += OnRunEnded; }     // a duplicate about to be destroyed must not credit the run a second time
        void OnDisable() { RunEvents.RunEnded -= OnRunEnded; }

        void OnDestroy()
        {
            if (Instance != this) return;
            Instance = null;
            if (ownsDefaultEconomy && ReferenceEquals(Economy.Default, economy)) Economy.Default = null;
            if (GameServices.Get<ISaveService>() == (ISaveService)this) GameServices.Unregister<ISaveService>();
        }

        void OnApplicationQuit()
        {
            int before = SaveCount;
            if (creditRunOnQuit) CreditRunInProgress();
            if (saveOnQuit && IsLoaded && SaveCount == before) Save();
        }

        void OnApplicationPause(bool paused) { if (paused && saveOnPause && IsLoaded) Save(); }

        /// <summary>Ends a run that is still going, as quitting to the menu does; RunEnded then credits and saves it.</summary>
        static void CreditRunInProgress()
        {
            var run = GameServices.Get<RunDirector>();
            if (run == null || !run.IsRunning || run.ElapsedS <= 0f) return;
            run.EndRun(run.IsCaughtPending ? RunEndReason.Caught : run.HasCrashed ? RunEndReason.Crashed : RunEndReason.Quit);
        }

        // ------------------------------------------------------------------ ISaveService

        /// <summary>
        /// Reads the save: a damaged or missing one is replaced by its backup, or by a new game when there is none; one that
        /// cannot be opened is left alone and blocks saving. Never throws. See <see cref="LastLoadOutcome"/>.
        /// </summary>
        public void Load()
        {
            var files = Store(true);
            LastLoadOutcome = files.Load(out var loaded);
            LastError = files.LastError;
            Data = loaded;

            string notice = "", title = "";
            switch (LastLoadOutcome)
            {
                case SaveLoadOutcome.RecoveredFromBackup: notice = backupMessage; title = backupTitle; break;
                case SaveLoadOutcome.ResetAfterCorruption: notice = recoveryMessage; title = recoveryTitle; break;
                case SaveLoadOutcome.Unreadable: notice = unreadableMessage; title = unreadableTitle; break;
                default: if (files.WritesBlocked) { notice = unreadableMessage; title = unreadableTitle; } break;      // a newer build's save that could not be copied aside
            }
            if (notice.Length > 0) Debug.LogWarning("[SaveSystem] " + LastLoadOutcome + " (" + files.Path + "): " + (LastError.Length > 0 ? LastError : notice));
            noticeMessage = notice;
            noticeTitle = title;
            RecoveryNoticePending = notifyOnRecovery && notice.Length > 0;
            IsLoaded = true;
            RunEvents.RaiseMoneyChanged(Data.money);
            Loaded?.Invoke(Data);
        }

        /// <summary>Writes the save atomically (the previous file becomes the backup). Never throws: a failure lands in LastError, raises SaveFailed instead of Saved and is announced to the player.</summary>
        public void Save()
        {
            if (Data == null) Data = Economy.NewGame();
            Economy.EnsureValid(Data);
            var files = Store(false);
            bool written = files.Write(SaveSerializer.Serialize(Data, prettyJson));
            LastError = files.LastError;
            RunEvents.RaiseMoneyChanged(Data.money);
            if (written)
            {
                SaveCount++;
                saveFailureAnnounced = false;
                Saved?.Invoke(Data);
                return;
            }
            Debug.LogWarning("[SaveSystem] Could not write " + files.Path + ": " + LastError);
            SaveFailed?.Invoke(LastError);
            if (saveFailureAnnounced) return;
            saveFailureAnnounced = true;
            if (!string.IsNullOrEmpty(saveFailedMessage)) RunEvents.RaiseNotification(saveFailedMessage);
        }

        /// <summary>The file store for the current path and suffixes. Kept between calls because it remembers a blocked save; a fresh one is made for a load or when the path changed.</summary>
        SaveFileStore Store(bool fresh)
        {
            string path = SavePath;
            if (fresh || store == null || store.Path != path) store = new SaveFileStore(path, backupSuffix, tempSuffix, corruptSuffix);
            store.Attempts = Mathf.Max(1, fileAttempts);
            store.RetryDelayMs = Mathf.Max(0, fileRetryDelayMs);
            return store;
        }

        /// <summary>Starts a new game and writes it (the previous file becomes the .bak). The player asked for it, so it also replaces a save that could not be opened.</summary>
        public void ResetAll()
        {
            Store(false).AllowWrites();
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

        /// <summary>Serialised form of the live data (debug/inspection).</summary>
        public string ToJsonText() => SaveSerializer.Serialize(Data ?? Economy.NewGame(), prettyJson);
    }
}

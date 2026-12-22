using System;
using NoHesi.Core;
using NoHesi.Core.Police;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NoHesi.Police
{
    /// <summary>
    /// Run lifecycle and the run clock (<see cref="IRunClock"/>): starts the run, tracks elapsed time,
    /// distance, top/average speed and the trick counters, accrues money live through the Progression
    /// area's <see cref="Economy"/>, applies the <see cref="RunRules"/> every physics step and ends the run
    /// exactly once with a <see cref="RunSummary"/> (the SaveSystem persists it on RunEvents.RunEnded).
    /// Also owns the difficulty ramp, pause (Time.timeScale) and restart (scene reload).
    /// Works with nothing wired: resolves the player, road, input and save through GameServices and
    /// tolerates their absence (no player = the rider is stationary).
    /// </summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public sealed class RunDirector : MonoBehaviour, IRunClock
    {
        public enum DistanceSource
        {
            /// <summary>Road distance when a road network exists, else the odometer, else integrated speed.</summary>
            Auto,
            RoadNetwork,
            Odometer,
            IntegratedSpeed,
        }

        [Header("Run rules")]
        [Tooltip("Minimum speed curve, slow timer, stationary rule and crash delay (design §10.2).")] public RunRulesTuning rules = new RunRulesTuning();
        [Tooltip("The minimum speed never climbs above this share of the bike's own top speed, so a slow bike's long runs are hard, not impossible (design §10.2). 0.8 = 132 km/h on the 165 km/h starter bike; bikes above 250 km/h are not affected. 0 = off.")] [Range(0f, 1f)] public float minSpeedTopSpeedShare = 0.8f;
        [Tooltip("The minimum speed is multiplied by grip^this while the road is wet. Corner speed goes with the square root of the grip, so 0.5 keeps the road rideable at the minimum: 157 instead of 200 km/h on a soaked road. 0 = the rain changes nothing.")] [Range(0f, 1f)] public float wetMinSpeedExponent = 0.5f;
        [Tooltip("Fastest change of that wet-road factor (1/s): the red tick glides when the rain sets in.")] public float wetMinSpeedRatePerS = 0.02f;
        [Tooltip("Also raise the minimum speed with the difficulty (difficulty.minSpeedMultiplierAtMax; the cap still applies). Off by default: design §11 keeps the minimum a function of time alone.")] public bool applyDifficultyToMinSpeed = false;
        [Tooltip("End the run as Caught the moment the police threat meter reaches 1 (design §10.3). While a PoliceSystem feeds the meter it alone decides about slow riding and the slow timer is off, so nobody is caught before the bar is full. The stationary rule and the pursuit cars' catch rule stay on. Off = the slow timer decides instead of the meter.")] public bool caughtAtFullThreat = true;

        [Header("Difficulty")]
        [Tooltip("Difficulty ramp (design §11) feeding IRunClock.Difficulty01.")] public DifficultyTuning difficulty = new DifficultyTuning();
        [Tooltip("Chill option: difficulty scaled by chillDifficultyScale and money by chillMoneyScale (design §11). Overwritten from the saved settings in Awake when chillFromSettings is on.")] public bool chillMode = false;
        [Tooltip("Read the Chill option from GameSettingsData.chill (the Settings menu) in Awake instead of this Inspector value.")] public bool chillFromSettings = true;
        [Tooltip("Difficulty scale in chill mode.")] [Range(0.1f, 1f)] public float chillDifficultyScale = 0.6f;
        [Tooltip("Money scale in chill mode.")] [Range(0.1f, 1f)] public float chillMoneyScale = 0.5f;

        [Header("Lifecycle")]
        [Tooltip("Start the run automatically once a player bike is registered.")] public bool autoStart = true;
        [Tooltip("Seconds after the player appears before the automatic start (the 'Ride' banner).")] public float autoStartDelayS = 0f;
        [Tooltip("Seconds between the Caught verdict and the run end, for the CAUGHT overlay and siren crescendo (design 2 s).")] public float caughtDelayS = 2f;
        [Tooltip("Run seed stored in the summary; 0 = random per run.")] public int seed = 0;
        [Tooltip("Where run distance comes from.")] public DistanceSource distanceSource = DistanceSource.Auto;
        [Tooltip("Refresh period of the live money figure (s).")] public float moneyRefreshS = 0.1f;

        [Header("Input")]
        [Tooltip("Handle RiderInput.Pause (Time.timeScale 0 toggle).")] public bool handlePause = true;
        [Tooltip("Handle RiderInput.Restart (reload the gameplay scene).")] public bool handleRestart = true;
        [Tooltip("During a live run the restart button must be pressed twice within this time (s). 0 = one press. After a crash or a catch it always acts at once.")] public float restartConfirmS = 1.5f;
        [Tooltip("Also pause the AudioListener while paused.")] public bool pauseAudioListener = true;
        [Tooltip("Scene to load on restart; empty = reload the active scene.")] public string gameplaySceneName = "";

        [Header("Notifications")]
        [Tooltip("Raise RunEvents.Notification toasts for milestones and the run start/end.")] public bool notify = true;
        [Tooltip("Toast at run start.")] public string startMessage = "RIDE";
        [Tooltip("Toast when caught.")] public string caughtMessage = "CAUGHT";
        [Tooltip("Toast after the first press of the restart button during a live run.")] public string restartConfirmMessage = "PRESS AGAIN TO RESTART";

        // ---- models ----
        RunRules runRules;
        DifficultyRamp ramp;
        Economy economy;
        readonly RunStats stats = new RunStats();
        RunSummary summary;
        string[] milestoneMessages = Array.Empty<string>();

        // ---- state ----
        bool started, ended, caughtPending;
        float elapsed, distance, prevDistance, speed, lastMinSpeed;
        bool minEnforced;
        float startRoadDistance; bool hasStartRoadDistance;
        float lastOdometer; bool hasOdometer;
        float moneyTimer; long runMoney;
        float threat; int tier, pursuers;
        bool threatFed;             // a PoliceSystem reported the threat since the last step
        float wetScale = 1f;
        readonly ConfirmPress restartPress = new ConfirmPress();
        float caughtTimer, autoStartTimer;
        bool paused; float timeScaleBeforePause = 1f;
        bool prevPauseInput, prevRestartInput;
        bool wheelieActive;
        RunEndReason endReason;

        /// <summary>Raised on pause and resume with the new state.</summary>
        public event Action<bool> PauseChanged;

        // ------------------------------------------------------------------ IRunClock
        public bool IsRunning => started && !ended;
        public float ElapsedS => elapsed;
        public float DistanceM => distance;
        public float MinimumSpeedMs => lastMinSpeed;
        public float PoliceThreat => threat;
        public float Difficulty01 => ramp != null ? ramp.Current : 0f;
        public long RunMoney => runMoney;

        // ------------------------------------------------------------------ public surface
        public RunStats Stats => stats;
        public RunRules Rules { get { EnsureModels(); return runRules; } }
        public DifficultyRamp Ramp { get { EnsureModels(); return ramp; } }
        public Economy Economy { get { EnsureModels(); return economy; } set { economy = value ?? Economy.Default; } }
        /// <summary>Summary of the last finished run (null until one ends).</summary>
        public RunSummary Summary => summary;
        public bool HasStarted => started;
        public bool IsEnded => ended;
        public bool IsPaused => paused;
        public bool IsCaughtPending => caughtPending;
        public RunEndReason EndReason => endReason;
        public float CurrentSpeedMs => speed;
        public bool MinimumEnforced => minEnforced;
        /// <summary>True while a rider who is still riding is below the enforced minimum.</summary>
        public bool IsBelowMinimum => IsRunning && minEnforced && !HasCrashed && speed < lastMinSpeed;
        public float SpeedDeficitMs => IsBelowMinimum ? lastMinSpeed - speed : 0f;
        public float SlowTimer01 => runRules != null ? runRules.SlowTimer01 : 0f;
        public int PursuitTier => tier;
        public int PursuerCount => pursuers;
        public bool HasCrashed => runRules != null && runRules.HasCrashed;
        public int RunSeed => stats.RunSeed;

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            if (chillFromSettings) ReadChillSetting();
            EnsureModels();
            GameServices.Register<IRunClock>(this);
            GameServices.Register<RunDirector>(this);
        }

        void OnEnable()
        {
            RunEvents.NearMiss += OnNearMiss;
            RunEvents.LaneSplit += OnLaneSplit;
            RunEvents.WheelieStarted += OnWheelieStarted;
            RunEvents.WheelieEnded += OnWheelieEnded;
            RunEvents.Crashed += OnCrashed;
        }

        void OnDisable()
        {
            RunEvents.NearMiss -= OnNearMiss;
            RunEvents.LaneSplit -= OnLaneSplit;
            RunEvents.WheelieStarted -= OnWheelieStarted;
            RunEvents.WheelieEnded -= OnWheelieEnded;
            RunEvents.Crashed -= OnCrashed;
        }

        void OnDestroy()
        {
            if (paused) SetPaused(false);
            if (ReferenceEquals(GameServices.Get<IRunClock>(), this)) GameServices.Unregister<IRunClock>();
            if (ReferenceEquals(GameServices.Get<RunDirector>(), this)) GameServices.Unregister<RunDirector>();
        }

        void EnsureModels()
        {
            if (runRules != null) return;
            runRules = new RunRules(rules.ToSettings());
            ramp = new DifficultyRamp(difficulty.ToSettings(chillMode ? chillDifficultyScale : 1f));
            economy = ResolveEconomy();
            BuildMilestoneMessages();
        }

        /// <summary>Takes the Chill option from the saved settings (design §11: "a Chill option in Settings"); keeps the Inspector value when no save is registered.</summary>
        void ReadChillSetting()
        {
            var save = GameServices.Save;
            if (save != null && save.Data != null && save.Data.settings != null) chillMode = save.Data.settings.chill;
        }

        static Economy ResolveEconomy()
        {
            var save = GameServices.Save as NoHesi.Progression.SaveSystem;
            return save != null && save.Economy != null ? save.Economy : Economy.Default;
        }

        void BuildMilestoneMessages()
        {
            var s = economy.Settings;
            int n = Math.Min(s.MilestoneKm.Length, s.MilestoneMoney.Length);
            milestoneMessages = new string[n];
            for (int i = 0; i < n; i++) milestoneMessages[i] = $"{s.MilestoneKm[i]:0} KM  +${s.MilestoneMoney[i]}";
        }

        /// <summary>Rebuilds the Core models from the Inspector tuning (call after editing the tuning at runtime, before StartRun).</summary>
        public void ApplyTuning()
        {
            runRules = null;
            EnsureModels();
        }

        // ------------------------------------------------------------------ run control

        /// <summary>Resets every statistic, starts the clock and raises RunEvents.RunStarted. Safe to call again for a fresh run.</summary>
        public void StartRun()
        {
            EnsureModels();
            if (paused) SetPaused(false);
            stats.Reset();
            runRules.Reset();
            ramp.Reset();
            wetScale = TargetWetScale();
            runRules.MinSpeedMultiplier = wetScale;
            runRules.BikeCapMs = float.PositiveInfinity;
            runRules.PressureHeld = false;
            restartPress.Reset();
            ReleaseBike(false);
            started = true; ended = false; caughtPending = false;
            endReason = RunEndReason.None;
            elapsed = 0f; distance = 0f; prevDistance = 0f; speed = 0f;
            moneyTimer = 0f; runMoney = 0;
            threat = 0f; tier = 0; pursuers = 0; threatFed = false;
            caughtTimer = 0f; wheelieActive = false;
            hasStartRoadDistance = false; hasOdometer = false;
            stats.RunSeed = seed != 0 ? seed : System.Environment.TickCount;

            var player = GameServices.Player;
            if (player != null)
            {
                var spec = player.Spec;
                stats.BikeId = spec != null ? spec.id : "";
                if (spec != null && spec.topSpeedKmh > 0f && minSpeedTopSpeedShare > 0f) runRules.BikeCapMs = Units.KmhToMs(spec.topSpeedKmh) * minSpeedTopSpeedShare;
                var t = player.Telemetry;
                lastOdometer = t.DistanceM; hasOdometer = true;
                var road = GameServices.Road;
                if (road != null && player.Transform != null)
                {
                    var sample = road.Sample(player.Transform.position);
                    if (sample.Valid) { startRoadDistance = sample.DistanceAlong; hasStartRoadDistance = true; }
                }
            }
            lastMinSpeed = runRules.MinimumSpeedMs(0f, 0f); minEnforced = runRules.IsEnforced(0f);
            RunEvents.RaiseRunStarted();
            if (notify && !string.IsNullOrEmpty(startMessage)) RunEvents.RaiseNotification(startMessage);
        }

        /// <summary>
        /// Starts the CAUGHT overlay with the threat meter held at 1 (design §10.4); the run ends as Caught after
        /// caughtDelayS. No-op once the run is over or the rider has crashed.
        /// </summary>
        public void BeginCaught()
        {
            if (!IsRunning || caughtPending || HasCrashed) return;
            caughtPending = true;
            caughtTimer = 0f;
            threat = 1f;
            if (notify && !string.IsNullOrEmpty(caughtMessage)) RunEvents.RaiseNotification(caughtMessage);
            if (caughtDelayS <= 0f) EndRun(RunEndReason.Caught);
        }

        /// <summary>Ends a run that is still going with the outcome it already has: Caught during the CAUGHT overlay, Crashed during
        /// the crash camera, else Quit. For every early exit (restart, quit to the menu, quitting the application).</summary>
        public void EndRunEarly() => EndRun(caughtPending ? RunEndReason.Caught : HasCrashed ? RunEndReason.Crashed : RunEndReason.Quit);

        /// <summary>Ends the run exactly once: closes a wheelie still in the air, builds the summary, marks the best distance, raises
        /// RunEvents.RunEnded, freezes the clock and, unless the bike lies on the road already, lets it come to a stop by itself.</summary>
        public void EndRun(RunEndReason reason)
        {
            if (!started || ended) return;
            var wheelies = GameServices.Get<WheelieSystem>();
            if (wheelies != null) wheelies.EndForRun();            // while the run still counts what it hears
            ended = true;
            caughtPending = false;
            endReason = reason;
            stats.EndReason = reason;
            stats.DurationS = elapsed;
            stats.DistanceM = distance;
            stats.PoliceThreatAtEnd = threat;
            stats.MinimumSpeedMs = lastMinSpeed;
            stats.BelowMinimumS = runRules.BelowMinimumS;
            summary = economy.BuildSummary(stats, summary);
            if (chillMode) ScaleSummaryMoney(summary, chillMoneyScale);
            runMoney = summary.moneyTotal;
            var save = GameServices.Save;
            var best = save != null && save.Data != null && save.Data.stats != null ? save.Data.stats.bestDistanceM : 0f;
            summary.IsNewBestDistance = distance > best;
            if (!HasCrashed) ReleaseBike(true);
            RunEvents.RaiseRunEnded(summary);
        }

        /// <summary>From the end of the run the controls belong to the summary screen, so the bike stops by itself (MotorcycleController.SetRideOver).</summary>
        static void ReleaseBike(bool over)
        {
            var bike = GameServices.Player as MotorcycleController;
            if (bike != null) bike.SetRideOver(over);
        }

        /// <summary>True once the run in the scene has ended: what still happens to the bike is not announced over the summary.</summary>
        public static bool RunIsOver
        {
            get
            {
                var director = GameServices.Get<RunDirector>();
                return director != null && director.IsEnded;
            }
        }

        static void ScaleSummaryMoney(RunSummary s, float k)
        {
            s.moneyDistance = (long)Math.Round(s.moneyDistance * k);
            s.moneyWheelies = (long)Math.Round(s.moneyWheelies * k);
            s.moneyNearMisses = (long)Math.Round(s.moneyNearMisses * k);
            s.moneyLaneSplits = (long)Math.Round(s.moneyLaneSplits * k);
            s.moneyLongRunBonus = (long)Math.Round(s.moneyLongRunBonus * k);
            s.moneyTotal = s.moneyDistance + s.moneyWheelies + s.moneyNearMisses + s.moneyLaneSplits + s.moneyLongRunBonus;
        }

        /// <summary>Called by the PoliceSystem every step with the threat meter, tier and pursuer count. During the CAUGHT overlay the meter stays at 1.</summary>
        public void SetPoliceThreat(float threat01, int pursuitTier, int pursuerCount)
        {
            threatFed = true;
            threat = caughtPending ? 1f : Mathf.Clamp01(threat01);
            tier = pursuitTier;
            pursuers = pursuerCount;
        }

        /// <summary>Reloads the gameplay scene (Time.timeScale restored first). A run that is still going ends here and is credited and saved like any other.</summary>
        public void Restart()
        {
            if (paused) SetPaused(false);
            if (IsRunning && elapsed > 0f) EndRunEarly();
            Time.timeScale = 1f;
            if (!string.IsNullOrEmpty(gameplaySceneName)) { SceneManager.LoadScene(gameplaySceneName); return; }
            var scene = SceneManager.GetActiveScene();
            if (scene.buildIndex >= 0) SceneManager.LoadScene(scene.buildIndex);
            else SceneManager.LoadScene(scene.name);
        }

        public void TogglePause() => SetPaused(!paused);

        public void SetPaused(bool value)
        {
            if (paused == value) return;
            paused = value;
            if (paused)
            {
                timeScaleBeforePause = Time.timeScale > 0f ? Time.timeScale : 1f;
                Time.timeScale = 0f;
            }
            else Time.timeScale = timeScaleBeforePause;
            if (pauseAudioListener) AudioListener.pause = paused;
            PauseChanged?.Invoke(paused);
        }

        // ------------------------------------------------------------------ stepping

        void Update()
        {
            var input = GameServices.Input;
            if (input == null || (!handlePause && !handleRestart)) return;
            // While paused no physics step consumes the one-shot buttons, so this component does; otherwise it
            // only peeks at Current and detects the rising edge (the motorcycle controller consumes in FixedUpdate).
            RiderInput cur = paused ? input.Read() : input.Current;
            if (handlePause && started && !ended)
            {
                if (cur.Pause && !prevPauseInput) TogglePause();
                prevPauseInput = cur.Pause;
            }
            if (handleRestart)
            {
                // While paused the pause menu owns the destructive actions (its Restart button confirms on a second press),
                // so the hotkey is only tracked here, never acted on.
                if (cur.Restart && !prevRestartInput && !paused)
                {
                    bool live = IsRunning && !HasCrashed && !caughtPending;
                    if (restartPress.Press(Time.unscaledTime, live ? restartConfirmS : 0f)) Restart();
                    else if (notify && !string.IsNullOrEmpty(restartConfirmMessage)) RunEvents.RaiseNotification(restartConfirmMessage);
                }
                prevRestartInput = cur.Restart;
            }
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (!started)
            {
                if (autoStart && GameServices.Player != null)
                {
                    autoStartTimer += dt;
                    if (autoStartTimer >= autoStartDelayS) StartRun();
                }
                return;
            }
            if (ended) return;

            if (caughtPending)
            {
                caughtTimer += dt;
                if (caughtTimer >= caughtDelayS) EndRun(RunEndReason.Caught);
                return;
            }

            // ---- sensors
            var player = GameServices.Player;
            float lean = 0f;
            bool crashedFlag = false;
            if (player != null)
            {
                var t = player.Telemetry;
                speed = t.SpeedMs;
                if (Mathf.Abs(speed) < 1e-4f && player.Transform != null) speed = Vector3.Dot(player.Velocity, player.Transform.forward);
                lean = t.LeanDeg;
                crashedFlag = player.IsCrashed || t.IsCrashed;
                if (crashedFlag && !runRules.HasCrashed) { stats.CrashCause = CrashCause.Collision; stats.CrashSpeedMs = speed; runRules.NotifyCrashed(); }
            }
            else speed = 0f;
            float forward = Mathf.Max(0f, speed);

            // ---- clock & distance (a crash ends the ride: the crash camera is not part of it)
            bool riding = RunAccounting.AdvanceRide(stats, dt, forward, lean, runRules.HasCrashed);
            if (riding)
            {
                elapsed += dt;
                prevDistance = distance;
                distance = MeasureDistance(player, forward, dt);
                stats.DistanceM = distance;
                stats.DurationS = elapsed;
                ramp.Step(dt, elapsed, distance);
            }

            // ---- rules
            wetScale = Mathf.MoveTowards(wetScale, TargetWetScale(), Mathf.Max(0f, wetMinSpeedRatePerS) * dt);
            runRules.MinSpeedMultiplier = applyDifficultyToMinSpeed ? ramp.MinSpeedMultiplier * wetScale : wetScale;
            runRules.SlowTimerEnabled = !(caughtAtFullThreat && threatFed);
            runRules.PressureHeld = threat > 0f;
            threatFed = false;
            var verdict = runRules.Step(dt, forward, elapsed, distance);
            lastMinSpeed = runRules.MinimumSpeedMs(elapsed, distance);
            minEnforced = runRules.IsEnforced(elapsed);

            // ---- money
            moneyTimer += dt;
            if (moneyTimer >= moneyRefreshS)
            {
                moneyTimer = 0f;
                long m = economy.LiveMoney(stats);
                runMoney = chillMode ? (long)Math.Round(m * chillMoneyScale) : m;
            }
            if (riding && notify && RunAccounting.CrossedMilestone(economy, prevDistance, distance, out float km, out long reward))
            {
                int idx = MilestoneIndex(km);
                if (idx >= 0 && idx < milestoneMessages.Length) RunEvents.RaiseNotification(milestoneMessages[idx]);
            }

            // ---- verdicts
            if (verdict == RunEndReason.Crashed) { EndRun(RunEndReason.Crashed); return; }
            if (verdict == RunEndReason.Caught) { BeginCaught(); return; }
            if (caughtAtFullThreat && threat >= 1f && !runRules.HasCrashed) BeginCaught();
        }

        float TargetWetScale()
        {
            var weather = GameServices.Weather;
            return weather != null ? RunRules.WetScale(weather.GripMultiplier, wetMinSpeedExponent) : 1f;
        }

        int MilestoneIndex(float km)
        {
            var arr = economy.Settings.MilestoneKm;
            for (int i = 0; i < arr.Length; i++) if (Mathf.Approximately(arr[i], km)) return i;
            return -1;
        }

        float MeasureDistance(IPlayerMotorcycle player, float forwardSpeed, float dt)
        {
            var mode = distanceSource;
            if (player == null) return distance + forwardSpeed * dt;
            var road = GameServices.Road;
            if (mode == DistanceSource.Auto) mode = road != null ? DistanceSource.RoadNetwork : (hasOdometer ? DistanceSource.Odometer : DistanceSource.IntegratedSpeed);
            switch (mode)
            {
                case DistanceSource.RoadNetwork:
                    if (road != null && player.Transform != null)
                    {
                        var s = road.Sample(player.Transform.position);
                        if (s.Valid)
                        {
                            if (!hasStartRoadDistance) { startRoadDistance = s.DistanceAlong; hasStartRoadDistance = true; }
                            float candidate = s.DistanceAlong - startRoadDistance;
                            return candidate > distance ? candidate : distance;
                        }
                    }
                    return distance + forwardSpeed * dt;
                case DistanceSource.Odometer:
                {
                    float odo = player.Telemetry.DistanceM;
                    if (!hasOdometer) { lastOdometer = odo; hasOdometer = true; }
                    float delta = odo - lastOdometer;
                    lastOdometer = odo;
                    return delta > 0f ? distance + delta : distance;
                }
                default:
                    return distance + forwardSpeed * dt;
            }
        }

        // ------------------------------------------------------------------ events

        void OnNearMiss(NearMissInfo n)
        {
            if (!IsRunning) return;
            RunAccounting.CreditNearMiss(economy, stats, in n, elapsed, wheelieActive);
        }

        void OnLaneSplit(LaneSplitInfo l)
        {
            if (!IsRunning) return;
            RunAccounting.CreditLaneSplit(economy, stats, in l, elapsed);
        }

        void OnWheelieStarted() { wheelieActive = true; }

        void OnWheelieEnded(WheelieResult w)
        {
            wheelieActive = false;
            if (!IsRunning) return;
            RunAccounting.CreditWheelie(economy, stats, in w);
        }

        void OnCrashed(CrashInfo c)
        {
            if (!IsRunning) return;
            if (!runRules.HasCrashed) { stats.CrashCause = c.Cause; stats.CrashSpeedMs = c.SpeedMs; stats.CrashObjectTag = c.ObjectTag; }
            runRules.NotifyCrashed();
        }

        // ------------------------------------------------------------------ HUD

        /// <summary>Copies the run state into a snapshot for the HUD (no allocation).</summary>
        public void Snapshot(ref RunStatsSnapshot s)
        {
            EnsureModels();
            s.HasStarted = started; s.IsRunning = IsRunning; s.IsPaused = paused; s.IsEnded = ended; s.EndReason = endReason;
            s.ElapsedS = elapsed; s.DistanceM = distance; s.SpeedMs = speed;
            s.TopSpeedMs = stats.TopSpeedMs; s.AverageSpeedMs = stats.AverageSpeedMs;
            s.MinimumSpeedMs = lastMinSpeed; s.MinimumEnforced = minEnforced;
            s.GraceRemainingS = Mathf.Max(0f, runRules.Settings.GracePeriodS - elapsed);
            s.SpeedDeficitMs = SpeedDeficitMs; s.SlowTimer01 = runRules.SlowTimer01;
            s.PoliceThreat = threat; s.PursuitTier = tier; s.PursuerCount = pursuers;
            s.Difficulty01 = ramp.Current; s.RunMoney = runMoney;
            s.NearMisses = stats.NearMisses; s.LaneSplits = stats.LaneSplits; s.Wheelies = stats.WheelieCount; s.LoopOuts = stats.LoopOuts;
            s.LongestWheelieM = stats.LongestWheelieM;
            s.ComboMultiplier = stats.Combo.Multiplier; s.ComboRemainingS = stats.Combo.Remaining(elapsed);
            if (economy.NextMilestone(distance, out float km, out long reward)) { s.NextMilestoneKm = km; s.NextMilestoneReward = reward; }
            else { s.NextMilestoneKm = 0f; s.NextMilestoneReward = 0; }
            s.HasCrashed = runRules.HasCrashed;
        }

        public RunStatsSnapshot GetSnapshot()
        {
            var s = new RunStatsSnapshot();
            Snapshot(ref s);
            return s;
        }
    }
}

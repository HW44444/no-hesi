namespace NoHesi.Core.Scenes
{
    /// <summary>The repeatable physics scenarios of the PhysicsTest scene (design.md §16 and the Physics/Wheelie/Crash areas' PlayMode scenarios, made interactive).</summary>
    public enum ScenarioKind
    {
        Acceleration0To100 = 0,
        Braking100To0 = 1,
        LowSpeedBalance = 2,
        Cornering100 = 3,
        CountersteerStep = 4,
        MaxLean = 5,
        WetTraction = 6,
        WheelieInitiation = 7,
        BalanceHold = 8,
        LoopOut = 9,
        Collision120 = 10,
        LowSide = 11
    }

    /// <summary>The slice of bike state a scenario script reads each physics step (filled from MotorcycleTelemetry by the runner).</summary>
    public struct ScenarioTelemetry
    {
        public float SpeedMs;
        public float LeanDeg;            // + right
        public float LeanRateDegS;
        public float PitchDeg;           // + nose up
        public float PitchRateDegS;
        public float DistanceM;          // odometer since the last reset
        public float BalancePointDeg;    // 0 = unknown
        public bool FrontGrounded;
        public bool Crashed;
        public bool LoopOut;             // the wheelie system raised a loop-out
    }

    /// <summary>Static description of one scenario: what the runner must prepare and what the script expects.</summary>
    public sealed class ScenarioDefinition
    {
        public ScenarioKind Kind;
        public string Name;
        public string Description;
        /// <summary>Speed the bike is reset to before the script starts (m/s).</summary>
        public float StartSpeedMs;
        /// <summary>Hard time limit of the script (s).</summary>
        public float TimeoutS;
        /// <summary>The runner registers a wet weather state (grip floor) for the scenario.</summary>
        public bool Wet;
        /// <summary>
        /// The road turns wet and the ABS is switched off in the middle of the run (ScenarioRunnerModel.GripStepActive): the lean
        /// target respects the grip the tyres have and the ABS lets a locking wheel go, so on a constant surface no input of
        /// the rider's is a guaranteed fall. A dry-road lean that meets a wet patch with the front brake on is.
        /// </summary>
        public bool GripStep;
        /// <summary>The runner places a solid wall ahead of the start pose.</summary>
        public bool NeedsWall;
        /// <summary>Distance of the wall ahead of the start pose (m).</summary>
        public float WallDistanceM;
        /// <summary>
        /// The script steers hard enough to leave a barriered carriageway within its measurement window (a held lean at
        /// 100 km/h moves the bike 100 m sideways), so the runner starts it on the scene's open skid pad instead of the road.
        /// </summary>
        public bool NeedsOpenArea;
        /// <summary>
        /// The runner warms the tyres fully after the reset. A reset leaves them as spawned (85 % grip, design §6.6);
        /// the scenarios that measure the bike against the design's reference numbers or its steady handling (0-100,
        /// 100-0 and its wet counterpart, the lean scenarios) are those of a bike that has been ridden.
        /// </summary>
        public bool WarmTyres;
        /// <summary>One line describing the pass criterion (shown in the list).</summary>
        public string Target;
    }

    /// <summary>The twelve scenarios in menu order.</summary>
    public static class ScenarioCatalog
    {
        static readonly ScenarioDefinition[] all =
        {
            new ScenarioDefinition { Kind = ScenarioKind.Acceleration0To100, Name = "Acceleration 0-100 km/h", Description = "Full throttle from standstill, rider forward, automatic gearbox.", StartSpeedMs = 0f, TimeoutS = 10f, WarmTyres = true, Target = "2.6-3.6 s" },
            new ScenarioDefinition { Kind = ScenarioKind.Braking100To0, Name = "Braking 100-0 km/h", Description = "Both brakes from 100 km/h on dry asphalt, ABS on.", StartSpeedMs = 27.78f, TimeoutS = 12f, WarmTyres = true, Target = "30-48 m" },
            new ScenarioDefinition { Kind = ScenarioKind.LowSpeedBalance, Name = "Low-speed balance", Description = "Hold 2 m/s for 10 s steering into the fall.", StartSpeedMs = 2f, TimeoutS = 10f, Target = "lean < 12 deg, no crash" },
            new ScenarioDefinition { Kind = ScenarioKind.Cornering100, Name = "100 km/h cornering", Description = "Steer 0.6 held for 6 s at 100 km/h.", StartSpeedMs = 27.78f, TimeoutS = 7f, NeedsOpenArea = true, WarmTyres = true, Target = "steady lean 15-50 deg" },
            new ScenarioDefinition { Kind = ScenarioKind.CountersteerStep, Name = "Countersteer step", Description = "Steer step to +1 at 108 km/h: the bike must first roll the other way.", StartSpeedMs = 30f, TimeoutS = 2.5f, NeedsOpenArea = true, WarmTyres = true, Target = "initial lean < -0.3 deg, then > +15 deg" },
            new ScenarioDefinition { Kind = ScenarioKind.MaxLean, Name = "Max lean", Description = "Steer ramped to full over 4 s at 100 km/h.", StartSpeedMs = 27.78f, TimeoutS = 8f, NeedsOpenArea = true, WarmTyres = true, Target = "max lean >= 40 deg, no crash" },
            new ScenarioDefinition { Kind = ScenarioKind.WetTraction, Name = "Wet traction", Description = "Braking 100-0 km/h on a fully wet road (grip x0.62).", StartSpeedMs = 27.78f, TimeoutS = 14f, Wet = true, WarmTyres = true, Target = ">= 40 m (longer than dry)" },
            new ScenarioDefinition { Kind = ScenarioKind.WheelieInitiation, Name = "Wheelie initiation", Description = "Weight back, full throttle in 1st from 8 m/s.", StartSpeedMs = 8f, TimeoutS = 6f, Target = "front lifts within 1.5 s" },
            new ScenarioDefinition { Kind = ScenarioKind.BalanceHold, Name = "Balance hold", Description = "Lift, then hold the wheelie below the balance point with throttle and rear brake for 8 s.", StartSpeedMs = 10f, TimeoutS = 9f, Target = "front up >= 3 s, no loop-out" },
            new ScenarioDefinition { Kind = ScenarioKind.LoopOut, Name = "Loop-out", Description = "Throttle held past the balance point with no brake.", StartSpeedMs = 8f, TimeoutS = 6f, Target = "loop-out crash within 5 s" },
            new ScenarioDefinition { Kind = ScenarioKind.Collision120, Name = "Collision at 120 km/h", Description = "Hold 120 km/h into a concrete wall.", StartSpeedMs = 33.33f, TimeoutS = 8f, NeedsWall = true, WallDistanceM = 150f, Target = "crash, impact >= 25 m/s" },
            new ScenarioDefinition { Kind = ScenarioKind.LowSide, Name = "Low-side", Description = "Lean over on the dry at 90 km/h, then a wet patch and the front brake without ABS.", StartSpeedMs = 25f, TimeoutS = 6f, GripStep = true, NeedsOpenArea = true, WarmTyres = true, Target = "crash while leaned" }
        };

        public static ScenarioDefinition[] All => all;
        public static int Count => all.Length;
        public static ScenarioDefinition Get(ScenarioKind kind)
        {
            int i = (int)kind;
            return i >= 0 && i < all.Length ? all[i] : all[0];
        }
    }

    /// <summary>Pass/fail thresholds of the scenario scripts (defaults from design.md §16 with tolerances for a real WheelCollider bike). Serializable so the ScenarioRunner exposes it in the Inspector.</summary>
    [System.Serializable]
    public sealed class ScenarioThresholds
    {
        public float AccelTargetKmh = 100f;
        public float AccelPassMinS = 2.6f;
        public float AccelPassMaxS = 3.6f;
        public float AccelRiderWeight = 0.5f;
        public float BrakeSettleS = 0.5f;
        public float BrakeRearFraction = 0.5f;
        public float BrakeStopSpeedMs = 0.5f;
        public float BrakePassMinM = 30f;
        public float BrakePassMaxM = 48f;
        public float WetBrakePassMinM = 40f;
        public float WetBrakePassMaxM = 110f;
        public float LowSpeedTargetMs = 2f;
        public float LowSpeedMaxLeanDeg = 12f;
        public float CorneringSettleS = 1f;
        public float CorneringSteer = 0.6f;
        public float CorneringHoldS = 6f;
        public float CorneringAverageWindowS = 2f;
        public float CorneringPassMinDeg = 15f;
        public float CorneringPassMaxDeg = 50f;
        public float CountersteerSettleS = 1f;
        public float CountersteerWindowS = 0.25f;
        public float CountersteerMinOppositeDeg = 0.3f;
        public float CountersteerLeanAfter1sDeg = 15f;
        public float MaxLeanSettleS = 1f;
        public float MaxLeanRampS = 4f;
        public float MaxLeanHoldS = 2f;
        public float MaxLeanPassDeg = 40f;
        public float LiftConfirmS = 0.15f;
        public float WheelieLiftPassS = 1.5f;
        public float WheeliePitchCutDeg = 20f;
        public float WheelieSettleAfterLiftS = 1.5f;
        public float BalanceHoldLiftMarginDeg = 12f;
        public float BalanceHoldTargetMarginDeg = 8f;
        public float BalanceHoldBrakeMarginDeg = 2f;
        public float BalanceHoldThrottleBase = 0.5f;
        public float BalanceHoldThrottlePerDeg = 0.06f;
        public float BalanceHoldThrottlePerDegS = 0.01f;
        public float BalanceHoldRearBrake = 0.6f;
        public float BalanceHoldPassS = 3f;
        public float BalanceHoldDefaultBalanceDeg = 45f;
        public float LoopOutPassS = 5f;
        public float CollisionPassMinImpactMs = 25f;
        public float CollisionSettleAfterCrashS = 0.5f;
        public float LowSideSettleS = 0.5f;
        /// <summary>Lean (deg) at which the road turns wet: more than a wet tyre holds, and past the crash system's 30° front-washout gate.</summary>
        public float LowSideGripStepLeanDeg = 40f;
        /// <summary>...or after this long at full steer (s), if the bike never gets there.</summary>
        public float LowSideLeanTimeoutS = 3f;
        public float LowSideFrontBrake = 0.6f;
        public float LowSidePassMinLeanDeg = 20f;
        public float BalanceSteerAngleGain = 0.08f;
        public float BalanceSteerRateGain = 0.02f;
        public float HoldSpeedGain = 0.25f;
        public float HoldSpeedBias = 0.12f;
    }

    /// <summary>Measurements of one scenario run. Values of -1 mean "not reached".</summary>
    public struct ScenarioMetrics
    {
        public float ElapsedS;
        public float TimeTo100S;
        public float StoppingDistanceM;
        public float BrakeStartS;
        public float MaxLeanDeg;
        public float SteadyLeanDeg;
        public float MinLeanAfterStepDeg;
        public float LeanAfterStepDeg;
        public float MaxPitchDeg;
        public float LiftTimeS;
        public float FrontUpS;
        public float CrashTimeS;
        public float ImpactSpeedMs;
        public float LeanAtCrashDeg;
        public float MaxSpeedMs;
        public bool Crashed;
        public bool LoopedOut;
        public bool TimedOut;

        public static ScenarioMetrics Empty => new ScenarioMetrics
        {
            TimeTo100S = -1f, StoppingDistanceM = -1f, BrakeStartS = -1f, SteadyLeanDeg = -1f,
            MinLeanAfterStepDeg = 0f, LeanAfterStepDeg = 0f, LiftTimeS = -1f, CrashTimeS = -1f, ImpactSpeedMs = -1f
        };
    }

    /// <summary>Outcome of a completed scenario (allocated once per completion, never per step).</summary>
    public struct ScenarioResult
    {
        public ScenarioKind Kind;
        public ScenarioMetrics Metrics;
        public bool Passed;
        /// <summary>One line: measured value(s), target and verdict.</summary>
        public string Headline;
    }
}

using System.Globalization;

namespace NoHesi.Core.Scenes
{
    /// <summary>
    /// Engine-independent script and measurement of one physics scenario. The PhysicsTest scene's ScenarioRunner
    /// feeds it the bike telemetry every physics step and applies the RiderInput it returns to a ScriptedInputSource;
    /// when the script completes, <see cref="Result"/> holds the measurements, the verdict and a headline string.
    /// Allocation-free while stepping (structs only); the headline is built once at completion.
    /// </summary>
    public sealed class ScenarioRunnerModel
    {
        public const float Kmh100Ms = 100f / 3.6f;

        readonly ScenarioThresholds t;
        ScenarioDefinition def;
        ScenarioKind kind;
        bool running, complete;
        float elapsed;
        int phase;
        float phaseTime;
        ScenarioMetrics m;
        ScenarioResult result;

        // scratch state
        float prevSpeed, airborneTimer, leanAtStep, brakeStartDistance, leanSum, leanTime;
        bool lifted, crashSeen;

        public ScenarioRunnerModel(ScenarioThresholds thresholds = null) { t = thresholds ?? new ScenarioThresholds(); }

        public ScenarioThresholds Thresholds => t;
        public bool IsRunning => running;
        public bool IsComplete => complete;
        public ScenarioKind Kind => kind;
        public ScenarioDefinition Definition => def;
        public float ElapsedS => elapsed;
        /// <summary>Script phase index (0 = first phase); meaning depends on the scenario.</summary>
        public int Phase => phase;
        /// <summary>The scenario has reached its grip step (<see cref="ScenarioDefinition.GripStep"/>): from here to the end of the run the road is wet and the ABS off.</summary>
        public bool GripStepActive => running && def.GripStep && phase >= 2;
        public ScenarioMetrics Metrics => m;
        public ScenarioResult Result => result;
        /// <summary>Live measurement readout kept in step with Metrics.</summary>
        public string PhaseName => PhaseLabel(kind, phase);

        /// <summary>Starts (or restarts) a scenario. The runner must have reset the bike to the definition's start speed.</summary>
        public void Start(ScenarioKind scenario)
        {
            kind = scenario;
            def = ScenarioCatalog.Get(scenario);
            running = true; complete = false;
            elapsed = 0f; phase = 0; phaseTime = 0f;
            m = ScenarioMetrics.Empty;
            prevSpeed = def.StartSpeedMs;
            airborneTimer = 0f; leanAtStep = 0f; brakeStartDistance = 0f; leanSum = 0f; leanTime = 0f;
            lifted = false; crashSeen = false;
            result = default;
        }

        public void Abort()
        {
            running = false; complete = false;
        }

        /// <summary>One physics step. Returns the rider input for this step (RiderInput.None once complete).</summary>
        public RiderInput Step(in ScenarioTelemetry s, float dt)
        {
            if (!running || dt <= 0f) return RiderInput.None;
            elapsed += dt;
            phaseTime += dt;
            m.ElapsedS = elapsed;
            TrackCommon(s, dt);

            RiderInput input;
            switch (kind)
            {
                case ScenarioKind.Acceleration0To100: input = StepAcceleration(s, dt); break;
                case ScenarioKind.Braking100To0:
                case ScenarioKind.WetTraction: input = StepBraking(s, def.StartSpeedMs); break;
                case ScenarioKind.LowSpeedBalance: input = StepLowSpeed(s); break;
                case ScenarioKind.Cornering100: input = StepCornering(s, dt); break;
                case ScenarioKind.CountersteerStep: input = StepCountersteer(s); break;
                case ScenarioKind.MaxLean: input = StepMaxLean(s); break;
                case ScenarioKind.WheelieInitiation: input = StepWheelieInitiation(s); break;
                case ScenarioKind.BalanceHold: input = StepBalanceHold(s); break;
                case ScenarioKind.LoopOut: input = StepLoopOut(s); break;
                case ScenarioKind.Collision120: input = StepCollision(s); break;
                case ScenarioKind.LowSide: input = StepLowSide(s); break;
                default: input = RiderInput.None; break;
            }
            prevSpeed = s.SpeedMs;
            if (running && elapsed >= def.TimeoutS) Complete(true);
            return running ? input.Clamped() : RiderInput.None;
        }

        // ------------------------------------------------------------------ shared tracking

        void TrackCommon(in ScenarioTelemetry s, float dt)
        {
            float lean = MathUtil.Abs(s.LeanDeg);
            if (lean > m.MaxLeanDeg) m.MaxLeanDeg = lean;
            if (s.PitchDeg > m.MaxPitchDeg) m.MaxPitchDeg = s.PitchDeg;
            if (s.SpeedMs > m.MaxSpeedMs) m.MaxSpeedMs = s.SpeedMs;
            if (s.LoopOut) m.LoopedOut = true;

            if (!s.FrontGrounded)
            {
                airborneTimer += dt;
                m.FrontUpS += dt;
                if (!lifted && airborneTimer >= t.LiftConfirmS)
                {
                    lifted = true;
                    m.LiftTimeS = MathUtil.Max(0f, elapsed - airborneTimer);
                }
            }
            else airborneTimer = 0f;

            if (s.Crashed && !crashSeen)
            {
                crashSeen = true;
                m.Crashed = true;
                m.CrashTimeS = elapsed;
                m.ImpactSpeedMs = MathUtil.Max(prevSpeed, s.SpeedMs);
                m.LeanAtCrashDeg = s.LeanDeg;
            }
        }

        // Faded out above walking pace (LeanModel.BalanceSteer): at speed steering into the lean is a lean command, not a correction.
        float BalanceSteer(in ScenarioTelemetry s) => LeanModel.BalanceSteer(s.LeanDeg, s.LeanRateDegS, s.SpeedMs, t.BalanceSteerAngleGain, t.BalanceSteerRateGain);
        float HoldSpeed(float targetMs, float speedMs) => MathUtil.Clamp01(t.HoldSpeedBias + t.HoldSpeedGain * (targetMs - speedMs));

        void NextPhase() { phase++; phaseTime = 0f; }

        // ------------------------------------------------------------------ scripts

        RiderInput StepAcceleration(in ScenarioTelemetry s, float dt)
        {
            float target = t.AccelTargetKmh / 3.6f;
            if (m.TimeTo100S < 0f && s.SpeedMs >= target && prevSpeed < target)
            {
                float frac = (target - prevSpeed) / MathUtil.Max(1e-4f, s.SpeedMs - prevSpeed);
                m.TimeTo100S = MathUtil.Max(0f, elapsed - dt + dt * MathUtil.Clamp01(frac));
            }
            if (m.TimeTo100S >= 0f || s.Crashed) { Complete(false); return RiderInput.None; }
            return new RiderInput { Throttle = 1f, RiderWeight = t.AccelRiderWeight, Steer = BalanceSteer(s) };
        }

        RiderInput StepBraking(in ScenarioTelemetry s, float startSpeed)
        {
            if (s.Crashed) { Complete(false); return RiderInput.None; }
            if (phase == 0)
            {
                if (phaseTime >= t.BrakeSettleS)
                {
                    NextPhase();
                    brakeStartDistance = s.DistanceM;
                    m.BrakeStartS = elapsed;
                }
                else return new RiderInput { Throttle = HoldSpeed(startSpeed, s.SpeedMs), Steer = BalanceSteer(s) };
            }
            if (s.SpeedMs <= t.BrakeStopSpeedMs)
            {
                m.StoppingDistanceM = MathUtil.Max(0f, s.DistanceM - brakeStartDistance);
                Complete(false);
                return RiderInput.None;
            }
            return new RiderInput { FrontBrake = 1f, RearBrake = t.BrakeRearFraction, Steer = BalanceSteer(s) };
        }

        RiderInput StepLowSpeed(in ScenarioTelemetry s)
        {
            if (s.Crashed) { Complete(false); return RiderInput.None; }
            return new RiderInput
            {
                Throttle = MathUtil.Clamp01(0.05f + 0.3f * (t.LowSpeedTargetMs - s.SpeedMs)),
                Steer = MathUtil.Clamp(0.1f * s.LeanDeg + 0.025f * s.LeanRateDegS, -1f, 1f)
            };
        }

        RiderInput StepCornering(in ScenarioTelemetry s, float dt)
        {
            if (s.Crashed) { Complete(false); return RiderInput.None; }
            float throttle = HoldSpeed(def.StartSpeedMs, s.SpeedMs);
            if (phase == 0)
            {
                if (phaseTime >= t.CorneringSettleS) NextPhase();
                return new RiderInput { Throttle = throttle, Steer = BalanceSteer(s) };
            }
            if (phaseTime >= t.CorneringHoldS - t.CorneringAverageWindowS)
            {
                // Time-weighted mean of the samples in the window: the sum and its divisor cover the same steps.
                leanSum += s.LeanDeg * dt;
                leanTime += dt;
                m.SteadyLeanDeg = leanSum / leanTime;
            }
            if (phaseTime >= t.CorneringHoldS) { Complete(false); return RiderInput.None; }
            return new RiderInput { Throttle = throttle, Steer = t.CorneringSteer };
        }

        RiderInput StepCountersteer(in ScenarioTelemetry s)
        {
            if (s.Crashed) { Complete(false); return RiderInput.None; }
            float throttle = HoldSpeed(def.StartSpeedMs, s.SpeedMs);
            if (phase == 0)
            {
                if (phaseTime >= t.CountersteerSettleS)
                {
                    NextPhase();
                    leanAtStep = s.LeanDeg;
                }
                else return new RiderInput { Throttle = throttle, Steer = BalanceSteer(s) };
            }
            float rel = s.LeanDeg - leanAtStep;
            if (phaseTime <= t.CountersteerWindowS && rel < m.MinLeanAfterStepDeg) m.MinLeanAfterStepDeg = rel;
            if (phaseTime >= 1f)
            {
                m.LeanAfterStepDeg = rel;
                Complete(false);
                return RiderInput.None;
            }
            return new RiderInput { Throttle = throttle, Steer = 1f };
        }

        RiderInput StepMaxLean(in ScenarioTelemetry s)
        {
            if (s.Crashed) { Complete(false); return RiderInput.None; }
            float throttle = HoldSpeed(def.StartSpeedMs, s.SpeedMs);
            if (phase == 0)
            {
                if (phaseTime >= t.MaxLeanSettleS) NextPhase();
                return new RiderInput { Throttle = throttle, Steer = BalanceSteer(s) };
            }
            if (phase == 1)
            {
                float steer = MathUtil.Clamp01(phaseTime / MathUtil.Max(0.01f, t.MaxLeanRampS));
                if (phaseTime >= t.MaxLeanRampS) NextPhase();
                return new RiderInput { Throttle = throttle, Steer = steer };
            }
            if (phaseTime >= t.MaxLeanHoldS) { Complete(false); return RiderInput.None; }
            return new RiderInput { Throttle = throttle, Steer = 1f };
        }

        RiderInput StepWheelieInitiation(in ScenarioTelemetry s)
        {
            if (s.Crashed) { Complete(false); return RiderInput.None; }
            if (phase == 0)
            {
                if (lifted && s.PitchDeg >= t.WheeliePitchCutDeg) NextPhase();
                else return new RiderInput { Throttle = 1f, RiderWeight = -1f, Steer = BalanceSteer(s) };
            }
            if (phaseTime >= t.WheelieSettleAfterLiftS) { Complete(false); return RiderInput.None; }
            return new RiderInput { Throttle = 0f, RearBrake = 0.4f, RiderWeight = 0.5f, Steer = BalanceSteer(s) };
        }

        RiderInput StepBalanceHold(in ScenarioTelemetry s)
        {
            if (s.Crashed || s.LoopOut) { Complete(false); return RiderInput.None; }
            float balance = s.BalancePointDeg > 5f ? s.BalancePointDeg : t.BalanceHoldDefaultBalanceDeg;
            if (phase == 0)
            {
                if (lifted && s.PitchDeg >= balance - t.BalanceHoldLiftMarginDeg) NextPhase();
                else return new RiderInput { Throttle = 1f, RiderWeight = -1f, Steer = BalanceSteer(s) };
            }
            float target = balance - t.BalanceHoldTargetMarginDeg;
            float throttle = MathUtil.Clamp01(t.BalanceHoldThrottleBase + t.BalanceHoldThrottlePerDeg * (target - s.PitchDeg) - t.BalanceHoldThrottlePerDegS * s.PitchRateDegS);
            float rearBrake = s.PitchDeg > balance - t.BalanceHoldBrakeMarginDeg ? t.BalanceHoldRearBrake : 0f;
            return new RiderInput { Throttle = throttle, RearBrake = rearBrake, RiderWeight = -1f, Steer = BalanceSteer(s) };
        }

        RiderInput StepLoopOut(in ScenarioTelemetry s)
        {
            if (s.Crashed || s.LoopOut) { Complete(false); return RiderInput.None; }
            return new RiderInput { Throttle = 1f, RiderWeight = -1f, Steer = BalanceSteer(s) };
        }

        RiderInput StepCollision(in ScenarioTelemetry s)
        {
            if (crashSeen)
            {
                if (elapsed - m.CrashTimeS >= t.CollisionSettleAfterCrashS) Complete(false);
                return RiderInput.None;
            }
            return new RiderInput { Throttle = HoldSpeed(def.StartSpeedMs, s.SpeedMs), Steer = BalanceSteer(s) };
        }

        RiderInput StepLowSide(in ScenarioTelemetry s)
        {
            if (s.Crashed) { Complete(false); return RiderInput.None; }
            float throttle = HoldSpeed(def.StartSpeedMs, s.SpeedMs);
            if (phase == 0)
            {
                if (phaseTime >= t.LowSideSettleS) NextPhase();
                else return new RiderInput { Throttle = throttle, Steer = BalanceSteer(s) };
            }
            if (phase == 1)
            {
                if (MathUtil.Abs(s.LeanDeg) < t.LowSideGripStepLeanDeg && phaseTime < t.LowSideLeanTimeoutS) return new RiderInput { Throttle = throttle, Steer = 1f };
                NextPhase();
            }
            return new RiderInput { Throttle = 0f, Steer = 1f, FrontBrake = t.LowSideFrontBrake };
        }

        // ------------------------------------------------------------------ completion

        void Complete(bool timedOut)
        {
            running = false;
            complete = true;
            m.TimedOut = timedOut;
            result = new ScenarioResult { Kind = kind, Metrics = m, Passed = Evaluate(kind, m, t) };
            result.Headline = BuildHeadline(kind, m, result.Passed, t);
        }

        /// <summary>Pass rule per scenario (public so the tests pin the thresholds).</summary>
        public static bool Evaluate(ScenarioKind kind, in ScenarioMetrics m, ScenarioThresholds t)
        {
            switch (kind)
            {
                case ScenarioKind.Acceleration0To100: return m.TimeTo100S >= t.AccelPassMinS && m.TimeTo100S <= t.AccelPassMaxS && !m.Crashed;
                case ScenarioKind.Braking100To0: return m.StoppingDistanceM >= t.BrakePassMinM && m.StoppingDistanceM <= t.BrakePassMaxM && !m.Crashed;
                case ScenarioKind.WetTraction: return m.StoppingDistanceM >= t.WetBrakePassMinM && m.StoppingDistanceM <= t.WetBrakePassMaxM && !m.Crashed;
                case ScenarioKind.LowSpeedBalance: return !m.Crashed && m.MaxLeanDeg <= t.LowSpeedMaxLeanDeg && m.TimedOut;
                case ScenarioKind.Cornering100: return !m.Crashed && m.SteadyLeanDeg >= t.CorneringPassMinDeg && m.SteadyLeanDeg <= t.CorneringPassMaxDeg;
                case ScenarioKind.CountersteerStep: return !m.Crashed && m.MinLeanAfterStepDeg <= -t.CountersteerMinOppositeDeg && m.LeanAfterStepDeg >= t.CountersteerLeanAfter1sDeg;
                // Reaching the angle by falling over (or by hitting something) is not holding it.
                case ScenarioKind.MaxLean: return !m.Crashed && m.MaxLeanDeg >= t.MaxLeanPassDeg;
                case ScenarioKind.WheelieInitiation: return m.LiftTimeS >= 0f && m.LiftTimeS <= t.WheelieLiftPassS && !m.Crashed;
                case ScenarioKind.BalanceHold: return !m.Crashed && !m.LoopedOut && m.FrontUpS >= t.BalanceHoldPassS;
                case ScenarioKind.LoopOut: return (m.Crashed || m.LoopedOut) && m.CrashTimeS >= 0f && m.CrashTimeS <= t.LoopOutPassS;
                case ScenarioKind.Collision120: return m.Crashed && m.ImpactSpeedMs >= t.CollisionPassMinImpactMs;
                case ScenarioKind.LowSide: return m.Crashed && MathUtil.Abs(m.LeanAtCrashDeg) >= t.LowSidePassMinLeanDeg;
                default: return false;
            }
        }

        static string F(float v, string fmt) => v.ToString(fmt, CultureInfo.InvariantCulture);

        /// <summary>Human-readable one-liner for the log and the on-screen list.</summary>
        public static string BuildHeadline(ScenarioKind kind, in ScenarioMetrics m, bool passed, ScenarioThresholds t)
        {
            string verdict = passed ? "PASS" : "FAIL";
            string name = ScenarioCatalog.Get(kind).Name;
            string body;
            switch (kind)
            {
                case ScenarioKind.Acceleration0To100:
                    body = m.TimeTo100S >= 0f ? "0-100 km/h in " + F(m.TimeTo100S, "0.00") + " s (target " + F(t.AccelPassMinS, "0.0") + "-" + F(t.AccelPassMaxS, "0.0") + " s)" : "never reached 100 km/h (max " + F(m.MaxSpeedMs * 3.6f, "0") + " km/h)";
                    break;
                case ScenarioKind.Braking100To0:
                    body = m.StoppingDistanceM >= 0f ? "stopped in " + F(m.StoppingDistanceM, "0.0") + " m (target " + F(t.BrakePassMinM, "0") + "-" + F(t.BrakePassMaxM, "0") + " m)" : "did not stop";
                    break;
                case ScenarioKind.WetTraction:
                    body = m.StoppingDistanceM >= 0f ? "wet stop in " + F(m.StoppingDistanceM, "0.0") + " m (target >= " + F(t.WetBrakePassMinM, "0") + " m)" : "did not stop";
                    break;
                case ScenarioKind.LowSpeedBalance:
                    body = "max lean " + F(m.MaxLeanDeg, "0.0") + " deg over " + F(m.ElapsedS, "0.0") + " s" + (m.Crashed ? ", fell" : "");
                    break;
                case ScenarioKind.Cornering100:
                    body = "steady lean " + F(m.SteadyLeanDeg, "0.0") + " deg, max " + F(m.MaxLeanDeg, "0.0") + " deg" + (m.Crashed ? ", crashed" : "");
                    break;
                case ScenarioKind.CountersteerStep:
                    body = "initial lean " + F(m.MinLeanAfterStepDeg, "0.00") + " deg, after 1 s " + F(m.LeanAfterStepDeg, "0.0") + " deg";
                    break;
                case ScenarioKind.MaxLean:
                    body = "max lean " + F(m.MaxLeanDeg, "0.0") + " deg" + (m.Crashed ? " (crashed at " + F(m.CrashTimeS, "0.0") + " s)" : "");
                    break;
                case ScenarioKind.WheelieInitiation:
                    body = m.LiftTimeS >= 0f ? "front lifted at " + F(m.LiftTimeS, "0.00") + " s, max pitch " + F(m.MaxPitchDeg, "0.0") + " deg" : "front never lifted";
                    break;
                case ScenarioKind.BalanceHold:
                    body = "front up " + F(m.FrontUpS, "0.0") + " s, max pitch " + F(m.MaxPitchDeg, "0.0") + " deg" + (m.LoopedOut ? ", looped out" : "") + (m.Crashed ? ", crashed" : "");
                    break;
                case ScenarioKind.LoopOut:
                    body = m.CrashTimeS >= 0f ? "looped out at " + F(m.CrashTimeS, "0.0") + " s, max pitch " + F(m.MaxPitchDeg, "0.0") + " deg" : "no loop-out, max pitch " + F(m.MaxPitchDeg, "0.0") + " deg";
                    break;
                case ScenarioKind.Collision120:
                    body = m.Crashed ? "impact at " + F(m.ImpactSpeedMs * 3.6f, "0") + " km/h after " + F(m.CrashTimeS, "0.0") + " s" : "no impact";
                    break;
                case ScenarioKind.LowSide:
                    body = m.Crashed ? "crashed at " + F(m.CrashTimeS, "0.0") + " s with lean " + F(m.LeanAtCrashDeg, "0.0") + " deg" : "no crash, max lean " + F(m.MaxLeanDeg, "0.0") + " deg";
                    break;
                default:
                    body = "";
                    break;
            }
            return name + ": " + body + " - " + verdict;
        }

        static string PhaseLabel(ScenarioKind kind, int phase)
        {
            switch (kind)
            {
                case ScenarioKind.Braking100To0:
                case ScenarioKind.WetTraction: return phase == 0 ? "settling" : "braking";
                case ScenarioKind.Cornering100:
                case ScenarioKind.CountersteerStep: return phase == 0 ? "settling" : "steering";
                case ScenarioKind.MaxLean: return phase == 0 ? "settling" : (phase == 1 ? "ramping" : "holding");
                case ScenarioKind.WheelieInitiation: return phase == 0 ? "lifting" : "landing";
                case ScenarioKind.BalanceHold: return phase == 0 ? "lifting" : "balancing";
                case ScenarioKind.LowSide: return phase == 0 ? "settling" : (phase == 1 ? "leaning" : "wet patch, front brake");
                default: return "running";
            }
        }
    }
}

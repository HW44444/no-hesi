namespace NoHesi.Core
{
    /// <summary>
    /// Pure state machine that turns per-step telemetry into wheelie events and a WheelieResult.
    /// Idle → Lifting (front wheel airborne) → Active (airborne for StartAirborneS in total, rear wheel on the ground,
    /// with pitch above StartPitchDeg: Started, design §7.9) → ... (Updated each step) → Ended when the front has been back on the
    /// ground for EndGroundedS (a shorter touch is a hop and the lift or the wheelie continues), or at once on a
    /// loop-out or a crash. Lifts that never reach Active produce nothing, except a loop-out: going over backwards is a
    /// wheelie however short it was, so it ends as a counted, looped-out one (Ended without a Started). Distance and
    /// duration count from the moment the front lifted; the landing is measured at touchdown.
    ///
    /// Landing quality maps the design's §7.6 pitch-rate bands onto 0..1: 1 at no rate, CleanLandingQuality (0.75) at
    /// LandingCleanRateDegS (60°/s), SlamLandingQuality (0.25) at LandingSlamRateDegS (140°/s) and on down to 0, so
    /// 'quality ≤ 0.25' in the economy is exactly the design's Slam (> 140°/s). The other half of §7.6, the fork bottoming in
    /// the 0.1 s after the touchdown, is the landing judge's (LandingModel, stepped by the crash system): the wheelie does not
    /// end while the judge is still watching, and its verdict caps the quality, so what is paid is what was judged.
    /// </summary>
    public sealed class WheelieTracker
    {
        public struct Settings
        {
            /// <summary>The front must be airborne this long (s) before a wheelie counts (design §7.9: 0.5).</summary>
            public float StartAirborneS;
            /// <summary>...and the pitch must exceed this (deg) at that moment.</summary>
            public float StartPitchDeg;
            /// <summary>The front must be back on the ground this long (s) for the wheelie (or a lift that has not counted
            /// yet) to end; a shorter touch is a hop.</summary>
            public float EndGroundedS;
            /// <summary>Balance error is only averaged while pitch exceeds this (deg).</summary>
            public float BalanceErrorMinPitchDeg;
            /// <summary>Nose-down rate at touchdown (deg/s) up to which the landing is Clean (design §7.6: 60).</summary>
            public float LandingCleanRateDegS;
            /// <summary>Nose-down rate at touchdown (deg/s) above which the landing is a Slam (design §7.6: 140).</summary>
            public float LandingSlamRateDegS;
            /// <summary>Speed lost at touchdown (m/s) at which the speed term of the landing quality bottoms out.</summary>
            public float LandingSpeedDeltaScaleMs;
            /// <summary>How much of the landing quality the speed loss can remove (0..1).</summary>
            public float LandingSpeedDeltaWeight;

            public static Settings Default => new Settings
            {
                StartAirborneS = 0.5f,
                StartPitchDeg = 8f,
                EndGroundedS = 0.1f,
                BalanceErrorMinPitchDeg = 15f,
                LandingCleanRateDegS = 60f,
                LandingSlamRateDegS = 140f,
                LandingSpeedDeltaScaleMs = 5f,
                LandingSpeedDeltaWeight = 0.5f,
            };
        }

        public struct Input
        {
            public bool FrontGrounded;
            /// <summary>The rear wheel is off the ground as well (a jump). Flight does not count towards the 0.5 s that make
            /// a wheelie; once a wheelie has counted, a rear wheel skipping over a crest does not interrupt it.</summary>
            public bool RearAirborne;
            public float PitchDeg;
            public float PitchRateDegS;       // + nose up
            public float SpeedMs;
            public float DistanceM;           // odometer
            public float BalanceAngleDeg;     // current balance point for the rider position
            public bool LoopOut;              // the loop-out detector fired this step
            public bool Crashed;              // any other crash
            /// <summary>The landing judge is still watching the fork after this touchdown: the wheelie does not end before it has
            /// decided. Leave false without a judge.</summary>
            public bool LandingJudgePending;
            /// <summary>The judge's latest verdict. Only read when it was seen watching since this touchdown (an older verdict belongs
            /// to an older landing).</summary>
            public LandingQuality JudgedLanding;
        }

        /// <summary>Landing quality at the Clean / Hard boundary (LandingCleanRateDegS).</summary>
        public const float CleanLandingQuality = 0.75f;
        /// <summary>Landing quality at the Hard / Slam boundary (LandingSlamRateDegS). Equals the scorer's and the economy's
        /// slam threshold, so a landing pays half exactly when it is a design Slam.</summary>
        public const float SlamLandingQuality = 0.25f;

        public enum Event { None, Started, Updated, Ended }
        public enum Phase { Idle, Lifting, Active }

        /// <summary>Live numbers of the wheelie in progress (for the HUD).</summary>
        public struct Progress
        {
            public bool FrontUp;
            public bool Counted;              // past the start threshold
            public float AirborneS;           // front up with the rear on the ground (the time that makes a wheelie count)
            public float DistanceM;
            public float DurationS;
            public float MaxAngleDeg;
            public float AverageAngleDeg;
            public float AverageBalanceErrorDeg;
            public float AverageSpeedMs;
        }

        Settings cfg;
        Phase phase;
        float airborneS, groundedS;
        float liftDistance;
        float durationS, sumPitch, sumSpeed, sumBalance, sumErr, errTime, maxAngle;
        bool wasGrounded;
        bool touchedDown;
        bool judgeWatched;                  // the landing judge has been watching this touchdown
        float touchdownRate, touchdownSpeed, minSpeedSinceTouchdown, lastAirRate;
        float touchdownDistance, touchdownDuration;
        WheelieResult lastResult;
        bool hasResult;
        int count;

        public WheelieTracker() : this(Settings.Default) { }
        public WheelieTracker(Settings settings) { cfg = settings; Reset(); }

        public Settings Config { get => cfg; set => cfg = value; }
        public Phase CurrentPhase => phase;
        public bool IsActive => phase == Phase.Active;
        public bool FrontUp => phase != Phase.Idle && !wasGrounded;
        /// <summary>True for exactly the step in which the front wheel first regained contact during an active wheelie.</summary>
        public bool TouchedDownThisStep { get; private set; }
        /// <summary>Pitch rate (deg/s, + nose up) at the last touchdown: the more nose-down of the last airborne step and the
        /// first grounded one (the contact has already slowed the rotation by the time it is reported).</summary>
        public float TouchdownPitchRateDegS => touchdownRate;
        public WheelieResult LastResult => lastResult;
        public bool HasResult => hasResult;
        /// <summary>Number of wheelies that reached the counted state since the last Reset.</summary>
        public int Count => count;

        public Progress Current
        {
            get
            {
                var p = new Progress
                {
                    FrontUp = FrontUp,
                    Counted = phase == Phase.Active,
                    AirborneS = airborneS,
                    DistanceM = touchedDown ? touchdownDistance : 0f,
                    DurationS = touchedDown ? touchdownDuration : durationS,
                    MaxAngleDeg = maxAngle,
                };
                if (!touchedDown) p.DistanceM = lastDistance - liftDistance;
                if (durationS > 1e-6f)
                {
                    p.AverageAngleDeg = sumPitch / durationS;
                    p.AverageSpeedMs = sumSpeed / durationS;
                }
                p.AverageBalanceErrorDeg = errTime > 1e-6f ? sumErr / errTime : 0f;
                if (phase == Phase.Idle) { p.DistanceM = 0f; p.DurationS = 0f; }
                return p;
            }
        }

        float lastDistance;

        public void Reset()
        {
            phase = Phase.Idle;
            ClearAccumulators();
            hasResult = false;
            lastResult = default;
            count = 0;
            TouchedDownThisStep = false;
        }

        void ClearAccumulators()
        {
            airborneS = groundedS = 0f;
            durationS = sumPitch = sumSpeed = sumBalance = sumErr = errTime = maxAngle = 0f;
            wasGrounded = true;
            touchedDown = false;
            judgeWatched = false;
            touchdownRate = touchdownSpeed = minSpeedSinceTouchdown = lastAirRate = 0f;
            touchdownDistance = touchdownDuration = 0f;
        }

        public Event Step(in Input i, float dt)
        {
            TouchedDownThisStep = false;
            if (dt <= 0f) return Event.None;
            lastDistance = i.DistanceM;

            switch (phase)
            {
                case Phase.Idle:
                    if (i.FrontGrounded || i.Crashed || i.LoopOut) return Event.None;
                    ClearAccumulators();
                    liftDistance = i.DistanceM;
                    wasGrounded = false;
                    phase = Phase.Lifting;
                    Accumulate(i, dt);
                    if (!i.RearAirborne) airborneS += dt;
                    return Event.None;

                case Phase.Lifting:
                    if (i.LoopOut)
                    {
                        // Going over backwards before the lift had counted: still a wheelie, and a looped-out one.
                        Accumulate(i, dt);
                        airborneS += dt;
                        count++;
                        Finalize(i, true, true);
                        return Event.Ended;
                    }
                    if (i.Crashed) { phase = Phase.Idle; return Event.None; }                // any other crash before the wheelie counted
                    if (i.FrontGrounded)
                    {
                        // A touch shorter than EndGroundedS is a hop (the unloaded front skips as it comes up); a longer one ends the lift.
                        wasGrounded = true;
                        groundedS += dt;
                        if (groundedS >= cfg.EndGroundedS) phase = Phase.Idle;
                        return Event.None;
                    }
                    if (wasGrounded) { wasGrounded = false; groundedS = 0f; }
                    Accumulate(i, dt);
                    if (i.RearAirborne) return Event.None;                                   // flying, not wheelying: the start timer waits
                    airborneS += dt;
                    if (airborneS >= cfg.StartAirborneS && i.PitchDeg > cfg.StartPitchDeg)
                    {
                        phase = Phase.Active;
                        count++;
                        return Event.Started;
                    }
                    return Event.None;

                default: // Active
                    if (i.Crashed || i.LoopOut)
                    {
                        Accumulate(i, dt);                    // the loop-out angle is the wheelie's max angle
                        airborneS += dt;
                        Finalize(i, i.LoopOut, true);
                        return Event.Ended;
                    }
                    if (i.FrontGrounded)
                    {
                        if (!wasGrounded)
                        {
                            // Touchdown: freeze the scoring numbers here; the grounded timer confirms the end.
                            touchedDown = true;
                            TouchedDownThisStep = true;
                            touchdownRate = MathUtil.Min(lastAirRate, i.PitchRateDegS);
                            touchdownSpeed = i.SpeedMs;
                            minSpeedSinceTouchdown = i.SpeedMs;
                            touchdownDistance = i.DistanceM - liftDistance;
                            touchdownDuration = durationS;
                        }
                        wasGrounded = true;
                        groundedS += dt;
                        if (i.SpeedMs < minSpeedSinceTouchdown) minSpeedSinceTouchdown = i.SpeedMs;
                        if (i.LandingJudgePending) judgeWatched = true;
                        if (groundedS >= cfg.EndGroundedS && !i.LandingJudgePending)
                        {
                            Finalize(i, false, false);
                            return Event.Ended;
                        }
                        return Event.Updated;
                    }
                    // Airborne (again): a brief touch was a hop, keep going.
                    if (wasGrounded) { touchedDown = false; judgeWatched = false; groundedS = 0f; wasGrounded = false; }
                    Accumulate(i, dt);
                    airborneS += dt;
                    return Event.Updated;
            }
        }

        /// <summary>
        /// Closes a wheelie that is still going because the ride is over (caught, quit, restarted) and returns true when
        /// there was one: LastResult then holds it. A front wheel already back on the ground has landed and is judged by its
        /// touchdown rate (the fork's verdict would come too late); one still in the air never landed, so like a wheelie
        /// that ends in a crash it is recorded but pays nothing. A lift that had not counted yet is dropped.
        /// </summary>
        public bool EndNow()
        {
            TouchedDownThisStep = false;
            if (phase != Phase.Active)
            {
                phase = Phase.Idle;
                ClearAccumulators();
                return false;
            }
            judgeWatched = false;
            var i = new Input { DistanceM = lastDistance };
            Finalize(in i, false, !touchedDown);
            return true;
        }

        void Accumulate(in Input i, float dt)
        {
            durationS += dt;
            sumPitch += i.PitchDeg * dt;
            sumSpeed += i.SpeedMs * dt;
            sumBalance += i.BalanceAngleDeg * dt;
            lastAirRate = i.PitchRateDegS;
            if (i.PitchDeg > maxAngle) maxAngle = i.PitchDeg;
            if (i.PitchDeg > cfg.BalanceErrorMinPitchDeg)
            {
                sumErr += MathUtil.Abs(i.PitchDeg - i.BalanceAngleDeg) * dt;
                errTime += dt;
            }
        }

        /// <summary>The pitch-rate part of the landing quality: 1 at rest, CleanLandingQuality at the clean rate,
        /// SlamLandingQuality at the slam rate, and on down the same slope to 0.</summary>
        public float LandingRateQuality(float landingRateNoseDownDegS)
        {
            float rate = MathUtil.Max(0f, landingRateNoseDownDegS);
            float clean = MathUtil.Max(1f, cfg.LandingCleanRateDegS);
            float slam = MathUtil.Max(clean + 1f, cfg.LandingSlamRateDegS);
            if (rate <= clean) return 1f - (1f - CleanLandingQuality) * rate / clean;
            return MathUtil.Clamp01(CleanLandingQuality - (CleanLandingQuality - SlamLandingQuality) * (rate - clean) / (slam - clean));
        }

        /// <summary>Landing quality 0..1 from the nose-down rate at touchdown (deg/s) and the speed lost in the confirmation
        /// window (m/s, the stand-in for the fork bottoming).</summary>
        public float LandingQuality(float landingRateNoseDownDegS, float speedDeltaMs)
        {
            float rateTerm = LandingRateQuality(landingRateNoseDownDegS);
            float speedTerm = 1f - MathUtil.Clamp01(cfg.LandingSpeedDeltaWeight) * MathUtil.Clamp01(MathUtil.Max(0f, speedDeltaMs) / MathUtil.Max(0.01f, cfg.LandingSpeedDeltaScaleMs));
            return MathUtil.Clamp01(rateTerm * speedTerm);
        }

        /// <summary>Best landing quality a judged landing can have: a Hard one is at most CleanLandingQuality, a Slam at most SlamLandingQuality.</summary>
        public static float QualityCap(LandingQuality judged)
            => judged == Core.LandingQuality.Slam ? SlamLandingQuality : judged == Core.LandingQuality.Hard ? CleanLandingQuality : 1f;

        void Finalize(in Input i, bool loopedOut, bool crashed)
        {
            var r = new WheelieResult();
            bool landed = touchedDown && !crashed;
            float duration = landed ? touchdownDuration : durationS;
            r.DistanceM = MathUtil.Max(0f, landed ? touchdownDistance : i.DistanceM - liftDistance);
            r.DurationS = duration;
            r.MaxAngleDeg = maxAngle;
            if (durationS > 1e-6f)
            {
                r.AverageAngleDeg = sumPitch / durationS;
                r.AverageSpeedMs = sumSpeed / durationS;
                r.BalancePointDeg = sumBalance / durationS;
            }
            else r.BalancePointDeg = i.BalanceAngleDeg;
            r.AverageBalanceErrorDeg = errTime > 1e-6f ? sumErr / errTime : 0f;
            r.LoopedOut = loopedOut;
            r.Crashed = crashed && !loopedOut;
            if (landed)
            {
                r.LandingPitchRateDegS = MathUtil.Max(0f, -touchdownRate);
                float speedDelta = MathUtil.Max(0f, touchdownSpeed - minSpeedSinceTouchdown);
                r.LandingQuality = MathUtil.Min(LandingQuality(r.LandingPitchRateDegS, speedDelta), judgeWatched ? QualityCap(i.JudgedLanding) : 1f);
            }
            else
            {
                r.LandingPitchRateDegS = 0f;
                r.LandingQuality = 0f;
            }
            r.Reward = 0;
            lastResult = r;
            hasResult = true;
            phase = Phase.Idle;
            ClearAccumulators();
        }
    }
}

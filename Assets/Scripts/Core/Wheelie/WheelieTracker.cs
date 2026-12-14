namespace NoHesi.Core
{
    /// <summary>
    /// Pure state machine that turns per-step telemetry into wheelie events and a WheelieResult.
    /// Idle → Lifting (front wheel airborne) → Active (airborne longer than StartAirborneS with pitch above
    /// StartPitchDeg: Started) → ... (Updated each step) → Ended when the front has been back on the ground for
    /// EndGroundedS (a shorter touch is a hop and the wheelie continues), or at once on a loop-out or a crash.
    /// Short hops that never reach Active produce nothing. Distance and duration count from the moment the front
    /// lifted; the landing is measured at the first grounded step.
    /// </summary>
    public sealed class WheelieTracker
    {
        public struct Settings
        {
            /// <summary>The front must be airborne this long (s) before a wheelie counts.</summary>
            public float StartAirborneS;
            /// <summary>...and the pitch must exceed this (deg) at that moment.</summary>
            public float StartPitchDeg;
            /// <summary>The front must be back on the ground this long (s) for the wheelie to end.</summary>
            public float EndGroundedS;
            /// <summary>Balance error is only averaged while pitch exceeds this (deg).</summary>
            public float BalanceErrorMinPitchDeg;
            /// <summary>Nose-down rate at touchdown (deg/s) at which the landing quality reaches zero.</summary>
            public float LandingRateScaleDegS;
            /// <summary>Speed lost at touchdown (m/s) at which the speed term of the landing quality bottoms out.</summary>
            public float LandingSpeedDeltaScaleMs;
            /// <summary>How much of the landing quality the speed loss can remove (0..1).</summary>
            public float LandingSpeedDeltaWeight;

            public static Settings Default => new Settings
            {
                StartAirborneS = 0.15f,
                StartPitchDeg = 8f,
                EndGroundedS = 0.1f,
                BalanceErrorMinPitchDeg = 15f,
                LandingRateScaleDegS = 60f,
                LandingSpeedDeltaScaleMs = 5f,
                LandingSpeedDeltaWeight = 0.5f,
            };
        }

        public struct Input
        {
            public bool FrontGrounded;
            public float PitchDeg;
            public float PitchRateDegS;       // + nose up
            public float SpeedMs;
            public float DistanceM;           // odometer
            public float BalanceAngleDeg;     // current balance point for the rider position
            public bool LoopOut;              // the loop-out detector fired this step
            public bool Crashed;              // any other crash
        }

        public enum Event { None, Started, Updated, Ended }
        public enum Phase { Idle, Lifting, Active }

        /// <summary>Live numbers of the wheelie in progress (for the HUD).</summary>
        public struct Progress
        {
            public bool FrontUp;
            public bool Counted;              // past the start threshold
            public float AirborneS;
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
        float touchdownRate, touchdownSpeed, minSpeedSinceTouchdown;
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
        /// <summary>Pitch rate (deg/s, + nose up) at the last touchdown.</summary>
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
            touchdownRate = touchdownSpeed = minSpeedSinceTouchdown = 0f;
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
                    if (i.FrontGrounded || i.Crashed) return Event.None;
                    ClearAccumulators();
                    liftDistance = i.DistanceM;
                    wasGrounded = false;
                    phase = Phase.Lifting;
                    Accumulate(i, dt);
                    return Event.None;

                case Phase.Lifting:
                    if (i.Crashed || i.LoopOut) { phase = Phase.Idle; return Event.None; }   // a crash before the wheelie counted
                    if (i.FrontGrounded) { phase = Phase.Idle; return Event.None; }          // short hop: not a wheelie
                    Accumulate(i, dt);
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
                            touchdownRate = i.PitchRateDegS;
                            touchdownSpeed = i.SpeedMs;
                            minSpeedSinceTouchdown = i.SpeedMs;
                            touchdownDistance = i.DistanceM - liftDistance;
                            touchdownDuration = durationS;
                        }
                        wasGrounded = true;
                        groundedS += dt;
                        if (i.SpeedMs < minSpeedSinceTouchdown) minSpeedSinceTouchdown = i.SpeedMs;
                        if (groundedS >= cfg.EndGroundedS)
                        {
                            Finalize(i, false, false);
                            return Event.Ended;
                        }
                        return Event.Updated;
                    }
                    // Airborne (again): a brief touch was a hop, keep going.
                    if (wasGrounded) { touchedDown = false; groundedS = 0f; wasGrounded = false; }
                    Accumulate(i, dt);
                    return Event.Updated;
            }
        }

        void Accumulate(in Input i, float dt)
        {
            airborneS += dt;
            durationS += dt;
            sumPitch += i.PitchDeg * dt;
            sumSpeed += i.SpeedMs * dt;
            sumBalance += i.BalanceAngleDeg * dt;
            if (i.PitchDeg > maxAngle) maxAngle = i.PitchDeg;
            if (i.PitchDeg > cfg.BalanceErrorMinPitchDeg)
            {
                sumErr += MathUtil.Abs(i.PitchDeg - i.BalanceAngleDeg) * dt;
                errTime += dt;
            }
        }

        public float LandingQuality(float landingRateNoseDownDegS, float speedDeltaMs)
        {
            float rateTerm = MathUtil.Clamp01(1f - MathUtil.Max(0f, landingRateNoseDownDegS) / MathUtil.Max(1f, cfg.LandingRateScaleDegS));
            float speedTerm = 1f - MathUtil.Clamp01(cfg.LandingSpeedDeltaWeight) * MathUtil.Clamp01(MathUtil.Max(0f, speedDeltaMs) / MathUtil.Max(0.01f, cfg.LandingSpeedDeltaScaleMs));
            return MathUtil.Clamp01(rateTerm * speedTerm);
        }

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
            if (landed)
            {
                r.LandingPitchRateDegS = MathUtil.Max(0f, -touchdownRate);
                float speedDelta = MathUtil.Max(0f, touchdownSpeed - minSpeedSinceTouchdown);
                r.LandingQuality = LandingQuality(r.LandingPitchRateDegS, speedDelta);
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

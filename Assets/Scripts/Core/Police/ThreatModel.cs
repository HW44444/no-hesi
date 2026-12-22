using System;

namespace NoHesi.Core.Police
{
    /// <summary>Pursuit intensity tiers derived from the threat meter.</summary>
    public enum PursuitTier
    {
        /// <summary>No police pressure.</summary>
        None = 0,
        /// <summary>Distant sirens in the mix, amber speedometer.</summary>
        SirensDistant = 1,
        /// <summary>One patrol car behind the rider.</summary>
        PatrolBehind = 2,
        /// <summary>Several cars, strobes at the screen edge.</summary>
        MultipleCars = 3,
    }

    /// <summary>
    /// Tunables of the threat meter (design §10.3). All SI. The field defaults are the shipped values: the Runtime's
    /// ThreatTuning starts from them. The proximity and time-pressure terms are optional extensions and ship off.
    /// </summary>
    [Serializable]
    public sealed class ThreatSettings
    {
        /// <summary>Meter rise per second at one unit of deficit (design k_rise = 1/8).</summary>
        public float RiseRatePerS = 1f / 8f;
        /// <summary>Meter fall per second while at or above the minimum (design k_fall = 1/4).</summary>
        public float FallRatePerS = 1f / 4f;
        /// <summary>Deficit that counts as one unit (design: 40 km/h).</summary>
        public float DeficitScaleMs = 40f / 3.6f;
        /// <summary>Clamp of the deficit term (design: 1.5 units).</summary>
        public float DeficitClampMax = 1.5f;
        /// <summary>A pursuer this close (m) contributes the full proximity threat.</summary>
        public float ProximityNearM = 10f;
        /// <summary>A pursuer this far (m) or further contributes nothing.</summary>
        public float ProximityFarM = 150f;
        /// <summary>Weight of the proximity term in the meter (0 disables pursuit feedback).</summary>
        public float ProximityWeight = 0f;
        /// <summary>The proximity term counts in full while the deficit meter is at or above this and fades to nothing as it decays, so pursuers let a rider go once they are back above the minimum.</summary>
        public float ProximityGateThreat = 0.45f;
        /// <summary>Baseline pressure that creeps in with run time, at most this much.</summary>
        public float TimePressureMax = 0f;
        /// <summary>Time constant of the baseline pressure (s).</summary>
        public float TimePressureTauS = 600f;
        /// <summary>Threat at which tier 1 (distant sirens) begins.</summary>
        public float Tier1Threshold = 0.15f;
        /// <summary>Threat at which tier 2 (patrol car behind) begins.</summary>
        public float Tier2Threshold = 0.45f;
        /// <summary>Threat at which tier 3 (multiple cars) begins.</summary>
        public float Tier3Threshold = 0.75f;
        /// <summary>Tiers drop only once the threat is this far below their threshold.</summary>
        public float TierHysteresis = 0.05f;
        /// <summary>Pursuers requested at tier 2.</summary>
        public int PursuersAtTier2 = 1;
        /// <summary>Pursuers requested at tier 3.</summary>
        public int PursuersAtTier3 = 3;

        public ThreatSettings Clone() => (ThreatSettings)MemberwiseClone();
    }

    /// <summary>
    /// The police threat meter 0..1 (design §10.3): rises with the minimum-speed deficit, decays while
    /// fast and jumps to 1 on a crash or once the rider is caught. Optionally pursuers closing in hold it up
    /// and it creeps up slowly with run time.
    /// Outputs a hysteretic pursuit tier and the number of pursuers the police system should field.
    /// </summary>
    public sealed class ThreatModel
    {
        readonly ThreatSettings s;
        float deficitThreat;
        float proximityThreat;
        float timeThreat;
        bool crashed, caught;
        int tier;

        public ThreatModel() : this(new ThreatSettings()) { }
        public ThreatModel(ThreatSettings settings) { s = settings ?? new ThreatSettings(); Reset(); }

        public ThreatSettings Settings => s;
        /// <summary>Combined threat 0..1.</summary>
        public float Threat { get; private set; }
        /// <summary>The integrated speed-deficit component alone.</summary>
        public float DeficitThreat => deficitThreat;
        public float ProximityThreat => proximityThreat;
        public float TimeThreat => timeThreat;
        public bool HasCrashed => crashed;
        /// <summary>True once the run is decided, by a crash or a catch: the meter stays at 1.</summary>
        public bool IsPinned => crashed || caught;
        public PursuitTier Tier => (PursuitTier)tier;
        public int TierIndex => tier;
        /// <summary>True while the last step saw the rider below an enforced minimum.</summary>
        public bool BelowMinimum { get; private set; }

        public void Reset()
        {
            deficitThreat = 0f; proximityThreat = 0f; timeThreat = 0f;
            crashed = false; caught = false; tier = 0; Threat = 0f; BelowMinimum = false;
        }

        /// <summary>A crash pins the meter at 1 until the next reset.</summary>
        public void NotifyCrashed() { crashed = true; Threat = 1f; tier = 3; }

        /// <summary>The rider is caught: the meter stays at 1 through the CAUGHT overlay (design §10.4), whatever the rider does.</summary>
        public void NotifyCaught() { caught = true; Threat = 1f; tier = 3; }

        /// <summary>Proximity term for the nearest pursuer gap (m): 1 at or inside the near distance, 0 at the far distance.</summary>
        public float ProximityFor(float nearestGapM)
        {
            if (nearestGapM < 0f || float.IsInfinity(nearestGapM) || float.IsNaN(nearestGapM)) return 0f;
            return 1f - MathUtil.InverseLerp(s.ProximityNearM, s.ProximityFarM, nearestGapM);
        }

        /// <summary>Reports the pursuit state for the next step. Pass a negative or infinite gap when nobody is pursuing.</summary>
        public void SetPursuit(float nearestGapM, int pursuerCount)
        {
            proximityThreat = pursuerCount > 0 ? ProximityFor(nearestGapM) : 0f;
        }

        /// <summary>0..1 share of the proximity term admitted for a deficit meter value.</summary>
        public float ProximityGate(float deficitMeter)
        {
            if (s.ProximityGateThreat <= 0f) return 1f;
            return MathUtil.Clamp01(deficitMeter / s.ProximityGateThreat);
        }

        /// <summary>Baseline pressure at a run time.</summary>
        public float TimePressure(float elapsedS)
        {
            if (s.TimePressureMax <= 0f || s.TimePressureTauS <= 0f) return 0f;
            return s.TimePressureMax * (1f - MathUtil.Exp(-MathUtil.Max(0f, elapsedS) / s.TimePressureTauS));
        }

        /// <summary>Rate of change of the deficit component for a speed/minimum pair (per second).</summary>
        public float DeficitRate(float speedMs, float minSpeedMs, bool enforced)
        {
            if (!enforced || speedMs >= minSpeedMs) return -s.FallRatePerS;
            float units = (minSpeedMs - speedMs) / MathUtil.Max(0.01f, s.DeficitScaleMs);
            return s.RiseRatePerS * MathUtil.Clamp(units, 0f, s.DeficitClampMax);
        }

        /// <summary>Tier for a threat value given the current tier (hysteresis on the way down).</summary>
        public int TierFor(float threat, int currentTier)
        {
            int up = 0;
            if (threat >= s.Tier1Threshold) up = 1;
            if (threat >= s.Tier2Threshold) up = 2;
            if (threat >= s.Tier3Threshold) up = 3;
            if (up >= currentTier) return up;
            // Dropping: only release a tier once the threat is below its threshold minus the hysteresis.
            int t = currentTier;
            while (t > up)
            {
                float threshold = t == 3 ? s.Tier3Threshold : (t == 2 ? s.Tier2Threshold : s.Tier1Threshold);
                if (threat < threshold - s.TierHysteresis) t--; else break;
            }
            return t;
        }

        /// <summary>Pursuers the police should field at a tier.</summary>
        public int DesiredPursuers(PursuitTier t)
        {
            switch (t)
            {
                case PursuitTier.PatrolBehind: return Math.Max(0, s.PursuersAtTier2);
                case PursuitTier.MultipleCars: return Math.Max(0, s.PursuersAtTier3);
                default: return 0;
            }
        }

        public int DesiredPursuers() => DesiredPursuers(Tier);

        /// <summary>Advances the meter one step with the rider's speed against the enforced minimum.</summary>
        public float Step(float dt, float speedMs, float minSpeedMs, bool enforced, float elapsedS)
        {
            if (dt < 0f) dt = 0f;
            BelowMinimum = enforced && speedMs < minSpeedMs;
            if (IsPinned)
            {
                Threat = 1f; tier = 3;
                return Threat;
            }
            deficitThreat = MathUtil.Clamp01(deficitThreat + DeficitRate(speedMs, minSpeedMs, enforced) * dt);
            timeThreat = TimePressure(elapsedS);
            float core = MathUtil.Max(deficitThreat, proximityThreat * MathUtil.Clamp01(s.ProximityWeight) * ProximityGate(deficitThreat));
            Threat = MathUtil.Clamp01(core + timeThreat);
            tier = TierFor(Threat, tier);
            return Threat;
        }
    }
}

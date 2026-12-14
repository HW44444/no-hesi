namespace NoHesi.Core.UI
{
    /// <summary>Everything the HUD police widget needs for one frame.</summary>
    public struct PoliceWarningState
    {
        public bool Visible;          // widget shown at all
        public bool ShowTag;          // "POLICE" label (threat > tagAbove)
        public bool ShowSpeedUp;      // "SPEED UP" prompt (below the minimum)
        public bool DigitsAmber;      // speedometer digits amber (below minimum while enforced)
        public float ThreatBar;       // 0..1 meter fill
        public float BorderAlpha;     // pulsing border opacity 0..1
        public bool StrobeActive;     // red/blue strobing (threat > strobeAbove)
        public bool StrobeBlue;       // which colour the strobe shows this frame
        public float Pulse01;         // 0..1 slow pulse used for the SPEED UP text
    }

    /// <summary>Police warning presentation rules (design §10.4). Pure function of threat, speed state and time.</summary>
    public static class PoliceWarningModel
    {
        public const float DefaultTagAbove = 0.4f;
        public const float DefaultStrobeAbove = 0.7f;

        public static PoliceWarningState Evaluate(float threat, bool belowMinimum, bool minimumEnforced, float timeS,
            float tagAbove = DefaultTagAbove, float strobeAbove = DefaultStrobeAbove, float pulseHz = 1.5f, float strobeHz = 4f)
        {
            threat = MathUtil.Clamp01(float.IsNaN(threat) ? 0f : threat);
            bool slow = belowMinimum && minimumEnforced;
            var s = new PoliceWarningState();
            s.ThreatBar = threat;
            s.DigitsAmber = slow;
            s.ShowSpeedUp = slow;
            s.ShowTag = threat > tagAbove;
            s.Visible = threat > 0.001f || slow;
            float pulsePhase = timeS * pulseHz;
            pulsePhase -= MathUtil.Floor(pulsePhase);
            s.Pulse01 = 0.5f + 0.5f * MathUtil.Sin(pulsePhase * MathUtil.TwoPi);
            s.StrobeActive = threat > strobeAbove;
            float strobePhase = timeS * strobeHz;
            s.StrobeBlue = (strobePhase - MathUtil.Floor(strobePhase)) >= 0.5f;
            if (s.Visible)
            {
                float baseAlpha = MathUtil.Lerp(0.15f, 0.75f, threat);
                s.BorderAlpha = s.StrobeActive ? MathUtil.Lerp(0.35f, 0.9f, s.StrobeBlue ? 1f : 0f) : baseAlpha * (0.6f + 0.4f * s.Pulse01);
            }
            return s;
        }
    }
}

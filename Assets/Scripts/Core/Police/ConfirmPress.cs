namespace NoHesi.Core.Police
{
    /// <summary>
    /// A button whose action would throw something away: the first press only arms it, a second one within the window
    /// confirms. A press that comes too late arms it afresh.
    /// </summary>
    public sealed class ConfirmPress
    {
        float armedUntilS = float.NegativeInfinity;

        public bool IsArmed(float nowS) => nowS <= armedUntilS;

        /// <summary>Registers a press; true when it confirms the one before it. A window of 0 or less confirms at once.</summary>
        public bool Press(float nowS, float windowS)
        {
            if (windowS <= 0f || IsArmed(nowS)) { Reset(); return true; }
            armedUntilS = nowS + windowS;
            return false;
        }

        public void Reset() { armedUntilS = float.NegativeInfinity; }
    }
}

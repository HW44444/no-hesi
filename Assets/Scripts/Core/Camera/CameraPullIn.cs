namespace NoHesi.Core
{
    /// <summary>
    /// How far a camera on a boom is pulled in front of an obstacle: pulling in is instant (the camera may never be
    /// inside something), letting out again is smoothed so a passing truck does not make the view bounce.
    /// </summary>
    public struct CameraPullIn
    {
        float pull;

        /// <summary>Metres the camera currently sits closer to its pivot than it wants to.</summary>
        public float PullM => pull;

        public void Reset() { pull = 0f; }

        /// <summary>
        /// Distance from the pivot to put the camera at. 'desired' is the wanted distance, 'clear' how much of it is
        /// free of obstacles; 'releaseLambda' the letting-out rate (1/s) and 'minDistance' the closest the camera may
        /// be pushed (never further out than 'desired').
        /// </summary>
        public float Step(float desired, float clear, float releaseLambda, float minDistance, float dt)
        {
            float target = MathUtil.Clamp(desired - clear, 0f, MathUtil.Max(0f, desired));
            pull = target > pull ? target : MathUtil.Damp(pull, target, releaseLambda, MathUtil.Max(0f, dt));
            return MathUtil.Min(desired, MathUtil.Max(minDistance, desired - pull));
        }
    }
}

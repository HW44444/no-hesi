namespace NoHesi.Core.UI
{
    /// <summary>
    /// Money tick-up animation: the displayed value chases the target at a rate proportional to the
    /// remaining difference (never slower than a minimum rate) and always lands exactly on the target.
    /// Deterministic, allocation-free; the HUD only rebuilds the string when <see cref="Step"/> returns true.
    /// </summary>
    public sealed class CountUpAnimator
    {
        float carry;

        /// <summary>Fraction of the remaining difference closed per second (4 = ~98 % in one second).</summary>
        public float FractionPerSecond = 4f;
        /// <summary>Lowest counting rate in units per second so small deltas still visibly tick.</summary>
        public float MinUnitsPerSecond = 60f;
        /// <summary>Differences above this snap instantly (scene transitions, loaded saves).</summary>
        public long SnapAbove = 10_000_000L;

        public long Target { get; private set; }
        public long Displayed { get; private set; }
        public bool IsAnimating => Displayed != Target;

        public void SetTarget(long target)
        {
            Target = target;
            if (System.Math.Abs(target - Displayed) > SnapAbove) { Displayed = target; carry = 0f; }
        }

        public void Snap(long value) { Target = value; Displayed = value; carry = 0f; }

        /// <summary>Advances the animation; returns true when the displayed value changed.</summary>
        public bool Step(float dt)
        {
            long delta = Target - Displayed;
            if (delta == 0L) { carry = 0f; return false; }
            if (dt <= 0f) return false;
            float magnitude = System.Math.Abs((float)delta);
            float rate = MathUtil.Max(MathUtil.Max(0f, MinUnitsPerSecond), magnitude * MathUtil.Max(0f, FractionPerSecond));
            carry += rate * dt;
            long move = (long)carry;
            if (move <= 0L) return false;
            carry -= move;
            if (move > System.Math.Abs(delta)) move = System.Math.Abs(delta);
            Displayed += delta > 0 ? move : -move;
            if (Displayed == Target) carry = 0f;
            return true;
        }
    }
}

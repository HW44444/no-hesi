namespace NoHesi.Core
{
    /// <summary>
    /// What a wheelie pays the rider: the money of <see cref="Economy.PriceWheelie"/> (design §7.9; the formula and its
    /// numbers live there and nowhere else) times the wheelie assist's payout scale (§7.8), the one factor only the wheelie
    /// system knows. Without an economy of its own it asks <see cref="Economy.Default"/> on every call, so the values tuned
    /// on the SaveSystem price the toast, the live estimate and the run summary alike.
    /// </summary>
    public sealed class WheelieScorer
    {
        /// <summary>Share of the money paid for a wheelie ridden with the assist on (design §7.8).</summary>
        public const float DefaultAssistPayoutScale = 0.6f;

        readonly Economy economy;

        /// <summary>'economy' null = whatever <see cref="Economy.Default"/> is at the moment of pricing.</summary>
        public WheelieScorer(float assistPayoutScale = DefaultAssistPayoutScale, Economy economy = null)
        {
            AssistPayoutScale = assistPayoutScale;
            this.economy = economy;
        }

        /// <summary>Payout multiplier of a wheelie ridden with the assist on.</summary>
        public float AssistPayoutScale { get; set; }

        /// <summary>The economy that prices the wheelies.</summary>
        public Economy Prices => economy ?? Economy.Default;

        /// <summary>A landed wheelie whose touchdown was a slam. Loop-outs and crashes were never landed and are not slams.</summary>
        public bool IsSlam(in WheelieResult r) => Prices.IsSlam(in r);

        public WheelieBreakdown Score(in WheelieResult r, bool assistOn = false) => Prices.PriceWheelie(in r, assistOn ? AssistPayoutScale : 1f);

        public long Reward(in WheelieResult r, bool assistOn = false) => Score(in r, assistOn).Total;
    }
}

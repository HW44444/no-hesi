namespace NoHesi.Core
{
    /// <summary>
    /// Which gamepad the player is holding, from the state counters of the pads: the one whose state changed last. The
    /// legacy Input Manager does not say which pad an input came from, and a second pad lying on the desk must not
    /// rattle; nor should one that is plugged in while the player rides on the keyboard, so nobody is active until a
    /// pad has been touched.
    /// </summary>
    public sealed class PadActivity
    {
        public const int MaxPads = 4;

        readonly uint[] counter = new uint[MaxPads];
        readonly bool[] connected = new bool[MaxPads];

        /// <summary>Index of the pad in use, -1 = none.</summary>
        public int ActivePad { get; private set; } = -1;

        public bool IsConnected(int pad) => pad >= 0 && pad < MaxPads && connected[pad];

        /// <summary>One poll of a pad: whether it answers, and its state counter (changes with every change of its controls).</summary>
        public void Report(int pad, bool isConnected, uint stateCounter)
        {
            if (pad < 0 || pad >= MaxPads) return;
            if (!isConnected)
            {
                connected[pad] = false;
                if (ActivePad == pad) ActivePad = -1;
                return;
            }
            bool touched = connected[pad] && counter[pad] != stateCounter;      // the first answer is only the baseline
            connected[pad] = true;
            counter[pad] = stateCounter;
            if (touched) ActivePad = pad;
        }

        /// <summary>Motor value 0..1 as the 16-bit word the pads take (NaN reads as off).</summary>
        public static ushort MotorWord(float value01) => value01 > 0f ? (ushort)MathUtil.Round(MathUtil.Clamp01(value01) * 65535f) : (ushort)0;
    }
}

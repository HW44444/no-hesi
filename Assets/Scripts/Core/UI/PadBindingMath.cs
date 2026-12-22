namespace NoHesi.Core.UI
{
    /// <summary>
    /// Decides whether two gamepad bindings (the save texts of <see cref="BindingText"/>: "button:N",
    /// "axis:[-]Name") are the same physical control, so the rebinding screen can swap them instead of letting one
    /// button drive two actions. Pure string logic.
    /// </summary>
    public static class PadBindingMath
    {
        /// <summary>True for the actions that use both directions of their axis; every other action uses one.</summary>
        public static bool UsesWholeAxis(string action) => action == "Steer" || action == "Weight";

        /// <summary>
        /// True when both bindings are the same button, or the same axis with overlapping directions: d-pad up and
        /// d-pad down share an axis without clashing, a stick axis used in both directions clashes with either half.
        /// </summary>
        public static bool Clash(string actionA, string textA, string actionB, string textB)
        {
            if (BindingText.TryParseButton(textA, out int buttonA))
                return BindingText.TryParseButton(textB, out int buttonB) && buttonA == buttonB;
            if (!BindingText.TryParseAxis(textA, out string axisA) || !BindingText.TryParseAxis(textB, out string axisB)) return false;
            string plainA = Physical(axisA, out bool negativeA), plainB = Physical(axisB, out bool negativeB);
            if (plainA != plainB) return false;
            return UsesWholeAxis(actionA) || UsesWholeAxis(actionB) || negativeA == negativeB;
        }

        /// <summary>
        /// The generic axis behind a signed axis name. The Input Manager's named defaults are aliases of generic
        /// ones (right trigger = JoyAxis10, left trigger = JoyAxis9, rider weight = JoyAxis2 inverted), while a
        /// capture always reports the generic name.
        /// </summary>
        static string Physical(string signedAxis, out bool negative)
        {
            negative = BindingText.IsInverted(signedAxis);
            string plain = BindingText.StripSign(signedAxis);
            switch (plain)
            {
                case InputAxes.Throttle: return BindingText.GenericAxisStem + "10";
                case InputAxes.FrontBrake: return BindingText.GenericAxisStem + "9";
                case InputAxes.RiderWeight: negative = !negative; return BindingText.GenericAxisStem + "2";
                default: return plain;
            }
        }
    }
}

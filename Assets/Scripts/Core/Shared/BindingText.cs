namespace NoHesi.Core
{
    /// <summary>
    /// Text form of a rebound control as stored in the save (design §12.6): keyboard keys by name ("w",
    /// "space", "up"), gamepad buttons as "button:N" and gamepad axes as "axis:Name" where a leading '-'
    /// inverts the axis and a bare number N means the Input Manager's generic "JoyAxisN" entry. Pure string
    /// logic so it is tested without Unity; the Runtime InputBindings maps the names onto KeyCodes.
    /// </summary>
    public static class BindingText
    {
        public const string ButtonPrefix = "button:";
        public const string AxisPrefix = "axis:";
        /// <summary>Name stem of the generic joystick axes in ProjectSettings/InputManager.asset (JoyAxis1..JoyAxis10).</summary>
        public const string GenericAxisStem = "JoyAxis";
        /// <summary>Number of generic joystick axes defined in the Input Manager.</summary>
        public const int GenericAxisCount = 10;

        public static string FormatButton(int button) => ButtonPrefix + (button < 0 ? 0 : button);

        /// <summary>"axis:Name" or "axis:-Name"; the name is an Input Manager axis name.</summary>
        public static string FormatAxis(string axisName, bool inverted)
        {
            if (string.IsNullOrEmpty(axisName)) return "";
            return AxisPrefix + (inverted ? "-" : "") + StripSign(axisName);
        }

        /// <summary>Signed axis name as the input layer reads it: "Name" or "-Name" (inverted).</summary>
        public static string SignedAxis(string axisName, bool inverted)
        {
            if (string.IsNullOrEmpty(axisName)) return "";
            return (inverted ? "-" : "") + StripSign(axisName);
        }

        /// <summary>True when the signed axis name carries the inversion prefix.</summary>
        public static bool IsInverted(string signedAxis) => !string.IsNullOrEmpty(signedAxis) && signedAxis[0] == '-';

        /// <summary>Axis name without the inversion prefix.</summary>
        public static string StripSign(string signedAxis)
        {
            if (string.IsNullOrEmpty(signedAxis)) return "";
            return signedAxis[0] == '-' || signedAxis[0] == '+' ? signedAxis.Substring(1) : signedAxis;
        }

        /// <summary>Parses "button:N". Returns false for anything else (including negative or non-numeric N).</summary>
        public static bool TryParseButton(string text, out int button)
        {
            button = 0;
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.Trim();
            if (!StartsWithIgnoreCase(t, ButtonPrefix)) return false;
            return TryParseNonNegative(t.Substring(ButtonPrefix.Length), out button);
        }

        /// <summary>
        /// Parses "axis:Name", "axis:-Name" or "axis:N" into the signed Input Manager axis name ("JoyThrottle",
        /// "-JoyAxis5"). A bare number N in 1..GenericAxisCount maps to the generic axis "JoyAxisN".
        /// </summary>
        public static bool TryParseAxis(string text, out string signedAxis)
        {
            signedAxis = "";
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.Trim();
            if (!StartsWithIgnoreCase(t, AxisPrefix)) return false;
            string rest = t.Substring(AxisPrefix.Length).Trim();
            bool inverted = false;
            if (rest.Length > 0 && (rest[0] == '-' || rest[0] == '+')) { inverted = rest[0] == '-'; rest = rest.Substring(1).Trim(); }
            if (rest.Length == 0) return false;
            if (TryParseNonNegative(rest, out int number))
            {
                if (number < 1 || number > GenericAxisCount) return false;
                rest = GenericAxisStem + number;
            }
            signedAxis = (inverted ? "-" : "") + rest;
            return true;
        }

        /// <summary>
        /// Canonical key name for a stored keyboard binding: trims, and expands the design document's short
        /// spellings ("up", "down", "left", "right", "esc", "ctrl", "shift", "enter", digits) to the names of
        /// Unity's KeyCode enum. Other names pass through for a case-insensitive enum parse.
        /// </summary>
        public static string NormalizeKeyName(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string t = text.Trim();
            if (t.Length == 0) return "";
            if (t.Length == 1 && t[0] >= '0' && t[0] <= '9') return "Alpha" + t;
            switch (t.ToLowerInvariant())
            {
                case "up": return "UpArrow";
                case "down": return "DownArrow";
                case "left": return "LeftArrow";
                case "right": return "RightArrow";
                case "esc": return "Escape";
                case "enter": return "Return";
                case "ctrl": case "control": case "lctrl": return "LeftControl";
                case "rctrl": return "RightControl";
                case "shift": case "lshift": return "LeftShift";
                case "rshift": return "RightShift";
                case "alt": case "lalt": return "LeftAlt";
                case "ralt": return "RightAlt";
                case "del": return "Delete";
                case "ins": return "Insert";
                case "pgup": return "PageUp";
                case "pgdn": case "pgdown": return "PageDown";
                default: return t;
            }
        }

        static bool StartsWithIgnoreCase(string s, string prefix)
        {
            if (s.Length < prefix.Length) return false;
            for (int i = 0; i < prefix.Length; i++)
            {
                char a = s[i], b = prefix[i];
                if (a >= 'A' && a <= 'Z') a = (char)(a + 32);
                if (a != b) return false;
            }
            return true;
        }

        static bool TryParseNonNegative(string s, out int value)
        {
            value = 0;
            if (string.IsNullOrEmpty(s) || s.Length > 6) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c < '0' || c > '9') return false;
                value = value * 10 + (c - '0');
            }
            return true;
        }
    }
}

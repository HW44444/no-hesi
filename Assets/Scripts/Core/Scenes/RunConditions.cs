namespace NoHesi.Core.Scenes
{
    /// <summary>
    /// Start conditions of a run (design.md §2.2): "Career" rolls the time of day and the weather with weights,
    /// "Free ride" lets the player pick either of them. The choice is stored in GameSettingsData as an index into the
    /// runtime enums (TimeOfDayPreset: Day, Sunset, Night, Sunrise; WeatherKind: Clear, Overcast, Rain) or
    /// <see cref="Random"/>; the Garage screen cycles it with <see cref="Next"/> and the gameplay bootstrap turns it
    /// into the run's conditions with <see cref="Resolve"/>.
    /// </summary>
    public static class RunConditions
    {
        /// <summary>Stored value meaning "roll it" (Career).</summary>
        public const int Random = -1;
        /// <summary>Number of time-of-day presets (TimeOfDayPreset).</summary>
        public const int TimeOfDayCount = 4;
        /// <summary>Number of weather kinds (WeatherKind).</summary>
        public const int WeatherCount = 3;

        const string RandomLabel = "Random";
        static readonly string[] timeOfDayNames = { "Day", "Sunset", "Night", "Sunrise" };
        static readonly string[] weatherNames = { "Clear", "Overcast", "Rain" };

        /// <summary>True when the stored value names one of <paramref name="count"/> options (anything else means random).</summary>
        public static bool IsChosen(int choice, int count) => choice >= 0 && choice < count;

        /// <summary>The stored value with everything out of range folded to <see cref="Random"/> (a save from a build with more options).</summary>
        public static int Sanitise(int choice, int count) => IsChosen(choice, count) ? choice : Random;

        /// <summary>The next option when the player presses the button: Random, then each option in order, then Random again.</summary>
        public static int Next(int choice, int count)
        {
            choice = Sanitise(choice, count);
            return choice + 1 < count ? choice + 1 : Random;
        }

        /// <summary>The option a run uses: the player's choice, or the rolled one (clamped into range) when nothing is chosen.</summary>
        public static int Resolve(int choice, int count, int rolled)
        {
            if (count < 1) return 0;
            return IsChosen(choice, count) ? choice : MathUtil.Clamp(rolled, 0, count - 1);
        }

        /// <summary>Button text for the time-of-day choice.</summary>
        public static string TimeOfDayLabel(int choice) => IsChosen(choice, TimeOfDayCount) ? timeOfDayNames[choice] : RandomLabel;

        /// <summary>Button text for the weather choice.</summary>
        public static string WeatherLabel(int choice) => IsChosen(choice, WeatherCount) ? weatherNames[choice] : RandomLabel;

        /// <summary>True when the player picked at least one condition (a free ride rather than a career roll).</summary>
        public static bool IsFreeRide(GameSettingsData settings)
            => settings != null && (IsChosen(settings.startTimeOfDay, TimeOfDayCount) || IsChosen(settings.startWeather, WeatherCount));
    }
}

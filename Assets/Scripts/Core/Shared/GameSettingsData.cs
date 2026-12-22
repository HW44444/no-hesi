using System;
using System.Collections.Generic;

namespace NoHesi.Core
{
    public enum CameraMode { ThirdPerson, FirstPerson }
    /// <summary>Quality preset (design §15). Ultra was appended after High so stored numeric values stay valid.</summary>
    public enum GraphicsTier { Low, Medium, High, Ultra }
    /// <summary>Rain particle quality: follow the quality preset, or pin a tier of its own (design §13.2 "rain quality").</summary>
    public enum RainQuality { MatchPreset, Low, Medium, High, Ultra }

    /// <summary>
    /// One rebound control: the logical action name (see the Runtime InputBindings action table) and the
    /// bound control as text ("w", "space", "button:4", "axis:JoyThrottle", "axis:-JoyAxis5"). Plain fields so
    /// JsonUtility and the hand-written SaveSerializer can both carry it.
    /// </summary>
    [Serializable]
    public sealed class BindingOverride
    {
        public string action = "";
        public string value = "";
    }

    /// <summary>Player preferences; persisted inside SaveData.</summary>
    [Serializable]
    public sealed class GameSettingsData
    {
        public SpeedUnit speedUnit = SpeedUnit.Kmh;
        public CameraMode cameraMode = CameraMode.ThirdPerson;
        public GraphicsTier graphicsTier = GraphicsTier.Medium;
        public float masterVolume = 0.8f;
        public float engineVolume = 0.9f;
        public float musicVolume = 0.5f;
        public float steerSensitivity = 1f;
        public bool wheelieAssist = false;
        public bool invertRiderWeight = false;
        public bool motionBlur = true;
        public bool showMinimap = true;
        public bool vsync = true;
        public int targetFrameRate = 60;
        /// <summary>"Chill" option (design §11): difficulty scaled by 0.6 and money halved. Read by the RunDirector at scene start.</summary>
        public bool chill = false;

        // ---- Appended for design §3.3 / §12.6 / §13.2 (assists, mix channels, display, bindings) ----
        /// <summary>Automatic gearbox assist (design §3.3). Off = manual: ShiftUp / ShiftDown only.</summary>
        public bool autoGearbox = true;
        /// <summary>ABS assist (design §3.3; on by default).</summary>
        public bool abs = true;
        /// <summary>Stability assist (design §3.3): +25 % self-righting, lean limited to 50°.</summary>
        public bool stabilityAssist = false;
        /// <summary>Traction control switch (design §12.4). Only acts on a bike whose ECU provides TC (tier 3).</summary>
        public bool tractionControl = true;
        /// <summary>Environment bed (wind, rain, thunder, rolling noise, traffic) volume 0..1 (design §14 mix).</summary>
        public float environmentVolume = 1f;
        /// <summary>Effects (tyre slip, impacts, whooshes, horns, sirens) volume 0..1.</summary>
        public float effectsVolume = 1f;
        /// <summary>UI blips volume 0..1.</summary>
        public float uiVolume = 1f;
        /// <summary>Rain particle quality; MatchPreset follows <see cref="graphicsTier"/>.</summary>
        public RainQuality rainQuality = RainQuality.MatchPreset;
        /// <summary>Window / screen resolution; 0 × 0 = the display's native resolution.</summary>
        public int resolutionWidth = 0;
        public int resolutionHeight = 0;
        public bool fullscreen = true;
        /// <summary>Keyboard rebinds (action → key name); actions that are absent keep the InputBindings defaults.</summary>
        public List<BindingOverride> bindings = new List<BindingOverride>();
        /// <summary>Gamepad rebinds (action → "button:N" or "axis:Name", a leading '-' on the axis name inverts it).</summary>
        public List<BindingOverride> gamepadBindings = new List<BindingOverride>();

        // ---- Appended for design §2.2 ("Free ride" start conditions; see Core RunConditions) ----
        /// <summary>Starting time of day of the next run: -1 = rolled with weights (Career), else the TimeOfDayPreset index (Day, Sunset, Night, Sunrise).</summary>
        public int startTimeOfDay = -1;
        /// <summary>Starting weather of the next run: -1 = rolled with weights (Career), else the WeatherKind index (Clear, Overcast, Rain).</summary>
        public int startWeather = -1;

        // ---- Appended for design §3.2 (rumble), §6.3 (Expert steering) and §13.1 (Minimal HUD) ----
        /// <summary>Expert steering (design §6.3): above walking pace the bar input is the push on the bar, so the player countersteers.</summary>
        public bool expertSteering = false;
        /// <summary>Gamepad rumble intensity 0..1 (0 = off).</summary>
        public float rumbleIntensity = 0.7f;
        /// <summary>Minimal HUD: only the speed, the police warning and the wheelie arc.</summary>
        public bool minimalHud = false;

        /// <summary>The tier that sizes the rain particle budget: the pinned rain quality, or the quality preset.</summary>
        public GraphicsTier EffectiveRainTier
        {
            get
            {
                switch (rainQuality)
                {
                    case RainQuality.Low: return GraphicsTier.Low;
                    case RainQuality.Medium: return GraphicsTier.Medium;
                    case RainQuality.High: return GraphicsTier.High;
                    case RainQuality.Ultra: return GraphicsTier.Ultra;
                    default: return graphicsTier;
                }
            }
        }

        /// <summary>Bound control text for an action in a binding list, or null when the action keeps its default.</summary>
        public static string GetBinding(List<BindingOverride> list, string action)
        {
            if (list == null || string.IsNullOrEmpty(action)) return null;
            for (int i = 0; i < list.Count; i++)
            {
                var b = list[i];
                if (b != null && b.action == action) return b.value;
            }
            return null;
        }

        /// <summary>Stores (or replaces) one binding. An empty value removes the override so the default applies again.</summary>
        public static void SetBinding(List<BindingOverride> list, string action, string value)
        {
            if (list == null || string.IsNullOrEmpty(action)) return;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var b = list[i];
                if (b == null || b.action != action) continue;
                if (string.IsNullOrEmpty(value)) list.RemoveAt(i); else b.value = value;
                return;
            }
            if (!string.IsNullOrEmpty(value)) list.Add(new BindingOverride { action = action, value = value });
        }
    }
}

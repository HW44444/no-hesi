using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Progression
{
    /// <summary>
    /// Carries the riding settings of the save (design §3.3 / §12.4: automatic gearbox, ABS, stability assist, traction
    /// control switch; §6.3 Expert steering; §3.2 rumble intensity) into the player's <see cref="MotorcycleController"/>, whose assists are plain
    /// Inspector fields. Lives beside the persistent <see cref="SaveSystem"/> (added by it), so every scene that
    /// builds a bike gets the saved assists without any wiring. The settings are pushed when a bike first appears
    /// and again whenever one of them changes (Settings menu, also mid-run from the pause menu); between changes
    /// the controller's Inspector values are left alone so they can still be tweaked while debugging.
    /// </summary>
    [DefaultExecutionOrder(-110)]
    [DisallowMultipleComponent]
    public sealed class RiderAssistApplier : MonoBehaviour
    {
        [Tooltip("Push the saved riding settings (automatic gearbox, ABS, stability assist, traction control, Expert steering, rumble intensity) into the player's bike.")] public bool applyAssists = true;
        [Tooltip("Seconds between checks for a changed setting or a new bike (unscaled).")] public float checkIntervalS = 0.1f;

        MotorcycleController bike;
        BikeSpec bikeSpec;
        float specAbsStrength;
        int appliedSignature = -1;
        float appliedRumble = -1f;
        float timer;

        /// <summary>The bike the assists were last applied to (null until one is registered).</summary>
        public MotorcycleController Bike => bike;

        void Update()
        {
            timer -= Time.unscaledDeltaTime;
            if (timer > 0f) return;
            timer = Mathf.Max(0f, checkIntervalS);
            Apply(false);
        }

        /// <summary>Applies the saved assists now. With force the values are written even when nothing changed.</summary>
        public void Apply(bool force)
        {
            if (!applyAssists) return;
            var current = GameServices.Get<IPlayerMotorcycle>() as MotorcycleController;
            if (current == null) { bike = null; bikeSpec = null; appliedSignature = -1; return; }
            var save = GameServices.Save;
            var settings = save != null && save.Data != null ? save.Data.settings : null;
            if (settings == null) return;

            bool newBike = !ReferenceEquals(current, bike) || !ReferenceEquals(current.Spec, bikeSpec);
            if (newBike)
            {
                bike = current;
                bikeSpec = current.Spec;
                specAbsStrength = bikeSpec != null ? bikeSpec.absStrength : 0f;
            }
            int signature = Signature(settings);
            if (!force && !newBike && signature == appliedSignature && settings.rumbleIntensity == appliedRumble) return;
            appliedSignature = signature;
            appliedRumble = settings.rumbleIntensity;

            bike.automaticGearbox = settings.autoGearbox;
            bike.stabilityAssist = settings.stabilityAssist;
            // The controller's ABS strength is the spec's; with the assist off the model is inert at 0 (AbsModel).
            if (bikeSpec != null) bikeSpec.absStrength = settings.abs ? specAbsStrength : 0f;
            bike.tractionControl = settings.tractionControl;   // the controller carries the switch into its engine model every step
            bike.lean.expertInvertSteer = settings.expertSteering;
            if (bike.TryGetComponent(out RumbleDriver rumble)) rumble.intensity = Mathf.Clamp01(settings.rumbleIntensity);
        }

        /// <summary>Bit pattern of the riding switches (change detection).</summary>
        public static int Signature(GameSettingsData s)
        {
            if (s == null) return 0;
            return (s.autoGearbox ? 1 : 0) | (s.abs ? 2 : 0) | (s.stabilityAssist ? 4 : 0) | (s.tractionControl ? 8 : 0) | (s.expertSteering ? 16 : 0);
        }

        /// <summary>Applies the saved assists immediately through the live applier, if there is one (used by the Settings screen).</summary>
        public static void ApplyNow()
        {
            var save = SaveSystem.Instance;
            if (save == null) return;
            var applier = save.GetComponent<RiderAssistApplier>();
            if (applier != null) applier.Apply(true);
        }
    }
}

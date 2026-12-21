using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Progression
{
    /// <summary>
    /// Carries the assist settings of the save (design §3.3 / §12.4: automatic gearbox, ABS, stability assist,
    /// traction control switch) into the player's <see cref="MotorcycleController"/>, whose assists are plain
    /// Inspector fields. Lives beside the persistent <see cref="SaveSystem"/> (added by it), so every scene that
    /// builds a bike gets the saved assists without any wiring. The settings are pushed when a bike first appears
    /// and again whenever one of them changes (Settings menu, also mid-run from the pause menu); between changes
    /// the controller's Inspector values are left alone so they can still be tweaked while debugging.
    /// It also feeds the rear wheel's forward slip to the engine model each physics step, which the ECU traction
    /// control (tier 3) acts on.
    /// </summary>
    [DefaultExecutionOrder(-110)]
    [DisallowMultipleComponent]
    public sealed class RiderAssistApplier : MonoBehaviour
    {
        [Tooltip("Push the saved assist settings (automatic gearbox, ABS, stability assist, traction control) into the player's bike.")] public bool applyAssists = true;
        [Tooltip("Feed the rear wheel's forward slip to the engine model so the ECU traction control can act (bikes without TC ignore it).")] public bool feedTractionControl = true;
        [Tooltip("Seconds between checks for a changed setting or a new bike (unscaled; the slip feed runs every physics step regardless).")] public float checkIntervalS = 0.1f;

        MotorcycleController bike;
        BikeSpec bikeSpec;
        float specAbsStrength;
        int appliedSignature = -1;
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

        void FixedUpdate()
        {
            if (!feedTractionControl || bike == null) return;
            var engine = bike.Engine;
            var rear = bike.RearWheel;
            if (engine == null || rear == null) return;
            // While the wheels are still being spun up after a reset their slip is an artefact, not wheelspin.
            engine.RearSlip = bike.SpinUpStepsLeft <= 0 && rear.GetGroundHit(out var hit) ? hit.forwardSlip : 0f;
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
            if (!force && !newBike && signature == appliedSignature) return;
            appliedSignature = signature;

            bike.automaticGearbox = settings.autoGearbox;
            bike.stabilityAssist = settings.stabilityAssist;
            // The controller's ABS strength is the spec's; with the assist off the model is inert at 0 (AbsModel).
            if (bikeSpec != null) bikeSpec.absStrength = settings.abs ? specAbsStrength : 0f;
            bike.tractionControl = settings.tractionControl;   // the controller carries the switch into its engine model every step
        }

        /// <summary>Bit pattern of the four assist switches (change detection).</summary>
        public static int Signature(GameSettingsData s)
        {
            if (s == null) return 0;
            return (s.autoGearbox ? 1 : 0) | (s.abs ? 2 : 0) | (s.stabilityAssist ? 4 : 0) | (s.tractionControl ? 8 : 0);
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

using NoHesi.Core;
using NoHesi.Progression;
using UnityEngine;

namespace NoHesi.Scenes
{
    /// <summary>
    /// Builds the player's selected bike as a static display (menu/shop) and rebuilds it when the selection or
    /// its upgrades change (ShopService.Changed, plus a slow poll of the save in case the service is absent).
    /// The bike object is replaced on every rebuild, so cameras and other followers must target this component's
    /// own transform (which never changes), not <see cref="BikeTransform"/>.
    /// With <see cref="showRider"/> a posed rider sits on the bike wearing the equipped gear and is recoloured as
    /// soon as the equipment changes: the shop's live preview of gear on the rider model (design §13.2).
    /// </summary>
    public sealed class BikeShowcase : MonoBehaviour
    {
        [Tooltip("World position of the bike's ground origin.")] public Vector3 position = Vector3.zero;
        [Tooltip("Yaw of the bike (deg).")] public float yawDeg = 0f;
        [Tooltip("Build the primitive visuals.")] public bool buildVisuals = true;
        [Tooltip("Seconds between checks of the saved selection when no ShopService raises Changed.")] public float pollIntervalS = 0.5f;
        [Tooltip("Slowly rotate the bike on the spot (deg/s, 0 = off).")] public float turntableDegPerS = 0f;
        [Tooltip("Seat a posed rider on the display bike, coloured by the equipped helmet, jacket, pants, gloves and boots (the shop's gear preview). The rider is the crash system's ragdoll, mounted and kinematic.")] public bool showRider = false;

        MotorcycleController bike;
        RiderRagdoll rider;
        ShopService service;
        int shownGear;
        string shownId = "";
        float shownMass, shownPower;
        float pollTimer;
        bool dirty;

        public MotorcycleController Bike => bike;
        public Transform BikeTransform => bike != null ? bike.transform : null;
        public string ShownBikeId => shownId;
        /// <summary>The preview rider seated on the display bike (null when showRider is off).</summary>
        public RiderRagdoll Rider => rider;

        void Start()
        {
            // The bootstrap normally builds the bike during its own Awake (Rebuild); building it again here would
            // destroy that bike one frame later and construct the whole rigidbody/collider/visual hierarchy twice.
            if (bike == null) Rebuild();
            service = GameServices.Get<ShopService>();
            if (service != null) service.Changed += OnChanged;
        }

        void OnDestroy()
        {
            if (service != null) service.Changed -= OnChanged;
        }

        void OnChanged() { dirty = true; }

        void Update()
        {
            pollTimer -= Time.unscaledDeltaTime;
            if (dirty || pollTimer <= 0f)
            {
                pollTimer = Mathf.Max(0.1f, pollIntervalS);
                dirty = false;
                Refresh();
            }
            if (turntableDegPerS != 0f && bike != null)
            {
                yawDeg += turntableDegPerS * Time.deltaTime;
                bike.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            }
        }

        /// <summary>Rebuilds when the selected bike changed; re-specs in place when only its upgrades did; recolours the rider when the equipped gear did.</summary>
        public void Refresh()
        {
            var spec = CurrentBikeProvider.GetSelectedSpec();
            if (bike == null || spec.id != shownId) { Rebuild(); return; }
            if (!Mathf.Approximately(spec.TotalMassKg, shownMass) || !Mathf.Approximately(spec.peakPowerHp, shownPower))
            {
                bike.SetSpec(spec);
                shownMass = spec.TotalMassKg; shownPower = spec.peakPowerHp;
            }
            if (showRider && rider == null) BuildRider();
            else if (!showRider && rider != null) { Destroy(rider.gameObject); rider = null; }
            else if (rider != null)
            {
                int gear = GearSignature();
                if (gear != shownGear)
                {
                    shownGear = gear;
                    rider.ApplyGearColours();
                }
            }
        }

        /// <summary>Changes whenever a different item is equipped in any wearable slot (string hashes only, nothing allocated).</summary>
        static int GearSignature()
        {
            var save = GameServices.Save;
            var data = save != null ? save.Data : null;
            if (data == null) return 0;
            unchecked
            {
                int h = 17;
                for (int slot = 0; slot < GearCatalog.WearableSlotCount; slot++)
                {
                    string id = data.GetEquipped((GearSlot)slot);
                    h = h * 31 + (id != null ? id.GetHashCode() : 0);
                }
                return h;
            }
        }

        /// <summary>Seats a mounted, kinematic rider on the display bike. It follows the bike (turntable included) and never touches physics.</summary>
        void BuildRider()
        {
            if (bike == null) return;
            var anchor = bike.RiderAnchor != null ? bike.RiderAnchor : bike.transform;
            var go = new GameObject("ShowcaseRider");
            go.layer = Layers.Rider;
            go.SetActive(false);
            go.transform.SetParent(anchor, false);
            rider = go.AddComponent<RiderRagdoll>();
            rider.autoMount = false;              // mounted here, on this bike, not on whatever GameServices.Player is
            rider.mountedContactSensors = false;  // a display: nothing to crash into
            go.SetActive(true);                   // Awake builds the body
            rider.Bind(bike);
            rider.Mount();
            rider.ApplyGearColours();
            shownGear = GearSignature();
        }

        /// <summary>Destroys the current display bike and builds the selected one.</summary>
        public void Rebuild()
        {
            if (bike != null) Destroy(bike.gameObject);
            var spec = CurrentBikeProvider.GetSelectedSpec();
            bike = MotorcycleBuilder.Build(spec, transform, buildVisuals);
            bike.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yawDeg, 0f));
            BootstrapUtil.MakeStatic(bike);
            rider = null;   // the previous rider was a child of the previous bike and went with it
            if (showRider) BuildRider();
            shownId = spec.id;
            shownMass = spec.TotalMassKg;
            shownPower = spec.peakPowerHp;
        }
    }
}

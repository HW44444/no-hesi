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
    /// </summary>
    public sealed class BikeShowcase : MonoBehaviour
    {
        [Tooltip("World position of the bike's ground origin.")] public Vector3 position = Vector3.zero;
        [Tooltip("Yaw of the bike (deg).")] public float yawDeg = 0f;
        [Tooltip("Build the primitive visuals.")] public bool buildVisuals = true;
        [Tooltip("Seconds between checks of the saved selection when no ShopService raises Changed.")] public float pollIntervalS = 0.5f;
        [Tooltip("Slowly rotate the bike on the spot (deg/s, 0 = off).")] public float turntableDegPerS = 0f;

        MotorcycleController bike;
        ShopService service;
        string shownId = "";
        float shownMass, shownPower;
        float pollTimer;
        bool dirty;

        public MotorcycleController Bike => bike;
        public Transform BikeTransform => bike != null ? bike.transform : null;
        public string ShownBikeId => shownId;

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

        /// <summary>Rebuilds when the selected bike changed; re-specs in place when only its upgrades did.</summary>
        public void Refresh()
        {
            var spec = CurrentBikeProvider.GetSelectedSpec();
            if (bike == null || spec.id != shownId) { Rebuild(); return; }
            if (!Mathf.Approximately(spec.TotalMassKg, shownMass) || !Mathf.Approximately(spec.peakPowerHp, shownPower))
            {
                bike.SetSpec(spec);
                shownMass = spec.TotalMassKg; shownPower = spec.peakPowerHp;
            }
        }

        /// <summary>Destroys the current display bike and builds the selected one.</summary>
        public void Rebuild()
        {
            if (bike != null) Destroy(bike.gameObject);
            var spec = CurrentBikeProvider.GetSelectedSpec();
            bike = MotorcycleBuilder.Build(spec, transform, buildVisuals);
            bike.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yawDeg, 0f));
            BootstrapUtil.MakeStatic(bike);
            shownId = spec.id;
            shownMass = spec.TotalMassKg;
            shownPower = spec.peakPowerHp;
        }
    }
}

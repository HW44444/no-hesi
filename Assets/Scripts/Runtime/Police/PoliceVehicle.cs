using NoHesi.Audio;
using UnityEngine;

namespace NoHesi.Police
{
    /// <summary>
    /// Siren emitter as the Police brief names it. It is the Audio area's <see cref="ISirenSource"/>
    /// (bool SirenOn, float Intensity, Transform), which PoliceAudio spatialises through the
    /// <see cref="ISirenSourceRegistry"/> service; pursuit vehicles implement and register it.
    /// </summary>
    public interface ISirenEmitter : ISirenSource { }

    /// <summary>
    /// A procedural black-and-white patrol sedan: kinematic Rigidbody + BoxCollider on the Police layer,
    /// primitive body, a red/blue strobing light bar (emissive lenses plus two point Lights that only run
    /// within <see cref="PoliceVisualTuning.lightRangeM"/> of the player) and a siren the Audio area reads
    /// through <see cref="ISirenSource"/>. The PoliceSystem moves it along the road from a PursuitBrain.
    /// </summary>
    public sealed class PoliceVehicle : MonoBehaviour, ISirenEmitter
    {
        PoliceVisualTuning vis;
        Rigidbody body;
        BoxCollider box;
        Light redLight, blueLight;
        MeshRenderer redLens, blueLens;
        Material redOn, redOff, blueOn, blueOff;
        float strobePhase;
        bool lightsNear;
        bool sirenOn;
        float intensity;
        Vector3 lastPos;
        bool hasLastPos;

        public bool IsActive { get; private set; }
        public float DistanceAlong { get; private set; }
        public float LaneFloat { get; private set; }
        public float SpeedMs { get; private set; }
        public Vector3 Velocity { get; private set; }
        public Rigidbody Body => body;
        public BoxCollider Box => box;
        public int Index { get; private set; }

        // ---- ISirenSource
        public bool SirenOn => IsActive && sirenOn;
        public float Intensity => intensity;
        public Transform Transform => this != null ? transform : null;

        /// <summary>Builds a patrol car under a parent, inactive until spawned.</summary>
        public static PoliceVehicle Create(Transform parent, int index, PoliceVisualTuning visuals)
        {
            var go = new GameObject("PoliceCar_" + index);
            go.layer = Layers.Police;
            try { go.tag = Tags.Police; } catch (UnityException) { }
            if (parent != null) go.transform.SetParent(parent, false);
            var v = go.AddComponent<PoliceVehicle>();
            v.Index = index;
            v.vis = visuals ?? new PoliceVisualTuning();
            v.Build();
            go.SetActive(false);
            return v;
        }

        void Build()
        {
            var size = vis.bodySize;
            float w = size.x, h = size.y, l = size.z, r = vis.wheelRadiusM;
            body = gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            box = gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, h * 0.5f, 0f);
            box.size = new Vector3(w, h, l);

            var black = PrimitiveFactory.Lit(vis.bodyColor, 0.6f, 0.2f);
            var white = PrimitiveFactory.Lit(vis.panelColor, 0.5f);
            var glass = PrimitiveFactory.Lit(vis.glassColor, 0.9f, 0.3f);
            var tyre = PrimitiveFactory.Lit(new Color(0.06f, 0.06f, 0.06f), 0.2f);
            var head = PrimitiveFactory.Emissive(vis.headlightColor, 3f);
            var tail = PrimitiveFactory.Emissive(new Color(0.9f, 0.05f, 0.02f), 2f);

            var detail = new GameObject("Detail").transform;
            detail.SetParent(transform, false);
            float floor = r * 0.9f;
            float lowerH = h * 0.42f, upperH = h * 0.36f;
            // Lower body: black bonnet/boot, white doors.
            PrimitiveFactory.Box("Bonnet", detail, new Vector3(0f, floor + lowerH * 0.5f, l * 0.33f), new Vector3(w, lowerH, l * 0.34f), black);
            PrimitiveFactory.Box("Doors", detail, new Vector3(0f, floor + lowerH * 0.5f, 0f), new Vector3(w, lowerH, l * 0.34f), white);
            PrimitiveFactory.Box("Boot", detail, new Vector3(0f, floor + lowerH * 0.5f, -l * 0.33f), new Vector3(w, lowerH, l * 0.34f), black);
            // Cabin: glass with a white roof.
            PrimitiveFactory.Box("Cabin", detail, new Vector3(0f, floor + lowerH + upperH * 0.5f, -l * 0.05f), new Vector3(w * 0.9f, upperH, l * 0.5f), glass);
            PrimitiveFactory.Box("Roof", detail, new Vector3(0f, floor + lowerH + upperH + 0.02f, -l * 0.05f), new Vector3(w * 0.9f, 0.04f, l * 0.5f), white);
            // Lights.
            PrimitiveFactory.Box("HeadL", detail, new Vector3(-w * 0.35f, floor + lowerH * 0.6f, l * 0.5f + 0.01f), new Vector3(0.35f, 0.14f, 0.03f), head);
            PrimitiveFactory.Box("HeadR", detail, new Vector3(w * 0.35f, floor + lowerH * 0.6f, l * 0.5f + 0.01f), new Vector3(0.35f, 0.14f, 0.03f), head);
            PrimitiveFactory.Box("TailL", detail, new Vector3(-w * 0.35f, floor + lowerH * 0.6f, -l * 0.5f - 0.01f), new Vector3(0.35f, 0.12f, 0.03f), tail);
            PrimitiveFactory.Box("TailR", detail, new Vector3(w * 0.35f, floor + lowerH * 0.6f, -l * 0.5f - 0.01f), new Vector3(0.35f, 0.12f, 0.03f), tail);
            // Wheels.
            var wheelRot = Quaternion.Euler(0f, 0f, 90f);
            float wx = w * 0.5f - 0.02f, wz = l * 0.32f;
            PrimitiveFactory.Cylinder("WheelFL", detail, new Vector3(-wx, r, wz), wheelRot, r, 0.22f, tyre);
            PrimitiveFactory.Cylinder("WheelFR", detail, new Vector3(wx, r, wz), wheelRot, r, 0.22f, tyre);
            PrimitiveFactory.Cylinder("WheelRL", detail, new Vector3(-wx, r, -wz), wheelRot, r, 0.22f, tyre);
            PrimitiveFactory.Cylinder("WheelRR", detail, new Vector3(wx, r, -wz), wheelRot, r, 0.22f, tyre);
            // Light bar: base + two lenses, each with a point light.
            float barY = floor + lowerH + upperH + 0.05f;
            PrimitiveFactory.Box("LightBar", detail, new Vector3(0f, barY + 0.06f, -l * 0.05f), new Vector3(w * 0.75f, 0.12f, 0.3f), black);
            redOn = PrimitiveFactory.Emissive(vis.redColor, vis.lensEmissive);
            blueOn = PrimitiveFactory.Emissive(vis.blueColor, vis.lensEmissive);
            redOff = PrimitiveFactory.Lit(vis.redColor * 0.5f, 0.8f);
            blueOff = PrimitiveFactory.Lit(vis.blueColor * 0.5f, 0.8f);
            var redGo = PrimitiveFactory.Box("LensRed", detail, new Vector3(-w * 0.2f, barY + 0.13f, -l * 0.05f), new Vector3(w * 0.3f, 0.1f, 0.26f), redOff);
            var blueGo = PrimitiveFactory.Box("LensBlue", detail, new Vector3(w * 0.2f, barY + 0.13f, -l * 0.05f), new Vector3(w * 0.3f, 0.1f, 0.26f), blueOff);
            redLens = redGo.GetComponent<MeshRenderer>();
            blueLens = blueGo.GetComponent<MeshRenderer>();
            redLight = MakeLight(redGo.transform, vis.redColor);
            blueLight = MakeLight(blueGo.transform, vis.blueColor);

            if (vis.useLod)
            {
                var coarse = PrimitiveFactory.Box("Coarse", transform, new Vector3(0f, h * 0.5f, 0f), new Vector3(w, h, l), white);
                var lod = gameObject.AddComponent<LODGroup>();
                var fine = detail.GetComponentsInChildren<Renderer>(true);
                lod.SetLODs(new[]
                {
                    new LOD(0.08f, fine),
                    new LOD(0.005f, new Renderer[] { coarse.GetComponent<Renderer>() }),
                });
                lod.RecalculateBounds();
            }
        }

        Light MakeLight(Transform parent, Color color)
        {
            var go = new GameObject("Strobe");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0.6f, 0f);
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = vis.lightIntensity;
            light.range = vis.lightRangeOfPointLightM;
            light.shadows = LightShadows.None;
            light.enabled = false;
            return light;
        }

        // ------------------------------------------------------------------ spawn / move

        /// <summary>Places the car on the road and activates it.</summary>
        public void Spawn(float distanceAlong, float lane, float speedMs, IRoadNetwork road)
        {
            DistanceAlong = distanceAlong; LaneFloat = lane; SpeedMs = Mathf.Max(0f, speedMs);
            IsActive = true; sirenOn = true; intensity = 0.5f;
            hasLastPos = false;
            gameObject.SetActive(true);
            if (road != null && Place(road, out var pos, out var rot))
            {
                transform.SetPositionAndRotation(pos, rot);
                body.position = pos; body.rotation = rot;
                lastPos = pos; hasLastPos = true;
            }
            Velocity = transform.forward * SpeedMs;
        }

        public void Despawn()
        {
            IsActive = false; sirenOn = false;
            if (redLight != null) redLight.enabled = false;
            if (blueLight != null) blueLight.enabled = false;
            gameObject.SetActive(false);
        }

        /// <summary>Moves the car to a road position for this physics step (kinematic MovePosition/MoveRotation).</summary>
        public void Apply(float distanceAlong, float laneFloat, float speedMs, IRoadNetwork road, float dt)
        {
            DistanceAlong = distanceAlong; LaneFloat = laneFloat; SpeedMs = speedMs;
            if (road == null) return;
            if (!Place(road, out var pos, out var rot)) return;
            body.MovePosition(pos);
            body.MoveRotation(rot);
            if (hasLastPos && dt > 0f) Velocity = (pos - lastPos) / dt;
            lastPos = pos; hasLastPos = true;
        }

        bool Place(IRoadNetwork road, out Vector3 pos, out Quaternion rot)
        {
            var s = road.SampleAt(DistanceAlong);
            if (!s.Valid) { pos = transform.position; rot = transform.rotation; return false; }
            int lanes = Mathf.Max(1, s.LaneCount);
            float lane = Mathf.Clamp(LaneFloat, 0f, lanes - 1);
            float offset = (lane - (lanes - 1) * 0.5f) * s.LaneWidth;
            pos = s.Center + s.Right * offset;
            var fwd = s.Forward.sqrMagnitude > 1e-6f ? s.Forward : Vector3.forward;
            var up = s.Up.sqrMagnitude > 1e-6f ? s.Up : Vector3.up;
            rot = Quaternion.LookRotation(fwd, up);
            return true;
        }

        /// <summary>Siren urgency 0..1 (threat), read by PoliceAudio.</summary>
        public void SetIntensity(float value) { intensity = Mathf.Clamp01(value); }
        public void SetSiren(bool on) { sirenOn = on; }

        // ------------------------------------------------------------------ presentation

        void Update()
        {
            if (!IsActive) return;
            float dt = Time.deltaTime;
            var player = GameServices.Player;
            bool near = true;
            if (player != null && player.Transform != null)
            {
                float range = vis.lightRangeM;
                near = (player.Transform.position - transform.position).sqrMagnitude <= range * range;
            }
            lightsNear = near;
            strobePhase += dt * Mathf.Max(0.1f, vis.strobeHz);
            if (strobePhase > 1f) strobePhase -= Mathf.Floor(strobePhase);
            // Double-flash pattern: red twice in the first half, blue twice in the second half.
            bool redOnNow = near && strobePhase < 0.5f && ((strobePhase * 8f) % 2f) < 1f;
            bool blueOnNow = near && strobePhase >= 0.5f && (((strobePhase - 0.5f) * 8f) % 2f) < 1f;
            if (redLight != null && redLight.enabled != redOnNow) redLight.enabled = redOnNow;
            if (blueLight != null && blueLight.enabled != blueOnNow) blueLight.enabled = blueOnNow;
            var redMat = redOnNow ? redOn : redOff;
            var blueMat = blueOnNow ? blueOn : blueOff;
            if (redLens != null && !ReferenceEquals(redLens.sharedMaterial, redMat)) redLens.sharedMaterial = redMat;
            if (blueLens != null && !ReferenceEquals(blueLens.sharedMaterial, blueMat)) blueLens.sharedMaterial = blueMat;
        }

        public bool LightsNear => lightsNear;
    }
}

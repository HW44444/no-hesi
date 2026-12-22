using NoHesi.Core.Traffic;
using UnityEngine;

namespace NoHesi.Traffic
{
    /// <summary>References into a built vehicle's primitives so the vehicle can animate lights and wheels without lookups.</summary>
    public sealed class VehicleVisuals
    {
        public Transform Root;
        public Transform[] Wheels;
        public float WheelRadius;
        /// <summary>Behind the rear axle at road level; unlike a wheel it does not turn, so tyre spray attached to it trails behind.</summary>
        public Transform SprayAnchor;
        public MeshRenderer[] LeftSignals;
        public MeshRenderer[] RightSignals;
        public MeshRenderer[] TailLights;
        public MeshRenderer[] HeadLights;
        public Material SignalOn, SignalOff, TailDim, TailBright, HeadOn, HeadOff;
        public LODGroup Lod;

        bool leftOn, rightOn, brakeOn, headOn = true;   // as VehicleBuilder leaves the lamps
        float spin;

        /// <summary>Applies the blink state for a signal (hazard = both).</summary>
        public void SetSignal(TrafficSignal signal, bool blinkPhase)
        {
            bool l = blinkPhase && (signal == TrafficSignal.Left || signal == TrafficSignal.Hazard);
            bool r = blinkPhase && (signal == TrafficSignal.Right || signal == TrafficSignal.Hazard);
            if (l != leftOn) { leftOn = l; Swap(LeftSignals, l ? SignalOn : SignalOff); }
            if (r != rightOn) { rightOn = r; Swap(RightSignals, r ? SignalOn : SignalOff); }
        }

        public void SetBrake(bool on)
        {
            if (on == brakeOn) return;
            brakeOn = on;
            Swap(TailLights, on ? TailBright : TailDim);
        }

        public void SetHeadlights(bool on)
        {
            if (on == headOn) return;
            headOn = on;
            Swap(HeadLights, on ? HeadOn : HeadOff);
        }

        /// <summary>Rotates the wheels by the distance travelled.</summary>
        public void Spin(float speedMs, float dt)
        {
            if (Wheels == null || WheelRadius <= 0f) return;
            spin += speedMs * dt / WheelRadius * Mathf.Rad2Deg;
            if (spin > 360f) spin -= 360f;
            var rot = Quaternion.Euler(spin, 0f, 90f);
            for (int i = 0; i < Wheels.Length; i++) Wheels[i].localRotation = rot;
        }

        static void Swap(MeshRenderer[] rs, Material m)
        {
            if (rs == null) return;
            for (int i = 0; i < rs.Length; i++) if (rs[i] != null) rs[i].sharedMaterial = m;
        }
    }

    /// <summary>
    /// Builds a traffic vehicle's primitive visuals (body, cabin, wheels, head/tail lights, four turn-signal
    /// blocks) and its box collider from an archetype. Every mesh is a Unity primitive so real art can
    /// replace this one place. Local +Z is forward, the root sits on the road surface.
    /// </summary>
    public static class VehicleBuilder
    {
        static readonly Color SignalOnColor = new Color(1f, 0.62f, 0.08f);
        static readonly Color SignalOffColor = new Color(0.32f, 0.2f, 0.03f);
        static readonly Color TailDimColor = new Color(0.45f, 0.03f, 0.02f);
        static readonly Color TailBrightColor = new Color(1f, 0.09f, 0.05f);
        static readonly Color HeadOnColor = new Color(1f, 0.95f, 0.8f);
        static readonly Color HeadOffColor = new Color(0.6f, 0.6f, 0.55f);
        static readonly Color GlassColor = new Color(0.15f, 0.2f, 0.26f);
        static readonly Color TyreColor = new Color(0.08f, 0.08f, 0.08f);

        /// <summary>Distance at which vehicles switch to the box LOD (design §15) and at which they are culled, at the reference field of view (m).</summary>
        public const float DefaultLodDistanceM = 150f, DefaultCullDistanceM = 900f;
        const float LodReferenceFovDeg = 60f;

        public static Color ToColor(VehicleColor c) => new Color(c.R, c.G, c.B);

        /// <summary>Adds the box collider sized to the archetype (centre at half height) on the given object.</summary>
        public static BoxCollider AddCollider(GameObject root, VehicleArchetype a)
        {
            var box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, a.HeightM * 0.5f, 0f);
            box.size = new Vector3(a.WidthM, a.HeightM, a.LengthM);
            return box;
        }

        public static VehicleVisuals Build(VehicleArchetype a, Transform root, Color bodyColor, float lodDistanceM = DefaultLodDistanceM, float cullDistanceM = DefaultCullDistanceM)
        {
            var v = new VehicleVisuals
            {
                Root = root,
                WheelRadius = a.WheelRadiusM,
                SignalOn = PrimitiveFactory.Emissive(SignalOnColor, 3f),
                SignalOff = PrimitiveFactory.Lit(SignalOffColor, 0.6f),
                TailDim = PrimitiveFactory.Emissive(TailDimColor, 1f),
                TailBright = PrimitiveFactory.Emissive(TailBrightColor, 4f),
                HeadOn = PrimitiveFactory.Emissive(HeadOnColor, 4f),
                HeadOff = PrimitiveFactory.Lit(HeadOffColor, 0.8f)
            };
            var body = PrimitiveFactory.Lit(bodyColor, 0.55f, 0.1f);
            var glass = PrimitiveFactory.Lit(GlassColor, 0.9f, 0.2f);
            var tyre = PrimitiveFactory.Lit(TyreColor, 0.2f);
            var visualRoot = new GameObject("Visuals").transform;
            visualRoot.SetParent(root, false);
            var lodDetail = new GameObject("Detail").transform;
            lodDetail.SetParent(visualRoot, false);
            var lodCoarse = new GameObject("Coarse").transform;
            lodCoarse.SetParent(visualRoot, false);
            // The lamps show in both LODs: at night they are all there is to see of a vehicle, and signals warn of a merge from afar.
            var lamps = new GameObject("Lamps").transform;
            lamps.SetParent(visualRoot, false);

            float L = a.LengthM, W = a.WidthM, H = a.HeightM, r = a.WheelRadiusM;
            float bodyBottom = r * 0.7f;
            MeshRenderer bodyRenderer;
            switch (a.Class)
            {
                case VehicleClass.Bike:
                {
                    float bh = H * 0.42f;
                    bodyRenderer = Box("Body", lodDetail, new Vector3(0f, bodyBottom + bh * 0.5f, 0f), new Vector3(W * 0.6f, bh, L * 0.75f), body);
                    Box("Tank", lodDetail, new Vector3(0f, bodyBottom + bh + 0.1f, 0.15f), new Vector3(W * 0.5f, 0.2f, 0.5f), body);
                    PrimitiveFactory.Capsule("Rider", lodDetail, new Vector3(0f, bodyBottom + bh + 0.45f, -0.2f), Quaternion.Euler(15f, 0f, 0f), 0.2f, 0.9f, PrimitiveFactory.Lit(new Color(0.12f, 0.12f, 0.13f)));
                    PrimitiveFactory.Sphere("Helmet", lodDetail, new Vector3(0f, bodyBottom + bh + 0.96f, -0.06f), 0.14f, PrimitiveFactory.Lit(bodyColor, 0.8f));   // on top of the leaning torso
                    v.Wheels = new[] { Wheel("WheelF", lodDetail, new Vector3(0f, r, L * 0.33f), r, 0.12f, tyre), Wheel("WheelR", lodDetail, new Vector3(0f, r, -L * 0.33f), r, 0.14f, tyre) };
                    v.HeadLights = new[] { Light("HeadL", lamps, new Vector3(0f, bodyBottom + bh + 0.25f, L * 0.5f), new Vector3(0.14f, 0.1f, 0.05f), v.HeadOn) };
                    v.TailLights = new[] { Light("TailL", lamps, new Vector3(0f, bodyBottom + bh * 0.9f, -L * 0.5f), new Vector3(0.12f, 0.08f, 0.05f), v.TailDim) };
                    v.LeftSignals = new[] { Light("SigFL", lamps, new Vector3(-W * 0.45f, bodyBottom + bh + 0.2f, L * 0.42f), new Vector3(0.08f, 0.06f, 0.05f), v.SignalOff), Light("SigRL", lamps, new Vector3(-W * 0.4f, bodyBottom + bh * 0.9f, -L * 0.45f), new Vector3(0.08f, 0.06f, 0.05f), v.SignalOff) };
                    v.RightSignals = new[] { Light("SigFR", lamps, new Vector3(W * 0.45f, bodyBottom + bh + 0.2f, L * 0.42f), new Vector3(0.08f, 0.06f, 0.05f), v.SignalOff), Light("SigRR", lamps, new Vector3(W * 0.4f, bodyBottom + bh * 0.9f, -L * 0.45f), new Vector3(0.08f, 0.06f, 0.05f), v.SignalOff) };
                    Box("Coarse", lodCoarse, new Vector3(0f, H * 0.6f, 0f), new Vector3(W * 0.6f, H * 1.1f, L * 0.8f), body);   // narrow enough to leave the lamps outside
                    break;
                }
                case VehicleClass.Truck:
                {
                    float cabLen = Mathf.Min(2.4f, L * 0.25f);
                    float cargoH = H - bodyBottom;
                    bodyRenderer = Box("Cargo", lodDetail, new Vector3(0f, bodyBottom + cargoH * 0.5f, -(cabLen + 0.2f) * 0.5f), new Vector3(W, cargoH, L - cabLen - 0.2f), body);
                    float cabH = H * 0.85f - bodyBottom;
                    Box("Cab", lodDetail, new Vector3(0f, bodyBottom + cabH * 0.5f, L * 0.5f - cabLen * 0.5f), new Vector3(W * 0.96f, cabH, cabLen), body);
                    Box("Windscreen", lodDetail, new Vector3(0f, bodyBottom + cabH * 0.72f, L * 0.5f - 0.02f), new Vector3(W * 0.8f, cabH * 0.35f, 0.06f), glass);
                    float wheelWidth = 0.32f;
                    if (a.Id == VehicleArchetypeId.SemiTruck)
                    {
                        v.Wheels = new[]
                        {
                            Wheel("WheelFL", lodDetail, new Vector3(-(W * 0.5f - 0.2f), r, L * 0.42f), r, wheelWidth, tyre), Wheel("WheelFR", lodDetail, new Vector3(W * 0.5f - 0.2f, r, L * 0.42f), r, wheelWidth, tyre),
                            Wheel("WheelML", lodDetail, new Vector3(-(W * 0.5f - 0.2f), r, L * 0.2f), r, wheelWidth, tyre), Wheel("WheelMR", lodDetail, new Vector3(W * 0.5f - 0.2f, r, L * 0.2f), r, wheelWidth, tyre),
                            Wheel("WheelRL", lodDetail, new Vector3(-(W * 0.5f - 0.2f), r, -L * 0.38f), r, wheelWidth, tyre), Wheel("WheelRR", lodDetail, new Vector3(W * 0.5f - 0.2f, r, -L * 0.38f), r, wheelWidth, tyre)
                        };
                    }
                    else
                    {
                        v.Wheels = new[]
                        {
                            Wheel("WheelFL", lodDetail, new Vector3(-(W * 0.5f - 0.2f), r, L * 0.36f), r, wheelWidth, tyre), Wheel("WheelFR", lodDetail, new Vector3(W * 0.5f - 0.2f, r, L * 0.36f), r, wheelWidth, tyre),
                            Wheel("WheelRL", lodDetail, new Vector3(-(W * 0.5f - 0.2f), r, -L * 0.3f), r, wheelWidth, tyre), Wheel("WheelRR", lodDetail, new Vector3(W * 0.5f - 0.2f, r, -L * 0.3f), r, wheelWidth, tyre)
                        };
                    }
                    AddLights(v, lamps, W, L, bodyBottom + cabH * 0.35f, bodyBottom + cargoH * 0.25f, 0.28f, 0.14f);
                    Box("Coarse", lodCoarse, new Vector3(0f, H * 0.5f, 0f), new Vector3(W, H, L), body);
                    break;
                }
                default:
                {
                    float lowerH = (H - bodyBottom) * 0.55f;
                    bodyRenderer = Box("Body", lodDetail, new Vector3(0f, bodyBottom + lowerH * 0.5f, 0f), new Vector3(W, lowerH, L), body);
                    float cabinH = H - bodyBottom - lowerH;
                    bool pickup = a.Id == VehicleArchetypeId.Pickup;
                    float cabinLen = pickup ? L * 0.32f : L * 0.5f;
                    float cabinZ = pickup ? L * 0.12f : -L * 0.05f;
                    Box("Cabin", lodDetail, new Vector3(0f, bodyBottom + lowerH + cabinH * 0.5f, cabinZ), new Vector3(W * 0.86f, cabinH, cabinLen), body);
                    Box("Windscreen", lodDetail, new Vector3(0f, bodyBottom + lowerH + cabinH * 0.55f, cabinZ + cabinLen * 0.5f + 0.01f), new Vector3(W * 0.78f, cabinH * 0.7f, 0.05f), glass);
                    Box("RearGlass", lodDetail, new Vector3(0f, bodyBottom + lowerH + cabinH * 0.55f, cabinZ - cabinLen * 0.5f - 0.01f), new Vector3(W * 0.78f, cabinH * 0.6f, 0.05f), glass);
                    if (pickup) Box("Bed", lodDetail, new Vector3(0f, bodyBottom + lowerH + 0.2f, -L * 0.3f), new Vector3(W * 0.9f, 0.4f, L * 0.36f), body);
                    float wheelWidth = 0.22f;
                    float axle = a.Id == VehicleArchetypeId.SmartCar ? 0.3f : 0.33f;
                    v.Wheels = new[]
                    {
                        Wheel("WheelFL", lodDetail, new Vector3(-(W * 0.5f - 0.14f), r, L * axle), r, wheelWidth, tyre), Wheel("WheelFR", lodDetail, new Vector3(W * 0.5f - 0.14f, r, L * axle), r, wheelWidth, tyre),
                        Wheel("WheelRL", lodDetail, new Vector3(-(W * 0.5f - 0.14f), r, -L * axle), r, wheelWidth, tyre), Wheel("WheelRR", lodDetail, new Vector3(W * 0.5f - 0.14f, r, -L * axle), r, wheelWidth, tyre)
                    };
                    AddLights(v, lamps, W, L, bodyBottom + lowerH * 0.65f, bodyBottom + lowerH * 0.7f, 0.26f, 0.12f);
                    Box("Coarse", lodCoarse, new Vector3(0f, H * 0.5f, 0f), new Vector3(W, H, L), body);
                    break;
                }
            }

            v.SprayAnchor = new GameObject("SprayAnchor").transform;
            v.SprayAnchor.SetParent(visualRoot, false);
            v.SprayAnchor.localPosition = new Vector3(0f, 0.1f, v.Wheels[v.Wheels.Length - 1].localPosition.z - r);

            // Two LODs: full detail near, the single coarse box far away, culled beyond. The switch is a screen height, so it
            // is worked out from the vehicle's size: a motorcycle turns into a box at the same distance as a truck.
            var lod = visualRoot.gameObject.AddComponent<LODGroup>();
            var lampRenderers = lamps.GetComponentsInChildren<Renderer>(true);
            lod.SetLODs(new[]
            {
                new LOD(ScreenHeight(L, lodDistanceM), Join(lodDetail.GetComponentsInChildren<Renderer>(true), lampRenderers)),
                new LOD(ScreenHeight(L, Mathf.Max(cullDistanceM, lodDistanceM + 1f)), Join(lodCoarse.GetComponentsInChildren<Renderer>(true), lampRenderers))
            });
            lod.RecalculateBounds();
            v.Lod = lod;
            if (bodyRenderer != null) bodyRenderer.name = "Body";
            return v;
        }

        /// <summary>Relative screen height of an object of this size at a distance (LODGroup measures its largest dimension).</summary>
        static float ScreenHeight(float sizeM, float distanceM)
            => Mathf.Clamp(sizeM / (2f * Mathf.Max(1f, distanceM) * Mathf.Tan(LodReferenceFovDeg * 0.5f * Mathf.Deg2Rad)), 1e-4f, 0.9f);

        static Renderer[] Join(Renderer[] a, Renderer[] b)
        {
            var all = new Renderer[a.Length + b.Length];
            a.CopyTo(all, 0);
            b.CopyTo(all, a.Length);
            return all;
        }

        static void AddLights(VehicleVisuals v, Transform parent, float W, float L, float headY, float tailY, float lampW, float lampH)
        {
            float x = W * 0.5f - lampW * 0.5f - 0.08f;
            v.HeadLights = new[]
            {
                Light("HeadL", parent, new Vector3(-x, headY, L * 0.5f + 0.01f), new Vector3(lampW, lampH, 0.04f), v.HeadOn),
                Light("HeadR", parent, new Vector3(x, headY, L * 0.5f + 0.01f), new Vector3(lampW, lampH, 0.04f), v.HeadOn)
            };
            v.TailLights = new[]
            {
                Light("TailL", parent, new Vector3(-x, tailY, -L * 0.5f - 0.01f), new Vector3(lampW, lampH, 0.04f), v.TailDim),
                Light("TailR", parent, new Vector3(x, tailY, -L * 0.5f - 0.01f), new Vector3(lampW, lampH, 0.04f), v.TailDim)
            };
            float sx = W * 0.5f - 0.06f;
            var sigSize = new Vector3(0.12f, lampH * 0.8f, 0.04f);
            v.LeftSignals = new[]
            {
                Light("SigFL", parent, new Vector3(-sx, headY, L * 0.5f + 0.01f), sigSize, v.SignalOff),
                Light("SigRL", parent, new Vector3(-sx, tailY, -L * 0.5f - 0.01f), sigSize, v.SignalOff)
            };
            v.RightSignals = new[]
            {
                Light("SigFR", parent, new Vector3(sx, headY, L * 0.5f + 0.01f), sigSize, v.SignalOff),
                Light("SigRR", parent, new Vector3(sx, tailY, -L * 0.5f - 0.01f), sigSize, v.SignalOff)
            };
        }

        static MeshRenderer Box(string name, Transform parent, Vector3 pos, Vector3 size, Material m)
            => PrimitiveFactory.Box(name, parent, pos, size, m).GetComponent<MeshRenderer>();

        static MeshRenderer Light(string name, Transform parent, Vector3 pos, Vector3 size, Material m)
        {
            var r = Box(name, parent, pos, size, m);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return r;
        }

        static Transform Wheel(string name, Transform parent, Vector3 pos, float radius, float width, Material m)
        {
            var go = PrimitiveFactory.Cylinder(name, parent, pos, Quaternion.Euler(0f, 0f, 90f), radius, width, m);
            return go.transform;
        }
    }
}

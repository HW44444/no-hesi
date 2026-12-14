using System.Collections.Generic;
using NoHesi.Core;
using NoHesi.Traffic;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Keeps simple unlit shapes on the Minimap layer that only the MinimapCamera renders: a triangle for
    /// the player (points along the heading), quads for every active traffic vehicle (TrafficManager.Active
    /// when a manager exists), quads for police bodies (colliders on the Police layer found with a
    /// non-allocating overlap around the player) and a LineRenderer strip along the road centreline from
    /// IRoadNetwork.GetCenterline. Marker pools are built once; the per-frame loop allocates nothing.
    /// </summary>
    [DefaultExecutionOrder(315)]
    public sealed class MinimapMarkers : MonoBehaviour
    {
        [Header("Markers")]
        [Tooltip("Height of the markers above the player's ground level (m); must stay below the minimap camera.")] public float markerHeightM = 6f;
        [Tooltip("Player triangle size (m).")] public float playerSizeM = 9f;
        [Tooltip("Traffic quad size (m).")] public float trafficSizeM = 6f;
        [Tooltip("Police quad size (m).")] public float policeSizeM = 8f;
        [Tooltip("Traffic markers pooled at start (TrafficManager.maxVehicles is a good value).")] public int maxTrafficMarkers = 128;
        [Tooltip("Police markers pooled at start.")] public int maxPoliceMarkers = 16;
        [Tooltip("Radius around the player in which police bodies are looked up (m).")] public float policeScanRadiusM = 700f;
        [Tooltip("Colour of the player marker.")] public Color playerColor = new Color(1f, 1f, 1f, 1f);
        [Tooltip("Colour of traffic markers.")] public Color trafficColor = new Color(1f, 0.8f, 0.2f, 1f);
        [Tooltip("Colour of police markers.")] public Color policeColor = new Color(0.3f, 0.5f, 1f, 1f);
        [Tooltip("Seconds between attempts to find the TrafficManager while none is known.")] public float managerRetryS = 1f;

        [Header("Road strip")]
        [Tooltip("Draw the road centreline from IRoadNetwork on the minimap.")] public bool drawRoad = true;
        [Tooltip("Road shown behind the player (m).")] public float roadBehindM = 200f;
        [Tooltip("Road shown ahead of the player (m).")] public float roadAheadM = 1100f;
        [Tooltip("Centreline sample step (m).")] public float roadStepM = 10f;
        [Tooltip("Seconds between centreline refreshes.")] public float roadRefreshS = 0.25f;
        [Tooltip("Width of the strip (m) – roughly the carriageway width.")] public float roadWidthM = 16f;
        [Tooltip("Colour of the road strip.")] public Color roadColor = new Color(0.45f, 0.47f, 0.52f, 1f);

        public int ActiveTrafficMarkers { get; private set; }
        public int ActivePoliceMarkers { get; private set; }
        public int RoadPoints { get; private set; }
        public Transform PlayerMarker => playerMarker;

        Transform playerMarker;
        Transform[] trafficMarkers, policeMarkers;
        bool[] trafficActive, policeActive;
        LineRenderer road;
        List<Vector3> centerline;
        Collider[] policeHits;
        readonly HashSet<Transform> policeSeen = new HashSet<Transform>();
        TrafficManager traffic;
        float managerRetryAt, roadRefreshAt;
        Mesh triangleMesh;
        Material playerMat, trafficMat, policeMat, roadMat;

        void Awake()
        {
            maxTrafficMarkers = Mathf.Clamp(maxTrafficMarkers, 0, 1024);
            maxPoliceMarkers = Mathf.Clamp(maxPoliceMarkers, 0, 256);
            playerMat = CameraMaterials.UnlitOpaque(playerColor, "MinimapPlayer");
            trafficMat = CameraMaterials.UnlitOpaque(trafficColor, "MinimapTraffic");
            policeMat = CameraMaterials.UnlitOpaque(policeColor, "MinimapPolice");
            roadMat = CameraMaterials.UnlitOpaque(roadColor, "MinimapRoad");

            playerMarker = CreateTriangle("PlayerMarker", playerSizeM, playerMat);
            trafficMarkers = new Transform[maxTrafficMarkers];
            trafficActive = new bool[maxTrafficMarkers];
            for (int i = 0; i < maxTrafficMarkers; i++) trafficMarkers[i] = CreateQuad("TrafficMarker", trafficSizeM, trafficMat);
            policeMarkers = new Transform[maxPoliceMarkers];
            policeActive = new bool[maxPoliceMarkers];
            for (int i = 0; i < maxPoliceMarkers; i++) policeMarkers[i] = CreateQuad("PoliceMarker", policeSizeM, policeMat);
            policeHits = new Collider[Mathf.Max(8, maxPoliceMarkers * 4)];

            int roadCapacity = Mathf.CeilToInt((roadBehindM + roadAheadM) / Mathf.Max(1f, roadStepM)) + 4;
            centerline = new List<Vector3>(roadCapacity);
            if (drawRoad)
            {
                var go = new GameObject("RoadStrip");
                go.layer = Layers.Minimap;
                go.transform.SetParent(transform, false);
                road = go.AddComponent<LineRenderer>();
                road.useWorldSpace = true;
                road.alignment = LineAlignment.TransformZ;
                go.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);    // transform Z = up → flat strip facing the minimap camera
                if (roadMat.HasProperty("_Cull")) roadMat.SetFloat("_Cull", 0f);
                road.startWidth = road.endWidth = roadWidthM;
                road.numCornerVertices = 2;
                road.numCapVertices = 2;
                road.textureMode = LineTextureMode.Stretch;
                road.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                road.receiveShadows = false;
                road.sharedMaterial = roadMat;
                road.positionCount = 0;
            }
        }

        Transform CreateQuad(string name, float size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.layer = Layers.Minimap;
            CameraMaterials.MakeVisualOnly(go);
            go.transform.SetParent(transform, false);
            go.transform.localScale = new Vector3(size, size, 1f);
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);         // Quad faces −Z; pitch 90° → faces up
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            go.SetActive(false);
            return go.transform;
        }

        Transform CreateTriangle(string name, float size, Material mat)
        {
            if (triangleMesh == null)
            {
                var verts = new List<Vector3> { new Vector3(0f, 0f, 0.6f), new Vector3(0.45f, 0f, -0.4f), new Vector3(-0.45f, 0f, -0.4f) };
                var tris = new List<int> { 0, 1, 2 };            // clockwise seen from above → front face up (Unity is left-handed)
                triangleMesh = PrimitiveFactory.BuildMesh(verts, tris, null, "MinimapTriangle");
            }
            var go = PrimitiveFactory.MeshObject(name, transform, triangleMesh, mat, false, Layers.Minimap);
            CameraMaterials.MakeVisualOnly(go);
            go.transform.localScale = new Vector3(size, 1f, size);
            return go.transform;
        }

        void OnDestroy()
        {
            if (triangleMesh != null) Destroy(triangleMesh);
            if (playerMat != null) Destroy(playerMat);
            if (trafficMat != null) Destroy(trafficMat);
            if (policeMat != null) Destroy(policeMat);
            if (roadMat != null) Destroy(roadMat);
        }

        void LateUpdate()
        {
            var player = GameServices.Player;
            if (player == null) { playerMarker.gameObject.SetActive(false); return; }
            var pt = player.Transform;
            var pos = pt.position;
            float y = pos.y + markerHeightM;

            // Player triangle along the heading.
            if (!playerMarker.gameObject.activeSelf) playerMarker.gameObject.SetActive(true);
            var fwd = pt.forward;
            float heading = CameraRigMath.HeadingDeg(fwd.x, fwd.z);
            playerMarker.SetPositionAndRotation(new Vector3(pos.x, y, pos.z), Quaternion.Euler(0f, heading, 0f));

            UpdateTraffic(y);
            UpdatePolice(pos, y);
            UpdateRoad(pos, y);
        }

        void UpdateTraffic(float y)
        {
            if (traffic == null && Time.time >= managerRetryAt)
            {
                traffic = FindFirstObjectByType<TrafficManager>();
                managerRetryAt = Time.time + Mathf.Max(0.1f, managerRetryS);
            }
            int n = 0;
            if (traffic != null)
            {
                var active = traffic.Active;
                int count = Mathf.Min(active.Count, trafficMarkers.Length);
                for (int i = 0; i < count; i++)
                {
                    var v = active[i];
                    if (v == null) continue;
                    var p = v.transform.position;
                    var m = trafficMarkers[n];
                    m.position = new Vector3(p.x, y, p.z);
                    if (!trafficActive[n]) { m.gameObject.SetActive(true); trafficActive[n] = true; }
                    n++;
                }
            }
            for (int i = n; i < trafficMarkers.Length; i++)
                if (trafficActive[i]) { trafficMarkers[i].gameObject.SetActive(false); trafficActive[i] = false; }
            ActiveTrafficMarkers = n;
        }

        void UpdatePolice(Vector3 playerPos, float y)
        {
            int n = 0;
            if (policeMarkers.Length > 0)
            {
                int hits = Physics.OverlapSphereNonAlloc(playerPos, policeScanRadiusM, policeHits, 1 << Layers.Police, QueryTriggerInteraction.Ignore);
                policeSeen.Clear();
                for (int i = 0; i < hits && n < policeMarkers.Length; i++)
                {
                    var c = policeHits[i];
                    if (c == null) continue;
                    var root = c.attachedRigidbody != null ? c.attachedRigidbody.transform : c.transform;
                    if (!policeSeen.Add(root)) continue;
                    var p = root.position;
                    var m = policeMarkers[n];
                    m.position = new Vector3(p.x, y, p.z);
                    if (!policeActive[n]) { m.gameObject.SetActive(true); policeActive[n] = true; }
                    n++;
                }
            }
            for (int i = n; i < policeMarkers.Length; i++)
                if (policeActive[i]) { policeMarkers[i].gameObject.SetActive(false); policeActive[i] = false; }
            ActivePoliceMarkers = n;
        }

        void UpdateRoad(Vector3 playerPos, float y)
        {
            if (road == null || Time.time < roadRefreshAt) return;
            roadRefreshAt = Time.time + Mathf.Max(0.05f, roadRefreshS);
            var net = GameServices.Road;
            if (net == null) { if (road.positionCount != 0) road.positionCount = 0; RoadPoints = 0; return; }
            var sample = net.Sample(playerPos);
            if (!sample.Valid) return;
            centerline.Clear();
            net.GetCenterline(sample.DistanceAlong, roadBehindM, roadAheadM, Mathf.Max(1f, roadStepM), centerline);
            int n = centerline.Count;
            road.positionCount = n;
            float stripY = y - markerHeightM * 0.5f;
            for (int i = 0; i < n; i++)
            {
                var p = centerline[i];
                road.SetPosition(i, new Vector3(p.x, stripY, p.z));
            }
            RoadPoints = n;
        }
    }
}

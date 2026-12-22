using UnityEngine;
using UnityEngine.Rendering;
#if UNITY_6000_0_OR_NEWER
using PhysMat = UnityEngine.PhysicsMaterial;                    // Unity 6 renamed the type; the old name is a compile error there
#else
using PhysMat = UnityEngine.PhysicMaterial;                     // the compile check's Unity 2021.3 reference assemblies
#endif

namespace NoHesi.Environment
{
    /// <summary>Shared materials of the road, created once by the RoadNetwork.</summary>
    public sealed class RoadMaterials
    {
        public Material Asphalt, Concrete, Median, Verge, Marking, Chevron, TunnelWall, TunnelLight, Barrier, Structure;
    }

    /// <summary>
    /// Pooled GameObject hierarchy for one road segment: five mesh objects whose Mesh instances are
    /// reused between segments. Colliders sit on the surface, barriers and tunnel shell.
    /// </summary>
    public sealed class RoadSegmentView
    {
        public readonly GameObject Root;
        public readonly Mesh SurfaceMesh, MarkingsMesh, BarrierMesh, TunnelMesh, StructureMesh;
        public readonly MeshRenderer SurfaceRenderer, MarkingsRenderer, BarrierRenderer, TunnelRenderer, StructureRenderer;
        public readonly MeshCollider SurfaceCollider, BarrierCollider, TunnelCollider;
        readonly Material[] surfaceMats = new Material[3];
        readonly Material[] markingMats = new Material[3];
        readonly RoadMaterials materials;

        public int SegmentIndex = -1;
        public float StartDistance, EndDistance;
        public bool Active => Root.activeSelf;

        public RoadSegmentView(Transform parent, RoadMaterials mats, PhysMat physics)
        {
            materials = mats;
            Root = new GameObject("RoadSegment");
            Root.transform.SetParent(parent, false);
            Root.layer = Layers.Road;
            Root.tag = Tags.Road;

            SurfaceMesh = NewMesh("RoadSurface");
            MarkingsMesh = NewMesh("RoadMarkings");
            BarrierMesh = NewMesh("RoadBarriers");
            TunnelMesh = NewMesh("RoadTunnel");
            StructureMesh = NewMesh("RoadStructure");

            surfaceMats[0] = mats.Asphalt; surfaceMats[1] = mats.Median; surfaceMats[2] = mats.Verge;
            markingMats[0] = mats.Marking; markingMats[1] = mats.Chevron; markingMats[2] = mats.TunnelLight;

            SurfaceRenderer = Make("Surface", SurfaceMesh, surfaceMats, Layers.Road, Tags.Road, true, physics, out SurfaceCollider);
            MarkingsRenderer = Make("Markings", MarkingsMesh, markingMats, Layers.Road, Tags.Road, false, null, out _);
            BarrierRenderer = Make("Barriers", BarrierMesh, new[] { mats.Barrier }, Layers.Environment, Tags.Road, true, physics, out BarrierCollider);
            TunnelRenderer = Make("Tunnel", TunnelMesh, new[] { mats.TunnelWall }, Layers.Environment, Tags.Road, true, physics, out TunnelCollider);
            StructureRenderer = Make("Structure", StructureMesh, new[] { mats.Structure }, Layers.Environment, Tags.Road, false, null, out _);
            Root.SetActive(false);
        }

        static Mesh NewMesh(string name)
        {
            var m = new Mesh { name = name, indexFormat = IndexFormat.UInt32 };
            m.MarkDynamic();
            return m;
        }

        MeshRenderer Make(string name, Mesh mesh, Material[] mats, int layer, string tag, bool collider, PhysMat physics, out MeshCollider mc)
        {
            var go = new GameObject(name);
            go.layer = layer;
            go.tag = tag;
            go.transform.SetParent(Root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = mats;
            r.shadowCastingMode = ShadowCastingMode.On;
            r.receiveShadows = true;
            mc = null;
            if (collider)
            {
                mc = go.AddComponent<MeshCollider>();
                mc.sharedMaterial = physics;
            }
            return r;
        }

        /// <summary>Marks the view as holding a segment; meshes are filled by the builder before Apply.</summary>
        public void Assign(int segmentIndex, float start, float end, bool concreteDeck)
        {
            SegmentIndex = segmentIndex;
            StartDistance = start;
            EndDistance = end;
            Root.name = "RoadSegment " + segmentIndex;
            surfaceMats[0] = concreteDeck ? materials.Concrete : materials.Asphalt;
            SurfaceRenderer.sharedMaterials = surfaceMats;
        }

        /// <summary>Re-cooks the colliders after the meshes were rewritten and shows the segment.</summary>
        public void Apply()
        {
            Recook(SurfaceCollider, SurfaceMesh);
            Recook(BarrierCollider, BarrierMesh);
            Recook(TunnelCollider, TunnelMesh);
            TunnelRenderer.enabled = TunnelMesh.vertexCount > 0;
            TunnelCollider.enabled = TunnelMesh.vertexCount > 0;
            StructureRenderer.enabled = StructureMesh.vertexCount > 0;
            Root.SetActive(true);
        }

        static void Recook(MeshCollider mc, Mesh mesh)
        {
            mc.sharedMesh = null;
            if (mesh.vertexCount > 0) mc.sharedMesh = mesh;
        }

        public void Release()
        {
            SegmentIndex = -1;
            Root.SetActive(false);
        }

        public void Destroy()
        {
            Object.Destroy(SurfaceMesh); Object.Destroy(MarkingsMesh); Object.Destroy(BarrierMesh); Object.Destroy(TunnelMesh); Object.Destroy(StructureMesh);
            if (Root != null) Object.Destroy(Root);
        }
    }
}

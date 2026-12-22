using System.Collections.Generic;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Builds placeholder visuals from primitives with shared URP materials. Every procedural
    /// mesh in the game goes through here so swapping in real art means replacing one place.
    /// </summary>
    public static class PrimitiveFactory
    {
        // Keyed by every parameter: two requests share a material only when they would build the same one.
        static readonly Dictionary<(Color color, float smoothness, float metallic), Material> litCache = new Dictionary<(Color, float, float), Material>();
        static readonly Dictionary<(Color color, float intensity), Material> emissiveCache = new Dictionary<(Color, float), Material>();
        static Shader litShader;

        public static Shader LitShader
        {
            get
            {
                if (litShader == null)
                {
                    litShader = Shader.Find("Universal Render Pipeline/Lit");
                    if (litShader == null) litShader = Shader.Find("Universal Render Pipeline/Simple Lit");
                    if (litShader == null) litShader = Shader.Find("Standard");
                    if (litShader == null) litShader = Shader.Find("Diffuse");
                }
                return litShader;
            }
        }

        /// <summary>Shared lit material for a colour, smoothness and metallic value (one instance per distinct combination; do not modify it).</summary>
        public static Material Lit(Color color, float smoothness = 0.4f, float metallic = 0f)
        {
            var key = (color, smoothness, metallic);
            if (litCache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(LitShader) { name = $"Lit {ColorUtility.ToHtmlStringRGB(color)}" };
            SetColor(m, color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            litCache[key] = m;
            return m;
        }

        /// <summary>Shared emissive material for a colour and emission intensity (one instance per distinct combination; do not modify it).</summary>
        public static Material Emissive(Color color, float intensity = 2f)
        {
            var key = (color, intensity);
            if (emissiveCache.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(LitShader) { name = $"Emissive {ColorUtility.ToHtmlStringRGB(color)}" };
            SetColor(m, new Color(color.r * 0.2f, color.g * 0.2f, color.b * 0.2f, color.a));
            m.EnableKeyword("_EMISSION");
            if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", color * intensity);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            emissiveCache[key] = m;
            return m;
        }

        static void SetColor(Material m, Color c)
        {
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        }

        public static GameObject Box(string name, Transform parent, Vector3 localPos, Vector3 size, Material mat, bool collider = false, int layer = 0)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Setup(go, name, parent, localPos, Quaternion.identity, size, mat, collider, layer);
            return go;
        }

        public static GameObject Cylinder(string name, Transform parent, Vector3 localPos, Quaternion localRot, float radius, float length, Material mat, bool collider = false, int layer = 0)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Setup(go, name, parent, localPos, localRot, new Vector3(radius * 2f, length * 0.5f, radius * 2f), mat, collider, layer);
            return go;
        }

        public static GameObject Sphere(string name, Transform parent, Vector3 localPos, float radius, Material mat, bool collider = false, int layer = 0)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Setup(go, name, parent, localPos, Quaternion.identity, Vector3.one * radius * 2f, mat, collider, layer);
            return go;
        }

        public static GameObject Capsule(string name, Transform parent, Vector3 localPos, Quaternion localRot, float radius, float height, Material mat, bool collider = false, int layer = 0)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Setup(go, name, parent, localPos, localRot, new Vector3(radius * 2f, height * 0.5f, radius * 2f), mat, collider, layer);
            return go;
        }

        static void Setup(GameObject go, string name, Transform parent, Vector3 localPos, Quaternion localRot, Vector3 scale, Material mat, bool collider, int layer)
        {
            go.name = name;
            go.layer = layer;
            if (!collider) RemoveCollider(go);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = scale;
            var r = go.GetComponent<MeshRenderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
        }

        /// <summary>
        /// Takes the collider CreatePrimitive added off a visual-only primitive. Object.Destroy only acts after the
        /// current Update, and the physics step of the frame runs before that, so the collider is switched off
        /// first: a disabled collider takes no part in the simulation, makes no contacts and adds nothing to its
        /// rigidbody's mass properties. Outside play mode (editor tooling) it is removed on the spot.
        /// </summary>
        static void RemoveCollider(GameObject go)
        {
            var c = go.GetComponent<Collider>();
            if (c == null) return;
            c.enabled = false;
            if (Application.isPlaying) Object.Destroy(c); else Object.DestroyImmediate(c);
        }

        /// <summary>Builds a mesh from vertex/triangle lists with normals recalculated.</summary>
        public static Mesh BuildMesh(List<Vector3> verts, List<int> tris, List<Vector2> uvs = null, string name = "ProceduralMesh")
        {
            var m = new Mesh { name = name };
            if (verts.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(verts);
            if (uvs != null && uvs.Count == verts.Count) m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        public static GameObject MeshObject(string name, Transform parent, Mesh mesh, Material mat, bool collider, int layer)
        {
            var go = new GameObject(name);
            go.layer = layer;
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            if (collider) go.AddComponent<MeshCollider>().sharedMesh = mesh;
            return go;
        }
    }
}

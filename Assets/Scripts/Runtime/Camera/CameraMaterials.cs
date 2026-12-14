using UnityEngine;
using UnityEngine.Rendering;

namespace NoHesi
{
    /// <summary>
    /// Unlit material helpers for the camera-side visuals (helmet overlay quads, minimap markers,
    /// speed-line particles). Shaders are found by name with URP first and built-in fallbacks, like
    /// PrimitiveFactory; the tint helper copes with the different colour property names.
    /// </summary>
    public static class CameraMaterials
    {
        static Shader unlitTransparentShader, unlitOpaqueShader, particleShader;

        static Shader FindFirst(params string[] names)
        {
            foreach (var n in names)
            {
                var s = Shader.Find(n);
                if (s != null) return s;
            }
            return null;
        }

        /// <summary>Alpha-blended unlit shader (URP Unlit configured transparent, else Sprites/Default, else Unlit/Transparent).</summary>
        public static Shader UnlitTransparentShader
        {
            get
            {
                if (unlitTransparentShader == null)
                    unlitTransparentShader = FindFirst("Universal Render Pipeline/Unlit", "Sprites/Default", "Unlit/Transparent", "Legacy Shaders/Transparent/Diffuse", "Standard");
                return unlitTransparentShader;
            }
        }

        public static Shader UnlitOpaqueShader
        {
            get
            {
                if (unlitOpaqueShader == null)
                    unlitOpaqueShader = FindFirst("Universal Render Pipeline/Unlit", "Unlit/Color", "Unlit/Texture", "Standard");
                return unlitOpaqueShader;
            }
        }

        public static Shader ParticleShader
        {
            get
            {
                if (particleShader == null)
                    particleShader = FindFirst("Universal Render Pipeline/Particles/Unlit", "Legacy Shaders/Particles/Additive", "Particles/Standard Unlit", "Sprites/Default");
                return particleShader;
            }
        }

        /// <summary>Creates a transparent, non-shadowing unlit material tinted with 'color' (alpha respected).</summary>
        public static Material UnlitTransparent(Color color, Texture texture = null, string name = "CameraUnlitTransparent")
        {
            var m = new Material(UnlitTransparentShader) { name = name };
            ConfigureTransparent(m);
            if (texture != null) m.mainTexture = texture;
            SetTint(m, color);
            return m;
        }

        /// <summary>Creates an opaque unlit material (minimap markers).</summary>
        public static Material UnlitOpaque(Color color, string name = "CameraUnlitOpaque")
        {
            var m = new Material(UnlitOpaqueShader) { name = name };
            SetTint(m, color);
            m.SetShaderPassEnabled("ShadowCaster", false);
            return m;
        }

        /// <summary>Creates an additive/alpha particle material for the speed lines.</summary>
        public static Material Particle(Color color)
        {
            var m = new Material(ParticleShader) { name = "SpeedLines" };
            ConfigureTransparent(m);
            SetTint(m, color);
            return m;
        }

        /// <summary>URP Unlit / Lit expose the surface type as float properties and keywords; set the lot so the material blends.</summary>
        public static void ConfigureTransparent(Material m)
        {
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 0f);
            if (m.HasProperty("_Mode")) m.SetFloat("_Mode", 2f);          // built-in Standard: Fade
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.EnableKeyword("_ALPHABLEND_ON");
            m.DisableKeyword("_ALPHATEST_ON");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)RenderQueue.Transparent + 50;
            m.SetShaderPassEnabled("ShadowCaster", false);
            m.SetShaderPassEnabled("DepthOnly", false);
        }

        /// <summary>Returns true when the material has a colour property this helper can drive (otherwise use vertex colours).</summary>
        public static bool HasTint(Material m) => m != null && (m.HasProperty("_BaseColor") || m.HasProperty("_Color") || m.HasProperty("_TintColor"));

        public static void SetTint(Material m, Color c)
        {
            if (m == null) return;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_TintColor")) m.SetColor("_TintColor", c);
        }

        /// <summary>Strips the collider and shadow flags from a primitive used as a pure visual.</summary>
        public static void MakeVisualOnly(GameObject go)
        {
            var c = go.GetComponent<Collider>();
            if (c != null) Object.Destroy(c);
            var r = go.GetComponent<Renderer>();
            if (r != null)
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
        }
    }
}

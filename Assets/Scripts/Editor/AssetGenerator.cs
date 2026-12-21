using System.Collections.Generic;
using System.IO;
using NoHesi.Core;
using NoHesi.Progression;
using NoHesi.Scenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_RENDER_PIPELINE_UNIVERSAL
using UnityEngine.Rendering.Universal;
#endif

namespace NoHesi.EditorTools
{
    /// <summary>
    /// Editor menu items that (re)generate the project's data assets and scenes from code so that nothing in the
    /// repository depends on hand-made Unity assets:
    /// <list type="bullet">
    /// <item>No Hesi/Generate Catalog Assets: one BikeSpecAsset per Core BikeCatalog bike under Assets/Data/Bikes, the
    /// CatalogAsset at Resources/NoHesiCatalog and the default InputBindings at Resources/InputBindings (both are what
    /// the runtime probes by name). Existing assets are updated in place so their GUIDs survive.</item>
    /// <item>No Hesi/Rebuild Scenes: writes the five scenes (one GameObject with the bootstrap each) with
    /// EditorSceneManager and registers them in the build settings, as a safety net for the hand-written YAML.</item>
    /// <item>No Hesi/Regenerate URP Assets: rebuilds the three quality-tier pipeline assets and the renderer through the
    /// URP API (only when the URP package is installed), keeping the GUIDs the project settings reference.</item>
    /// </list>
    /// </summary>
    public static class AssetGenerator
    {
        public const string BikesFolder = "Assets/Data/Bikes";
        public const string ResourcesFolder = "Assets/Resources";
        public const string CatalogPath = ResourcesFolder + "/" + CatalogAsset.ResourceName + ".asset";
        public const string BindingsPath = ResourcesFolder + "/InputBindings.asset";
        public const string ScenesFolder = "Assets/Scenes";
        public const string SettingsFolder = "Assets/Settings";

        /// <summary>Scene name, bootstrap type, in build order.</summary>
        public static readonly (string name, System.Type bootstrap)[] Scenes =
        {
            ("Boot", typeof(BootBootstrap)),
            ("MainMenu", typeof(MainMenuBootstrap)),
            ("Gameplay", typeof(GameplayBootstrap)),
            ("Shop", typeof(ShopBootstrap)),
            ("PhysicsTest", typeof(PhysicsTestBootstrap)),
        };

        // ------------------------------------------------------------------ catalog + bindings

        [MenuItem("No Hesi/Generate Catalog Assets")]
        public static void GenerateCatalogAssets()
        {
            EnsureFolder(BikesFolder);
            EnsureFolder(ResourcesFolder);

            var catalog = AssetDatabase.LoadAssetAtPath<CatalogAsset>(CatalogPath);
            bool newCatalog = catalog == null;
            if (newCatalog) catalog = ScriptableObject.CreateInstance<CatalogAsset>();
            catalog.name = CatalogAsset.ResourceName;
            if (catalog.bikes == null) catalog.bikes = new List<BikeSpecAsset>();
            catalog.bikes.Clear();

            var all = BikeCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                var spec = all[i];
                string path = BikesFolder + "/" + SafeFileName(spec.id) + ".asset";
                var asset = AssetDatabase.LoadAssetAtPath<BikeSpecAsset>(path);
                if (asset == null)
                {
                    asset = BikeSpecAsset.Create(spec);
                    AssetDatabase.CreateAsset(asset, path);
                }
                else
                {
                    asset.FromSpec(spec);
                    EditorUtility.SetDirty(asset);
                }
                asset.name = spec.id;
                catalog.bikes.Add(asset);
            }

            if (newCatalog) AssetDatabase.CreateAsset(catalog, CatalogPath);
            else EditorUtility.SetDirty(catalog);

            var bindings = AssetDatabase.LoadAssetAtPath<InputBindings>(BindingsPath);
            if (bindings == null)
            {
                bindings = InputBindings.CreateDefault();
                bindings.name = "InputBindings";
                AssetDatabase.CreateAsset(bindings, BindingsPath);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[No Hesi] Catalog assets written: " + all.Count + " bikes under " + BikesFolder + ", " + CatalogPath + ", " + BindingsPath);
        }

        // ------------------------------------------------------------------ scenes

        [MenuItem("No Hesi/Rebuild Scenes")]
        public static void RebuildScenes()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EnsureFolder(ScenesFolder);
            var buildScenes = new List<EditorBuildSettingsScene>(Scenes.Length);
            for (int i = 0; i < Scenes.Length; i++)
            {
                string path = ScenesFolder + "/" + Scenes[i].name + ".unity";
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var go = new GameObject(Scenes[i].bootstrap.Name);
                go.AddComponent(Scenes[i].bootstrap);
                SceneManager.MoveGameObjectToScene(go, scene);
                if (!EditorSceneManager.SaveScene(scene, path))
                {
                    Debug.LogError("[No Hesi] Could not save " + path);
                    continue;
                }
                buildScenes.Add(new EditorBuildSettingsScene(path, true));
            }
            EditorBuildSettings.scenes = buildScenes.ToArray();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorSceneManager.OpenScene(ScenesFolder + "/Boot.unity", OpenSceneMode.Single);
            Debug.Log("[No Hesi] Rebuilt " + buildScenes.Count + " scenes and registered them in the build settings.");
        }

        // ------------------------------------------------------------------ URP

        [MenuItem("No Hesi/Regenerate URP Assets")]
        public static void RegenerateUrpAssets()
        {
#if UNITY_RENDER_PIPELINE_UNIVERSAL
            EnsureFolder(SettingsFolder);
            string rendererPath = SettingsFolder + "/URP-Renderer.asset";
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
            if (renderer == null)
            {
                renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                renderer.name = "URP-Renderer";
                AssetDatabase.CreateAsset(renderer, rendererPath);
            }
            renderer.renderingMode = RenderingMode.ForwardPlus;
            EditorUtility.SetDirty(renderer);

            WriteTier("URP-Low", renderer, 40f, 1, 1, false, 0.85f, false);
            WriteTier("URP-Medium", renderer, 80f, 2, 2, true, 1f, true);
            WriteTier("URP-High", renderer, 150f, 4, 4, true, 1f, true);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[No Hesi] URP assets regenerated under " + SettingsFolder);
#else
            Debug.LogWarning("[No Hesi] The Universal Render Pipeline package is not installed; the hand-written URP assets in " + SettingsFolder + " are left as they are.");
#endif
        }

#if UNITY_RENDER_PIPELINE_UNIVERSAL
        static void WriteTier(string name, UniversalRendererData renderer, float shadowDistance, int cascades, int msaa, bool hdr, float renderScale, bool softShadows)
        {
            string path = SettingsFolder + "/" + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
            var fresh = UniversalRenderPipelineAsset.Create(renderer);
            fresh.name = name;
            fresh.shadowDistance = shadowDistance;
            fresh.shadowCascadeCount = cascades;
            fresh.msaaSampleCount = msaa;
            fresh.supportsHDR = hdr;
            fresh.renderScale = renderScale;
            fresh.supportsCameraDepthTexture = true;
            fresh.useSRPBatcher = true;
            // UniversalRenderPipelineAsset.supportsSoftShadows has an internal setter (URP 12+), so the value goes through
            // the serialized field; this happens before CreateAsset/CopySerialized so the written asset carries it.
            var serialized = new SerializedObject(fresh);
            var soft = serialized.FindProperty("m_SoftShadowsSupported");
            if (soft != null)
            {
                soft.boolValue = softShadows;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            else
            {
                Debug.LogWarning("[No Hesi] " + name + ": this URP version has no m_SoftShadowsSupported field; soft shadows keep the package default.");
            }
            if (existing == null)
            {
                AssetDatabase.CreateAsset(fresh, path);
            }
            else
            {
                // Copy into the existing object so the GUID that QualitySettings/GraphicsSettings reference is kept.
                EditorUtility.CopySerialized(fresh, existing);
                existing.name = name;
                EditorUtility.SetDirty(existing);
                Object.DestroyImmediate(fresh);
            }
        }
#endif

        // ------------------------------------------------------------------ shaders

        /// <summary>
        /// Shaders that code-created materials look up with Shader.Find under URP; they must be in Always Included Shaders
        /// for builds. The committed ProjectSettings/GraphicsSettings.asset lists exactly these, so registering them again
        /// changes nothing.
        /// </summary>
        public static readonly string[] RequiredShaders =
        {
            "Universal Render Pipeline/Lit",
            "Universal Render Pipeline/Simple Lit",
            "Universal Render Pipeline/Unlit",
            "Universal Render Pipeline/Particles/Unlit",
            "Universal Render Pipeline/Particles/Lit",
            "Sprites/Default",
            "Skybox/Procedural",
        };

        /// <summary>
        /// Built-in pipeline shaders the runtime falls back to when the URP shaders do not exist. They are registered
        /// only in a project without URP: with URP present they are never selected, and Always Included compiles every
        /// variant of a shader into the player (very slow for Standard).
        /// </summary>
        public static readonly string[] BuiltinFallbackShaders =
        {
            "Standard",
            "Unlit/Transparent",
            "Unlit/Color",
            "Particles/Standard Unlit",
        };

        /// <summary>
        /// Adds every <see cref="RequiredShaders"/> entry that exists to GraphicsSettings' Always Included Shaders (idempotent).
        /// The committed ProjectSettings/GraphicsSettings.asset already lists them; this keeps the list complete when the
        /// package layout changes (and adds <see cref="BuiltinFallbackShaders"/> in a project without URP), and
        /// <see cref="AlwaysIncludedShadersPreprocessor"/> runs it before every player build, including File &gt; Build.
        /// </summary>
        [MenuItem("No Hesi/Register Always Included Shaders")]
        public static void RegisterAlwaysIncludedShaders()
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (assets == null || assets.Length == 0 || assets[0] == null)
            {
                Debug.LogError("[No Hesi] Could not load ProjectSettings/GraphicsSettings.asset");
                return;
            }
            var so = new SerializedObject(assets[0]);
            var list = so.FindProperty("m_AlwaysIncludedShaders");
            if (list == null || !list.isArray)
            {
                Debug.LogError("[No Hesi] GraphicsSettings has no m_AlwaysIncludedShaders array");
                return;
            }
            int added = 0, missing = 0;
            RegisterShaders(list, RequiredShaders, ref added, ref missing);
            if (Shader.Find(RequiredShaders[0]) == null) RegisterShaders(list, BuiltinFallbackShaders, ref added, ref missing);
            if (added > 0)
            {
                so.ApplyModifiedProperties();
                AssetDatabase.SaveAssets();
            }
            Debug.Log("[No Hesi] Always Included Shaders: " + added + " added, " + missing + " not found in this project (fallbacks are used at runtime).");
        }

        static void RegisterShaders(SerializedProperty list, string[] names, ref int added, ref int missing)
        {
            for (int i = 0; i < names.Length; i++)
            {
                var shader = Shader.Find(names[i]);
                if (shader == null) { missing++; continue; }
                bool present = false;
                for (int j = 0; j < list.arraySize; j++)
                {
                    if (list.GetArrayElementAtIndex(j).objectReferenceValue == shader) { present = true; break; }
                }
                if (present) continue;
                list.InsertArrayElementAtIndex(list.arraySize);
                list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
                added++;
            }
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Creates every missing folder of an "Assets/..." path.</summary>
        public static void EnsureFolder(string assetPath)
        {
            string[] parts = assetPath.Replace('\\', '/').Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        static string SafeFileName(string id)
        {
            if (string.IsNullOrEmpty(id)) return "bike";
            var invalid = Path.GetInvalidFileNameChars();
            var chars = id.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                for (int j = 0; j < invalid.Length; j++) if (chars[i] == invalid[j]) { chars[i] = '_'; break; }
            }
            return new string(chars);
        }
    }
}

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
    /// <item>No Hesi/Generate Build Support Assets: the assets a player build needs because every material and the UI
    /// panel are created in code, so nothing else references their shaders: one template material per shader variant
    /// in use under Resources/ShaderVariants, and a PanelSettings asset that carries UI Toolkit's runtime shaders.</item>
    /// <item>No Hesi/Configure Shader Inclusion: keeps Always Included Shaders down to the two small shaders that need
    /// it and makes the fog variants survive stripping. Both of the last two run before every player build.</item>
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
        public const string ShaderVariantsFolder = ResourcesFolder + "/" + BootstrapUtil.ShaderVariantsResourceFolder;
        public const string PanelSettingsPath = ResourcesFolder + "/" + BootstrapUtil.PanelSettingsResource + ".asset";
        /// <summary>Resources name of the runtime theme the UI area ships (Assets/Resources/UnityDefaultRuntimeTheme.tss).</summary>
        public const string ThemeResource = "UnityDefaultRuntimeTheme";
        /// <summary>GUID of the URP package's PostProcessData asset (the one Assets/Settings/URP-Renderer.asset references).</summary>
        public const string PostProcessDataGuid = "41439944d30ece34e96484bdb6645b55";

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
            EnsurePostProcessData(renderer);
            EditorUtility.SetDirty(renderer);

            // The same per-tier values as the committed assets (Docs/areas/Scenes.md): shadow distance, cascades, MSAA,
            // HDR, render scale, soft shadows, main light shadow map, additional light shadows, per-object light limit.
            WriteTier("URP-Low", renderer, 40f, 1, 1, false, 0.85f, false, 1024, false, 4);
            WriteTier("URP-Medium", renderer, 80f, 2, 2, true, 1f, true, 2048, false, 8);
            WriteTier("URP-High", renderer, 150f, 4, 4, true, 1f, true, 4096, true, 8);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[No Hesi] URP assets regenerated under " + SettingsFolder);
#else
            Debug.LogWarning("[No Hesi] The Universal Render Pipeline package is not installed; the hand-written URP assets in " + SettingsFolder + " are left as they are.");
#endif
        }

#if UNITY_RENDER_PIPELINE_UNIVERSAL
        /// <summary>
        /// A renderer created with CreateInstance has no post-process resources, and without them the motion blur volume
        /// does nothing. Points the serialized field at the package's PostProcessData asset when it is empty.
        /// </summary>
        static void EnsurePostProcessData(UniversalRendererData renderer)
        {
            var serialized = new SerializedObject(renderer);
            var prop = serialized.FindProperty("postProcessData");
            if (prop == null)
            {
                Debug.LogWarning("[No Hesi] This URP version's renderer data has no postProcessData field; post-processing resources are left to the package.");
                return;
            }
            if (prop.objectReferenceValue != null) return;
            string path = AssetDatabase.GUIDToAssetPath(PostProcessDataGuid);
            var data = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadMainAssetAtPath(path);
            if (data == null)
            {
                Debug.LogWarning("[No Hesi] The URP package's PostProcessData asset (guid " + PostProcessDataGuid + ") was not found; assign Post Process Data on " + renderer.name + " by hand or motion blur has no effect.");
                return;
            }
            prop.objectReferenceValue = data;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        static void WriteTier(string name, UniversalRendererData renderer, float shadowDistance, int cascades, int msaa, bool hdr, float renderScale, bool softShadows,
            int mainLightShadowmapResolution, bool additionalLightShadows, int additionalLightsPerObject)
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
            // These have internal setters or none (URP 12+), so they go through the serialized fields; this happens
            // before CreateAsset/CopySerialized so the written asset carries them.
            var serialized = new SerializedObject(fresh);
            SetSerialized(serialized, name, "m_SoftShadowsSupported", softShadows);
            SetSerialized(serialized, name, "m_MainLightShadowmapResolution", mainLightShadowmapResolution);
            SetSerialized(serialized, name, "m_AdditionalLightShadowsSupported", additionalLightShadows);
            SetSerialized(serialized, name, "m_AdditionalLightsPerObjectLimit", additionalLightsPerObject);
            serialized.ApplyModifiedPropertiesWithoutUndo();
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

        static void SetSerialized(SerializedObject serialized, string assetName, string field, bool value)
        {
            var prop = serialized.FindProperty(field);
            if (prop != null) prop.boolValue = value;
            else Debug.LogWarning("[No Hesi] " + assetName + ": this URP version has no " + field + " field; it keeps the package default.");
        }

        static void SetSerialized(SerializedObject serialized, string assetName, string field, int value)
        {
            var prop = serialized.FindProperty(field);
            if (prop != null) prop.intValue = value;
            else Debug.LogWarning("[No Hesi] " + assetName + ": this URP version has no " + field + " field; it keeps the package default.");
        }
#endif

        // ------------------------------------------------------------------ shaders

        public const string UrpLit = "Universal Render Pipeline/Lit";
        public const string UrpUnlit = "Universal Render Pipeline/Unlit";
        public const string UrpParticlesUnlit = "Universal Render Pipeline/Particles/Unlit";

        /// <summary>
        /// Shaders that stay in Always Included Shaders: small ones with no shader_feature variants to speak of that
        /// code-created materials find by name (the weather's sky; the last fallback of the particle materials).
        /// </summary>
        public static readonly string[] RequiredShaders =
        {
            "Sprites/Default",
            "Skybox/Procedural",
        };

        /// <summary>
        /// Shaders that must NOT be in Always Included Shaders. That list compiles every shader_feature combination of
        /// a shader into the player, and URP Lit alone has more than a dozen local features on top of the lighting
        /// multi_compiles: builds take hours or run out of memory. The variants the game draws are kept by the
        /// template materials of <see cref="GenerateShaderVariantTemplates"/> instead; Simple Lit and Particles/Lit
        /// are not drawn at all.
        /// </summary>
        public static readonly string[] VariantHeavyShaders =
        {
            UrpLit,
            "Universal Render Pipeline/Simple Lit",
            UrpUnlit,
            UrpParticlesUnlit,
            "Universal Render Pipeline/Particles/Lit",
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

        /// <summary>Everything a player build needs that nothing in the project references: run by the build preprocessor and the build script.</summary>
        public static void PrepareBuild()
        {
            bool templates = GenerateBuildSupportAssetsInternal();
            ConfigureShaderInclusion(templates);
        }

        [MenuItem("No Hesi/Generate Build Support Assets")]
        public static void GenerateBuildSupportAssets()
        {
            GenerateBuildSupportAssetsInternal();
        }

        static bool GenerateBuildSupportAssetsInternal()
        {
            bool templates = GenerateShaderVariantTemplates();
            EnsurePanelSettingsAsset();
            // SaveAssets writes and re-imports what changed; no Refresh, this also runs inside a build's preprocess step.
            AssetDatabase.SaveAssets();
            if (templates) VerifyShaderVariantTemplates();
            return templates;
        }

        // ---- shader variant templates

        struct VariantTemplate
        {
            public string Name;
            public string UsedBy;
            public Material Material;
        }

        static readonly Color TemplateColor = new Color(0.5f, 0.5f, 0.5f, 1f);

        /// <summary>
        /// One material per shader + keyword combination the runtime creates in code. The build keeps the
        /// shader_feature variants that materials in the build use, and a material under Resources is in the build;
        /// its shader is included with it, so Shader.Find keeps working. Where the runtime has a public factory the
        /// template is made by that factory, so it cannot drift; the two private ones (rain, sparks) are mirrored here.
        /// </summary>
        static List<VariantTemplate> BuildVariantTemplates()
        {
            var list = new List<VariantTemplate>(8);
            // PrimitiveFactory caches its materials per colour: the templates are copies, the cached originals are dropped.
            var lit = PrimitiveFactory.Lit(TemplateColor);
            list.Add(new VariantTemplate { Name = "LitOpaque", UsedBy = "PrimitiveFactory.Lit: road, city, vehicles, bike, rider", Material = new Material(lit) });
            Object.DestroyImmediate(lit);
            var emissive = PrimitiveFactory.Emissive(TemplateColor);
            list.Add(new VariantTemplate { Name = "LitEmissive", UsedBy = "PrimitiveFactory.Emissive: lane markings, neon, lamps; the ocean", Material = new Material(emissive) });
            Object.DestroyImmediate(emissive);
            list.Add(new VariantTemplate { Name = "UnlitOpaque", UsedBy = "CameraMaterials.UnlitOpaque: minimap markers", Material = CameraMaterials.UnlitOpaque(TemplateColor) });
            list.Add(new VariantTemplate { Name = "UnlitTransparent", UsedBy = "CameraMaterials.UnlitTransparent: camera overlays", Material = CameraMaterials.UnlitTransparent(TemplateColor) });
            list.Add(new VariantTemplate { Name = "ParticlesTransparent", UsedBy = "CameraMaterials.Particle: speed lines", Material = CameraMaterials.Particle(TemplateColor) });

            var particles = Shader.Find(UrpParticlesUnlit);
            if (particles != null)
            {
                // RainEffects.MakeParticleMaterial (rain and spray): blend state through properties, no keyword enabled.
                list.Add(new VariantTemplate { Name = "ParticlesPlain", UsedBy = "RainEffects: rain and wheel spray", Material = new Material(particles) });
                // BikeDamageVisual.SparkMaterial: the emission keyword on an otherwise plain particle material.
                var sparks = new Material(particles);
                sparks.EnableKeyword("_EMISSION");
                if (sparks.HasProperty("_EmissionColor")) sparks.SetColor("_EmissionColor", TemplateColor * 3f);
                // URP's material validation on import derives _EMISSION from these two; without them it would switch the keyword off.
                if (sparks.HasProperty("_EmissionEnabled")) sparks.SetFloat("_EmissionEnabled", 1f);
                sparks.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                list.Add(new VariantTemplate { Name = "ParticlesEmissive", UsedBy = "BikeDamageVisual: scrape sparks", Material = sparks });
            }
            return list;
        }

        /// <summary>The keywords a material has enabled that its shader declares (enabling an undeclared one selects no variant), sorted.</summary>
        static string[] EffectiveKeywords(Material material)
        {
            var result = new List<string>(4);
            var enabled = material.shaderKeywords;
            var shader = material.shader;
            for (int i = 0; i < enabled.Length; i++)
            {
                if (shader != null && !shader.keywordSpace.FindKeyword(enabled[i]).isValid) continue;
                result.Add(enabled[i]);
            }
            result.Sort(System.StringComparer.Ordinal);
            return result.ToArray();
        }

        static readonly Dictionary<string, string> expectedTemplateKeywords = new Dictionary<string, string>();
        static readonly Dictionary<string, string> templateUsers = new Dictionary<string, string>();

        /// <summary>
        /// Writes the template materials under Resources/ShaderVariants (existing ones are overwritten in place so
        /// their GUIDs survive). Returns false, writing nothing, in a project without the URP shaders.
        /// </summary>
        public static bool GenerateShaderVariantTemplates()
        {
            if (Shader.Find(UrpLit) == null)
            {
                Debug.LogWarning("[No Hesi] " + UrpLit + " was not found: no shader variant templates written (the built-in fallback shaders are registered as always included instead).");
                return false;
            }
            EnsureFolder(ShaderVariantsFolder);
            var templates = BuildVariantTemplates();
            expectedTemplateKeywords.Clear();
            templateUsers.Clear();
            for (int i = 0; i < templates.Count; i++)
            {
                var t = templates[i];
                t.Material.name = t.Name;
                string path = ShaderVariantsFolder + "/" + t.Name + ".mat";
                expectedTemplateKeywords[path] = string.Join(" ", EffectiveKeywords(t.Material));
                templateUsers[path] = t.UsedBy;
                var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (existing == null)
                {
                    AssetDatabase.CreateAsset(t.Material, path);
                }
                else
                {
                    EditorUtility.CopySerialized(t.Material, existing);
                    existing.name = t.Name;
                    EditorUtility.SetDirty(existing);
                    Object.DestroyImmediate(t.Material);
                }
            }
            return true;
        }

        /// <summary>
        /// Reads the templates back after import and compares their keywords with the ones the runtime materials have:
        /// the render pipeline validates materials when they are imported and may normalise keywords, and a template
        /// that changed no longer stands for the runtime variant.
        /// </summary>
        static void VerifyShaderVariantTemplates()
        {
            int mismatches = 0;
            var summary = new System.Text.StringBuilder();
            foreach (var pair in expectedTemplateKeywords)
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>(pair.Key);
                if (material == null)
                {
                    Debug.LogWarning("[No Hesi] Shader variant template " + pair.Key + " could not be loaded back.");
                    mismatches++;
                    continue;
                }
                string actual = string.Join(" ", EffectiveKeywords(material));
                summary.Append("\n  ").Append(material.name).Append(": ").Append(material.shader != null ? material.shader.name : "(no shader)").Append(" [").Append(actual).Append("]  <- ")
                    .Append(templateUsers.TryGetValue(pair.Key, out string user) ? user : "");
                if (actual == pair.Value) continue;
                mismatches++;
                Debug.LogWarning("[No Hesi] Shader variant template " + material.name + " was imported with keywords [" + actual + "] but the runtime material enables [" + pair.Value
                                 + "]: that variant may be missing from a player build. Check the material's surface options against the runtime factory.");
            }
            Debug.Log("[No Hesi] Shader variant templates under " + ShaderVariantsFolder + " (" + expectedTemplateKeywords.Count + ", " + mismatches + " mismatched):" + summary);
        }

        // ---- UI Toolkit panel settings

        /// <summary>
        /// Creates Resources/NoHesiPanelSettings.asset when it is missing. The UI's panel is a PanelSettings instance
        /// created in code; such an instance looks its shaders up by name, and UI Toolkit's runtime shaders ship in a
        /// player only when an asset in the build references them. A PanelSettings created in the editor has those
        /// references filled in (that is what its hidden shader fields are for), and under Resources it is always in
        /// the build. The scene bootstraps load it before they create the UI (BootstrapUtil.EnsureUi).
        /// </summary>
        public static void EnsurePanelSettingsAsset()
        {
            EnsureFolder(ResourcesFolder);
            var panel = AssetDatabase.LoadAssetAtPath<UnityEngine.UIElements.PanelSettings>(PanelSettingsPath);
            bool created = panel == null;
            if (created)
            {
                panel = ScriptableObject.CreateInstance<UnityEngine.UIElements.PanelSettings>();
                panel.name = BootstrapUtil.PanelSettingsResource;
            }
            // The values the UiRoot gives its own panel, so the asset also works as a template for it.
            panel.scaleMode = UnityEngine.UIElements.PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1920, 1080);
            panel.screenMatchMode = UnityEngine.UIElements.PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 0.5f;
            if (panel.themeStyleSheet == null)
            {
                var theme = Resources.Load<UnityEngine.UIElements.ThemeStyleSheet>(ThemeResource);
                if (theme != null) panel.themeStyleSheet = theme;
                else Debug.LogWarning("[No Hesi] Theme '" + ThemeResource + "' was not found under Resources; " + PanelSettingsPath + " has no theme style sheet.");
            }
            if (created) AssetDatabase.CreateAsset(panel, PanelSettingsPath);
            else EditorUtility.SetDirty(panel);

            CountShaderReferences(panel, out int filled, out int empty);
            if (empty > 0)
            {
                // The editor fills the fields when the object is enabled or reset; ask once more before reporting.
                var init = typeof(UnityEngine.UIElements.PanelSettings).GetMethod("InitializeShaders", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (init != null && init.GetParameters().Length == 0)
                {
                    init.Invoke(panel, null);
                    EditorUtility.SetDirty(panel);
                    CountShaderReferences(panel, out filled, out empty);
                }
            }
            if (filled == 0)
                Debug.LogWarning("[No Hesi] " + PanelSettingsPath + " carries no shader references in this editor version: check in a development build that the menus draw; if they do not, create a Panel Settings asset from the Create menu and save it over this one.");
            else if (created || empty > 0)
                Debug.Log("[No Hesi] " + PanelSettingsPath + (created ? " created: " : ": ") + filled + " UI Toolkit shader reference(s)" + (empty > 0 ? ", " + empty + " left empty by the editor." : "."));
        }

        /// <summary>Counts the serialized shader references of an asset (hidden fields included).</summary>
        static void CountShaderReferences(Object asset, out int filled, out int empty)
        {
            filled = 0; empty = 0;
            var serialized = new SerializedObject(asset);
            var it = serialized.GetIterator();
            bool enter = true;
            while (it.Next(enter))
            {
                enter = false;
                if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                if (it.name.IndexOf("Shader", System.StringComparison.Ordinal) < 0) continue;
                if (it.objectReferenceValue != null) filled++; else empty++;
            }
        }

        // ---- graphics settings

        [MenuItem("No Hesi/Configure Shader Inclusion")]
        public static void ConfigureShaderInclusionMenu()
        {
            ConfigureShaderInclusion(GenerateShaderVariantTemplates());
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// Brings ProjectSettings/GraphicsSettings.asset to the state a player build needs (idempotent; the committed
        /// asset is already in it):
        /// <list type="bullet">
        /// <item>Always Included Shaders contains <see cref="RequiredShaders"/>, and <see cref="BuiltinFallbackShaders"/>
        /// in a project without URP;</item>
        /// <item>it does not contain <see cref="VariantHeavyShaders"/>, provided the variant templates exist
        /// (<paramref name="templatesWritten"/>), since they are what keeps those shaders in the build;</item>
        /// <item>fog variants are kept: the weather switches linear fog on from code, the scene files have fog off,
        /// and the default "automatic" stripping only looks at the scene files, so it would strip fog from the player.</item>
        /// </list>
        /// </summary>
        public static void ConfigureShaderInclusion(bool templatesWritten)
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
            int added = 0, missing = 0, removed = 0;
            RegisterShaders(list, RequiredShaders, ref added, ref missing);
            bool urp = Shader.Find(UrpLit) != null;
            if (!urp) RegisterShaders(list, BuiltinFallbackShaders, ref added, ref missing);
            if (urp && templatesWritten) removed = RemoveShaders(list, VariantHeavyShaders);
            bool fogChanged = KeepLinearFog(so);
            if (added > 0 || removed > 0 || fogChanged)
            {
                so.ApplyModifiedProperties();
                AssetDatabase.SaveAssets();
            }
            Debug.Log("[No Hesi] Shader inclusion: " + added + " added to Always Included, " + removed + " variant-heavy removed, " + missing + " not found in this project"
                      + (fogChanged ? "; fog stripping set to keep linear fog." : "."));
        }

        /// <summary>Fog stripping "Custom" with linear fog kept (WeatherSystem enables FogMode.Linear at runtime). Returns true when something changed.</summary>
        static bool KeepLinearFog(SerializedObject graphicsSettings)
        {
            var mode = graphicsSettings.FindProperty("m_FogStripping");
            var linear = graphicsSettings.FindProperty("m_FogKeepLinear");
            if (mode == null || linear == null)
            {
                Debug.LogWarning("[No Hesi] GraphicsSettings has no fog stripping fields in this editor version; set Shader Stripping > Fog Modes to Custom with Linear ticked by hand.");
                return false;
            }
            bool changed = false;
            if (mode.intValue != 1) { mode.intValue = 1; changed = true; }          // 0 = Automatic (from the scene files), 1 = Custom
            if (!linear.boolValue) { linear.boolValue = true; changed = true; }
            return changed;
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

        static int RemoveShaders(SerializedProperty list, string[] names)
        {
            int removed = 0;
            for (int i = 0; i < names.Length; i++)
            {
                var shader = Shader.Find(names[i]);
                if (shader == null) continue;
                for (int j = list.arraySize - 1; j >= 0; j--)
                {
                    if (list.GetArrayElementAtIndex(j).objectReferenceValue != shader) continue;
                    // Deleting an object reference element only clears it on some editor versions: clear, delete, and
                    // delete again if the array did not shrink.
                    int before = list.arraySize;
                    list.GetArrayElementAtIndex(j).objectReferenceValue = null;
                    list.DeleteArrayElementAtIndex(j);
                    if (list.arraySize == before) list.DeleteArrayElementAtIndex(j);
                    removed++;
                }
            }
            return removed;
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

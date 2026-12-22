using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace NoHesi.EditorTools
{
    /// <summary>
    /// Every material in the game and the UI panel are created in code, so no scene or asset references their shaders
    /// and the build pipeline would strip them. This hook runs before every player build (File &gt; Build, Build And
    /// Run, BuildPipeline.BuildPlayer from CI and <see cref="BuildScript"/>) and calls
    /// <see cref="AssetGenerator.PrepareBuild"/>: the template materials that keep exactly the shader variants in use,
    /// the PanelSettings asset that keeps UI Toolkit's runtime shaders, the short Always Included Shaders list and the
    /// fog stripping mode. (The class keeps its first name; Always Included Shaders is now the smallest part of it.)
    /// </summary>
    public sealed class AlwaysIncludedShadersPreprocessor : IPreprocessBuildWithReport
    {
        /// <summary>Runs ahead of the default-order preprocessors so later ones see the final assets and shader list.</summary>
        public int callbackOrder => -100;

        public void OnPreprocessBuild(BuildReport report)
        {
            AssetGenerator.PrepareBuild();
        }
    }
}

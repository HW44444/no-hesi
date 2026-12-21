using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace NoHesi.EditorTools
{
    /// <summary>
    /// Every material in the game is created in code with Shader.Find, so no scene or asset references the shaders and
    /// the build pipeline would strip them. This hook runs before every player build (File &gt; Build, Build And Run,
    /// BuildPipeline.BuildPlayer from CI and <see cref="BuildScript"/>) and makes sure the shaders in
    /// <see cref="AssetGenerator.RequiredShaders"/> are in Always Included Shaders.
    /// </summary>
    public sealed class AlwaysIncludedShadersPreprocessor : IPreprocessBuildWithReport
    {
        /// <summary>Runs ahead of the default-order preprocessors so later ones see the final shader list.</summary>
        public int callbackOrder => -100;

        public void OnPreprocessBuild(BuildReport report)
        {
            AssetGenerator.RegisterAlwaysIncludedShaders();
        }
    }
}

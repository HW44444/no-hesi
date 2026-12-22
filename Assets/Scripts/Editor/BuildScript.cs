using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace NoHesi.EditorTools
{
    /// <summary>
    /// Player builds from the menu or the command line:
    /// <c>Unity -batchmode -quit -projectPath . -executeMethod NoHesi.EditorTools.BuildScript.BuildWindows</c>.
    /// Output goes to Builds/&lt;platform&gt;/NoHesi(.exe|.app|.x86_64). The scene list is the one in
    /// <see cref="AssetGenerator.Scenes"/> (Boot first), so a build never depends on the editor's current scene.
    /// </summary>
    public static class BuildScript
    {
        public const string ProductFile = "NoHesi";

        [MenuItem("No Hesi/Build/Windows (x64)")]
        public static void BuildWindows() => Build(BuildTarget.StandaloneWindows64, "Windows", ProductFile + ".exe");

        [MenuItem("No Hesi/Build/Linux (x64)")]
        public static void BuildLinux() => Build(BuildTarget.StandaloneLinux64, "Linux", ProductFile + ".x86_64");

        [MenuItem("No Hesi/Build/macOS")]
        public static void BuildMac() => Build(BuildTarget.StandaloneOSX, "Mac", ProductFile + ".app");

        [MenuItem("No Hesi/Build/All desktop platforms")]
        public static void BuildAll()
        {
            BuildWindows();
            BuildLinux();
            BuildMac();
        }

        /// <summary>Builds the Windows player and packs it as Builds/NoHesi-Windows-&lt;version&gt;.zip, ready to upload to itch.io.</summary>
        [MenuItem("No Hesi/Build/Windows zip for itch.io")]
        public static void BuildItchZip()
        {
            if (!Build(BuildTarget.StandaloneWindows64, "Windows", ProductFile + ".exe")) return;
            string version = PlayerSettings.bundleVersion;
            string zip = Path.Combine("Builds", ProductFile + "-Windows-" + version + ".zip");
            try
            {
                int count = ReleasePackager.PackWindows(Path.Combine("Builds", "Windows"), ProductFile, zip, ReleasePackager.PlayerReadme(version));
                Debug.Log("[No Hesi] Ready to upload: " + Path.GetFullPath(zip) + " (" + (new FileInfo(zip).Length / (1024 * 1024)) + " MB, " + count + " files)");
                if (!Application.isBatchMode) EditorUtility.RevealInFinder(zip);
            }
            catch (System.Exception e)
            {
                Debug.LogError("[No Hesi] The build succeeded, but packing the zip failed: " + e.Message);
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
        }

        /// <summary>Scene paths in build order (the five scenes, whether or not they are enabled in the build settings).</summary>
        public static string[] ScenePaths()
        {
            var paths = new string[AssetGenerator.Scenes.Length];
            for (int i = 0; i < paths.Length; i++) paths[i] = AssetGenerator.ScenesFolder + "/" + AssetGenerator.Scenes[i].name + ".unity";
            return paths;
        }

        static bool Build(BuildTarget target, string folder, string fileName)
        {
            string[] scenes = ScenePaths();
            for (int i = 0; i < scenes.Length; i++)
            {
                if (!File.Exists(scenes[i]))
                {
                    Debug.LogError("[No Hesi] Scene missing: " + scenes[i] + " (run No Hesi/Rebuild Scenes first).");
                    if (Application.isBatchMode) EditorApplication.Exit(1);
                    return false;
                }
            }
            AssetGenerator.PrepareBuild();   // also run by the build preprocessor; done here first so the assets exist before the build starts
            string outDir = Path.Combine("Builds", folder);
            Directory.CreateDirectory(outDir);
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = Path.Combine(outDir, fileName),
                target = target,
                options = BuildOptions.None
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            if (summary.result == BuildResult.Succeeded)
            {
                Debug.Log("[No Hesi] Build succeeded: " + summary.outputPath + " (" + (summary.totalSize / (1024 * 1024)) + " MB, " + summary.totalTime.TotalSeconds.ToString("0") + " s)");
            }
            else
            {
                Debug.LogError("[No Hesi] Build " + summary.result + " for " + target + " with " + summary.totalErrors + " error(s).");
                if (Application.isBatchMode) EditorApplication.Exit(1);
            }
            return summary.result == BuildResult.Succeeded;
        }
    }
}

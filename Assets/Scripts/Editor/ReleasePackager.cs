using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace NoHesi.EditorTools
{
    /// <summary>
    /// Packs a finished player build into the zip that is uploaded to itch.io. Plain file work without any Unity API.
    /// The game sits in one top-level folder, so extracting by hand does not scatter files, and the debug folders Unity
    /// writes beside a build ("..._DoNotShip", "..._ButDontShipItWithYourGame") stay out.
    /// </summary>
    public static class ReleasePackager
    {
        /// <summary>
        /// Writes <paramref name="zipPath"/> from <paramref name="buildDir"/> and returns the number of files packed.
        /// Throws when the folder holds no complete Windows build. A zip of the same name is replaced only once the new one is finished.
        /// </summary>
        public static int PackWindows(string buildDir, string productFile, string zipPath, string playerReadme)
        {
            foreach (string needed in new[] { productFile + ".exe", "UnityPlayer.dll", productFile + "_Data" })
            {
                string p = Path.Combine(buildDir, needed);
                if (!File.Exists(p) && !Directory.Exists(p)) throw new FileNotFoundException("Not a complete Windows build, missing: " + p);
            }
            var files = new List<string>();
            Collect(buildDir, files);
            files.Sort(StringComparer.Ordinal);

            string root = Path.GetFullPath(buildDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string dir = Path.GetDirectoryName(Path.GetFullPath(zipPath));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = zipPath + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                foreach (string file in files)
                {
                    // Zip entry names use forward slashes on every system.
                    string name = productFile + "/" + Path.GetFullPath(file).Substring(root.Length).Replace('\\', '/');
                    var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                    using (var from = File.OpenRead(file))
                    using (var to = entry.Open()) from.CopyTo(to);
                }
                var readme = zip.CreateEntry(productFile + "/README.txt", CompressionLevel.Optimal);
                using (var writer = new StreamWriter(readme.Open())) writer.Write(playerReadme.Replace("\r\n", "\n").Replace("\n", "\r\n"));
            }
            if (File.Exists(zipPath)) File.Delete(zipPath);
            File.Move(temp, zipPath);
            return files.Count + 1;
        }

        static void Collect(string dir, List<string> files)
        {
            foreach (string file in Directory.GetFiles(dir))
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) || name == "README.txt" || name.StartsWith(".", StringComparison.Ordinal)) continue;
                files.Add(file);
            }
            foreach (string sub in Directory.GetDirectories(dir))
            {
                string name = Path.GetFileName(sub);
                if (name.IndexOf("DoNotShip", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("DontShipIt", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                Collect(sub, files);
            }
        }

        public static string PlayerReadme(string version) => @"NO HESI  " + version + @"

Extract the whole folder first, then run NoHesi.exe.

Windows may say it protected your PC, because the game is not signed by a
publisher. If you downloaded it from the official itch.io page, choose
More info > Run anyway.

CONTROLS (keyboard / gamepad)
  Throttle              W                 Right trigger
  Front brake           Space             Left trigger
  Rear brake            S or Left Shift   LB
  Steer                 A / D             Left stick
  Lean forward / back   Up / Down         Left stick
  Shift up / down       E / Q             RB / X   (automatic by default)
  Change camera         C                 Y
  Wheelie assist        V                 D-pad up
  Look back             Tab               Right stick click
  MPH / KM/H            U                 D-pad down
  Pause                 Esc               Start
  Restart               R (twice)         Back (twice)
Keys and buttons can be changed in Settings > Controls.

WHEELIES
  Lean back and open the throttle in a low gear. Ease off, or touch the rear
  brake, before the bike passes its balance point.

YOUR SAVE
  %USERPROFILE%\AppData\LocalLow\NoHesi\No Hesi
  New versions of the game keep using it.
";
    }
}

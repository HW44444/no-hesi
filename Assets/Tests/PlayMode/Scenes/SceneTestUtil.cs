using System.Collections.Generic;
using System.IO;
using NoHesi.Core;
using NoHesi.Progression;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NoHesi.Tests.PlayMode
{
    /// <summary>
    /// Set-up and tear-down shared by the scene bootstrap fixtures: a SaveSystem on a temp file, and the removal of
    /// everything a bootstrap created.
    /// <para>
    /// Tear-down destroys with DestroyImmediate. Object.Destroy only takes effect at the end of the frame, and the
    /// test framework runs the next SetUp in the same frame: the next fixture's SaveSystem would find the dying
    /// one still registered as SaveSystem.Instance and destroy itself, the next bootstrap would bind to the dying
    /// instance, and the dying bootstrap's OnDestroy (RunEvents.ClearAll) would fire after the next scene had
    /// subscribed its listeners.
    /// </para>
    /// </summary>
    public static class SceneTestUtil
    {
        /// <summary>Root objects of the active scene, remembered before a test builds anything.</summary>
        public static void Snapshot(List<GameObject> into)
        {
            into.Clear();
            into.AddRange(SceneManager.GetActiveScene().GetRootGameObjects());
        }

        /// <summary>A SaveSystem that never touches the player's save: default data on a temp file, not persistent, no autosave.</summary>
        public static SaveSystem CreateTempSave(string prefix, out string path, bool load)
        {
            path = Path.Combine(Application.temporaryCachePath, prefix + System.Guid.NewGuid().ToString("N") + ".json");
            var go = new GameObject("SaveSystem");
            go.SetActive(false);
            var save = go.AddComponent<SaveSystem>();
            save.loadOnAwake = false;
            save.persistAcrossScenes = false;
            save.saveOnQuit = false;
            save.saveOnPause = false;
            save.SavePath = path;
            go.SetActive(true);
            if (load) save.Load();
            return save;
        }

        /// <summary>
        /// Destroys, immediately, the bootstrap object (its OnDestroy clears the run events) and every root object
        /// created since <see cref="Snapshot"/> except the save system, which stays registered: the state a scene
        /// change leaves behind, for tests that build a second scene on the same save.
        /// </summary>
        public static void DestroyBuilt(GameObject bootstrapObject, List<GameObject> before, SaveSystem keep)
        {
            Time.timeScale = 1f;
            AudioListener.pause = false;
            if (bootstrapObject != null) Object.DestroyImmediate(bootstrapObject);
            var roots = SceneManager.GetActiveScene().GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                var go = roots[i];
                if (go == null || before.Contains(go)) continue;
                if (keep != null && go == keep.gameObject) continue;
                Object.DestroyImmediate(go);
            }
        }

        /// <summary>
        /// Tear-down: <see cref="DestroyBuilt"/>, then the save system (last, after everything that might still write
        /// to it), its temp files, the service registry and the run events, so the next test starts clean.
        /// </summary>
        public static void DestroyScene(GameObject bootstrapObject, List<GameObject> before, SaveSystem save, string savePath)
        {
            DestroyBuilt(bootstrapObject, before, save);
            if (save != null) Object.DestroyImmediate(save.gameObject);
            DeleteSaveFiles(savePath);
            GameServices.Clear();
            RunEvents.ClearAll();
        }

        public static void DeleteSaveFiles(string savePath)
        {
            if (string.IsNullOrEmpty(savePath)) return;
            foreach (var p in new[] { savePath, savePath + ".bak", savePath + ".tmp" })
            {
                try { if (File.Exists(p)) File.Delete(p); } catch (IOException) { }
            }
        }
    }
}

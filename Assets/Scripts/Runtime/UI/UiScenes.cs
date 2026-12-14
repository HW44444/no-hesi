using UnityEngine;
using UnityEngine.SceneManagement;

namespace NoHesi.UI
{
    /// <summary>Scene transitions used by the menus. Restores the time scale and checks the scene can be loaded first.</summary>
    public static class UiScenes
    {
        public const string MainMenu = "MainMenu";
        public const string Gameplay = "Gameplay";
        public const string Shop = "Shop";

        /// <summary>True when the scene is in the build settings (or an empty name means "reload the active scene").</summary>
        public static bool CanLoad(string sceneName) => string.IsNullOrEmpty(sceneName) || Application.CanStreamedLevelBeLoaded(sceneName);

        /// <summary>Loads the scene (empty = reload the active one). Returns false, without changing scenes, when it is not in the build.</summary>
        public static bool TryLoad(string sceneName)
        {
            Time.timeScale = 1f;
            AudioListener.pause = false;
            if (string.IsNullOrEmpty(sceneName))
            {
                var active = SceneManager.GetActiveScene();
                if (active.buildIndex >= 0) SceneManager.LoadScene(active.buildIndex); else SceneManager.LoadScene(active.name);
                return true;
            }
            if (!Application.CanStreamedLevelBeLoaded(sceneName))
            {
                Debug.LogWarning("[UI] Scene '" + sceneName + "' is not in the build settings; staying in the current scene.");
                return false;
            }
            SceneManager.LoadScene(sceneName);
            return true;
        }

        /// <summary>Saves (when a save service exists) and loads the scene.</summary>
        public static bool SaveAndLoad(string sceneName)
        {
            var save = GameServices.Save;
            if (save != null) save.Save();
            return TryLoad(sceneName);
        }
    }
}

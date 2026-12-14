using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Base for the per-scene bootstrap objects. Every scene in the project contains exactly
    /// one bootstrap GameObject; it builds the scene contents procedurally so that the scene
    /// files stay tiny and every system is constructed from code (no hidden inspector wiring).
    /// </summary>
    [DefaultExecutionOrder(-400)]
    public abstract class BootstrapBase : MonoBehaviour
    {
        protected virtual void Awake()
        {
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 1;
            Build();
        }

        protected abstract void Build();

        protected virtual void OnDestroy()
        {
            NoHesi.Core.RunEvents.ClearAll();
        }

        protected static GameObject Child(string name, Transform parent = null)
        {
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            return go;
        }
    }
}

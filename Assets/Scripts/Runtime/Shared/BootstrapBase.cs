using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Base for the per-scene bootstrap objects. Every scene in the project contains exactly
    /// one bootstrap GameObject; it builds the scene contents procedurally so that the scene
    /// files stay tiny and every system is constructed from code (no hidden inspector wiring).
    /// </summary>
    /// <remarks>
    /// The base never touches v-sync or the frame cap: those are the player's saved display settings, applied by the
    /// boot scene and re-applied by every scene bootstrap after it has loaded the save.
    /// </remarks>
    [DefaultExecutionOrder(-400)]
    public abstract class BootstrapBase : MonoBehaviour
    {
        protected virtual void Awake()
        {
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

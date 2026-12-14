using System;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Forwards the bike root's collision callbacks (Unity sends them to the GameObject that owns the Rigidbody
    /// and frame collider) to whoever is interested: the CrashSystem (impulse, closing speed, impact angle) and
    /// the BikeDamageVisual (scrape sparks). Added at runtime by those systems; harmless on its own.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BikeCollisionRelay : MonoBehaviour
    {
        public event Action<Collision> Entered;
        public event Action<Collision> Stayed;

        /// <summary>Number of collision-enter callbacks since the relay was created (debug/tests).</summary>
        public int EnterCount { get; private set; }

        void OnCollisionEnter(Collision collision)
        {
            EnterCount++;
            Entered?.Invoke(collision);
        }

        void OnCollisionStay(Collision collision) => Stayed?.Invoke(collision);
    }
}

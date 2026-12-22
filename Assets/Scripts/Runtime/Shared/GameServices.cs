using System;
using System.Collections.Generic;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Minimal service locator. Systems register themselves in Awake and unregister in OnDestroy;
    /// everybody else resolves interfaces lazily and tolerates null (tests run subsystems alone).
    /// Prefer constructor-style injection through the bootstrap where practical; use this
    /// for the cross-cutting services listed as properties.
    /// <para>
    /// Lifetime: the registry is not cleared when a scene unloads. A scene object's registration ends when it
    /// unregisters in OnDestroy (and a registration whose Unity object has been destroyed without unregistering
    /// reads as "not registered"), while services that live across scenes (the SaveSystem as ISaveService) stay
    /// registered. <see cref="Clear"/> is for test tear-down; the registry and <see cref="RunEvents"/> are also
    /// reset once at the start of every play session, which matters when the Editor enters play mode without a
    /// domain reload.
    /// </para>
    /// </summary>
    public static class GameServices
    {
        static readonly Dictionary<Type, object> services = new Dictionary<Type, object>();

        /// <summary>Registers (or replaces) the service of type T. Registering null removes it.</summary>
        public static void Register<T>(T instance) where T : class
        {
            if (instance == null) { services.Remove(typeof(T)); return; }
            services[typeof(T)] = instance;
        }

        /// <summary>The registered service, or null. A service whose Unity object has been destroyed is dropped and reads as null.</summary>
        public static T Get<T>() where T : class
        {
            if (!services.TryGetValue(typeof(T), out var o)) return null;
            // An interface reference to a destroyed MonoBehaviour is not null to C#; callers would get a dead object.
            if (o is UnityEngine.Object unityObject && unityObject == null)
            {
                services.Remove(typeof(T));
                return null;
            }
            return (T)o;
        }

        public static bool TryGet<T>(out T service) where T : class
        {
            service = Get<T>();
            return service != null;
        }

        /// <summary>The registered service; throws when it is missing. For code that cannot run without it (most code should use Get and tolerate null).</summary>
        public static T Require<T>() where T : class
        {
            var s = Get<T>();
            if (s == null) throw new InvalidOperationException($"Service {typeof(T).Name} is not registered. Did the scene bootstrap run?");
            return s;
        }

        public static void Unregister<T>() where T : class => services.Remove(typeof(T));

        /// <summary>Removes every registration. Test tear-down only: in the game the persistent services must survive scene changes.</summary>
        public static void Clear() => services.Clear();

        // Convenience accessors for the most common services.
        public static IRiderInputSource Input => Get<IRiderInputSource>();
        public static IRoadNetwork Road => Get<IRoadNetwork>();
        public static IWeatherState Weather => Get<IWeatherState>();
        public static ISaveService Save => Get<ISaveService>();
        public static IPlayerMotorcycle Player => Get<IPlayerMotorcycle>();
        public static IRunClock Run => Get<IRunClock>();

        /// <summary>
        /// Start of a play session, before any scene object wakes up: empties the static registries (they survive
        /// from the previous session when the Editor skips the domain reload) and routes exceptions thrown by
        /// RunEvents handlers to the Unity console, so one failing listener is logged and the others still run.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetForPlaySession()
        {
            services.Clear();
            RunEvents.ClearAll();
            RunEvents.HandlerFailed = Debug.LogException;
        }
    }
}

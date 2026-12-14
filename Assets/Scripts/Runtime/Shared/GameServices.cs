using System;
using System.Collections.Generic;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Minimal service locator. Scene bootstraps register the concrete systems they create;
    /// everybody else resolves interfaces. Cleared on scene unload by the bootstrap.
    /// Prefer constructor-style injection through the bootstrap where practical; use this
    /// for the cross-cutting services listed as properties.
    /// </summary>
    public static class GameServices
    {
        static readonly Dictionary<Type, object> services = new Dictionary<Type, object>();

        public static void Register<T>(T instance) where T : class
        {
            if (instance == null) { services.Remove(typeof(T)); return; }
            services[typeof(T)] = instance;
        }

        public static T Get<T>() where T : class => services.TryGetValue(typeof(T), out var o) ? (T)o : null;

        public static bool TryGet<T>(out T service) where T : class
        {
            service = Get<T>();
            return service != null;
        }

        public static T Require<T>() where T : class
        {
            var s = Get<T>();
            if (s == null) throw new InvalidOperationException($"Service {typeof(T).Name} is not registered. Did the scene bootstrap run?");
            return s;
        }

        public static void Unregister<T>() where T : class => services.Remove(typeof(T));
        public static void Clear() => services.Clear();

        // Convenience accessors for the most common services.
        public static IRiderInputSource Input => Get<IRiderInputSource>();
        public static IRoadNetwork Road => Get<IRoadNetwork>();
        public static IWeatherState Weather => Get<IWeatherState>();
        public static ISaveService Save => Get<ISaveService>();
        public static IPlayerMotorcycle Player => Get<IPlayerMotorcycle>();
        public static IRunClock Run => Get<IRunClock>();
    }
}

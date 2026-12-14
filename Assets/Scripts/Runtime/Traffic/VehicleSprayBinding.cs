using System;
using System.Reflection;
using UnityEngine;

namespace NoHesi.Traffic
{
    /// <summary>
    /// Soft link to the Environment area's rain spray (<c>RainEffects.VehicleSpray(Transform wheel, float speedMs)</c>).
    /// Resolved once by name so Traffic compiles and runs on its own; without the Environment assembly
    /// present the call is a no-op.
    /// </summary>
    public static class VehicleSprayBinding
    {
        static Action<Transform, float> spray;
        static bool resolved;

        /// <summary>True when the Environment spray effect is present.</summary>
        public static bool Available { get { Resolve(); return spray != null; } }

        /// <summary>Emits wheel spray for a wheel moving at speedMs, if the effect exists.</summary>
        public static void Spray(Transform wheel, float speedMs)
        {
            Resolve();
            spray?.Invoke(wheel, speedMs);
        }

        static void Resolve()
        {
            if (resolved) return;
            resolved = true;
            try
            {
                var assemblies = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < assemblies.Length && spray == null; i++)
                {
                    Type type;
                    try { type = assemblies[i].GetType("NoHesi.Environment.RainEffects", false); }
                    catch (Exception) { type = null; }
                    if (type == null) continue;
                    var m = type.GetMethod("VehicleSpray", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Transform), typeof(float) }, null);
                    if (m != null) spray = (Action<Transform, float>)Delegate.CreateDelegate(typeof(Action<Transform, float>), m);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("Traffic: vehicle spray unavailable (" + e.Message + ")");
                spray = null;
            }
        }
    }
}

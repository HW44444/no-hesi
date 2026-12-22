// Compile-check shim: Unity's test runner assembly (UnityEngine.TestTools) is not on NuGet.
// This mirrors the attribute surface used by the PlayMode tests. Never shipped to Unity.
using System;
namespace UnityEngine.TestTools
{
    [AttributeUsage(AttributeTargets.Method)] public class UnityTestAttribute : NUnit.Framework.TestAttribute { }
    [AttributeUsage(AttributeTargets.Method)] public class UnitySetUpAttribute : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public class UnityTearDownAttribute : Attribute { }
    public static class LogAssert { public static bool ignoreFailingMessages { get; set; } public static void Expect(UnityEngine.LogType t, string m) {} public static void Expect(UnityEngine.LogType t, System.Text.RegularExpressions.Regex m) {} public static void NoUnexpectedReceived() {} }
}

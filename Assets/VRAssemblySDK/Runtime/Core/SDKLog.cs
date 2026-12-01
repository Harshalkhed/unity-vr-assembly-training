using System.Diagnostics;

namespace VRAssemblySDK
{
    /// <summary>
    /// Central logging facade for the SDK.
    ///
    /// Why this exists:
    ///   1. The SDK contains a <c>VRAssemblySDK.Debug</c> namespace, so unqualified
    ///      <c>Debug.Log</c> calls inside SDK namespaces resolve to the namespace and
    ///      fail to compile. Routing through SDKLog avoids qualifying
    ///      <c>UnityEngine.Debug</c> at every call site.
    ///   2. <see cref="Info"/> is compiled out of release builds via
    ///      <see cref="ConditionalAttribute"/> — logs remain in the Editor and in
    ///      Development builds, and can be force-enabled in release with the
    ///      <c>VRASSEMBLYSDK_FORCE_LOGS</c> scripting define.
    ///   3. <see cref="Warn"/>, <see cref="Error"/> and <see cref="Exception"/> always
    ///      ship — production faults must stay visible in device logs.
    ///
    /// All messages should carry the "[VRAssemblySDK]" prefix at the call site to
    /// keep grep-ability in logcat / Editor console.
    /// </summary>
    public static class SDKLog
    {
        /// <summary>Informational log. Stripped from non-development builds.</summary>
        [Conditional("UNITY_EDITOR"),
         Conditional("DEVELOPMENT_BUILD"),
         Conditional("VRASSEMBLYSDK_FORCE_LOGS")]
        public static void Info(string message, UnityEngine.Object context = null)
            => UnityEngine.Debug.Log(message, context);

        /// <summary>Warning log. Always compiled.</summary>
        public static void Warn(string message, UnityEngine.Object context = null)
            => UnityEngine.Debug.LogWarning(message, context);

        /// <summary>Error log. Always compiled.</summary>
        public static void Error(string message, UnityEngine.Object context = null)
            => UnityEngine.Debug.LogError(message, context);

        /// <summary>Exception log with full stack trace. Always compiled.</summary>
        public static void Exception(System.Exception ex, UnityEngine.Object context = null)
            => UnityEngine.Debug.LogException(ex, context);
    }
}

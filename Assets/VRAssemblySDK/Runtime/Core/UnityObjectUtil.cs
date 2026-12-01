using UnityEngine;

namespace VRAssemblySDK.Core
{
    /// <summary>Small helpers for Unity-object lifetime that behave in both Play mode and Edit mode.</summary>
    public static class UnityObjectUtil
    {
        /// <summary>
        /// Destroys <paramref name="obj"/> the way the current mode requires: <c>Destroy</c> while playing,
        /// <c>DestroyImmediate</c> in Edit mode (where plain <c>Destroy</c> logs an error). Null-safe.
        /// </summary>
        public static void SafeDestroy(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else                       Object.DestroyImmediate(obj);
        }
    }
}

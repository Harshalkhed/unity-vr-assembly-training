using UnityEngine;

namespace VRAssemblySDK.Editor
{
    /// <summary>Which interaction toolkit the setup wizard wires parts and sockets for.</summary>
    public enum InteractionBackendKind
    {
        /// <summary>XR Interaction Toolkit (XRGrabInteractable / XRSocketInteractor).</summary>
        XRI = 0,
        /// <summary>Meta Interaction SDK hand tracking (Grabbable + hand grab, SnapInteractor / SnapInteractable).</summary>
        MetaHands = 1,
    }

    /// <summary>
    /// Wires a part or socket for Meta hand interaction. Implemented in the Meta-only editor assembly
    /// (VRAssemblySDK.Editor.MetaISDK), which is the only place allowed to reference Meta types — this assembly
    /// must keep compiling in projects without the Meta SDK.
    /// </summary>
    public interface IMetaHandsSetup
    {
        /// <param name="attachPoint">The part's grab/snap alignment point (its AttachPoint child).</param>
        void WirePart(GameObject part, Transform attachPoint);

        /// <summary>Called after the socket's AssemblySocket + attach child exist.</summary>
        void WireSocket(GameObject socket);
    }

    public static class InteractionSetup
    {
        private static IMetaHandsSetup _metaHands;

        /// <summary>
        /// The Meta Hands implementation, or null when the Meta SDK (and so the Meta editor assembly) is not installed.
        /// Discovered through TypeCache on first use rather than registered from an [InitializeOnLoad] constructor:
        /// an editor window restored after a domain reload can be deserialized before those constructors run, which
        /// silently made the setup wizard default to XRI.
        /// </summary>
        public static IMetaHandsSetup MetaHands
        {
            get
            {
                if (_metaHands == null)
                    foreach (var type in UnityEditor.TypeCache.GetTypesDerivedFrom<IMetaHandsSetup>())
                        if (!type.IsAbstract && !type.IsInterface)
                        {
                            _metaHands = (IMetaHandsSetup)System.Activator.CreateInstance(type);
                            break;
                        }
                return _metaHands;
            }
        }

        public static bool MetaHandsAvailable => MetaHands != null;

        /// <summary>Meta hands is the default whenever it is available (hands-first, no controllers).</summary>
        public static InteractionBackendKind DefaultBackend =>
            MetaHandsAvailable ? InteractionBackendKind.MetaHands : InteractionBackendKind.XRI;
    }
}

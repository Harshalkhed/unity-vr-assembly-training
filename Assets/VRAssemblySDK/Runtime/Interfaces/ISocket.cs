using UnityEngine;

namespace VRAssemblySDK.Interfaces
{
    /// <summary>
    /// Defines a snap socket that accepts specific assemblable parts.
    /// Implemented by AssemblySocket component.
    /// </summary>
    public interface ISocket
    {
        string SocketID { get; }
        string AcceptsPartID { get; }
        bool IsOccupied { get; }
        bool IsEnabled { get; }
        Transform SnapTransform { get; }
        /// <summary>The part currently seated in this socket, or null when empty.</summary>
        IAssemblable Occupant { get; }

        /// <summary>True for tray/table slots that park removed parts (never locks the occupant).</summary>
        bool IsStaging => false;

        bool CanAccept(IAssemblable part);
        void AcceptPart(IAssemblable part);
        void ReleasePart(bool beingGrabbed = false);
        void SetEnabled(bool enabled);
    }
}

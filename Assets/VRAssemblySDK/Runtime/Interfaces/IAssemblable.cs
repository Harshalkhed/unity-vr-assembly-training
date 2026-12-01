using UnityEngine;

namespace VRAssemblySDK.Interfaces
{
    /// <summary>
    /// Marks a GameObject as a part that can participate in an assembly sequence.
    /// Implemented by AssemblablePart component.
    /// </summary>
    public interface IAssemblable
    {
        string PartID { get; }
        string PartName { get; }
        AssemblyPartData PartData { get; }
        bool IsAssembled { get; }
        bool IsLocked { get; }

        void OnPartGrabbed();
        void OnPartReleased();
        void OnPartSnapped(ISocket socket);
        void OnPartLocked();
        void OnPartUnlocked();

        /// <summary>Forces this part's interaction backend to drop it immediately (e.g. a socket finalizing a
        /// snap needs its interactor's restore-on-drop logic to run before applying the permanent lock).</summary>
        void ForceReleaseGrab();
    }
}

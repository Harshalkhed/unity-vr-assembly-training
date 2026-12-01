using UnityEngine;

namespace VRAssemblySDK.Interfaces
{
    /// <summary>
    /// Decouples feedback presentation from assembly logic.
    /// Swap implementations to change highlight styles, add haptics,
    /// or run headlessly in automated tests.
    /// </summary>
    public interface IFeedbackProvider
    {
        void ShowHoverFeedback(IAssemblable part);
        void HideHoverFeedback(IAssemblable part);

        void ShowValidPlacement(ISocket socket);
        void ShowInvalidPlacement(ISocket socket);
        void HidePlacementFeedback(ISocket socket);

        void ShowGhostPreview(ISocket socket);
        void HideGhostPreview(ISocket socket);

        void PlaySnapFeedback(Vector3 worldPosition);
        void PlayErrorFeedback(Vector3 worldPosition);
    }
}

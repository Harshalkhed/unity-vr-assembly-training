using System;

namespace VRAssemblySDK.Interaction.Backend.MetaISDK
{
    /// <summary>
    /// Turns a pointable's (hover-point count, selecting-point count) into edge events. ISDK reports every
    /// interactor's pointer separately; the SDK's <see cref="IPartInteractor"/> contract wants "first one in /
    /// last one out". Kept free of ISDK types so the edge logic is testable without a running interaction rig.
    /// </summary>
    public sealed class PointerCountTracker
    {
        public event Action HoverEntered;
        public event Action HoverExited;
        public event Action Selected;
        public event Action Unselected;

        public bool IsHovered  { get; private set; }
        public bool IsSelected { get; private set; }

        public void Update(int points, int selectingPoints)
        {
            bool hovered = points > 0, selected = selectingPoints > 0;

            // In before out, hover wrapping select — the same order XRI raises hover/select, which
            // AssemblablePart's state machine was written against.
            if (hovered && !IsHovered)   { IsHovered = true;   HoverEntered?.Invoke(); }
            if (selected && !IsSelected) { IsSelected = true;  Selected?.Invoke(); }
            if (!selected && IsSelected) { IsSelected = false; Unselected?.Invoke(); }
            if (!hovered && IsHovered)   { IsHovered = false;  HoverExited?.Invoke(); }
        }
    }
}

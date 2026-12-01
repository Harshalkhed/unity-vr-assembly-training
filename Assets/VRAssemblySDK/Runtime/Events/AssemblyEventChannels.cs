using System;
using UnityEngine;
using VRAssemblySDK.Interfaces;

namespace VRAssemblySDK.Events
{
    // ─────────────────────────────────────────────────────────────────────
    // ScriptableObject event channels
    // One asset per event type; systems reference the asset, not each other.
    // This eliminates scene-level coupling and works across additive scenes.
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Fired when any part's state machine transitions.
    /// </summary>
    [CreateAssetMenu(
        fileName = "PartStateChangedChannel",
        menuName  = "VR Assembly SDK/Events/Part State Changed",
        order     = 20)]
    public class PartStateChangedEventChannel : ScriptableObject
    {
        public event Action<PartStateChangedPayload> OnEventRaised;

        public void Raise(PartStateChangedPayload payload) =>
            OnEventRaised?.Invoke(payload);
    }

    [Serializable]
    public struct PartStateChangedPayload
    {
        public string              PartID;
        public StateMachine.AssemblyPartState PreviousState;
        public StateMachine.AssemblyPartState NewState;
    }

    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Fired when a part successfully snaps into a socket.
    /// </summary>
    [CreateAssetMenu(
        fileName = "PartSnappedChannel",
        menuName  = "VR Assembly SDK/Events/Part Snapped",
        order     = 21)]
    public class PartSnappedEventChannel : ScriptableObject
    {
        public event Action<PartSnappedPayload> OnEventRaised;

        public void Raise(PartSnappedPayload payload) =>
            OnEventRaised?.Invoke(payload);
    }

    [Serializable]
    public struct PartSnappedPayload
    {
        public string PartID;
        public string SocketID;
        public int    StepIndex;  // -1 if unordered
    }

    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Fired when a seated part is taken OUT of its socket — the progress
    /// signal of Remove steps in maintenance procedures.
    /// </summary>
    [CreateAssetMenu(
        fileName = "PartRemovedChannel",
        menuName  = "VR Assembly SDK/Events/Part Removed",
        order     = 25)]
    public class PartRemovedEventChannel : ScriptableObject
    {
        public event Action<PartRemovedPayload> OnEventRaised;

        public void Raise(PartRemovedPayload payload) =>
            OnEventRaised?.Invoke(payload);
    }

    [Serializable]
    public struct PartRemovedPayload
    {
        public string PartID;
        public string SocketID;
    }

    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Fired when an assembly step is completed.
    /// </summary>
    [CreateAssetMenu(
        fileName = "StepCompletedChannel",
        menuName  = "VR Assembly SDK/Events/Step Completed",
        order     = 22)]
    public class StepCompletedEventChannel : ScriptableObject
    {
        public event Action<StepCompletedPayload> OnEventRaised;

        public void Raise(StepCompletedPayload payload) =>
            OnEventRaised?.Invoke(payload);
    }

    [Serializable]
    public struct StepCompletedPayload
    {
        public int  StepIndex;
        public int  NextStepIndex;  // -1 if assembly complete
        public bool IsAssemblyComplete;
    }

    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Fired when the entire assembly is completed.
    /// </summary>
    [CreateAssetMenu(
        fileName = "AssemblyCompletedChannel",
        menuName  = "VR Assembly SDK/Events/Assembly Completed",
        order     = 23)]
    public class AssemblyCompletedEventChannel : ScriptableObject
    {
        public event Action<AssemblyCompletedPayload> OnEventRaised;

        public void Raise(AssemblyCompletedPayload payload) =>
            OnEventRaised?.Invoke(payload);
    }

    [Serializable]
    public struct AssemblyCompletedPayload
    {
        public string AssemblyID;
        public float  ElapsedSeconds;
        public int    TotalSteps;
    }

    // ─────────────────────────────────────────────────────────────────────
    // Convenience registry — a single asset that groups all channels
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Groups all event channels for an assembly into one asset.
    /// Reference this from the AssemblySessionManager to wire everything up.
    /// </summary>
    [CreateAssetMenu(
        fileName = "AssemblyEventRegistry",
        menuName  = "VR Assembly SDK/Assembly Event Registry",
        order     = 5)]
    public class AssemblyEventRegistry : ScriptableObject
    {
        public PartStateChangedEventChannel  onPartStateChanged;
        public PartSnappedEventChannel       onPartSnapped;
        public PartRemovedEventChannel       onPartRemoved;
        public StepCompletedEventChannel     onStepCompleted;
        public AssemblyCompletedEventChannel onAssemblyCompleted;
    }
}

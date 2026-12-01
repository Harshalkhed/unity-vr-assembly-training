using System;
using UnityEngine;
using VRAssemblySDK.Validation;

namespace VRAssemblySDK.Events
{
    // ─────────────────────────────────────────────────────────────────────
    // Phase 3A — Additional Event Channels
    //
    // Added to the ScriptableObject event bus established in Phase 2.
    // All channels follow the same pattern: one ScriptableObject per event type,
    // referenced by asset (not scene path), zero coupling between systems.
    // ─────────────────────────────────────────────────────────────────────

    // ── Placement Validation ──────────────────────────────────────────────

    /// <summary>
    /// Raised by RuntimePlacementValidator after each snap validation.
    /// Training systems subscribe to track errors and scoring.
    /// </summary>
    [CreateAssetMenu(
        fileName = "PlacementValidatedChannel",
        menuName  = "VR Assembly SDK/Events/Placement Validated",
        order     = 30)]
    public class PlacementValidatedEventChannel : ScriptableObject
    {
        public event Action<PlacementValidatedPayload> OnEventRaised;
        public void Raise(PlacementValidatedPayload payload) => OnEventRaised?.Invoke(payload);
    }

    [Serializable]
    public struct PlacementValidatedPayload
    {
        public string  PartID;
        public string  SocketID;
        public RuntimePlacementValidator.PlacementResult Result;
        public float   Score;
        public string  DiagnosticMessage;
    }

    // ── Constraint Interaction ─────────────────────────────────────────────

    /// <summary>
    /// Raised when a constrained part (screw, hinge, slide) reaches full insertion.
    /// Triggers socket acceptance or training completion hooks.
    /// </summary>
    [CreateAssetMenu(
        fileName = "ConstraintReachedEndChannel",
        menuName  = "VR Assembly SDK/Events/Constraint Reached End",
        order     = 31)]
    public class ConstraintReachedEndEventChannel : ScriptableObject
    {
        public event Action<ConstraintReachedEndPayload> OnEventRaised;
        public void Raise(ConstraintReachedEndPayload payload) => OnEventRaised?.Invoke(payload);
    }

    [Serializable]
    public struct ConstraintReachedEndPayload
    {
        public string PartID;
        public float  AccumulatedValue;  // metres or degrees depending on constraint
        public string ConstraintType;    // string name of ConstraintType enum value
    }

    // ── Snap Scoring Feedback ──────────────────────────────────────────────

    /// <summary>
    /// Raised every frame while a part is hovering a socket with the current
    /// alignment score. Visual feedback systems subscribe to drive highlight intensity.
    /// </summary>
    [CreateAssetMenu(
        fileName = "SnapScoreUpdatedChannel",
        menuName  = "VR Assembly SDK/Events/Snap Score Updated",
        order     = 32)]
    public class SnapScoreUpdatedEventChannel : ScriptableObject
    {
        public event Action<SnapScoreUpdatedPayload> OnEventRaised;
        public void Raise(SnapScoreUpdatedPayload payload) => OnEventRaised?.Invoke(payload);
    }

    [Serializable]
    public struct SnapScoreUpdatedPayload
    {
        public string PartID;
        public string SocketID;
        public float  PositionScore;
        public float  RotationScore;
        public float  CombinedScore;
    }

    // ── Extended Event Registry ────────────────────────────────────────────

    /// <summary>
    /// Extends AssemblyEventRegistry with Phase 3A channels.
    /// Add references to this asset alongside the base registry,
    /// or extend AssemblyEventRegistry with these fields in your project.
    /// </summary>
    [CreateAssetMenu(
        fileName = "AssemblyEventRegistry_Phase3",
        menuName  = "VR Assembly SDK/Assembly Event Registry (Phase 3)",
        order     = 6)]
    public class AssemblyEventRegistry_Phase3 : ScriptableObject
    {
        [Header("Phase 3A Channels")]
        public PlacementValidatedEventChannel  onPlacementValidated;
        public ConstraintReachedEndEventChannel onConstraintReachedEnd;
        public SnapScoreUpdatedEventChannel    onSnapScoreUpdated;
    }
}

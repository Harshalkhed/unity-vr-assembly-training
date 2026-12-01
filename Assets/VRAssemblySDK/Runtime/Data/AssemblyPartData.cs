using System.Collections.Generic;
using UnityEngine;

namespace VRAssemblySDK
{
    /// <summary>
    /// ScriptableObject asset that stores all configuration for a single assembly part.
    /// Created automatically by the Editor Setup tool; can be hand-authored.
    ///
    /// Stored in: Assets/VRAssemblySDK/Data/Parts/
    /// </summary>
    [CreateAssetMenu(
        fileName = "PartData_New",
        menuName = "VR Assembly SDK/Part Data",
        order = 1)]
    public class AssemblyPartData : ScriptableObject
    {
        [Header("Identity")]
        [Tooltip("Unique string ID. Auto-generated from GameObject name + GUID suffix.")]
        public string partID;

        [Tooltip("Human-readable display name shown in training UI.")]
        public string displayName;

        [Tooltip("Optional description shown on hover or in training panel.")]
        [TextArea(2, 4)]
        public string description;

        [Header("Assembly Configuration")]
        [Tooltip("Step index this part belongs to. -1 = unordered / any time.")]
        public int assemblyStepIndex = -1;

        [Tooltip("Part IDs that must be snapped before this part becomes interactable.")]
        public List<string> prerequisitePartIDs = new();

        [Tooltip("Socket IDs this part is allowed to snap into.")]
        public List<string> validSocketIDs = new();

        [Header("Interaction Tuning")]
        [Tooltip("Overrides the global snap distance for this part. 0 = use global default.")]
        public float snapDistanceOverride = 0f;

        [Tooltip("When true, part locks permanently after snap (cannot be picked up again).")]
        public bool lockOnSnap = true;

        [Tooltip("What happens when this part is released outside any socket/tray (a free drop in open space). " +
                 "Stay (default) = unchanged behaviour, authored gravity applies.")]
        public PlacementPolicy releasePolicy = PlacementPolicy.Stay;

        [Tooltip("Mass applied to the part Rigidbody at runtime.")]
        public float rigidbodyMass = 0.5f;

        [Header("Visual")]
        [Tooltip("Material applied when the part is hovered.")]
        public Material hoverMaterial;

        [Tooltip("Material applied when the part is grabbed.")]
        public Material grabbedMaterial;

        [Header("Audio")]
        [Tooltip("Clip played when the part snaps into a socket.")]
        public AudioClip snapSound;

        [Tooltip("Clip played when an invalid snap is attempted.")]
        public AudioClip errorSound;

        // ── Validation helpers (editor + runtime) ─────────────────────────

        public bool HasPrerequisites => prerequisitePartIDs != null && prerequisitePartIDs.Count > 0;
        public bool IsOrderedStep    => assemblyStepIndex >= 0;
    }
}

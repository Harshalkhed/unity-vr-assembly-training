using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRAssemblySDK.Editor
{
    // ─────────────────────────────────────────────────────────────────────────────
    // Enums
    // ─────────────────────────────────────────────────────────────────────────────

    public enum ColliderGenerationMode
    {
        Auto,
        ForceBox,
        ForceCapsule,
        ForceSphere,
        ForceConvexMesh
    }

    public enum SocketDetectionMethod
    {
        BoundsOverlap,
        ExpandedCollider,
        Both
    }

    // ─────────────────────────────────────────────────────────────────────────────
    // Settings
    // ─────────────────────────────────────────────────────────────────────────────

    [Serializable]
    public class SetupSettings
    {
        // ── Identity ──────────────────────────────────────────────────────────
        public string       AssemblyID    = "Assembly_001";
        public string       DisplayName   = "New Assembly";
        public AssemblyMode AssemblyMode  = AssemblyMode.Ordered;

        // ── Colliders ─────────────────────────────────────────────────────────
        public ColliderGenerationMode ColliderMode             = ColliderGenerationMode.Auto;
        public bool                   GenerateTriggerColliders = true;

        /// <summary>
        /// Trigger volume is this multiple of the physical collider size.
        /// </summary>
        public float TriggerVolumeScale = 1.0f; // 1.0 = exact same size as part (self-socket workflow)

        // ── Socket detection ──────────────────────────────────────────────────
        public SocketDetectionMethod DetectionMethod         = SocketDetectionMethod.Both;

        /// <summary>
        /// Parts whose expanded bounds are within this distance (metres) of each
        /// other are considered adjacent (used for SocketPairs, not for self-sockets).
        /// </summary>
        public float SocketProximityThreshold = 0.02f;
        public float SnapDistance             = 0.05f;

        // ── Components ────────────────────────────────────────────────────────
        /// <summary>Adds the interaction components for <see cref="InteractionBackend"/> (grab on parts, snap on sockets).</summary>
        public bool AddXRComponents  = true;

        /// <summary>Which toolkit those components belong to. Defaults to Meta hands when the Meta SDK is installed.</summary>
        public InteractionBackendKind InteractionBackend = InteractionSetup.DefaultBackend;

        /// <summary>
        /// When true (default), a part becomes permanently locked the moment it
        /// snaps into its socket: grab disabled, Rigidbody kinematic, parented to
        /// the socket. Untick in the wizard for assemblies where parts must be
        /// removable after placement.
        /// </summary>
        public bool LockOnSnap       = true;

        /// <summary>
        /// Generates a full maintenance procedure instead of plain assembly:
        /// the session starts assembled; steps are Remove-all in reverse part
        /// order followed by Install-all in forward order (disassemble →
        /// service → reassemble).
        /// </summary>
        public bool GenerateMaintenanceProcedure = false;

        /// <summary>
        /// When true the Rigidbody starts as kinematic (required for VR grab stability).
        /// </summary>
        public bool StartKinematic   = true;

        /// <summary>
        /// Name of the Unity Layer used for grabbable parts.
        /// Both the part and the XRGrabInteractable interaction layer mask will
        /// include Default + this layer.
        /// The socket will ONLY use this layer in its interaction mask so it
        /// cannot interact with sockets of other parts.
        /// </summary>
        public string StepsLayerName = "Steps";

        // ── Output ────────────────────────────────────────────────────────────
        public string OutputFolderPath = "Assets/VRAssemblySDK/Data/Assemblies";
    }

    // ─────────────────────────────────────────────────────────────────────────────
    // Intermediate data models
    // ─────────────────────────────────────────────────────────────────────────────

    public class ParsedPartInfo
    {
        /// <summary>Root transform of this part (direct child of the model root).</summary>
        public Transform        Root;

        public string           PartID;
        public string           DisplayName;

        /// <summary>Bounds in Root's local space (used to size / centre colliders).</summary>
        public Bounds           LocalBounds;

        /// <summary>Bounds in world space (used for pairwise socket detection).</summary>
        public Bounds           WorldBounds;

        /// <summary>All MeshFilters found recursively under Root.</summary>
        public List<MeshFilter> Meshes = new();

        /// <summary>
        /// The self-socket GameObject created by ColliderGenerator.
        /// It is a copy of this part at the same world position with no materials,
        /// carrying a trigger collider. Wired by AssemblyDefinitionBuilder.
        /// </summary>
        public GameObject SocketGameObject;
    }

    public class DetectedSocketPair
    {
        public ParsedPartInfo PartA;
        public ParsedPartInfo PartB;

        /// <summary>World-space midpoint between the two touching surfaces.</summary>
        public Vector3        ContactPoint;

        /// <summary>Detection confidence in [0, 1].</summary>
        public float          Confidence;
    }

    // ─────────────────────────────────────────────────────────────────────────────
    // Validation
    // ─────────────────────────────────────────────────────────────────────────────

    public class ValidationIssue
    {
        public enum Severity { Info, Warning, Error }

        public Severity          Level;
        public string            Message;
        public UnityEngine.Object Context;
    }

    // ─────────────────────────────────────────────────────────────────────────────
    // Pipeline context
    // ─────────────────────────────────────────────────────────────────────────────

    public class SetupContext
    {
        public GameObject    RootObject;
        public SetupSettings Settings   = new();

        public List<ParsedPartInfo>     Parts       = new();
        public List<DetectedSocketPair> SocketPairs = new();

        public AssemblyDefinition    CreatedDefinition;
        public List<ValidationIssue> Issues = new();

        public List<string> Log    = new();
        public List<string> Errors = new();

        public bool HasErrors =>
            Errors.Count > 0 ||
            Issues.Exists(i => i.Level == ValidationIssue.Severity.Error);

        public void AddLog(string msg) =>
            Log.Add($"[{DateTime.Now:HH:mm:ss}] {msg}");

        public void AddError(string msg) =>
            Errors.Add($"[{DateTime.Now:HH:mm:ss}] ERROR: {msg}");
    }
}

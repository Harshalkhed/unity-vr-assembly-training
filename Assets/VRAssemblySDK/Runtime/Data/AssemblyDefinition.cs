using System.Collections.Generic;
using UnityEngine;

namespace VRAssemblySDK
{
    /// <summary>
    /// Top-level ScriptableObject asset for a complete assembly (e.g. an engine, a pump).
    /// References all part and socket data; drives the runtime sequence manager.
    ///
    /// One AssemblyDefinition per CAD model / training scenario.
    /// Stored in: Assets/VRAssemblySDK/Data/Assemblies/
    /// </summary>
    [CreateAssetMenu(
        fileName = "Assembly_New",
        menuName = "VR Assembly SDK/Assembly Definition",
        order = 0)]
    public class AssemblyDefinition : ScriptableObject
    {
        [Header("Identity")]
        public string assemblyID;
        public string displayName;

        [TextArea(2, 4)]
        public string description;

        [Header("Procedure source")]
        [Tooltip("The SOP revision this simulation implements. Steps link to its steps via sopStepID; the SOP validator checks they agree.")]
        public Sop.SopDefinition sop;

        [Header("Mode")]
        [Tooltip("Ordered: parts must be placed in step order.\n" +
                 "Free: any part can be placed at any time.")]
        public AssemblyMode mode = AssemblyMode.Ordered;

        [Tooltip("When true, the session begins with every part already snapped " +
                 "and locked in its socket — the starting point for maintenance " +
                 "procedures (remove → service → reinstall).")]
        public bool startAssembled = false;

        [Header("Parts & Sockets")]
        public List<AssemblyPartData> parts = new();
        public List<AssemblySocketData> sockets = new();

        [Header("Safety")]
        [Tooltip("The catalog of safety gates (PPE, lock-out, tool presence…) steps can require by ID.")]
        public List<Safety.SafetyGateData> safetyGates = new();

        [Header("Sequence Steps")]
        [Tooltip("Ordered list of steps. Only used when Mode = Ordered.")]
        public List<AssemblyStepData> steps = new();

        [Header("Global Snap Settings")]
        [Tooltip("Default snap distance used when a part has no override.")]
        public float globalSnapDistance = 0.05f;

        [Tooltip("Physics stabilisation iterations applied during snapping.")]
        public int snapPhysicsIterations = 8;

        // ── Lookup helpers (populated at runtime, not serialised) ─────────

        private Dictionary<string, AssemblyPartData>   _partLookup;
        private Dictionary<string, AssemblySocketData> _socketLookup;

        public void BuildLookups()
        {
            _partLookup = new Dictionary<string, AssemblyPartData>(parts.Count);
            foreach (var p in parts)
                if (p != null) _partLookup[p.partID] = p;

            _socketLookup = new Dictionary<string, AssemblySocketData>(sockets.Count);
            foreach (var s in sockets)
                if (s != null) _socketLookup[s.socketID] = s;
        }

        public bool TryGetPart(string id, out AssemblyPartData data)
        {
            if (_partLookup == null) BuildLookups();
            return _partLookup.TryGetValue(id, out data);
        }

        public bool TryGetSocket(string id, out AssemblySocketData data)
        {
            if (_socketLookup == null) BuildLookups();
            return _socketLookup.TryGetValue(id, out data);
        }

#if UNITY_EDITOR
        // List position (what you drag-reorder in the Inspector) is the single
        // source of truth for step order — keep stepIndex in sync with it so
        // AssemblySessionManager's runtime sort never contradicts a manual
        // reorder. Without this, dragging a step in the Inspector changes the
        // list order but not its stale stepIndex, and the session silently
        // re-sorts back to the old order at play time.
        private void OnValidate()
        {
            for (int i = 0; i < steps.Count; i++)
                if (steps[i] != null) steps[i].stepIndex = i;
        }
#endif
    }

    public enum AssemblyMode { Ordered, Free }
}

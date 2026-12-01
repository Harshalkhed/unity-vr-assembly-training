using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interfaces;

namespace VRAssemblySDK.Sequence
{
    /// <summary>
    /// Phase 3B — Socket Occupancy Manager
    ///
    /// Provides advanced socket occupancy tracking beyond the simple IsOccupied
    /// bool on AssemblySocket. Supports:
    ///
    ///   - Multi-part sockets: one socket accepts several parts (e.g., a bolt pattern
    ///     where 4 bolts each enter the same socket region but individual snap points).
    ///   - Occupancy queries: "how many parts are seated in this socket group?"
    ///   - Socket group completion: raise events when ALL sockets in a named group
    ///     are simultaneously occupied (e.g., all 4 flanges closed).
    ///   - Snap orchestration: when a socket group is complete, trigger a coordinated
    ///     action (e.g., tighten all bolts simultaneously, play group audio).
    ///
    /// Socket groups are defined via SocketGroupData ScriptableObjects.
    /// </summary>
    public class SocketOccupancyManager : MonoBehaviour, ISessionResettable
    {
        // ── Inspector ─────────────────────────────────────────────────────

        [Header("Socket Groups")]
        [SerializeField] private List<SocketGroupData> _groups = new();

        // ── Runtime state ─────────────────────────────────────────────────

        // groupID → set of occupied socket IDs within that group
        private readonly Dictionary<string, HashSet<string>> _occupiedByGroup = new();

        // socketID → groupID (reverse map for O(1) lookup)
        private readonly Dictionary<string, string> _socketToGroup = new();

        // ── Events ────────────────────────────────────────────────────────

        /// <summary>Raised when every socket in a group becomes occupied simultaneously.</summary>
        public event System.Action<string> OnGroupCompleted;  // groupID

        /// <summary>Raised when any socket in a group becomes unoccupied after being full.</summary>
        public event System.Action<string> OnGroupBroken;     // groupID

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Awake()
        {
            BuildGroupMaps();
        }

        [Header("Session Manager (auto-found if null)")]
        [SerializeField] private AssemblySessionManager _session;

        private void Start()
        {
            if (_session == null) _session = FindAnyObjectByType<AssemblySessionManager>();
            _session?.RegisterResettable(this);   // occupancy is per-attempt state
        }

        private void OnDestroy() => _session?.UnregisterResettable(this);

        /// <summary>Session reset: every group starts the new attempt empty.</summary>
        public void ResetForSession() => Reset();

        private void BuildGroupMaps()
        {
            _occupiedByGroup.Clear();
            _socketToGroup.Clear();

            foreach (var group in _groups)
            {
                if (group == null) continue;
                _occupiedByGroup[group.GroupID] = new HashSet<string>();

                foreach (var socketID in group.SocketIDs)
                    _socketToGroup[socketID] = group.GroupID;
            }
        }

        // ── Public API ────────────────────────────────────────────────────

        /// <summary>
        /// Called by AssemblySocket when a part is accepted.
        /// </summary>
        public void NotifySocketOccupied(string socketID)
        {
            if (!_socketToGroup.TryGetValue(socketID, out var groupID)) return;
            if (!_occupiedByGroup.TryGetValue(groupID, out var occupied)) return;

            bool wasFull = IsGroupFull(groupID);
            occupied.Add(socketID);

            if (!wasFull && IsGroupFull(groupID))
                OnGroupCompleted?.Invoke(groupID);
        }

        /// <summary>
        /// Called by AssemblySocket when a part is released.
        /// </summary>
        public void NotifySocketVacated(string socketID)
        {
            if (!_socketToGroup.TryGetValue(socketID, out var groupID)) return;
            if (!_occupiedByGroup.TryGetValue(groupID, out var occupied)) return;

            bool wasFull = IsGroupFull(groupID);
            occupied.Remove(socketID);

            if (wasFull)
                OnGroupBroken?.Invoke(groupID);
        }

        /// <summary>
        /// Returns true when all sockets in the named group are occupied.
        /// </summary>
        public bool IsGroupFull(string groupID)
        {
            if (!_occupiedByGroup.TryGetValue(groupID, out var occupied)) return false;

            var groupData = _groups.Find(g => g != null && g.GroupID == groupID);
            if (groupData == null) return false;

            return occupied.Count >= groupData.SocketIDs.Count;
        }

        /// <summary>
        /// Returns the occupancy fraction (0-1) for a socket group.
        /// </summary>
        public float GetGroupOccupancy(string groupID)
        {
            if (!_occupiedByGroup.TryGetValue(groupID, out var occupied)) return 0f;

            var groupData = _groups.Find(g => g != null && g.GroupID == groupID);
            if (groupData == null || groupData.SocketIDs.Count == 0) return 0f;

            return (float)occupied.Count / groupData.SocketIDs.Count;
        }

        public void Reset()
        {
            foreach (var set in _occupiedByGroup.Values)
                set.Clear();
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // Socket Group Data
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// ScriptableObject that defines a named group of related sockets.
    /// Example: "BoltPattern_A" containing ["Bolt01_Socket", "Bolt02_Socket", ...].
    ///
    /// Stored in: Assets/VRAssemblySDK/Data/SocketGroups/
    /// </summary>
    [CreateAssetMenu(
        fileName = "SocketGroup_New",
        menuName  = "VR Assembly SDK/Socket Group",
        order     = 7)]
    public class SocketGroupData : ScriptableObject
    {
        [Header("Identity")]
        public string GroupID;
        public string DisplayName;

        [Header("Member Sockets")]
        [Tooltip("Socket IDs that belong to this group. Must match AssemblySocketData.socketID values.")]
        public List<string> SocketIDs = new();

        [Header("Completion Action")]
        [Tooltip("Optional audio clip played when all sockets in the group are filled.")]
        public AudioClip CompletionSound;

        [Tooltip("Optional VFX GameObject to spawn at group centre when complete.")]
        public GameObject CompletionVFXPrefab;
    }
}

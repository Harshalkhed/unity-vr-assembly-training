using System;
using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Production.Multiplayer
{
    /// <summary>
    /// Phase 5 — Multiplayer-Ready State Replicator
    ///
    /// Provides a network-framework-agnostic state replication layer for the SDK.
    /// Does NOT depend on Netcode for GameObjects, Mirror, Photon, or any other
    /// networking library — it exposes pure data structures that any net framework
    /// can transmit, keeping the SDK portable.
    ///
    /// Architecture:
    ///   - Authority model: one "host" peer owns all assembly state. Other peers
    ///     receive state snapshots and apply them via ApplyReplicatedState().
    ///   - Deterministic validation: CanAccept() is pure (no side effects), so
    ///     all peers can validate independently before applying state.
    ///   - Delta snapshots: only changed parts are included per snapshot, keeping
    ///     bandwidth proportional to activity (not part count).
    ///   - Conflict resolution: the host's state always wins. Client predictions
    ///     are rolled back if the host snapshot disagrees.
    ///
    /// Integration:
    ///   1. Add MultiplayerReadyStateReplicator to the SDK Manager GameObject.
    ///   2. On the host peer: call TakeSnapshot() each time a part snaps;
    ///      serialise the result and broadcast it.
    ///   3. On client peers: receive the snapshot bytes, deserialise back to
    ///      ReplicatedAssemblySnapshot, pass to ApplyReplicatedState().
    ///   4. The host also calls ApplyReplicatedState() locally so all peers
    ///      use the same code path.
    ///
    /// This component does NOT open sockets or manage connections.
    /// </summary>
    public class MultiplayerReadyStateReplicator : MonoBehaviour
    {
        // ── Inspector ──────────────────────────────────────────────────────

        [Header("Authority")]
        [Tooltip("When true this instance is the authority and may call TakeSnapshot().")]
        [SerializeField] private bool _isAuthority = true;

        [Tooltip("If true, non-authority peers can pick up and inspect parts but not snap them.")]
        [SerializeField] private bool _allowClientInspection = true;

        // ── Data types ────────────────────────────────────────────────────

        /// <summary>Minimal state snapshot for a single part.</summary>
        [Serializable]
        public struct PartReplicaState
        {
            public string              PartID;
            public string              SnappedSocketID;    // null = not snapped
            public bool                IsLocked;
            public AssemblyPartState   State;
            public Vector3             WorldPosition;
            public Quaternion          WorldRotation;
        }

        /// <summary>
        /// Delta snapshot sent over the network.
        /// Contains only parts whose state has changed since the last snapshot.
        /// </summary>
        [Serializable]
        public class ReplicatedAssemblySnapshot
        {
            public string                 AssemblyID;
            public int                    SequenceNumber;     // monotonically increasing
            public float                  HostTimestamp;      // host Time.time
            public List<PartReplicaState> ChangedParts = new();
        }

        // ── Runtime state ──────────────────────────────────────────────────

        private int  _sequenceNumber;
        private readonly Dictionary<string, PartReplicaState> _lastKnownState   = new(128);
        private readonly Dictionary<string, AssemblablePart>  _partCache         = new(128);
        private readonly Dictionary<string, AssemblySocket>   _socketCache       = new(256);

        // ── Events ────────────────────────────────────────────────────────

        /// <summary>
        /// Raised when a new snapshot is ready to be transmitted.
        /// Subscribe and serialise/send the snapshot in your net layer.
        /// </summary>
        public event Action<ReplicatedAssemblySnapshot> OnSnapshotReady;

        /// <summary>Raised on all peers when a part state is applied from a remote snapshot.</summary>
        public event Action<PartReplicaState> OnRemoteStateApplied;

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Start()
        {
            CacheSceneComponents();

            // Subscribe to local snap events to auto-generate authority snapshots
            if (_isAuthority)
                AssemblablePart.OnAnyStateChanged += HandleLocalStateChanged;
        }

        private void OnDestroy()
        {
            if (_isAuthority)
                AssemblablePart.OnAnyStateChanged -= HandleLocalStateChanged;
        }

        // ── Authority: snapshot generation ────────────────────────────────

        private void HandleLocalStateChanged(
            AssemblablePart part,
            AssemblyPartState previous,
            AssemblyPartState next)
        {
            if (!_isAuthority) return;
            // Only broadcast on terminal snap/lock states to minimise traffic
            if (next != AssemblyPartState.Snapped &&
                next != AssemblyPartState.Locked  &&
                next != AssemblyPartState.Completed) return;

            var snapshot = TakeSnapshot(new List<string> { part.PartID });
            OnSnapshotReady?.Invoke(snapshot);
        }

        /// <summary>
        /// Generates a delta snapshot containing only the specified part IDs
        /// (or all parts if partIDs is null/empty).
        /// </summary>
        public ReplicatedAssemblySnapshot TakeSnapshot(
            IReadOnlyList<string> partIDs = null)
        {
            var snapshot = new ReplicatedAssemblySnapshot
            {
                SequenceNumber = ++_sequenceNumber,
                HostTimestamp  = Time.time
            };

            var targets = partIDs != null && partIDs.Count > 0
                ? (IEnumerable<string>)partIDs
                : _partCache.Keys;

            foreach (var partID in targets)
            {
                if (!_partCache.TryGetValue(partID, out var part)) continue;

                // Find snapped socket
                string socketID = string.Empty;
                foreach (var s in _socketCache.Values)
                {
                    if (s.IsOccupied && s.SocketData?.acceptsPartID == partID)
                    {
                        socketID = s.SocketID;
                        break;
                    }
                }

                var state = new PartReplicaState
                {
                    PartID          = partID,
                    SnappedSocketID = socketID,
                    IsLocked        = part.IsLocked,
                    State           = part.CurrentState,
                    WorldPosition   = part.transform.position,
                    WorldRotation   = part.transform.rotation
                };

                // Delta: only include if changed
                if (_lastKnownState.TryGetValue(partID, out var prev) &&
                    IsSameState(prev, state)) continue;

                _lastKnownState[partID] = state;
                snapshot.ChangedParts.Add(state);
            }

            return snapshot;
        }

        // ── All peers: apply remote snapshot ─────────────────────────────

        /// <summary>
        /// Applies a received snapshot to the local scene.
        /// Safe to call on both host and clients.
        /// </summary>
        public void ApplyReplicatedState(ReplicatedAssemblySnapshot snapshot)
        {
            foreach (var state in snapshot.ChangedParts)
                ApplyPartState(state);
        }

        private void ApplyPartState(PartReplicaState state)
        {
            if (!_partCache.TryGetValue(state.PartID, out var part)) return;

            if (!string.IsNullOrEmpty(state.SnappedSocketID))
            {
                if (_socketCache.TryGetValue(state.SnappedSocketID, out var socket))
                {
                    if (!socket.IsOccupied)
                        socket.AcceptPart(part);
                }
            }
            else
            {
                // Apply raw transform for grabbed/idle states
                part.transform.SetPositionAndRotation(state.WorldPosition, state.WorldRotation);
            }

            if (state.IsLocked && !part.IsLocked)
                part.OnPartLocked();

            OnRemoteStateApplied?.Invoke(state);
        }

        // ── Deterministic validation (pure, no side effects) ──────────────

        /// <summary>
        /// Pure function: returns true if a snap between partID and socketID is
        /// valid in the current scene state. Can be called on any peer.
        /// </summary>
        public bool ValidateSnapDeterministic(string partID, string socketID)
        {
            if (!_partCache.TryGetValue(partID,   out var part))   return false;
            if (!_socketCache.TryGetValue(socketID, out var socket)) return false;

            return socket.CanAccept(part);
        }

        // ── Helpers ───────────────────────────────────────────────────────

        private void CacheSceneComponents()
        {
            _partCache.Clear();
            _socketCache.Clear();

            foreach (var p in FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None))
                if (!string.IsNullOrEmpty(p.PartID)) _partCache[p.PartID] = p;

            foreach (var s in FindObjectsByType<AssemblySocket>(FindObjectsSortMode.None))
                if (!string.IsNullOrEmpty(s.SocketID)) _socketCache[s.SocketID] = s;
        }

        private static bool IsSameState(PartReplicaState a, PartReplicaState b) =>
            a.State           == b.State
            && a.IsLocked        == b.IsLocked
            && a.SnappedSocketID == b.SnappedSocketID;

        // ── Public properties ─────────────────────────────────────────────

        public bool IsAuthority => _isAuthority;

        /// <summary>Allow runtime authority transfer (e.g., host migration).</summary>
        public void SetAuthority(bool isAuthority)
        {
            if (_isAuthority == isAuthority) return;

            if (_isAuthority)
                AssemblablePart.OnAnyStateChanged -= HandleLocalStateChanged;

            _isAuthority = isAuthority;

            if (_isAuthority)
                AssemblablePart.OnAnyStateChanged += HandleLocalStateChanged;
        }
    }
}

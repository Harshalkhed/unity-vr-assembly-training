using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Events;

namespace VRAssemblySDK.Sequence
{
    /// <summary>
    /// Phase 3B — Assembly Replay System
    ///
    /// Records a complete assembly session (part positions + snap events over time)
    /// and can replay it at any speed for training review, instructor playback,
    /// or "show me how" guided demonstrations.
    ///
    /// Architecture:
    ///   - Recording: subscribes to PartStateChanged and PartSnapped events.
    ///     Captures a lightweight timeline of SnapEvents, not full transform frames,
    ///     keeping memory usage linear with snap count (not frame count).
    ///   - Playback: drives part transforms directly via kinematic Rigidbody,
    ///     replaying transforms recorded at each snap event.
    ///   - Reset: uses RecordedInitialState to restore all parts to their original
    ///     positions for session replay or retry.
    ///
    /// The replay system is independent of the session manager.
    /// It does not interfere with live interaction — recording is purely observational.
    ///
    /// Memory budget: each SnapEvent is approximately 100 bytes.
    /// A 500-part assembly produces ≈50KB of replay data, well within Quest RAM budget.
    /// </summary>
    public class AssemblyReplaySystem : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────

        [Header("Events")]
        [SerializeField] private AssemblyEventRegistry _events;

        [Header("Replay Settings")]
        [Tooltip("Time scale for playback. 1 = real time, 2 = double speed.")]
        [SerializeField] private float _playbackSpeed = 1f;

        // ── Data types ────────────────────────────────────────────────────

        [Serializable]
        private struct SnapEvent
        {
            public float      Timestamp;
            public string     PartID;
            public string     SocketID;
            public Vector3    PartPosition;
            public Quaternion PartRotation;
        }

        [Serializable]
        private struct InitialPartState
        {
            public string     PartID;
            public Vector3    WorldPosition;
            public Quaternion WorldRotation;
        }

        // ── Runtime state ─────────────────────────────────────────────────

        private readonly List<SnapEvent>       _timeline          = new();
        private readonly List<InitialPartState> _initialStates     = new();
        private float  _recordingStartTime;
        private bool   _isRecording;
        private bool   _isReplaying;

        // Cached part components for replay
        private Dictionary<string, AssemblablePart> _partCache = new();
        private Dictionary<string, AssemblySocket>  _socketCache = new();

        // ── Events (for external UI) ──────────────────────────────────────

        public event Action          OnRecordingStarted;
        public event Action          OnRecordingStopped;
        public event Action          OnReplayStarted;
        public event Action          OnReplayFinished;
        public event Action<float>   OnReplayProgress; // 0-1

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Start()
        {
            CacheSceneComponents();
            SubscribeToEvents();
            CaptureInitialStates();
        }

        private void OnDestroy()
        {
            UnsubscribeFromEvents();
        }

        // ── Caching ───────────────────────────────────────────────────────

        private void CacheSceneComponents()
        {
            foreach (var part in FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None))
                if (!string.IsNullOrEmpty(part.PartID))
                    _partCache[part.PartID] = part;

            foreach (var socket in FindObjectsByType<AssemblySocket>(FindObjectsSortMode.None))
                if (!string.IsNullOrEmpty(socket.SocketID))
                    _socketCache[socket.SocketID] = socket;
        }

        private void CaptureInitialStates()
        {
            _initialStates.Clear();
            foreach (var (partID, part) in _partCache)
            {
                _initialStates.Add(new InitialPartState
                {
                    PartID        = partID,
                    WorldPosition = part.transform.position,
                    WorldRotation = part.transform.rotation
                });
            }
        }

        // ── Event subscription ────────────────────────────────────────────

        private void SubscribeToEvents()
        {
            if (_events?.onPartSnapped != null)
                _events.onPartSnapped.OnEventRaised += RecordSnap;
        }

        private void UnsubscribeFromEvents()
        {
            if (_events?.onPartSnapped != null)
                _events.onPartSnapped.OnEventRaised -= RecordSnap;
        }

        // ── Recording ─────────────────────────────────────────────────────

        public void StartRecording()
        {
            if (_isReplaying)
            {
                SDKLog.Warn("[VRAssemblySDK] Cannot record during replay.");
                return;
            }

            _timeline.Clear();
            _recordingStartTime = Time.time;
            _isRecording = true;
            OnRecordingStarted?.Invoke();
        }

        public void StopRecording()
        {
            _isRecording = false;
            OnRecordingStopped?.Invoke();
            SDKLog.Info($"[VRAssemblySDK] Recording stopped. {_timeline.Count} snap events captured.");
        }

        private void RecordSnap(PartSnappedPayload payload)
        {
            if (!_isRecording) return;

            if (!_partCache.TryGetValue(payload.PartID, out var part)) return;

            _timeline.Add(new SnapEvent
            {
                Timestamp    = Time.time - _recordingStartTime,
                PartID       = payload.PartID,
                SocketID     = payload.SocketID,
                PartPosition = part.transform.position,
                PartRotation = part.transform.rotation
            });
        }

        // ── Replay ────────────────────────────────────────────────────────

        public void StartReplay()
        {
            if (_isRecording) StopRecording();
            if (_timeline.Count == 0)
            {
                SDKLog.Warn("[VRAssemblySDK] No recording to replay.");
                return;
            }

            StopAllCoroutines();
            StartCoroutine(ReplayCoroutine());
        }

        public void StopReplay()
        {
            if (_isReplaying)
            {
                StopAllCoroutines();
                _isReplaying = false;
                OnReplayFinished?.Invoke();
            }
        }

        private IEnumerator ReplayCoroutine()
        {
            _isReplaying = true;
            OnReplayStarted?.Invoke();

            // Reset all parts to initial positions
            RestoreInitialStates();
            yield return new WaitForSeconds(0.5f);

            float speed       = Mathf.Max(0.1f, _playbackSpeed);
            float totalTime   = _timeline.Count > 0 ? _timeline[_timeline.Count - 1].Timestamp : 0f;
            float replayStart = Time.time;

            int eventIndex = 0;
            while (eventIndex < _timeline.Count)
            {
                float replayElapsed = (Time.time - replayStart) * speed;
                float progress      = totalTime > 0f ? Mathf.Clamp01(replayElapsed / totalTime) : 1f;
                OnReplayProgress?.Invoke(progress);

                var ev = _timeline[eventIndex];
                if (replayElapsed >= ev.Timestamp)
                {
                    ApplySnapEvent(ev);
                    eventIndex++;
                }

                yield return null;
            }

            _isReplaying = false;
            OnReplayFinished?.Invoke();
        }

        private void ApplySnapEvent(SnapEvent ev)
        {
            if (!_partCache.TryGetValue(ev.PartID, out var part)) return;

            var rb = part.GetComponent<Rigidbody>();
            if (rb != null) rb.isKinematic = true;

            part.transform.SetPositionAndRotation(ev.PartPosition, ev.PartRotation);

            if (_socketCache.TryGetValue(ev.SocketID, out var socket))
                part.transform.SetParent(socket.SnapTransform, worldPositionStays: true);
        }

        // ── Reset ─────────────────────────────────────────────────────────

        public void RestoreInitialStates()
        {
            // Sockets first: release occupants (and any XRI hold) so nothing pulls parts back.
            foreach (var socket in _socketCache.Values)
                socket.ResetSocket();

            foreach (var state in _initialStates)
            {
                if (!_partCache.TryGetValue(state.PartID, out var part)) continue;

                // Use the SAME restore as a session reset (authored parent, scale, visibility, state,
                // physics freeze/restore). The old inline version un-parented with worldPositionStays:false,
                // which turned a part's small local scale under a scaled CAD root into its WORLD scale —
                // the part came back hugely oversized — and never reset state or visibility.
                part.ResetPart();

                // Then place it where it was when recording began (world pose; scale/parent stay authored).
                part.transform.SetPositionAndRotation(state.WorldPosition, state.WorldRotation);
            }
        }

        // ── Public properties ─────────────────────────────────────────────

        public bool  IsRecording  => _isRecording;
        public bool  IsReplaying  => _isReplaying;
        public int   EventCount   => _timeline.Count;
        public float PlaybackSpeed
        {
            get => _playbackSpeed;
            set => _playbackSpeed = Mathf.Max(0.1f, value);
        }
    }
}

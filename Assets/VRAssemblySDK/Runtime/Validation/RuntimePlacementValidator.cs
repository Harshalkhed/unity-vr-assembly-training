using System;
using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Validation
{
    /// <summary>
    /// Phase 3A — Runtime Placement Validator
    ///
    /// Validates whether a part has been placed correctly in a socket and
    /// provides assembly correctness scoring for training systems.
    ///
    /// Runs independently of AssemblySessionManager so that advanced training
    /// hooks (error counting, time tracking, partial credit) can subscribe
    /// without coupling to session logic.
    ///
    /// Responsibilities:
    ///   - Detect incorrect placements (wrong part in wrong socket).
    ///   - Score partial placements (correct part, wrong orientation).
    ///   - Raise PlacementValidated events consumed by training pipelines.
    ///   - Provide error recovery by ejecting incorrectly-placed parts.
    ///
    /// Does NOT gate session progression — that remains in AssemblySessionManager.
    /// </summary>
    public class RuntimePlacementValidator : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────

        [Header("Scoring")]
        [Tooltip("Angle tolerance (degrees) for scoring a placement as 'correct orientation'.")]
        [SerializeField] private float _orientationTolerance = 15f;

        [Tooltip("Score at or above which a placement is considered fully correct (0-1).")]
        [Range(0f, 1f)]
        [SerializeField] private float _correctThreshold = 0.9f;

        [Header("Error Recovery")]
        [Tooltip("When true, incorrectly-placed parts are automatically ejected from their socket.")]
        [SerializeField] private bool _autoEjectOnError = false;

        [Tooltip("Force (N) applied to eject the part from its socket.")]
        [SerializeField] private float _ejectForce = 2f;

        // ── Result type ───────────────────────────────────────────────────

        public enum PlacementResult { Correct, WrongPart, WrongSocket, IncorrectOrientation, Partial }

        public struct PlacementValidationResult
        {
            public PlacementResult Result;
            public string          PartID;
            public string          SocketID;
            public float           Score;         // 0-1
            public string          DiagnosticMessage;
        }

        // ── Events ────────────────────────────────────────────────────────

        public event System.Action<PlacementValidationResult> OnPlacementValidated;

        // ── Internal state ────────────────────────────────────────────────

        // Tracks cumulative error count per part for training analytics
        private readonly Dictionary<string, int> _errorCountByPart = new();

        // ── Public API ────────────────────────────────────────────────────

        /// <summary>
        /// Called by AssemblySocket after AcceptPart() completes.
        /// Validates correctness and raises the result event.
        /// </summary>
        public PlacementValidationResult ValidatePlacement(
            AssemblablePart part, AssemblySocket socket)
        {
            if (part == null || socket == null)
            {
                return new PlacementValidationResult
                {
                    Result           = PlacementResult.WrongPart,
                    DiagnosticMessage = "Null part or socket reference."
                };
            }

            var result = Evaluate(part, socket);
            RecordResult(result, part.PartID);
            OnPlacementValidated?.Invoke(result);

            if (_autoEjectOnError && result.Result != PlacementResult.Correct)
                EjectPart(part, socket);

            return result;
        }

        public int GetErrorCount(string partID)
        {
            _errorCountByPart.TryGetValue(partID, out int count);
            return count;
        }

        public void ResetErrorCounts() => _errorCountByPart.Clear();

        /// <summary>
        /// Returns a 0-1 score representing overall assembly correctness
        /// (fraction of correctly-placed parts out of total required).
        /// </summary>
        public float GetAssemblyCorrectnessScore(AssemblyDefinition definition,
            IReadOnlyDictionary<string, string> snappedParts)
        {
            if (definition == null || definition.parts.Count == 0) return 0f;

            int correct = 0;
            foreach (var partData in definition.parts)
                if (snappedParts.ContainsKey(partData.partID)) correct++;

            return (float)correct / definition.parts.Count;
        }

        // ── Private helpers ───────────────────────────────────────────────

        private PlacementValidationResult Evaluate(AssemblablePart part, AssemblySocket socket)
        {
            string pid = part.PartID;
            string sid = socket.SocketID;

            // 1. Wrong part in this socket?
            bool correctPart = string.IsNullOrEmpty(socket.AcceptsPartID)
                            || socket.AcceptsPartID == pid;

            if (!correctPart)
                return new PlacementValidationResult
                {
                    Result           = PlacementResult.WrongPart,
                    PartID           = pid,
                    SocketID         = sid,
                    Score            = 0f,
                    DiagnosticMessage = $"Part '{pid}' placed in socket '{sid}' which expects '{socket.AcceptsPartID}'."
                };

            // 2. Orientation check
            float angle = Quaternion.Angle(part.transform.rotation, socket.SnapTransform.rotation);
            float orientScore = Mathf.Clamp01(1f - angle / Mathf.Max(_orientationTolerance, 0.001f));

            if (angle > _orientationTolerance)
                return new PlacementValidationResult
                {
                    Result           = PlacementResult.IncorrectOrientation,
                    PartID           = pid,
                    SocketID         = sid,
                    Score            = orientScore,
                    DiagnosticMessage = $"Part '{pid}' placed at {angle:F1}° from expected orientation."
                };

            // 3. Correct
            return new PlacementValidationResult
            {
                Result           = PlacementResult.Correct,
                PartID           = pid,
                SocketID         = sid,
                Score            = 1f,
                DiagnosticMessage = "Correct."
            };
        }

        private void RecordResult(PlacementValidationResult result, string partID)
        {
            if (result.Result == PlacementResult.Correct) return;

            if (!_errorCountByPart.TryAdd(partID, 1))
                _errorCountByPart[partID]++;

            SDKLog.Warn($"[VRAssemblySDK] Placement error ({result.Result}): {result.DiagnosticMessage}");
        }

        private void EjectPart(AssemblablePart part, AssemblySocket socket)
        {
            socket.ReleasePart();
            var rb = part.GetComponent<Rigidbody>();
            if (rb == null) return;

            rb.isKinematic = false;
            // Eject outward from socket
            var ejectDir = (part.transform.position - socket.SnapTransform.position).normalized;
            if (ejectDir.sqrMagnitude < 0.01f) ejectDir = Vector3.up;
            rb.AddForce(ejectDir * _ejectForce, ForceMode.Impulse);
        }
    }
}

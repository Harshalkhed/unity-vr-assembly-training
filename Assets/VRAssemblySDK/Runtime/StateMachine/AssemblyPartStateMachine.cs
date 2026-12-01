using System;
using UnityEngine;
using VRAssemblySDK.Interfaces;

namespace VRAssemblySDK.StateMachine
{
    // ─────────────────────────────────────────────────────────────────────
    // State enum — matches spec exactly
    // ─────────────────────────────────────────────────────────────────────

    public enum AssemblyPartState
    {
        Idle,
        Hovered,
        Grabbed,
        HoveringSocket,
        Snapping,
        Snapped,
        Locked,
        Completed
    }

    // ─────────────────────────────────────────────────────────────────────
    // Transition table (valid edges)
    // ─────────────────────────────────────────────────────────────────────

    public static class AssemblyPartStateTransitions
    {
        /// <summary>
        /// Returns true when the transition from <paramref name="from"/> → <paramref name="to"/>
        /// is legally defined. Illegal transitions log a warning in debug builds.
        /// </summary>
        public static bool IsValid(AssemblyPartState from, AssemblyPartState to)
        {
            return (from, to) switch
            {
                (AssemblyPartState.Idle,           AssemblyPartState.Hovered)        => true,
                (AssemblyPartState.Idle,           AssemblyPartState.Grabbed)        => true,  // XRI selectEntered can fire without a prior hover event
                (AssemblyPartState.Idle,           AssemblyPartState.Snapping)       => true,  // every snap, any backend: FinalizeSnap releases the socket's hold (→ Idle) before OnPartSnapped
                (AssemblyPartState.Hovered,        AssemblyPartState.Idle)           => true,
                (AssemblyPartState.Hovered,        AssemblyPartState.Grabbed)        => true,
                (AssemblyPartState.Grabbed,        AssemblyPartState.Idle)           => true,  // dropped mid-air
                (AssemblyPartState.Grabbed,        AssemblyPartState.HoveringSocket) => true,
                (AssemblyPartState.Grabbed,        AssemblyPartState.Snapping)       => true,  // socket ForceSelect / hand-to-socket handoff while still held
                (AssemblyPartState.HoveringSocket, AssemblyPartState.Grabbed)        => true,  // left socket range
                (AssemblyPartState.HoveringSocket, AssemblyPartState.Snapping)       => true,
                (AssemblyPartState.Snapping,       AssemblyPartState.Snapped)        => true,
                (AssemblyPartState.Snapped,        AssemblyPartState.Grabbed)        => true,  // armed removable part pulled directly from socket
                (AssemblyPartState.Snapping,       AssemblyPartState.Grabbed)        => true,  // snap cancelled
                (AssemblyPartState.Snapped,        AssemblyPartState.Locked)         => true,
                (AssemblyPartState.Locked,         AssemblyPartState.Snapped)        => true,  // unlocked for removal (maintenance procedures)
                (AssemblyPartState.Locked,         AssemblyPartState.Completed)      => true,
                // Allow hard reset from any state back to Idle (e.g. session reset)
                (_,                                AssemblyPartState.Idle)           => true,
                _ => false
            };
        }
    }

    // ─────────────────────────────────────────────────────────────────────
    // State machine runtime — attached to AssemblablePart
    // ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Manages state transitions for a single AssemblablePart.
    /// Raises events that other systems (feedback, sequence manager, analytics) subscribe to.
    /// Does NOT contain interaction logic — that lives in AssemblablePart.
    /// </summary>
    public class AssemblyPartStateMachine
    {
        public AssemblyPartState CurrentState { get; private set; } = AssemblyPartState.Idle;

        // Events — subscribe to react to transitions without polling
        public event Action<AssemblyPartState, AssemblyPartState> OnStateChanged;
        public event Action                                        OnPartCompleted;

        private readonly string _partID;   // for log messages
        private readonly bool   _logTransitions;

        public AssemblyPartStateMachine(string partID, bool logTransitions = false)
        {
            _partID         = partID;
            _logTransitions = logTransitions;
        }

        /// <summary>
        /// Attempts to transition to <paramref name="newState"/>.
        /// Silently ignored if the same state; warns on illegal transition.
        /// </summary>
        public bool TryTransition(AssemblyPartState newState)
        {
            if (CurrentState == newState) return false;

            if (!AssemblyPartStateTransitions.IsValid(CurrentState, newState))
            {
                SDKLog.Warn(
                    $"[VRAssemblySDK] Invalid transition {CurrentState} → {newState} " +
                    $"on part '{_partID}'");
                return false;
            }

            var previous = CurrentState;
            CurrentState = newState;

            if (_logTransitions)
                SDKLog.Info($"[VRAssemblySDK] Part '{_partID}': {previous} → {newState}");

            OnStateChanged?.Invoke(previous, newState);

            if (newState == AssemblyPartState.Completed)
                OnPartCompleted?.Invoke();

            return true;
        }

        /// <summary>
        /// Force-resets to Idle regardless of current state (use for session reset only).
        /// </summary>
        public void ForceReset()
        {
            var previous = CurrentState;
            CurrentState = AssemblyPartState.Idle;
            OnStateChanged?.Invoke(previous, AssemblyPartState.Idle);
        }
    }
}

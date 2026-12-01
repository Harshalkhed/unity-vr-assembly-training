using System;
using UnityEngine;

namespace VRAssemblySDK.Safety
{
    /// <summary>What kind of precondition a safety gate represents (informational — all kinds are confirmed the same way).</summary>
    public enum SafetyGateKind { PpeConfirmation = 0, LockOutConfirmation = 1, ToolPresence = 2, Custom = 3 }

    /// <summary>
    /// One safety precondition a step can require before its sockets unlock (PRD 6.4: "represent safety rules and
    /// process constraints as runtime-validatable conditions"; CLAUDE.md: make safety gates explicit and testable).
    ///
    /// A gate is confirmed by the host app calling <c>AssemblySessionManager.ConfirmGate(gateID)</c> — e.g. from a
    /// VR UI checklist, an instructor control, or a real PPE/lockout sensor adapter. The SDK does not assume HOW a
    /// gate is confirmed, only that it is, by ID.
    /// </summary>
    [Serializable]
    public class SafetyGateData
    {
        [Tooltip("Stable ID referenced by AssemblyStepData.requiredGateIDs, e.g. GATE-PPE-GLOVES.")]
        public string gateID;
        public string description;
        public SafetyGateKind kind = SafetyGateKind.Custom;
    }
}

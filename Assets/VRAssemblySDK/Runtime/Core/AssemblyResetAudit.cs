using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Core
{
    /// <summary>
    /// Explains — per component — whether a session reset really put everything back.
    ///
    /// <see cref="CheckParts"/> and <see cref="CheckSockets"/> are cheap and run automatically after
    /// every reset (see <see cref="AssemblySessionManager"/>). <see cref="Run"/> additionally scans the
    /// scene (joints, unlinked reset-aware systems) and is meant for on-demand use from the
    /// Assembly Graph window, never a hot path.
    ///
    /// Every finding names the part/socket and the concrete cause, e.g. "scale differs from its start by
    /// 0.99 — the part may look shrunk or enlarged, or invisible".
    /// </summary>
    public static class AssemblyResetAudit
    {
        /// <summary>Scale drift above this (local scale units) is reported.</summary>
        public const float ScaleTolerance = 1e-3f;

        /// <summary>A part further than this from any sane position is reported as lost.</summary>
        public const float LostDistanceMetres = 1000f;

        // ── Parts ─────────────────────────────────────────────────────────

        public static void CheckParts(IEnumerable<AssemblablePart> parts, float positionTolerance,
                                      List<ValidationIssue> issues)
        {
            foreach (var part in parts)
            {
                if (part == null) continue;
                var info = part.GetResetInfo();
                string id = string.IsNullOrEmpty(info.PartID) ? part.name : info.PartID;

                if (info.ShouldBeActive && !info.ActiveSelf)
                    issues.Add(Error($"part '{id}' is deactivated after reset (it started active) — something disabled it.", part));

                if (info.ParentLost)
                    issues.Add(Error($"part '{id}': its authored parent was destroyed, so it could only be restored to its " +
                                     "starting world position.", part));

                if (float.IsNaN(info.DistanceFromStart) || float.IsInfinity(info.DistanceFromStart) ||
                    info.DistanceFromStart > LostDistanceMetres)
                    issues.Add(Error($"part '{id}' has an invalid or extreme position after reset " +
                                     "(physics blow-up or a script moved it far away).", part));

                if (info.ScaleError > ScaleTolerance)
                    issues.Add(Error($"part '{id}' scale differs from its start by {info.ScaleError * 100f:0.#}% (world size) — it may look shrunk, " +
                                     "enlarged or invisible (a re-parent under a scaled root rewrote its local scale).", part));

                if (info.RenderersDisabled > 0)
                    issues.Add(Warning($"part '{id}' has {info.RenderersDisabled} renderer(s) disabled that started enabled.", part));

                if (info.HasJoint)
                    issues.Add(Warning($"part '{id}' has a Joint attached; a joint can pull the part back to its old position " +
                                       "after reset. Remove or reset it in the script that created it.", part));

                // Seated / held parts are placed by their socket or hand, not by the start pose;
                // only an Idle part must be at its starting position.
                if (info.State == AssemblyPartState.Idle && info.DistanceFromStart > positionTolerance &&
                    info.DistanceFromStart <= LostDistanceMetres)
                    issues.Add(Warning($"part '{id}' is {info.DistanceFromStart * 100f:F1} cm from its starting pose. " +
                                       "Something moved it after reset (physics contact, a script, or another interactor holding it).", part));
            }
        }

        // ── Sockets ───────────────────────────────────────────────────────

        /// <summary>A socket that still reports an occupant whose part is idle has stale occupancy.</summary>
        public static void CheckSockets(IEnumerable<AssemblySocket> sockets, List<ValidationIssue> issues)
        {
            foreach (var socket in sockets)
            {
                if (socket == null) continue;

                // A socket must sit at world scale 1: parts parented under it keep their WORLD size, so a
                // skewed socket resizes them — the "object scale changes when placed" symptom.
                var s = socket.SnapTransform != null ? socket.SnapTransform.lossyScale : socket.transform.lossyScale;
                if (Mathf.Abs(s.x - 1f) > 0.01f || Mathf.Abs(s.y - 1f) > 0.01f || Mathf.Abs(s.z - 1f) > 0.01f)
                    issues.Add(Warning($"socket '{socket.SocketID}' has world scale ({s.x:F3}, {s.y:F3}, {s.z:F3}), not (1,1,1) — " +
                                       "parts snapped into it will change size. Put it under an unscaled parent.", socket));

                if (!socket.IsOccupied) continue;

                if (socket.Occupant is AssemblablePart occupant && occupant.CurrentState == AssemblyPartState.Idle)
                    issues.Add(Error($"socket '{socket.SocketID}' still lists '{occupant.PartID}' as seated although that part " +
                                     "is idle — stale occupancy blocks it from accepting a part.", socket));
            }
        }

        // ── Whole scene (on demand) ───────────────────────────────────────

        /// <summary>Full audit: parts, sockets, joints connected to parts, and reset-aware systems not linked to the session.</summary>
        public static List<ValidationIssue> Run(AssemblySessionManager session, float positionTolerance = 0.02f)
        {
            var issues = new List<ValidationIssue>();
            var parts = Object.FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None);

            // Start poses are captured in Awake, so part start-pose checks only mean something while playing;
            // in Edit mode they would report every part as displaced.
            if (Application.isPlaying) CheckParts(parts, positionTolerance, issues);
            var sockets = Object.FindObjectsByType<AssemblySocket>(FindObjectsSortMode.None);
            CheckSockets(sockets, issues);
            CheckSocketCoverage(sockets, issues);
            CheckUnmanagedSockets(issues);
            CheckConnectedJoints(parts, issues);
            CheckUnlinkedSystems(session, issues);
            return issues;
        }

        /// <summary>
        /// Finds sockets that would show a second, unexpected target for a part: two sockets of the same role
        /// accepting the same part (duplicates), and sockets that accept ANY part (an "open" socket that draws
        /// a ghost and takes whatever is carried past it).
        /// </summary>
        public static void CheckSocketCoverage(IEnumerable<AssemblySocket> sockets, List<ValidationIssue> issues)
        {
            var byKey = new Dictionary<string, List<AssemblySocket>>();
            foreach (var socket in sockets)
            {
                if (socket == null) continue;

                if (string.IsNullOrEmpty(socket.AcceptsPartID))
                {
                    issues.Add(Warning($"socket '{socket.SocketID}' on '{socket.name}' accepts ANY part (no acceptsPartID) — " +
                                       "it will show a ghost and take whatever is carried near it. Assign a part or remove the socket.", socket));
                    continue;
                }

                string key = (socket.IsStaging ? "tray:" : "install:") + socket.AcceptsPartID;
                if (!byKey.TryGetValue(key, out var list)) byKey[key] = list = new List<AssemblySocket>(2);
                list.Add(socket);
            }

            foreach (var kv in byKey)
            {
                if (kv.Value.Count < 2) continue;
                bool tray = kv.Key.StartsWith("tray:");
                var names = string.Join(", ", kv.Value.ConvertAll(s => $"'{s.name}'"));
                issues.Add(Warning($"{kv.Value.Count} {(tray ? "tray" : "install")} sockets accept part " +
                                   $"'{kv.Key.Substring(kv.Key.IndexOf(':') + 1)}': {names} — the part has two targets, so two ghosts can appear.",
                                   kv.Value[0]));
            }
        }

        // A plain XRI socket (no AssemblySocket) still shows XRI hover meshes and grabs objects, but the SDK
        // neither validates nor tracks it — usually a leftover from manual setup.
        private static void CheckUnmanagedSockets(List<ValidationIssue> issues)
        {
            foreach (var xr in Object.FindObjectsByType<XRSocketInteractor>(FindObjectsSortMode.None))
                if (xr.GetComponent<AssemblySocket>() == null)
                    issues.Add(Warning($"'{PathOf(xr.transform)}' is an XRSocketInteractor with no AssemblySocket — the SDK does not manage it " +
                                       "(no validation, session tracking or ghost target). Remove it or add an AssemblySocket.", xr));
        }

        // Joints that live on OTHER objects (e.g. a wrench) but are connected to a part.
        private static void CheckConnectedJoints(AssemblablePart[] parts, List<ValidationIssue> issues)
        {
            var bodies = new Dictionary<Rigidbody, AssemblablePart>(parts.Length);
            foreach (var p in parts)
            {
                var rb = p != null ? p.GetComponent<Rigidbody>() : null;
                if (rb != null) bodies[rb] = p;
            }

            foreach (var joint in Object.FindObjectsByType<Joint>(FindObjectsSortMode.None))
            {
                if (joint.connectedBody == null || !bodies.TryGetValue(joint.connectedBody, out var part)) continue;
                if (joint.gameObject == part.gameObject) continue;   // already reported on the part itself

                issues.Add(Warning($"'{joint.name}' has a {joint.GetType().Name} connected to part '{part.PartID}'; " +
                                   "it can drag the part after reset.", joint));
            }
        }

        // Systems that keep per-attempt state but were never linked to the session's reset.
        private static void CheckUnlinkedSystems(AssemblySessionManager session, List<ValidationIssue> issues)
        {
            if (session == null)
            {
                issues.Add(Warning("no AssemblySessionManager in the scene — there is no reset to run.", null));
                return;
            }

            foreach (var mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                if (mb is not ISessionResettable resettable) continue;
                if (!Contains(session.ResetParticipants, resettable))
                    issues.Add(Warning($"{mb.GetType().Name} on '{mb.name}' keeps per-attempt state but is not linked to the " +
                                       "session reset (it registers itself in Start; check it is enabled and finds the session).", mb));
            }
        }

        private static bool Contains(IReadOnlyList<ISessionResettable> list, ISessionResettable item)
        {
            for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], item)) return true;
            return false;
        }

        private static string PathOf(Transform t)
        {
            var parts = new List<string>(6);
            for (var c = t; c != null && parts.Count < 6; c = c.parent) parts.Add(c.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static ValidationIssue Error(string message, Object context) =>
            new ValidationIssue { Severity = ValidationSeverity.Error, Message = message, Context = context };

        private static ValidationIssue Warning(string message, Object context) =>
            new ValidationIssue { Severity = ValidationSeverity.Warning, Message = message, Context = context };
    }
}

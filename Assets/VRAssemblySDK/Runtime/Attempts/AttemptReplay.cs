using System.Collections.Generic;

namespace VRAssemblySDK.Attempts
{
    /// <summary>
    /// The assembly's LOGICAL state after folding an attempt's events up to some point — which parts are
    /// snapped where, which are parked on a tray, how many steps are done, what safety events have happened.
    /// NOT a 3D pose snapshot: the trail records what happened (part/socket/step IDs), not exact transforms, so
    /// this reconstructs state for REVIEW (what did the learner do, in what state did that leave things), not a
    /// frame-accurate visual animation of the attempt. See <see cref="AttemptReplay"/> for why.
    /// </summary>
    public sealed class ReplaySnapshot
    {
        public int EventIndex = -1;
        public float ElapsedSeconds;
        public string LastEventSummary = "(start)";

        public readonly Dictionary<string, string> SnappedParts = new();   // partID -> socketID
        public readonly HashSet<string> StagedParts = new();
        public readonly HashSet<string> ConfirmedGates = new();

        public int StepsCompleted;
        public int CriticalViolations;
        public int Warnings;

        internal ReplaySnapshot Clone()
        {
            var c = new ReplaySnapshot
            {
                EventIndex = EventIndex, ElapsedSeconds = ElapsedSeconds, LastEventSummary = LastEventSummary,
                StepsCompleted = StepsCompleted, CriticalViolations = CriticalViolations, Warnings = Warnings,
            };
            foreach (var kv in SnappedParts) c.SnappedParts[kv.Key] = kv.Value;
            foreach (var p in StagedParts) c.StagedParts.Add(p);
            foreach (var g in ConfirmedGates) c.ConfirmedGates.Add(g);
            return c;
        }
    }

    /// <summary>
    /// Replays a durable <see cref="AttemptRecord"/> by folding its events in order (PRD 6.4 "replay"; FR 15:
    /// "inspect sufficient evidence to understand why a result was awarded"). Reconstructs the LOGICAL assembly
    /// state at any point in the attempt — not a 3D animation: <see cref="AttemptEvent"/> records part/socket/
    /// step IDs, never transforms, so there is nothing here to play back frame-accurately in the scene. A
    /// pose-accurate visual replay would need the trail to capture poses too, which it deliberately does not
    /// (every added field is a cost paid on every attempt, forever — this stays out until something needs it).
    /// Pure runtime-safe C#; same "reads the record only" discipline as <see cref="AttemptScorer"/>.
    /// </summary>
    public static class AttemptReplay
    {
        /// <summary>The state after event <paramref name="uptoIndex"/> (inclusive). -1 = before anything happened.</summary>
        public static ReplaySnapshot Snapshot(AttemptRecord record, int uptoIndex)
        {
            var snapshot = new ReplaySnapshot();
            if (record?.events == null) return snapshot;

            int last = System.Math.Min(uptoIndex, record.events.Count - 1);
            for (int i = 0; i <= last; i++)
                Fold(snapshot, record.events[i]);
            return snapshot;
        }

        /// <summary>One snapshot per event, in order — the full timeline, for a scrubber or a step-by-step report.</summary>
        public static List<ReplaySnapshot> Timeline(AttemptRecord record)
        {
            var timeline = new List<ReplaySnapshot>();
            if (record?.events == null) return timeline;

            var running = new ReplaySnapshot();
            foreach (var e in record.events)
            {
                if (e == null) continue;
                Fold(running, e);
                timeline.Add(running.Clone());
            }
            return timeline;
        }

        private static void Fold(ReplaySnapshot s, AttemptEvent e)
        {
            s.EventIndex++;
            s.ElapsedSeconds = e.t;
            s.LastEventSummary = Describe(e);

            switch (e.type)
            {
                case AttemptEventType.PartInstalled:
                    s.SnappedParts[e.partID] = e.socketID;
                    s.StagedParts.Remove(e.partID);
                    break;
                case AttemptEventType.PartRemoved:
                    s.SnappedParts.Remove(e.partID);
                    break;
                case AttemptEventType.PartStaged:
                    s.StagedParts.Add(e.partID);
                    break;
                case AttemptEventType.PartUnstaged:
                    s.StagedParts.Remove(e.partID);
                    break;
                case AttemptEventType.StepCompleted:
                    s.StepsCompleted++;
                    break;
                case AttemptEventType.SafetyGateConfirmed:
                    s.ConfirmedGates.Add(e.detail);
                    break;
                case AttemptEventType.SafetyViolation:
                    if (e.detail == "critical") s.CriticalViolations++; else s.Warnings++;
                    break;
            }
        }

        /// <summary>One human-readable line for this event — what a reviewer reads in the timeline report.</summary>
        public static string Describe(AttemptEvent e)
        {
            switch (e.type)
            {
                case AttemptEventType.Started:             return "Attempt started";
                case AttemptEventType.PartInstalled:       return $"Installed '{e.partID}' into '{e.socketID}'";
                case AttemptEventType.PartRemoved:         return $"Removed '{e.partID}' from '{e.socketID}'";
                case AttemptEventType.PartStaged:          return $"Parked '{e.partID}' on its tray/table slot";
                case AttemptEventType.PartUnstaged:        return $"Picked '{e.partID}' back up off its tray/table slot";
                case AttemptEventType.StepCompleted:       return $"Step '{e.stepID}' completed" + (string.IsNullOrEmpty(e.sopStepID) ? "" : $" (SOP {e.sopStepID})");
                case AttemptEventType.Completed:           return "Attempt completed";
                case AttemptEventType.Abandoned:           return $"Attempt abandoned ({e.detail})";
                case AttemptEventType.SafetyGateConfirmed: return $"Safety gate '{e.detail}' confirmed";
                case AttemptEventType.SafetyViolation:     return $"{(e.detail == "critical" ? "CRITICAL" : "Warning")}: '{e.partID}' forbidden during step '{e.stepID}'";
                case AttemptEventType.ActionReported:      return $"'{e.socketID}' reported {e.detail} on '{e.partID}'";
                default:                                   return e.type.ToString();
            }
        }
    }
}

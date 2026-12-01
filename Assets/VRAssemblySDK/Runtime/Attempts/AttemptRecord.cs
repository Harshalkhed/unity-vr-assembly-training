using System;
using System.Collections.Generic;
using System.Linq;
using VRAssemblySDK.Content;

namespace VRAssemblySDK.Attempts
{
    /// <summary>Practice and formal assessment stay distinct (CLAUDE.md): only the recorded mode differs, never silently.</summary>
    public enum AttemptMode { Practice = 0, Assessment = 1 }

    public enum AttemptOutcome { InProgress = 0, Completed = 1, Abandoned = 2 }

    public enum AttemptEventType
    {
        Started = 0, PartInstalled = 1, PartRemoved = 2, PartStaged = 3, PartUnstaged = 4,
        StepCompleted = 5, Completed = 6, Abandoned = 7,
        SafetyGateConfirmed = 8,
        SafetyViolation = 9,   // a forbidden action; critical-vs-warning severity is in AttemptEvent.detail
        ActionReported = 10,   // an accepted ReportAction (Operate/UseTool/Inspect/Confirm) — partID=targetID, detail=value
    }

    /// <summary>One thing the learner did (or the session concluded), in order. Immutable once appended.</summary>
    [Serializable]
    public class AttemptEvent
    {
        public int seq;
        public AttemptEventType type;
        [UnityEngine.Tooltip("Seconds since the attempt started (session clock).")]
        public float t;
        public string utc;
        [UnityEngine.Tooltip("Simulation step the event happened in (AssemblyStepData.ResolvedStepID).")]
        public string stepID;
        [UnityEngine.Tooltip("SOP step the simulation step is linked to — the head of the traceability chain. Empty if unlinked.")]
        public string sopStepID;
        public int stepIndex;
        public string partID;
        public string socketID;
        public string detail;
        [UnityEngine.Tooltip("SHA-256 over the previous event's chain value and this event's fields — edits or removals break it.")]
        public string chain;

        // t is hashed at millisecond precision, invariant culture: a JSON round-trip of the float must not break the chain.
        internal string Canonical() =>
            $"{seq}|{(int)type}|{t.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)}|{utc}|{stepID}|{sopStepID}|{stepIndex}|{partID}|{socketID}|{detail}";
    }

    /// <summary>
    /// One learner attempt: an immutable header (who, on what content, how) plus an append-only event list. Everything
    /// downstream — assessment, replay, instructor view, LMS export — reads this and nothing else.
    ///
    /// Persisted as JSON Lines: line 1 is the header (events empty), every later line is one <see cref="AttemptEvent"/>.
    /// Outcome and end time are DERIVED from the last event, so the file never needs rewriting.
    /// </summary>
    [Serializable]
    public class AttemptRecord
    {
        public const int CurrentSchema = 1;

        public int schemaVersion = CurrentSchema;
        public string attemptID;
        public AttemptMode mode;
        [UnityEngine.Tooltip("Opaque learner reference supplied by the host/LMS adapter. Empty = anonymous / local.")]
        public string learnerRef;
        public string device;
        public string assemblyID;
        public string sopVersion;
        [UnityEngine.Tooltip("ContentManifest.Reference the attempt ran against. Empty = unpinned (never valid evidence for an assessment).")]
        public string contentRef;
        public string startedUtc;

        public List<AttemptEvent> events = new();

        public AttemptOutcome Outcome => events.Count == 0 ? AttemptOutcome.InProgress : events[events.Count - 1].type switch
        {
            AttemptEventType.Completed => AttemptOutcome.Completed,
            AttemptEventType.Abandoned => AttemptOutcome.Abandoned,
            _ => AttemptOutcome.InProgress,
        };

        public string EndedUtc => Outcome == AttemptOutcome.InProgress ? null : events[events.Count - 1].utc;

        /// <summary>Header-only copy (what line 1 of the file holds).</summary>
        public AttemptRecord Header() => new AttemptRecord
        {
            schemaVersion = schemaVersion, attemptID = attemptID, mode = mode, learnerRef = learnerRef, device = device,
            assemblyID = assemblyID, sopVersion = sopVersion, contentRef = contentRef, startedUtc = startedUtc,
        };

        public static string NextChain(string previousChain, AttemptEvent e) =>
            ContentManifest.Sha256Hex(System.Text.Encoding.UTF8.GetBytes((previousChain ?? "") + "#" + e.Canonical()));

        /// <summary>Rebuilds a record from its JSON Lines. Null when the header line is missing or unreadable; bad event lines are skipped and reported by <see cref="Verify"/>.</summary>
        public static AttemptRecord FromLines(IEnumerable<string> lines)
        {
            var all = lines?.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            if (all == null || all.Count == 0) return null;

            AttemptRecord rec;
            try { rec = UnityEngine.JsonUtility.FromJson<AttemptRecord>(all[0]); }
            catch (ArgumentException) { return null; }
            if (rec == null || string.IsNullOrEmpty(rec.attemptID)) return null;

            rec.events = new List<AttemptEvent>();
            foreach (var line in all.Skip(1))
            {
                try { rec.events.Add(UnityEngine.JsonUtility.FromJson<AttemptEvent>(line)); }
                catch (ArgumentException) { rec.events.Add(null); }   // keep the slot so Verify reports the damage
            }
            return rec;
        }

        /// <summary>Tamper / damage check: consecutive sequence numbers and an unbroken hash chain. Empty list = intact.</summary>
        public List<string> Verify()
        {
            var problems = new List<string>();
            if (string.IsNullOrEmpty(attemptID)) problems.Add("AT-NO-ID: attempt has no attemptID.");
            if (schemaVersion != CurrentSchema) problems.Add($"AT-SCHEMA: schema {schemaVersion} is not supported (expected {CurrentSchema}).");

            string chain = "";
            for (int i = 0; i < events.Count; i++)
            {
                var e = events[i];
                if (e == null) { problems.Add($"AT-UNREADABLE: event line {i + 1} could not be read."); return problems; }
                if (e.seq != i) problems.Add($"AT-SEQ: event {i} has seq {e.seq} — events are missing, reordered or duplicated.");
                chain = NextChain(chain, e);
                if (e.chain != chain) { problems.Add($"AT-CHAIN: event {i} ({e.type}) does not match its hash — the record was edited."); return problems; }
                if (i < events.Count - 1 && (e.type == AttemptEventType.Completed || e.type == AttemptEventType.Abandoned))
                    problems.Add($"AT-AFTER-END: event {i + 1} follows the attempt's end.");
            }
            if (events.Count > 0 && events[0].type != AttemptEventType.Started) problems.Add("AT-NO-START: first event is not Started.");
            return problems;
        }
    }
}

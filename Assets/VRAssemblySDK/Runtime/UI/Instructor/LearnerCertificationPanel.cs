using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using VRAssemblySDK.Attempts;
using VRAssemblySDK.Core;
using VRAssemblySDK.UI.ProcedureBoard;

namespace VRAssemblySDK.UI.Instructor
{
    /// <summary>
    /// Instructor/observer-facing certification status for the active learner on the active assembly
    /// (PRD 6.5/6.6: completion records, skill status, recertification, instructor sign-off) — deliberately
    /// separate from the learner-facing <c>ProcedureBoardController</c>; compliance/certification state is
    /// instructor evidence, not learner guidance (CLAUDE.md: "make instructor evidence explainable" is a
    /// different concern from learner feedback).
    ///
    /// AUTHORITY: reads from local attempt files (the same <c>.jsonl</c> files <see cref="AttemptRecorder"/>
    /// writes) via <see cref="LearnerRecordBuilder"/> — never recomputes scoring itself. A real LMS integration
    /// should replace the on-disk scan with its own learner-record service behind an adapter; this is the local,
    /// adapter-less fallback (same posture as <see cref="LearnerRecordStore"/>).
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/UI/Learner Certification Panel")]
    public class LearnerCertificationPanel : MonoBehaviour
    {
        [Header("Sources (auto-found if empty)")]
        [SerializeField] private AssemblySessionManager _session;
        [SerializeField] private AttemptRecorder _recorder;
        [SerializeField] private AttemptScoringPolicy _scoringPolicy;
        [SerializeField] private RecertificationPolicy _recertPolicy;

        [Tooltip("Overrides which learner this panel shows. Empty = the active AttemptRecorder's LearnerRef.")]
        [SerializeField] private string _learnerRefOverride;

        [Header("Style")]
        [SerializeField] private ProcedureBoardStyleSettings _style;

        [Header("View (built automatically when empty)")]
        [SerializeField] internal LearnerCertificationView _view;

        private bool _initialized;
        private bool _sourcesSubscribed;

        public event Action<LearnerRecord> RecordUpdated;
        public LearnerRecord CurrentRecord { get; private set; }
        public LearnerCertificationView View => _view;

        private void Awake() => Initialize();
        private void OnEnable() { Initialize(); SubscribeSources(); Refresh(); }
        private void OnDisable() => UnsubscribeSources();
        private void OnDestroy() => UnsubscribeSources();

        /// <summary>Builds the view from code when none is assigned (idempotent).</summary>
        public void EnsureBuilt()
        {
            if (_view == null) LearnerCertificationPanelBuilder.Build(this, _style);
        }

        private void Initialize()
        {
            if (_initialized) return;
            if (_session  == null) _session  = FindAnyObjectByType<AssemblySessionManager>();
            if (_recorder == null) _recorder = FindAnyObjectByType<AttemptRecorder>();
            EnsureBuilt();
            _initialized = true;
        }

        private void SubscribeSources()
        {
            if (_sourcesSubscribed) return;
            _sourcesSubscribed = true;
            if (_session != null) _session.OnSessionCompleted += HandleSessionCompleted;
        }

        private void UnsubscribeSources()
        {
            if (!_sourcesSubscribed) return;
            _sourcesSubscribed = false;
            if (_session != null) _session.OnSessionCompleted -= HandleSessionCompleted;
        }

        // A reset-mid-attempt also matters (the attempt just became Abandoned on disk), but OnSessionCompleted
        // is the common case and keeps this symmetric with how AttemptRecorder itself closes records.
        private void HandleSessionCompleted() => Refresh();

        /// <summary>Re-reads attempt files from disk and rebuilds the status. Call after any attempt concludes.</summary>
        public void Refresh()
        {
            Initialize();
            string learnerRef = !string.IsNullOrWhiteSpace(_learnerRefOverride) ? _learnerRefOverride : _recorder?.LearnerRef;
            string assemblyID = _session?.Definition?.assemblyID;

            if (string.IsNullOrEmpty(learnerRef) || string.IsNullOrEmpty(assemblyID))
            {
                CurrentRecord = null;
                _view.ShowUnavailable(string.IsNullOrEmpty(learnerRef)
                    ? "No learner set (AttemptRecorder.LearnerRef is empty)." : "No assembly bound to this session.");
                return;
            }

            string dir = Path.Combine(Application.persistentDataPath, _recorder != null ? _recorder.Folder : "VRAssemblySDK/Attempts");
            Refresh(LoadAttemptsFromDisk(dir), learnerRef, assemblyID, LearnerRecordStore.LoadSignOff(Path.Combine(dir, "signoffs"), learnerRef, assemblyID));
        }

        /// <summary>
        /// Rebuilds the status from an explicit attempt list instead of scanning disk — the seam tests use, and
        /// usable by a host that already has attempts in memory (e.g. an LMS adapter) without a round-trip to disk.
        /// </summary>
        public void Refresh(IEnumerable<AttemptRecord> attempts, string learnerRef, string assemblyID, InstructorSignOff signOff = null)
        {
            Initialize();
            CurrentRecord = LearnerRecordBuilder.Build(attempts, learnerRef, assemblyID, _scoringPolicy, _recertPolicy, signOff: signOff);
            _view.Bind(CurrentRecord, _style);
            RecordUpdated?.Invoke(CurrentRecord);
        }

        private static List<AttemptRecord> LoadAttemptsFromDisk(string dir)
        {
            var list = new List<AttemptRecord>();
            if (!Directory.Exists(dir)) return list;
            foreach (var file in Directory.GetFiles(dir, "*.jsonl"))
            {
                AttemptRecord record = null;
                try { record = AttemptRecord.FromLines(File.ReadAllLines(file)); }
                catch (IOException) { }
                if (record != null) list.Add(record);
            }
            return list;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VRAssemblySDK.Attempts
{
    /// <summary>Where attempt lines go. Return true ONLY when the line is durably stored; false (or an exception) means it is not.</summary>
    public interface IAttemptSink
    {
        bool TryWrite(string line);
    }

    /// <summary>Appends each line to a local .jsonl file and flushes it to disk before reporting success.</summary>
    public sealed class JsonLinesFileSink : IAttemptSink
    {
        private readonly string _path;
        public JsonLinesFileSink(string path) { _path = path; }

        public bool TryWrite(string line)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                using var fs = new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read);
                var bytes = new UTF8Encoding(false).GetBytes(line + "\n");
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(true);          // to the device, not just the OS cache
                return true;
            }
            catch (Exception) { return false; }
        }
    }

    /// <summary>
    /// Owns one attempt's record and its durable-write contract (PRD 6.4/6.6, CLAUDE.md: "record assessment-critical
    /// events durably or report explicit synchronization failure").
    ///
    /// Every appended event is also kept in memory and queued for the sink. A failed write never loses data and never
    /// throws into gameplay: the line stays queued, <see cref="SyncFailed"/> turns true (and <see cref="OnSyncStateChanged"/>
    /// fires) so the UI can say so, and the queue is retried — in order — on the next append or <see cref="Flush"/>.
    /// Pure C#; no Unity objects, so it is unit-testable and adapter-friendly.
    /// </summary>
    public sealed class AttemptLog
    {
        private readonly IAttemptSink _sink;
        private readonly Queue<string> _unsent = new Queue<string>();
        private string _chain = "";

        public AttemptRecord Record { get; }

        /// <summary>True while at least one line has not been durably written.</summary>
        public bool SyncFailed { get; private set; }

        public int UnsentCount => _unsent.Count;
        public bool IsClosed => Record.Outcome != AttemptOutcome.InProgress;

        /// <summary>Raised with the new <see cref="SyncFailed"/> value whenever it changes.</summary>
        public event Action<bool> OnSyncStateChanged;

        public AttemptLog(AttemptRecord header, IAttemptSink sink)
        {
            Record = header ?? throw new ArgumentNullException(nameof(header));
            _sink = sink ?? throw new ArgumentNullException(nameof(sink));
            if (string.IsNullOrEmpty(Record.attemptID)) Record.attemptID = Guid.NewGuid().ToString("N");
            if (string.IsNullOrEmpty(Record.startedUtc)) Record.startedUtc = DateTime.UtcNow.ToString("o");

            _unsent.Enqueue(UnityEngine.JsonUtility.ToJson(Record.Header()));
            Drain();
        }

        /// <summary>
        /// Appends an event (seq, UTC time and hash chain are filled in here). Returns null once the attempt has ended —
        /// a closed record is immutable.
        /// </summary>
        public AttemptEvent Append(AttemptEvent e)
        {
            if (e == null || IsClosed) return null;

            e.seq = Record.events.Count;
            e.t = (float)Math.Round(e.t, 3);
            if (string.IsNullOrEmpty(e.utc)) e.utc = DateTime.UtcNow.ToString("o");
            _chain = AttemptRecord.NextChain(_chain, e);
            e.chain = _chain;

            Record.events.Add(e);
            _unsent.Enqueue(UnityEngine.JsonUtility.ToJson(e));
            Drain();
            return e;
        }

        /// <summary>Retries every unsent line in order. True when nothing is left unsent.</summary>
        public bool Flush() => Drain();

        private bool Drain()
        {
            bool ok = true;
            while (_unsent.Count > 0)
            {
                bool written;
                try { written = _sink.TryWrite(_unsent.Peek()); }
                catch (Exception) { written = false; }

                if (!written) { ok = false; break; }
                _unsent.Dequeue();
            }

            bool failed = !ok;
            if (failed != SyncFailed)
            {
                SyncFailed = failed;
                OnSyncStateChanged?.Invoke(failed);
            }
            return ok;
        }
    }
}

#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using UnityEngine;

namespace VRAssemblySDK.Diagnostics
{
    /// <summary>One captured console message.</summary>
    public readonly struct SDKLogEntry
    {
        public readonly double  Time;       // seconds since startup
        public readonly LogType Type;
        public readonly string  Message;
        public readonly string  Stack;      // only kept for errors/exceptions/asserts, truncated

        public SDKLogEntry(double time, LogType type, string message, string stack)
        { Time = time; Type = type; Message = message; Stack = stack; }

        public bool IsProblem => Type != LogType.Log;
    }

    /// <summary>
    /// Small fixed-size ring buffer of recent console messages, so a diagnostics report can include "what the
    /// console said" without anyone copying it out. Thread-safe (Unity raises logs from worker threads too).
    /// Development diagnostics only: compiled out of release builds.
    /// </summary>
    public static class SDKLogBuffer
    {
        public const int Capacity = 400;
        private const int MaxMessage = 1000, MaxStack = 600;

        private static readonly object Lock = new object();
        private static readonly SDKLogEntry[] Ring = new SDKLogEntry[Capacity];
        private static int _next;      // where the next entry is written
        private static int _count;
        private static bool _installed;

        // Unity's Time.* may only be read on the main thread, and logs arrive from worker threads (e.g. package
        // background services). A Stopwatch is thread-safe; the report only needs seconds since capture began.
        private static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>Starts capturing (idempotent). Runs automatically in players; the Editor calls it on load.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            Application.logMessageReceivedThreaded += OnLog;
        }

        private static void OnLog(string message, string stack, LogType type)
        {
            if (message != null && message.Length > MaxMessage) message = message.Substring(0, MaxMessage) + "…";
            string keptStack = null;
            if (type != LogType.Log && type != LogType.Warning && !string.IsNullOrEmpty(stack))
                keptStack = stack.Length > MaxStack ? stack.Substring(0, MaxStack) + "…" : stack;

            lock (Lock)
            {
                Ring[_next] = new SDKLogEntry(Clock.Elapsed.TotalSeconds, type, message, keptStack);
                _next = (_next + 1) % Capacity;
                if (_count < Capacity) _count++;
            }
        }

        /// <summary>Entries oldest → newest. <paramref name="problemsAndSdkOnly"/> keeps warnings/errors and any "[VRAssemblySDK]" line.</summary>
        public static List<SDKLogEntry> Snapshot(bool problemsAndSdkOnly = true)
        {
            var list = new List<SDKLogEntry>(_count);
            lock (Lock)
            {
                int start = _count < Capacity ? 0 : _next;
                for (int i = 0; i < _count; i++)
                {
                    var e = Ring[(start + i) % Capacity];
                    if (problemsAndSdkOnly && !e.IsProblem && (e.Message == null || !e.Message.Contains("[VRAssemblySDK]")))
                        continue;
                    list.Add(e);
                }
            }
            return list;
        }

        public static int Count { get { lock (Lock) return _count; } }

        public static void Clear() { lock (Lock) { _next = 0; _count = 0; } }

        /// <summary>Appends a message directly (used by tests; normal capture goes through the Unity log callback).</summary>
        public static void AddForTest(LogType type, string message) => OnLog(message, null, type);
    }
}
#endif

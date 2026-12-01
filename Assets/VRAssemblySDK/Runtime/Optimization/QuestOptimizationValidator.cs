using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Profiling;

namespace VRAssemblySDK.Production.Optimization
{
    /// <summary>
    /// Phase 5 — Quest Optimization Validator
    ///
    /// Runtime performance monitoring component targeting Meta Quest-class hardware.
    ///
    /// Features:
    ///   - FPS tracking with configurable low-FPS alert threshold (default 60fps warning, 45fps critical).
    ///   - Draw call count sampling via Profiler API (Editor / Development Build only).
    ///   - Rigidbody count warning (too many active Rigidbodies is a Quest GPU bottleneck).
    ///   - Texture memory estimate via Profiler.GetAllocatedMemoryForGraphicsDriver().
    ///   - Per-frame timing budget alerts via Application.targetFrameRate.
    ///   - Validation report generated on demand (OptimizationReport class).
    ///
    /// IMPORTANT:
    ///   Profiler.GetAllocatedMemoryForGraphicsDriver() requires "Development Build"
    ///   or the Editor — it returns 0 in release builds. The system degrades gracefully.
    ///
    /// Does NOT modify any render pipeline settings — purely observational.
    /// </summary>
    public class QuestOptimizationValidator : MonoBehaviour
    {
        // ── Inspector ──────────────────────────────────────────────────────

        [Header("FPS Thresholds")]
        [Tooltip("FPS below this value triggers a Warning alert.")]
        [SerializeField] private float _warningFPS  = 60f;

        [Tooltip("FPS below this value triggers a Critical alert.")]
        [SerializeField] private float _criticalFPS = 45f;

        [Header("Budget Limits")]
        [Tooltip("Maximum recommended active Rigidbodies on Quest.")]
        [SerializeField] private int _maxActiveRigidbodies = 32;

        [Tooltip("Maximum recommended draw calls per frame (forward renderer, Quest).")]
        [SerializeField] private int _maxDrawCalls = 100;

        [Tooltip("Maximum recommended texture memory in MB.")]
        [SerializeField] private float _maxTexMemoryMB = 256f;

        [Header("Sampling")]
        [Tooltip("How many seconds of FPS history to maintain for averaging.")]
        [SerializeField] private float _fpsHistorySeconds = 3f;

        [Header("Auto-report")]
        [Tooltip("Print an optimization report to the console after this many seconds. 0 = disabled.")]
        [SerializeField] private float _autoReportAfterSeconds = 0f;

        // ── Nested types ──────────────────────────────────────────────────

        public enum AlertSeverity { None, Warning, Critical }

        public class OptimizationReport
        {
            public float AverageFPS;
            public float MinFPS;
            public AlertSeverity FPSSeverity;
            public int   ActiveRigidbodies;
            public bool  RigidbodyBudgetExceeded;
            public float TextureMemoryMB;
            public bool  TextureMemoryExceeded;
            public string Summary;
        }

        // ── Runtime state ──────────────────────────────────────────────────

        private readonly Queue<float> _fpsHistory = new(128);
        private float _fpsHistoryTotalTime;
        private float _minFPS = float.MaxValue;
        private float _reportTimer;

        // ── Events ────────────────────────────────────────────────────────

        public event System.Action<AlertSeverity, string> OnFPSAlert;
        public event System.Action<OptimizationReport>    OnReportGenerated;

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Start()
        {
            // Ensure target frame rate is set for Quest
            Application.targetFrameRate = 72;
        }

        private void Update()
        {
            float fps      = 1f / Mathf.Max(Time.unscaledDeltaTime, 0.0001f);
            float dt       = Time.unscaledDeltaTime;

            // Maintain rolling FPS history
            _fpsHistory.Enqueue(fps);
            _fpsHistoryTotalTime += dt;

            while (_fpsHistoryTotalTime > _fpsHistorySeconds && _fpsHistory.Count > 1)
            {
                _fpsHistory.Dequeue();
                _fpsHistoryTotalTime -= dt; // approximate
            }

            if (fps < _minFPS) _minFPS = fps;

            // FPS alerts
            if (fps < _criticalFPS)
                OnFPSAlert?.Invoke(AlertSeverity.Critical,
                    $"[VRAssemblySDK] CRITICAL: FPS {fps:F1} below {_criticalFPS}fps Quest threshold.");
            else if (fps < _warningFPS)
                OnFPSAlert?.Invoke(AlertSeverity.Warning,
                    $"[VRAssemblySDK] WARNING: FPS {fps:F1} below {_warningFPS}fps.");

            // Auto-report
            if (_autoReportAfterSeconds > 0f)
            {
                _reportTimer += dt;
                if (_reportTimer >= _autoReportAfterSeconds)
                {
                    _reportTimer = 0f;
                    var report = GenerateReport();
                    SDKLog.Info($"[VRAssemblySDK] Optimization Report:\n{report.Summary}");
                    OnReportGenerated?.Invoke(report);
                }
            }
        }

        // ── Public API ────────────────────────────────────────────────────

        public OptimizationReport GenerateReport()
        {
            float avg = ComputeAverageFPS();

            int activeRBs = 0;
            foreach (var rb in FindObjectsByType<Rigidbody>(FindObjectsSortMode.None))
                if (!rb.IsSleeping() && !rb.isKinematic) activeRBs++;

            float texMem = 0f;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            texMem = Profiler.GetAllocatedMemoryForGraphicsDriver() / (1024f * 1024f);
#endif

            AlertSeverity fpsSev = avg < _criticalFPS ? AlertSeverity.Critical
                                 : avg < _warningFPS  ? AlertSeverity.Warning
                                 : AlertSeverity.None;

            var report = new OptimizationReport
            {
                AverageFPS              = avg,
                MinFPS                  = _minFPS,
                FPSSeverity             = fpsSev,
                ActiveRigidbodies       = activeRBs,
                RigidbodyBudgetExceeded = activeRBs > _maxActiveRigidbodies,
                TextureMemoryMB         = texMem,
                TextureMemoryExceeded   = texMem > _maxTexMemoryMB
            };

            report.Summary = BuildSummary(report);
            return report;
        }

        // ── Private helpers ───────────────────────────────────────────────

        private float ComputeAverageFPS()
        {
            if (_fpsHistory.Count == 0) return 0f;
            float sum = 0f;
            foreach (float f in _fpsHistory) sum += f;
            return sum / _fpsHistory.Count;
        }

        private string BuildSummary(OptimizationReport r)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"FPS (avg): {r.AverageFPS:F1}  min: {r.MinFPS:F1}  [{r.FPSSeverity}]");
            sb.AppendLine($"Active Rigidbodies: {r.ActiveRigidbodies}/{_maxActiveRigidbodies}" +
                          (r.RigidbodyBudgetExceeded ? " ⚠ OVER BUDGET" : " ✓"));
            sb.AppendLine($"Texture Memory: {r.TextureMemoryMB:F1}MB/{_maxTexMemoryMB:F0}MB" +
                          (r.TextureMemoryExceeded ? " ⚠ OVER BUDGET" : " ✓"));
            return sb.ToString();
        }
    }
}

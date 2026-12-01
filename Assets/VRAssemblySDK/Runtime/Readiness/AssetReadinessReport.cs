using System.Collections.Generic;
using System.Linq;
using System.Text;
using VRAssemblySDK.Interfaces;

namespace VRAssemblySDK.Readiness
{
    /// <summary>Overall readiness of an asset (or of a whole set).</summary>
    public enum ReadinessVerdict { Ready = 0, ReadyWithWarnings = 1, NotReady = 2 }

    /// <summary>One finding: a stable code, what is wrong, and how to fix it.</summary>
    public sealed class ReadinessFinding
    {
        public string Code;                    // stable, e.g. AR-SCALE-NONUNIFORM — safe to reference in docs and tests
        public ValidationSeverity Severity;
        public string Message;
        public string Repair;                  // actionable fix; the PRD asks for repair guidance, not just detection
        public string Path;                    // hierarchy path of the object concerned
        public UnityEngine.Object Target;      // for ping/select in the Editor
    }

    /// <summary>Metrics gathered while analysing one asset.</summary>
    public sealed class AssetMetrics
    {
        public int Renderers, Triangles, Materials, Colliders, MaxTextureSize, HierarchyDepth;
        public UnityEngine.Vector3 Size;
        public float PivotOffsetRatio;
    }

    /// <summary>The readiness of ONE asset (a part root).</summary>
    public sealed class AssetReadiness
    {
        public string Name;
        public string Path;
        public UnityEngine.GameObject Object;    // the analysed object (for ping/select and version lookup in the Editor)
        public readonly AssetMetrics Metrics = new AssetMetrics();
        public readonly List<ReadinessFinding> Findings = new List<ReadinessFinding>();

        /// <summary>Source asset path / GUID / content hash, filled in by the Editor so a version can be pinned.</summary>
        public string SourceInfo;

        public int Errors => Findings.Count(f => f.Severity == ValidationSeverity.Error);
        public int Warnings => Findings.Count(f => f.Severity == ValidationSeverity.Warning);

        public ReadinessVerdict Verdict =>
            Errors > 0 ? ReadinessVerdict.NotReady : Warnings > 0 ? ReadinessVerdict.ReadyWithWarnings : ReadinessVerdict.Ready;
    }

    /// <summary>Readiness of a set of assets (typically every part of an assembly), with set-level budgets.</summary>
    public sealed class ReadinessReport
    {
        public readonly List<AssetReadiness> Assets = new List<AssetReadiness>();
        public readonly List<ReadinessFinding> SetFindings = new List<ReadinessFinding>();   // budgets, empty set…
        public int TotalTriangles;

        public IEnumerable<ReadinessFinding> AllFindings => Assets.SelectMany(a => a.Findings).Concat(SetFindings);
        public int Errors => AllFindings.Count(f => f.Severity == ValidationSeverity.Error);
        public int Warnings => AllFindings.Count(f => f.Severity == ValidationSeverity.Warning);

        public ReadinessVerdict Verdict =>
            Errors > 0 ? ReadinessVerdict.NotReady : Warnings > 0 ? ReadinessVerdict.ReadyWithWarnings : ReadinessVerdict.Ready;

        public static string Label(ReadinessVerdict v) =>
            v == ReadinessVerdict.Ready ? "READY" : v == ReadinessVerdict.ReadyWithWarnings ? "READY WITH WARNINGS" : "NOT READY";

        public string ToMarkdown(string title = "Asset Readiness Report")
        {
            var sb = new StringBuilder(8 * 1024);
            sb.AppendLine($"# {title}").AppendLine();
            sb.AppendLine($"**Overall: {Label(Verdict)}** — {Assets.Count} asset(s), {VRAssemblySDK.Core.NumberFormat.N0(TotalTriangles)} triangles, {Errors} error(s), {Warnings} warning(s).").AppendLine();

            sb.AppendLine("| Asset | Verdict | Triangles | Materials | Max texture | Size (m) | Errors | Warnings |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|");
            foreach (var a in Assets)
                sb.AppendLine($"| {Cell(a.Name)} | {Label(a.Verdict)} | {VRAssemblySDK.Core.NumberFormat.N0(a.Metrics.Triangles)} | {a.Metrics.Materials} | " +
                              $"{(a.Metrics.MaxTextureSize > 0 ? a.Metrics.MaxTextureSize.ToString() : "—")} | " +
                              $"{a.Metrics.Size.x:0.##} × {a.Metrics.Size.y:0.##} × {a.Metrics.Size.z:0.##} | {a.Errors} | {a.Warnings} |");
            sb.AppendLine();

            if (SetFindings.Count > 0)
            {
                sb.AppendLine("## Set-level findings").AppendLine();
                foreach (var f in SetFindings) AppendFinding(sb, f);
                sb.AppendLine();
            }

            foreach (var a in Assets.Where(x => x.Findings.Count > 0))
            {
                sb.AppendLine($"## {a.Name}").AppendLine();
                if (!string.IsNullOrEmpty(a.SourceInfo)) sb.AppendLine($"_Source: {a.SourceInfo}_").AppendLine();
                foreach (var f in a.Findings.OrderByDescending(x => x.Severity)) AppendFinding(sb, f);
                sb.AppendLine();
            }
            return sb.ToString();
        }

        private static void AppendFinding(StringBuilder sb, ReadinessFinding f)
        {
            sb.AppendLine($"- **{f.Severity}** `{f.Code}` — {f.Message}");
            if (!string.IsNullOrEmpty(f.Repair)) sb.AppendLine($"  - *Fix:* {f.Repair}");
        }

        private static string Cell(string s) => string.IsNullOrEmpty(s) ? "—" : s.Replace("|", "\\|");
    }
}

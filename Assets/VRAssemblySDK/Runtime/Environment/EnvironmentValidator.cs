using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.Readiness;

namespace VRAssemblySDK.Devices
{
    /// <summary>The environment's findings against ONE device profile.</summary>
    public sealed class EnvironmentReport
    {
        public DeviceProfile Profile;
        public readonly List<ReadinessFinding> Findings = new List<ReadinessFinding>();

        public int Errors => Findings.Count(f => f.Severity == ValidationSeverity.Error);
        public int Warnings => Findings.Count(f => f.Severity == ValidationSeverity.Warning);
        public ReadinessVerdict Verdict => Errors > 0 ? ReadinessVerdict.NotReady : Warnings > 0 ? ReadinessVerdict.ReadyWithWarnings : ReadinessVerdict.Ready;
    }

    /// <summary>One measurement judged against several profiles.</summary>
    public sealed class EnvironmentSet
    {
        public EnvironmentMetrics Metrics;
        public readonly List<EnvironmentReport> Reports = new List<EnvironmentReport>();

        public string ToMarkdown(string title = "Environment Validation Report")
        {
            var m = Metrics;
            var sb = new StringBuilder(8 * 1024);
            sb.AppendLine($"# {title}").AppendLine();

            sb.AppendLine("## Measured").AppendLine();
            sb.AppendLine($"- pipeline `{m.PipelineName}`, MSAA {m.Msaa}x, render scale {m.RenderScale:0.##}, shadow distance {m.ShadowDistance:0.#} m");
            sb.AppendLine($"- {VRAssemblySDK.Core.NumberFormat.N0(m.Triangles)} triangles, {m.Renderers} renderers, {m.MaterialSlots} material slots (draw-call proxy), {m.SkinnedMeshes} skinned meshes");
            sb.AppendLine($"- {m.TotalLights} lights: {m.RealtimeAdditionalLights} realtime additional ({m.ShadowedAdditionalLights} with shadows), {m.RealtimeReflectionProbes} realtime reflection probes");
            sb.AppendLine($"- ~{m.TextureMemoryMB:0.#} MB of textures ({m.TextureSizes.Count} distinct, largest {(m.TextureSizes.Count > 0 ? m.TextureSizes.Max(t => t.Value) : 0)} px) — an estimate from the formats in memory now; the device build may differ");
            sb.AppendLine($"- {m.DynamicRigidbodies} dynamic rigidbodies, {m.NonConvexMeshColliders} non-convex mesh colliders, {m.ActiveCameras} active camera(s), {m.InteractionManagers} XR interaction manager(s)");
            sb.AppendLine($"- counts are upper bounds: every enabled renderer/light is counted whether or not it is visible").AppendLine();

            sb.AppendLine("## Verdict per device").AppendLine();
            sb.AppendLine("| Device | Target FPS | Verdict | Errors | Warnings |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var r in Reports)
                sb.AppendLine($"| {r.Profile.displayName} | {r.Profile.targetFps} | {ReadinessReport.Label(r.Verdict)} | {r.Errors} | {r.Warnings} |");
            sb.AppendLine();

            foreach (var r in Reports.Where(x => x.Findings.Count > 0))
            {
                sb.AppendLine($"## {r.Profile.displayName}").AppendLine();
                foreach (var f in r.Findings.OrderByDescending(x => x.Severity))
                {
                    sb.AppendLine($"- **{f.Severity}** `{f.Code}` — {f.Message}");
                    if (!string.IsNullOrEmpty(f.Repair)) sb.AppendLine($"  - *Fix:* {f.Repair}");
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }
    }

    /// <summary>
    /// Environment validation (PRD 6.3): judges a measured scene against a device profile — performance budgets,
    /// lighting, textures, render settings, scene wiring and learner reach — with a verdict and a repair hint per
    /// finding. Pure logic over <see cref="EnvironmentMetrics"/>; no scene access, so it is cheap and unit-testable.
    /// </summary>
    public static class EnvironmentValidator
    {
        public static EnvironmentSet ValidateScene(IEnumerable<DeviceProfile> profiles = null)
        {
            var set = new EnvironmentSet { Metrics = EnvironmentMeasurer.Measure() };
            foreach (var p in profiles ?? DeviceProfile.CreateAllDefaults()) set.Reports.Add(Evaluate(set.Metrics, p));
            return set;
        }

        public static EnvironmentReport Evaluate(EnvironmentMetrics m, DeviceProfile p)
        {
            var report = new EnvironmentReport { Profile = p };
            if (m == null || p == null) return report;
            var add = new Adder(report, p);

            // ── Budgets ───────────────────────────────────────────────────
            add.Budget("ENV-GEO-TRIS", "Triangles", m.Triangles, p.trianglesBudget,
                "Decimate heavy meshes (see the asset readiness report), add LODs, or remove geometry the learner never sees; bake or hide the surrounding environment.",
                Where("Heaviest", m.HeaviestGeometry));
            add.Budget("ENV-DRAW-CALLS", "Draw calls (renderers × material slots)", m.MaterialSlots, p.drawCallsBudget,
                "Merge meshes and materials, atlas textures, enable SRP Batcher / GPU instancing, mark static geometry Batching Static.");
            add.Budget("ENV-PHYS-RB", "Dynamic rigidbodies", m.DynamicRigidbodies, p.dynamicRigidbodiesBudget,
                "Make parts that never move kinematic; put to sleep or remove physics from decoration.");
            add.Budget("ENV-PHYS-MESHCOL", "Non-convex mesh colliders", m.NonConvexMeshColliders, p.nonConvexMeshCollidersBudget,
                "Replace with primitive or convex colliders.");
            add.Budget("ENV-LIGHT-REALTIME", "Realtime additional lights", m.RealtimeAdditionalLights, p.realtimeAdditionalLightsBudget,
                "Bake lights (Lightmap Bake Type = Baked), or replace point lights with a few spot lights.");
            add.Budget("ENV-LIGHT-SHADOWS", "Shadow-casting additional lights", m.ShadowedAdditionalLights, p.shadowedAdditionalLightsBudget,
                "Set Shadow Type = None on additional lights (or bake them). Too many shadowed lights also makes URP drop shadow maps — the 'Too many additional punctual lights shadows' warning.",
                Where("Most are under", m.ShadowedLightGroups));
            add.Budget("ENV-REFLECT-REALTIME", "Realtime reflection probes", m.RealtimeReflectionProbes, p.realtimeReflectionProbesBudget,
                "Use Baked reflection probes.");
            add.Budget("ENV-TEX-MEMORY", "Texture memory (MB)", m.TextureMemoryMB, p.textureMemoryBudgetMB,
                "Lower texture import Max Size, use ASTC compression for Android, remove unused textures.");

            var oversize = m.OversizeTextures(p.textureSizeMax);
            if (oversize.Count > 0)
            {
                bool severe = oversize.Any(t => t.Value > p.textureSizeMax * p.errorFactor);
                string worst = string.Join(", ", oversize.Take(3).Select(t => $"{t.Key} ({t.Value}px)"));
                add.Finding("ENV-TEX-SIZE", severe ? ValidationSeverity.Error : ValidationSeverity.Warning,
                    $"{oversize.Count} texture(s) above {p.textureSizeMax}px for {p.displayName}; worst: {worst}.",
                    "Lower their import Max Size for the Android platform unless they fill the learner's view.");
            }

            // ── Render settings ───────────────────────────────────────────
            if (m.ShadowDistance > p.shadowDistanceMax)
                add.Finding("ENV-SHADOW-DISTANCE", ValidationSeverity.Warning, $"Shadow distance {m.ShadowDistance:0.#} m exceeds {p.shadowDistanceMax:0.#} m for {p.displayName}.",
                    "Lower Shadow Distance in the URP asset; a training station rarely needs shadows beyond the room.");
            if (m.Msaa > p.msaaMax)
                add.Finding("ENV-MSAA", m.Msaa > p.msaaMax * p.errorFactor ? ValidationSeverity.Error : ValidationSeverity.Warning, $"MSAA {m.Msaa}x exceeds {p.msaaMax}x for {p.displayName}.",
                    "Lower MSAA in the URP asset.");
            if (m.RenderScale > p.renderScaleMax)
                add.Finding("ENV-RENDERSCALE", ValidationSeverity.Warning, $"Render scale {m.RenderScale:0.##} exceeds {p.renderScaleMax:0.##} for {p.displayName}.",
                    "Lower Render Scale in the URP asset (or set it per device).");

            // ── Scene wiring ──────────────────────────────────────────────
            bool vr = p.deviceClass != DeviceClass.Desktop;
            if (!m.HasPlayer)
                add.Finding("ENV-CAM-NONE", ValidationSeverity.Error, "No active camera — the learner has no viewpoint.", "Add the XR rig (or a desktop camera) and tag its camera MainCamera.");
            else if (m.ActiveCameras > 1)
                add.Finding("ENV-CAM-MULTI", ValidationSeverity.Warning, $"{m.ActiveCameras} active cameras render every frame.", "Disable or remove extra cameras; each one is a full extra render.");

            if (m.InteractionManagers == 0)
                add.Finding("ENV-XRI-NOMANAGER", vr ? ValidationSeverity.Error : ValidationSeverity.Info,
                    "No XR Interaction Manager in the scene" + (vr ? " — nothing can be grabbed or snapped." : " (fine for desktop-only control)."),
                    "Add an XR Interaction Manager (it ships with the XR Interaction Setup).");
            else if (m.InteractionManagers > 1)
                add.Finding("ENV-XRI-MULTIPLE", ValidationSeverity.Warning, $"{m.InteractionManagers} XR Interaction Managers — interactors and interactables register with different managers.", "Keep exactly one.");

            if (m.MissingMaterialSlots > 0)
                add.Finding("ENV-REF-MATERIAL", ValidationSeverity.Error, $"{m.MissingMaterialSlots} renderer material slot(s) are empty (render magenta/invisible)." + Names(m.MissingMaterialObjects), "Assign materials or trim the slot count.");
            if (m.MissingMeshes > 0)
                add.Finding("ENV-REF-MESH", ValidationSeverity.Error, $"{m.MissingMeshes} MeshRenderer(s) have no mesh." + Names(m.MissingMeshObjects), "Reassign the mesh or remove the renderer.");
            foreach (var missing in m.MissingReferences.Take(10))
                add.Finding("ENV-REF-MISSING", ValidationSeverity.Error, missing, "Remove the missing component or restore the script/prefab.");

            // ── Reach ─────────────────────────────────────────────────────
            if (!m.HasPlayer)
                add.Finding("ENV-REACH-SKIPPED", ValidationSeverity.Info, "Reach was not evaluated: there is no learner camera to measure from.", null);
            else
                EvaluateReach(m, p, add);

            return report;
        }

        // ── Reach ─────────────────────────────────────────────────────────

        private static void EvaluateReach(EnvironmentMetrics m, DeviceProfile p, Adder add)
        {
            var far = new List<string>();
            var height = new List<string>();

            foreach (var t in m.Targets.Where(t => t.Kind != TargetKind.Board))
            {
                float d = Horizontal(m.PlayerPosition, t.Position);
                if (d > p.walkRadius) far.Add($"{t.Name} ({d:0.#} m)");

                float h = t.Position.y - m.FloorY;
                if (h < p.interactionMinHeight || h > p.interactionMaxHeight) height.Add($"{t.Name} ({h:0.##} m)");
            }

            if (far.Count > 0)
                add.Finding("ENV-REACH-FAR", ValidationSeverity.Warning,
                    $"{far.Count} interaction target(s) are more than {p.walkRadius:0.#} m from where the learner starts: {Join(far)}.",
                    "Move the station closer, or add a teleport/locomotion point near them; confirm learners are meant to walk that far.");
            if (height.Count > 0)
                add.Finding("ENV-REACH-HEIGHT", ValidationSeverity.Warning,
                    $"{height.Count} interaction target(s) are outside the comfortable height band {p.interactionMinHeight:0.##}–{p.interactionMaxHeight:0.##} m above the floor: {Join(height)}.",
                    "Raise/lower the workstation or the part, or provide a stand/step; very low and very high targets cause strain and are hard to grab.");

            var longCarries = new List<string>();
            foreach (var t in m.Targets.Where(t => t.Kind == TargetKind.TraySlot && t.HasPair))
            {
                float carry = Vector3.Distance(t.Position, t.PairedPosition);
                if (carry > p.stagingMaxDistance) longCarries.Add($"{t.PairedWith}: {carry:0.#} m");
            }
            if (longCarries.Count > 0)
                add.Finding("ENV-TRAY-FAR", ValidationSeverity.Warning,
                    $"Tray slot(s) are far from where the part is removed (more than {p.stagingMaxDistance:0.#} m): {Join(longCarries)}.",
                    "Place the tray/table next to the assembly so a removed part is a short carry, not a walk.");

            foreach (var b in m.Targets.Where(t => t.Kind == TargetKind.Board))
            {
                float d = Horizontal(m.PlayerPosition, b.Position);
                if (d < p.boardDistanceRange.x || d > p.boardDistanceRange.y)
                    add.Finding("ENV-BOARD-DISTANCE", ValidationSeverity.Warning,
                        $"Procedure board '{b.Name}' is {d:0.#} m from the learner (readable range {p.boardDistanceRange.x:0.#}–{p.boardDistanceRange.y:0.#} m).",
                        "Move the board (or use its Recenter command) so it sits about 1.2–1.8 m from the learner without blocking the work area.");
            }
        }

        // " Label: A (6.1M), B (800K)." — where the cost sits, largest first; null when nothing was recorded.
        private static string Where(string label, List<KeyValuePair<string, long>> items)
        {
            if (items == null || items.Count == 0) return null;
            return " " + label + ": " + string.Join(", ", items.Select(kv => $"{kv.Key} ({Short(kv.Value)})")) + ".";
        }

        private static string Names(List<string> paths) =>
            paths == null || paths.Count == 0 ? "" : " Found at: " + string.Join(", ", paths) + ".";

        private static string Short(long v)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return v >= 1000000 ? (v / 1000000.0).ToString("0.#", inv) + "M"
                 : v >= 1000    ? (v / 1000.0).ToString("0.#", inv) + "K"
                                : v.ToString(inv);
        }

        private static float Horizontal(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
        private static string Join(List<string> items) => string.Join(", ", items.Take(5)) + (items.Count > 5 ? $", … (+{items.Count - 5} more)" : "");

        // ── Finding builder ───────────────────────────────────────────────

        private sealed class Adder
        {
            private readonly EnvironmentReport _r; private readonly DeviceProfile _p;
            public Adder(EnvironmentReport r, DeviceProfile p) { _r = r; _p = p; }

            public void Finding(string code, ValidationSeverity sev, string msg, string fix) =>
                _r.Findings.Add(new ReadinessFinding { Code = code, Severity = sev, Message = msg, Repair = fix });

            // Warning above the budget; Error above errorFactor × budget. A budget of 0 means "none allowed".
            public void Budget(string code, string what, double value, double budget, string fix, string where = null)
            {
                if (value <= budget) return;
                bool error = value > budget * _p.errorFactor;
                string over = budget > 0 ? $" ({value / budget:0.0}× the budget)" : "";
                Finding(code, error ? ValidationSeverity.Error : ValidationSeverity.Warning,
                    $"{what}: {Format(value)} exceeds the {_p.displayName} budget of {Format(budget)}{over}.{where}", fix);
            }

            // Invariant culture: "250,000" everywhere, not the machine locale's grouping (en-IN would print 2,50,000).
            private static string Format(double v) =>
                v >= 1000 ? v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)
                          : v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}

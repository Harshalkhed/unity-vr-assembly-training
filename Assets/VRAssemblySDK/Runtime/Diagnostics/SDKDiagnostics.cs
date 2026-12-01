#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using VRAssemblySDK.Core;
using VRAssemblySDK.Devices;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.Readiness;
using VRAssemblySDK.Sequence;
using VRAssemblySDK.Sop;
using VRAssemblySDK.Snap;
using VRAssemblySDK.StateMachine;
using VRAssemblySDK.UI.ProcedureBoard;
using VRAssemblySDK.Validation;
using VRAssemblySDK.Visuals.Feedback;
using VRAssemblySDK.Visuals.Ghost;
using VRAssemblySDK.Visuals.Highlight;
using VRAssemblySDK.Visuals.Labels;

namespace VRAssemblySDK.Diagnostics
{
    /// <summary>
    /// Builds one plain-text (Markdown) snapshot of the SDK's real state: what systems are in the scene, the
    /// session and its steps, every part and socket with their live state, ghost configuration, audit findings
    /// and recent console problems. Meant to be read by a person or an assistant who cannot see the Unity Editor.
    ///
    /// Reading it answers questions like "is GhostScoreUpdater in the scene?", "which sockets accept this part?",
    /// "what scale is the tray slot at?" and "what did the console warn about?" without screenshots or copying.
    ///
    /// Works in the Editor and in Development builds (e.g. on a headset); compiled out of release builds. Every
    /// section is isolated, so one failing section reports its error and the rest still appear.
    /// </summary>
    public static class SDKDiagnostics
    {
        public struct Options
        {
            public int  MaxLogEntries;   // 0 = default (80)
            public bool IncludeInfoLogs; // include non-SDK plain logs too
        }

        /// <summary>Report format version — bump when the layout changes so a reader knows what to expect.</summary>
        public const int FormatVersion = 2;   // v2: Backend column on parts and sockets

        public static string Build(Options options = default)
        {
            var sb = new StringBuilder(16 * 1024);
            int maxLogs = options.MaxLogEntries > 0 ? options.MaxLogEntries : 80;

            sb.AppendLine("# SDK Diagnostics");
            sb.AppendLine();
            Section(sb, "Environment", Environment);
            Section(sb, "Systems in the scene", Systems);
            Section(sb, "Session", Sessions);
            Section(sb, "Parts", Parts);
            Section(sb, "Sockets", Sockets);
            Section(sb, "Ghost system", GhostSystems);
            Section(sb, "Audit findings", Findings);
            Section(sb, "Asset readiness", Readiness);
            Section(sb, "Environment vs device profiles", EnvironmentVsDevices);
            Section(sb, "Recent console (SDK lines and all warnings/errors)", s => Logs(s, maxLogs, options.IncludeInfoLogs));
            return sb.ToString();
        }

        // ── Section plumbing ──────────────────────────────────────────────

        private static void Section(StringBuilder sb, string title, Action<StringBuilder> body)
        {
            sb.AppendLine($"## {title}");
            sb.AppendLine();
            try { body(sb); }
            catch (Exception e) { sb.AppendLine($"_Section failed: {e.GetType().Name}: {e.Message}_"); }
            sb.AppendLine();
        }

        private static void Table(StringBuilder sb, string[] headers, IEnumerable<string[]> rows)
        {
            sb.AppendLine("| " + string.Join(" | ", headers) + " |");
            sb.AppendLine("|" + string.Concat(headers.Select(_ => "---|")));
            foreach (var r in rows)
                sb.AppendLine("| " + string.Join(" | ", r.Select(Cell)) + " |");
        }

        private static string Cell(string s) => string.IsNullOrEmpty(s) ? "—" : s.Replace("|", "\\|").Replace("\n", " ");

        private static string V(Vector3 v) => $"({v.x:0.###}, {v.y:0.###}, {v.z:0.###})";

        private static string PathOf(Transform t)
        {
            if (t == null) return "";
            var parts = new List<string>(6);
            for (var c = t; c != null && parts.Count < 8; c = c.parent) parts.Add(c.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static T[] All<T>() where T : UnityEngine.Object =>
            UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);

        // ── Environment ───────────────────────────────────────────────────

        private static void Environment(StringBuilder sb)
        {
            sb.AppendLine($"- report format: v{FormatVersion}");
            sb.AppendLine($"- generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"- Unity: {Application.unityVersion}, platform {Application.platform}, editor={Application.isEditor}");
            sb.AppendLine($"- mode: {(Application.isPlaying ? "PLAYING (live runtime state below)" : "NOT playing (part start-pose data is unavailable)")}, time scale {Time.timeScale}");
            sb.AppendLine($"- render pipeline: {(UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline != null ? UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline.name : "built-in")}, colour space {QualitySettings.activeColorSpace}");

            var scenes = new List<string>();
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var sc = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                scenes.Add($"{sc.name}{(sc.isLoaded ? "" : " (not loaded)")}");
            }
            sb.AppendLine($"- scenes: {string.Join(", ", scenes)}");
            if (scenes.All(s => s.StartsWith(" ") || s.Length == 0 || s.StartsWith("(not loaded)")))
                sb.AppendLine("- **WARNING: no named scene is loaded** (an empty or untitled scene — e.g. while the test runner is active). Scene data below is not your project scene; re-export with the real scene open.");
        }

        // ── Systems ───────────────────────────────────────────────────────

        private static void Systems(StringBuilder sb)
        {
            var rows = new List<string[]>();
            void Add(string name, Type type, string note = "", bool required = true)
            {
                int n = UnityEngine.Object.FindObjectsByType(type, FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
                rows.Add(new[] { name, n.ToString(), n == 0 && required ? "MISSING" : "", note });
            }

            Add("AssemblySessionManager", typeof(AssemblySessionManager), "needed for any progress/reset");
            Add("AssemblablePart", typeof(AssemblablePart));
            Add("AssemblySocket", typeof(AssemblySocket));
            Add("XRSocketInteractor", typeof(XRSocketInteractor), "should equal AssemblySocket count");
            Add("XRGrabInteractable", typeof(XRGrabInteractable), "XRI parts only — Meta parts use ISDKPartBackend (see Parts)", required: false);
            Add("GhostPreviewSystem", typeof(GhostPreviewSystem), "ghosts need this");
            Add("GhostScoreUpdater", typeof(GhostScoreUpdater), "optional (valid/invalid colour)");
            Add("AssemblyStepGuide", typeof(AssemblyStepGuide), "step ghosts");
            Add("StagingGuide", typeof(StagingGuide), "tray arrow");
            Add("PartLabelSystem", typeof(PartLabelSystem));
            Add("HighlightSystem", typeof(HighlightSystem));
            Add("SnapGuideRenderer", typeof(SnapGuideRenderer));
            Add("SequentialAssemblyController", typeof(SequentialAssemblyController));
            Add("RuntimePlacementValidator", typeof(VRAssemblySDK.Validation.RuntimePlacementValidator));
            Add("AssemblyErrorHandler", typeof(AssemblyErrorHandler));
            Add("TrainingProgressionSystem", typeof(TrainingProgressionSystem));
            Add("SocketOccupancyManager", typeof(SocketOccupancyManager));
            Add("DesktopAssemblyController", typeof(VRAssemblySDK.Desktop.DesktopAssemblyController));
            Add("ProcedureBoardController", typeof(ProcedureBoardController));
            Add("EventSystem", typeof(EventSystem), "needed for ray interaction with UI");
            Add("XRUIInputModule", typeof(UnityEngine.XR.Interaction.Toolkit.UI.XRUIInputModule), "needed for ray interaction with UI");

            Table(sb, new[] { "System", "Count", "Flag", "Note" }, rows);
        }

        // ── Session ───────────────────────────────────────────────────────

        private static void Sessions(StringBuilder sb)
        {
            var sessions = All<AssemblySessionManager>();
            if (sessions.Length == 0) { sb.AppendLine("No AssemblySessionManager in the scene."); return; }
            if (sessions.Length > 1) sb.AppendLine($"**{sessions.Length} sessions found** — the SDK locates \"the\" session by scene search, so this will cross-talk.\n");

            foreach (var s in sessions) Session(sb, s);
        }

        private static void Session(StringBuilder sb, AssemblySessionManager s)
        {
            var def = s.Definition;
            sb.AppendLine($"### Session on '{PathOf(s.transform)}'");
            if (def == null) { sb.AppendLine("- **no AssemblyDefinition assigned**"); return; }

            sb.AppendLine($"- definition: `{def.name}` id `{def.assemblyID}`, mode {def.mode}, startAssembled={def.startAssembled}");
            sb.AppendLine($"- progress: step {s.CurrentStepIndex} of {def.steps?.Count ?? 0}, complete={s.IsComplete}, elapsed {s.ElapsedSeconds:0.0}s, resetting={s.IsResetting}");

            var staged = (def.parts ?? new List<AssemblyPartData>()).Where(p => p != null && s.IsPartStaged(p.partID)).Select(p => p.partID).ToList();
            var snapped = (def.parts ?? new List<AssemblyPartData>()).Where(p => p != null && s.IsPartSnapped(p.partID)).Select(p => p.partID).ToList();
            sb.AppendLine($"- snapped parts: {(snapped.Count == 0 ? "none" : string.Join(", ", snapped))}");
            sb.AppendLine($"- staged on tray: {(staged.Count == 0 ? "none" : string.Join(", ", staged))}");
            sb.AppendLine($"- reset participants: {(s.ResetParticipants.Count == 0 ? "none" : string.Join(", ", s.ResetParticipants.Select(p => p.GetType().Name)))}");

            var last = s.LastReset;
            if (last == null) sb.AppendLine("- last reset: none yet");
            else
            {
                sb.AppendLine($"- last reset: {last.Parts} parts, {last.Sockets} sockets, {last.Participants} participants; verified={last.Verified}, clean={last.Clean}");
                foreach (var f in last.Failures) sb.AppendLine($"  - FAILED: {f}");
                foreach (var f in last.Findings) sb.AppendLine($"  - {f.Severity}: {f.Message}");
            }

            sb.AppendLine();
            sb.AppendLine("**Steps**");
            sb.AppendLine();
            var rows = new List<string[]>();
            for (int i = 0; i < (def.steps?.Count ?? 0); i++)
            {
                var st = def.steps[i];
                if (st == null) { rows.Add(new[] { i.ToString(), "NULL STEP", "", "", "", "", "" }); continue; }
                string marker = s.IsComplete || i < s.CurrentStepIndex ? "done" : i == s.CurrentStepIndex ? "ACTIVE" : "";
                rows.Add(new[]
                {
                    i.ToString(), marker, st.action.ToString(),
                    st.requiredPartIDs == null ? "" : string.Join(", ", st.requiredPartIDs),
                    st.stageOnTray ? "tray" : "",
                    st.sopStepID,
                    Trunc(string.IsNullOrWhiteSpace(st.title) ? st.instruction : st.title, 60)
                });
            }
            Table(sb, new[] { "#", "State", "Action", "Parts", "Tray", "SOP step", "Title / instruction" }, rows);

            sb.AppendLine();
            sb.AppendLine("**Definition validation**");
            var result = AssemblyDefinitionValidator.Validate(def);
            if (result.Issues == null || result.Issues.Count == 0) sb.AppendLine("- clean");
            else foreach (var issue in result.Issues) sb.AppendLine($"- {issue.Severity}: {issue.Message}");

            sb.AppendLine();
            sb.AppendLine("**SOP and traceability**");
            if (def.sop == null) sb.AppendLine("- no SOP assigned to this assembly (the procedure has no documented basis)");
            else
            {
                var sop = def.sop;
                int total = sop.steps?.Count ?? 0, simulated = sop.steps?.Count(x => x != null && x.coverage == SimulationCoverage.Simulated) ?? 0;
                int linked = def.steps?.Count(x => x != null && !string.IsNullOrWhiteSpace(x.sopStepID)) ?? 0;
                sb.AppendLine($"- {sop.VersionLabel}: {sop.title}");
                sb.AppendLine($"- status {sop.status}, owner {(string.IsNullOrWhiteSpace(sop.owner) ? "—" : sop.owner)}, approver {(string.IsNullOrWhiteSpace(sop.approver) ? "—" : sop.approver)}, effective {(string.IsNullOrWhiteSpace(sop.effectiveDate) ? "—" : sop.effectiveDate)}");
                sb.AppendLine($"- {total} SOP steps ({simulated} simulated), {sop.hazards?.Count ?? 0} hazards, {sop.objectives?.Count ?? 0} objectives; {linked} of {def.steps?.Count ?? 0} simulation steps linked");
            }
            var sopIssues = SopValidator.ValidateAll(def);
            if (def.sop != null && sopIssues.Count == 0) sb.AppendLine("- clean");
            foreach (var issue in sopIssues) sb.AppendLine($"- {issue.Severity}: {issue.Message}");
        }

        private static string Trunc(string s, int n) => string.IsNullOrEmpty(s) ? "" : s.Length <= n ? s : s.Substring(0, n) + "…";

        // ── Parts ─────────────────────────────────────────────────────────

        private static void Parts(StringBuilder sb)
        {
            var parts = All<AssemblablePart>().OrderBy(p => p.PartID, StringComparer.Ordinal).ToArray();
            if (parts.Length == 0) { sb.AppendLine("No AssemblablePart in the scene."); return; }

            bool play = Application.isPlaying;
            var rows = new List<string[]>(parts.Length);
            foreach (var p in parts)
            {
                var rb = p.GetComponent<Rigidbody>();
                var grab = p.GetComponent<XRGrabInteractable>();
                var backend = p.GetComponent<Interaction.Backend.IPartInteractor>();
                bool xriDrives = grab != null && (backend == null || backend is Interaction.Backend.XRIPartBackend);
                var info = play ? p.GetResetInfo() : default;
                string flags = string.Join(" ", new[]
                {
                    !p.gameObject.activeInHierarchy ? "INACTIVE" : "",
                    play && info.ScaleError > AssemblyResetAudit.ScaleTolerance ? "SCALE≠START" : "",
                    play && info.RenderersDisabled > 0 ? $"{info.RenderersDisabled}RENDERER-OFF" : "",
                    info.HasJoint ? "JOINT" : "",
                    play && p.IsHeldAtRestPose ? "REST-HELD" : "",
                    grab == null && backend == null ? "NO-GRAB" : ""   // no interaction backend of any kind
                }.Where(x => x.Length > 0));

                rows.Add(new[]
                {
                    p.PartID, PathOf(p.transform),
                    play ? p.CurrentState.ToString() : "n/a",
                    play ? (p.IsLocked ? "yes" : "no") : "n/a",
                    p.CurrentSocket != null ? p.CurrentSocket.SocketID : "",
                    V(p.transform.lossyScale),
                    V(p.transform.position),
                    play ? $"{info.DistanceFromStart * 100f:0.0} cm" : "n/a",
                    rb != null ? $"kin={rb.isKinematic} grav={rb.useGravity}" : "NO-RIGIDBODY",
                    BackendName(backend, grab != null),
                    xriDrives ? $"enabled={grab.enabled} selected={grab.isSelected}"
                  : backend != null ? $"enabled={backend.GrabEnabled} grabbed={backend.IsGrabbed}" : "",
                    flags
                });
            }
            Table(sb, new[] { "Part", "Path", "State", "Locked", "Socket", "World scale", "World pos", "Δ start", "Rigidbody", "Backend", "Grab", "Flags" }, rows);
        }

        // The backend component in use, read through the seam (no toolkit types). XRI's backend is only auto-added in
        // Awake, so in edit mode an XRI part/socket shows up by its toolkit component instead.
        private static string BackendName(object backend, bool hasXriComponent) =>
            backend != null ? backend.GetType().Name : hasXriComponent ? "XRI (added on Awake)" : "none";

        // ── Sockets ───────────────────────────────────────────────────────

        private static void Sockets(StringBuilder sb)
        {
            var sockets = All<AssemblySocket>().OrderBy(s => s.SocketID, StringComparer.Ordinal).ToArray();
            var rows = new List<string[]>(sockets.Length);
            foreach (var s in sockets)
            {
                var xr = s.GetComponent<XRSocketInteractor>();
                var backend = s.GetComponent<Interaction.Backend.ISocketBackend>();
                // AssemblySocket still [RequireComponent]s an XRSocketInteractor, so on a Meta socket one is present
                // but inert — only describe it when XRI is the backend actually in use.
                bool xriDrives = xr != null && (backend == null || backend is Interaction.Backend.XRISocketBackend);
                var snap = s.SnapTransform;
                var worldScale = snap != null ? snap.lossyScale : s.transform.lossyScale;
                bool scaleOff = Mathf.Abs(worldScale.x - 1f) > 0.01f || Mathf.Abs(worldScale.y - 1f) > 0.01f || Mathf.Abs(worldScale.z - 1f) > 0.01f;
                int triggers = s.GetComponentsInChildren<Collider>(true).Count(c => c.isTrigger);
                var occupant = s.Occupant as AssemblablePart;

                string flags = string.Join(" ", new[]
                {
                    string.IsNullOrEmpty(s.AcceptsPartID) ? "ACCEPTS-ANY" : "",
                    scaleOff ? "SCALE≠1" : "",
                    triggers == 0 ? "NO-TRIGGER" : "",
                    xr == null && backend == null ? "NO-BACKEND" : "",
                    !s.gameObject.activeInHierarchy ? "INACTIVE" : ""
                }.Where(x => x.Length > 0));

                rows.Add(new[]
                {
                    s.SocketID, s.IsStaging ? "tray" : "install", s.AcceptsPartID,
                    occupant != null ? occupant.PartID : "",
                    Application.isPlaying ? (s.IsEnabled ? "on" : "off") : "n/a",
                    PathOf(s.transform), V(worldScale),
                    BackendName(backend, xr != null),
                    xriDrives ? $"{xr.socketScaleMode}, attach={(xr.attachTransform != null ? xr.attachTransform.name : "none")}, snapRadius={xr.socketSnappingRadius:0.###}" : "",
                    triggers.ToString(),
                    s.GetComponents<SnapValidator>().Length.ToString(),
                    flags
                });
            }

            if (rows.Count == 0) sb.AppendLine("No AssemblySocket in the scene.");
            else Table(sb, new[] { "Socket", "Role", "Accepts", "Occupant", "Enabled", "Path", "World scale", "Backend", "XRI", "Triggers", "Validators", "Flags" }, rows);

            var plain = All<XRSocketInteractor>().Where(x => x.GetComponent<AssemblySocket>() == null).ToArray();
            if (plain.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine("**XRSocketInteractors with no AssemblySocket (not managed by the SDK):**");
                foreach (var x in plain) sb.AppendLine($"- `{PathOf(x.transform)}`");
            }
        }

        // ── Ghost ─────────────────────────────────────────────────────────

        private static void GhostSystems(StringBuilder sb)
        {
            var systems = All<GhostPreviewSystem>();
            if (systems.Length == 0) { sb.AppendLine("No GhostPreviewSystem in the scene — no ghosts will be drawn."); return; }
            foreach (var g in systems)
            {
                sb.AppendLine($"### '{PathOf(g.transform)}'");
                sb.AppendLine("```");
                sb.AppendLine(g.Describe());
                sb.AppendLine("```");
            }
        }

        // ── Findings ──────────────────────────────────────────────────────

        private static void Findings(StringBuilder sb)
        {
            var session = UnityEngine.Object.FindAnyObjectByType<AssemblySessionManager>();
            var issues = AssemblyResetAudit.Run(session);
            if (issues.Count == 0) { sb.AppendLine("No findings."); return; }

            foreach (var group in issues.GroupBy(i => i.Severity).OrderByDescending(g => g.Key))
            {
                sb.AppendLine($"**{group.Key}** ({group.Count()})");
                foreach (var i in group) sb.AppendLine($"- {i.Message}");
                sb.AppendLine();
            }
        }

        // ── Environment vs device profiles ────────────────────────────────

        private static void EnvironmentVsDevices(StringBuilder sb)
        {
            var set = EnvironmentValidator.ValidateScene();
            var m = set.Metrics;
            sb.AppendLine($"- measured: {VRAssemblySDK.Core.NumberFormat.N0(m.Triangles)} triangles, {m.MaterialSlots} draw-call proxy, {m.RealtimeAdditionalLights} realtime additional lights " +
                          $"({m.ShadowedAdditionalLights} shadowed), ~{m.TextureMemoryMB:0.#} MB textures, {m.DynamicRigidbodies} dynamic rigidbodies. " +
                          "_Default profiles; full report with repair hints: Environment > Validate Environment._");
            sb.AppendLine();
            Table(sb, new[] { "Device", "Verdict", "Errors", "Warnings" },
                set.Reports.Select(r => new[] { r.Profile.displayName, ReadinessReport.Label(r.Verdict), r.Errors.ToString(), r.Warnings.ToString() }));

            // The strictest device that has findings drives the "top findings" list.
            var worst = set.Reports.FirstOrDefault(r => r.Findings.Any(f => f.Severity != ValidationSeverity.Info));
            if (worst != null)
            {
                sb.AppendLine();
                sb.AppendLine($"**Top findings for {worst.Profile.displayName}**");
                foreach (var f in worst.Findings.Where(f => f.Severity != ValidationSeverity.Info).OrderByDescending(f => f.Severity).Take(10))
                    sb.AppendLine($"- {f.Severity} `{f.Code}` — {f.Message}");
            }
        }

        // ── Asset readiness ───────────────────────────────────────────────

        private static void Readiness(StringBuilder sb)
        {
            var report = AssetReadinessAnalyzer.AnalyzeScene();
            sb.AppendLine($"**Overall: {ReadinessReport.Label(report.Verdict)}** — {report.Assets.Count} asset(s), {VRAssemblySDK.Core.NumberFormat.N0(report.TotalTriangles)} triangles, " +
                          $"{report.Errors} error(s), {report.Warnings} warning(s). _Default thresholds; full report with repair hints: Assets > Check Asset Readiness._");
            sb.AppendLine();
            if (report.Assets.Count > 0)
                Table(sb, new[] { "Asset", "Verdict", "Triangles", "Materials", "Max texture", "Errors", "Warnings" },
                    report.Assets.Select(a => new[]
                    {
                        a.Name, ReadinessReport.Label(a.Verdict), VRAssemblySDK.Core.NumberFormat.N0(a.Metrics.Triangles), a.Metrics.Materials.ToString(),
                        a.Metrics.MaxTextureSize > 0 ? a.Metrics.MaxTextureSize.ToString() : "", a.Errors.ToString(), a.Warnings.ToString()
                    }));

            var top = report.AllFindings.Where(f => f.Severity != ValidationSeverity.Info)
                .OrderByDescending(f => f.Severity).Take(15).ToList();
            if (top.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("**Top findings**");
                foreach (var f in top) sb.AppendLine($"- {f.Severity} `{f.Code}` {(string.IsNullOrEmpty(f.Path) ? "" : $"({f.Path}) ")}— {f.Message}");
            }
        }

        // ── Console ───────────────────────────────────────────────────────

        private static void Logs(StringBuilder sb, int max, bool includeInfo)
        {
            var entries = SDKLogBuffer.Snapshot(problemsAndSdkOnly: !includeInfo);
            sb.AppendLine($"_{entries.Count} captured message(s) since this domain loaded (buffer holds the last {SDKLogBuffer.Capacity}); showing the newest {Math.Min(max, entries.Count)}._");
            sb.AppendLine();
            if (entries.Count == 0) { sb.AppendLine("Nothing captured."); return; }

            foreach (var e in entries.Skip(Math.Max(0, entries.Count - max)))
            {
                sb.AppendLine($"- `{e.Time,8:0.0}s` **{e.Type}** {e.Message?.Replace("\n", " ")}");
                if (!string.IsNullOrEmpty(e.Stack))
                    sb.AppendLine($"  - stack: {e.Stack.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim()}");
            }
        }
    }
}
#endif

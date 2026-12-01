using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using VRAssemblySDK.Interfaces;

namespace VRAssemblySDK.Content
{
    /// <summary>What a pinned piece of content is. Order is the order of the hash input.</summary>
    public enum ContentKind { Sop = 0, Assembly = 1, Asset = 2, Environment = 3, DeviceProfile = 4 }

    /// <summary>One pinned item: its stable ID, human version label, and the SHA-256 of its file bytes.</summary>
    [Serializable]
    public class ContentEntry
    {
        public ContentKind kind;
        [UnityEngine.Tooltip("Stable ID or version label, e.g. 'SOP-AF-001 r0.1'.")]
        public string id;
        [UnityEngine.Tooltip("Project path at pin time — informational only; identity is kind + id + sha256.")]
        public string path;
        public string guid;
        public string sha256;
        [UnityEngine.Tooltip("Lifecycle note, e.g. the SOP status. Not part of the hash.")]
        public string note;
    }

    /// <summary>
    /// A content package manifest (PRD 6.6: "immutable result references and content versions"). It pins the exact
    /// SOP revision, assembly definition, asset files, environment scene and device profiles a learner attempt ran
    /// against, so a later content edit can never silently change the meaning of an old attempt.
    ///
    /// <see cref="packageHash"/> covers every entry's kind, id and file hash — NOT paths, timestamps or notes — so it
    /// is stable across machines and moves. Attempt records store <see cref="Reference"/>.
    /// Plain serialisable data (JsonUtility); no Editor dependency.
    /// </summary>
    [Serializable]
    public class ContentManifest
    {
        public const int CurrentSchema = 1;

        public int schemaVersion = CurrentSchema;
        [UnityEngine.Tooltip("Normally the assembly ID the package trains.")]
        public string packageID;
        public string createdUtc;
        public string packageHash;
        public List<ContentEntry> entries = new();

        /// <summary>"AIR-FILTER-001#3fa9c2d41b7e" — the short, durable reference an attempt record stores.</summary>
        public string Reference => $"{packageID}#{(packageHash ?? "").Substring(0, Math.Min(12, (packageHash ?? "").Length))}";

        /// <summary>Recomputes <see cref="packageHash"/> from the entries. Call after editing entries, before saving.</summary>
        public ContentManifest Seal()
        {
            packageHash = ComputeHash();
            return this;
        }

        public string ComputeHash()
        {
            // Sorted so entry order never changes the hash; '\n'-separated so no field can bleed into another.
            var sb = new StringBuilder();
            sb.Append("schema=").Append(schemaVersion).Append('\n').Append("package=").Append(packageID).Append('\n');
            foreach (var e in (entries ?? new List<ContentEntry>()).Where(e => e != null)
                         .OrderBy(e => (int)e.kind).ThenBy(e => e.id, StringComparer.Ordinal).ThenBy(e => e.sha256, StringComparer.Ordinal))
                sb.Append((int)e.kind).Append('|').Append(e.id).Append('|').Append(e.sha256).Append('\n');
            return Sha256Hex(Encoding.UTF8.GetBytes(sb.ToString()));
        }

        public static string Sha256Hex(byte[] bytes)
        {
            using var sha = SHA256.Create();
            var h = sha.ComputeHash(bytes);
            var sb = new StringBuilder(h.Length * 2);
            foreach (var b in h) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        public string ToJson() => UnityEngine.JsonUtility.ToJson(this, true);

        /// <summary>Null when <paramref name="json"/> is empty or malformed.</summary>
        public static ContentManifest FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return UnityEngine.JsonUtility.FromJson<ContentManifest>(json); }
            catch (ArgumentException) { return null; }
        }

        /// <summary>
        /// Checks the manifest on its own: required fields, duplicates, a hash that matches its entries (tamper /
        /// hand-edit detection), and content that should not back an assessed attempt.
        /// </summary>
        public List<ValidationIssue> Validate()
        {
            var issues = new List<ValidationIssue>();
            if (string.IsNullOrWhiteSpace(packageID)) issues.Add(Err("CM-NO-ID: manifest has no packageID."));
            if (schemaVersion != CurrentSchema) issues.Add(Err($"CM-SCHEMA: schema {schemaVersion} is not supported (expected {CurrentSchema})."));
            if (entries == null || entries.Count == 0) { issues.Add(Err("CM-EMPTY: manifest pins no content.")); return issues; }

            foreach (var e in entries)
            {
                if (e == null) { issues.Add(Err("CM-NULL-ENTRY: manifest contains an empty entry.")); continue; }
                if (string.IsNullOrWhiteSpace(e.id)) issues.Add(Err($"CM-NO-ENTRY-ID: a {e.kind} entry has no id."));
                if (string.IsNullOrWhiteSpace(e.sha256)) issues.Add(Err($"CM-NO-HASH: {e.kind} '{e.id}' has no content hash — it cannot be verified."));
            }

            foreach (var dup in entries.Where(e => e != null).GroupBy(e => (e.kind, e.id)).Where(g => g.Count() > 1))
                issues.Add(Err($"CM-DUPLICATE: {dup.Key.kind} '{dup.Key.id}' is pinned {dup.Count()} times."));

            if (!entries.Any(e => e != null && e.kind == ContentKind.Sop)) issues.Add(Warn("CM-NO-SOP: no SOP is pinned — the SOP-to-result traceability chain has no head."));
            if (!entries.Any(e => e != null && e.kind == ContentKind.Assembly)) issues.Add(Warn("CM-NO-ASSEMBLY: no assembly definition is pinned."));

            foreach (var s in entries.Where(e => e != null && e.kind == ContentKind.Sop && !string.IsNullOrEmpty(e.note) && e.note != "Approved"))
                issues.Add(Warn($"CM-SOP-NOT-APPROVED: '{s.id}' is {s.note} — not valid for assessed training."));

            if (string.IsNullOrEmpty(packageHash)) issues.Add(Err("CM-UNSEALED: manifest has no packageHash (call Seal())."));
            else if (packageHash != ComputeHash()) issues.Add(Err("CM-HASH-MISMATCH: packageHash does not match the entries — the manifest was edited after sealing."));
            return issues;
        }

        /// <summary>
        /// Compares this pinned manifest with what exists NOW. Every difference means an attempt recorded against this
        /// manifest no longer describes the live content. Removed or changed pins are errors; new content is a warning.
        /// </summary>
        public List<ValidationIssue> Compare(ContentManifest current)
        {
            var issues = new List<ValidationIssue>();
            if (current == null) { issues.Add(Err("CM-NO-CURRENT: current content could not be measured.")); return issues; }

            var now = (current.entries ?? new List<ContentEntry>()).Where(e => e != null)
                .GroupBy(e => (e.kind, e.id)).ToDictionary(g => g.Key, g => g.First());

            foreach (var pinned in (entries ?? new List<ContentEntry>()).Where(e => e != null))
            {
                if (!now.TryGetValue((pinned.kind, pinned.id), out var live))
                    issues.Add(Err($"CM-MISSING: pinned {pinned.kind} '{pinned.id}' is no longer present."));
                else if (live.sha256 != pinned.sha256)
                    issues.Add(Err($"CM-CHANGED: {pinned.kind} '{pinned.id}' changed since it was pinned — publish a new content version instead of editing in place."));
                now.Remove((pinned.kind, pinned.id));
            }
            foreach (var extra in now.Values)
                issues.Add(Warn($"CM-ADDED: {extra.kind} '{extra.id}' exists now but is not pinned."));
            return issues;
        }

        private static ValidationIssue Err(string m) => new ValidationIssue { Severity = ValidationSeverity.Error, Message = m };
        private static ValidationIssue Warn(string m) => new ValidationIssue { Severity = ValidationSeverity.Warning, Message = m };
    }
}

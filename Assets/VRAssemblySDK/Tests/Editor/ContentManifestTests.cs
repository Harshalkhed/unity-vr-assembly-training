using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Content;
using VRAssemblySDK.Interfaces;

namespace VRAssemblySDK.Tests
{
    /// <summary>Content package manifest: stable hash, tamper detection, and drift detection between pinned and live content.</summary>
    public class ContentManifestTests
    {
        private static ContentManifest Sample() => new ContentManifest
        {
            packageID = "Assembly_001",
            entries =
            {
                new ContentEntry { kind = ContentKind.Sop, id = "SOP-AF-001 r1.0", sha256 = "aa", note = "Approved", path = "Assets/a.asset" },
                new ContentEntry { kind = ContentKind.Assembly, id = "Assembly_001", sha256 = "bb" },
                new ContentEntry { kind = ContentKind.Asset, id = "Assets/Models/filter.fbx", sha256 = "cc" },
            },
        }.Seal();

        private static bool Has(System.Collections.Generic.List<ValidationIssue> issues, string code, ValidationSeverity sev) =>
            issues.Any(i => i.Severity == sev && i.Message.StartsWith(code));

        [Test]
        public void CleanManifest_Validates_WithNoIssues() => Assert.IsEmpty(Sample().Validate());

        [Test]
        public void Hash_IgnoresOrder_Paths_Timestamps_AndNotes()
        {
            var a = Sample();
            var b = Sample();
            b.entries.Reverse();
            b.entries[0].path = "Assets/elsewhere.asset"; b.entries[0].note = "changed note"; b.createdUtc = "2030-01-01";
            Assert.AreEqual(a.packageHash, b.Seal().packageHash);
        }

        [Test]
        public void Hash_ChangesWhenAnyFileHash_OrIdChanges()
        {
            var baseline = Sample().packageHash;
            var edited = Sample(); edited.entries[2].sha256 = "dd";
            Assert.AreNotEqual(baseline, edited.Seal().packageHash);

            var renamed = Sample(); renamed.entries[0].id = "SOP-AF-001 r1.1";
            Assert.AreNotEqual(baseline, renamed.Seal().packageHash);
        }

        [Test]
        public void EditAfterSealing_IsDetected()
        {
            var m = Sample();
            m.entries[2].sha256 = "tampered";
            Assert.IsTrue(Has(m.Validate(), "CM-HASH-MISMATCH", ValidationSeverity.Error));
        }

        [Test]
        public void Json_RoundTrips_AndStaysValid()
        {
            var back = ContentManifest.FromJson(Sample().ToJson());
            Assert.IsNotNull(back);
            Assert.AreEqual(Sample().packageHash, back.packageHash);
            Assert.IsEmpty(back.Validate());
            Assert.IsNull(ContentManifest.FromJson(""));
            Assert.IsNull(ContentManifest.FromJson("{ not json"));
        }

        [Test]
        public void Reference_IsPackageIDPlusShortHash()
        {
            var m = Sample();
            Assert.AreEqual($"Assembly_001#{m.packageHash.Substring(0, 12)}", m.Reference);
        }

        [Test]
        public void Validate_FlagsMissingFields_Duplicates_AndDraftSop()
        {
            Assert.IsTrue(Has(new ContentManifest().Validate(), "CM-NO-ID", ValidationSeverity.Error));
            Assert.IsTrue(Has(new ContentManifest { packageID = "x" }.Validate(), "CM-EMPTY", ValidationSeverity.Error));

            var noHash = Sample(); noHash.entries[1].sha256 = "";
            Assert.IsTrue(Has(noHash.Validate(), "CM-NO-HASH", ValidationSeverity.Error));

            var dup = Sample(); dup.entries.Add(new ContentEntry { kind = ContentKind.Asset, id = "Assets/Models/filter.fbx", sha256 = "zz" });
            Assert.IsTrue(Has(dup.Seal().Validate(), "CM-DUPLICATE", ValidationSeverity.Error));

            var draft = Sample(); draft.entries[0].note = "Draft";
            Assert.IsTrue(Has(draft.Seal().Validate(), "CM-SOP-NOT-APPROVED", ValidationSeverity.Warning));

            var noSop = Sample(); noSop.entries.RemoveAt(0);
            Assert.IsTrue(Has(noSop.Seal().Validate(), "CM-NO-SOP", ValidationSeverity.Warning));
        }

        // ── Session record carries the reference ──────────────────────────

        private readonly System.Collections.Generic.List<UnityEngine.Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private AssemblySessionManager SessionWith(string manifestJson)
        {
            var def = ScriptableObject.CreateInstance<AssemblyDefinition>(); def.assemblyID = "Assembly_001";
            var sop = ScriptableObject.CreateInstance<VRAssemblySDK.Sop.SopDefinition>(); sop.sopID = "SOP-AF-001"; sop.revision = "1.0";
            def.sop = sop;
            var go = new GameObject("Session");
            _cleanup.Add(def); _cleanup.Add(sop); _cleanup.Add(go);

            var s = go.AddComponent<AssemblySessionManager>();
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(AssemblySessionManager).GetField("_definition", flags).SetValue(s, def);
            if (manifestJson != null)
            {
                var text = new TextAsset(manifestJson);
                _cleanup.Add(text);
                typeof(AssemblySessionManager).GetField("_contentManifest", flags).SetValue(s, text);
            }
            typeof(AssemblySessionManager).GetMethod("LoadManifest", flags).Invoke(s, null);   // Awake may have run before the fields were set
            return s;
        }

        [Test]
        public void Session_WithManifest_StampsRecordWithReference_AndSopVersion()
        {
            var m = Sample();
            var s = SessionWith(m.ToJson());
            var record = new AssemblySessionData();

            s.StampRecord(record);

            Assert.AreEqual(m.Reference, record.contentRef);
            Assert.AreEqual("SOP-AF-001 r1.0", record.sopVersion);
            Assert.AreEqual("Assembly_001", record.assemblyID);
            Assert.IsNull(s.ContentProblem);
        }

        [Test]
        public void Session_WithoutOrWithBrokenManifest_LeavesRecordUnpinned_AndSaysWhy()
        {
            var none = SessionWith(null);
            var r1 = new AssemblySessionData(); none.StampRecord(r1);
            Assert.IsNull(r1.contentRef);
            Assert.IsNotNull(none.ContentProblem);

            var tampered = Sample(); tampered.entries[2].sha256 = "edited";
            var broken = SessionWith(tampered.ToJson());
            var r2 = new AssemblySessionData(); broken.StampRecord(r2);
            Assert.IsNull(r2.contentRef, "A manifest that fails validation must not be trusted as a pin.");
            StringAssert.Contains("invalid", broken.ContentProblem);
        }

        [Test]
        public void CanRestore_OnlyIntoTheSameContent()
        {
            var s = SessionWith(Sample().ToJson());
            string mine = Sample().Reference;

            Assert.IsTrue(s.CanRestore(new AssemblySessionData { contentRef = mine }, out string same));
            Assert.IsNull(same);

            Assert.IsFalse(s.CanRestore(new AssemblySessionData { contentRef = "Assembly_001#000000000000" }, out string other));
            StringAssert.Contains("000000000000", other);

            Assert.IsTrue(s.CanRestore(new AssemblySessionData(), out string legacy), "Legacy unpinned records are allowed…");
            StringAssert.Contains("unverified", legacy);                                     // …but flagged

            Assert.IsFalse(s.CanRestore(null, out _));

            var unpinnedScene = SessionWith(null);
            Assert.IsFalse(unpinnedScene.CanRestore(new AssemblySessionData { contentRef = mine }, out string noManifest));
            StringAssert.Contains("no valid content manifest", noManifest);
        }

        [Test]
        public void Record_ContentRef_SurvivesJsonRoundTrip()
        {
            var r = new AssemblySessionData { sessionID = "s1", contentRef = Sample().Reference, sopVersion = "SOP-AF-001 r1.0" };
            var back = JsonUtility.FromJson<AssemblySessionData>(JsonUtility.ToJson(r));
            Assert.AreEqual(r.contentRef, back.contentRef);
            Assert.AreEqual(r.sopVersion, back.sopVersion);
        }

        [Test]
        public void Compare_SameContent_HasNoIssues() => Assert.IsEmpty(Sample().Compare(Sample()));

        [Test]
        public void Compare_ReportsChanged_Missing_AndAdded()
        {
            var pinned = Sample();
            var live = Sample();
            live.entries[2].sha256 = "edited";                                                    // changed in place
            live.entries.RemoveAt(1);                                                             // assembly gone
            live.entries.Add(new ContentEntry { kind = ContentKind.Environment, id = "Scene", sha256 = "ee" });   // new

            var issues = pinned.Compare(live.Seal());
            Assert.IsTrue(Has(issues, "CM-CHANGED", ValidationSeverity.Error));
            Assert.IsTrue(Has(issues, "CM-MISSING", ValidationSeverity.Error));
            Assert.IsTrue(Has(issues, "CM-ADDED", ValidationSeverity.Warning));
            Assert.IsTrue(Has(pinned.Compare(null), "CM-NO-CURRENT", ValidationSeverity.Error));
        }
    }
}

using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// BeginSession walks steps in stepIndex order WITHOUT reordering the shared AssemblyDefinition asset
    /// (UNIVERSALITY_EVALUATION.md #6, CLAUDE.md: do not mutate published content).
    /// </summary>
    public class StepOrderIntegrityTests
    {
        private readonly System.Collections.Generic.List<Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : Object { _cleanup.Add(o); return o; }

        [Test]
        public void BeginSession_WalksStepIndexOrder_ButNeverReordersTheAssetsOwnList()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1"; def.mode = AssemblyMode.Ordered;
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>()).Also(p => p.partID = "Second"));
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>()).Also(p => p.partID = "First"));

            // Authored OUT of stepIndex order — list position 0 is logically step 1, position 1 is step 0.
            var stepB = new AssemblyStepData { stepIndex = 1, requiredPartIDs = { "Second" } };
            var stepA = new AssemblyStepData { stepIndex = 0, requiredPartIDs = { "First" } };
            def.steps.Add(stepB);
            def.steps.Add(stepA);

            var go = Track(new GameObject("Session"));
            var session = go.AddComponent<AssemblySessionManager>();
            var flags = BindingFlags.NonPublic | BindingFlags.Instance;
            typeof(AssemblySessionManager).GetField("_definition", flags).SetValue(session, def);
            typeof(AssemblySessionManager).GetMethod("Awake", flags).Invoke(session, null);
            session.BeginSession();

            // The asset's own list order is untouched — still [stepB, stepA] by reference and position.
            Assert.AreSame(stepB, def.steps[0], "the authored ScriptableObject list must never be reordered");
            Assert.AreSame(stepA, def.steps[1]);

            // Yet the SESSION walks in stepIndex order: step 0 ("First") must gate before step 1 ("Second").
            Assert.IsTrue(session.EvaluateSocketGate("S_First", "First"), "stepIndex 0 is current and allows its part");
            Assert.IsFalse(session.EvaluateSocketGate("S_Second", "Second"), "stepIndex 1 is not current yet");

            session.NotifyPartSnapped("First", "S_First");

            Assert.IsTrue(session.EvaluateSocketGate("S_Second", "Second"), "after step 0 completes, step 1 (Second) is current");
            Assert.AreSame(stepB, def.steps[0], "still untouched after advancing");
            Assert.AreSame(stepA, def.steps[1]);
        }
    }
}

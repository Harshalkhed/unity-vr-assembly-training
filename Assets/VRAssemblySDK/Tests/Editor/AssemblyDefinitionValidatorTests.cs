using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.Validation;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// Covers PHASE1_VALIDATION_SLICE.md Scenario F (Missing configuration):
    /// each authored-data defect must produce an actionable ValidationIssue,
    /// never a null-reference failure.
    /// </summary>
    public class AssemblyDefinitionValidatorTests
    {
        [Test]
        public void NullDefinition_IsInvalid_WithOneError()
        {
            var result = AssemblyDefinitionValidator.Validate(null);

            Assert.IsFalse(result.IsValid);
            Assert.AreEqual(1, result.Issues.Count(i => i.Severity == ValidationSeverity.Error));
        }

        [Test]
        public void ValidOrderedFixture_PassesWithNoErrors()
        {
            var def = Phase1ReferenceFixture.CreateOrdered();

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsTrue(result.IsValid, string.Join("; ", result.Issues.Select(i => i.Message)));
            Assert.IsFalse(result.Issues.Any(i => i.Severity == ValidationSeverity.Error));
        }

        [Test]
        public void ValidFreeFormFixture_PassesWithNoErrors()
        {
            var def = Phase1ReferenceFixture.CreateFreeForm();

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsTrue(result.IsValid, string.Join("; ", result.Issues.Select(i => i.Message)));
        }

        [Test]
        public void MissingPartData_NullEntry_ReportsError()
        {
            var def = Phase1ReferenceFixture.CreateFreeForm();
            def.parts.Add(null);

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsFalse(result.IsValid);
            AssertHasError(result, "missing (null) part data");
        }

        [Test]
        public void EmptyPartID_ReportsError()
        {
            var def = Phase1ReferenceFixture.CreateFreeForm();
            def.parts[0].partID = string.Empty;

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsFalse(result.IsValid);
            AssertHasError(result, "empty partID");
        }

        [Test]
        public void DuplicatePartID_ReportsError()
        {
            var def = Phase1ReferenceFixture.CreateFreeForm();
            def.parts[1].partID = def.parts[0].partID;

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsFalse(result.IsValid);
            AssertHasError(result, "Duplicate part ID");
        }

        [Test]
        public void MissingSocketData_NullEntry_ReportsError()
        {
            var def = Phase1ReferenceFixture.CreateFreeForm();
            def.sockets.Add(null);

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsFalse(result.IsValid);
            AssertHasError(result, "missing (null) socket data");
        }

        [Test]
        public void EmptySocketID_ReportsError()
        {
            var def = Phase1ReferenceFixture.CreateFreeForm();
            def.sockets[0].socketID = string.Empty;

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsFalse(result.IsValid);
            AssertHasError(result, "empty socketID");
        }

        [Test]
        public void DuplicateSocketID_ReportsError()
        {
            var def = Phase1ReferenceFixture.CreateFreeForm();
            def.sockets[1].socketID = def.sockets[0].socketID;

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsFalse(result.IsValid);
            AssertHasError(result, "Duplicate socket ID");
        }

        [Test]
        public void SocketAcceptsUnknownPartID_ReportsError()
        {
            var def = Phase1ReferenceFixture.CreateFreeForm();
            def.sockets[0].acceptsPartID = "part.unknown";

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsFalse(result.IsValid);
            AssertHasError(result, "unknown part ID");
        }

        [Test]
        public void StepReferencesUnknownPartID_ReportsError()
        {
            var def = Phase1ReferenceFixture.CreateOrdered();
            def.steps[0].requiredPartIDs = new List<string> { "part.unknown" };

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsFalse(result.IsValid);
            AssertHasError(result, "unknown part ID");
        }

        [Test]
        public void FreeFormMode_DoesNotValidateSteps()
        {
            // Free mode ignores steps entirely at runtime (AssemblySessionManager
            // only reads .steps in Ordered mode) — the validator must match that
            // so a stale/unused steps list doesn't block a free-form assembly.
            var def = Phase1ReferenceFixture.CreateFreeForm();
            def.steps.Add(new AssemblyStepData { stepIndex = 0, requiredPartIDs = new List<string> { "part.unknown" } });

            var result = AssemblyDefinitionValidator.Validate(def);

            Assert.IsTrue(result.IsValid);
        }

        private static void AssertHasError(ValidationResult result, string messageContains)
        {
            Assert.IsTrue(
                result.Issues.Any(i => i.Severity == ValidationSeverity.Error
                                        && i.Message.Contains(messageContains)),
                $"Expected an Error issue containing \"{messageContains}\". Actual issues:\n" +
                string.Join("\n", result.Issues.Select(i => $"[{i.Severity}] {i.Message}")));
        }
    }
}

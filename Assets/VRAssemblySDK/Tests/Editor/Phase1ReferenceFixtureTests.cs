using System.Linq;
using NUnit.Framework;
using VRAssemblySDK;
using VRAssemblySDK.Validation;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// Regression guard for the reference fixture itself: the stable IDs must
    /// match the "Reference objects" table in PHASE1_VALIDATION_SLICE.md exactly,
    /// and both modes must always validate clean — if this test ever fails, the
    /// fixture (not the scenario under test) has drifted from the contract.
    /// </summary>
    public class Phase1ReferenceFixtureTests
    {
        [Test]
        public void StableIDs_MatchSpecTable()
        {
            Assert.AreEqual("phase1.reference.assembly", Phase1ReferenceFixture.AssemblyID);
            Assert.AreEqual("phase1.reference.session",  Phase1ReferenceFixture.SessionID);
            Assert.AreEqual("part.a",                    Phase1ReferenceFixture.PartA_ID);
            Assert.AreEqual("part.b",                    Phase1ReferenceFixture.PartB_ID);
            Assert.AreEqual("socket.a",                  Phase1ReferenceFixture.SocketA_ID);
            Assert.AreEqual("socket.b",                  Phase1ReferenceFixture.SocketB_ID);
        }

        [Test]
        public void OrderedDefinition_HasTwoStepsInDeclaredOrder_AndValidates()
        {
            var def = Phase1ReferenceFixture.CreateOrdered();

            Assert.AreEqual(AssemblyMode.Ordered, def.mode);
            Assert.AreEqual(2, def.steps.Count);
            Assert.AreEqual(Phase1ReferenceFixture.PartA_ID, def.steps[0].requiredPartIDs.Single());
            Assert.AreEqual(Phase1ReferenceFixture.PartB_ID, def.steps[1].requiredPartIDs.Single());

            var result = AssemblyDefinitionValidator.Validate(def);
            Assert.IsTrue(result.IsValid, string.Join("; ", result.Issues.Select(i => i.Message)));
        }

        [Test]
        public void FreeFormDefinition_HasNoOrderingConstraint_AndValidates()
        {
            var def = Phase1ReferenceFixture.CreateFreeForm();

            Assert.AreEqual(AssemblyMode.Free, def.mode);

            var result = AssemblyDefinitionValidator.Validate(def);
            Assert.IsTrue(result.IsValid, string.Join("; ", result.Issues.Select(i => i.Message)));
        }

        [Test]
        public void SocketsAcceptOnlyTheirConfiguredPart()
        {
            var def = Phase1ReferenceFixture.CreateFreeForm();

            var socketA = def.sockets.Single(s => s.socketID == Phase1ReferenceFixture.SocketA_ID);
            var socketB = def.sockets.Single(s => s.socketID == Phase1ReferenceFixture.SocketB_ID);

            Assert.AreEqual(Phase1ReferenceFixture.PartA_ID, socketA.acceptsPartID);
            Assert.AreEqual(Phase1ReferenceFixture.PartB_ID, socketB.acceptsPartID);
        }
    }
}

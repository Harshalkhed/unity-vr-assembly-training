using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine.TestTools;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// Covers PHASE1_VALIDATION_SLICE.md's state-machine contract: every valid
    /// edge in AssemblyPartStateTransitions, representative invalid edges, the
    /// no-op same-state rule, reset behaviour, and the completion event.
    /// </summary>
    public class AssemblyPartStateMachineTests
    {
        private static readonly (AssemblyPartState from, AssemblyPartState to)[] ValidEdges =
        {
            (AssemblyPartState.Idle,           AssemblyPartState.Hovered),
            (AssemblyPartState.Idle,           AssemblyPartState.Grabbed),
            (AssemblyPartState.Idle,           AssemblyPartState.Snapping),
            (AssemblyPartState.Hovered,        AssemblyPartState.Idle),
            (AssemblyPartState.Hovered,        AssemblyPartState.Grabbed),
            (AssemblyPartState.Grabbed,        AssemblyPartState.Idle),
            (AssemblyPartState.Grabbed,        AssemblyPartState.HoveringSocket),
            (AssemblyPartState.Grabbed,        AssemblyPartState.Snapping),
            (AssemblyPartState.HoveringSocket, AssemblyPartState.Grabbed),
            (AssemblyPartState.HoveringSocket, AssemblyPartState.Snapping),
            (AssemblyPartState.Snapping,       AssemblyPartState.Snapped),
            (AssemblyPartState.Snapped,        AssemblyPartState.Grabbed),
            (AssemblyPartState.Snapping,       AssemblyPartState.Grabbed),
            (AssemblyPartState.Snapped,        AssemblyPartState.Locked),
            (AssemblyPartState.Locked,         AssemblyPartState.Snapped),
            (AssemblyPartState.Locked,         AssemblyPartState.Completed),
        };

        private static readonly (AssemblyPartState from, AssemblyPartState to)[] InvalidEdges =
        {
            (AssemblyPartState.Idle,           AssemblyPartState.Locked),
            (AssemblyPartState.Idle,           AssemblyPartState.Completed),
            (AssemblyPartState.Hovered,        AssemblyPartState.Snapped),
            (AssemblyPartState.Hovered,        AssemblyPartState.HoveringSocket),
            (AssemblyPartState.Grabbed,        AssemblyPartState.Locked),
            (AssemblyPartState.HoveringSocket, AssemblyPartState.Snapped),
            (AssemblyPartState.Snapped,        AssemblyPartState.Completed),
            (AssemblyPartState.Snapped,        AssemblyPartState.HoveringSocket),
            (AssemblyPartState.Locked,         AssemblyPartState.Grabbed),
            (AssemblyPartState.Completed,      AssemblyPartState.Locked),
        };

        [Test]
        public void ValidTransition_Succeeds_AndRaisesEventExactlyOnce()
        {
            foreach (var (from, to) in ValidEdges)
            {
                var machine = MachineAt(from);
                int raiseCount = 0;
                AssemblyPartState observedPrev = default, observedNext = default;
                machine.OnStateChanged += (prev, next) =>
                {
                    raiseCount++;
                    observedPrev = prev;
                    observedNext = next;
                };

                bool result = machine.TryTransition(to);

                Assert.IsTrue(result, $"{from} -> {to} should be a valid transition.");
                Assert.AreEqual(to, machine.CurrentState);
                Assert.AreEqual(1, raiseCount, $"{from} -> {to} must raise OnStateChanged exactly once.");
                Assert.AreEqual(from, observedPrev);
                Assert.AreEqual(to, observedNext);
            }
        }

        [Test]
        public void InvalidTransition_IsRejected_StateUnchanged_NoEvent()
        {
            foreach (var (from, to) in InvalidEdges)
            {
                var machine = MachineAt(from);
                int raiseCount = 0;
                machine.OnStateChanged += (_, __) => raiseCount++;

                LogAssert.Expect(UnityEngine.LogType.Warning, new Regex("Invalid transition"));
                bool result = machine.TryTransition(to);

                Assert.IsFalse(result, $"{from} -> {to} should be rejected.");
                Assert.AreEqual(from, machine.CurrentState, "State must not change on an invalid transition.");
                Assert.AreEqual(0, raiseCount, "An invalid transition must not raise OnStateChanged.");
            }
        }

        [Test]
        public void RepeatingCurrentState_IsNoOp_ReturnsFalse_NoEvent()
        {
            foreach (AssemblyPartState state in System.Enum.GetValues(typeof(AssemblyPartState)))
            {
                var machine = MachineAt(state);
                int raiseCount = 0;
                machine.OnStateChanged += (_, __) => raiseCount++;

                bool result = machine.TryTransition(state);

                Assert.IsFalse(result, $"Re-entering {state} must be a no-op.");
                Assert.AreEqual(state, machine.CurrentState);
                Assert.AreEqual(0, raiseCount, $"Re-entering {state} must not raise OnStateChanged.");
            }
        }

        [Test]
        public void AnyState_CanForceResetToIdle_ViaHardResetTransition()
        {
            // "Any state → Idle" (explicit session reset) is a table entry
            // distinct from ForceReset(); verify TryTransition honors it too.
            foreach (AssemblyPartState state in System.Enum.GetValues(typeof(AssemblyPartState)))
            {
                if (state == AssemblyPartState.Idle) continue;

                var machine = MachineAt(state);
                bool result = machine.TryTransition(AssemblyPartState.Idle);

                Assert.IsTrue(result, $"{state} -> Idle must always be a valid reset transition.");
                Assert.AreEqual(AssemblyPartState.Idle, machine.CurrentState);
            }
        }

        [Test]
        public void ForceReset_FromNonIdle_TransitionsToIdle_AndRaisesEvent()
        {
            var machine = MachineAt(AssemblyPartState.Grabbed);
            int raiseCount = 0;
            AssemblyPartState observedPrev = default;
            machine.OnStateChanged += (prev, next) => { raiseCount++; observedPrev = prev; };

            machine.ForceReset();

            Assert.AreEqual(AssemblyPartState.Idle, machine.CurrentState);
            Assert.AreEqual(1, raiseCount);
            Assert.AreEqual(AssemblyPartState.Grabbed, observedPrev);
        }

        [Test]
        public void ForceReset_WhenAlreadyIdle_StillRaisesDocumentedResetEvent()
        {
            // Rule 4: "Reset emits a deterministic transition back to Idle or a
            // documented reset event when already idle." ForceReset satisfies
            // this by always raising OnStateChanged(Idle, Idle) on repeat calls,
            // giving callers an observable "reset happened" signal even with no
            // state change.
            var machine = MachineAt(AssemblyPartState.Idle);
            int raiseCount = 0;
            machine.OnStateChanged += (_, __) => raiseCount++;

            machine.ForceReset();

            Assert.AreEqual(AssemblyPartState.Idle, machine.CurrentState);
            Assert.AreEqual(1, raiseCount);
        }

        [Test]
        public void OnPartCompleted_FiresOnlyOnTransitionToCompleted()
        {
            var machine = MachineAt(AssemblyPartState.Locked);
            int completedCount = 0;
            machine.OnPartCompleted += () => completedCount++;

            machine.TryTransition(AssemblyPartState.Completed);

            Assert.AreEqual(1, completedCount);
        }

        [Test]
        public void OnPartCompleted_DoesNotFireForOtherTransitions()
        {
            var machine = MachineAt(AssemblyPartState.Idle);
            int completedCount = 0;
            machine.OnPartCompleted += () => completedCount++;

            machine.TryTransition(AssemblyPartState.Hovered);
            machine.TryTransition(AssemblyPartState.Idle);

            Assert.AreEqual(0, completedCount);
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        /// <summary>
        /// Builds a fresh state machine already sitting in <paramref name="state"/>,
        /// using only table-valid transitions (every state is reachable from Idle
        /// via at least one such path) so the setup itself never depends on the
        /// behaviour under test.
        /// </summary>
        private static AssemblyPartStateMachine MachineAt(AssemblyPartState state)
        {
            var machine = new AssemblyPartStateMachine("test.part");
            if (state == AssemblyPartState.Idle) return machine;

            foreach (var step in PathTo(state))
                machine.TryTransition(step);

            Assert.AreEqual(state, machine.CurrentState, $"Test setup failed to reach {state}.");
            return machine;
        }

        private static AssemblyPartState[] PathTo(AssemblyPartState state) => state switch
        {
            AssemblyPartState.Hovered        => new[] { AssemblyPartState.Hovered },
            AssemblyPartState.Grabbed        => new[] { AssemblyPartState.Grabbed },
            AssemblyPartState.HoveringSocket => new[] { AssemblyPartState.Grabbed, AssemblyPartState.HoveringSocket },
            AssemblyPartState.Snapping       => new[] { AssemblyPartState.Grabbed, AssemblyPartState.Snapping },
            AssemblyPartState.Snapped        => new[] { AssemblyPartState.Grabbed, AssemblyPartState.Snapping, AssemblyPartState.Snapped },
            AssemblyPartState.Locked         => new[] { AssemblyPartState.Grabbed, AssemblyPartState.Snapping, AssemblyPartState.Snapped, AssemblyPartState.Locked },
            AssemblyPartState.Completed      => new[] { AssemblyPartState.Grabbed, AssemblyPartState.Snapping, AssemblyPartState.Snapped, AssemblyPartState.Locked, AssemblyPartState.Completed },
            _ => new AssemblyPartState[0]
        };
    }
}

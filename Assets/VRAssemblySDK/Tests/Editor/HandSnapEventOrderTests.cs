using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interaction.Backend;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// Replays the backend event order a hand-to-socket snap produces through the Meta ISDK backends
    /// (ISDKPartBackend/ISDKSocketBackend) and checks AssemblablePart's state machine walks it without an
    /// illegal transition. ISDK's socket select counts as a grab, exactly like XRI's, so the order is the same one
    /// the state table was written against — this pins it so a backend change can't silently break snapping.
    /// </summary>
    public class HandSnapEventOrderTests
    {
        private const BindingFlags NonPublic = BindingFlags.NonPublic | BindingFlags.Instance;
        private readonly List<Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            AssemblablePart.OnAnyStateChanged -= Record;
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : Object { _cleanup.Add(o); return o; }

        private sealed class RaisingInteractor : MonoBehaviour, IPartInteractor
        {
            public event System.Action Grabbed, Released, HoverEntered, HoverExited;
            public bool IsGrabbed { get; private set; }
            public bool GrabEnabled { get; set; } = true;
            public Component AsComponent => this;

            public void Hover()   => HoverEntered?.Invoke();
            public void Unhover() => HoverExited?.Invoke();
            public void Grab()    { IsGrabbed = true;  Grabbed?.Invoke(); }
            public void Release() { IsGrabbed = false; Released?.Invoke(); }
        }

        private AssemblablePart _part;
        private readonly List<AssemblyPartState> _path = new();

        private void Record(AssemblablePart p, AssemblyPartState from, AssemblyPartState to)
        {
            if (p == _part) _path.Add(to);
        }

        [Test]
        public void HandToSocketSnap_InMetaEventOrder_WalksOnlyLegalTransitions_AndEndsLocked()
        {
            var data = Track(ScriptableObject.CreateInstance<AssemblyPartData>());
            data.partID = "Bolt"; data.lockOnSnap = true;   // releasePolicy defaults to Stay: no deferred coroutine

            var go = Track(new GameObject("Bolt"));
            var hand = go.AddComponent<RaisingInteractor>();
            _part = go.AddComponent<AssemblablePart>();
            typeof(AssemblablePart).GetField("_partData", NonPublic).SetValue(_part, data);
            typeof(AssemblablePart).GetMethod("Awake", NonPublic).Invoke(_part, null);

            var socket = Track(new GameObject("S_Bolt")).AddComponent<AssemblySocket>();
            AssemblablePart.OnAnyStateChanged += Record;

            hand.Hover();                          // hand reaches the part
            hand.Grab();                           // hand grabs
            _part.NotifyEnterSocketRange(socket);  // SnapInteractor hovers the socket (only while held)
            hand.Release();                        // hand opens over the socket — ignored while HoveringSocket
            hand.Grab();                           // next ISDK tick: the socket's SnapInteractor selects — counts as a grab
            hand.Release();                        // FinalizeSnap: ForceReleaseGrab drops the socket's hold
            _part.OnPartSnapped(socket);           // FinalizeSnap: SDK seat + lock

            CollectionAssert.AreEqual(new[]
            {
                AssemblyPartState.Hovered,
                AssemblyPartState.Grabbed,
                AssemblyPartState.HoveringSocket,
                AssemblyPartState.Grabbed,
                AssemblyPartState.Idle,
                AssemblyPartState.Snapping,
                AssemblyPartState.Snapped,
                AssemblyPartState.Locked,
            }, _path, "every step must be a legal transition — a rejected one would be missing from the path");

            Assert.AreEqual(AssemblyPartState.Locked, _part.CurrentState);
            Assert.IsFalse(hand.GrabEnabled, "a locked part's grab is gated off through the backend");
        }
    }
}

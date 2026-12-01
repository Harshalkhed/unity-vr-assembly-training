using Oculus.Interaction;
using Oculus.Interaction.Editor.QuickActions;
using Oculus.Interaction.HandGrab;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Interaction.Backend.MetaISDK;

namespace VRAssemblySDK.Editor.MetaISDK
{
    /// <summary>
    /// Meta Hands wiring for the setup wizard (AssemblyDefinitionBuilder) and the Tray menu. Found by
    /// <see cref="InteractionSetup.MetaHands"/> through TypeCache, which is what makes Meta Hands available (and the
    /// default) in the wizard. Idempotent: re-running the wizard re-configures, never duplicates.
    /// </summary>
    public sealed class MetaHandsSetup : IMetaHandsSetup
    {
        public const string SnapInteractorName = "ISDK_SnapInteractor";

        public void WirePart(GameObject part, Transform attachPoint)
        {
            var rb = part.GetComponent<Rigidbody>();   // the pipeline adds and configures it before this

            // Meta's own Quick Action builds the hand grab (Grabbable + hand-grab child). It is NOT idempotent — every
            // call adds another interaction child — so it only runs on a part that has none yet.
            if (part.GetComponentInChildren<HandGrabInteractable>(includeInactive: true) == null)
                QuickActionsAPI.AddGrabInteraction(part);

            var grabbable = part.GetComponent<Grabbable>();
            if (grabbable == null) grabbable = Undo.AddComponent<Grabbable>(part);
            Undo.RecordObject(grabbable, "Configure Grabbable");
            grabbable.InjectOptionalRigidbody(rb);
            grabbable.InjectOptionalThrowWhenUnselected(false);   // parts must not fly — same as XRI's throwOnDetach = false
            EditorUtility.SetDirty(grabbable);

            // The SnapInteractor sits on the AttachPoint: Meta eases this point onto the socket's attach child, which
            // the pipeline places at the part's authored AttachPoint pose — the same centre-to-centre alignment as XRI.
            var snapT = part.transform.Find(SnapInteractorName);
            if (snapT == null)
            {
                var go = new GameObject(SnapInteractorName);
                Undo.RegisterCreatedObjectUndo(go, "Create SnapInteractor");
                go.transform.SetParent(part.transform, worldPositionStays: false);
                snapT = go.transform;
            }
            snapT.SetPositionAndRotation(attachPoint.position, attachPoint.rotation);

            var snap = snapT.GetComponent<SnapInteractor>();
            if (snap == null) snap = Undo.AddComponent<SnapInteractor>(snapT.gameObject);
            Undo.RecordObject(snap, "Configure SnapInteractor");
            snap.InjectAllSnapInteractor(grabbable, rb);
            EditorUtility.SetDirty(snap);

            if (part.GetComponent<ISDKPartBackend>() == null) Undo.AddComponent<ISDKPartBackend>(part);
        }

        public void WireSocket(GameObject socket)
        {
            // ISDK finds parts through the socket's OWN Rigidbody trigger (it puts a trigger broadcaster on it), so a
            // Meta socket needs one next to its trigger collider — kinematic, it never moves by physics.
            var rb = socket.GetComponent<Rigidbody>();
            if (rb == null) rb = Undo.AddComponent<Rigidbody>(socket);
            Undo.RecordObject(rb, "Configure Socket Rigidbody");
            rb.isKinematic = true;
            rb.useGravity  = false;
            EditorUtility.SetDirty(rb);

            if (socket.GetComponent<ISDKSocketBackend>() == null) Undo.AddComponent<ISDKSocketBackend>(socket);

            var snap = socket.GetComponent<SnapInteractable>();   // added by ISDKSocketBackend's RequireComponent
            Undo.RecordObject(snap, "Configure SnapInteractable");
            snap.InjectAllSnapInteractable(rb);
            EditorUtility.SetDirty(snap);
        }
    }
}

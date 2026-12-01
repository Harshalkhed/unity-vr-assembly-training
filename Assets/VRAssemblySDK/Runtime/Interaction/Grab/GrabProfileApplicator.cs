using System;
using UnityEngine;

using VRAssemblySDK.Interaction.Anchors;

namespace VRAssemblySDK.Interaction.Grab
{
    /// <summary>
    /// Phase 3A — Grab Profile Applicator
    ///
    /// Reads a GrabProfile asset and applies its values to the sibling
    /// XRGrabInteractable and Rigidbody at Awake(). Runs once — zero per-frame overhead.
    ///
    /// XRI 2.5 compatible:
    ///   - movementType, throwVelocityScale, throwAngularVelocityScale are stable.
    ///   - attachTransform assignment via PartAnchorSystem.GetAttachTransform().
    ///
    /// Also wires the XRGrabInteractable.attachTransform to the part's
    /// GrabAnchor so FBX pivot issues do not affect controller attachment point.
    /// </summary>
    [RequireComponent(typeof(UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable))]
    public class GrabProfileApplicator : MonoBehaviour
    {
        // ── Inspector ─────────────────────────────────────────────────────

        [SerializeField] private GrabProfile _profile;

        // ── Lifecycle ─────────────────────────────────────────────────────

        private void Awake()
        {
            if (_profile == null)
            {
                SDKLog.Warn($"[VRAssemblySDK] GrabProfileApplicator on '{name}' has no GrabProfile assigned.", this);
                return;
            }

            var grab = GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();
            var rb   = GetComponent<Rigidbody>();

            ApplyGrabSettings(grab);
            ApplyRigidbodySettings(rb);
            WireAttachTransform(grab);
        }

        // ── Internal ──────────────────────────────────────────────────────

        private void ApplyGrabSettings(UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable grab)
        {
            grab.movementType              = _profile.movementType;
            grab.throwVelocityScale        = _profile.throwVelocityScale;
            grab.throwAngularVelocityScale = _profile.throwAngularScale;
        }

        private void ApplyRigidbodySettings(Rigidbody rb)
        {
            if (rb == null) return;

            if (_profile.simulateWeight && rb.mass > _profile.referenceMass)
            {
                float massRatio = rb.mass / _profile.referenceMass;
                // Increase angular drag proportionally to simulate perceived weight
                rb.angularDamping = Mathf.Clamp(rb.angularDamping * massRatio, 0.5f, 15f);
            }

            // Cap throw speed via max angular velocity (best available lever without XRI internals)
            rb.maxAngularVelocity = _profile.maxThrowSpeed * 4f;
        }

        private void WireAttachTransform(UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable grab)
        {
            var anchors = GetComponent<PartAnchorSystem>();
            if (anchors == null) return;

            var grabAnchor = anchors.GetAttachTransform();
            if (grabAnchor != null)
                grab.attachTransform = grabAnchor;
        }
    }
}

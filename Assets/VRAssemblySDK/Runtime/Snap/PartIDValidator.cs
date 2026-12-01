using System.Collections.Generic;
using UnityEngine;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Snap
{
    /// <summary>
    /// Validator that accepts only parts whose PartID is in the allowed list.
    ///
    /// Replaces the single <c>acceptsPartID</c> string on AssemblySocketData with
    /// a flexible multi-ID list that can be configured per-socket in the Inspector.
    ///
    /// If the list is empty every part passes (open socket — useful for free-form
    /// assembly training where order matters but any part fits any slot).
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/Snap/Part ID Validator")]
    public class PartIDValidator : SnapValidator
    {
        [Tooltip("Part IDs this socket will accept. Leave empty to accept all parts.")]
        [SerializeField] private List<string> _acceptedPartIDs = new List<string>();

        public IReadOnlyList<string> AcceptedPartIDs => _acceptedPartIDs;

        public override bool Validate(GameObject candidatePart)
        {
            // Empty list = accept all
            if (_acceptedPartIDs == null || _acceptedPartIDs.Count == 0)
                return true;

            var part = candidatePart.GetComponent<AssemblablePart>();
            if (part == null)
                return false;

            return _acceptedPartIDs.Contains(part.PartID);
        }

        // ── Editor helpers ─────────────────────────────────────────────────

        public void SetAcceptedIDs(IEnumerable<string> ids)
        {
            _acceptedPartIDs.Clear();
            if (ids != null)
                _acceptedPartIDs.AddRange(ids);
        }

        public void AddID(string id)
        {
            if (!string.IsNullOrEmpty(id) && !_acceptedPartIDs.Contains(id))
                _acceptedPartIDs.Add(id);
        }
    }
}

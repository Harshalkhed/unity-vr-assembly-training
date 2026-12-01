using UnityEngine;

namespace VRAssemblySDK.Snap
{
    /// <summary>
    /// Validator that accepts parts with a specific Unity tag.
    /// Useful for grouping interchangeable parts (e.g. all bolts tagged "Bolt").
    /// </summary>
    [AddComponentMenu("VR Assembly SDK/Snap/Part Tag Validator")]
    public class PartTagValidator : SnapValidator
    {
        [Tooltip("Only parts with this Unity tag may snap. Empty = accept all.")]
        [SerializeField] private string _requiredTag = string.Empty;

        public override bool Validate(GameObject candidatePart)
        {
            if (string.IsNullOrEmpty(_requiredTag))
                return true;

            return candidatePart.CompareTag(_requiredTag);
        }
    }
}

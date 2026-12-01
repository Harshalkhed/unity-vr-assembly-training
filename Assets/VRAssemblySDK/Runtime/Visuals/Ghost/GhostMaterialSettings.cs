using UnityEngine;

namespace VRAssemblySDK.Visuals.Ghost
{
    /// <summary>
    /// ScriptableObject that configures ghost preview appearance.
    ///
    /// Create one via:
    ///   Assets > Create > VR Assembly SDK > Ghost Material Settings
    ///
    /// IMPORTANT — URP SETUP:
    ///   The two materials referenced here must use a URP Lit or URP Unlit shader
    ///   with Surface Type = Transparent and Blending Mode = Alpha.
    ///   Recommended workflow:
    ///     1. Duplicate any existing URP/Lit material.
    ///     2. Set Surface Type = Transparent, Blending Mode = Alpha.
    ///     3. Set Base Color alpha to ~0.35 for valid, ~0.45 for invalid.
    ///     4. Assign here.
    /// </summary>
    [CreateAssetMenu(
        fileName = "GhostMaterialSettings",
        menuName  = "VR Assembly SDK/Ghost Material Settings",
        order     = 20)]
    public class GhostMaterialSettings : ScriptableObject
    {
        [Header("Materials (URP Transparent)")]
        [Tooltip("Semi-transparent material shown when placement is valid.")]
        public Material validGhostMaterial;

        [Tooltip("Semi-transparent material shown when placement is invalid.")]
        public Material invalidGhostMaterial;

        [Header("Scoring")]
        [Tooltip("Snap score (0–1) at or above which the ghost turns valid.")]
        [Range(0f, 1f)]
        public float validScoreThreshold = 0.6f;

        [Header("Animation")]
        [Tooltip("Blend speed (alpha lerp per second) when switching valid/invalid.")]
        public float colorBlendSpeed = 8f;

        [Tooltip("If true, ghost pulses (alpha oscillates) while in HoveringSocket state.")]
        public bool pulseEnabled = true;

        [Range(0.1f, 4f)]
        public float pulseFrequency = 1.5f;

        [Range(0f, 0.3f)]
        public float pulseAmplitude = 0.15f;
    }
}

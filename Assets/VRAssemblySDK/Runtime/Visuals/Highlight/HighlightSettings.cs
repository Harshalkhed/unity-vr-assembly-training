using UnityEngine;

namespace VRAssemblySDK.Visuals.Highlight
{
    /// <summary>
    /// Project-wide highlight colour and style configuration.
    ///
    /// Create via: Assets > Create > VR Assembly SDK > Highlight Settings
    ///
    /// URP SHELL MATERIAL SETUP:
    ///   The shellMaterial requires a URP Lit shader with:
    ///     - Render Face = Back  (culls front faces → only back shell is visible)
    ///     - A vertex shader offset of _OutlineWidth along vertex normals
    ///   A ready-made variant can be created by duplicating the included
    ///   "SDK_InvertedHullOutline" material in the SDK Samples folder.
    ///   If your project uses a custom outline renderer feature, set
    ///   useInvertedHullOutline = false and rely on PropertyBlock tinting.
    /// </summary>
    [CreateAssetMenu(
        fileName = "HighlightSettings",
        menuName  = "VR Assembly SDK/Highlight Settings",
        order     = 21)]
    public class HighlightSettings : ScriptableObject
    {
        [Header("Outline Approach")]
        [Tooltip("Use inverted-hull shell mesh for outline. Universally URP-compatible. " +
                 "Disable if your project uses a custom ScriptableRendererFeature outline pass.")]
        public bool useInvertedHullOutline = true;

        [Tooltip("URP Lit material with Render Face = Back for the inverted hull shell. " +
                 "Ignored when useInvertedHullOutline = false.")]
        public Material shellMaterial;

        [Range(0.001f, 0.02f)]
        [Tooltip("Uniform outline thickness in metres. Driven via _OutlineWidth in shellMaterial.")]
        public float outlineWidth = 0.004f;

        [Header("State Colours (RGBA — use alpha < 1 for tint mode)")]
        public Color hoverColor           = new Color(1f,   1f,   1f,   0.6f);
        public Color grabColor            = new Color(0f,   0.7f, 1f,   0.85f);
        public Color socketHoverColor     = new Color(1f,   0.9f, 0f,   0.9f);
        public Color validPlacementColor  = new Color(0f,   1f,   0.3f, 0.9f);
        public Color invalidPlacementColor = new Color(1f,  0.2f, 0.1f, 0.9f);
        public Color snappedColor         = new Color(0.3f, 1f,   0.4f, 0.7f);
        public Color lockedColor          = new Color(0.5f, 0.5f, 0.5f, 0.5f);

        [Header("Animation")]
        [Tooltip("Lerp speed for smooth colour transitions.")]
        public float colorTransitionSpeed = 10f;
    }
}

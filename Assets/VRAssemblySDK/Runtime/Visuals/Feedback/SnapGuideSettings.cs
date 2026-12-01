using UnityEngine;

namespace VRAssemblySDK.Visuals.Feedback
{
    /// <summary>
    /// Configuration for SnapGuideRenderer visual guides.
    /// Create via: Assets > Create > VR Assembly SDK > Snap Guide Settings
    /// </summary>
    [CreateAssetMenu(
        fileName = "SnapGuideSettings",
        menuName  = "VR Assembly SDK/Snap Guide Settings",
        order     = 22)]
    public class SnapGuideSettings : ScriptableObject
    {
        [Header("Geometry")]
        [Tooltip("Half-length of each axis line in metres.")]
        [Range(0.01f, 0.5f)]
        public float axisLength = 0.06f;

        [Tooltip("Width of guide lines in metres.")]
        [Range(0.0005f, 0.005f)]
        public float lineWidth = 0.001f;

        [Tooltip("Maximum distance at which to show the approach arrow.")]
        public float maxSnapDistance = 0.5f;

        [Header("Materials (URP)")]
        [Tooltip("URP unlit additive material for guide lines.")]
        public Material guideMaterial;

        [Header("Colour Gradient")]
        [Tooltip("Colour when part is far from socket.")]
        public Color farColor  = new Color(1f, 0.5f, 0f, 0.4f);

        [Tooltip("Colour when part is very close to socket (near-snap).")]
        public Color nearColor = new Color(0f, 1f, 0.3f, 0.9f);
    }
}

using UnityEngine;

namespace VRAssemblySDK.Visuals.Ghost
{
    /// <summary>Validation and generation of the translucent materials ghosts are drawn with.</summary>
    public static class GhostMaterialUtility
    {
        /// <summary>
        /// True when <paramref name="material"/> will actually blend. Opaque materials
        /// (a model's own Lit/Standard material, or a duplicate left on Surface = Opaque)
        /// draw a ghost as a solid copy, so they are not usable here.
        /// </summary>
        public static bool IsTransparent(Material material)
        {
            if (material == null) return false;
            if (material.HasProperty("_Surface")) return material.GetFloat("_Surface") >= 0.5f;   // URP
            return material.renderQueue >= (int)UnityEngine.Rendering.RenderQueue.Transparent;    // built-in / custom
        }

        /// <summary>
        /// Builds a translucent unlit material in <paramref name="tint"/>. Prefers URP Unlit and
        /// falls back to Sprites/Default (always included in builds) so it can never be null.
        /// </summary>
        public static Material CreateFallback(Color tint, string name, bool doubleSided = false)
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Unlit/Color");

            var m = new Material(shader) { name = name, hideFlags = HideFlags.HideAndDontSave };

            if (m.HasProperty("_Surface"))
            {
                m.SetFloat("_Surface", 1f);   // Transparent
                m.SetFloat("_ZWrite", 0f);
                m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            }
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tint);
            if (m.HasProperty("_Color"))     m.SetColor("_Color", tint);
            if (doubleSided && m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);   // Cull Off: visible from any angle
            return m;
        }
    }
}

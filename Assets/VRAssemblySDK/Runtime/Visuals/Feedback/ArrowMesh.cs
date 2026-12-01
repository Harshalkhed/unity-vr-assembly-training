using UnityEngine;

namespace VRAssemblySDK.Visuals.Feedback
{
    /// <summary>
    /// Procedural minimalist arrow: a slim shaft topped by a cone head, built once and shared.
    /// The TIP is at the origin and the arrow extends UP (+Y), i.e. it points DOWN at whatever the
    /// origin is placed on — position it at the target and it "drops onto" it.
    /// </summary>
    public static class ArrowMesh
    {
        public const float HeadLength = 0.045f;
        public const float HeadRadius = 0.026f;
        public const float ShaftLength = 0.055f;
        public const float ShaftRadius = 0.007f;
        public const int   Sides = 14;

        /// <summary>Total height, tip to tail.</summary>
        public const float Height = HeadLength + ShaftLength;

        private static Mesh _mesh;

        public static Mesh Get()
        {
            if (_mesh != null) return _mesh;
            _mesh = Build(HeadLength, HeadRadius, ShaftLength, ShaftRadius, Sides);
            _mesh.hideFlags = HideFlags.HideAndDontSave;
            return _mesh;
        }

        public static Mesh Build(float headLen, float headR, float shaftLen, float shaftR, int sides)
        {
            sides = Mathf.Max(3, sides);
            float top = headLen + shaftLen;

            // Vertices: 0 tip · headRing · shaftBottomRing · shaftTopRing · top-cap centre
            var v = new Vector3[1 + sides * 3 + 1];
            v[0] = Vector3.zero;
            for (int i = 0; i < sides; i++)
            {
                float a = i / (float)sides * Mathf.PI * 2f;
                float c = Mathf.Cos(a), s = Mathf.Sin(a);
                v[1 + i]             = new Vector3(c * headR,  headLen, s * headR);    // head base ring
                v[1 + sides + i]     = new Vector3(c * shaftR, headLen, s * shaftR);   // shaft bottom
                v[1 + sides * 2 + i] = new Vector3(c * shaftR, top,     s * shaftR);   // shaft top
            }
            int capCentre = v.Length - 1;
            v[capCentre] = new Vector3(0f, top, 0f);

            var t = new System.Collections.Generic.List<int>(sides * 3 * 5);
            for (int i = 0; i < sides; i++)
            {
                int n = (i + 1) % sides;
                int hA = 1 + i, hB = 1 + n;                          // head ring
                int sbA = 1 + sides + i, sbB = 1 + sides + n;        // shaft bottom
                int stA = 1 + sides * 2 + i, stB = 1 + sides * 2 + n; // shaft top

                t.AddRange(new[] { 0, hB, hA });                      // cone
                t.AddRange(new[] { hA, hB, sbB });  t.AddRange(new[] { hA, sbB, sbA });   // flat under-side of the head
                t.AddRange(new[] { sbA, sbB, stB }); t.AddRange(new[] { sbA, stB, stA }); // shaft
                t.AddRange(new[] { capCentre, stA, stB });            // tail cap
            }

            var mesh = new Mesh { name = "[SDK] ArrowMesh" };
            mesh.vertices = v;
            mesh.triangles = t.ToArray();
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}

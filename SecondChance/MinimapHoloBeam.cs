using UnityEngine;
using UnityEngine.UI;
namespace SecondChance
{
    // The light under the floating minimap (v0.7.234): a small emitter at the
    // bottom of the panel and the beam it throws up to the model's lower edge.
    internal sealed class MinimapHoloBeam : MaskableGraphic
    {
        private Vector2 left, right; // the model's lower front corners, panel units from the middle
        public void Aim(Vector2 a, Vector2 b)
        {
            if ((a - left).sqrMagnitude < 0.05f && (b - right).sqrMagnitude < 0.05f) return;
            left = a; right = b; SetVerticesDirty();
        }
        private static Color Glow(float a) => new Color(0.35f, 0.95f, 1f, a);
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear(); Rect r = rectTransform.rect; Vector2 foot = new Vector2(r.center.x, r.yMin + r.height * 0.03f); float w = r.width * 0.055f;
            void Quad(Vector2 a, Color ca, Vector2 b, Color cb, Vector2 c, Color cc, Vector2 d, Color cd)
            {
                int n = mesh.currentVertCount; mesh.AddVert(a, ca * color, Vector2.zero); mesh.AddVert(b, cb * color, Vector2.zero); mesh.AddVert(c, cc * color, Vector2.zero); mesh.AddVert(d, cd * color, Vector2.zero);
                mesh.AddTriangle(n, n + 1, n + 2); mesh.AddTriangle(n, n + 2, n + 3);
            }
            // The beam: faint, brighter at the emitter and along its two sides.
            Vector2 a0 = foot + Vector2.left * w, b0 = foot + Vector2.right * w, a1 = r.center + left, b1 = r.center + right, up = Vector2.up * r.height * 0.1f;
            Quad(a0, Glow(0.34f), a1, Glow(0.07f), b1, Glow(0.07f), b0, Glow(0.34f));
            Quad(a1, Glow(0.07f), a1 + up, Glow(0f), b1 + up, Glow(0f), b1, Glow(0.07f));
            float side = r.width * 0.006f;
            Quad(a0, Glow(0.7f), a1, Glow(0.12f), a1 + Vector2.right * side, Glow(0f), a0 + Vector2.right * side, Glow(0f));
            Quad(b0, Glow(0.7f), b1, Glow(0.12f), b1 + Vector2.left * side, Glow(0f), b0 + Vector2.left * side, Glow(0f));
            // The emitter: a flat bright lens with a soft glow around it.
            void Lens(float size, float middle)
            {
                int n = mesh.currentVertCount; mesh.AddVert(foot, Glow(middle) * color, Vector2.zero);
                for (int i = 0; i < 24; i++) { float t = i * Mathf.PI / 12f; mesh.AddVert(foot + new Vector2(Mathf.Cos(t) * size, Mathf.Sin(t) * size * 0.32f), Glow(0f) * color, Vector2.zero); }
                for (int i = 0; i < 24; i++) mesh.AddTriangle(n, n + 1 + i, n + 1 + (i + 1) % 24);
            }
            Lens(w * 2.4f, 0.55f); Lens(w * 1.1f, 1f);
        }
    }
}

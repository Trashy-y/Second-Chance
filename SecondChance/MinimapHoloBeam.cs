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
            mesh.Clear(); Rect r = rectTransform.rect; Vector2 foot = new Vector2(r.center.x, r.yMin + r.height * 0.03f); float w = r.width * 0.04f;
            void Quad(Vector2 a, Color ca, Vector2 b, Color cb, Vector2 c, Color cc, Vector2 d, Color cd)
            {
                int n = mesh.currentVertCount; mesh.AddVert(a, ca * color, Vector2.zero); mesh.AddVert(b, cb * color, Vector2.zero); mesh.AddVert(c, cc * color, Vector2.zero); mesh.AddVert(d, cd * color, Vector2.zero);
                mesh.AddTriangle(n, n + 1, n + 2); mesh.AddTriangle(n, n + 2, n + 3);
            }
            // The beam: faint, brightest at the emitter.
            Vector2 a0 = foot + Vector2.left * w, b0 = foot + Vector2.right * w, a1 = r.center + left, b1 = r.center + right;
            const int bands = 8; for (int i = 0; i < bands; i++)
            {
                float s = i / (float)bands, t = (i + 1f) / bands; Color low = Glow(0.2f * (1f - s) * (1f - s)), high = Glow(0.2f * (1f - t) * (1f - t));
                Quad(Vector2.Lerp(a0, a1, s), low, Vector2.Lerp(a0, a1, t), high, Vector2.Lerp(b0, b1, t), high, Vector2.Lerp(b0, b1, s), low);
            }
            // The emitter: a flat bright lens with a soft glow around it.
            void Lens(float size, float middle)
            {
                int n = mesh.currentVertCount; mesh.AddVert(foot, Glow(middle) * color, Vector2.zero);
                for (int i = 0; i < 24; i++) { float t = i * Mathf.PI / 12f; mesh.AddVert(foot + new Vector2(Mathf.Cos(t) * size, Mathf.Sin(t) * size * 0.32f), Glow(0f) * color, Vector2.zero); }
                for (int i = 0; i < 24; i++) mesh.AddTriangle(n, n + 1 + i, n + 1 + (i + 1) % 24);
            }
            Lens(w * 2f, 0.4f); Lens(w * 0.9f, 0.9f);
        }
    }
}

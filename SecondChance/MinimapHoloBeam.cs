using UnityEngine;
using UnityEngine.UI;
namespace SecondChance
{
    // The light behind the floating minimap: a small emitter at the bottom of
    // the panel, the faint beam it throws up, and a thin ring with a soft
    // shade in it at the survivor's level, so broken ground still reads as
    // one round piece (v0.7.253).
    internal sealed class MinimapHoloBeam : MaskableGraphic
    {
        public const int Points = 64;
        private readonly Vector2[] ring = new Vector2[Points]; // panel units from the middle
        private bool aimed;
        public void Aim(System.Func<int, Vector2> at)
        {
            bool moved = !aimed; aimed = true;
            for (int i = 0; i < Points; i += moved ? 1 : 16) if ((at(i) - ring[i]).sqrMagnitude > 0.05f) { moved = true; break; }
            if (!moved) return;
            for (int i = 0; i < Points; i++) ring[i] = at(i);
            SetVerticesDirty();
        }
        private static Color Glow(float a) => new Color(0.35f, 0.95f, 1f, a);
        private static Color Shade(float a) => new Color(0.01f, 0.05f, 0.08f, a);
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear(); if (!aimed) return;
            Rect r = rectTransform.rect; Vector2 foot = new Vector2(r.center.x, r.yMin + r.height * 0.03f), middle = Vector2.zero; float w = r.width * 0.04f;
            Vector2 left = ring[0], right = ring[0]; foreach (var p in ring) { middle += p / Points; }
            // The beam touches the ring where lines from the emitter graze it.
            float least = float.MaxValue, most = float.MinValue;
            foreach (var p in ring) { Vector2 way = r.center + p - foot; float slope = way.x / Mathf.Max(1f, way.y); if (slope < least) { least = slope; left = p; } if (slope > most) { most = slope; right = p; } }
            void Quad(Vector2 a, Color ca, Vector2 b, Color cb, Vector2 c, Color cc, Vector2 d, Color cd)
            {
                int n = mesh.currentVertCount; mesh.AddVert(a, ca * color, Vector2.zero); mesh.AddVert(b, cb * color, Vector2.zero); mesh.AddVert(c, cc * color, Vector2.zero); mesh.AddVert(d, cd * color, Vector2.zero);
                mesh.AddTriangle(n, n + 1, n + 2); mesh.AddTriangle(n, n + 2, n + 3);
            }
            Vector2 a0 = foot + Vector2.left * w, b0 = foot + Vector2.right * w, a1 = r.center + left, b1 = r.center + right; const int bands = 8;
            for (int i = 0; i < bands; i++)
            {
                float s = i / (float)bands, t = (i + 1f) / bands; Color low = Glow(0.2f * (1f - s) * (1f - s)), high = Glow(0.2f * (1f - t) * (1f - t));
                Quad(Vector2.Lerp(a0, a1, s), low, Vector2.Lerp(a0, a1, t), high, Vector2.Lerp(b0, b1, t), high, Vector2.Lerp(b0, b1, s), low);
            }
            Vector2 At(int i, float far) => r.center + middle + (ring[i % Points] - middle) * far;
            void Band(float inner, float outer, Color ca, Color cb) { for (int i = 0; i < Points; i++) Quad(At(i, inner), ca, At(i, outer), cb, At(i + 1, outer), cb, At(i + 1, inner), ca); }
            Band(0f, 0.7f, Shade(0.5f), Shade(0.42f)); Band(0.7f, 1f, Shade(0.42f), Shade(0.26f));
            Band(0.90f, 0.99f, Glow(0f), Glow(0.10f)); Band(0.99f, 1f, Glow(0.5f), Glow(0.5f)); Band(1f, 1.03f, Glow(0.14f), Glow(0f));
            // The emitter: a flat bright lens with a soft glow around it.
            void Lens(float size, float bright)
            {
                int n = mesh.currentVertCount; mesh.AddVert(foot, Glow(bright) * color, Vector2.zero);
                for (int i = 0; i < 24; i++) { float t = i * Mathf.PI / 12f; mesh.AddVert(foot + new Vector2(Mathf.Cos(t) * size, Mathf.Sin(t) * size * 0.32f), Glow(0f) * color, Vector2.zero); }
                for (int i = 0; i < 24; i++) mesh.AddTriangle(n, n + 1 + i, n + 1 + (i + 1) % 24);
            }
            Lens(w * 2f, 0.4f); Lens(w * 0.9f, 0.9f);
        }
    }
}

using BepInEx.Configuration;
using RoR2;
using UnityEngine;
using UnityEngine.UI;

namespace SecondChance
{
    // The minimap as a small hologram (v0.7.219): the exact, page-built map
    // under a glass dome, with scan lines and cyan light on its far edges. The
    // thrown map's lighter model was tried here (v0.7.211-218) and dropped: it
    // leaves out ground nobody walks on, and up close its merged corners tear.
    public sealed partial class SecondChancePlugin
    {
        private ConfigEntry<bool> _miniHologram;
        private MinimapSweepImage _miniGlass; private Texture2D _miniDome;
        private Light _holoRimLight;
        private bool MiniHologram => _miniHologram != null && _miniHologram.Value && ModelMapActive && _minimapHolographicStyle && _minimapRawImage;

        // The glass lies between the map and its icons.
        private void ShowMiniGlass(bool show)
        {
            if (show && !_miniGlass)
            {
                if (!_miniDome) _miniDome = DomeTexture(512);
                var go = new GameObject("Glass", typeof(RectTransform), typeof(MinimapSweepImage)); var r = go.GetComponent<RectTransform>(); r.SetParent(_minimapRawImage.transform, false);
                r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero; r.SetSiblingIndex(0);
                _miniGlass = go.GetComponent<MinimapSweepImage>(); _miniGlass.texture = _miniDome; _miniGlass.raycastTarget = false;
            }
            if (_miniGlass && _miniGlass.gameObject.activeSelf != show) { _miniGlass.gameObject.SetActive(show); _minimapSceneVersion++; }
        }

        // A glass dome seen from above: honeycomb that tightens toward the rim,
        // a bright rim and a highlight.
        private static Texture2D DomeTexture(int size)
        {
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2f - 1f, v = (y + 0.5f) / size * 2f - 1f, r = Mathf.Sqrt(u * u + v * v);
                    if (r >= 1f) { pixels[y * size + x] = new Color(0.3f, 0.85f, 1f, 0f); continue; }
                    float bend = Mathf.Asin(r) / Mathf.Max(r, 1e-4f), hx = u * bend * 5f, hy = v * bend * 5f;
                    float line = Mathf.SmoothStep(1f, 0f, HexEdge(hx, hy) / 0.055f), outer = Mathf.Pow(r, 4f);
                    float glow = 0.30f * line * Mathf.SmoothStep(0.25f, 1f, r) + 0.38f * Mathf.Pow(r, 9f) + 0.8f * Mathf.Exp(-Mathf.Pow((r - 0.985f) / 0.012f, 2f));
                    float shine = 0.16f * Mathf.Exp(-((u + 0.42f) * (u + 0.42f) * 9f + (v - 0.66f) * (v - 0.66f) * 38f));
                    float a = Mathf.Clamp01(glow + shine + (y % 4 < 2 ? 0.045f : 0f)); // scan lines
                    pixels[y * size + x] = Color.Lerp(new Color(0.25f, 0.8f, 1f, a), new Color(0.9f, 1f, 1f, a), Mathf.Clamp01(shine * 4f + outer * 0.25f));
                }
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "SecondChanceGlassDome", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset };
            t.SetPixels(pixels); t.Apply(false, true); return t;
        }
        // Distance to the nearest edge of a honeycomb with cells one unit wide.
        private static float HexEdge(float x, float y)
        {
            const float h = 1.7320508f;
            float ax = Mathf.Repeat(x, 1f) - 0.5f, ay = Mathf.Repeat(y, h) - h * 0.5f, bx = Mathf.Repeat(x - 0.5f, 1f) - 0.5f, by = Mathf.Repeat(y - h * 0.5f, h) - h * 0.5f;
            if (bx * bx + by * by < ax * ax + ay * ay) { ax = bx; ay = by; }
            ax = Mathf.Abs(ax); ay = Mathf.Abs(ay);
            return 0.5f - Mathf.Max(ax, ax * 0.5f + ay * h * 0.5f);
        }
    }
}

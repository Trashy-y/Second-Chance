using BepInEx.Configuration;
using RoR2;
using UnityEngine;
using UnityEngine.UI;

namespace SecondChance
{
    // The minimap as a small hologram (v0.7.211): the same whole-stage model as
    // the thrown map, seen through the minimap's own camera so every icon still
    // fits, with a clean cut, a faint ghost of what was cut and a glass dome.
    // Until that model is ready the page-built map shows instead.
    public sealed partial class SecondChancePlugin
    {
        private ConfigEntry<bool> _miniHologram;
        private const int MiniSize = 512;
        private RenderTexture _miniCut, _miniFull;
        private MinimapSweepImage _miniGhost, _miniGlass; private Texture2D _miniDome;
        private Light _holoRimLight; private int _miniGhostWait;
        private bool MiniHologram => _miniHologram != null && _miniHologram.Value && WholeReady && ModelMapActive && _minimapHolographicStyle && _minimapRawImage;
        private RenderTexture MinimapPicture => MiniHologram && _miniCut ? _miniCut : _minimapTexture;

        private void RenderMiniHologram(CharacterBody body)
        {
            MakeWholeCamera();
            if (!_miniCut) { _miniCut = WholeTarget("SecondChanceMiniCut", MiniSize, false); _miniFull = WholeTarget("SecondChanceMiniFull", MiniSize, true); }
            // The minimap camera looks at its scene root, where the survivor stands.
            var eye = _minimapCamera.transform; Vector3 player = WholePoint(body.footPosition);
            RenderWhole(new WholePose
            {
                Position = player + (eye.position - _minimapSceneRoot.transform.position) - eye.forward * 60f, Rotation = eye.rotation, Player = player,
                Half = _minimapCamera.orthographicSize, Aspect = 1f, Near = 0.05f, Far = 260f, Flat = eye.forward.y < -0.99f, Small = true, SkipGhost = _miniGhostWait > 0, Back = new Color(0.02f, 0.045f, 0.06f, 0f)
            }, _miniCut, _miniFull);
            _miniGhostWait = _miniGhostWait > 0 ? _miniGhostWait - 1 : 2; // the faint ghost every third time is enough
        }
        // The ghost and the glass lie between the map and its icons.
        private void ShowMiniGlass(bool show)
        {
            if (show && !_miniGhost)
            {
                if (!_miniDome) _miniDome = DomeTexture(512);
                MinimapSweepImage Layer(string name, Texture texture, Color tint, int order)
                {
                    var go = new GameObject(name, typeof(RectTransform), typeof(MinimapSweepImage)); var r = go.GetComponent<RectTransform>(); r.SetParent(_minimapRawImage.transform, false);
                    r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero; r.SetSiblingIndex(order);
                    var image = go.GetComponent<MinimapSweepImage>(); image.texture = texture; image.color = tint; image.raycastTarget = false; return image;
                }
                _miniGhost = Layer("Ghost", _miniFull, new Color(0.75f, 0.95f, 1f, 0.24f), 0); _miniGlass = Layer("Glass", _miniDome, Color.white, 1);
            }
            if (_miniGhost && _miniGhost.gameObject.activeSelf != show) { _miniGhost.gameObject.SetActive(show); _miniGlass.gameObject.SetActive(show); }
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
                    float a = Mathf.Clamp01(glow + shine);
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

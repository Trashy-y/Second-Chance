using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace SecondChance
{
    // When ground stands between the camera and the survivor, a round window
    // around the arrow shows the model sliced level a little over the survivor, like a floor
    // plan: the ground all around stays, whatever hides it goes (v0.7.241).
    // The model itself stays whole; before, its whole front was cut off.
    public sealed partial class SecondChancePlugin
    {
        private const float PortShare = 0.32f; // of the panel's width
        private Camera _portCamera; private RenderTexture _portTexture;
        private RectTransform _portRect; private CanvasGroup _portGroup; private MinimapPortholeDisc _portImage;
        private float _portShow, _nextPortPicture, _nextMapPicture, _nextWholePicture; private bool _portFresh, _wholeGhostTurn;
        internal static bool MapPictureLimit = true;
        internal bool PortholeOpen => _portShow > 0.5f && _portTexture;

        private void MakePorthole()
        {
            if (!_portCamera)
            {
                var go = new GameObject("SecondChancePortholeCamera"); go.transform.SetParent(_minimapSceneRoot.transform, false);
                _portCamera = go.AddComponent<Camera>(); _portCamera.enabled = false;
                _portTexture = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGB32) { name = "SecondChancePorthole", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, antiAliasing = 4 }; _portTexture.Create();
            }
            if (_portRect) return;
            var root = new GameObject("SecondChancePorthole", typeof(RectTransform), typeof(CanvasGroup)); _portRect = root.GetComponent<RectTransform>(); _portGroup = root.GetComponent<CanvasGroup>();
            _portGroup.blocksRaycasts = false; _portGroup.interactable = false;
            _portRect.SetParent(_minimapRawImage.rectTransform, false); _portRect.SetAsFirstSibling(); _portRect.anchorMin = _portRect.anchorMax = new Vector2(0.5f, 0.5f);
            MinimapPortholeDisc Disc(string name, Texture texture)
            {
                var go = new GameObject(name, typeof(RectTransform), typeof(MinimapPortholeDisc)); var r = go.GetComponent<RectTransform>(); r.SetParent(_portRect, false);
                r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero;
                var d = go.GetComponent<MinimapPortholeDisc>(); d.raycastTarget = false; d.Texture = texture; return d;
            }
            Disc("Back", null); _portImage = Disc("View", _portTexture); _portFresh = true;
        }
        // After the minimap's own camera is placed; redraw: the model or the view changed.
        private void RenderPorthole(bool redraw)
        {
            bool hidden = _blockOn && _blockWantFront < _blockHalf * 0.999f;
            float show = _blockOn ? Mathf.MoveTowards(_portShow, hidden ? 1f : 0f, Time.unscaledDeltaTime * 5f) : 0f;
            if (show <= 0f) { _portShow = 0f; if (_portRect && _portRect.gameObject.activeSelf) _portRect.gameObject.SetActive(false); return; }
            MakePorthole();
            if (!_portRect.gameObject.activeSelf) { _portRect.gameObject.SetActive(true); _portFresh = true; }
            _portShow = show; _portGroup.alpha = Mathf.SmoothStep(0f, 1f, show);
            _portRect.sizeDelta = _minimapRawImage.rectTransform.rect.size * PortShare; _portRect.anchoredPosition = _minimapHudArrow.anchoredPosition;
            if (!redraw && !_portFresh) return;
            if (!_portFresh && MapPictureLimit && Time.unscaledTime < _nextPortPicture) return;
            _portFresh = false; _nextPortPicture = Time.unscaledTime + 0.032f;
            var from = _minimapCamera; var cam = _portCamera; cam.CopyFrom(from); cam.enabled = false; cam.targetTexture = _portTexture; cam.aspect = 1f; cam.useOcclusionCulling = false;
            cam.transform.SetPositionAndRotation(from.transform.position, from.transform.rotation); cam.ResetWorldToCameraMatrix(); cam.ResetProjectionMatrix();
            // The same view, enlarged around the survivor.
            var p = cam.projectionMatrix; Vector3 at = cam.WorldToViewportPoint(_blockAt); const float zoom = 1f / PortShare;
            p.SetRow(0, (p.GetRow(0) - p.GetRow(3) * (at.x * 2f - 1f)) * zoom); p.SetRow(1, (p.GetRow(1) - p.GetRow(3) * (at.y * 2f - 1f)) * zoom);
            cam.projectionMatrix = p; cam.cullingMatrix = p * cam.worldToCameraMatrix;
            // Sliced just under the line of sight past the nearest thing that hides
            // the survivor: a few metres up, lower when it stands close.
            float over = Mathf.Clamp(_blockFront * 0.9f, 3.5f * MapElevation.VerticalScale, 8f * MapElevation.VerticalScale);
            Vector3 normal = cam.worldToCameraMatrix.MultiplyVector(Vector3.down).normalized, on = cam.worldToCameraMatrix.MultiplyPoint(_blockAt + Vector3.up * over);
            cam.projectionMatrix = cam.CalculateObliqueMatrix(new Vector4(normal.x, normal.y, normal.z, -Vector3.Dot(normal, on)));
            float shadows = QualitySettings.shadowDistance; QualitySettings.shadowDistance = 0f; // nothing here casts any
            try { cam.Render(); } finally { QualitySettings.shadowDistance = shadows; }
        }
        private void ClearPorthole()
        {
            if (_portCamera) { _portCamera.targetTexture = null; Destroy(_portCamera.gameObject); }
            if (_portTexture) { _portTexture.Release(); Destroy(_portTexture); }
            if (_portRect) Destroy(_portRect.gameObject);
            _portCamera = null; _portTexture = null; _portRect = null; _portShow = 0f;
        }
    }

    // A round picture, or without one the dark backing with a cyan rim.
    internal sealed class MinimapPortholeDisc : MaskableGraphic
    {
        public Texture Texture;
        public override Texture mainTexture => Texture ? Texture : Texture2D.whiteTexture;
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear(); Rect r = rectTransform.rect; const int steps = 48; float radius = r.width * 0.5f;
            void Band(float inner, float outer, Color a, Color b)
            {
                int n = mesh.currentVertCount;
                for (int i = 0; i <= steps; i++)
                {
                    float t = i * Mathf.PI * 2f / steps; var way = new Vector2(Mathf.Cos(t), Mathf.Sin(t));
                    foreach (float at in new[] { inner, outer }) mesh.AddVert(r.center + way * at, (at == inner ? a : b) * color, way * at / radius * 0.5f + Vector2.one * 0.5f);
                    if (i < steps) { int k = n + i * 2; mesh.AddTriangle(k, k + 1, k + 3); mesh.AddTriangle(k, k + 3, k + 2); }
                }
            }
            if (Texture) { Band(0f, radius * 0.94f, Color.white, Color.white); return; }
            // What is cut away stays dimly behind the window.
            var dark = new Color(0.01f, 0.05f, 0.08f, 0.62f); var line = new Color(0.45f, 0.95f, 1f, 0.9f);
            Band(0f, radius * 0.95f, dark, dark); Band(radius * 0.93f, radius * 0.965f, line, line); Band(radius * 0.965f, radius, new Color(0.01f, 0.05f, 0.08f, 0.6f), new Color(0.01f, 0.05f, 0.08f, 0f));
        }
    }
}

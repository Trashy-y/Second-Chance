using UnityEngine;
using UnityEngine.UI;

namespace SecondChance
{
    // A small, registered view through tall foreground terrain. The ordinary
    // map retains every elevation outside this feathered circle. Only camera
    // depth is clipped; XY projection, terrain caches and icon anchors agree.
    internal sealed class MinimapRouteWindow
    {
        private const float Fraction = 0.36f;
        private Camera camera;
        private RenderTexture texture;
        private MinimapRouteImage image;
        private double renderTotal;
        private int renderCount;
        public double AverageRenderMilliseconds => renderCount == 0 ? 0 : renderTotal / renderCount;
        public float ProjectionError { get; private set; }

        public void Render(Camera source, RawImage panel, Transform scene, float heightScale, bool show)
        {
            if (image) image.gameObject.SetActive(show);
            if (!show) return;
            if (!camera)
            {
                var obj = new GameObject("SecondChanceRouteCamera");
                obj.transform.SetParent(scene, false);
                camera = obj.AddComponent<Camera>();
                camera.enabled = false; // Render only through the enabled-map path.
                texture = new RenderTexture(192, 192, 24, RenderTextureFormat.ARGB32);
                texture.name = "SecondChanceLocalRoute192";
                texture.filterMode = FilterMode.Bilinear;
                texture.wrapMode = TextureWrapMode.Clamp;
                texture.useMipMap = false;
                if (!texture.Create()) throw new System.InvalidOperationException("Route texture unavailable");
                var overlay = new GameObject("SecondChanceLocalRoute", typeof(RectTransform), typeof(MinimapRouteImage));
                image = overlay.GetComponent<MinimapRouteImage>();
                image.raycastTarget = false;
                image.Texture = texture;
                var rect = image.rectTransform;
                rect.SetParent(panel.rectTransform, false);
                rect.SetAsFirstSibling(); // Under HUD arrow, pulse and interactables.
                rect.anchorMin = Vector2.one * ((1f - Fraction) * 0.5f);
                rect.anchorMax = Vector2.one * ((1f + Fraction) * 0.5f);
                rect.offsetMin = rect.offsetMax = Vector2.zero;
            }
            image.SweepEnabled=panel is MinimapSweepImage sweep && sweep.SweepEnabled;
            image.SetVerticesDirty();
            camera.CopyFrom(source);
            camera.enabled = false;
            camera.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            camera.ResetWorldToCameraMatrix();
            camera.targetTexture = texture;
            camera.useOcclusionCulling = false; // Miniature meshes have no baked world occluders.
            camera.depthTextureMode = DepthTextureMode.None;
            camera.aspect = 1f;
            camera.orthographicSize = source.orthographicSize * Fraction;
            camera.ResetProjectionMatrix();
            // Leave twelve metres of headroom for local ramps and low walls.
            // Everything below, including deep cliff landings, remains visible.
            Vector3 point = scene.position + Vector3.up * (12f * heightScale);
            Vector3 normal = camera.worldToCameraMatrix.MultiplyVector(Vector3.down).normalized;
            Vector3 localPoint = camera.worldToCameraMatrix.MultiplyPoint(point);
            camera.projectionMatrix = camera.CalculateObliqueMatrix(new Vector4(
                normal.x, normal.y, normal.z, -Vector3.Dot(normal, localPoint)));
            // Independent runtime check: clipping must change depth only.
            Vector3 probe = scene.position + new Vector3(0.7f, -0.6f, 0.3f);
            Vector3 a = source.WorldToViewportPoint(probe), b = camera.WorldToViewportPoint(probe);
            ProjectionError = new Vector2(a.x - ((b.x - 0.5f) * Fraction + 0.5f),
                a.y - ((b.y - 0.5f) * Fraction + 0.5f)).magnitude;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            camera.Render();
            if (renderCount >= 120) { renderTotal = 0; renderCount = 0; }
            renderTotal += (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000d / System.Diagnostics.Stopwatch.Frequency;
            renderCount++;
        }

        public void Clear()
        {
            if (camera) { camera.targetTexture = null; Object.Destroy(camera.gameObject); }
            if (image) Object.Destroy(image.gameObject);
            if (texture) { texture.Release(); Object.Destroy(texture); }
            camera = null; image = null; texture = null;
            renderTotal = 0; renderCount = 0; ProjectionError = 0;
        }
    }

    internal sealed class MinimapRouteImage : MaskableGraphic
    {
        public Texture Texture;
        public bool SweepEnabled;
        public override Texture mainTexture => Texture ? Texture : Texture2D.whiteTexture;
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            Vector2 centre = rect.center;
            mesh.AddVert(centre, Color.white, Vector2.one * 0.5f);
            const int steps = 64;
            for (int ring = 0; ring < 2; ring++)
            for (int i = 0; i < steps; i++)
            {
                float angle = i * Mathf.PI * 2f / steps;
                float radius = ring == 0 ? 0.78f : 1f;
                Vector2 uv = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (radius * 0.5f);
                mesh.AddVert(centre + Vector2.Scale(uv, rect.size),
                    new Color(1f, 1f, 1f, (ring == 0 ? 1f : 0f)*(SweepEnabled?RadarSweep.Alpha(uv.x,uv.y,Time.unscaledTime):1f)), uv + Vector2.one * 0.5f);
            }
            for (int i = 0; i < steps; i++)
            {
                int a = 1 + i, b = 1 + (i + 1) % steps;
                mesh.AddTriangle(0, a, b);
                mesh.AddTriangle(a, a + steps, b + steps);
                mesh.AddTriangle(a, b + steps, b);
            }
        }
    }
}

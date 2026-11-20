using UnityEngine;
using UnityEngine.UI;

namespace SecondChance
{
    // A small, registered view through tall foreground terrain. The ordinary
    // map retains every elevation outside this feathered circle. Only camera
    // depth is clipped; XY projection, terrain caches and icon anchors agree.
    internal sealed class MinimapRouteWindow
    {
        private const float Fraction = 0.50f;
        private Camera camera;
        private RenderTexture texture;
        private MinimapRouteImage image;
        private MinimapSweepImage mainImage;
        private double renderTotal;
        private int renderCount;
        public double AverageRenderMilliseconds => renderCount == 0 ? 0 : renderTotal / renderCount;
        public float ProjectionError { get; private set; }

        public int SkippedRenders { get; private set; }
        // redraw=false reuses the last texture: the caller has established that
        // the source camera, scene pivot and scene contents are unchanged.
        public void Render(Camera source, RawImage panel, Transform scene, float heightScale, bool show, bool redraw = true)
        {
            if(mainImage!=panel){if(mainImage)mainImage.SetCutaway(0);mainImage=panel as MinimapSweepImage;redraw=true;}
            if (image) image.gameObject.SetActive(show);
            if (!show) {if(mainImage)mainImage.SetCutaway(0);return;}
            if (!camera)
            {
                redraw = true;
                var obj = new GameObject("SecondChanceRouteCamera");
                obj.transform.SetParent(scene, false);
                camera = obj.AddComponent<Camera>();
                camera.enabled = false; // Render only through the enabled-map path.
                texture = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGB32);
                texture.name = "SecondChanceLocalRoute256";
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
            // The overlay mesh depends only on the sweep flag, opacity and (while
            // sweeping) the clock. Dirtying it every frame rebuilt the HUD canvas
            // batch each frame for no visible change.
            bool sweepEnabled=panel is MinimapSweepImage sweep && sweep.SweepEnabled;
            float opacity=panel.color.a;
            if (sweepEnabled || image.SweepEnabled!=sweepEnabled || image.Opacity!=opacity)
            {
                image.SweepEnabled=sweepEnabled;
                image.Opacity=opacity;
                image.SetVerticesDirty();
            }
            if (!redraw) { SkippedRenders++; if(mainImage)mainImage.SetCutaway(Fraction); return; }
            camera.CopyFrom(source);
            // The local view must not paint the main map's dark backing into
            // its feathered edge when no clipped floor is present.
            camera.backgroundColor=new Color(0.045f,0.05f,0.055f,0f);
            camera.enabled = false;
            camera.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            camera.ResetWorldToCameraMatrix();
            camera.targetTexture = texture;
            camera.useOcclusionCulling = false; // Miniature meshes have no baked world occluders.
            camera.depthTextureMode = DepthTextureMode.None;
            camera.aspect = 1f;
            camera.orthographicSize = source.orthographicSize * Fraction;
            camera.ResetProjectionMatrix();
            // Cull with the ordinary (non-oblique) frustum. The oblique matrix
            // skews the culling frustum, so whole terrain pages that are on
            // screen were culled and the transparent window showed the game
            // through a "hole" next to the survivor.
            Matrix4x4 cullingMatrix = camera.projectionMatrix * camera.worldToCameraMatrix;
            // Leave twelve metres of headroom for local ramps and low walls.
            // Everything below, including deep cliff landings, remains visible.
            Vector3 point = scene.position + Vector3.up * (12f * heightScale);
            Vector3 normal = camera.worldToCameraMatrix.MultiplyVector(Vector3.down).normalized;
            Vector3 localPoint = camera.worldToCameraMatrix.MultiplyPoint(point);
            camera.projectionMatrix = camera.CalculateObliqueMatrix(new Vector4(
                normal.x, normal.y, normal.z, -Vector3.Dot(normal, localPoint)));
            camera.cullingMatrix = cullingMatrix;
            // Independent runtime check: clipping must change depth only.
            Vector3 probe = scene.position + new Vector3(0.7f, -0.6f, 0.3f);
            Vector3 a = source.WorldToViewportPoint(probe), b = camera.WorldToViewportPoint(probe);
            ProjectionError = new Vector2(a.x - ((b.x - 0.5f) * Fraction + 0.5f),
                a.y - ((b.y - 0.5f) * Fraction + 0.5f)).magnitude;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            camera.Render();
            if(mainImage)mainImage.SetCutaway(Fraction);
            if (renderCount >= 120) { renderTotal = 0; renderCount = 0; }
            renderTotal += (System.Diagnostics.Stopwatch.GetTimestamp() - start) * 1000d / System.Diagnostics.Stopwatch.Frequency;
            renderCount++;
        }

        // Diagnostics: the camera's clip planes, in map units.
        public string Describe() => !camera ? "camera not created" :
            "near " + camera.nearClipPlane.ToString("F2") + " far " + camera.farClipPlane.ToString("F2") +
            " ortho " + camera.orthographicSize.ToString("F2") + " cam height " + camera.transform.position.y.ToString("F2") +
            " renders " + renderCount + " skipped " + SkippedRenders;

        public void Clear()
        {
            if(mainImage)mainImage.SetCutaway(0);mainImage=null;
            if (camera) { camera.targetTexture = null; Object.Destroy(camera.gameObject); }
            if (image) Object.Destroy(image.gameObject);
            if (texture) { texture.Release(); Object.Destroy(texture); }
            camera = null; image = null; texture = null;
            renderTotal = 0; renderCount = 0; ProjectionError = 0; SkippedRenders = 0;
        }
    }

    internal sealed class MinimapRouteImage : MaskableGraphic
    {
        public Texture Texture;
        public bool SweepEnabled;
        public float Opacity=0.62f;
        public override Texture mainTexture => Texture ? Texture : Texture2D.whiteTexture;
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = rectTransform.rect;
            Vector2 centre = rect.center;
            const int steps = 64;
            for (int i = 0; i < steps; i++)
            {
                float extent=SweepEnabled?RadarSweep.Trail/RadarSweep.Period*Mathf.PI*2:Mathf.PI*2;
                float head=SweepEnabled?(float)RadarSweep.Head(Time.unscaledTime):0;
                float a=head-extent*i/steps,b=head-extent*(i+1)/steps;
                float alphaA=SweepEnabled?Mathf.Pow(1-i/(float)steps,0.65f):1;
                float alphaB=SweepEnabled?Mathf.Pow(1-(i+1)/(float)steps,0.65f):1;
                Vector2 p=new Vector2(Mathf.Sin(a),Mathf.Cos(a))*0.5f;
                Vector2 q=new Vector2(Mathf.Sin(b),Mathf.Cos(b))*0.5f;
                int n=mesh.currentVertCount;
                // Each sector owns its centre: a shared opaque centre leaked
                // a faint disc into the already-faded half of the radar.
                mesh.AddVert(centre,new Color(1,1,1,(alphaA+alphaB)*0.5f*Opacity),Vector2.one*0.5f);
                mesh.AddVert(centre+Vector2.Scale(p*0.78f,rect.size),new Color(1,1,1,alphaA*Opacity),p*0.78f+Vector2.one*0.5f);
                mesh.AddVert(centre+Vector2.Scale(q*0.78f,rect.size),new Color(1,1,1,alphaB*Opacity),q*0.78f+Vector2.one*0.5f);
                mesh.AddVert(centre+Vector2.Scale(p,rect.size),Color.clear,p+Vector2.one*0.5f);
                mesh.AddVert(centre+Vector2.Scale(q,rect.size),Color.clear,q+Vector2.one*0.5f);
                mesh.AddTriangle(n,n+1,n+2);
                mesh.AddTriangle(n+1,n+3,n+4);
                mesh.AddTriangle(n+1,n+4,n+2);
            }
        }
    }
}

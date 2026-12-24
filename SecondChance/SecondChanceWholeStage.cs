using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BepInEx.Configuration;
using RoR2;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace SecondChance
{
    // Whole-stage X-ray view (v0.7.204): a key opens a large tilted model of
    // the entire stage that turns with the survivor's aim. Whatever stands
    // between the camera and the survivor, and everything high overhead, is cut
    // away and stays as a faint ghost.
    // The cut needs no shader of its own. The height ramp's alpha falls with
    // height above the survivor and the material's cutout drops what lies over
    // the cap. The picture is drawn in slabs of depth, far to near, each with
    // its own cap: low right in front of the survivor, higher further forward.
    public sealed partial class SecondChancePlugin
    {
        private ConfigEntry<KeyCode> _wholeStageKey;
        private const float WholePitch = 40f, WholeCapRange = 40f, WholeGhost = 0.28f;
        private const int WholeWidth = 1200, WholeHeight = 900;
        private const float WholePanelWidth = 960f, WholePanelHeight = 720f;
        // Metres in front of the survivor where a slab starts, and its cap. A
        // cap never exceeds start * sin(pitch), so it cannot hide the survivor.
        private static readonly (float Start, float Cap)[] WholeSlabs = { (48f, 30f), (20f, 12f), (0f, 3f) };
        private const float WholeCapBehind = 30f;

        internal bool WholeStageOpen;
        private float _wholeTestYaw = float.NaN; // auto-check only
        private GameObject _wholeRoot, _wholePanel;
        private bool _wholeStageFog;
        private Camera _wholeCamera;
        private RenderTexture _wholeCut, _wholeFull;
        private bool _wholeCuts, _wholeWaitTold;
        private Material _wholeMaterial; private Texture2D _wholeRamp;
        private RectTransform _wholeArrow, _wholeBeam;
        private readonly List<Mesh> _wholeMeshes = new List<Mesh>();
        private WholeStageModel _wholeModel; private Task<WholeStageModel> _wholeTask; private ModelMap _wholeSource;
        private int _wholeUploaded; private volatile int _wholeBuildId;
        private System.Diagnostics.Stopwatch _wholeWatch; private double _wholeReadyMs, _wholeWorstMs;

        private void BindWholeStageConfig()
        {
            _wholeStageKey = Config.Bind("Minimap", "WholeStageKey", KeyCode.M,
                "Open or close the whole-stage view: a 3D model of the entire stage that turns with you.");
        }
        internal void ToggleWholeStage()
        {
            WholeStageOpen = !WholeStageOpen;
            if (WholeStageOpen && !ModelMapActive)
            {
                WholeStageOpen = false;
                Chat.AddMessage("[Second Chance] No whole-stage model for this stage.");
            }
        }
        private bool WholeReady => _wholeModel != null && _wholeUploaded >= _wholeModel.Chunks.Count;

        // Called every LateUpdate; body is null when nobody is alive to follow.
        private void UpdateWholeStage(CharacterBody body)
        {
            if (_wholeSource != null && _wholeSource != _modelMap) ClearWholeStage();
            bool wanted = WholeStageOpen && body && ModelMapActive && _modelRampMaterial;
            if (wanted && _wholeSource == null) StartWholeStage();
            if (_wholeTask != null || _wholeModel != null && !WholeReady) LoadWholeStage();
            if (wanted && !WholeReady && !_wholeWaitTold && _wholeWatch.Elapsed.TotalSeconds > 0.7)
            {
                _wholeWaitTold = true; Chat.AddMessage("[Second Chance] Preparing the whole-stage view...");
            }
            bool show = wanted && WholeReady && _cachedMinimapHud && _cachedMinimapHud.mainContainer;
            if (show) { MakeWholeCamera(); MakeWholePanel(); }
            if (_wholePanel && _wholePanel.activeSelf != show) _wholePanel.SetActive(show);
            if (!show) return;
            RenderWholeStage(body);
        }

        private void StartWholeStage()
        {
            var map = _wholeSource = _modelMap;
            float[] nodes = null;
            var graph = SceneInfo.instance ? SceneInfo.instance.groundNodes : null;
            if (graph)
            {
                var all = new List<float>();
                for (int i = 0; i < graph.GetNodeCount(); i++)
                    if (graph.GetNodePosition(new RoR2.Navigation.NodeGraph.NodeIndex { nodeIndex = i }, out Vector3 p)) { all.Add(p.x); all.Add(p.y); all.Add(p.z); }
                nodes = all.ToArray();
            }
            int id = ++_wholeBuildId, workers = ModelWorkerCount;
            _wholeWatch = System.Diagnostics.Stopwatch.StartNew(); _wholeWorstMs = 0; _wholeWaitTold = false;
            _wholeTask = Task.Run(() => WholeStageModel.Build(map, nodes, workers, () => id != _wholeBuildId));
        }
        private void LoadWholeStage()
        {
            if (_wholeTask != null)
            {
                if (!_wholeTask.IsCompleted) return;
                var task = _wholeTask; _wholeTask = null;
                if (task.IsFaulted || task.Result == null)
                {
                    Logger.LogWarning("[MINIMAP] Whole-stage view failed: " + (task.Exception != null ? task.Exception.GetBaseException().ToString() : "stopped"));
                    WholeStageOpen = false; return;
                }
                _wholeModel = task.Result; _wholeUploaded = 0;
                _wholeRoot = new GameObject("SecondChanceWholeStage");
                _wholeRoot.transform.SetParent(_minimapSceneRoot.transform, false);
                _wholeRoot.transform.position = _minimapSceneRoot.transform.position + new Vector3(-2000f, 0f, 0f);
                _wholeRoot.transform.localScale = Vector3.one * MinimapWorldScale;
                MakeWholeMaterial();
            }
            // One piece per frame, so opening the view never stalls the game.
            var chunk = _wholeModel.Chunks[_wholeUploaded];
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int n = chunk.Position.Length / 3; var vertices = new ModelVertex[n];
            var middle = new Vector3(_wholeModel.CentreX, _wholeModel.CentreY, _wholeModel.CentreZ);
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            for (int i = 0; i < n; i++)
            {
                int o = i * 3; var p = new Vector3(chunk.Position[o], chunk.Position[o + 1], chunk.Position[o + 2]);
                vertices[i] = new ModelVertex { Position = p - middle, Normal = new Vector3(chunk.Normal[o], chunk.Normal[o + 1], chunk.Normal[o + 2]), UV = new Vector2(p.y / MapElevation.RampSpan, chunk.Edge[i]) };
                min = Vector3.Min(min, p - middle); max = Vector3.Max(max, p - middle);
            }
            var mesh = new Mesh { name = "SecondChanceWholeStage" + _wholeUploaded };
            mesh.SetVertexBufferParams(n, ModelVertexLayout); mesh.SetVertexBufferData(vertices, 0, 0, n, 0, RunFlags);
            mesh.SetIndexBufferParams(chunk.Index.Length, IndexFormat.UInt32); mesh.SetIndexBufferData(chunk.Index, 0, 0, chunk.Index.Length, RunFlags);
            mesh.subMeshCount = 1; mesh.SetSubMesh(0, new SubMeshDescriptor(0, chunk.Index.Length), RunFlags);
            mesh.bounds = new Bounds((min + max) * 0.5f, max - min);
            mesh.UploadMeshData(true);
            _wholeMeshes.Add(mesh);
            var go = new GameObject("Piece" + _wholeUploaded) { layer = _minimapSceneRoot.layer };
            go.transform.SetParent(_wholeRoot.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _wholeMaterial; renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            _wholeModel.Chunks[_wholeUploaded] = null; _wholeUploaded++;
            _wholeWorstMs = Math.Max(_wholeWorstMs, watch.Elapsed.TotalMilliseconds);
            if (WholeReady) { _wholeReadyMs = _wholeWatch.Elapsed.TotalMilliseconds; Logger.LogInfo("[MINIMAP] " + WholeStageReport()); }
        }

        private void MakeWholeMaterial()
        {
            if (!_wholeRamp)
            {
                // Across: height. Up: distance from walkable ground, where the
                // stage ends in a smooth outline instead of torn triangles.
                const int width = 1024, rows = 64;
                _wholeRamp = new Texture2D(width, rows, TextureFormat.RGBA32, false) { name = "SecondChanceWholeRamp", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                var pixels = new Color[width * rows];
                for (int i = 0; i < width; i++)
                {
                    float y = ((i + 0.5f) / width - 0.5f) * MapElevation.RampSpan; var c = MapElevation.Ramp(y);
                    float over = Mathf.Clamp(1f - y / WholeCapRange, 0.1f, 1f); // never 0: only the outline cuts the full picture
                    for (int row = 0; row < rows; row++) pixels[row * width + i] = new Color(c.R, c.G, c.B, row < rows / 2 ? over : 0f);
                }
                _wholeRamp.SetPixels(pixels); _wholeRamp.Apply(false, true);
            }
            if (!_wholeMaterial)
            {
                // The game's terrain shader ignores its cutout switch on this
                // kind of camera. This stock one cuts, and lights the model the
                // same (both measured in game, v0.7.206).
                const string name = "Legacy Shaders/Transparent/Cutout/Diffuse";
                var shader = Shader.Find(name);
                if (!shader) foreach (var q in Resources.FindObjectsOfTypeAll<Shader>()) if (q.name == name) { shader = q; break; }
                _wholeCuts = shader;
                if (!shader) Logger.LogWarning("[MINIMAP] Whole-stage view: no cutting shader, showing the stage whole.");
                _wholeMaterial = new Material(shader ? shader : _modelRampMaterial.shader) { name = "SecondChanceWholeStage", hideFlags = HideFlags.DontUnloadUnusedAsset };
                if (!shader) _wholeMaterial.CopyPropertiesFromMaterial(_modelRampMaterial);
            }
            _wholeMaterial.color = Color.white; _wholeMaterial.SetTexture("_MainTex", _wholeRamp);
            _wholeMaterial.renderQueue = (int)RenderQueue.Geometry;
        }
        private void MakeWholeCamera()
        {
            if (_wholeCamera) return;
            RenderTexture Target(string name)
            {
                var d = _minimapTexture.descriptor; d.width = WholeWidth; d.height = WholeHeight; d.msaaSamples = 2;
                // The ramp keeps the cut height in alpha; the panel must not
                // read that as see-through, or high ground turns grey (v0.7.209).
                if (SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RGB111110Float)) d.colorFormat = RenderTextureFormat.RGB111110Float;
                var t = new RenderTexture(d) { name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                t.Create(); return t;
            }
            _wholeCut = Target("SecondChanceWholeCut"); _wholeFull = Target("SecondChanceWholeFull");
            var go = new GameObject("SecondChanceWholeCamera"); go.transform.SetParent(_minimapSceneRoot.transform, false);
            _wholeCamera = go.AddComponent<Camera>(); _wholeCamera.CopyFrom(_minimapCamera);
            _wholeCamera.enabled = false; _wholeCamera.orthographic = true; _wholeCamera.useOcclusionCulling = false;
            _wholeCamera.backgroundColor = new Color(0.045f, 0.05f, 0.06f, 1f);
        }
        private void MakeWholePanel()
        {
            if (_wholePanel) return;
            _wholePanel = new GameObject("SecondChanceWholeStagePanel", typeof(RectTransform));
            var panel = _wholePanel.GetComponent<RectTransform>(); panel.SetParent(_cachedMinimapHud.mainContainer.transform, false);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f); panel.anchoredPosition = Vector2.zero;
            panel.sizeDelta = new Vector2(WholePanelWidth, WholePanelHeight);
            RectTransform Layer(string name, Texture texture, Color colour, float grow)
            {
                var go = new GameObject(name, typeof(RectTransform), typeof(RawImage)); var r = go.GetComponent<RectTransform>(); r.SetParent(panel, false);
                r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = Vector2.one * -grow; r.offsetMax = Vector2.one * grow;
                var image = go.GetComponent<RawImage>(); image.texture = texture; image.color = colour; image.raycastTarget = false; return r;
            }
            Layer("Edge", null, new Color(0.75f, 0.85f, 0.85f, 0.45f), 2f);
            Layer("Cut", _wholeCut, Color.white, 0f);
            Layer("Ghost", _wholeFull, new Color(1f, 1f, 1f, WholeGhost), 0f);
            _wholeBeam = Layer("Beam", null, new Color(1f, 1f, 1f, 0.75f), 0f);
            _wholeBeam.anchorMin = _wholeBeam.anchorMax = new Vector2(0.5f, 0.5f); _wholeBeam.pivot = new Vector2(0.5f, 0f); _wholeBeam.sizeDelta = new Vector2(2.5f, 90f);
            var arrow = new GameObject("Survivor", typeof(RectTransform), typeof(MinimapPlayerArrow));
            _wholeArrow = arrow.GetComponent<RectTransform>(); _wholeArrow.SetParent(panel, false);
            _wholeArrow.anchorMin = _wholeArrow.anchorMax = new Vector2(0.5f, 0.5f); _wholeArrow.sizeDelta = new Vector2(40f, 40f);
            arrow.GetComponent<MinimapPlayerArrow>().raycastTarget = false;
        }

        private void RenderWholeStage(CharacterBody body)
        {
            Vector3 aim = body.inputBank ? body.inputBank.aimDirection : body.transform.forward; aim.y = 0f;
            if (!float.IsNaN(_wholeTestYaw)) aim = Quaternion.Euler(0f, _wholeTestYaw, 0f) * Vector3.forward;
            var root = _wholeRoot.transform.position; var t = _wholeCamera.transform;
            if (aim.sqrMagnitude > 1e-6f) t.rotation = Quaternion.Euler(WholePitch, Mathf.Atan2(aim.x, aim.z) * Mathf.Rad2Deg, 0f);
            var area = _wholeModel.AreaAt(body.footPosition.x, body.footPosition.z);
            var middle = root + new Vector3(area.X - _wholeModel.CentreX, area.Y - _wholeModel.CentreY, area.Z - _wholeModel.CentreZ) * MinimapWorldScale;
            t.position = middle - t.forward * 100f;
            float sin = Mathf.Sin(WholePitch * Mathf.Deg2Rad), cos = Mathf.Cos(WholePitch * Mathf.Deg2Rad), aspect = WholeWidth / (float)WholeHeight;
            // The walkable stage fits the picture at every angle.
            float Fit(float across, float up) => Mathf.Max(across / aspect, across * sin + up * cos) * 1.08f;
            float half = Fit(area.Radius, area.HalfHeight);
            // So does the survivor on ground far from the rest, but not one falling out of the world.
            var away = body.footPosition - new Vector3(area.X, area.Y, area.Z);
            half = Mathf.Max(half, Mathf.Min(half * 2f, Fit(new Vector2(away.x, away.z).magnitude, Mathf.Abs(away.y))));
            _wholeCamera.aspect = aspect; _wholeCamera.orthographicSize = half * MinimapWorldScale;
            var player = root + (body.footPosition - new Vector3(_wholeModel.CentreX, _wholeModel.CentreY, _wholeModel.CentreZ)) * MinimapWorldScale;
            float depth = Vector3.Dot(player - t.position, t.forward);
            _wholeMaterial.SetTextureOffset("_MainTex", _modelRampMaterial.GetTextureOffset("_MainTex"));

            void Draw(RenderTexture target, bool clear, float near, float far, float cap)
            {
                near = Mathf.Max(0.05f, near); if (far <= near) return;
                _wholeCamera.targetTexture = target; _wholeCamera.clearFlags = clear ? CameraClearFlags.SolidColor : CameraClearFlags.Depth;
                _wholeCamera.nearClipPlane = near; _wholeCamera.farClipPlane = far;
                _wholeMaterial.SetFloat("_Cutoff", float.IsPositiveInfinity(cap) ? 0.05f : 1f - cap / WholeCapRange);
                _wholeCamera.Render();
            }
            // The stage's mist is meant for the stage itself: the cutting shader
            // would draw it over the model as a grey sheet (v0.7.210).
            bool fog = _wholeStageFog = RenderSettings.fog; RenderSettings.fog = false;
            try
            {
            Draw(_wholeFull, true, 0.05f, 200f, float.PositiveInfinity);
            const float seam = 0.02f;
            Draw(_wholeCut, true, depth - seam, 200f, WholeCapBehind);
            for (int i = WholeSlabs.Length - 1; i >= 0; i--)
                Draw(_wholeCut, false, i == 0 ? 0.05f : depth - WholeSlabs[i - 1].Start * MinimapWorldScale - seam, depth - WholeSlabs[i].Start * MinimapWorldScale, WholeSlabs[i].Cap);
            }
            finally { RenderSettings.fog = fog; }

            Vector3 offset = player - middle; float unit = WholePanelHeight * 0.5f / _wholeCamera.orthographicSize;
            var at = new Vector2(Vector3.Dot(offset, t.right), Vector3.Dot(offset, t.up)) * unit;
            at.x = Mathf.Clamp(at.x, -WholePanelWidth * 0.5f + 20f, WholePanelWidth * 0.5f - 20f); at.y = Mathf.Clamp(at.y, -WholePanelHeight * 0.5f + 20f, WholePanelHeight * 0.5f - 20f);
            _wholeArrow.anchoredPosition = at; _wholeBeam.anchoredPosition = at + new Vector2(0f, 18f);
        }

        // Auto-check: both pictures as the camera drew them, without the panel.
        private void DumpWholeStage(string path)
        {
            foreach (var (name, source) in new[] { ("cut", _wholeCut), ("full", _wholeFull) })
            {
                if (!source) continue;
                var old = RenderTexture.active; RenderTexture.active = source;
                var shot = new Texture2D(source.width, source.height, TextureFormat.RGB24, false); shot.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0); shot.Apply();
                RenderTexture.active = old; System.IO.File.WriteAllBytes(path + "-" + name + ".png", shot.EncodeToPNG()); Destroy(shot);
            }
        }
        internal string WholeFogReport() => "whole stage: stage fog " + (_wholeStageFog ? "on" : "off") + " " + RenderSettings.fogMode + " " + RenderSettings.fogColor + ", after drawing " + (RenderSettings.fog ? "on" : "off");
        internal string WholeStageReport() => _wholeModel == null ? "whole stage: not built" :
            "whole stage: " + _wholeModel.SourceTriangles + " triangles -> " + _wholeModel.Triangles + " (" + _wholeModel.SceneryTriangles + " scenery left out, corners merged at " + _wholeModel.MergedAt.ToString("F1") + "m), " + _wholeMeshes.Count + " pieces, radius " + _wholeModel.Radius.ToString("F0") +
            "m, ready in " + _wholeReadyMs.ToString("F0") + "ms, worst upload " + _wholeWorstMs.ToString("F1") + "ms, cuts " + (_wholeCuts ? "yes" : "NO");

        private void ClearWholeStage()
        {
            _wholeBuildId++; _wholeTask = null; _wholeModel = null; _wholeSource = null; _wholeUploaded = 0;
            foreach (var mesh in _wholeMeshes) if (mesh) Destroy(mesh);
            _wholeMeshes.Clear();
            if (_wholeRoot) Destroy(_wholeRoot);
            _wholeRoot = null;
            if (_wholePanel) _wholePanel.SetActive(false);
        }
        private void DestroyWholeStage()
        {
            ClearWholeStage();
            if (_wholePanel) Destroy(_wholePanel);
            if (_wholeCamera) { _wholeCamera.targetTexture = null; Destroy(_wholeCamera.gameObject); }
            foreach (var t in new[] { _wholeCut, _wholeFull }) if (t) { t.Release(); Destroy(t); }
            if (_wholeMaterial) Destroy(_wholeMaterial);
            if (_wholeRamp) Destroy(_wholeRamp);
        }
    }
}

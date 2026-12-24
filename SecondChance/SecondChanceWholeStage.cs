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
    // The whole stage as one model, drawn from any eye into a texture. It is
    // what the thrown hologram (SecondChanceHologram) and the minimap show.
    // Whatever stands between the eye and the survivor, and everything high
    // overhead, is cut away and stays as a faint ghost.
    // The cut needs no shader of its own. The height ramp's alpha falls with
    // height above the survivor and the material's cutout drops what lies over
    // the cap. The picture is drawn in slabs of depth, far to near, each with
    // its own cap: low right in front of the survivor, higher further forward.
    public sealed partial class SecondChancePlugin
    {
        private ConfigEntry<KeyCode> _wholeStageKey;
        private const float WholeCapRange = 40f, WholeAlphaDrop = 0.4f;
        private const int WholeSize = 1024; private const float WholeShade = 0.74f; // ground a shade darker, so icons, lines and you stand out
        // Metres in front of the survivor where a slab starts, and its cap. A
        // cap never exceeds start * sin(pitch), so it cannot hide the survivor.
        private static readonly (float Start, float Cap)[] WholeSlabs = { (48f, 30f), (20f, 12f), (0f, 3f) };
        private const float WholeCapBehind = 30f;

        internal bool WholeStageOpen => HologramOut;
        private GameObject _wholeRoot, _wholePanel;
        private bool _wholeStageFog;
        private Camera _wholeCamera;
        private RenderTexture _wholeCut, _wholeFull;
        private bool _wholeCuts, _wholeWaitTold;
        private Material _wholeMaterial; private Texture2D _wholeRamp;
        private readonly List<Mesh> _wholeMeshes = new List<Mesh>();
        private WholeStageModel _wholeModel; private Task<WholeStageModel> _wholeTask; private ModelMap _wholeSource;
        private int _wholeUploaded; private volatile int _wholeBuildId;
        private System.Diagnostics.Stopwatch _wholeWatch; private double _wholeReadyMs, _wholeWorstMs;

        private void BindWholeStageConfig()
        {
            _wholeStageKey = Config.Bind("Minimap", "WholeStageKey", KeyCode.M,
                "Throw the whole-stage map: a hologram table with the entire stage on it. Press again to put it out.");
            BindHologramConfig(); BindFloatingMapConfig();
        }
        internal void ToggleWholeStage()
        {
            if (HologramOut) { PutOutHologram(HoloQuit); return; }
            if (!ModelMapActive || _wholeFailed) { Chat.AddMessage("[Second Chance] No whole-stage model for this stage."); return; }
            var user = LocalUserManager.GetFirstLocalUser();
            if (user != null) ThrowHologram(user.cachedBody);
        }
        private bool _wholeFailed;
        private bool WholeReady => _wholeModel != null && _wholeUploaded >= _wholeModel.Chunks.Count;

        // Called every LateUpdate; body is null when nobody is alive to follow.
        private void UpdateWholeStage(CharacterBody body)
        {
            if (_wholeSource != null && _wholeSource != _modelMap) ClearWholeStage(body && _modelMap != null);
            // Made ready as soon as the stage's model is there: the minimap shows it too.
            if (_wholeSource == null && body && ModelMapActive && _modelRampMaterial && (_layoutTask == null || _layoutRoofs)) StartWholeStage(); // once this visit's layout is settled; its roofs do not matter here (v0.7.304)
            if (_wholeTask != null || _wholeModel != null && !WholeReady) LoadWholeStage();
            if (_holoState == HoloState.Waiting && !WholeReady && !_wholeWaitTold)
            {
                _wholeWaitTold = true; Chat.AddMessage("[Second Chance] Preparing the whole-stage map...");
            }
            if (_wholePanel && _wholePanel.activeSelf == _holoTestHidden && _holoState == HoloState.Open) { if (_holoTestHidden) { _wholePanel.SetActive(false); return; } _wholePanel.SetActive(true); }
            if (_holoTestHidden) return;
            UpdateHologram(body);
        }

        // The game compiles a method the first time it runs: the first press of
        // M compiled the whole hologram in one frame. Done ahead of time while
        // the game starts, on a thread that gives way (v0.7.281).
        private void PrepareCode()
        {
            const System.Reflection.BindingFlags own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
            Task.Run(() => WholeStageModel.Quietly(() =>
            {
                var watch = System.Diagnostics.Stopwatch.StartNew(); int done = 0, not = 0; var types = new List<Type> { typeof(SecondChancePlugin) };
                types.AddRange(typeof(SecondChancePlugin).GetNestedTypes(own)); types.AddRange(new[] { typeof(ModelMap), typeof(WholeStageModel), typeof(HologramLight), typeof(MapElevation) });
                foreach (var type in types)
                {
                    // Compiling runs a class's static setup, which may need the main thread.
                    if (type.ContainsGenericParameters || type != typeof(SecondChancePlugin) && type.TypeInitializer != null) continue;
                    foreach (var method in type.GetMethods(own)) if (!method.IsAbstract && !method.ContainsGenericParameters) try { method.MethodHandle.GetFunctionPointer(); done++; } catch (Exception) { not++; }
                }
                Logger.LogInfo("[MINIMAP] Code ready: " + done + " methods, " + not + " not, " + watch.ElapsedMilliseconds + "ms");
            }));
        }
        private bool _holoTestHidden; // auto-check only: the open map neither drawn nor updated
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
        private ModelVertex[] _wholeVertices = new ModelVertex[0]; private int[] _wholeIndex = new int[0]; // shared by all pieces
        private void LoadWholeStage()
        {
            if (_wholeTask != null)
            {
                if (!_wholeTask.IsCompleted) return;
                var task = _wholeTask; _wholeTask = null;
                if (task.IsFaulted || task.Result == null)
                {
                    Logger.LogWarning("[MINIMAP] Whole-stage view failed: " + (task.Exception != null ? task.Exception.GetBaseException().ToString() : "stopped"));
                    _wholeFailed = true; DropHologram(); return;
                }
                _wholeModel = task.Result; _wholeUploaded = 0;
                _wholeRoot = new GameObject("SecondChanceWholeStage");
                _wholeRoot.transform.SetParent(_minimapSceneRoot.transform, false);
                _wholeRoot.transform.position = _minimapSceneRoot.transform.position + new Vector3(-2000f, 0f, 0f);
                _wholeRoot.transform.localScale = new Vector3(MinimapWorldScale, MapElevation.VerticalScale * HoloTall, MinimapWorldScale);
                MakeWholeMaterial();
            }
            // One piece per frame, so opening the view never stalls the game.
            var chunk = _wholeModel.Chunks[_wholeUploaded];
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int n = chunk.Position.Length / 3, lines = chunk.Line != null ? chunk.Line.Length / 4 : 0; if (_wholeVertices.Length < n + lines) _wholeVertices = new ModelVertex[(n + lines) * 5 / 4]; var vertices = _wholeVertices;
            var middle = new Vector3(_wholeModel.CentreX, _wholeModel.CentreY, _wholeModel.CentreZ);
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            for (int i = 0; i < n; i++)
            {
                int o = i * 3; var p = new Vector3(chunk.Position[o], chunk.Position[o + 1], chunk.Position[o + 2]);
                vertices[i] = new ModelVertex { Position = p - middle, Normal = new Vector3(chunk.Normal[o], chunk.Normal[o + 1], chunk.Normal[o + 2]), UV = new Vector2(p.y / MapElevation.RampSpan, chunk.Edge[i]) };
                min = Vector3.Min(min, p - middle); max = Vector3.Max(max, p - middle);
            }
            int many = chunk.Index.Length + lines; if (_wholeIndex.Length < many) _wholeIndex = new int[many * 5 / 4]; var index = _wholeIndex; Array.Copy(chunk.Index, index, chunk.Index.Length);
            for (int i = 0; i < lines; i++)
            {
                int o = i * 4; vertices[n + i] = new ModelVertex { Position = new Vector3(chunk.Line[o], chunk.Line[o + 1], chunk.Line[o + 2]) - middle, Normal = Vector3.up, UV = new Vector2(chunk.Line[o + 1] / MapElevation.RampSpan, chunk.Line[o + 3]) };
                index[chunk.Index.Length + i] = n + i;
            }
            var mesh = new Mesh { name = "SecondChanceWholeStage" + _wholeUploaded };
            mesh.SetVertexBufferParams(n + lines, ModelVertexLayout); mesh.SetVertexBufferData(vertices, 0, 0, n + lines, 0, RunFlags);
            mesh.SetIndexBufferParams(many, IndexFormat.UInt32); mesh.SetIndexBufferData(index, 0, 0, many, RunFlags);
            mesh.subMeshCount = 2; mesh.SetSubMesh(0, new SubMeshDescriptor(0, chunk.Index.Length), RunFlags); mesh.SetSubMesh(1, new SubMeshDescriptor(chunk.Index.Length, lines, MeshTopology.Lines), RunFlags);
            mesh.bounds = new Bounds((min + max) * 0.5f, max - min);
            mesh.UploadMeshData(true);
            _wholeMeshes.Add(mesh);
            var go = new GameObject("Piece" + _wholeUploaded) { layer = _minimapSceneRoot.layer };
            go.transform.SetParent(_wholeRoot.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] { _wholeMaterial, _wholeLineMaterial }; renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            _wholeModel.Chunks[_wholeUploaded] = null; _wholeUploaded++;
            _wholeWorstMs = Math.Max(_wholeWorstMs, watch.Elapsed.TotalMilliseconds);
            if (WholeReady) { _wholeReadyMs = _wholeWatch.Elapsed.TotalMilliseconds; Logger.LogInfo("[MINIMAP] " + WholeStageReport()); }
        }

        // The height colours, with the dark ends lifted so they glow on the table.
        private static Color HoloRamp(float y)
        {
            var c = MapElevation.Ramp(y); float value = Mathf.Max(c.R, Mathf.Max(c.G, c.B)), lift = (0.5f + 0.5f * value) / value;
            // Pure blue glared: lifted colours lean to a softer steel blue.
            return Color.Lerp(new Color(c.R * lift, c.G * lift, c.B * lift), new Color(0.34f, 0.52f, 0.74f), 0.55f * (1f - value));
        }
        // Height lines: the same cutting material, in the ground's colour made light.
        private Material _wholeLineMaterial; private Texture2D _wholeLineRamp;
        private void MakeWholeMaterial()
        {
            if (!_wholeRamp)
            {
                // Across: height. Up: distance from walkable ground, where the
                // stage ends in a smooth outline instead of torn triangles.
                const int width = 1024, rows = 64;
                _wholeRamp = new Texture2D(width, rows, TextureFormat.RGBA32, false) { name = "SecondChanceWholeRamp", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                _wholeLineRamp = new Texture2D(width, rows, TextureFormat.RGBA32, false) { name = "SecondChanceWholeLineRamp", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                var pixels = new Color[width * rows]; var light = new Color[width * rows];
                for (int i = 0; i < width; i++)
                {
                    float y = ((i + 0.5f) / width - 0.5f) * MapElevation.RampSpan; var c = HoloRamp(y);
                    float over = 1f - WholeAlphaDrop * Mathf.Clamp(y / WholeCapRange, 0f, 1.2f); // only the outline cuts the full picture
                    for (int row = 0; row < rows; row++) { float a = row < rows / 2 ? over : 0f; pixels[row * width + i] = new Color(c.r * WholeShade, c.g * WholeShade, c.b * WholeShade, a); var bright = Color.Lerp(c, Color.white, 0.45f); bright.a = a; light[row * width + i] = bright; }
                }
                _wholeRamp.SetPixels(pixels); _wholeRamp.Apply(false, true); _wholeLineRamp.SetPixels(light); _wholeLineRamp.Apply(false, true);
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
            if (!_wholeLineMaterial) _wholeLineMaterial = new Material(_wholeMaterial) { name = "SecondChanceWholeLines", hideFlags = HideFlags.DontUnloadUnusedAsset };
            _wholeLineMaterial.SetTexture("_MainTex", _wholeLineRamp); _wholeLineMaterial.renderQueue = (int)RenderQueue.Geometry + 1;
        }
        private void MakeWholeCamera()
        {
            if (_wholeCamera) return;
            _wholeCut = WholeTarget("SecondChanceWholeCut", WholeSize); _wholeFull = WholeTarget("SecondChanceWholeFull", WholeSize);
            var go = new GameObject("SecondChanceWholeCamera"); go.transform.SetParent(_minimapSceneRoot.transform, false);
            _wholeCamera = go.AddComponent<Camera>(); _wholeCamera.CopyFrom(_minimapCamera);
            // The floating minimap sets its own; copied, they hid the whole stage (v0.7.225-239).
            _wholeCamera.ResetProjectionMatrix(); _wholeCamera.ResetCullingMatrix(); _wholeCamera.ResetWorldToCameraMatrix();
            _wholeCamera.enabled = false; _wholeCamera.useOcclusionCulling = false; _wholeCamera.renderingPath = RenderingPath.Forward;
        }
        private RenderTexture WholeTarget(string name, int size)
        {
            var d = _minimapTexture.descriptor; d.width = d.height = size; d.msaaSamples = 2;
            var t = new RenderTexture(d) { name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            t.Create(); return t;
        }

        // An eye on the model, and where the survivor stands in it.
        private struct WholePose
        {
            public Vector3 Position, Player; public Quaternion Rotation; public bool Perspective, Uncut, Ghost; public float Squeeze, Aspect, Fov, Half, Near, Far; public Color Back;
        }
        private Vector3 WholePoint(Vector3 world) => _wholeRoot.transform.position + Vector3.Scale(world - new Vector3(_wholeModel.CentreX, _wholeModel.CentreY, _wholeModel.CentreZ), _wholeRoot.transform.localScale);

        private void RenderWhole(WholePose pose, RenderTexture cut, RenderTexture full)
        {
            if (!_wholeMark)
            {
                _wholeMark = new Material(Shader.Find("Hidden/Internal-Colored")) { name = "SecondChanceMark", hideFlags = HideFlags.DontUnloadUnusedAsset };
                _wholeMark.SetInt("_SrcBlend", (int)BlendMode.One); _wholeMark.SetInt("_DstBlend", (int)BlendMode.One); _wholeMark.SetInt("_Cull", (int)CullMode.Off); _wholeMark.SetInt("_ZWrite", 0); _wholeMark.SetInt("_ZTest", (int)CompareFunction.Greater);
            }
            var cam = _wholeCamera; var t = cam.transform; t.SetPositionAndRotation(pose.Position, pose.Rotation);
            cam.orthographic = !pose.Perspective; cam.aspect = pose.Aspect; cam.backgroundColor = pose.Back;
            if (pose.Perspective) cam.fieldOfView = pose.Fov; else cam.orthographicSize = pose.Half;
            float depth = Vector3.Dot(pose.Player - t.position, t.forward);
            // Squeeze fits a tall stage into the colour range; the survivor's level stays teal.
            _wholeMaterial.SetTextureScale("_MainTex", new Vector2(pose.Squeeze, 1f));
            _wholeMaterial.SetTextureOffset("_MainTex", new Vector2(0.5f + pose.Squeeze * (_modelRampMaterial.GetTextureOffset("_MainTex").x - 0.5f), 0f));
            float bright = pose.Uncut ? 1.5f : 1f; _wholeMaterial.SetVector("_Color", new Vector4(bright, bright, bright, 1f)); // far overhead is dark rust: lifted to be seen
            _wholeLineMaterial.SetTextureScale("_MainTex", _wholeMaterial.GetTextureScale("_MainTex")); _wholeLineMaterial.SetTextureOffset("_MainTex", _wholeMaterial.GetTextureOffset("_MainTex")); _wholeLineMaterial.SetVector("_Color", _wholeMaterial.GetVector("_Color"));
            void Draw(RenderTexture target, bool clear, float near, float far, float cap)
            {
                near = Mathf.Max(pose.Near, near); far = Mathf.Min(pose.Far, far); bool empty = far <= near;
                if (empty && !clear) return;
                if (empty) far = near + 0.01f;
                cam.targetTexture = target; cam.clearFlags = clear ? CameraClearFlags.SolidColor : CameraClearFlags.Depth;
                cam.nearClipPlane = near; cam.farClipPlane = far;
                _wholeMaterial.SetFloat("_Cutoff", float.IsPositiveInfinity(cap) ? 0.05f : 1f - WholeAlphaDrop * cap * pose.Squeeze / WholeCapRange);
                _wholeLineMaterial.SetFloat("_Cutoff", _wholeMaterial.GetFloat("_Cutoff"));
                cam.Render();
                if (_wholeMark) MarkDrawn(target);
            }
            // The stage's mist is meant for the stage itself: the cutting shader
            // would draw it over the model as a grey sheet (v0.7.210).
            bool fog = _wholeStageFog = RenderSettings.fog; RenderSettings.fog = false;
            float shadows = QualitySettings.shadowDistance; QualitySettings.shadowDistance = 0f; // nothing here casts any
            try
            {
                if (pose.Ghost) Draw(full, true, pose.Near, pose.Far, float.PositiveInfinity);
                if (pose.Uncut) Draw(cut, true, pose.Near, pose.Far, float.PositiveInfinity);
                else
                {
                    const float seam = 0.02f;
                    Draw(cut, true, depth - seam, pose.Far, WholeCapBehind);
                    for (int i = WholeSlabs.Length - 1; i >= 0; i--)
                        Draw(cut, false, i == 0 ? pose.Near : depth - WholeSlabs[i - 1].Start * MinimapWorldScale - seam, depth - WholeSlabs[i].Start * MinimapWorldScale, WholeSlabs[i].Cap);
                }
            }
            finally { RenderSettings.fog = fog; QualitySettings.shadowDistance = shadows; }
        }
        private Light _holoRimLight;
        private Material _wholeMark;
        // The cutting shader leaves alpha at 0 (measured, v0.7.212). A sheet just
        // before the far end that only shows behind the model sets it to 1 there.
        private void MarkDrawn(RenderTexture target)
        {
            var old = RenderTexture.active; RenderTexture.active = target; GL.PushMatrix(); GL.LoadOrtho(); _wholeMark.SetPass(0);
            GL.Begin(GL.QUADS); GL.Color(new Color(0f, 0f, 0f, 1f)); const float z = -99.98f;
            GL.Vertex3(0f, 0f, z); GL.Vertex3(0f, 1f, z); GL.Vertex3(1f, 1f, z); GL.Vertex3(1f, 0f, z);
            GL.End(); GL.PopMatrix(); RenderTexture.active = old;
        }

        // Auto-check: how much of the M map's picture the stage fills.
        private float WholeDrawnShare()
        {
            if (!_wholeCut) return 0f;
            var old = RenderTexture.active; RenderTexture.active = _wholeCut; var shot = new Texture2D(_wholeCut.width, _wholeCut.height, TextureFormat.RGBA32, false);
            shot.ReadPixels(new Rect(0, 0, shot.width, shot.height), 0, 0); shot.Apply(); RenderTexture.active = old;
            var px = shot.GetPixels32(); Destroy(shot); int n = 0; foreach (var q in px) if (q.a > 128) n++;
            return n / (float)px.Length;
        }
        // Auto-check: both pictures as the camera drew them, without the panel.
        private void DumpWholeStage(string path)
        {
            foreach (var (name, source) in new[] { ("cut", _wholeCut), ("full", _wholeFull) })
            {
                if (!source) continue;
                var old = RenderTexture.active; RenderTexture.active = source;
                var shot = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false); shot.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0); shot.Apply();
                var px = shot.GetPixels32(); int[] hist = new int[9]; foreach (var q in px) if (q.r + q.g + q.b > 40) hist[q.a / 32]++;
                AutoLog(name + " format " + source.format + " drawn pixels by alpha/32: " + string.Join(" ", hist) + " corner " + px[0]);
                for (int i = 0; i < px.Length; i++) px[i].a = 255; shot.SetPixels32(px);
                RenderTexture.active = old; System.IO.File.WriteAllBytes(path + "-" + name + ".png", shot.EncodeToPNG()); Destroy(shot);
            }
        }
        internal string WholeFogReport() => "whole stage: stage fog " + (_wholeStageFog ? "on" : "off") + " " + RenderSettings.fogMode + " " + RenderSettings.fogColor + ", after drawing " + (RenderSettings.fog ? "on" : "off");
        internal string WholeStageReport() => _wholeModel == null ? "whole stage: not built" :
            "whole stage: " + _wholeModel.SourceTriangles + " triangles -> " + _wholeModel.Triangles + " (" + _wholeModel.SceneryTriangles + " scenery left out, corners merged at " + _wholeModel.MergedAt.ToString("F1") + "m), " + _wholeMeshes.Count + " pieces, radius " + _wholeModel.Radius.ToString("F0") +
            "m, ready in " + _wholeReadyMs.ToString("F0") + "ms (" + _wholeModel.Times + "), worst upload " + _wholeWorstMs.ToString("F1") + "ms, cuts " + (_wholeCuts ? "yes" : "NO");

        // keep: the same stage changed its layout under an open map. The table
        // stays and opens again with the new model; it used to vanish (v0.7.261).
        private void ClearWholeStage(bool keep = false)
        {
            if (!keep) DropHologram(); else if (_holoState == HoloState.Open) { SetHolo(HoloState.Waiting); _holoWhy = "waiting for a new layout"; }
            _wholeFailed = false;
            _wholeBuildId++; _wholeTask = null; _wholeModel = null; _wholeSource = null; _wholeUploaded = 0;
            foreach (var mesh in _wholeMeshes) if (mesh) Destroy(mesh);
            _wholeMeshes.Clear();
            if (_wholeRoot) Destroy(_wholeRoot);
            _wholeRoot = null;
        }
        private void DestroyWholeStage()
        {
            ClearWholeStage();
            if (_wholeCamera) { _wholeCamera.targetTexture = null; Destroy(_wholeCamera.gameObject); }
            foreach (var t in new[] { _wholeCut, _wholeFull }) if (t) { t.Release(); Destroy(t); }
            if (_wholeMaterial) Destroy(_wholeMaterial);
            foreach (var o in new UnityEngine.Object[] { _wholeRamp, _wholeLineRamp, _wholeLineMaterial, _wholeMark, _holoSoft }) if (o) Destroy(o);
        }
    }
}

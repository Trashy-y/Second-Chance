using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using BepInEx.Configuration;
using RoR2;
using UnityEngine;
using UnityEngine.Rendering;
using Path = System.IO.Path;

namespace SecondChance
{
    // Stage model map (v0.7.151): when the high quality model scan has saved
    // a model of this stage (BepInEx/cache/SecondChance/Models/<scene>.scmodel),
    // the minimap draws that model in 3D instead of building its map from the
    // live collider scan. The model is prepared on a worker thread (ModelMap),
    // then drawn in 48m pages over the discovered cells only (the fog of war
    // is unchanged), coloured by height relative to the survivor with the
    // map's own band materials, and with roofs above them cut away (canopies,
    // cave roofs). v0.7.155: pages are built on a worker thread, vertices are
    // grid-snapped (no stripes), only roofs are cut (no hollow hills) and the
    // fog edge is cut at 45 degrees.
    // Until the model is ready, or on a stage without one, the Grid map runs.
    public sealed partial class SecondChancePlugin
    {
        private ConfigEntry<bool> _minimapStageModels;
        private ConfigEntry<float> _minimapModelCutAbove, _minimapModelFlattenAbove;
        private float ModelFlattenAbove => _minimapModelFlattenAbove != null ? _minimapModelFlattenAbove.Value : 40f;
        private ModelMap _modelMap;
        private string _modelMapScene;
        private Task<ModelMap> _modelMapLoad;
        private string _modelMapLoadScene;
        private System.Diagnostics.Stopwatch _modelMapLoadWatch;
        private string _modelMapStatus = "none";
        private GameObject _modelMapRoot;
        private bool _modelMapShown;
        private sealed class ModelMapPage
        {
            public GameObject Object; public Mesh Mesh; public MeshRenderer Renderer, Fill; public MeshFilter Shape, FillShape, PitShape;
            public long Mask = -1; public int Triangles;
            public int[] SlabValue = new int[0], SlabFirst = new int[0];
            public bool[] SlabRoof = new bool[0], SlabPit = new bool[0], SlabCap = new bool[0];
            public float AppliedY = float.NaN, AppliedCut = float.NaN, BuiltTop = float.NaN, RawMaxY, RawMinY, AppliedFlat = float.NaN, AppliedBelow, AppliedAbove; public bool AnyBehind;
            public int Pz;
            public bool HasPits;
            // Pits and caps live in a child mesh pushed away from the camera
            // each frame (v0.7.188): baked into the page, every small turn of
            // the map rebuilt every page with pits (Sulfur Pools while walking).
            public GameObject PitObject; public Mesh PitMesh; public MeshRenderer PitRenderer; public int PitStart;
            public bool GroundShown, PitsShown;
            public Mesh LineMesh; public MeshRenderer LineRenderer;
        }
        private readonly Dictionary<(int, int), ModelMapPage> _modelPages = new Dictionary<(int, int), ModelMapPage>();
        // One page is built at a time on a worker thread (ModelMap's scratch
        // is not shared between threads); the main thread only uploads it.
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct ModelVertex { public Vector3 Position, Normal; public Vector2 UV; }
        private static readonly VertexAttributeDescriptor[] ModelVertexLayout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
        };
        private sealed class ModelPageJob
        {
            public ModelMap Source; public int Px, Pz; public long Known; public float Top, Drop; public Vector3 Behind; public bool AnyBehind; public Task Task;
            public ModelVertex[] Vertices;
            public List<Vector3> Lines, LinesBetween; public LineVertex[] LineVertices; public int LineCount; public Bounds Pits;
        }
        private struct LineVertex { public Vector3 Position; public Color32 Tint; }
        // Pages are built several at a time (v0.7.198): one at a time took 4
        // to 5s to fill the map after a teleport on Sundered Grove.
        private sealed class ModelWorker
        {
            public ModelMap Source, Map; public ModelPageJob Job;
            public readonly ModelMap.Page Data = new ModelMap.Page();
            public ModelVertex[] Vertices = new ModelVertex[0]; public LineVertex[] LineVertices = new LineVertex[0];
            // The finished page on its way to the graphics card, a step a frame.
            public Mesh Next, NextPits; public int Step, Sent;
            public readonly List<Vector3> Lines = new List<Vector3>(), LinesBetween = new List<Vector3>();
        }
        private readonly ModelWorker[] _modelWorkers = new ModelWorker[4];
        internal int ModelWorkerCount = Mathf.Clamp(Environment.ProcessorCount / 2 - 1, 1, 4);
        // A whole page at once took 4 to 5 ms on Sundered Grove, the slowest
        // frames of the minimap (v0.7.290). Now in steps, more of them a frame
        // only while a lot is missing: after arriving or a teleport.
        private double ModelUploadMs => _modelWanted.Count > 6 ? 2 : 0.5;
        private const int UploadChunk = 24000; // vertices, about 0.8 MB
        internal const string UploadSteps = "begin/vertices/indices/pits/pit indices/show/lines | of show: objects/swap/colours";
        internal readonly double[] _uploadWorst = new double[10]; internal int _uploadLargest; // for the auto-check
        private const float OutOfPicture = 1e9f; // sorts pages not in the picture last
        private ModelPageJob JobFor(int px, int pz)
        {
            foreach (var w in _modelWorkers) if (w?.Job != null && w.Job.Source == _modelMap && w.Job.Px == px && w.Job.Pz == pz) return w.Job;
            return null;
        }
        private int ModelJobs() { int n = 0; foreach (var w in _modelWorkers) if (w?.Job != null) n++; return n; }
        // Plateau height: ground above it is flattened (ModelMap.Flatten).
        // It follows the survivor with 3m of slack so jumping does not
        // rebuild pages.
        private float _modelTop = float.NaN, _modelSteadyY = float.NaN, _modelSteadyAt;
        private readonly List<(int Start, int Count, int Band)> _modelRuns = new List<(int, int, int)>();
        private readonly List<(int, int)> _modelGone = new List<(int, int)>();
        private readonly List<(int Px, int Pz, float Order)> _modelWanted = new List<(int, int, float)>();
        private readonly Dictionary<string, Material[]> _modelMaterialSets = new Dictionary<string, Material[]>();
        private readonly System.Text.StringBuilder _modelKey = new System.Text.StringBuilder();
        private int[] _modelIdentity = new int[0];
        private readonly System.Diagnostics.Stopwatch _modelWatch = new System.Diagnostics.Stopwatch();
        private float _modelNextScan;
        private int _modelPagesBuilt, _modelTrianglesShown;
        private double _modelBuildMs, _modelWorstSliceMs;
        private static string ModelMapPath(string scene) => Path.Combine(ModelFolder, MapCellStore.FileName(scene).Replace(".scmap", ".scmodel"));

        private void BindModelMapConfig()
        {
            _minimapStageModels = Config.Bind("Minimap", "StageModels", true,
                "Draw the stage's 3D model when the model scan has saved one for it (BepInEx/cache/SecondChance/Models). Otherwise the map is built from the stage as you play (Style).");
            _minimapStageModels.SettingChanged += (_, __) => { _minimapMeshDirty = true; _minimapSceneVersion++; };
            _minimapModelCutAbove = Config.Bind("Minimap", "ModelCutAbove", 12f,
                new ConfigDescription("Stage model map: roofs (canopies, overhangs, bridges, upper floors) more than this many metres above you are cut away so you can see where you are. Hills and rocks keep their tops.",
                    new AcceptableValueRange<float>(2f, 400f)));
            _minimapModelFlattenAbove = Config.Bind("Minimap", "ModelFlattenAbove", 40f,
                new ConfigDescription("Stage model map: ground more than this many metres above you is pressed flat at that height, so tall cliffs do not hide the tilted map.",
                    new AcceptableValueRange<float>(5f, 1000f)));
        }

        // The stage survey (auto-check) maps with the grid, so it pauses the model.
        private bool _modelMapSuspended;
        private bool ModelMapActive => _modelMap != null && _minimapStageModels != null && _minimapStageModels.Value && !_modelMapSuspended;

        // Called when a stage is detected: drop the old model, start loading this one.
        // Every stage's processed-map cache is built at startup on one
        // low-priority thread (v0.7.185), so even a first visit loads from
        // the cache; it stops while a run is going (a stage with
        // no cache yet then shows the quick 2m map, v0.7.190).
        private volatile bool _modelWarmPaused;
        private void StartModelCacheWarmup()
        {
            var thread = new System.Threading.Thread(() =>
            {
                try
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    int built = ModelMap.WarmCaches(ModelFolder, ModelMap.CacheFormat, () => _modelWarmPaused);
                    if (built > 0) Logger.LogInfo("[MINIMAP] Built " + built + " stage model caches in " + watch.Elapsed.TotalSeconds.ToString("F1") + "s");
                }
                catch (Exception e) { Logger.LogWarning("[MINIMAP] Model cache warm-up failed: " + e.Message); }
            }) { IsBackground = true, Priority = System.Threading.ThreadPriority.Lowest, Name = "SecondChanceModelCache" };
            thread.Start();
        }
        // The load starts when the game picks the stage (SceneCatalog's
        // most recent scene changes before the scene loads), so it runs
        // while the stage itself loads (v0.7.185); the stage start then
        // keeps a model already loaded or loading for it.
        private void PreloadStageModel(SceneDef scene)
        {
            string name = scene ? scene.cachedName : null;
            if (string.IsNullOrEmpty(name) || name == _modelMapScene || name == _modelMapLoadScene && _modelMapLoad != null) return;
            LoadStageModel(name);
        }
        private void StageModelForNewStage(string scene)
        {
            if (!string.IsNullOrEmpty(scene) && (scene == _modelMapScene && _layoutBase != null || scene == _modelMapLoadScene && _modelMapLoad != null))
            {
                ClearModelPages();
                _modelNextScan = 0f;
                // The same stage again, or loaded before its objects were there.
                if (_layoutBase != null) { _modelMap = null; _layoutTask = null; _layoutStale = true; }
                return;
            }
            LoadStageModel(scene);
        }
        private void LoadStageModel(string scene)
        {
            ClearModelPages();
            _layoutBase = null; _layoutTask = null; _layoutPieces.Clear();
            _modelMap = null; _modelMapScene = null; _modelMapLoad = null; _modelMapLoadScene = null;
            if (string.IsNullOrEmpty(scene)) { _modelMapStatus = "no scene"; return; }
            string path = ModelMapPath(scene);
            if (!File.Exists(path)) { _modelMapStatus = scene + ": no model (run the model scan)"; return; }
            _modelMapLoadScene = scene;
            _modelMapLoadWatch = System.Diagnostics.Stopwatch.StartNew();
            _modelMapStatus = scene + ": loading";
            _modelMapLoad = Task.Run(() => ModelMap.LoadWithCache(path, ModelMap.CacheFormat));
        }

        private void PollStageModel()
        {
            if (_modelMapLoad == null) { if (_layoutStale && _layoutBase != null) StartLayout(_modelMapScene, _layoutBase); else UpdateLayout(); }
            if (_modelMapLoad == null || !_modelMapLoad.IsCompleted) return;
            var task = _modelMapLoad; _modelMapLoad = null;
            string scene = _modelMapLoadScene;
            string current = SceneCatalog.mostRecentSceneDef ? SceneCatalog.mostRecentSceneDef.cachedName : null;
            if (scene != current) { _modelMapStatus = scene + ": loaded after leaving the stage, dropped"; return; }
            if (task.IsFaulted || task.Result == null)
            {
                _modelMapStatus = scene + ": model unreadable" + (task.Exception != null ? " (" + task.Exception.GetBaseException().Message + ")" : " (other version)");
                Logger.LogWarning("[MINIMAP] Stage model " + _modelMapStatus);
                return;
            }
            var map = task.Result; _modelMapScene = scene; _modelRevealed.Clear();
            _modelMapStatus = scene + ": " + map.SourceTriangles + " model triangles -> " + map.Triangles + " map triangles, " + map.PageCount + " pages" + (map.FromCache ? " (cached)" : "") + ", ready in " +
                _modelMapLoadWatch.Elapsed.TotalSeconds.ToString("F2") + "s";
            Logger.LogInfo("[MINIMAP] Stage model " + _modelMapStatus);
            StartLayout(scene, map);
            _modelNextScan = 0f;
        }

        // Shows the model map and hides the grid map, or the other way round.
        private void ShowModelMap(bool show)
        {
            if (show == _modelMapShown) return;
            _modelMapShown = show;
            if (show && _minimapBuild != null) CancelMinimapBuild();
            if (_modelMapRoot) _modelMapRoot.SetActive(show);
            _minimapSurfaceRenderer?.Show(!show);
            var terrain = _minimapPointsHolder ? _minimapPointsHolder.GetComponent<MeshRenderer>() : null;
            if (terrain) terrain.enabled = !show;
            if (!show) { _minimapMeshDirty = true; _nextMinimapVisualRefreshTime = 0f; }
            _minimapSceneVersion++;
        }

        // Every frame while the model map is on: fog of war, pages, colours.
        // The height the map is coloured, cut and flattened for (v0.7.188).
        // Following the survivor's foot every 0.5m re-coloured and re-cut the
        // map on every slope and jump (triangles flickering between bands
        // while walking). The level moves only on the ground, and only once
        // the survivor is LevelHold metres off it; a long fall moves it too.
        public const float LevelHold = 3f, LevelFall = 12f, TopHold = 8f, TopSettle = 0.75f;
        private float _modelLevel = float.NaN;
        private float ModelLevel(float footY, bool grounded)
        {
            float d = Mathf.Abs(footY - _modelLevel);
            if (float.IsNaN(_modelLevel) || d > LevelFall || (grounded && d > LevelHold)) _modelLevel = Mathf.Round(footY * 2f) / 2f;
            return _modelLevel;
        }
        // The map camera as ModelMap.View; spare metres around it, so pages
        // are ready before they come into the picture.
        private const float ViewSpare = 24f;
        private ModelMap.View _modelView;
        internal int MapRedrawEvery = 1; private bool _modelHiddenForTest;
        // Draw calls the model map makes: one per height band run, the crack
        // fill repeats the page's, pits and caps their own.
        private int ModelDrawCalls()
        {
            int n = 0;
            foreach (var page in _modelPages.Values)
            {
                if (!page.Object || !page.Object.activeSelf) continue;
                if (page.Renderer.enabled) n += page.Mesh.subMeshCount;
                if (page.Fill.enabled) n += page.Mesh.subMeshCount;
                if (page.PitRenderer && page.PitRenderer.enabled) n += page.PitMesh.subMeshCount;
            }
            return n;
        }
        private float _modelFootZ;
        private ModelMap.View ModelView(float vertical)
        {
            var forward = _minimapCamera.transform.forward;
            return new ModelMap.View { Half = _blockOn ? BlockReach * 1.8f : _minimapCamera.orthographicSize / MinimapWorldScale, Sin = -forward.y, Cos = Mathf.Sqrt(Mathf.Max(0f, 1f - forward.y * forward.y)), Vertical = vertical / MinimapWorldScale };
        }
        private void UpdateModelMap(Vector3 foot, bool grounded = true)
        {
            var player = new Vector3(foot.x, ModelLevel(foot.y, grounded), foot.z);
            if (!_modelMapRoot)
            {
                _modelMapRoot = new GameObject("SecondChanceStageModelMap");
                _modelMapRoot.transform.SetParent(_minimapPointsHolder, false);
            }
            _modelMapRoot.SetActive(!_modelHiddenForTest);
            float vertical = _minimapHolographicStyle ? MapElevation.VerticalScale : MinimapVerticalScale;
            var scale = new Vector3(MinimapWorldScale, vertical, MinimapWorldScale);
            if (_modelMapRoot.transform.localScale != scale) { _modelMapRoot.transform.localScale = scale; _minimapSceneVersion++; }
            _modelView = ModelView(vertical); _modelFootZ = player.z;
            float radius = _modelView.Half + ViewSpare, north = _modelMap.NorthReach(player.y, _modelView, ViewSpare), south = (radius + ModelFlattenAbove * _modelView.Vertical * _modelView.Cos) / _modelView.Sin;
            bool discovered = _nativeTerrainContours.UpdateDiscovery(player, _minimapRevealRadius.Value, null);
            _modelWatch.Restart(); long lap = System.Diagnostics.Stopwatch.GetTimestamp();
            float cut = _minimapModelCutAbove != null ? _minimapModelCutAbove.Value : 12f;
            // Which pages should show: those touching the view circle whose
            // discovered cells changed. Checked 5 times a second, or at once
            // when the fog of war opened.
            float wantTop = player.y + ModelFlattenAbove;
            // Held while the level is changing (no rebuilds on slopes), then
            // set right once it has been steady for TopSettle (v0.7.197).
            if (player.y != _modelSteadyY) { _modelSteadyY = player.y; _modelSteadyAt = Time.time; }
            bool topMoved = float.IsNaN(_modelTop) || Mathf.Abs(wantTop - _modelTop) > (Time.time - _modelSteadyAt > TopSettle ? 1f : TopHold);
            if (topMoved) _modelTop = Mathf.Round(wantTop);
            if (discovered || topMoved || Time.time >= _modelNextScan)
            {
                _modelNextScan = Time.time + 0.2f;
                _modelWanted.Clear();
                int px0 = Mathf.FloorToInt((player.x - radius) / ModelMap.PageSize), px1 = Mathf.FloorToInt((player.x + radius) / ModelMap.PageSize);
                int pz0 = Mathf.FloorToInt((player.z - south) / ModelMap.PageSize), pz1 = Mathf.FloorToInt((player.z + north) / ModelMap.PageSize);
                for (int px = px0; px <= px1; px++)
                    for (int pz = pz0; pz <= pz1; pz++)
                    {
                        if (!_modelMap.HasPage(px, pz) || _blockOn && !PageInBlock(px, pz)) continue;
                        if (!_modelMap.PageInView(px, pz, player.x, player.y, player.z, _modelView, ModelFlattenAbove, ViewSpare)) continue;
                        if (!_modelRevealed.Contains((px, pz)) && _modelMap.RevealedInView(px, pz, player.x, player.y, player.z, _modelView, _minimapRevealRadius.Value)) _modelRevealed.Add((px, pz));
                        long mask = KnownMask(px, pz);
                        var busy = JobFor(px, pz);
                        if (busy != null && busy.Known == mask && busy.Top == _modelTop) continue;
                        _modelPages.TryGetValue((px, pz), out var page);
                        bool stale = page != null && page.BuiltTop != _modelTop && (page.RawMaxY > Mathf.Min(page.BuiltTop, _modelTop) || page.HasPits);
                        if (page == null ? mask != 0 : page.Mask != mask || stale) _modelWanted.Add((px, pz, PageDistance((px, pz), player) + (_modelMap.PageInView(px, pz, player.x, player.y, player.z, _modelView, ModelFlattenAbove, 0f) ? 0f : OutOfPicture)));
                        else if (page != null && !page.Object.activeSelf) { page.Object.SetActive(true); _minimapSceneVersion++; }
                    }
                // What the picture shows first, nearest first.
                _modelWanted.Sort((a, b) => a.Order.CompareTo(b.Order));
                // Pages out of view are hidden; far ones are freed.
                _modelGone.Clear();
                foreach (var pair in _modelPages)
                {
                    if (!_modelMap.PageInView(pair.Key.Item1, pair.Key.Item2, player.x, player.y, player.z, _modelView, ModelFlattenAbove, 300f)) _modelGone.Add(pair.Key);
                    else if (pair.Value.Object.activeSelf && (_blockOn && !PageInBlock(pair.Key.Item1, pair.Key.Item2) || !_modelMap.PageInView(pair.Key.Item1, pair.Key.Item2, player.x, player.y, player.z, _modelView, ModelFlattenAbove, ViewSpare * 2f))) { pair.Value.Object.SetActive(false); _minimapSceneVersion++; }
                }
                foreach (var key in _modelGone) { DestroyModelPage(_modelPages[key]); _modelPages.Remove(key); }
            }
            // Pages are built on workers; finished ones are uploaded here, a
            // few per frame, and the next ones started at once. A page whose
            // older build is still running waits, so it cannot be overwritten.
            Lap(7, ref lap);
            double uploadStart = _modelWatch.Elapsed.TotalMilliseconds; bool uploaded = false;
            for (int i = 0; i < _modelWorkers.Length; i++)
            {
                var worker = _modelWorkers[i] ?? (_modelWorkers[i] = new ModelWorker());
                while (worker.Job != null && worker.Job.Task.IsCompleted && (!uploaded || _modelWatch.Elapsed.TotalMilliseconds - uploadStart < ModelUploadMs)) { FinishModelPage(worker, player.y, cut); uploaded = true; }
                if (worker.Job != null || i >= ModelWorkerCount) continue;
                int next = _modelWanted.FindIndex(p => JobFor(p.Px, p.Pz) == null);
                if (next < 0) continue;
                var key = _modelWanted[next]; _modelWanted.RemoveAt(next);
                StartModelPage(worker, key.Px, key.Pz, KnownMask(key.Px, key.Pz));
            }
            Lap(8, ref lap);
            SyncModelMaterials();
            FollowModelColour(foot.y, grounded);
            PlacePitObjects(false);
            // Height colours and the cut follow the survivor without rebuilding.
            float y = player.y;
            foreach (var page in _modelPages.Values)
                if (page.Object.activeSelf && (page.AppliedY != y || Mathf.Abs(DrawBelow(page, player.z) - page.AppliedBelow) > ViewSpare * 0.75f && page.RawMinY < y - Mathf.Min(page.AppliedBelow, DrawBelow(page, player.z)) || Mathf.Abs(DrawAbove(page, player.z) - page.AppliedAbove) > ViewSpare * 0.75f && page.RawMaxY > y + Mathf.Min(page.AppliedAbove, DrawAbove(page, player.z)) || page.AppliedCut != cut || page.AppliedFlat != ModelFlattenAbove)) ApplyModelRuns(page, y, cut);
            Lap(9, ref lap);
            double ms = _modelWatch.Elapsed.TotalMilliseconds;
            _modelBuildMs += ms; if (ms > _modelWorstSliceMs) _modelWorstSliceMs = ms;
        }
        private float DrawAbove(ModelMapPage page, float z) => Mathf.Min(_blockOn ? BlockCeiling : 1e6f, ModelMap.DrawAbove(_modelView, page.Pz, z, ViewSpare * 2f));
        private float DrawBelow(ModelMapPage page, float z) => Mathf.Min(1e6f, ModelMap.DrawBelow(_modelView, page.Pz, z, ViewSpare * 2f));
        // Map icons sit where their ground is drawn: ground more than
        // ModelFlattenAbove over the survivor is pressed onto the plateau
        // (ModelMap.Flatten), so an icon up there is pressed with it instead
        // of floating over the plateau (v0.7.185).
        private Vector3 ScaleMarkerPoint(Vector3 world)
        {
            if (_modelMapShown && !float.IsNaN(_modelTop) && world.y > _modelTop) world.y = _modelTop;
            return ScaleWorldPoint(world);
        }
        private static float PageDistance((int, int) key, Vector3 p)
        {
            float cx = (key.Item1 + 0.5f) * ModelMap.PageSize - p.x, cz = (key.Item2 + 0.5f) * ModelMap.PageSize - p.z;
            return cx * cx + cz * cz;
        }
        // Discovered cells of a page and the ring of cells around it
        // (ModelMap.RingBit); the ring decides where the fog edge is cut at 45 degrees.
        private readonly HashSet<(int, int)> _modelRevealed = new HashSet<(int, int)>(); // stays revealed, like the cells
        private long KnownMask(int px, int pz)
        {
            if (_modelRevealed.Contains((px, pz))) return -1L; // every cell and the ring
            long mask = 0;
            int baseX = px * ModelMap.PageCells, baseZ = pz * ModelMap.PageCells;
            for (int z = -1; z <= ModelMap.PageCells; z++)
                for (int x = -1; x <= ModelMap.PageCells; x++)
                    if (_nativeTerrainContours.IsKnownCell(baseX + x, baseZ + z)) mask |= 1L << ModelMap.RingBit(x, z);
            // Nothing to draw until one of the page's own cells is known.
            long inner = 0;
            for (int z = 0; z < ModelMap.PageCells; z++)
                for (int x = 0; x < ModelMap.PageCells; x++) inner |= 1L << ModelMap.RingBit(x, z);
            return (mask & inner) == 0 ? 0 : mask;
        }

        // Pits are pushed this far behind along the camera's view (scene
        // units; the camera sits 36.9 from the map and clips at 200).
        public static float PitPushScene = 20f;
        private Vector3 ModelPitShift()
        {
            if (!_minimapCamera || !_modelMapRoot) return Vector3.zero;
            return _modelMapRoot.transform.InverseTransformVector(_minimapCamera.transform.forward * PitPushScene);
        }
        private Vector3 _modelPitShiftApplied = new Vector3(float.NaN, 0, 0);
        private void PlacePitObjects(bool force)
        {
            var shift = ModelPitShift();
            if (!force && shift == _modelPitShiftApplied) return;
            _modelPitShiftApplied = shift; _minimapSceneVersion++;
            foreach (var page in _modelPages.Values) 
            {
                if (page.PitObject) page.PitObject.transform.localPosition = shift;
                if (page.AnyBehind) page.BuiltTop = float.NaN; // rebuilt for the new view angle
            }
        }
        private void StartModelPage(ModelWorker worker, int px, int pz, long known)
        {
            if (worker.Source != _modelMap) { worker.Source = _modelMap; worker.Map = _modelMap.Worker(worker.Map); }
            var job = new ModelPageJob { Source = _modelMap, Px = px, Pz = pz, Known = known, Top = _modelTop, Drop = _modelTop + (ModelMap.DropAboveFlatten - 1f) * ModelFlattenAbove, Behind = ModelPitShift() * 1.5f, Vertices = worker.Vertices, Lines = worker.Lines, LinesBetween = worker.LinesBetween }; job.Lines.Clear(); job.LinesBetween.Clear(); job.LineVertices = worker.LineVertices; worker.Step = 0;
            var data = worker.Data; var map = worker.Map;
            job.Task = Task.Run(() => WholeStageModel.Quietly(() =>
            {
                map.BuildPage(job.Px, job.Pz, job.Known, data);
                int n = data.TriangleCount * 3;
                if (job.Vertices.Length < n) job.Vertices = new ModelVertex[Math.Max(n, job.Vertices.Length * 3 / 2)];
                var v = data.Vertices; var nr = data.Normals; var flat = new float[9];
                int pits = data.TriangleCount - data.PitTriangles, caps = data.TriangleCount - data.CapTriangles, slab = 0;
                for (int t = 0; t < data.TriangleCount; t++)
                {
                    int o = t * 9;
                    if (t >= pits)
                    {
                        // A pit (ModelMap.IsPit): flat just under the survivor's
                        // feet, then pushed straight away from the camera
                        // (ModelPitShift): same place on the map, but behind
                        // everything, so it only shows where nothing else is.
                        // A cap (ModelMap.PlaceCap) is stored at its wall's foot.
                        if (t >= caps) ModelMap.PlaceCap(v, o, data.CapTop[t - caps], job.Top - ModelFlattenAbove, ModelFlattenAbove, flat);
                        else ModelMap.PressPit(v, o, job.Top - ModelFlattenAbove - ModelMap.PitBelow, flat);
                        for (int k = 0; k < 3; k++) job.Vertices[t * 3 + k] = new ModelVertex { Position = new Vector3(flat[k * 3], flat[k * 3 + 1], flat[k * 3 + 2]), Normal = Vector3.up, UV = RampUV(t >= caps ? data.CapTop[t - caps] : -1e5f) };
                        continue;
                    }
                    if (ModelMap.Flatten(v, o, job.Top, flat, out float fx, out float fy, out float fz))
                    {
                        // Far overhead: behind the map and its pits.
                        var behind = Vector3.zero;
                        if (ModelMap.Overhead(v, o, job.Drop)) { behind = job.Behind; job.AnyBehind = true; }
                        // The original normal, softened (ModelMap.PlateauNormal):
                        // the plateau still hints at the ground pressed into it.
                        for (int k = 0; k < 3; k++)
                        {
                            float sx = nr[o + k * 3], sy = nr[o + k * 3 + 1], sz = nr[o + k * 3 + 2];
                            ModelMap.PlateauNormal(ref sx, ref sy, ref sz);
                            job.Vertices[t * 3 + k] = new ModelVertex { Position = new Vector3(flat[k * 3], flat[k * 3 + 1], flat[k * 3 + 2]) + behind, Normal = new Vector3(sx, sy, sz), UV = RampUV(v[o + k * 3 + 1]) };
                        }
                    }
                    else
                    {
                        while (slab + 1 < data.SlabFirstTriangle.Count && data.SlabFirstTriangle[slab + 1] <= t) slab++;
                        if (!data.SlabRoof[slab]) HeightLines(v, o, job.Lines, job.LinesBetween);
                        for (int k = 0; k < 3; k++)
                            job.Vertices[t * 3 + k] = new ModelVertex
                            {
                                Position = new Vector3(v[o + k * 3], v[o + k * 3 + 1], v[o + k * 3 + 2]),
                                Normal = new Vector3(nr[o + k * 3], nr[o + k * 3 + 1], nr[o + k * 3 + 2]), UV = RampUV(v[o + k * 3 + 1]),
                            };
                    }
                }
                for (int i = 0; i < n; i += 3)
                {
                    Vector3 a = job.Vertices[i].Position, b = job.Vertices[i + 1].Position, c = job.Vertices[i + 2].Position;
                    Vector3 face = job.Vertices[i].Normal + job.Vertices[i + 1].Normal + job.Vertices[i + 2].Normal;
                    if (ModelMap.Backwards(a.x, a.y, a.z, b.x, b.y, b.z, c.x, c.y, c.z, face.x, face.y, face.z))
                        (job.Vertices[i + 1], job.Vertices[i + 2]) = (job.Vertices[i + 2], job.Vertices[i + 1]);
                }
                // Measured here: on the main thread it took up to 6 ms (v0.7.292).
                if (pits * 3 < n)
                {
                    Vector3 low = job.Vertices[pits * 3].Position, high = low;
                    for (int i = pits * 3 + 1; i < n; i++) { var p = job.Vertices[i].Position; if (p.x < low.x) low.x = p.x; else if (p.x > high.x) high.x = p.x; if (p.y < low.y) low.y = p.y; else if (p.y > high.y) high.y = p.y; if (p.z < low.z) low.z = p.z; else if (p.z > high.z) high.z = p.z; }
                    job.Pits = new Bounds((low + high) * 0.5f, high - low);
                }
                // One list, every 20m bright, the 10m between fainter.
                int bright = job.Lines.Count; job.LineCount = bright + job.LinesBetween.Count;
                if (job.LineVertices.Length < job.LineCount) job.LineVertices = new LineVertex[Math.Max(job.LineCount, job.LineVertices.Length * 3 / 2)];
                for (int i = 0; i < job.LineCount; i++) job.LineVertices[i] = new LineVertex { Position = i < bright ? job.Lines[i] : job.LinesBetween[i - bright], Tint = i < bright ? LineBright : LineFaint };
            }));
            worker.Job = job;
        }

        // One step of a finished page: its vertices in pieces, its indices, the
        // swap with the page shown so far, the height lines.
        private void FinishModelPage(ModelWorker worker, float playerY, float cut)
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp(); int step = worker.Step;
            StepModelPage(worker, playerY, cut); if (step == 3 && worker.Step == 6) step = 5;
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; if (ms > _uploadWorst[step]) _uploadWorst[step] = ms;
        }
        private void StepModelPage(ModelWorker worker, float playerY, float cut)
        {
            const MeshUpdateFlags quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
            var job = worker.Job;
            if (job.Source != _modelMap || !_modelMapRoot) { worker.Job = null; worker.Vertices = job.Vertices; worker.LineVertices = job.LineVertices; worker.Source = null; return; } // stage changed meanwhile
            if (job.Task.IsFaulted)
            {
                worker.Job = null; worker.Vertices = job.Vertices; worker.LineVertices = job.LineVertices;
                Logger.LogWarning("[MINIMAP] Model page " + job.Px + "," + job.Pz + " failed: " + job.Task.Exception.GetBaseException().Message);
                return;
            }
            var data = worker.Data; int n = data.TriangleCount * 3, m = n - data.PitTriangles * 3;
            if (worker.Step == 0)
            {
                worker.Vertices = job.Vertices; worker.LineVertices = job.LineVertices; worker.Sent = 0; worker.Step = m == 0 ? 3 : 1; if (n > _uploadLargest) _uploadLargest = n;
                if (!worker.Next) worker.Next = new Mesh { indexFormat = IndexFormat.UInt32 };
                if (!worker.NextPits) worker.NextPits = new Mesh { indexFormat = IndexFormat.UInt32 };
                worker.NextPits.Clear();
                worker.Next.Clear(); int most = Mathf.Max(n, job.LineCount);
                if (_modelIdentity.Length < most) { _modelIdentity = new int[Mathf.Max(most, _modelIdentity.Length * 2)]; for (int i = 0; i < _modelIdentity.Length; i++) _modelIdentity[i] = i; }
                if (m > 0) worker.Next.SetVertexBufferParams(m, ModelVertexLayout); if (n > m) worker.NextPits.SetVertexBufferParams(n - m, ModelVertexLayout);
                return;
            }
            if (worker.Step == 1)
            {
                int count = Mathf.Min(UploadChunk, m - worker.Sent); worker.Next.SetVertexBufferData(job.Vertices, worker.Sent, worker.Sent, count, 0, quiet);
                worker.Sent += count; if (worker.Sent >= m) worker.Step = 2; return;
            }
            if (worker.Step == 2)
            {
                var mesh = worker.Next; mesh.SetIndexBufferParams(m, IndexFormat.UInt32); mesh.SetIndexBufferData(_modelIdentity, 0, 0, m, quiet); mesh.subMeshCount = 1; mesh.SetSubMesh(0, new SubMeshDescriptor(0, m), quiet);
                Vector3 min = new Vector3(data.MinX, Mathf.Min(data.MinY, job.Top), data.MinZ), max = new Vector3(data.MaxX, Mathf.Min(data.MaxY, job.Top), data.MaxZ); mesh.bounds = new Bounds((min + max) * 0.5f, max - min);
                worker.Step = 3; worker.Sent = 0; return;
            }
            // Pits and caps can be the larger half of a page: in pieces too.
            if (worker.Step == 3 && n > m)
            {
                int count = Mathf.Min(UploadChunk, n - m - worker.Sent); worker.NextPits.SetVertexBufferData(job.Vertices, m + worker.Sent, worker.Sent, count, 0, quiet);
                worker.Sent += count; if (worker.Sent >= n - m) worker.Step = 4; return;
            }
            if (worker.Step == 4)
            {
                var mesh = worker.NextPits; mesh.SetIndexBufferParams(n - m, IndexFormat.UInt32); mesh.SetIndexBufferData(_modelIdentity, 0, 0, n - m, quiet); mesh.subMeshCount = 1; mesh.SetSubMesh(0, new SubMeshDescriptor(0, n - m), quiet); mesh.bounds = job.Pits;
                worker.Step = 5; return;
            }
            if (worker.Step == 3 || worker.Step == 5) { ShowModelPage(worker, job, data, n, m, playerY, cut); worker.Step = 6; if (n > 0) return; }
            worker.Job = null;
            if (n > 0 && _modelPages.TryGetValue((job.Px, job.Pz), out var lined)) { UploadLines(lined, job.LineVertices, job.LineCount); ShowPage(lined, true); _minimapSceneVersion++; }
        }
        private void ShowModelPage(ModelWorker worker, ModelPageJob job, ModelMap.Page data, int n, int m, float playerY, float cut)
        {
            long lap = System.Diagnostics.Stopwatch.GetTimestamp(); void Took(int part) { long now = System.Diagnostics.Stopwatch.GetTimestamp(); double ms = (now - lap) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; if (ms > _uploadWorst[part]) _uploadWorst[part] = ms; lap = now; }
            if (!_modelPages.TryGetValue((job.Px, job.Pz), out var page))
            {
                page = new ModelMapPage { Object = new GameObject("SecondChanceModelPage_" + job.Px + "_" + job.Pz), Mesh = new Mesh() };
                page.Object.transform.SetParent(_modelMapRoot.transform, false);
                page.Mesh.indexFormat = IndexFormat.UInt32;
                page.Shape = page.Object.AddComponent<MeshFilter>(); page.Shape.sharedMesh = page.Mesh;
                page.Renderer = page.Object.AddComponent<MeshRenderer>();
                page.Renderer.shadowCastingMode = ShadowCastingMode.Off; page.Renderer.receiveShadows = false;
                // Crack fill (v0.7.160): the same mesh again, a little lower.
                // Neighbouring ray-rebuilt rows meet at slightly different
                // heights; on the tilted map the step between them showed the
                // dark background as thin stripes. The lower copy sits behind
                // the real surface and shows only through those steps.
                var fill = new GameObject("Fill");
                fill.transform.SetParent(page.Object.transform, false);
                fill.transform.localPosition = new Vector3(ModelFillSide, -ModelFillDrop, 0f);
                page.FillShape = fill.AddComponent<MeshFilter>(); page.FillShape.sharedMesh = page.Mesh;
                page.Fill = fill.AddComponent<MeshRenderer>();
                page.Fill.shadowCastingMode = ShadowCastingMode.Off; page.Fill.receiveShadows = false;
                _modelPages.Add((job.Px, job.Pz), page);
            }
            page.Mask = job.Known; page.Triangles = data.TriangleCount; page.BuiltTop = job.Top; page.RawMaxY = data.TriangleCount > 0 ? data.MaxY : float.NegativeInfinity; page.RawMinY = data.MinY; page.Pz = job.Pz;
            page.SlabValue = data.SlabValue.ToArray(); page.SlabFirst = data.SlabFirstTriangle.ToArray(); page.SlabRoof = data.SlabRoof.ToArray(); page.SlabPit = data.SlabPit.ToArray(); page.SlabCap = data.SlabCap.ToArray(); page.HasPits = data.PitTriangles > 0;
            _modelPagesBuilt++; _minimapSceneVersion++;
            if (n == 0) { if (page.LineRenderer) page.LineMesh.Clear(); page.Mesh.Clear(); ShowPage(page, false); page.Object.SetActive(true); return; }
            Took(7);
            // Both renderers get the new mesh together; the old one, used by
            // nobody now, takes this worker's next page.
            (page.Mesh, worker.Next) = (worker.Next, page.Mesh); page.Shape.sharedMesh = page.FillShape.sharedMesh = page.Mesh; worker.Next.Clear();
            page.HasPits = data.PitTriangles > 0;
            page.PitStart = data.TriangleCount - data.PitTriangles;
            page.AnyBehind = job.AnyBehind;
            if (job.AnyBehind) { var b = page.Mesh.bounds; b.Encapsulate(b.min + job.Behind); b.Encapsulate(b.max + job.Behind); page.Mesh.bounds = b; }
            if (page.HasPits)
            {
                if (!page.PitObject)
                {
                    page.PitObject = new GameObject("Pits"); page.PitMesh = new Mesh { indexFormat = IndexFormat.UInt32 };
                    page.PitObject.transform.SetParent(page.Object.transform, false);
                    page.PitObject.transform.localPosition = ModelPitShift();
                    page.PitShape = page.PitObject.AddComponent<MeshFilter>();
                    page.PitRenderer = page.PitObject.AddComponent<MeshRenderer>();
                    page.PitRenderer.shadowCastingMode = ShadowCastingMode.Off; page.PitRenderer.receiveShadows = false;
                }
                (page.PitMesh, worker.NextPits) = (worker.NextPits, page.PitMesh); page.PitShape.sharedMesh = page.PitMesh; worker.NextPits.Clear();
            }
            else if (page.PitMesh) page.PitMesh.Clear();
            Took(8);
            page.AppliedY = float.NaN;
            ApplyModelRuns(page, playerY, cut);
            page.Object.SetActive(true); Took(9);
        }
        private readonly List<SubMeshDescriptor> _modelSubMeshes = new List<SubMeshDescriptor>();
        private const MeshUpdateFlags RunFlags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
        private void ApplyModelRuns(ModelMapPage page, float playerY, float cut)
        {
            page.AppliedBelow = DrawBelow(page, _modelFootZ); page.AppliedAbove = DrawAbove(page, _modelFootZ);
            page.AppliedY = playerY; page.AppliedCut = cut;
            ModelMap.Runs(page.SlabValue, page.SlabRoof, page.SlabFirst, page.Triangles, playerY, cut, _modelRuns, page.AppliedFlat = ModelFlattenAbove, page.SlabPit, page.SlabCap, page.AppliedBelow, page.AppliedAbove);
            // Ground runs go to the page mesh, pit/cap runs (the tail from
            // PitStart) to the pit mesh, a run across the split cut in two.
            int split = page.PitStart * 3;
            _modelGroundRuns.Clear(); _modelPitRuns.Clear();
            foreach (var run in _modelRuns)
            {
                int end = run.Start + run.Count;
                if (run.Start < split) _modelGroundRuns.Add((run.Start, Mathf.Min(end, split) - run.Start, run.Band));
                if (end > split) { int s = Mathf.Max(run.Start, split); _modelPitRuns.Add((s - split, end - s, run.Band)); }
            }
            if (ModelRamp) { MergeRuns(_modelGroundRuns); MergeRuns(_modelPitRuns); }
            bool ground = SetModelRuns(page.Mesh, _modelGroundRuns, page.Renderer, page.Fill);
            bool pits = page.PitMesh && SetModelRuns(page.PitMesh, _modelPitRuns, page.PitRenderer, null);
            page.GroundShown = ground; page.PitsShown = pits;
            ShowPage(page, true);
            _minimapSceneVersion++;
        }
        private readonly List<(int Start, int Count, int Band)> _modelGroundRuns = new List<(int, int, int)>(), _modelPitRuns = new List<(int, int, int)>();
        private bool SetModelRuns(Mesh mesh, List<(int Start, int Count, int Band)> runs, MeshRenderer renderer, MeshRenderer fill)
        {
            if (runs.Count == 0) return false;
            // Exact key, one char per run: the old 4 bits per run in a ulong
            // overflowed past 15 runs, and pages then took another page's
            // colours as whole 48m blocks (live v0.7.172).
            _modelKey.Clear();
            foreach (var run in runs) _modelKey.Append(ModelRamp ? 'r' : (char)('A' + run.Band));
            string key = _modelKey.ToString();
            if (!_modelMaterialSets.TryGetValue(key, out var materials))
            {
                materials = new Material[runs.Count];
                for (int i = 0; i < materials.Length; i++) materials[i] = ModelRamp ? _modelRampMaterial : ModelBandMaterial(runs[i].Band);
                _modelMaterialSets.Add(key, materials);
            }
            // All at once: set one by one, a new range overlapped an old one
            // (Unity warned of shared index ranges).
            _modelSubMeshes.Clear();
            foreach (var run in runs) _modelSubMeshes.Add(new SubMeshDescriptor(run.Start, run.Count));
            mesh.SetSubMeshes(_modelSubMeshes, RunFlags);
            renderer.sharedMaterials = materials; if (fill) fill.sharedMaterials = materials;
            return true;
        }

        // The model map draws both sides of its triangles: the ray-rebuilt
        // walls have hairline gaps between strips, and through them the
        // inside of the rock shows instead of the black background. Own
        // copies of the band materials, kept in step with the style.
        public const float ModelFillDrop = 0.6f;
        // A little to the side too: straight below, a crack that points at the
        // camera lay right over its own copy and showed as a thin line by the
        // survivor's arrow (v0.7.296).
        internal static float ModelFillSide = 0.25f;
        private bool _modelFill = true;
        private void ShowPage(ModelMapPage page, bool shown)
        {
            page.Renderer.enabled = shown && page.GroundShown; page.Fill.enabled = shown && page.GroundShown && _modelFill;
            if (page.PitRenderer) page.PitRenderer.enabled = shown && page.PitsShown;
            if (page.LineRenderer) page.LineRenderer.enabled = shown && page.GroundShown && HoloLook;
        }
        // One smooth height gradient instead of 13 flat bands (v0.7.201): each
        // vertex carries its height as a texture coordinate into a colour ramp,
        // and moving the ramp moves every colour at once, gently, with no
        // rebuild. The height followed ignores jumps; a long fall or a
        // teleport moves it too.
        internal bool ModelRampWanted = true;
        private bool ModelRamp => ModelRampWanted && _modelRampMaterial;
        private Material _modelRampMaterial; private Texture2D _modelRampTexture;
        private float _modelColourY = float.NaN, _modelColourTarget, _modelColourSpeed, _modelColourShown = float.NaN;
        private static Vector2 RampUV(float y) => new Vector2(y / MapElevation.RampSpan, 0.5f);
        private void FollowModelColour(float footY, bool grounded)
        {
            if (float.IsNaN(_modelColourY) || Mathf.Abs(footY - _modelColourY) > 30f) { _modelColourY = _modelColourTarget = footY; _modelColourSpeed = 0f; }
            if (grounded || Mathf.Abs(footY - _modelColourTarget) > LevelFall) _modelColourTarget = footY;
            _modelColourY = Mathf.SmoothDamp(_modelColourY, _modelColourTarget, ref _modelColourSpeed, 0.35f, Mathf.Infinity, Mathf.Max(0.0001f, Time.unscaledDeltaTime));
            if (!_modelRampMaterial || Mathf.Abs(_modelColourY - _modelColourShown) < 0.02f) return;
            _modelColourShown = _modelColourY; _minimapSceneVersion++;
            PlaceRamp();
        }
        private void PlaceRamp()
        {
            var at = new Vector2(0.5f - (float.IsNaN(_modelColourY) ? 0f : _modelColourY) / MapElevation.RampSpan, 0f);
            _modelRampMaterial.SetTextureOffset("_MainTex", at);
            if (_modelRampMaterial.HasProperty("_EmTex")) _modelRampMaterial.SetTextureOffset("_EmTex", at);
        }
        private void SyncRampMaterial()
        {
            var source = _minimapTerrainMaterials[MapElevation.FillMaterial + MapElevation.SurvivorBand];
            if (!source || !source.HasProperty("_MainTex")) return;
            if (!_modelRampTexture)
            {
                const int width = 1024;
                _modelRampTexture = new Texture2D(width, 1, TextureFormat.RGBA32, false) { name = "SecondChanceHeightRamp", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                var pixels = new Color[width];
                for (int i = 0; i < width; i++) { var c = MapElevation.Ramp(((i + 0.5f) / width - 0.5f) * MapElevation.RampSpan); pixels[i] = new Color(c.R, c.G, c.B, 1f); }
                _modelRampTexture.SetPixels(pixels); _modelRampTexture.Apply(false, false);
            }
            bool fresh = !_modelRampMaterial;
            if (fresh) _modelRampMaterial = new Material(source) { name = "SecondChanceModelRamp" };
            SyncModelMaterial(_modelRampMaterial, source);
            _modelRampMaterial.color = Color.white; _modelRampMaterial.SetTexture("_MainTex", _modelRampTexture);
            bool glow = _modelRampMaterial.HasProperty("_EmTex");
            if (glow) _modelRampMaterial.SetTexture("_EmTex", _modelRampTexture);
            if (_modelRampMaterial.HasProperty("_EmColor")) _modelRampMaterial.SetColor("_EmColor", glow ? Color.white : Color.black);
            if (_modelRampMaterial.HasProperty("_EmPower")) _modelRampMaterial.SetFloat("_EmPower", glow ? ModelRampGlow : 0f);
            PlaceRamp();
            if (fresh) foreach (var page in _modelPages.Values) page.AppliedY = float.NaN;
        }
        internal float ModelRampGlow = 0f;
        private static void MergeRuns(List<(int Start, int Count, int Band)> runs)
        {
            int w = 0;
            for (int i = 0; i < runs.Count; i++)
                if (w > 0 && runs[w - 1].Start + runs[w - 1].Count == runs[i].Start) runs[w - 1] = (runs[w - 1].Start, runs[w - 1].Count + runs[i].Count, 0);
                else runs[w++] = (runs[i].Start, runs[i].Count, 0);
            runs.RemoveRange(w, runs.Count - w);
        }
        internal string RampReport()
        {
            var m = _modelRampMaterial; if (!m) return "ramp none";
            var s = m.shader; var names = new System.Text.StringBuilder();
            for (int i = 0; i < s.GetPropertyCount(); i++) names.Append(s.GetPropertyName(i)).Append(s.GetPropertyType(i) == ShaderPropertyType.Texture ? "(tex) " : " ");
            return "ramp glow " + ModelRampGlow + " offset " + m.GetTextureOffset("_MainTex").x.ToString("F3") + " | " + names;
        }
        private Material[] _modelBandMaterials;
        private float _modelMaterialsSynced = -1f;
        private bool _modelTwoSided = true;
        private Material ModelBandMaterial(int band)
        {
            if (_modelBandMaterials == null) _modelBandMaterials = new Material[MapElevation.Bands];
            var source = _minimapTerrainMaterials[MapElevation.FillMaterial + band];
            ref var m = ref _modelBandMaterials[band];
            if (!m && source) { m = new Material(source) { name = "SecondChanceModelBand" + band }; SyncModelMaterial(m, source); }
            return m ? m : source;
        }
        private void SyncModelMaterial(Material m, Material source)
        {
            m.CopyPropertiesFromMaterial(source);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", _modelTwoSided ? 0f : 2f);
        }
        private void SyncModelMaterials()
        {
            if (Time.unscaledTime < _modelMaterialsSynced + 0.5f) return;
            _modelMaterialsSynced = Time.unscaledTime;
            SyncRampMaterial();
            if (_modelBandMaterials == null) return;
            for (int i = 0; i < _modelBandMaterials.Length; i++)
                if (_modelBandMaterials[i]) SyncModelMaterial(_modelBandMaterials[i], _minimapTerrainMaterials[MapElevation.FillMaterial + i]);
        }

        private static void DestroyModelPage(ModelMapPage page)
        {
            if (page.Object) Destroy(page.Object);
            if (page.Mesh) Destroy(page.Mesh);
            if (page.PitMesh) Destroy(page.PitMesh);
            if (page.LineMesh) Destroy(page.LineMesh);
        }
        private void ClearModelPages()
        {
            foreach (var page in _modelPages.Values) DestroyModelPage(page);
            _modelPages.Clear(); _modelWanted.Clear();
            foreach (var w in _modelWorkers) if (w != null) { if (w.Job == null) w.Source = w.Map = null; if (w.Next) Destroy(w.Next); if (w.NextPits) Destroy(w.NextPits); w.Next = w.NextPits = null; w.Step = 0; } // frees the old stage
            _modelPagesBuilt = 0; _modelBuildMs = 0; _modelWorstSliceMs = 0; _modelTop = float.NaN; _modelLevel = float.NaN; _modelColourY = float.NaN;
            ShowModelMap(false);
        }

        private string ModelMapReport()
        {
            int active = 0, shown = 0;
            foreach (var page in _modelPages.Values) if (page.Object && page.Object.activeSelf) { active++; if (page.Renderer.enabled) shown += page.Triangles; }
            return "Stage model map " + (_minimapStageModels == null || _minimapStageModels.Value ? "on" : "off") + (ModelMapActive ? " (drawing)" : "") +
                " | " + _modelMapStatus + " | pages built " + _modelPagesBuilt + ", held " + _modelPages.Count + ", showing " + active + " (" + shown + " triangles), waiting " + _modelWanted.Count +
                " | CPU " + _modelBuildMs.ToString("F0") + "ms total, worst frame " + _modelWorstSliceMs.ToString("F2") + "ms | cut above " + (_minimapModelCutAbove != null ? _minimapModelCutAbove.Value : 12f) + "m, flatten above " + ModelFlattenAbove + "m (plateau at " + _modelTop.ToString("F0") + ")" +
                " | sides " + (_modelTwoSided ? 2 : 1) + (_modelBandMaterials != null && _modelBandMaterials[0] ? (_modelBandMaterials[0].HasProperty("_Cull") ? " (_Cull " + _modelBandMaterials[0].GetFloat("_Cull") + ")" : " (no _Cull)") : "") + " | crack fill " + (_modelFill ? "on" : "off") + (_minimapSceneRoot ? " | root y " + _minimapSceneRoot.transform.position.y.ToString("F0") : "")
                + (_modelMapRoot ? " | model scale " + _modelMapRoot.transform.lossyScale.ToString("F4") + " at " + _modelMapRoot.transform.position.ToString("F2") : "")
                + (_minimapCamera ? " | clip " + _minimapCamera.nearClipPlane + "-" + _minimapCamera.farClipPlane + " path " + _minimapCamera.actualRenderingPath : "")
                + (_minimapTexture ? " | depth " + _minimapTexture.depth + " (" + _minimapTexture.depthStencilFormat + ") aa " + _minimapTexture.antiAliasing : "")
                + PitReport();
        }
        // Where the pit/cap fill sits (debug: it did not show in game, v0.7.181).
        private string PitReport()
        {
            int pages = 0, pitSlabs = 0, capSlabs = 0;
            ModelMapPage first = null;
            foreach (var page in _modelPages.Values)
            {
                if (!page.Object || !page.Object.activeSelf || !page.HasPits) continue;
                pages++; if (first == null) first = page;
                for (int s = 0; s < page.SlabPit.Length; s++) if (page.SlabPit[s]) { if (s < page.SlabCap.Length && page.SlabCap[s]) capSlabs++; else pitSlabs++; }
            }
            var sb = new System.Text.StringBuilder(" | pits: pages " + pages + ", pit slabs " + pitSlabs + ", cap slabs " + capSlabs + ", now shift " + ModelPitShift().ToString("F0"));
            if (_minimapCamera) sb.Append(", cam fwd " + _minimapCamera.transform.forward.ToString("F3") + " ortho " + _minimapCamera.orthographic + " size " + _minimapCamera.orthographicSize.ToString("F1"));
            if (first != null)
            {
                sb.Append(", pit mesh shift " + (first.PitObject ? first.PitObject.transform.localPosition.ToString("F0") : "none") + " pit tris " + CountPit(first) + " subs " + (first.PitMesh ? first.PitMesh.subMeshCount : 0) + " enabled " + (first.PitRenderer && first.PitRenderer.enabled));
            }
            return sb.ToString();
        }
        private static int CountPit(ModelMapPage page)
        {
            // Pit/cap triangles are the tail: from the first pit slab on.
            for (int s = 0; s < page.SlabPit.Length; s++) if (page.SlabPit[s]) return page.Triangles - page.SlabFirst[s];
            return 0;
        }

        // How much light the stage gives the minimap: ambient (probe L0 and
        // flat colour) and the enabled directional lights. Diagnostic for
        // the dark stages (Bazaar, Commencement's outer ring).
        private string StageLightReport()
        {
            var sh = RenderSettings.ambientProbe;
            float probe = 0.2126f * sh[0, 0] + 0.7152f * sh[1, 0] + 0.0722f * sh[2, 0];
            var sb = new System.Text.StringBuilder();
            sb.Append("ambient ").Append(RenderSettings.ambientMode).Append(" probe ").Append(probe.ToString("F3"))
              .Append(" flat ").Append(RenderSettings.ambientLight.grayscale.ToString("F3")).Append(" x").Append(RenderSettings.ambientIntensity.ToString("F2"));
            foreach (var l in UnityEngine.Object.FindObjectsOfType<Light>())
                if (l && l.isActiveAndEnabled && l.type == LightType.Directional) sb.Append(" | sun ").Append(l.name).Append(' ').Append((l.intensity * l.color.grayscale).ToString("F3")).Append(" pitch ").Append(l.transform.eulerAngles.x.ToString("F0"));
            return sb.ToString();
        }

        // Debug: the shown pages as an OBJ (mesh metres, one group per band run),
        // to compare what the GPU draws with the offline renderer.
        private void DumpModelPages()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            int based = 1, pages = 0;
            foreach (var kv in _modelPages)
            {
                var page = kv.Value;
                if (!page.Object || !page.Object.activeSelf || !page.Renderer.enabled || page.Triangles == 0) continue;
                var verts = page.Mesh.vertices;
                sb.Append("o page_").Append(kv.Key.Item1).Append('_').Append(kv.Key.Item2).Append(" fill ").Append(page.Fill.enabled).Append('\n');
                foreach (var v in verts) sb.Append("v ").Append(v.x.ToString("R", inv)).Append(' ').Append(v.y.ToString("R", inv)).Append(' ').Append(v.z.ToString("R", inv)).Append('\n');
                foreach (var v in page.Mesh.normals) sb.Append("vn ").Append(v.x.ToString("F3", inv)).Append(' ').Append(v.y.ToString("F3", inv)).Append(' ').Append(v.z.ToString("F3", inv)).Append('\n');
                var mats = page.Renderer.sharedMaterials;
                for (int s = 0; s < page.Mesh.subMeshCount; s++)
                {
                    var d = page.Mesh.GetSubMesh(s);
                    sb.Append("g band ").Append(s < mats.Length && mats[s] ? mats[s].name : "?").Append('\n');
                    for (int i = d.indexStart; i + 2 < d.indexStart + d.indexCount; i += 3)
                        sb.Append("f ").Append(based + i).Append(' ').Append(based + i + 1).Append(' ').Append(based + i + 2).Append('\n');
                }
                based += verts.Length; pages++;
                if (!page.PitMesh) continue;
                verts = page.PitMesh.vertices;
                sb.Append("o pits_").Append(kv.Key.Item1).Append('_').Append(kv.Key.Item2).Append(" shown ").Append(page.PitRenderer.enabled).Append(' ').Append(page.PitRenderer.isVisible).Append(" bounds ").Append(page.PitMesh.bounds.ToString()).Append(" slabs");
                for (int s = 0; s < page.SlabValue.Length; s++) if (page.SlabPit[s]) sb.Append(' ').Append(page.SlabValue[s]).Append(page.SlabCap[s] ? "c" : "p");
                sb.Append('\n');
                foreach (var v in verts) sb.Append("v ").Append(v.x.ToString("R", inv)).Append(' ').Append(v.y.ToString("R", inv)).Append(' ').Append(v.z.ToString("R", inv)).Append('\n');
                mats = page.PitRenderer.sharedMaterials;
                for (int s = 0; s < page.PitMesh.subMeshCount; s++)
                {
                    var d = page.PitMesh.GetSubMesh(s);
                    sb.Append("g band ").Append(s < mats.Length && mats[s] ? mats[s].name : "?").Append(' ').Append(d.indexStart).Append(' ').Append(d.indexCount).Append('\n');
                    for (int i = d.indexStart; i + 2 < d.indexStart + d.indexCount; i += 3)
                        sb.Append("f ").Append(based + i).Append(' ').Append(based + i + 1).Append(' ').Append(based + i + 2).Append('\n');
                }
                based += verts.Length;
            }
            string scene = SceneCatalog.mostRecentSceneDef ? SceneCatalog.mostRecentSceneDef.cachedName : "stage";
            string path = System.IO.Path.Combine(BepInEx.Paths.CachePath, "SecondChance", "mapdump-" + scene + ".obj");
            System.IO.File.WriteAllText(path, sb.ToString());
            Logger.LogInfo("[MINIMAP] Dumped " + pages + " model pages to " + path);
            if (_minimapSceneRoot)
                foreach (var r in _minimapSceneRoot.GetComponentsInChildren<Renderer>(false))
                {
                    if (!r.enabled || r.transform.IsChildOf(_modelMapRoot ? _modelMapRoot.transform : r.transform.root) && _modelMapRoot) continue;
                    var mf = r.GetComponent<MeshFilter>();
                    Logger.LogInfo("[MINIMAP] Other renderer " + r.name + " (" + r.GetType().Name + ") mesh " + (mf && mf.sharedMesh ? mf.sharedMesh.name + " " + mf.sharedMesh.vertexCount + "v" : "-") +
                        " bounds " + r.bounds.center.ToString("F3") + " size " + r.bounds.size.ToString("F3") + " mats " + r.sharedMaterials.Length);
                }
        }

        [ConCommand(commandName = "sc_map_model", flags = ConVarFlags.SenderMustBeServer,
            helpText = "Stage model map: sc_map_model on|off (saved), reload (load this stage's model again), cut <metres>, sides 1|2, fill 0|1, root <y> (test: move the miniature). No argument reports.")]
        private static void CCMapModel(ConCommandArgs args)
        {
            if (_instance == null) return;
            var p = _instance;
            string action = args.Count >= 1 ? args[0].ToLowerInvariant() : "";
            if (action == "on" || action == "off") { if (p._minimapStageModels != null) p._minimapStageModels.Value = action == "on"; }
            else if (action == "sides" && args.Count >= 2) { p._modelTwoSided = args[1] == "2"; p._modelMaterialsSynced = -1f; }
            else if (action == "fill" && args.Count >= 2) { p._modelFill = args[1] == "1"; foreach (var page in p._modelPages.Values) p.ShowPage(page, page.Renderer.enabled); p._minimapSceneVersion++; }
            else if (action == "root" && args.Count >= 2 && p._minimapSceneRoot && float.TryParse(args[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float rootY))
            { p._minimapSceneRoot.transform.position = new Vector3(0f, rootY, 0f); p._minimapSceneVersion++; }
            else if (action == "clip" && args.Count >= 3 && p._minimapCamera
                && float.TryParse(args[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float near)
                && float.TryParse(args[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float far))
            { p._minimapCamera.nearClipPlane = near; p._minimapCamera.farClipPlane = far; p._minimapSceneVersion++; }
            else if (action == "push" && args.Count >= 2 && float.TryParse(args[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float push))
            { PitPushScene = push; p.PlacePitObjects(true); }
            else if (action == "dump") p.DumpModelPages();
            else if (action == "light") { Debug.Log("[MINIMAP] Stage light: " + p.StageLightReport() + " | level " + p._minimapStageLight.ToString("F3") + " boost " + p._minimapLightBoost.ToString("F2")); return; }
            else if (action == "path" && args.Count >= 2 && p._minimapCamera)
            { p._minimapCamera.renderingPath = args[1] == "f" ? RenderingPath.Forward : args[1] == "d" ? RenderingPath.DeferredShading : RenderingPath.UsePlayerSettings; p._minimapSceneVersion++; }
            else if (action == "reload") p.LoadStageModel(SceneCatalog.mostRecentSceneDef ? SceneCatalog.mostRecentSceneDef.cachedName : null);
            else if (action == "cut" && args.Count >= 2 && float.TryParse(args[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float metres))
            { if (p._minimapModelCutAbove != null) p._minimapModelCutAbove.Value = metres; }
            Debug.Log("[MINIMAP] " + p.ModelMapReport());
        }
    }
}

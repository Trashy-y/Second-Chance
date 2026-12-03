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
    // map's own band materials, and cut away above them (canopies, cave roofs).
    // Until the model is ready, or on a stage without one, the Grid map runs.
    public sealed partial class SecondChancePlugin
    {
        private ConfigEntry<bool> _minimapStageModels;
        private ConfigEntry<float> _minimapModelCutAbove;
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
            public GameObject Object; public Mesh Mesh; public MeshRenderer Renderer;
            public int Mask = -1; public int Triangles;
            public int[] SlabValue = new int[0], SlabFirst = new int[0];
            public float AppliedY = float.NaN, AppliedCut = float.NaN;
        }
        private readonly Dictionary<(int, int), ModelMapPage> _modelPages = new Dictionary<(int, int), ModelMapPage>();
        private readonly ModelMap.Page _modelPageScratch = new ModelMap.Page();
        private readonly List<Vector3> _modelVertices = new List<Vector3>(), _modelNormals = new List<Vector3>();
        private readonly List<Vector2> _modelUVs = new List<Vector2>();
        private readonly List<(int Start, int Count, int Band)> _modelRuns = new List<(int, int, int)>();
        private readonly List<(int, int)> _modelWanted = new List<(int, int)>(), _modelGone = new List<(int, int)>();
        private readonly Dictionary<ulong, Material[]> _modelMaterialSets = new Dictionary<ulong, Material[]>();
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
                new ConfigDescription("Stage model map: terrain more than this many metres above you is cut away so you can see where you are.",
                    new AcceptableValueRange<float>(2f, 400f)));
        }

        // The stage survey (auto-check) maps with the grid, so it pauses the model.
        private bool _modelMapSuspended;
        private bool ModelMapActive => _modelMap != null && _minimapStageModels != null && _minimapStageModels.Value && !_modelMapSuspended;

        // Called when a stage is detected: drop the old model, start loading this one.
        private void LoadStageModel(string scene)
        {
            ClearModelPages();
            _modelMap = null; _modelMapScene = null; _modelMapLoad = null; _modelMapLoadScene = null;
            if (string.IsNullOrEmpty(scene)) { _modelMapStatus = "no scene"; return; }
            string path = ModelMapPath(scene);
            if (!File.Exists(path)) { _modelMapStatus = scene + ": no model (run the model scan)"; return; }
            _modelMapLoadScene = scene;
            _modelMapLoadWatch = System.Diagnostics.Stopwatch.StartNew();
            _modelMapStatus = scene + ": loading";
            _modelMapLoad = Task.Run(() => ModelMap.Load(path));
        }

        private void PollStageModel()
        {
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
            _modelMap = task.Result; _modelMapScene = scene;
            _modelMapStatus = scene + ": " + _modelMap.SourceTriangles + " model triangles -> " + _modelMap.Triangles + " map triangles, " + _modelMap.PageCount + " pages, ready in " +
                _modelMapLoadWatch.Elapsed.TotalSeconds.ToString("F2") + "s";
            Logger.LogInfo("[MINIMAP] Stage model " + _modelMapStatus);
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
        private void UpdateModelMap(Vector3 player, float radius)
        {
            if (!_modelMapRoot)
            {
                _modelMapRoot = new GameObject("SecondChanceStageModelMap");
                _modelMapRoot.transform.SetParent(_minimapPointsHolder, false);
            }
            _modelMapRoot.SetActive(true);
            float vertical = _minimapHolographicStyle ? MapElevation.VerticalScale : MinimapVerticalScale;
            var scale = new Vector3(MinimapWorldScale, vertical, MinimapWorldScale);
            if (_modelMapRoot.transform.localScale != scale) { _modelMapRoot.transform.localScale = scale; _minimapSceneVersion++; }
            bool discovered = _nativeTerrainContours.UpdateDiscovery(player, _minimapRevealRadius.Value, null);
            _modelWatch.Restart();
            float cut = _minimapModelCutAbove != null ? _minimapModelCutAbove.Value : 12f;
            // Which pages should show: those touching the view circle whose
            // discovered cells changed. Checked 5 times a second, or at once
            // when the fog of war opened.
            if (discovered || Time.time >= _modelNextScan)
            {
                _modelNextScan = Time.time + 0.2f;
                _modelWanted.Clear();
                float reach = radius + ModelMap.PageSize;
                int px0 = Mathf.FloorToInt((player.x - radius) / ModelMap.PageSize), px1 = Mathf.FloorToInt((player.x + radius) / ModelMap.PageSize);
                int pz0 = Mathf.FloorToInt((player.z - radius) / ModelMap.PageSize), pz1 = Mathf.FloorToInt((player.z + radius) / ModelMap.PageSize);
                for (int px = px0; px <= px1; px++)
                    for (int pz = pz0; pz <= pz1; pz++)
                    {
                        if (!_modelMap.HasPage(px, pz)) continue;
                        float dx = Mathf.Max(0f, Mathf.Max(px * ModelMap.PageSize - player.x, player.x - (px + 1) * ModelMap.PageSize));
                        float dz = Mathf.Max(0f, Mathf.Max(pz * ModelMap.PageSize - player.z, player.z - (pz + 1) * ModelMap.PageSize));
                        if (dx * dx + dz * dz > radius * radius) continue;
                        int mask = KnownMask(px, pz);
                        _modelPages.TryGetValue((px, pz), out var page);
                        if (page == null ? mask != 0 : page.Mask != mask) _modelWanted.Add((px, pz));
                        else if (page != null && !page.Object.activeSelf) { page.Object.SetActive(true); _minimapSceneVersion++; }
                    }
                // Nearest first, so the ground around the survivor shows first.
                _modelWanted.Sort((a, b) => PageDistance(a, player).CompareTo(PageDistance(b, player)));
                // Pages out of view are hidden; far ones are freed.
                _modelGone.Clear();
                foreach (var pair in _modelPages)
                {
                    float d = Mathf.Sqrt(PageDistance(pair.Key, player));
                    if (d > reach + 200f) _modelGone.Add(pair.Key);
                    else if (d > reach && pair.Value.Object.activeSelf) { pair.Value.Object.SetActive(false); _minimapSceneVersion++; }
                }
                foreach (var key in _modelGone) { DestroyModelPage(_modelPages[key]); _modelPages.Remove(key); }
            }
            // Build pages within the slice budget (more after a stage load).
            double budget = _minimapCatchUpBuilds > 0 || _modelPages.Count == 0 ? MinimapCatchUpBudgetMs : 2.0;
            while (_modelWanted.Count > 0 && _modelWatch.Elapsed.TotalMilliseconds < budget)
            {
                var key = _modelWanted[0]; _modelWanted.RemoveAt(0);
                BuildModelPage(key.Item1, key.Item2, KnownMask(key.Item1, key.Item2), player.y, cut);
            }
            // Height colours and the cut follow the survivor without rebuilding.
            float y = Mathf.Round(player.y * 2f) / 2f;
            foreach (var page in _modelPages.Values)
                if (page.Object.activeSelf && (page.AppliedY != y || page.AppliedCut != cut)) ApplyModelRuns(page, y, cut);
            double ms = _modelWatch.Elapsed.TotalMilliseconds;
            _modelBuildMs += ms; if (ms > _modelWorstSliceMs) _modelWorstSliceMs = ms;
        }
        private static float PageDistance((int, int) key, Vector3 p)
        {
            float cx = (key.Item1 + 0.5f) * ModelMap.PageSize - p.x, cz = (key.Item2 + 0.5f) * ModelMap.PageSize - p.z;
            return cx * cx + cz * cz;
        }
        // Discovered cells of a page that have model triangles (bit z*4+x).
        private int KnownMask(int px, int pz)
        {
            int occupied = _modelMap.OccupiedCells(px, pz), mask = 0;
            for (int i = 0; i < ModelMap.PageCells * ModelMap.PageCells; i++)
                if ((occupied & 1 << i) != 0 && _nativeTerrainContours.IsKnownCell(px * ModelMap.PageCells + i % ModelMap.PageCells, pz * ModelMap.PageCells + i / ModelMap.PageCells))
                    mask |= 1 << i;
            return mask;
        }

        private void BuildModelPage(int px, int pz, int mask, float playerY, float cut)
        {
            var data = _modelPageScratch;
            int baseX = px * ModelMap.PageCells, baseZ = pz * ModelMap.PageCells;
            _modelMap.BuildPage(px, pz, (x, z) => (mask & 1 << ((z - baseZ) * ModelMap.PageCells + (x - baseX))) != 0, data);
            if (!_modelPages.TryGetValue((px, pz), out var page))
            {
                page = new ModelMapPage { Object = new GameObject("SecondChanceModelPage_" + px + "_" + pz), Mesh = new Mesh() };
                page.Object.transform.SetParent(_modelMapRoot.transform, false);
                page.Mesh.indexFormat = IndexFormat.UInt32;
                page.Object.AddComponent<MeshFilter>().sharedMesh = page.Mesh;
                page.Renderer = page.Object.AddComponent<MeshRenderer>();
                page.Renderer.shadowCastingMode = ShadowCastingMode.Off; page.Renderer.receiveShadows = false;
                _modelPages.Add((px, pz), page);
            }
            page.Mask = mask; page.Triangles = data.TriangleCount;
            page.SlabValue = data.SlabValue.ToArray(); page.SlabFirst = data.SlabFirstTriangle.ToArray();
            int n = data.TriangleCount * 3;
            if (n == 0)
            {
                page.Mesh.Clear(); page.Renderer.enabled = false; page.Object.SetActive(true);
                _modelPagesBuilt++; _minimapSceneVersion++;
                return;
            }
            _modelVertices.Clear(); _modelNormals.Clear(); _modelUVs.Clear();
            for (int i = 0; i < n; i++)
            {
                _modelVertices.Add(new Vector3(data.Vertices[i * 3], data.Vertices[i * 3 + 1], data.Vertices[i * 3 + 2]));
                _modelNormals.Add(new Vector3(data.Normals[i * 3], data.Normals[i * 3 + 1], data.Normals[i * 3 + 2]));
                _modelUVs.Add(Vector2.zero);
            }
            if (_modelIdentity.Length < n) { _modelIdentity = new int[Mathf.Max(n, _modelIdentity.Length * 2)]; for (int i = 0; i < _modelIdentity.Length; i++) _modelIdentity[i] = i; }
            page.Mesh.Clear();
            page.Mesh.SetVertices(_modelVertices); page.Mesh.SetNormals(_modelNormals); page.Mesh.SetUVs(0, _modelUVs);
            page.Mesh.SetIndexBufferParams(n, IndexFormat.UInt32);
            page.Mesh.SetIndexBufferData(_modelIdentity, 0, 0, n, MeshUpdateFlags.DontValidateIndices);
            page.Mesh.subMeshCount = 1;
            page.Mesh.SetSubMesh(0, new SubMeshDescriptor(0, n), MeshUpdateFlags.DontRecalculateBounds);
            page.Mesh.RecalculateBounds();
            page.AppliedY = float.NaN;
            ApplyModelRuns(page, Mathf.Round(playerY * 2f) / 2f, cut);
            page.Object.SetActive(true);
            _modelPagesBuilt++;
            _minimapSceneVersion++;
        }

        private const MeshUpdateFlags RunFlags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
        private void ApplyModelRuns(ModelMapPage page, float playerY, float cut)
        {
            page.AppliedY = playerY; page.AppliedCut = cut;
            ModelMap.Runs(page.SlabValue, page.SlabFirst, page.Triangles, playerY, cut, _modelRuns);
            if (_modelRuns.Count == 0) { page.Renderer.enabled = false; _minimapSceneVersion++; return; }
            ulong key = (ulong)_modelRuns.Count;
            foreach (var run in _modelRuns) key = key * 16 + (ulong)run.Band;
            if (!_modelMaterialSets.TryGetValue(key, out var materials))
            {
                materials = new Material[_modelRuns.Count];
                for (int i = 0; i < materials.Length; i++) materials[i] = _minimapTerrainMaterials[MapElevation.FillMaterial + _modelRuns[i].Band];
                _modelMaterialSets.Add(key, materials);
            }
            page.Mesh.subMeshCount = _modelRuns.Count;
            for (int i = 0; i < _modelRuns.Count; i++)
                page.Mesh.SetSubMesh(i, new SubMeshDescriptor(_modelRuns[i].Start, _modelRuns[i].Count), RunFlags);
            page.Renderer.sharedMaterials = materials;
            page.Renderer.enabled = true;
            _minimapSceneVersion++;
        }

        private static void DestroyModelPage(ModelMapPage page)
        {
            if (page.Object) Destroy(page.Object);
            if (page.Mesh) Destroy(page.Mesh);
        }
        private void ClearModelPages()
        {
            foreach (var page in _modelPages.Values) DestroyModelPage(page);
            _modelPages.Clear(); _modelWanted.Clear();
            _modelPagesBuilt = 0; _modelBuildMs = 0; _modelWorstSliceMs = 0;
            ShowModelMap(false);
        }

        private string ModelMapReport()
        {
            int active = 0, shown = 0;
            foreach (var page in _modelPages.Values) if (page.Object && page.Object.activeSelf) { active++; if (page.Renderer.enabled) shown += page.Triangles; }
            return "Stage model map " + (_minimapStageModels == null || _minimapStageModels.Value ? "on" : "off") + (ModelMapActive ? " (drawing)" : "") +
                " | " + _modelMapStatus + " | pages built " + _modelPagesBuilt + ", held " + _modelPages.Count + ", showing " + active + " (" + shown + " triangles), waiting " + _modelWanted.Count +
                " | CPU " + _modelBuildMs.ToString("F0") + "ms total, worst frame " + _modelWorstSliceMs.ToString("F2") + "ms | cut above " + (_minimapModelCutAbove != null ? _minimapModelCutAbove.Value : 12f) + "m";
        }

        [ConCommand(commandName = "sc_map_model", flags = ConVarFlags.SenderMustBeServer,
            helpText = "Stage model map: sc_map_model on|off (saved), reload (load this stage's model again), cut <metres>. No argument reports.")]
        private static void CCMapModel(ConCommandArgs args)
        {
            if (_instance == null) return;
            var p = _instance;
            string action = args.Count >= 1 ? args[0].ToLowerInvariant() : "";
            if (action == "on" || action == "off") { if (p._minimapStageModels != null) p._minimapStageModels.Value = action == "on"; }
            else if (action == "reload") p.LoadStageModel(SceneCatalog.mostRecentSceneDef ? SceneCatalog.mostRecentSceneDef.cachedName : null);
            else if (action == "cut" && args.Count >= 2 && float.TryParse(args[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float metres))
            { if (p._minimapModelCutAbove != null) p._minimapModelCutAbove.Value = metres; }
            Debug.Log("[MINIMAP] " + p.ModelMapReport());
        }
    }
}

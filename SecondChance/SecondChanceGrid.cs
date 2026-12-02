using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using RoR2;
using UnityEngine;
using P = SecondChance.TerrainContours.Point;

namespace SecondChance
{
    // Grid map (phase 2): published floor faces are resampled on a 1m grid
    // (FloorGrid) and the renderer draws smooth 1m quads instead of the raw
    // collision triangles. Style "Triangles" keeps the previous drawing.
    public sealed partial class SecondChancePlugin
    {
        private ConfigEntry<string> _minimapStyle;
        private readonly FloorGrid _floorGrid = new FloorGrid();
        private readonly HashSet<(int, int)> _gridCellsSeen = new HashSet<(int, int)>();
        private readonly List<(P A, P B, P C)> _gridFaces = new List<(P, P, P)>();
        private readonly List<NativeTerrainContours.Face> _gridSubmit = new List<NativeTerrainContours.Face>();
        private bool GridStyle => _minimapStyle == null || _minimapStyle.Value == "Grid";

        private void BindGridConfig()
        {
            _minimapStyle = Config.Bind("Minimap", "Style", "Grid",
                new ConfigDescription("Floor drawing: Grid (smooth 1m grid, cleaner shapes) or Triangles (raw collision triangles, the previous look).",
                    new AcceptableValueList<string>("Grid", "Triangles")));
            _minimapStyle.SettingChanged += (_, __) => { _floorGrid.Clear(); _minimapMeshDirty = true; _minimapSceneVersion++; };
            BindCutawayConfig();
            _minimapRoofHeight = Config.Bind("Minimap", "HideRoofsAbove", 20f,
                new ConfigDescription("Grid map: terrain more than this many metres above you is hidden where there is floor under it (cave roofs, overhangs), so the floor shows. 0 turns this off.",
                    new AcceptableValueRange<float>(0f, 200f)));
            _minimapRoofHeight.SettingChanged += (_, __) => { _minimapMeshDirty = true; _minimapSceneVersion++; };
        }
        private ConfigEntry<float> _minimapRoofHeight;
        private ConfigEntry<bool> _minimapCutawayWindow;
        // Grid style never uses the cutaway window: HideRoofsAbove already clears
        // overhead terrain, and live (v0.7.49 A/B, Abyssal) the window's camera
        // left a crimson wedge where the floor below the ledge should be.
        private bool CutawayWindow => !GridStyle && (_minimapCutawayWindow == null || _minimapCutawayWindow.Value);
        private void BindCutawayConfig()
        {
            _minimapCutawayWindow = Config.Bind("Minimap", "CutawayWindow", true,
                "Triangles style only: show the round cutaway window around your arrow, which hides terrain more than 12m above you. The Grid style uses HideRoofsAbove instead.");
            _minimapCutawayWindow.SettingChanged += (_, __) => { _minimapSceneVersion++; };
        }

        [ConCommand(commandName = "sc_cutaway", flags = ConVarFlags.SenderMustBeServer,
            helpText = "Minimap cutaway window around the arrow: sc_cutaway on|off (saved to config). No argument reports status.")]
        private static void CCCutaway(ConCommandArgs args)
        {
            if (_instance == null || _instance._minimapCutawayWindow == null) return;
            if (args.Count == 1)
            {
                string value = args[0].ToLowerInvariant();
                if (value == "on") _instance._minimapCutawayWindow.Value = true;
                else if (value == "off") _instance._minimapCutawayWindow.Value = false;
            }
            Debug.Log("[MINIMAP] Cutaway window " + (_instance._minimapCutawayWindow.Value ? "on" : "off") +
                (_instance.GridStyle ? " (not used in Grid style)" : "") + " | " + _instance._minimapRouteWindow.Describe());
        }
        private float RoofAbove(float playerY) =>
            _minimapRoofHeight == null || _minimapRoofHeight.Value <= 0 ? float.PositiveInfinity : playerY + _minimapRoofHeight.Value;

        [ConCommand(commandName = "sc_map_edges", flags = ConVarFlags.SenderMustBeServer,
            helpText = "Diagnostics: sc_map_edges thin|rescue on|off toggles a floor-edge rule and rebuilds the grid. No argument reports.")]
        private static void CCMapEdges(ConCommandArgs args)
        {
            if (_instance == null) return;
            var g = _instance._floorGrid;
            if (args.Count == 2)
            {
                bool on = args[1].ToLowerInvariant() == "on";
                string rule = args[0].ToLowerInvariant();
                if (rule == "thin") g.KeepThin = on; else if (rule == "rescue") g.Rescue = on;
                g.Clear(); _instance._gridSubmitted.Clear(); _instance._gridSignatures.Clear();
            }
            Debug.Log("[MINIMAP] Edge rules thin " + (g.KeepThin ? "on" : "off") + " rescue " + (g.Rescue ? "on" : "off"));
        }
        // Diagnostics (v0.7.88): tells "walls drawn but dark" from "no walls" in
        // the tilted view's black patches. 0 hides walls, 1 normal, 2 draws them
        // in the bright outline colour of their band. 3 draws only the outline walls and
        // 4 only the step walls, both bright (v0.7.116, arch lip line).
        private static int _gridWallMode = 1;
        [ConCommand(commandName = "sc_map_walls", flags = ConVarFlags.SenderMustBeServer,
            helpText = "Diagnostics: sc_map_walls 0|1|2|3|4 hides, draws, highlights all, highlights outline walls only, or step walls only.")]
        private static void CCMapWalls(ConCommandArgs args)
        {
            if (_instance == null) return;
            if (args.Count == 1 && int.TryParse(args[0], out int mode)) _gridWallMode = mode;
            _instance._gridOutlineKey = (-1, 0f); _instance._gridStepWallVersion = -1; _instance._minimapMeshDirty = true; _instance._minimapSceneVersion++;
            Debug.Log("[MINIMAP] Walls mode " + _gridWallMode);
        }
        [ConCommand(commandName = "sc_map_style", flags = ConVarFlags.SenderMustBeServer,
            helpText = "Minimap floor drawing: sc_map_style grid|triangles (saved to config). No argument reports status.")]
        private static void CCMapStyle(ConCommandArgs args)
        {
            if (_instance == null || _instance._minimapStyle == null) return;
            if (args.Count == 1)
            {
                string value = args[0].ToLowerInvariant();
                if (value == "grid") _instance._minimapStyle.Value = "Grid";
                else if (value == "triangles") _instance._minimapStyle.Value = "Triangles";
            }
            var g = _instance._floorGrid;
            Debug.Log("[MINIMAP] Style " + _instance._minimapStyle.Value + " | grid cells " + g.CellCount + " resampled total " + g.ResampledCells +
                " patches " + g.Components + " dropped islands " + g.DroppedIslands + " filled holes " + g.FilledHoles + " hidden roof samples " + g.HiddenRoofSamples + " analysis v" + g.Version + " retained cells " + _instance._gridRetainedCells + " outline reused " + g.OutlineReused + " walls " + _instance._gridWallQuads + " publications retained " + _instance._nativeTerrainContours.RetainedPublications +
                " | map build CPU last " + _instance._minimapLastMeshBuildMs.ToString("F1") + "ms worst " + _instance._minimapWorstMeshBuildMs.ToString("F1") +
                "ms worst slice " + _instance._minimapWorstSliceMs.ToString("F2") + "ms | phases publish/sample/analyse/faces/outline last " + _instance.PhaseText(_instance._gridPhaseMs) + " worst " + _instance.PhaseText(_instance._gridPhaseWorstMs) + " ms (6th: outline chain) | longest slice per phase " + _instance.PhaseText(_instance._gridStepWorstMs) + " ms | worst slice with a GC " + _instance._gridGcWorstMs.ToString("F2") + "ms | longest single step " + _instance._minimapWorstStepMs.ToString("F2") + "ms in " + _instance._minimapWorstStepStage +
                " | faces: resubmit " + _instance._facesResubmits + " cells " + _instance._facesResubmitMs.ToString("F0") + "ms, build " + _instance._facesBuilds + " cells " + _instance._facesBuildMs.ToString("F0") + "ms, submit " + _instance._facesSubmits + " cells " + _instance._facesSubmitMs.ToString("F0") + "ms (build split: fields " + (g.FieldTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("F0") + "ms, marching " + (g.MarchTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency).ToString("F0") + "ms)");
        }

        private IEnumerable<int> BuildGridSurfaces(Vector3 playerPosition, float visibleRadius)
        {
            // 1) Resample every changed published cell; null keeps the previous samples.
            // The visitor cannot yield, so changed cells are copied and sampled
            // afterwards in small staged steps (a dense cell stalled ~100ms).
            _gridCellsSeen.Clear();
            _floorGrid.PlayerY = playerPosition.y;
            _floorGrid.PlayerZ = playerPosition.z;
            var changed = _gridChanged; changed.Clear();
            if (_mapCacheDeferred.Count > 0 && !_nativeTerrainContours.ScanPending)
            {
                foreach (var key in _mapCacheDeferred) _nativeTerrainContours.Republish(key.Item1, key.Item2);
                _mapCacheDeferred.Clear();
            }
            // Cells are chosen by centre distance, which left a 12m stair-step
            // edge at the rim (expanded view: radius 240m = the disc edge). Add
            // half a cell diagonal so every cell touching the circle is drawn and
            // the round panel mask, not the cell grid, shapes the edge (v0.7.82).
            float cellReach = visibleRadius + TerrainExploration.CellSize * 0.7072f;
            foreach (int step in Timed(_nativeTerrainContours.BuildVisibleSurfaces(playerPosition, cellReach, (x, z, faces) =>
            {
                _gridCellsSeen.Add((x, z));
                // No faces yet (the stage scan has not reached this cell): draw
                // the samples remembered from an earlier visit until it does.
                if (faces == null) { if (!_floorGrid.HasCell(x, z)) ImportStoredCell(x, z, 0); return; }
                // While the scan loads, a cell's faces may be partial: draw its saved
                // samples instead and check them once the scan is done (v0.7.134;
                // live v0.7.133 drew 108 of 516 cells after a teleport).
                bool loading = _nativeTerrainContours.ScanPending;
                if (loading && !_floorGrid.HasCell(x, z) && _mapCells.TryGet(x, z, out var saved) &&
                    (faces.Count == 0 || saved.Hash != FaceHash(faces)) && ImportStoredCell(x, z, 0))
                { _mapCacheDeferred.Add((x, z)); return; }
                if (faces.Count == 0)
                {
                    if (_mapCacheImported.Contains((x, z)) && loading) { _mapCacheDeferred.Add((x, z)); return; }
                    // While the scan loads, an empty cell may only be unread so far:
                    // keep its saved samples (live v0.7.131: 593 saved cells fell to 302).
                    _floorGrid.RemoveCell(x, z); _mapCacheImported.Remove((x, z));
                    if (!_nativeTerrainContours.ScanPending) _mapCells.Remove(x, z);
                    return;
                }
                // Every build re-publishes every visible cell; re-sample only
                // cells whose faces actually changed.
                ulong hash = FaceHash(faces);
                if (_floorGrid.Unchanged(x, z, hash))
                {
                    // A saved cell whose real faces arrived and match: confirmed.
                    if (!loading && _mapCacheImported.Remove((x, z))) _mapCells.Verified++;
                    return;
                }
                _gridSourceFaces[(x, z)] = faces; // For sc_dump_floor.
                // Same faces as a cell sampled before (on screen earlier, or saved
                // on disk from a previous visit): reuse its samples.
                if (ImportStoredCell(x, z, hash)) return;
                // A cell drawn from the cache keeps it while the stage scan is still
                // loading: its faces may be partial (a collider not read yet). It is
                // published again once the scan is done (v0.7.126).
                if (_mapCacheImported.Contains((x, z)) && _nativeTerrainContours.ScanPending) { _mapCacheDeferred.Add((x, z)); return; }
                // The published list is never changed after publication, so it
                // is kept as is (v0.7.86: a teleport copied ~1200 cells here, and
                // the live GC pause kept landing in this phase).
                changed.Add((x, z, hash, faces));
            }), 0))
                yield return step;
            foreach (int step in Timed(SampleCells(changed), 1)) yield return step;
            // Cells that left the view radius leave the grid.
            var stale = _gridStale; stale.Clear();
            foreach (var key in _floorGrid.CellKeys) if (!_gridCellsSeen.Contains(key)) stale.Add(key);
            foreach (var key in stale) { _floorGrid.RemoveCell(key.Item1, key.Item2); _gridSourceFaces.Remove(key); }
            // 2) Pinholes, patches and islands across the whole view.
            foreach (int step in Timed(_floorGrid.AnalyzeSteps(), 2)) yield return step;
            // 3) Smooth quads per cell; the renderer re-uploads only changed cells.
            foreach (int step in Timed(SubmitGridCells(playerPosition), 3)) yield return step;
        }
        private IEnumerable<int> SampleCells(List<(int X, int Z, ulong Hash, IReadOnlyList<NativeTerrainContours.Face> Faces)> changed)
        {
            foreach (var cell in changed)
            {
                foreach (int step in _floorGrid.SetCellSteps(cell.X, cell.Z, Faces(cell.Faces), cell.Hash)) yield return step;
                _mapCacheImported.Remove((cell.X, cell.Z));
                if (_floorGrid.TryGetSamples(cell.X, cell.Z, out ulong hash, out float[] heights, out int[] start))
                    _mapCells.Put(cell.X, cell.Z, hash, heights, start);
            }
        }
        // Restores a remembered cell; hash 0 accepts any (no faces to compare yet).
        private bool ImportStoredCell(int x, int z, ulong hash)
        {
            if (!MapCacheEnabled || !_mapCells.TryGet(x, z, out var e) || (hash != 0 && e.Hash != hash)) return false;
            _floorGrid.ImportCell(x, z, e.Heights, e.Start, e.Hash);
            if (hash == 0) _mapCacheImported.Add((x, z)); else _mapCacheImported.Remove((x, z));
            if (hash != 0) _mapCells.Hits++; else _mapCells.Imports++;
            return true;
        }
        private readonly List<(int X, int Z, ulong Hash, IReadOnlyList<NativeTerrainContours.Face> Faces)> _gridChanged = new List<(int, int, ulong, IReadOnlyList<NativeTerrainContours.Face>)>();
        private readonly List<(int, int)> _gridStale = new List<(int, int)>();
        // CPU per build phase, measured inside MoveNext only (frames between
        // slices excluded): publish, sample, analyse, faces, outline.
        // Index 5 is the outline chaining (one synchronous call). _gridStepWorstMs
        // keeps the longest single slice per phase (live v0.7.65: a 50ms slice).
        private double _gridGcWorstMs;
        private static readonly string[] GridPhaseNames = { "grid publish", "grid sample", "grid analyse", "grid faces", "grid outline", "grid chain" };
        private readonly double[] _gridPhaseMs = new double[6], _gridPhaseWorstMs = new double[6], _gridStepWorstMs = new double[6];
        private void RecordPhase(int phase, double ms)
        {
            _gridPhaseMs[phase] = ms; if (ms > _gridPhaseWorstMs[phase]) _gridPhaseWorstMs[phase] = ms;
            if (ms > _gridStepWorstMs[phase]) _gridStepWorstMs[phase] = ms;
        }
        private IEnumerable<int> Timed(IEnumerable<int> steps, int phase)
        {
            var watch = new System.Diagnostics.Stopwatch(); double total = 0;
            using (var e = steps.GetEnumerator())
            {
                while (true)
                {
                    _minimapBuildStage = GridPhaseNames[phase];
                    int gcBefore = System.GC.CollectionCount(0);
                    watch.Restart(); bool more = e.MoveNext(); watch.Stop();
                    total += watch.Elapsed.TotalMilliseconds;
                    // Slices that contained a collection, kept apart so a GC pause
                    // is told from real work (v0.7.75).
                    if (System.GC.CollectionCount(0) != gcBefore && watch.Elapsed.TotalMilliseconds > _gridGcWorstMs) _gridGcWorstMs = watch.Elapsed.TotalMilliseconds;
                    if (watch.Elapsed.TotalMilliseconds > _gridStepWorstMs[phase]) _gridStepWorstMs[phase] = watch.Elapsed.TotalMilliseconds;
                    if (!more) break;
                    yield return e.Current;
                }
            }
            _gridPhaseMs[phase] = total; if (total > _gridPhaseWorstMs[phase]) _gridPhaseWorstMs[phase] = total;
        }
        private string PhaseText(double[] values)
        {
            var parts = new string[values.Length];
            for (int i = 0; i < values.Length; i++) parts[i] = values[i].ToString("F0");
            return string.Join("/", parts);
        }
        private IEnumerable<int> SubmitGridCells(Vector3 playerPosition)
        {
            float roofAbove = RoofAbove(playerPosition.y);
            // Steady state (no cell changed, same height context): the renderer
            // already holds exactly these quads, so keep them without rebuilding,
            // re-hashing and re-classifying every face (v0.7.52 power saving).
            int layers = _walkableLayers.Ready && _minimapSurfaceRenderer.OffLayer != null ? _walkableLayers.Version : -1;
            var context = (0, Mathf.Round(playerPosition.y), layers);
            bool sameContext = context.Equals(_gridSubmitContext);
            if (_gridSubmitted.Count > _gridCellsSeen.Count)
            {
                var gone = new List<(int, int)>();
                foreach (var key in _gridSubmitted.Keys) if (!_gridCellsSeen.Contains(key)) gone.Add(key);
                foreach (var key in gone) { _gridSubmitted.Remove(key); _gridSignatures.Remove(key); }
            }
            if (!sameContext) _floorGrid.HiddenRoofSamples = 0;
            _gridSubmitContext = context;
            int retained = 0;
            foreach (var key in _gridCellsSeen)
            {
                // Same quads as last submitted (cheap hash), same height context:
                // the renderer keeps its page without re-stamping and re-classifying.
                if (sameContext && _floorGrid.Version == _gridSubmitVersion && _gridSubmitted.ContainsKey(key) && _minimapSurfaceRenderer.Holds(key.Item1, key.Item2))
                {
                    _minimapSurfaceRenderer.Submit(key.Item1, key.Item2, null, playerPosition.y, MinimapWorldScale, MapElevation.VerticalScale);
                    if ((++retained & 63) == 0) yield return 0;
                    continue;
                }
                // Not sampled yet (chunk still loading): retain what is displayed.
                if (!_floorGrid.HasCell(key.Item1, key.Item2))
                { _minimapSurfaceRenderer.Submit(key.Item1, key.Item2, null, playerPosition.y, MinimapWorldScale, MapElevation.VerticalScale); continue; }
                // Same fingerprint of the samples around the cell as last
                // submitted: same faces, so skip the fields and marching squares.
                ulong signature = _floorGrid.Signature(key.Item1, key.Item2, roofAbove, GridOutlineMinPatch);
                if (_gridSignatures.TryGetValue(key, out ulong lastSignature) && lastSignature == signature && _gridSubmitted.ContainsKey(key) && _minimapSurfaceRenderer.Holds(key.Item1, key.Item2))
                {
                    if (sameContext) _minimapSurfaceRenderer.Submit(key.Item1, key.Item2, null, playerPosition.y, MinimapWorldScale, MapElevation.VerticalScale);
                    else { _facesWatch.Restart(); _minimapSurfaceRenderer.Resubmit(key.Item1, key.Item2, playerPosition.y, MinimapWorldScale, MapElevation.VerticalScale); _facesResubmitMs += _facesWatch.Elapsed.TotalMilliseconds; _facesResubmits++; }
                    if ((++retained & 31) == 0) yield return 0;
                    continue;
                }
                _gridSignatures[key] = signature;
                yield return 0;
                _facesWatch.Restart();
                _floorGrid.CellFaces(key.Item1, key.Item2, _gridFaces, roofAbove, GridOutlineMinPatch);
                _facesBuildMs += _facesWatch.Elapsed.TotalMilliseconds; _facesBuilds++;
                ulong quadHash = QuadHash(_gridFaces);
                if (sameContext && _gridSubmitted.TryGetValue(key, out ulong previous) && previous == quadHash && _minimapSurfaceRenderer.Holds(key.Item1, key.Item2))
                {
                    _minimapSurfaceRenderer.Submit(key.Item1, key.Item2, null, playerPosition.y, MinimapWorldScale, MapElevation.VerticalScale);
                    retained++;
                    continue;
                }
                _gridSubmit.Clear();
                foreach (var f in _gridFaces)
                    _gridSubmit.Add(new NativeTerrainContours.Face {
                        A = new Vector3(f.A.X, f.A.Y, f.A.Z), B = new Vector3(f.B.X, f.B.Y, f.B.Z), C = new Vector3(f.C.X, f.C.Y, f.C.Z) });
                _facesWatch.Restart();
                _minimapSurfaceRenderer.Submit(key.Item1, key.Item2, _gridSubmit, playerPosition.y, MinimapWorldScale, MapElevation.VerticalScale);
                _facesSubmitMs += _facesWatch.Elapsed.TotalMilliseconds; _facesSubmits++;
                _gridSubmitted[key] = quadHash;
            }
            _gridRetainedCells = retained;
            _gridSubmitVersion = _floorGrid.Version;
        }
        // Where "grid faces" time goes (v0.7.103 diagnostics, reported by sc_map_style).
        private readonly System.Diagnostics.Stopwatch _facesWatch = new System.Diagnostics.Stopwatch();
        private double _facesResubmitMs, _facesBuildMs, _facesSubmitMs; private int _facesResubmits, _facesBuilds, _facesSubmits;
        private static ulong QuadHash(List<(P A, P B, P C)> faces)
        {
            ulong hash = 14695981039346656037UL ^ (ulong)faces.Count;
            unchecked
            {
                foreach (var f in faces)
                {
                    hash = (hash ^ (uint)f.A.X.GetHashCode()) * 1099511628211UL; hash = (hash ^ (uint)f.A.Y.GetHashCode()) * 1099511628211UL;
                    hash = (hash ^ (uint)f.A.Z.GetHashCode()) * 1099511628211UL; hash = (hash ^ (uint)f.B.Y.GetHashCode()) * 1099511628211UL;
                    hash = (hash ^ (uint)f.C.Y.GetHashCode()) * 1099511628211UL;
                }
            }
            return hash;
        }
        private readonly Dictionary<(int, int), IReadOnlyList<NativeTerrainContours.Face>> _gridSourceFaces = new Dictionary<(int, int), IReadOnlyList<NativeTerrainContours.Face>>();
        private int _gridSubmitVersion = -1;
        private readonly Dictionary<(int, int), ulong> _gridSignatures = new Dictionary<(int, int), ulong>();
        private readonly Dictionary<(int, int), ulong> _gridSubmitted = new Dictionary<(int, int), ulong>();
        private (int, float, int) _gridSubmitContext = (-1, float.NaN, -1);
        private int _gridRetainedCells;
        // Collider floors cover the whole view in Grid style: ray scans only feed
        // the fallback, which the last build did not need anywhere.
        private bool LegacyScansIdle => GridStyle && _minimapHolographicStyle && _nativeTerrainContours != null &&
            _nativeTerrainContours.FallbackCellsDrawn == 0 && _nativeTerrainContours.FallbackCellsSkipped > 0;

        private static ulong FaceHash(IReadOnlyList<NativeTerrainContours.Face> faces)
        {
            // Order-independent (v0.7.124): a sum of mixed per-face hashes, as the
            // disk cache compares faces across game sessions, where colliders may
            // be scanned in another order. Sampling ignores face order anyway.
            // Each coordinate's own bits, not Vector3's xor-shifted hash.
            ulong hash = 14695981039346656037UL ^ (ulong)faces.Count;
            unchecked
            {
                foreach (var f in faces)
                {
                    ulong h = 14695981039346656037UL;
                    h = (h ^ (uint)f.A.x.GetHashCode()) * 1099511628211UL; h = (h ^ (uint)f.A.y.GetHashCode()) * 1099511628211UL; h = (h ^ (uint)f.A.z.GetHashCode()) * 1099511628211UL;
                    h = (h ^ (uint)f.B.x.GetHashCode()) * 1099511628211UL; h = (h ^ (uint)f.B.y.GetHashCode()) * 1099511628211UL; h = (h ^ (uint)f.B.z.GetHashCode()) * 1099511628211UL;
                    h = (h ^ (uint)f.C.x.GetHashCode()) * 1099511628211UL; h = (h ^ (uint)f.C.y.GetHashCode()) * 1099511628211UL; h = (h ^ (uint)f.C.z.GetHashCode()) * 1099511628211UL;
                    // splitmix64 finaliser, so summed faces do not cancel.
                    h ^= h >> 30; h *= 0xBF58476D1CE4E5B9UL; h ^= h >> 27; h *= 0x94D049BB133111EBUL; h ^= h >> 31;
                    hash += h;
                }
            }
            return hash == 0 ? 1 : hash; // 0 means "no input hash" in FloorGrid.
        }

        private static IEnumerable<(P, P, P)> Faces(IReadOnlyList<NativeTerrainContours.Face> faces)
        {
            foreach (var f in faces)
                yield return (new P(f.A.x, f.A.y, f.A.z), new P(f.B.x, f.B.y, f.B.z), new P(f.C.x, f.C.y, f.C.z));
        }
    }
}

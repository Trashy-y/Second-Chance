using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using RoR2;
using RoR2.Navigation;
using UnityEngine;

namespace SecondChance
{
    // Current-floor emphasis: the stage's AI ground-node graph decides which of
    // several stacked walkable levels the survivor is on; other stacked levels
    // render with dimmed fills. Optional visual: any failure disables only this.
    public sealed partial class SecondChancePlugin
    {
        private ConfigEntry<bool> _minimapDimOtherFloors;
        private readonly WalkableLayerField _walkableLayers = new WalkableLayerField();
        private NodeGraph _walkableGraph;
        private bool _walkableLayersFailed;

        private void BindWalkableLayerConfig()
        {
            _minimapDimOtherFloors = Config.Bind("Minimap", "DimOtherFloors", true,
                "Dim floors on stacked levels (bridges, overhangs, lower routes) that are not the level you are walking on. Uses the stage's ground-navigation graph.");
            _minimapDimOtherFloors.SettingChanged += (_, __) => { _minimapMeshDirty = true; _minimapSceneVersion++; };
            _minimapOpacity = Config.Bind("Minimap", "Opacity", 0.9f,
                new ConfigDescription("Map panel opacity. Lower values let the game show through (0.62 was the old default).",
                    new AcceptableValueRange<float>(0.3f, 1f)));
            BindOutlineConfig();
            BindGridConfig();
            BindMapCacheConfig();
            BindModelMapConfig();
            BindWholeStageConfig();
        }
        private ConfigEntry<float> _minimapOpacity;
        private ConfigEntry<bool> _minimapHeightContours;
        private ConfigEntry<bool> _minimapFlatView;
        private ConfigEntry<KeyCode> _minimapViewAngleKey;
        private void BindOutlineConfig()
        {
            _minimapFlatView = Config.Bind("Minimap", "FlatView", false,
                "Show the map straight down (flat, top-down) instead of the tilted 3D view.");
            _minimapViewAngleKey = Config.Bind("Minimap", "ViewAngleKey", KeyCode.Backslash,
                "Switch between the tilted 3D view and the flat top-down view.");
            _minimapHeightContours = Config.Bind("Minimap", "HeightContours", false,
                "Draw height contour lines in the expanded map. Off by default: floor-edge outlines show the stage's shape with far less clutter.");
            _minimapHeightContours.SettingChanged += (_, __) => { _minimapMeshDirty = true; _minimapSceneVersion++; };
        }

        // Stage-shape outlines: edges where walkable floor ends, coloured by height.
        private readonly FloorOutline _floorOutline = new FloorOutline();
        private const float MinimumOutlineLength = 8f;
        private IEnumerable<int> AppendFloorOutline(Vector3 playerPosition, float visibleRadius)
        {
            foreach (int step in _nativeTerrainContours.BuildFloorOutline(_floorOutline, playerPosition, visibleRadius, MinimumOutlineLength))
                yield return step;
            float halfWidth = Mathf.Clamp((_minimapCamera ? _minimapCamera.orthographicSize : 5f) * 0.0055f, 0.02f, 0.08f);
            int drawn = 0;
            foreach (var segment in _floorOutline.Segments)
            {
                if (drawn >= MaxOutlineSegments) break;
                var a = new Vector3(segment.A.X, segment.A.Y, segment.A.Z);
                var b = new Vector3(segment.B.X, segment.B.Y, segment.B.Z);
                float dx = (a.x + b.x) * 0.5f - playerPosition.x, dz = (a.z + b.z) * 0.5f - playerPosition.z;
                if (dx * dx + dz * dz > visibleRadius * visibleRadius) continue;
                Vector3 p0 = ScaleWorldPoint(a), p1 = ScaleWorldPoint(b);
                Vector3 direction = p1 - p0; direction.y = 0;
                if (direction.sqrMagnitude < 1e-8f) continue;
                Vector3 side = Vector3.Cross(direction.normalized, Vector3.up).normalized;
                _contourPositions.Clear(); _contourSides.Clear();
                _contourPositions.Add(p0); _contourPositions.Add(p1);
                _contourSides.Add(side); _contourSides.Add(side);
                int band = MapElevation.Band((a.y + b.y) * 0.5f - playerPosition.y);
                AppendContourRibbon(false, Vector3.up, halfWidth, MapElevation.ContourMaterial + band, 0.03f);
                if ((++drawn & 255) == 0) yield return 0;
            }
            _minimapOutlineSegments = drawn;
        }
        // Grid style: smooth straight-run outlines where each floor patch ends.
        private readonly List<(TerrainContours.Point A, TerrainContours.Point B)> _gridOutline = new List<(TerrainContours.Point, TerrainContours.Point)>();
        private (int, float) _gridOutlineKey = (-1, 0f);
        private IEnumerable<int> AppendGridOutline(Vector3 playerPosition, float visibleRadius)
        {
            // Outline only changes with the grid analysis or the roof height.
            float roof = RoofAbove(playerPosition.y);
            var key = (_floorGrid.Version, float.IsInfinity(roof) ? float.MaxValue : Mathf.Round(roof * 2f));
            if (!key.Equals(_gridOutlineKey))
            {
                foreach (int step in Timed(_floorGrid.OutlineSteps(_gridOutline, roof, GridOutlineMinPatch), 4)) yield return step;
                _minimapBuildStage = "grid chain";
                foreach (int step in Timed(FloorGrid.ChainSteps(_gridOutline, _gridOutlineLines, GridOutlineMinLength), 5)) yield return step;
                // Step walls only when the grid changes or the roof moves 4m
                // (v0.7.102): the outline key changes every 0.5m of height, and
                // redoing all step walls each time was the largest build cost
                // (957ms of 3.3s on Siren's Call).
                bool roofMoved = float.IsInfinity(roof) != float.IsInfinity(_gridStepWallRoof) ||
                    !float.IsInfinity(roof) && Mathf.Abs(roof - _gridStepWallRoof) > 4f;
                if (_floorGrid.Version != _gridStepWallVersion || roofMoved)
                {
                    _minimapBuildStage = "grid step walls";
                    foreach (int step in _floorGrid.StepWallSteps(_gridStepWalls, roof, StepWallMinDrop, false, true, GridOutlineMinPatch)) yield return step;
                    _gridStepWallVersion = _floorGrid.Version; _gridStepWallRoof = roof;
                }
                _gridOutlineKey = key;
                yield return 0;
            }
            float halfWidth = Mathf.Clamp((_minimapCamera ? _minimapCamera.orthographicSize : 5f) * 0.0045f, 0.015f, 0.06f);
            int drawn = 0;
            float r2 = visibleRadius * visibleRadius;
            _gridWallQuads = 0;
            _gridWallLog.Clear();
            _minimapBuildStage = "grid ribbons+walls";
            _ribbonWatch.Restart();
            foreach (var line in _gridOutlineLines)
            {
                if (drawn >= MaxOutlineSegments) break;
                if (RibbonSliceDue()) { yield return 0; _ribbonWatch.Restart(); }
                // One continuous ribbon per visible run; split where it leaves the view
                // or where its height band changes (each band has its own material).
                _contourPositions.Clear(); _contourSides.Clear();
                int band = -1;
                for (int i = 0; i <= line.Count; i++)
                {
                    bool flush = i == line.Count;
                    int pointBand = -1;
                    if (!flush)
                    {
                        var p = line[i];
                        float dx = p.X - playerPosition.x, dz = p.Z - playerPosition.z;
                        pointBand = dx * dx + dz * dz > r2 ? -1 : MapElevation.Band(p.Y - playerPosition.y);
                        flush = pointBand != band && _contourPositions.Count > 0;
                    }
                    if (flush)
                    {
                        if (_contourPositions.Count >= 2 && band >= 0)
                        {
                            OutlineSides();
                            AppendContourRibbon(false, Vector3.up, halfWidth, MapElevation.ContourMaterial + band, 0.03f);
                            drawn += _contourPositions.Count - 1;
                            if (RibbonSliceDue()) { yield return 0; _ribbonWatch.Restart(); }
                        }
                        // Keep the boundary point so band-split pieces still join.
                        var last = _contourPositions.Count > 0 ? _contourPositions[_contourPositions.Count - 1] : Vector3.zero;
                        bool keep = _contourPositions.Count > 0 && pointBand >= 0 && band >= 0;
                        _contourPositions.Clear(); _contourSides.Clear();
                        if (keep) _contourPositions.Add(last);
                    }
                    if (i == line.Count) break;
                    band = pointBand;
                    if (band >= 0) _contourPositions.Add(ScaleWorldPoint(new Vector3(line[i].X, line[i].Y, line[i].Z)));
                }
                // Walls from this edge down to the floor below it, so the tilted
                // view shows a cliff instead of the black background.
                for (int i = 1; i < line.Count && _gridWallMode != 0 && _gridWallMode != 4; i++)
                {
                    var p = line[i - 1]; var q = line[i];
                    float mx = (p.X + q.X) * 0.5f, mz = (p.Z + q.Z) * 0.5f;
                    float dx = mx - playerPosition.x, dz = mz - playerPosition.z;
                    if (dx * dx + dz * dz > r2) continue;
                    float ex = q.X - p.X, ez = q.Z - p.Z, length = Mathf.Sqrt(ex * ex + ez * ez);
                    if (length < 1e-3f) continue;
                    float nx = -ez / length, nz = ex / length, top = Mathf.Min(p.Y, q.Y);
                    // Look 1m out first, then further (v0.7.85): steep rock faces are
                    // not floor, so on Titanic Plains the ground lay several metres
                    // from a 25m ledge edge and the tilted view showed black gaps.
                    // Edges with no floor below still cost up to 40 lookups; they
                    // skipped the yield and made a 53ms step on Siren's Call (v0.7.105).
                    if (RibbonSliceDue()) { yield return 0; _ribbonWatch.Restart(); }
                    float below = float.NaN;
                    for (int reach = 1; reach <= WallReach && float.IsNaN(below); reach++)
                    {
                        below = _floorGrid.DrawnBelow(mx + nx * reach, mz + nz * reach, top, WallMinDrop, roof);
                        float other = _floorGrid.DrawnBelow(mx - nx * reach, mz - nz * reach, top, WallMinDrop, roof);
                        if (float.IsNaN(below) || !float.IsNaN(other) && other > below) below = other;
                    }
                    // Every edge considered, for sc_dump_floor (v0.7.89 diagnostics).
                    if (_gridWallLog.Count < 20000) _gridWallLog.Add(new Vector4(mx, mz, top, below));
                    if (float.IsNaN(below)) continue;
                    var a = new Vector3(p.X, p.Y, p.Z); var b = new Vector3(q.X, q.Y, q.Z);
                    var c = new Vector3(q.X, below, q.Z); var d = new Vector3(p.X, below, p.Z);
                    int wallBand = MapElevation.Band((top + below) * 0.5f - playerPosition.y);
                    int wallMaterial = (_gridWallMode >= 2 ? MapElevation.ContourMaterial : MapElevation.FillMaterial) + wallBand;
                    AppendMinimapSurface(a, b, c, wallMaterial, 0.02f, true);
                    AppendMinimapSurface(a, c, d, wallMaterial, 0.02f, true);
                    // Staged: live v0.7.72 drew 3337 walls in one go (21.6ms slice).
                    ++_gridWallQuads;
                    if (RibbonSliceDue()) { yield return 0; _ribbonWatch.Restart(); }
                }
            }
            // Cliffs inside one floor patch (a ramp joins top and ground), which
            // no outline edge marks (v0.7.92: Titanic Plains rock tops).
            int stepWalls = 0;
            // Floors are published a little past the visible radius; the skirts
            // at their rim must draw too.
            float stepR = visibleRadius + 12f, stepR2 = stepR * stepR;
            for (int i = 0; i < _gridStepWalls.Count && _gridWallMode != 0 && _gridWallMode != 3; i++)
            {
                var s = _gridStepWalls[i];
                float dx = (s.A.X + s.B.X) * 0.5f - playerPosition.x, dz = (s.A.Z + s.B.Z) * 0.5f - playerPosition.z;
                if (dx * dx + dz * dz > stepR2) continue;
                // Top edge tucked half a metre in, to the higher sample's centre
                // (v0.7.117): on a diagonal edge the 1m staircase of step walls
                // stood outside the floor's smooth edge, and the background
                // showed through as a black zigzag (Titanic Plains arch rock).
                // The base stays on the sample boundary to meet the lower floor.
                // A->B is a unit edge; its outward (downhill) side is (AB.z, AB.x).
                float ox = (s.B.Z - s.A.Z) * StepWallTopInset, oz = (s.B.X - s.A.X) * StepWallTopInset;
                // Tucked tops no longer meet at the staircase's corners (v0.7.119:
                // dark dots remained there), so the top edge also reaches the
                // same distance past each end and overlaps its neighbours.
                float lx = (s.B.X - s.A.X) * StepWallTopInset, lz = (s.B.Z - s.A.Z) * StepWallTopInset;
                var a = new Vector3(s.A.X - ox - lx, s.A.Y, s.A.Z - oz - lz); var b = new Vector3(s.B.X - ox + lx, s.B.Y, s.B.Z - oz + lz);
                var c = new Vector3(s.B.X, s.Below, s.B.Z); var d = new Vector3(s.A.X, s.Below, s.A.Z);
                int wallBand = MapElevation.Band((s.A.Y + s.Below) * 0.5f - playerPosition.y);
                int wallMaterial = (_gridWallMode >= 2 ? MapElevation.ContourMaterial : MapElevation.FillMaterial) + wallBand;
                AppendMinimapSurface(a, b, c, wallMaterial, 0.02f, true);
                AppendMinimapSurface(a, c, d, wallMaterial, 0.02f, true);
                ++stepWalls;
                if (RibbonSliceDue()) { yield return 0; _ribbonWatch.Restart(); }
            }
            _gridStepWallsDrawn = stepWalls;
            _minimapOutlineSegments = drawn;
        }
        private readonly List<(TerrainContours.Point A, TerrainContours.Point B, float Below)> _gridStepWalls = new List<(TerrainContours.Point, TerrainContours.Point, float)>();
        private int _gridStepWallsDrawn;
        private int _gridStepWallVersion = -1;
        private float _gridStepWallRoof = float.NaN;
        private const float StepWallMinDrop = 3f;
        // 0.5m (v0.7.117) left faint dots; 1m reaches the next sample's centre line.
        private const float StepWallTopInset = 1f;
        private const int GridOutlineMinPatch = 40;
        private const float WallMinDrop = 1.5f;
        private const int WallReach = 20;
        private int _gridWallQuads;
        // Time-based yields for the ribbon and wall loops (v0.7.114): count-based
        // yields let a 14.6ms step through on Siren's Call when many edges fell
        // outside the view or needed long floor searches.
        private readonly System.Diagnostics.Stopwatch _ribbonWatch = new System.Diagnostics.Stopwatch();
        private static readonly long RibbonSliceTicks = System.Diagnostics.Stopwatch.Frequency / 500; // 2ms
        private bool RibbonSliceDue()
        {
            return _ribbonWatch.ElapsedTicks >= RibbonSliceTicks;
        }
        private readonly List<Vector4> _gridWallLog = new List<Vector4>();
        private const float GridOutlineMinLength = 6f;
        private readonly List<List<TerrainContours.Point>> _gridOutlineLines = new List<List<TerrainContours.Point>>();
        // Per-point ribbon sides: the horizontal normal of the neighbouring segments.
        private void OutlineSides()
        {
            _contourSides.Clear();
            int n = _contourPositions.Count;
            for (int i = 0; i < n; i++)
            {
                Vector3 d = _contourPositions[Mathf.Min(n - 1, i + 1)] - _contourPositions[Mathf.Max(0, i - 1)];
                d.y = 0;
                _contourSides.Add(d.sqrMagnitude < 1e-10f ? Vector3.right : Vector3.Cross(d.normalized, Vector3.up).normalized);
            }
        }
        private const int MaxOutlineSegments = 12000;
        private int _minimapOutlineSegments;

        [ConCommand(commandName = "sc_dim_floors", flags = ConVarFlags.SenderMustBeServer,
            helpText = "Dim stacked floors that are not your current level. Usage: sc_dim_floors 0|1 (saved to config). No argument reports status.")]
        private static void CCDimFloors(ConCommandArgs args)
        {
            if (_instance == null || _instance._minimapDimOtherFloors == null) return;
            if (args.Count == 1 && (args[0] == "0" || args[0] == "1"))
            {
                _instance._minimapDimOtherFloors.Value = args[0] == "1";
                _instance._walkableLayersFailed = false;
                _instance._minimapMeshDirty = true; _instance._minimapSceneVersion++;
            }
            Debug.Log("[MINIMAP] Dim other floors: " + (_instance._minimapDimOtherFloors.Value ? "on" : "off") +
                " | nodes " + _instance._walkableLayers.NodeCount + " | stacked columns " + _instance._walkableLayers.StackedColumns +
                " | dimmed faces " + (_instance._minimapSurfaceRenderer?.DimmedFaces ?? 0));
        }

        private void ClearWalkableLayers()
        {
            _walkableGraph = null;
            _walkableLayers.Clear();
        }

        // Called at the start of each map build, before cells are submitted.
        // Staged: the graph walk spans several build slices (v0.7.84).
        private IEnumerable<int> UpdateWalkableLayersSteps(Vector3 position)
        {
            int start = WalkableLayerStart(position);
            if (start >= 0)
                foreach (int step in _walkableLayers.UpdateSteps(start)) yield return step;
            if (start >= 0 && _walkableLayers.Ready) _minimapSurfaceRenderer.OffLayer = _walkableLayers.IsOffLayer;
        }
        // Loads the stage graph once and returns the survivor's nearest node, or -1 (dimming off).
        private int WalkableLayerStart(Vector3 position)
        {
            if (_minimapSurfaceRenderer == null) return -1;
            _minimapSurfaceRenderer.OffLayer = null;
            if (_walkableLayersFailed || _minimapDimOtherFloors == null || !_minimapDimOtherFloors.Value) return -1;
            try
            {
                NodeGraph graph = SceneInfo.instance ? SceneInfo.instance.groundNodes : null;
                if (graph == null) return -1;
                if (graph != _walkableGraph)
                {
                    _walkableGraph = graph;
                    var links = new List<NodeGraph.LinkIndex>();
                    var buffer = new List<(int, bool)>();
                    _walkableLayers.SetGraph(graph.GetNodeCount(),
                        i =>
                        {
                            graph.GetNodePosition(new NodeGraph.NodeIndex { nodeIndex = i }, out Vector3 p);
                            return (p.x, p.y, p.z);
                        },
                        i =>
                        {
                            links.Clear(); buffer.Clear();
                            graph.GetActiveNodeLinks(new NodeGraph.NodeIndex { nodeIndex = i }, links);
                            foreach (var link in links)
                            {
                                if (!graph.IsLinkSuitableForHull(link, HullMask.Human)) continue;
                                buffer.Add((graph.GetLinkEndNode(link).nodeIndex, graph.GetLinkNeedsJump(link, HullMask.Human)));
                            }
                            return buffer;
                        });
                    Logger.LogInfo("[MINIMAP] Floor layers: " + _walkableLayers.NodeCount + " ground nodes loaded.");
                }
                NodeGraph.NodeIndex start = graph.FindClosestNode(position, HullClassification.Human);
                return start != NodeGraph.NodeIndex.invalid ? start.nodeIndex : -1;
            }
            catch (Exception ex)
            {
                _walkableLayersFailed = true;
                _minimapSurfaceRenderer.OffLayer = null;
                Logger.LogWarning("[MINIMAP] Floor layer dimming disabled; map continues without it. " + ex);
                return -1;
            }
        }
    }
}

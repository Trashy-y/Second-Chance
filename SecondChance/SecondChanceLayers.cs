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
        private void UpdateWalkableLayers(Vector3 position)
        {
            if (_minimapSurfaceRenderer == null) return;
            _minimapSurfaceRenderer.OffLayer = null;
            if (_walkableLayersFailed || _minimapDimOtherFloors == null || !_minimapDimOtherFloors.Value) return;
            try
            {
                NodeGraph graph = SceneInfo.instance ? SceneInfo.instance.groundNodes : null;
                if (graph == null) return;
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
                if (start != NodeGraph.NodeIndex.invalid) _walkableLayers.Update(start.nodeIndex);
                if (_walkableLayers.Ready) _minimapSurfaceRenderer.OffLayer = _walkableLayers.IsOffLayer;
            }
            catch (Exception ex)
            {
                _walkableLayersFailed = true;
                _minimapSurfaceRenderer.OffLayer = null;
                Logger.LogWarning("[MINIMAP] Floor layer dimming disabled; map continues without it. " + ex);
            }
        }
    }
}

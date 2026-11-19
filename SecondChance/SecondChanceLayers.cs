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
        }
        private ConfigEntry<float> _minimapOpacity;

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

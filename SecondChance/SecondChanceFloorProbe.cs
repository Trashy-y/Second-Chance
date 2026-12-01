using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using RoR2;
using UnityEngine;

namespace SecondChance
{
    // Diagnostic: follows the ground under the survivor through each map stage
    // (physics ground -> scanned floor -> after roof cut -> drawn face, band and
    // dimming) so a wrong colour under the arrow can be traced to one stage.
    public sealed partial class SecondChancePlugin
    {
        [ConCommand(commandName = "sc_probe_floor", flags = ConVarFlags.SenderMustBeServer,
            helpText = "Debug: log what the minimap holds for the ground under your feet (centre plus 8 points, default 3m away; sc_probe_floor <metres> for a wider ring). Heights are relative to your feet.")]
        private static void CCProbeFloor(ConCommandArgs args)
        {
            if (_instance == null || _instance._nativeTerrainContours == null || _instance._minimapSurfaceRenderer == null) return;
            var body = LocalUserManager.GetFirstLocalUser()?.cachedBody;
            if (!body) return;
            float radius = 3f;
            if (args.Count >= 1 && float.TryParse(args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float r) && r > 0 && r <= 200) radius = r;
            try { _instance.ProbeFloorUnderFeet(body.footPosition, radius); }
            catch (Exception ex) { Debug.LogWarning("[FLOOR PROBE] failed: " + ex); }
        }

        [ConCommand(commandName = "sc_dump_floor", flags = ConVarFlags.SenderMustBeServer,
            helpText = "Debug: write the floor faces the grid map sampled within <metres> (default 48) of you to BepInEx/sc_floor_dump.txt, for offline replay.")]
        private static void CCDumpFloor(ConCommandArgs args)
        {
            if (_instance == null) return;
            var body = LocalUserManager.GetFirstLocalUser()?.cachedBody;
            if (!body) return;
            float radius = 48f;
            if (args.Count >= 1 && float.TryParse(args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float r) && r > 0 && r <= 300) radius = r;
            try
            {
                var inv = CultureInfo.InvariantCulture;
                Vector3 foot = body.footPosition;
                var text = new StringBuilder();
                text.Append("player ").Append(foot.x.ToString("R", inv)).Append(' ').Append(foot.y.ToString("R", inv)).Append(' ').Append(foot.z.ToString("R", inv))
                    .Append(" roof ").Append(_instance.RoofAbove(_instance._minimapBuildPosition.y).ToString("R", inv))
                    .Append(" buildY ").Append(_instance._minimapBuildPosition.y.ToString("R", inv)).Append('\n');
                int cellsWritten = 0, faces = 0;
                foreach (var entry in _instance._gridSourceFaces)
                {
                    if (!_instance._floorGrid.HasCell(entry.Key.Item1, entry.Key.Item2)) continue;
                    float cx = entry.Key.Item1 * 12f + 6f - foot.x, cz = entry.Key.Item2 * 12f + 6f - foot.z;
                    if (cx * cx + cz * cz > (radius + 9f) * (radius + 9f)) continue;
                    text.Append("cell ").Append(entry.Key.Item1).Append(' ').Append(entry.Key.Item2).Append(' ').Append(entry.Value.Count).Append('\n');
                    foreach (var (a, b, c) in Faces(entry.Value))
                    {
                        text.Append(a.X.ToString("R", inv)).Append(' ').Append(a.Y.ToString("R", inv)).Append(' ').Append(a.Z.ToString("R", inv)).Append(' ')
                            .Append(b.X.ToString("R", inv)).Append(' ').Append(b.Y.ToString("R", inv)).Append(' ').Append(b.Z.ToString("R", inv)).Append(' ')
                            .Append(c.X.ToString("R", inv)).Append(' ').Append(c.Y.ToString("R", inv)).Append(' ').Append(c.Z.ToString("R", inv)).Append('\n');
                    }
                    cellsWritten++; faces += entry.Value.Count;
                }
                string path = System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "sc_floor_dump.txt");
                System.IO.File.WriteAllText(path, text.ToString());
                Debug.Log("[FLOOR DUMP] " + cellsWritten + " cells, " + faces + " faces -> " + path);
                // The walls the last build considered: x z top below (NaN = none).
                var walls = new StringBuilder();
                foreach (var w in _instance._gridWallLog)
                    walls.Append(w.x.ToString("F2", inv)).Append(' ').Append(w.y.ToString("F2", inv)).Append(' ')
                        .Append(w.z.ToString("F2", inv)).Append(' ').Append(w.w.ToString("F2", inv)).Append('\n');
                System.IO.File.WriteAllText(System.IO.Path.Combine(BepInEx.Paths.BepInExRootPath, "sc_walls_dump.txt"), walls.ToString());
                Debug.Log("[FLOOR DUMP] " + _instance._gridWallLog.Count + " wall edges -> sc_walls_dump.txt");
            }
            catch (Exception ex) { Debug.LogWarning("[FLOOR DUMP] failed: " + ex); }
        }

        private static string Heights(IEnumerable<float> values, float origin) =>
            "[" + string.Join(" ", values.OrderBy(v => v).Select(v => (v - origin).ToString("+0.0;-0.0", CultureInfo.InvariantCulture))) + "]";

        private void ProbeFloorUnderFeet(Vector3 foot, float radius)
        {
            var inv = CultureInfo.InvariantCulture;
            float buildY = _minimapBuildPosition.y;
            var header = new StringBuilder("[FLOOR PROBE] foot ")
                .Append(foot.ToString("F1")).Append(" | buildY ").Append((buildY - foot.y).ToString("+0.0;-0.0", inv))
                .Append(" | dim ").Append(_minimapDimOtherFloors != null && _minimapDimOtherFloors.Value ? "on" : "off")
                .Append(" ready ").Append(_walkableLayers.Ready).Append(" stacked ").Append(_walkableLayers.StackedColumns)
                .Append(" | dimmed faces ").Append(_minimapSurfaceRenderer.DimmedFaces)
                .Append(" | fallback cells drawn ").Append(_nativeTerrainContours.FallbackCellsDrawn)
                .Append(" skipped ").Append(_nativeTerrainContours.FallbackCellsSkipped)
                .Append(" | outline segments ").Append(_minimapOutlineSegments)
                .Append(" shapes ").Append(_floorOutline.Components).Append(" dropped ").Append(_floorOutline.DroppedComponents)
                .Append(" | height contours ").Append(_minimapHeightContours != null && _minimapHeightContours.Value ? "on" : "off");
            // Route window clip plane, expressed in metres above the feet.
            if (_minimapSceneRoot && _minimapPointsHolder)
            {
                float footScene = _minimapPointsHolder.TransformPoint(ScaleWorldPoint(foot)).y;
                float plane = _minimapSceneRoot.transform.position.y + 12f * MapElevation.VerticalScale;
                float perMetre = Mathf.Abs(_minimapPointsHolder.lossyScale.y) * MapElevation.VerticalScale;
                if (perMetre > 1e-6f) header.Append(" | route clip ").Append(((plane - footScene) / perMetre).ToString("+0.0;-0.0", inv)).Append("m");
            }
            Logger.LogInfo(header.ToString());

            var scanned = new List<float>(); var published = new List<float>();
            var drawn = new List<(float Y, int Band, bool Off)>();
            for (int i = -1; i < 8; i++)
            {
                float angle = i * Mathf.PI / 4f;
                Vector3 p = i < 0 ? foot : foot + new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle)) * radius;
                scanned.Clear(); published.Clear(); drawn.Clear();
                var line = new StringBuilder("[FLOOR PROBE] ").Append(i < 0 ? "centre" : "ring" + i).Append(' ');
                if (Physics.Raycast(new Vector3(p.x, foot.y + 1.5f, p.z), Vector3.down, out RaycastHit hit, 40f,
                    LayerMask.GetMask("World"), QueryTriggerInteraction.Ignore))
                {
                    var mesh = hit.collider as MeshCollider;
                    line.Append("ground ").Append((hit.point.y - foot.y).ToString("+0.0;-0.0", inv))
                        .Append(" ny ").Append(hit.normal.y.ToString("0.00", inv))
                        .Append(' ').Append(hit.collider.GetType().Name).Append(' ').Append(hit.collider.name)
                        .Append(mesh ? (mesh.sharedMesh && mesh.sharedMesh.isReadable ? " readable" : " UNREADABLE") : "")
                        .Append(" offLayer ").Append(_walkableLayers.Ready && _walkableLayers.IsOffLayer(hit.point.x, hit.point.y, hit.point.z));
                }
                else line.Append("ground none");
                _nativeTerrainContours.ProbeColumn(p.x, p.z, buildY, scanned, published, out float cellCeiling, out float columnCeiling);
                line.Append(" | scanned ").Append(Heights(scanned, foot.y))
                    .Append(" | published ").Append(Heights(published, foot.y))
                    .Append(" ceil cell ").Append(cellCeiling > 1e30f ? "none" : (cellCeiling - foot.y).ToString("+0.0;-0.0", inv))
                    .Append(" col ").Append(columnCeiling > 1e30f ? "none" : (columnCeiling - foot.y).ToString("+0.0;-0.0", inv));
                bool held = _minimapSurfaceRenderer.ProbeColumn(p.x, p.z, drawn, out float cellPlayerY);
                line.Append(" | drawn ");
                if (!held) line.Append("NO CELL");
                else
                {
                    line.Append("[").Append(string.Join(" ", drawn.OrderBy(d => d.Y).Select(d =>
                        (d.Y - foot.y).ToString("+0.0;-0.0", inv) + "/b" + d.Band + (d.Off ? "/dim" : "")))).Append("]")
                        .Append(" cellY ").Append((cellPlayerY - foot.y).ToString("+0.0;-0.0", inv));
                }
                // Grid sample: each level with its patch size/stacked count and verdict.
                int gx = Mathf.FloorToInt(p.x), gz = Mathf.FloorToInt(p.z);
                var levels = _floorGrid.LevelsAt(gx, gz);
                line.Append(" | grid ");
                if (!_floorGrid.HasCell(Mathf.FloorToInt(p.x / 12f), Mathf.FloorToInt(p.z / 12f))) line.Append("NO CELL");
                else if (levels.Length == 0) line.Append("empty");
                else
                {
                    if (_floorGrid.IsFilled(gx, gz)) line.Append("filled ");
                    for (int l = 0; l < levels.Length; l++)
                    {
                        var info = _floorGrid.PatchInfo(gx, gz, l);
                        line.Append((levels[l] - foot.y).ToString("+0.0;-0.0", inv)).Append("/size").Append(info.Size)
                            .Append("/stacked").Append(info.Stacked).Append(info.Kept ? "/kept " : "/DROPPED ");
                    }
                }
                Logger.LogInfo(line.ToString());
            }
        }
    }
}

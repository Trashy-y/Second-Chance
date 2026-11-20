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
            helpText = "Debug: log what the minimap holds for the ground under your feet (centre plus 8 points 3m away). Heights are relative to your feet.")]
        private static void CCProbeFloor(ConCommandArgs args)
        {
            if (_instance == null || _instance._nativeTerrainContours == null || _instance._minimapSurfaceRenderer == null) return;
            var body = LocalUserManager.GetFirstLocalUser()?.cachedBody;
            if (!body) return;
            try { _instance.ProbeFloorUnderFeet(body.footPosition); }
            catch (Exception ex) { Debug.LogWarning("[FLOOR PROBE] failed: " + ex); }
        }

        private static string Heights(IEnumerable<float> values, float origin) =>
            "[" + string.Join(" ", values.OrderBy(v => v).Select(v => (v - origin).ToString("+0.0;-0.0", CultureInfo.InvariantCulture))) + "]";

        private void ProbeFloorUnderFeet(Vector3 foot)
        {
            var inv = CultureInfo.InvariantCulture;
            float buildY = _minimapBuildPosition.y;
            var header = new StringBuilder("[FLOOR PROBE] foot ")
                .Append(foot.ToString("F1")).Append(" | buildY ").Append((buildY - foot.y).ToString("+0.0;-0.0", inv))
                .Append(" | dim ").Append(_minimapDimOtherFloors != null && _minimapDimOtherFloors.Value ? "on" : "off")
                .Append(" ready ").Append(_walkableLayers.Ready).Append(" stacked ").Append(_walkableLayers.StackedColumns)
                .Append(" | dimmed faces ").Append(_minimapSurfaceRenderer.DimmedFaces)
                .Append(" | fallback cells drawn ").Append(_nativeTerrainContours.FallbackCellsDrawn)
                .Append(" skipped ").Append(_nativeTerrainContours.FallbackCellsSkipped);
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
                Vector3 p = i < 0 ? foot : foot + new Vector3(Mathf.Sin(angle), 0, Mathf.Cos(angle)) * 3f;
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
                Logger.LogInfo(line.ToString());
            }
        }
    }
}

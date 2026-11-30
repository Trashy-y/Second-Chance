using System;
using System.Collections.Generic;
using System.Text;
using RoR2;
using UnityEngine;
using UnityEngine.UI;

namespace SecondChance
{
    // Diagnostic (v0.7.79): find what draws a long, thin shape on the minimap.
    // A straight teal line from near the player to the rim survived every
    // map-mesh fix (live v0.7.68-78), so this lists every candidate: scene
    // renderers the map camera sees, long triangles in the map's own meshes,
    // and thin UI graphics over the map.
    public sealed partial class SecondChancePlugin
    {
        [ConCommand(commandName = "sc_map_probe", flags = ConVarFlags.SenderMustBeServer,
            helpText = "Debug: log every renderer the minimap camera sees, long thin triangles in the map meshes, and thin UI graphics over the map.")]
        private static void CCMapProbe(ConCommandArgs args)
        {
            if (_instance == null || !_instance._minimapCamera) return;
            try { _instance.ProbeMap(); }
            catch (Exception ex) { Debug.LogWarning("[MAP PROBE] failed: " + ex); }
        }

        private static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (int i = 0; t && i < 6; t = t.parent, i++) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private void ProbeMap()
        {
            var cam = _minimapCamera;
            var planes = GeometryUtility.CalculateFrustumPlanes(cam);
            Debug.Log("[MAP PROBE] camera " + cam.transform.position + " size " + cam.orthographicSize + " mask " + cam.cullingMask + " far " + cam.farClipPlane);

            // 1) Every enabled renderer inside the map camera's view.
            int seen = 0;
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Renderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || (cam.cullingMask & (1 << r.gameObject.layer)) == 0) continue;
                if (!GeometryUtility.TestPlanesAABB(planes, r.bounds)) continue;
                if (++seen > 80) continue;
                var mats = new StringBuilder();
                foreach (var m in r.sharedMaterials) mats.Append(m ? m.name : "null").Append(',');
                Debug.Log("[MAP PROBE] renderer " + r.GetType().Name + " " + PathOf(r.transform) + " layer " + r.gameObject.layer +
                    " bounds " + r.bounds.center + " size " + r.bounds.size + " mats " + mats);
            }
            Debug.Log("[MAP PROBE] renderers in view: " + seen);

            // 2) Long thin triangles in the map's own meshes (local units).
            int found = 0;
            foreach (var filter in _minimapSceneRoot.GetComponentsInChildren<MeshFilter>(false))
            {
                var mesh = filter.sharedMesh;
                if (!mesh || !mesh.isReadable) continue;
                var v = mesh.vertices;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    var tri = mesh.GetTriangles(s);
                    for (int i = 0; i + 2 < tri.Length; i += 3)
                    {
                        Vector3 a = v[tri[i]], b = v[tri[i + 1]], c = v[tri[i + 2]];
                        float longest = Mathf.Max((a - b).magnitude, Mathf.Max((b - c).magnitude, (c - a).magnitude));
                        float area = Vector3.Cross(b - a, c - a).magnitude * 0.5f;
                        // Long (over ~2 map units) and thin (mean width under 3% of length).
                        if (longest < 2f || area > longest * longest * 0.03f) continue;
                        if (++found > 30) continue;
                        Debug.Log("[MAP PROBE] long triangle in " + PathOf(filter.transform) + " submesh " + s + " material " +
                            (filter.GetComponent<Renderer>() && s < filter.GetComponent<Renderer>().sharedMaterials.Length ? filter.GetComponent<Renderer>().sharedMaterials[s]?.name : "?") +
                            " length " + longest.ToString("F2") + " area " + area.ToString("F4") + " verts " + a + " " + b + " " + c);
                    }
                }
            }
            Debug.Log("[MAP PROBE] long thin triangles: " + found);

            // 3) Thin UI graphics drawn over the map panel.
            int thin = 0;
            if (_minimapPanelObject)
                foreach (var g in _minimapPanelObject.GetComponentsInChildren<Graphic>(false))
                {
                    var rect = g.rectTransform.rect;
                    float lo = Mathf.Min(rect.width, rect.height), hi = Mathf.Max(rect.width, rect.height);
                    if (hi < 20f || lo > hi * 0.1f) continue;
                    if (++thin > 30) continue;
                    Debug.Log("[MAP PROBE] thin UI " + g.GetType().Name + " " + PathOf(g.transform) + " rect " + rect + " rotation " + g.rectTransform.eulerAngles + " color " + g.color);
                }
            Debug.Log("[MAP PROBE] thin UI graphics: " + thin);
        }
    }
}

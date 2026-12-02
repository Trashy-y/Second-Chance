using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using RoR2;
using UnityEngine;
using Path = System.IO.Path;

namespace SecondChance
{
    // High quality stage model scan (v0.7.149). Unlike the minimap's grid cache
    // (1m floor heights only), this copies the stage's solid collision geometry
    // as a full 3D triangle model, walls, ceilings and undersides included, for
    // a later 3D map. It takes a few seconds per stage, so it runs only when
    // asked (the auto-check `modelscan`), never during play. Output stays on
    // this PC: BepInEx/cache/SecondChance/Models/<scene>.scmodel (+ .obj).
    public sealed partial class SecondChancePlugin
    {
        private static string ModelFolder => Path.Combine(BepInEx.Paths.CachePath, "SecondChance", "Models");
        private string _modelScanReport;

        private static bool BoundsMatch(Bounds a, Bounds b)
        {
            float tolerance = 0.5f + 0.02f * Mathf.Max(a.size.magnitude, b.size.magnitude);
            return (a.center - b.center).magnitude <= tolerance && (a.size - b.size).magnitude <= 2f * tolerance;
        }

        private IEnumerator ScanStageModel(float spacing, bool writeObj)
        {
            string scene = SceneCatalog.mostRecentSceneDef ? SceneCatalog.mostRecentSceneDef.cachedName : "unknown";
            var model = new StageModel { Scene = scene };
            var total = System.Diagnostics.Stopwatch.StartNew();
            var slice = System.Diagnostics.Stopwatch.StartNew();
            int world = LayerMask.GetMask("World");
            int meshes = 0, shapes = 0, visuals = 0, probes = 0, skipped = 0;
            long rays = 0;
            var verts = new List<Vector3>(); var tris = new List<int>();
            foreach (var c in UnityEngine.Object.FindObjectsOfType<Collider>())
            {
                if (slice.ElapsedMilliseconds > 25) { yield return null; slice.Restart(); }
                if (!c || !c.enabled || c.isTrigger || !c.gameObject.activeInHierarchy || ((1 << c.gameObject.layer) & world) == 0) continue;
                string name = c.name;
                if (c is MeshCollider mc)
                {
                    if (!mc.sharedMesh) continue;
                    if (mc.sharedMesh.isReadable)
                    {
                        AddModelMesh(model, StageModel.Kind.Mesh, name + "/" + mc.sharedMesh.name, mc.sharedMesh, c.transform.localToWorldMatrix, verts, tris);
                        meshes++; continue;
                    }
                    // The visible model on the same object, when it has the
                    // collider's size and can be read (exact if it is the same shape).
                    var filter = c.GetComponent<MeshFilter>(); var renderer = c.GetComponent<MeshRenderer>();
                    if (filter && filter.sharedMesh && filter.sharedMesh.isReadable && renderer && BoundsMatch(renderer.bounds, c.bounds))
                    {
                        AddModelMesh(model, StageModel.Kind.Visual, name + "/" + filter.sharedMesh.name, filter.sharedMesh, filter.transform.localToWorldMatrix, verts, tris);
                        visuals++; continue;
                    }
                    var counter = new long[1];
                    yield return ProbeCollider(model, c, spacing, counter, slice);
                    rays += counter[0]; probes++;
                    continue;
                }
                if (c is BoxCollider box)
                {
                    // Big invisible boxes are out-of-bounds blockers, not ground.
                    var r = c.GetComponent<Renderer>();
                    if (!(r && r.enabled) && Mathf.Max(c.bounds.size.x, c.bounds.size.z) > 120f) { skipped++; continue; }
                    AddBox(model, box); shapes++; continue;
                }
                if (c is SphereCollider sphere) { AddRound(model, c, sphere.center, sphere.radius, 0f, 1); shapes++; continue; }
                if (c is CapsuleCollider capsule) { AddRound(model, c, capsule.center, capsule.radius, capsule.height, capsule.direction); shapes++; continue; }
                skipped++;
            }
            model.EndPart();
            Directory.CreateDirectory(ModelFolder);
            string path = Path.Combine(ModelFolder, MapCellStore.FileName(scene).Replace(".scmap", ".scmodel"));
            using (var file = File.Create(path)) model.Write(file);
            long bytes = new FileInfo(path).Length;
            if (writeObj)
                using (var text = new StreamWriter(Path.ChangeExtension(path, ".obj"))) model.WriteObj(text);
            _modelScanReport = "model " + scene + ": " + model.Parts.Count + " parts (" + meshes + " meshes exact, " + shapes + " shapes exact, " + visuals + " visual stand-ins, " +
                probes + " probed with " + rays + " rays, " + skipped + " skipped), " + model.VertexCount + " vertices, " + model.TriangleCount + " triangles, " +
                (bytes / 1048576.0).ToString("F1") + " MB, " + total.Elapsed.TotalSeconds.ToString("F1") + "s";
            Logger.LogInfo("[MODEL] " + _modelScanReport);
        }

        private static void AddModelMesh(StageModel model, StageModel.Kind kind, string name, Mesh mesh, Matrix4x4 m, List<Vector3> verts, List<int> tris)
        {
            model.BeginPart(kind, name);
            mesh.GetVertices(verts);
            foreach (var v in verts) { var w = m.MultiplyPoint3x4(v); model.AddVertex(w.x, w.y, w.z); }
            bool flip = m.determinant < 0;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                if (mesh.GetTopology(s) != MeshTopology.Triangles) continue;
                mesh.GetTriangles(tris, s);
                for (int i = 0; i + 2 < tris.Count; i += 3)
                    if (flip) model.AddTriangle(tris[i], tris[i + 2], tris[i + 1]); else model.AddTriangle(tris[i], tris[i + 1], tris[i + 2]);
            }
            model.EndPart();
        }

        // A convex shape from world points; each triangle is turned to face away
        // from the shape's centre.
        private static void AddConvex(StageModel model, string name, List<Vector3> points, List<int> tris, Vector3 centre)
        {
            model.BeginPart(StageModel.Kind.Shape, name);
            foreach (var p in points) model.AddVertex(p.x, p.y, p.z);
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                Vector3 a = points[tris[i]], b = points[tris[i + 1]], c = points[tris[i + 2]];
                if (Vector3.Cross(b - a, c - a).sqrMagnitude < 1e-12f) continue;
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), (a + b + c) / 3f - centre) < 0) model.AddTriangle(tris[i], tris[i + 2], tris[i + 1]);
                else model.AddTriangle(tris[i], tris[i + 1], tris[i + 2]);
            }
            model.EndPart();
        }

        private static void AddBox(StageModel model, BoxCollider box)
        {
            var points = new List<Vector3>(8);
            for (int k = 0; k < 8; k++)
            {
                var local = box.center + Vector3.Scale(box.size * 0.5f, new Vector3((k & 1) != 0 ? 1 : -1, (k & 2) != 0 ? 1 : -1, (k & 4) != 0 ? 1 : -1));
                points.Add(box.transform.TransformPoint(local));
            }
            int[] quads = { 0, 2, 6, 4, 1, 5, 7, 3, 0, 4, 5, 1, 2, 3, 7, 6, 0, 1, 3, 2, 4, 6, 7, 5 };
            var tris = new List<int>(36);
            for (int q = 0; q < 24; q += 4) tris.AddRange(new[] { quads[q], quads[q + 1], quads[q + 2], quads[q], quads[q + 2], quads[q + 3] });
            AddConvex(model, box.name, points, tris, box.transform.TransformPoint(box.center));
        }

        // Sphere (height 0) or capsule along axis 0/1/2: 24 around, 6 bands per
        // cap, the two caps spread apart by the capsule's straight length.
        private static void AddRound(StageModel model, Collider c, Vector3 centre, float radius, float height, int axis)
        {
            const int around = 24, cap = 6;
            float half = Mathf.Max(0f, height * 0.5f - radius);
            var points = new List<Vector3>(); var tris = new List<int>();
            int rows = 2 * cap + 2; // pole .. equator (upper), equator .. pole (lower)
            for (int row = 0; row < rows; row++)
            {
                bool upper = row <= cap;
                float theta = (upper ? row : row - 1) * Mathf.PI / (2 * cap);
                float along = Mathf.Cos(theta) * radius + (upper ? half : -half), across = Mathf.Sin(theta) * radius;
                for (int k = 0; k < around; k++)
                {
                    float phi = k * 2f * Mathf.PI / around;
                    float a = Mathf.Cos(phi) * across, b = Mathf.Sin(phi) * across;
                    var local = axis == 0 ? new Vector3(along, a, b) : axis == 1 ? new Vector3(a, along, b) : new Vector3(a, b, along);
                    points.Add(c.transform.TransformPoint(centre + local));
                }
            }
            for (int row = 0; row + 1 < rows; row++)
                for (int k = 0; k < around; k++)
                {
                    int p = row * around + k, q = row * around + (k + 1) % around;
                    tris.AddRange(new[] { p, q, q + around, p, q + around, p + around });
                }
            AddConvex(model, c.name, points, tris, c.transform.TransformPoint(centre));
        }

        // Six passes of parallel rays (down, up and both ways along x and z)
        // over the collider's bounds; each keeps only surfaces facing the rays
        // and facing mostly along that axis, so every surface is taken once.
        private static IEnumerator ProbeCollider(StageModel model, Collider c, float spacing, long[] rays, System.Diagnostics.Stopwatch slice)
        {
            var b = c.bounds;
            int[][] axes = { new[] { 1, 0, 2 }, new[] { 0, 2, 1 }, new[] { 2, 0, 1 } }; // axis, u, v
            string[] names = { "y", "x", "z" };
            for (int pass = 0; pass < 6; pass++)
            {
                int a = axes[pass / 2][0], ua = axes[pass / 2][1], va = axes[pass / 2][2];
                float sign = pass % 2 == 0 ? -1f : 1f; // first down/-x/-z, then up/+x/+z
                Vector3 ea = Axis(a), eu = Axis(ua), ev = Axis(va), dir = ea * sign;
                float start = sign < 0 ? b.max[a] + 1f : b.min[a] - 1f, length = b.size[a] + 2f;
                float sp = spacing;
                while ((b.size[ua] / sp + 1) * (b.size[va] / sp + 1) > 2.5e6f) sp *= 1.25f;
                int nu = Mathf.CeilToInt(b.size[ua] / sp) + 1, nv = Mathf.CeilToInt(b.size[va] / sp) + 1;
                var probe = new LayeredProbe(b.min[ua], sp, nu);
                for (int j = 0; j < nv; j++)
                {
                    var row = new List<LayeredProbe.Hit>[nu];
                    float v = b.min[va] + j * sp;
                    for (int i = 0; i < nu; i++)
                    {
                        var list = row[i] = new List<LayeredProbe.Hit>(2);
                        float u = b.min[ua] + i * sp;
                        Vector3 origin = eu * u + ev * v + ea * start;
                        float remaining = length, travelled = 0f;
                        for (int guard = 0; guard < 32 && remaining > 0f; guard++)
                        {
                            rays[0]++;
                            if (!c.Raycast(new Ray(origin, dir), out RaycastHit hit, remaining)) break;
                            if (Vector3.Dot(hit.normal, dir) <= -0.57735f) list.Add(new LayeredProbe.Hit { Depth = travelled + hit.distance, Side = 1 });
                            float step = hit.distance + 0.005f;
                            origin += dir * step; remaining -= step; travelled += step;
                        }
                    }
                    probe.AddRow(v, row);
                    if (slice.ElapsedMilliseconds > 25) { yield return null; slice.Restart(); }
                }
                // (u, v, depth) back to world; depth runs along dir from start.
                var t = probe.Triangles;
                if (t.Count == 0) continue;
                bool flip = Vector3.Dot(Vector3.Cross(eu, ev), dir) < 0;
                model.BeginPart(StageModel.Kind.Probe, c.name + " " + (sign < 0 ? "-" : "+") + names[pass / 2]);
                for (int k = 0; k < t.Count; k += 9)
                {
                    for (int p = 0; p < 3; p++)
                    {
                        var w = eu * t[k + p * 3] + ev * t[k + p * 3 + 1] + ea * start + dir * t[k + p * 3 + 2];
                        model.AddVertex(w.x, w.y, w.z);
                    }
                }
                int count = t.Count / 9;
                for (int k = 0; k < count; k++)
                    if (flip) model.AddTriangle(k * 3, k * 3 + 2, k * 3 + 1); else model.AddTriangle(k * 3, k * 3 + 1, k * 3 + 2);
                model.EndPart();
            }
        }
        private static Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;
    }
}

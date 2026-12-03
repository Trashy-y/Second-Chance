using System;
using System.Collections.Generic;
using System.IO;
using SecondChance;

// Offline checks for the model scan (v0.7.149): the layered ray mesher and
// the .scmodel file. Run: dotnet run --project Tests/ModelScanTests -c Release
static class Program
{
    static int passed, failed;
    static void Check(bool ok, string what) { if (ok) passed++; else { failed++; Console.WriteLine("FAIL " + what); } }

    // Rows of hits from a surface function; null = no hit.
    static LayeredProbe Probe(int n, float spacing, Func<float, float, IEnumerable<LayeredProbe.Hit>> hits)
    {
        var p = new LayeredProbe(0, spacing, n);
        for (int j = 0; j < n; j++)
        {
            var row = new List<LayeredProbe.Hit>[n];
            for (int i = 0; i < n; i++) row[i] = new List<LayeredProbe.Hit>(hits(i * spacing, j * spacing));
            p.AddRow(j * spacing, row);
        }
        return p;
    }
    static List<float> Flat(LayeredProbe p)
    {
        var f = new List<float>();
        foreach (int i in p.Indices) { f.Add(p.Vertices[i * 3]); f.Add(p.Vertices[i * 3 + 1]); f.Add(p.Vertices[i * 3 + 2]); }
        return f;
    }
    static LayeredProbe.Hit H(float d, sbyte side = 1) => new LayeredProbe.Hit { Depth = d, Side = side };

    static (double area, int wrong, double maxError) Inspect(LayeredProbe p, Func<float, float, float> surface, sbyte side)
    {
        double area = 0, maxError = 0; int wrong = 0; var t = Flat(p);
        for (int k = 0; k < t.Count; k += 9)
        {
            float ax = t[k], ay = t[k + 1], bx = t[k + 3], by = t[k + 4], cx = t[k + 6], cy = t[k + 7];
            double n = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            area += Math.Abs(n) / 2;
            if (Math.Sign(n) != -side) wrong++;
            if (surface != null)
            {
                // Centroid against the true surface.
                float u = (ax + bx + cx) / 3, v = (ay + by + cy) / 3, d = (t[k + 2] + t[k + 5] + t[k + 8]) / 3;
                maxError = Math.Max(maxError, Math.Abs(d - surface(u, v)));
            }
        }
        return (area, wrong, maxError);
    }

    static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--parts")
        {
            // Parts with a large horizontal extent (boundary blockers, kill planes).
            StageModel.LoadParts(args[1], (k, name, v, nv, ix, ni) =>
            {
                float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue, maxEdge = 0;
                for (int i = 0; i < nv; i++) { x0 = Math.Min(x0, v[i * 3]); x1 = Math.Max(x1, v[i * 3]); y0 = Math.Min(y0, v[i * 3 + 1]); y1 = Math.Max(y1, v[i * 3 + 1]); z0 = Math.Min(z0, v[i * 3 + 2]); z1 = Math.Max(z1, v[i * 3 + 2]); }
                for (int i = 0; i < ni; i += 3) for (int e = 0; e < 3; e++) { int a = ix[i + e] * 3, b = ix[i + (e + 1) % 3] * 3; float dx = v[b] - v[a], dz = v[b + 2] - v[a + 2]; maxEdge = Math.Max(maxEdge, MathF.Sqrt(dx * dx + dz * dz)); }
                if (Math.Max(x1 - x0, z1 - z0) > 150 || maxEdge > 60)
                    Console.WriteLine(k + " " + name + " tris " + ni / 3 + " size " + (x1 - x0).ToString("F0") + "x" + (y1 - y0).ToString("F0") + "x" + (z1 - z0).ToString("F0") + " y " + y0.ToString("F0") + ".." + y1.ToString("F0") + " longest edge " + maxEdge.ToString("F0"));
            });
            return 0;
        }
        if (args.Length >= 2 && args[0] == "--mapstats")
        {
            // Minimap preparation cost on real models: time, triangles, memory.
            foreach (var file in Directory.GetFiles(args[1], "*.scmodel"))
            {
                long before = GC.GetTotalMemory(true);
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var map = ModelMap.Load(file, args.Length > 2 ? float.Parse(args[2]) : 1f, args.Length > 3 ? float.Parse(args[3]) : 2f);
                watch.Stop();
                long after = GC.GetTotalMemory(true);
                Console.WriteLine(Path.GetFileNameWithoutExtension(file) + ": " + map.SourceTriangles + " -> " + map.Triangles + " tris, " + map.PageCount + " pages, " + map.BigTriangles + " big, " +
                    watch.ElapsedMilliseconds + "ms, " + ((after - before) / 1048576.0).ToString("F1") + " MB held");
                GC.KeepAlive(map);
            }
            return 0;
        }
        if (args.Length > 0)
        {
            // Demo model for the renderer: a hill from the ray mesher and a box.
            var m = new StageModel { Scene = "demo" };
            var hill = Probe(81, 1f, (u, v) => new[] { H(10 - 6 * MathF.Exp(-((u - 40) * (u - 40) + (v - 40) * (v - 40)) / 300f)) });
            m.BeginPart(StageModel.Kind.Probe, "hill");
            var t = hill.Vertices;
            for (int k = 0; k < t.Count; k += 3) m.AddVertex(t[k], 10 - t[k + 2], t[k + 1]);
            for (int k = 0; k < hill.Indices.Count; k += 3) m.AddTriangle(hill.Indices[k], hill.Indices[k + 1], hill.Indices[k + 2]);
            m.BeginPart(StageModel.Kind.Shape, "box");
            float[,] c = { { 10, 4, 10 }, { 20, 4, 10 }, { 10, 12, 10 }, { 20, 12, 10 }, { 10, 4, 20 }, { 20, 4, 20 }, { 10, 12, 20 }, { 20, 12, 20 } };
            for (int k = 0; k < 8; k++) m.AddVertex(c[k, 0], c[k, 1], c[k, 2]);
            int[] q = { 0, 2, 6, 4, 1, 5, 7, 3, 0, 4, 5, 1, 2, 3, 7, 6, 0, 1, 3, 2, 4, 6, 7, 5 };
            for (int k = 0; k < 24; k += 4) { m.AddTriangle(q[k], q[k + 1], q[k + 2]); m.AddTriangle(q[k], q[k + 2], q[k + 3]); }
            m.Save(args[0]);
            Console.WriteLine("wrote " + args[0]);
            return 0;
        }
        // 1) A planar slope: exact, merged to one quad per row, facing the ray.
        {
            Func<float, float, float> f = (u, v) => 0.5f * u + 0.2f * v + 3;
            var p = Probe(21, 0.5f, (u, v) => new[] { H(f(u, v)) });
            var (area, wrong, err) = Inspect(p, f, 1);
            Check(Math.Abs(area - 100) < 1e-3, "slope area " + area);
            Check(wrong == 0, "slope orientation " + wrong);
            Check(err < 1e-4, "slope error " + err);
            Check(p.TriangleCount == 40, "slope merged rows (" + p.TriangleCount + " triangles, want 40)");
            Check(p.VertexCount == 42, "slope shared corners (" + p.VertexCount + " vertices, want 42)");
        }
        // 2) A curved surface: every square kept, centroids close to the surface.
        {
            Func<float, float, float> f = (u, v) => MathF.Sin(u * 0.3f) * 2 + v * v * 0.02f;
            var p = Probe(41, 0.5f, (u, v) => new[] { H(f(u, v)) });
            var (area, wrong, err) = Inspect(p, f, 1);
            Check(Math.Abs(area - 400) < 1e-2, "curve area " + area);
            Check(wrong == 0 && err < 0.05, "curve orientation/error " + wrong + " " + err);
            Check(p.TriangleCount < 3200 / 2, "curve merged within tolerance (" + p.TriangleCount + " of 3200 triangles)");
            // Every vertex lies on the surface (sampled points), so strips
            // only interpolate between true samples.
            double vErr = 0; for (int k = 0; k < p.Vertices.Count; k += 3) vErr = Math.Max(vErr, Math.Abs(p.Vertices[k + 2] - f(p.Vertices[k], p.Vertices[k + 1])));
            Check(vErr < 1e-4, "curve vertices on surface " + vErr);
        }
        // 3) A slab seen from above: top (front) and underside (back) layers
        //    stay separate, with opposite orientations.
        {
            var p = Probe(11, 1f, (u, v) => new[] { H(2, 1), H(2.3f, -1) });
            int front = 0, back = 0; var t = Flat(p);
            for (int k = 0; k < t.Count; k += 9)
            {
                double n = (t[k + 3] - t[k]) * (t[k + 7] - t[k + 1]) - (t[k + 4] - t[k + 1]) * (t[k + 6] - t[k]);
                bool top = Math.Abs(t[k + 2] - 2) < 1e-4;
                if (top && n < 0) front++; else if (!top && n > 0) back++;
            }
            Check(front == 20 && back == 20 && p.TriangleCount == 40, "slab layers " + front + "/" + back + "/" + p.TriangleCount);
        }
        // 4) A 5m cliff: no triangle bridges it; both sides fully covered except
        //    the one column of squares at the step.
        {
            var p = Probe(21, 0.5f, (u, v) => new[] { H(u < 5 ? 0 : 5) });
            double maxSpan = 0; var t = Flat(p);
            for (int k = 0; k < t.Count; k += 9)
                maxSpan = Math.Max(maxSpan, Math.Max(t[k + 2], Math.Max(t[k + 5], t[k + 8])) - Math.Min(t[k + 2], Math.Min(t[k + 5], t[k + 8])));
            var (area, _, _) = Inspect(p, null, 1);
            Check(maxSpan < 1e-4, "cliff bridged " + maxSpan);
            Check(Math.Abs(area - (100 - 0.5 * 10)) < 1e-3, "cliff area " + area);
        }
        // 5) A hole in a floor: squares touching it fall back to triangles, so
        //    the floor reaches each hit column around it.
        {
            var p = Probe(11, 1f, (u, v) => u == 5 && v == 5 ? Array.Empty<LayeredProbe.Hit>() : new[] { H(1) });
            var (area, wrong, _) = Inspect(p, null, 1);
            Check(Math.Abs(area - (100 - 2)) < 1e-3 && wrong == 0, "hole area " + area + " wrong " + wrong);
        }
        // 6) .scmodel round trip and OBJ output.
        {
            var m = new StageModel { Scene = "teststage" };
            m.BeginPart(StageModel.Kind.Shape, "Box (1)");
            m.AddVertex(0, 0, 0); m.AddVertex(1, 0, 0); m.AddVertex(0, 1, 0); m.AddTriangle(0, 1, 2);
            m.BeginPart(StageModel.Kind.Mesh, "empty");
            m.BeginPart(StageModel.Kind.Probe, "Terrain");
            m.AddVertex(5, 5, 5); m.AddVertex(6, 5, 5); m.AddVertex(5, 6, 5); m.AddVertex(6, 6, 5); m.AddTriangle(0, 1, 2); m.AddTriangle(1, 3, 2);
            var ms = new MemoryStream(); m.Write(ms); ms.Position = 0;
            var back = StageModel.Read(ms);
            Check(back != null && back.Scene == "teststage" && back.Parts.Count == 2 && back.TriangleCount == 3 && back.VertexCount == 7, "round trip");
            Check(back != null && back.Indices[3] == 3 && back.Parts[1].Kind == StageModel.Kind.Probe && back.Vertices[9] == 5, "round trip indices");
            var sw = new StringWriter(); back?.WriteObj(sw);
            string obj = sw.ToString();
            Check(obj.Contains("g Probe_Terrain") && obj.Contains("f 4 6 5") && obj.Contains("v -1 0 0"), "obj text");
            var bad = new MemoryStream(new byte[] { 1, 2, 3 });
            Check(StageModel.Read(bad) == null, "bad file");
            string tmp = Path.GetTempFileName(); back.Save(tmp); var loaded = StageModel.Load(tmp); File.Delete(tmp);
            Check(loaded != null && loaded.TriangleCount == 3 && loaded.Scene == "teststage", "gzip save/load");
            // Streaming read sees the same parts.
            int parts = 0, tris = 0; string t2 = Path.GetTempFileName(); back.Save(t2);
            bool okParts = StageModel.LoadParts(t2, (k, n, v, nv, ix, ni) => { parts++; tris += ni / 3; }); File.Delete(t2);
            Check(okParts && parts == 2 && tris == 3, "streamed parts " + parts + "/" + tris);
        }
        // 7) Minimap model (v0.7.151): clustering, pages, clipping, slabs, runs.
        {
            // Area and downward-facing count of a page's triangles.
            (double area, int down) Measure(ModelMap.Page pg)
            {
                double a = 0; int d = 0; var q = pg.Vertices;
                for (int o = 0; o < q.Count; o += 9)
                {
                    double ux = q[o + 3] - q[o], uz = q[o + 5] - q[o + 2], vx = q[o + 6] - q[o], vz = q[o + 8] - q[o + 2];
                    double ny = uz * vx - ux * vz; a += Math.Abs(ny) / 2; if (ny <= 0) d++;
                }
                return (a, d);
            }
            // A 0.5m grid floor 24x24m at y=2 (2x2 cells of page 0,0):
            // clustering at 1m merges it to about a quarter of the triangles.
            int n = 49; var v = new float[n * n * 3]; var ix = new List<int>();
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) { int k = (j * n + i) * 3; v[k] = i * 0.4995f + 0.005f; v[k + 1] = 2; v[k + 2] = j * 0.4995f + 0.005f; }
            for (int j = 0; j + 1 < n; j++) for (int i = 0; i + 1 < n; i++)
            {
                int a = j * n + i, b = a + 1, c = a + n, d = c + 1;
                ix.Add(a); ix.Add(c); ix.Add(b); ix.Add(b); ix.Add(c); ix.Add(d); // upward (Unity: cross(b-a,c-a).y > 0)
            }
            var map = new ModelMap();
            map.AddPart(v, n * n, ix.ToArray(), ix.Count, 1f);
            map.Finish();
            Check(map.SourceTriangles == 4608, "source triangles " + map.SourceTriangles);
            Check(map.Triangles > 1000 && map.Triangles < 1600, "clustered to about a quarter (" + map.Triangles + ")");
            Check(map.PageCount == 1 && map.OccupiedCells(0, 0) == (1 | 2 | 16 | 32), "one page, four cells (" + map.PageCount + ", " + map.OccupiedCells(0, 0) + ")");
            var page = new ModelMap.Page();
            map.BuildPage(0, 0, null, page);
            var m1 = Measure(page);
            Check(Math.Abs(m1.area - 24 * 24) < 24 * 24 * 0.05, "floor area kept " + m1.area);
            Check(m1.down == 0, "winding kept " + m1.down);
            map.BuildPage(0, 0, (x, z) => x == 0 && z == 0, page);
            var m2 = Measure(page);
            Check(m2.area > 100 && m2.area < 190 && page.TriangleCount < map.Triangles / 2, "one discovered cell " + m2.area);
            // A big triangle (30m legs) is clipped to the discovered cells only.
            var big = new ModelMap(0f, 0f);
            big.AddPart(new float[] { 0, 0, 0, 0, 0, 30, 30, 0, 0 }, 3, new[] { 0, 1, 2 }, 3, 0f);
            big.Finish();
            Check(big.BigTriangles == 1, "big triangle filed as big");
            big.BuildPage(0, 0, null, page);
            var b1 = Measure(page);
            Check(Math.Abs(b1.area - 450) < 1e-2 && b1.down == 0, "clipped pieces cover it (" + b1.area + ")");
            big.BuildPage(0, 0, (x, z) => x == 1 && z == 0, page); // cell x 12..24, z 0..12: 12x12 minus a corner triangle (6x6/2... legs from x+z<=30)
            var b2 = Measure(page);
            Check(Math.Abs(b2.area - (144 - 18)) < 1e-2, "clipped to one cell (" + b2.area + ")");
            float maxX = 0, minX = 99;
            for (int o = 0; o < page.Vertices.Count; o += 3) { maxX = Math.Max(maxX, page.Vertices[o]); minX = Math.Min(minX, page.Vertices[o]); }
            Check(minX >= 12 - 1e-4 && maxX <= 24 + 1e-4, "pieces inside the cell " + minX + ".." + maxX);
            // A huge quad (kill plane) spanning many pages is filed under each.
            var huge = new ModelMap(0f, 0f);
            huge.AddPart(new float[] { -500, 0, -500, -500, 0, 500, 500, 0, -500 }, 3, new[] { 0, 1, 2 }, 3, 0f);
            huge.Finish();
            Check(huge.HasPage(-10, -10) && huge.HasPage(5, -5) && !huge.HasPage(20, 20), "big triangle on every page it overlaps");
            // Stacked floors at y=0, 10 and 40 in one cell: page slabs and runs.
            var stack = new ModelMap(0f, 0f);
            foreach (float y in new[] { 40f, 0f, 10f })
                stack.AddPart(new float[] { 1, y, 1, 1, y, 5, 5, y, 1 }, 3, new[] { 0, 1, 2 }, 3, 0f);
            stack.Finish();
            stack.BuildPage(0, 0, null, page);
            Check(page.TriangleCount == 3 && page.SlabValue.Count == 3 && page.SlabValue[0] == 0 && page.SlabValue[2] == 40 && page.Vertices[1] == 0 && page.Vertices[19] == 40, "page in slab order");
            Check(page.Normals[1] > 0.99f, "page normal up");
            var runs = new List<(int Start, int Count, int Band)>();
            ModelMap.Runs(page, 9f, 12f, runs); // floor 40 is 31m above: cut
            Check(runs.Count == 2 && runs[0] == (0, 3, MapElevation.Band(0.5f - 9f)) && runs[1] == (3, 3, MapElevation.Band(10.5f - 9f)), "runs with cut " + string.Join(",", runs));
            ModelMap.Runs(page, 9f, 100f, runs);
            Check(runs.Count == 3 && runs[2].Start == 6, "runs without cut");
            ModelMap.Runs(page, 2f, 100f, runs); // 0 and 10 differ by band (-1.5 and +8.5)
            Check(runs.Count == 3 && runs[0].Band != runs[1].Band, "three bands");
            stack.BuildPage(0, 0, (x, z) => false, page);
            Check(page.TriangleCount == 0, "undiscovered cells left out");
        }
        Console.WriteLine(failed == 0 ? passed + " model scan checks passed" : failed + " model scan checks FAILED");
        return failed == 0 ? 0 : 1;
    }
}

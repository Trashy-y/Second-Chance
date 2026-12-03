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
        }
        Console.WriteLine(failed == 0 ? passed + " model scan checks passed" : failed + " model scan checks FAILED");
        return failed == 0 ? 0 : 1;
    }
}

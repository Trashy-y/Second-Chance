using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using SecondChance;

// Offline checks for the model scan (v0.7.149): the layered ray mesher and
// the .scmodel file. Run: dotnet run --project Tests/ModelScanTests -c Release
static class Program
{
    static int passed, failed;
    static void Check(bool ok, string what) { if (ok) passed++; else { failed++; Console.WriteLine("FAIL " + what); } }

    static void MapRender(ModelMap map, float px, float py, float pz, float half, float cut, string outPath) => SaveMap(RenderMap(map, px, py, pz, half, cut, 1), outPath);
    const int N = 512;
    static int PagesDrawn; static long TrisDrawn;
    static int[] RenderMap(ModelMap map, float px, float py, float pz, float half, float cut, int pages)
    {
        int dbgX = int.Parse(Environment.GetEnvironmentVariable("MAPDBG_X") ?? "-1"), dbgZ = int.Parse(Environment.GetEnvironmentVariable("MAPDBG_Z") ?? "-1");
        float scale = N / (2 * half);
        var top = new float[N * N]; var color = new int[N * N];
        for (int i = 0; i < top.Length; i++) top[i] = float.NegativeInfinity;
        float tilt = float.Parse(Environment.GetEnvironmentVariable("MAPDBG_TILT") ?? "90", System.Globalization.CultureInfo.InvariantCulture) * MathF.PI / 180f;
        float sin = MathF.Sin(tilt), cos = MathF.Cos(tilt), vs = tilt < 1.57f ? 1.2f : 1f;
        bool flatten = Environment.GetEnvironmentVariable("MAPDBG_NOFLAT") == null;
        float flatAbove = float.Parse(Environment.GetEnvironmentVariable("MAPDBG_FLAT") ?? "40", System.Globalization.CultureInfo.InvariantCulture);
        var buf = new float[9]; var sxs = new float[3]; var sys = new float[3]; var dep = new float[3];
        var page = new ModelMap.Page();
        int[] bandRgb = { 0x0a1a5a, 0x10307a, 0x17459a, 0x1e5fb8, 0x2a7fd0, 0x3aa6e0, 0x40c8e8, 0x8a8a96, 0x9a9aa8, 0xb0b0bc, 0xc8c8d0, 0xe0e0e6, 0xffffff };
        var view = new ModelMap.View { Half = half, Sin = sin, Cos = cos, Vertical = vs };
        int p0x = (int)Math.Floor((px - half) / ModelMap.PageSize), p1x = (int)Math.Floor((px + half) / ModelMap.PageSize);
        int p0z = (int)Math.Floor((pz - 300) / ModelMap.PageSize), p1z = (int)Math.Floor((pz + Math.Max(300, map.NorthReach(py, new ModelMap.View { Half = half, Sin = sin, Cos = cos, Vertical = vs }, 0))) / ModelMap.PageSize);
        for (int qx = p0x; qx <= p1x; qx++)
            for (int qz = p0z; qz <= p1z; qz++)
            {
                if (pages == 1 && !map.PageInView(qx, qz, px, py, pz, view, flatAbove, 0)) continue;
                if (pages == 1)
                {
                    // The game also needs the ground discovered: 256m along the ground, or on the picture.
                    float ex = Math.Max(0, Math.Max(qx * ModelMap.PageSize - px, px - (qx + 1) * ModelMap.PageSize)), ez = Math.Max(0, Math.Max(qz * ModelMap.PageSize - pz, pz - (qz + 1) * ModelMap.PageSize));
                    if (ex * ex + ez * ez > 256f * 256f && (Environment.GetEnvironmentVariable("MAPDBG_GROUNDREVEAL") != null || !map.RevealedInView(qx, qz, px, py, pz, view, 256))) continue;
                }
                if (pages == 0)
                {
                    float ex = Math.Max(0, Math.Max(qx * ModelMap.PageSize - px, px - (qx + 1) * ModelMap.PageSize)), ez = Math.Max(0, Math.Max(qz * ModelMap.PageSize - pz, pz - (qz + 1) * ModelMap.PageSize));
                    if (ex * ex + ez * ez > 145 * 145) continue;
                }
                map.BuildPage(qx, qz, null, page); PagesDrawn++;
                var v = page.Vertices; var nrm = page.Normals;
                var runs = new List<(int Start, int Count, int Band)>();
                ModelMap.Runs(page, py, cut, runs, flatAbove, pages == 1 ? ModelMap.DrawBelow(view, qz, pz, 0) : float.PositiveInfinity, pages == 1 ? ModelMap.DrawAbove(view, qz, pz, 0) : float.PositiveInfinity); foreach (var q in runs) TrisDrawn += q.Count / 3;
                foreach (var run in runs)
                for (int t = run.Start / 3; t < (run.Start + run.Count) / 3; t++)
                {
                    int o = t * 9;
                    float nx = nrm[o], ny = nrm[o + 1], nz = nrm[o + 2];
                    for (int k = 0; k < 9; k++) buf[k] = v[o + k];
                    if (dbgX >= 0)
                    {
                        float wx0 = dbgX / scale - half + px, wz0 = half - dbgZ / scale + pz;
                        if (Math.Min(v[o], Math.Min(v[o + 3], v[o + 6])) <= wx0 && Math.Max(v[o], Math.Max(v[o + 3], v[o + 6])) >= wx0 && Math.Min(v[o + 2], Math.Min(v[o + 5], v[o + 8])) <= wz0 && Math.Max(v[o + 2], Math.Max(v[o + 5], v[o + 8])) >= wz0)
                            Console.WriteLine("near tri y " + v[o + 1].ToString("F1") + " ny " + ny.ToString("F2") + " band " + run.Band + " page " + qx + "," + qz);
                    }
                    bool behind = false;
                    if (t >= page.TriangleCount - page.CapTriangles) ModelMap.PlaceCap(v, o, page.CapTop[t - (page.TriangleCount - page.CapTriangles)], py, flatAbove, buf);
                    else if (t >= page.TriangleCount - page.PitTriangles) ModelMap.PressPit(v, o, py - ModelMap.PitBelow, buf);
                    else if (flatten && ModelMap.Flatten(v, o, py + flatAbove, buf, out _, out _, out _)) { ModelMap.PlateauNormal(ref nx, ref ny, ref nz); behind = ModelMap.Overhead(v, o, py + ModelMap.DropAboveFlatten * flatAbove); }
                    int band = Math.Clamp(run.Band, 0, bandRgb.Length - 1);
                    float facing = ny * sin - nz * cos;
                    if (facing < 0 && Environment.GetEnvironmentVariable("MAPDBG_BACK") == null) continue; // culled in game
                    int rgb = facing < 0 ? 0xff00ff : Shade(bandRgb[band], 0.45f + 0.55f * Math.Abs(facing));
                    // Screen: x right, s up (z when flat; tilted: height and depth mixed).
                    for (int k = 0; k < 3; k++)
                    {
                        float wy = (buf[k * 3 + 1] - py) * vs, wz = buf[k * 3 + 2] - pz;
                        sxs[k] = (buf[k * 3] - px + half) * scale;
                        sys[k] = (half - (wy * cos + wz * sin)) * scale;
                        dep[k] = wy * sin - wz * cos; // larger = nearer the camera
                        if (t >= page.TriangleCount - page.PitTriangles) dep[k] -= 10000f; else if (behind) dep[k] -= 15000f; // pits sit behind everything (game: ModelPitShift)
                    }
                    float ax = sxs[0], az = sys[0], bx = sxs[1], bz = sys[1], cx = sxs[2], cz = sys[2];
                    int x0 = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx)))), x1 = Math.Min(N - 1, (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))));
                    int z0 = Math.Max(0, (int)Math.Floor(Math.Min(az, Math.Min(bz, cz)))), z1 = Math.Min(N - 1, (int)Math.Ceiling(Math.Max(az, Math.Max(bz, cz))));
                    float area = (bx - ax) * (cz - az) - (bz - az) * (cx - ax);
                    if (Math.Abs(area) < 1e-6f) continue;
                    for (int sz = z0; sz <= z1; sz++)
                        for (int sx = x0; sx <= x1; sx++)
                        {
                            float qx2 = sx + 0.5f, qz2 = sz + 0.5f;
                            float w0 = ((bx - qx2) * (cz - qz2) - (bz - qz2) * (cx - qx2)) / area;
                            float w1 = ((cx - qx2) * (az - qz2) - (cz - qz2) * (ax - qx2)) / area;
                            float w2 = 1 - w0 - w1;
                            if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                            float y = w0 * dep[0] + w1 * dep[1] + w2 * dep[2];
                            int idx = sz * N + sx;
                            if (sx == dbgX && sz == dbgZ) Console.WriteLine("cover depth " + y.ToString("F1") + " top " + top[idx].ToString("F1") + " rgb " + rgb.ToString("x6"));
                            if (y > top[idx]) { top[idx] = y; color[idx] = rgb; if (sx == dbgX && sz == dbgZ) Console.WriteLine("dbg y " + (w0 * buf[1] + w1 * buf[4] + w2 * buf[7]).ToString("F1") + " ny " + ny.ToString("F2") + " band " + run.Band + " page " + qx + "," + qz + " v " + v[o] + "," + v[o + 1] + "," + v[o + 2] + " / " + v[o + 3] + "," + v[o + 4] + "," + v[o + 5] + " / " + v[o + 6] + "," + v[o + 7] + "," + v[o + 8]); }
                        }
                }
            }
        return color;
    }
    static void SaveMap(int[] color, string outPath)
    {
        // Survivor marker.
        int mx = N / 2, mz = N / 2;
        for (int d = -4; d <= 4; d++) { color[mz * N + mx + d] = 0xff4040; color[(mz + d) * N + mx] = 0xff4040; }
        using var f = File.Create(outPath); using var w = new BinaryWriter(f);
        int rowBytes = N * 3, size = 54 + rowBytes * N;
        w.Write((byte)'B'); w.Write((byte)'M'); w.Write(size); w.Write(0); w.Write(54); w.Write(40); w.Write(N); w.Write(N);
        w.Write((short)1); w.Write((short)24); w.Write(0); w.Write(rowBytes * N); w.Write(2835); w.Write(2835); w.Write(0); w.Write(0);
        for (int row = N - 1; row >= 0; row--)
            for (int x = 0; x < N; x++) { int c = color[row * N + x]; w.Write((byte)(c & 255)); w.Write((byte)(c >> 8 & 255)); w.Write((byte)(c >> 16 & 255)); }
        Console.WriteLine("wrote " + outPath);
    }
    static int Shade(int rgb, float k) => (int)Math.Min(255, (rgb >> 16 & 255) * k) << 16 | (int)Math.Min(255, (rgb >> 8 & 255) * k) << 8 | (int)Math.Min(255, (rgb & 255) * k);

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

    // Whole-stage view (v0.7.204): scenery dropped, stage kept, sides kept.
    static void WholeStageChecks()
    {
        var v = new List<float>(); var n = new List<float>();
        void Quad(float[] a, float[] b, float[] c, float[] d, float nx, float ny, float nz)
        { foreach (var q in new[] { a, b, c, a, c, d }) { v.AddRange(q); n.Add(nx); n.Add(ny); n.Add(nz); } }
        void Floor(float x0, float z0, float size, float y, float step)
        { for (float x = x0; x < x0 + size; x += step) for (float z = z0; z < z0 + size; z += step) Quad(new[] { x, y, z }, new[] { x, y, z + step }, new[] { x + step, y, z + step }, new[] { x + step, y, z }, 0, 1, 0); }
        Floor(0, 0, 120, 0, 2);                                   // the stage: 7200 triangles
        Quad(new[] { 0f, 0, 60 }, new[] { 0f, 30, 60 }, new[] { 40f, 30, 60 }, new[] { 40f, 0, 60 }, 0, 0, 1);    // a thin wall's
        Quad(new[] { 0f, 0, 60.2f }, new[] { 0f, 30, 60.2f }, new[] { 40f, 30, 60.2f }, new[] { 40f, 0, 60.2f }, 0, 0, -1); // two sides
        int stage = v.Count / 9;
        Floor(140, 40, 20, 5, 4);                                 // hangs loose within reach
        Floor(400, 400, 80, 0, 4);                                // far away
        int all = v.Count / 9;
        var nodes = new List<float>(); for (int x = 10; x < 120; x += 20) for (int z = 10; z < 120; z += 20) { nodes.Add(x); nodes.Add(1); nodes.Add(z); }
        var parts = new[] { (v.ToArray(), n.ToArray()) };
        var m = WholeStageModel.FromTriangles(parts, nodes.ToArray());
        Check(m.SceneryTriangles == all - stage, "whole stage: scenery left out " + m.SceneryTriangles + " of " + (all - stage));
        foreach (var c in m.Chunks) for (int i = 0; i < c.Edge.Length; i++) if (c.Edge[i] >= 0.5f) { Check(false, "whole stage: walkable ground lies inside the outline"); return; }
        Check(m.Triangles == stage, "whole stage: the stage is complete " + m.Triangles + " of " + stage);
        Check(Math.Abs(m.CentreX - 60) < 1 && Math.Abs(m.CentreZ - 60) < 1 && m.Radius > 60 && m.Radius < 80, "whole stage: framed on the walkable ground " + m.CentreX + "," + m.CentreZ + " r " + m.Radius);
        bool front = false, back = false; foreach (var c in m.Chunks) for (int i = 2; i < c.Normal.Length; i += 3) { front |= c.Normal[i] > 0.9f; back |= c.Normal[i] < -0.9f; }
        Check(front && back, "whole stage: a thin wall keeps both sides");
        foreach (var c in m.Chunks) for (int i = 0; i < c.Index.Length; i++) if (c.Index[i] < 0 || c.Index[i] * 3 >= c.Position.Length) { Check(false, "whole stage: index in range"); return; }
        {
            var slope = WholeStageModel.HeightLines(new Raw<float> { 0f, 1, 0, 0, 1, 30, 30, 31, 0 }, new Raw<float> { 0f, 1, 0, 0, 1, 0, 0, 1, 0 }, new Raw<float> { 0, 0, 0 }, new Raw<int> { 0, 1, 2 }, 10);
            bool level = slope.Length == 3 * 8; for (int i = 1; i < slope.Length; i += 4) level &= Math.Abs((slope[i] - WholeStageModel.LineLift) % 10) < 0.01f;
            Check(level, "whole stage: a slope from 1m to 31m has lines at 10, 20 and 30m, " + slope.Length / 8);
            var cliff = WholeStageModel.HeightLines(new Raw<float> { 0f, 1, 0, 0, 1, 30, 3, 31, 0 }, new Raw<float> { 1f, 0, 0, 1, 0, 0, 1, 0, 0 }, new Raw<float> { 0, 0, 0 }, new Raw<int> { 0, 1, 2 }, 10);
            Check(cliff.Length == 0, "whole stage: no height lines on a cliff, " + cliff.Length / 8);
            bool made = true, any = false; foreach (var c in m.Chunks) { made &= c.Line != null; any |= c.Line != null && c.Line.Length > 0; } Check(made && !any && m.LineEvery == 10, "whole stage: height lines are made with it, none on this one's wall");
        }
        Check(WholeStageModel.FromTriangles(parts, null).SceneryTriangles == 0, "whole stage: without nodes everything stays");
        var small = WholeStageModel.FromTriangles(parts, nodes.ToArray(), null, 4000);
        Check(small.Triangles <= 4000 && small.Triangles > 100 && small.MergedAt > 1f, "whole stage: heavy stages are merged down " + small.Triangles);
        Check(WholeStageModel.FromTriangles(parts, null, () => true) == null, "whole stage: stops when the stage changes");
        Quad(new[] { 0f, -80, 80 }, new[] { 0f, 10, 80 }, new[] { 40f, 10, 80 }, new[] { 40f, -80, 80 }, 0, 0, 1); // a cliff far below the ground
        var deep = WholeStageModel.FromTriangles(new[] { (v.ToArray(), n.ToArray()) }, nodes.ToArray()); float low = 1e9f, high = -1e9f;
        foreach (var c in deep.Chunks) for (int i = 0; i < c.Position.Length; i += 3) if (Math.Abs(c.Position[i + 2] - 80) < 0.01f && c.Normal[i + 2] > 0.9f) { low = Math.Min(low, c.Position[i + 1]); high = Math.Max(high, c.Position[i + 1]); }
        Check(Math.Abs(deep.Floor - (1 - WholeStageModel.Base)) < 0.01f && Math.Abs(low - deep.Floor) < 0.01f && high == 10, "whole stage: cliffs end in a flat base " + low + ".." + high);
        var here = m.AreaAt(5000, 0); Check(here.X == m.CentreX && here.Radius == m.Radius, "whole stage: an ordinary stage has one picture");
        var apart = new List<float>(nodes); for (int i = 0; i < nodes.Count; i += 3) { apart.Add(nodes[i] + 6000); apart.Add(300); apart.Add(nodes[i + 2]); }
        var arenas = WholeStageModel.FromTriangles(parts, apart.ToArray()); var one = arenas.AreaAt(20, 20); var two = arenas.AreaAt(6100, 60);
        Check(arenas.Radius > 2900 && Math.Abs(one.X - 60) < 1 && one.Radius < 80 && Math.Abs(two.X - 6060) < 1 && two.Radius < 80 && Math.Abs(two.Y - 300) < 1, "whole stage: arenas kilometres apart get a picture each " + one.X + " r " + one.Radius + ", " + two.X + " r " + two.Radius);
    }
    static int Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("MAPDBG_NOBACK") != null) ModelMap.BackRoofs = false;
        if (Environment.GetEnvironmentVariable("MAPDBG_NOSPLIT") != null) ModelMap.SplitFloorsAtSlabs = false;
        if (Environment.GetEnvironmentVariable("MAPDBG_NOCOVER") != null) ModelMap.RemoveCoveredFloors = false;
        if (Environment.GetEnvironmentVariable("MAPDBG_NOROOFSPLIT") != null) ModelMap.SplitRoofEdges = false;
        if (Environment.GetEnvironmentVariable("MAPDBG_NODEMEAN") != null) ModelMap.SnapToMean = false;
        if (Environment.GetEnvironmentVariable("MAPDBG_NOPIT") != null) ModelMap.FillPits = false;
        if (Environment.GetEnvironmentVariable("MAPDBG_NOCAP") != null) ModelMap.FillCaps = false;
        if (Environment.GetEnvironmentVariable("MAPDBG_CAPFA") is string fa) ModelMap.CapFootAbove = float.Parse(fa);
        if (Environment.GetEnvironmentVariable("MAPDBG_CAPSTEP") is string cg) ModelMap.CapGrowStep = float.Parse(cg, System.Globalization.CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("MAPDBG_CAPSPREAD") is string cs) ModelMap.CapSpread = float.Parse(cs, System.Globalization.CultureInfo.InvariantCulture);
        if (Environment.GetEnvironmentVariable("MAPDBG_NOHIGHCAP") != null) ModelMap.UseHighCaps = false;
        if (Environment.GetEnvironmentVariable("MAPDBG_NOSOLID") != null) ModelMap.KeepSolidWalls = false;
        if (Environment.GetEnvironmentVariable("MAPDBG_NOOVERHANG") != null) ModelMap.OverhangRoofs = false;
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
        if (args.Length >= 4 && args[0] == "--pagecolumn")
        {
            var map = ModelMap.Load(args[1]);
            float qx = float.Parse(args[2]), qz = float.Parse(args[3]);
            var page = new ModelMap.Page();
            map.BuildPage((int)Math.Floor(qx / ModelMap.PageSize), (int)Math.Floor(qz / ModelMap.PageSize), null, page);
            var v = page.Vertices;
            for (int t = 0; t < page.TriangleCount; t++)
            {
                int o = t * 9;
                float area = (v[o + 3] - v[o]) * (v[o + 8] - v[o + 2]) - (v[o + 5] - v[o + 2]) * (v[o + 6] - v[o]);
                if (Math.Abs(area) < 1e-9f) continue;
                float w0 = ((v[o + 3] - qx) * (v[o + 8] - qz) - (v[o + 5] - qz) * (v[o + 6] - qx)) / area;
                float w1 = ((v[o + 6] - qx) * (v[o + 2] - qz) - (v[o + 8] - qz) * (v[o] - qx)) / area;
                if (w0 < 0 || w1 < 0 || 1 - w0 - w1 < 0) continue;
                int s = 0; while (s + 1 < page.SlabFirstTriangle.Count && page.SlabFirstTriangle[s + 1] <= t) s++;
                Console.WriteLine("y " + (w0 * v[o + 1] + w1 * v[o + 4] + (1 - w0 - w1) * v[o + 7]).ToString("F1") + " ny " + page.Normals[o + 1].ToString("F2") + " slab " + page.SlabValue[s] + " roof " + page.SlabRoof[s]);
                if (Environment.GetEnvironmentVariable("MAPDBG_VERBOSE") != null)
                    for (int k = 0; k < 3; k++)
                        Console.WriteLine("   v (" + v[o + k * 3].ToString("F2") + ", " + v[o + k * 3 + 1].ToString("F3") + ", " + v[o + k * 3 + 2].ToString("F2") + ") n (" +
                            page.Normals[o + k * 3].ToString("F2") + ", " + page.Normals[o + k * 3 + 1].ToString("F2") + ", " + page.Normals[o + k * 3 + 2].ToString("F2") + ")");
            }
            Console.WriteLine("page tris " + page.TriangleCount + " roof " + page.RoofTriangles + " roofbase " + map.RoofBase(qx, qz) + " column " + map.RoofColumnSize);
            return 0;
        }
        // --audit <model> x y z spots outFolder: stands on spread-out floor near
        // the height of x,y,z and compares the map with the uncut scan there.
        if (args.Length >= 7 && args[0] == "--audit")
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture; string stage = Path.GetFileNameWithoutExtension(args[1]);
            float sx = float.Parse(args[2], inv), sy = float.Parse(args[3], inv), sz = float.Parse(args[4], inv); int want = int.Parse(args[5]);
            var floors = new List<(float x, float y, float z)>();
            StageModel.LoadParts(args[1], (kind, name, v, nv, ix, ni) =>
            {
                for (int i = 0; i + 2 < ni; i += 3)
                {
                    int a = ix[i] * 3, b = ix[i + 1] * 3, c = ix[i + 2] * 3;
                    float ux = v[b] - v[a], uy = v[b + 1] - v[a + 1], uz = v[b + 2] - v[a + 2], wx = v[c] - v[a], wy = v[c + 1] - v[a + 1], wz = v[c + 2] - v[a + 2];
                    float nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx, l = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                    if (l < 1f || ny < 0.85f * l) continue; // half a square metre or more, nearly level
                    float y = (v[a + 1] + v[b + 1] + v[c + 1]) / 3;
                    if (Math.Abs(y - sy) < 45) floors.Add(((v[a] + v[b] + v[c]) / 3, y, (v[a + 2] + v[b + 2] + v[c + 2]) / 3));
                }
            });
            // Farthest-point picks, but within 300m of the known spot (backdrops lie farther out).
            floors.RemoveAll(f => (f.x - sx) * (f.x - sx) + (f.z - sz) * (f.z - sz) > 300f * 300f);
            var spots = new List<(float x, float y, float z)> { (sx, sy, sz) };
            var near = new float[floors.Count]; Array.Fill(near, float.MaxValue);
            while (spots.Count < want && floors.Count > 0)
            {
                var last = spots[spots.Count - 1]; int best = 0;
                for (int i = 0; i < floors.Count; i++) { var f = floors[i]; float d = (f.x - last.x) * (f.x - last.x) + (f.z - last.z) * (f.z - last.z); if (d < near[i]) near[i] = d; if (near[i] > near[best]) best = i; }
                if (near[best] < 30 * 30) break;
                spots.Add(floors[best]);
            }
            float auditHalf = float.Parse(Environment.GetEnvironmentVariable("MAPDBG_HALF") ?? "100", inv); // 240: the large map
            var fine = ModelMap.LoadWithCache(args[1], ModelMap.CacheFormat); var raw = ModelMap.Load(args[1], 0, 0, 0);
            for (int k = 0; k < spots.Count; k++)
            {
                var p = spots[k];
                PagesDrawn = 0; TrisDrawn = 0; var old = RenderMap(fine, p.x, p.y, p.z, auditHalf, 12, 0); int oldPages = PagesDrawn; long oldTris = TrisDrawn;
                PagesDrawn = 0; TrisDrawn = 0; var a = RenderMap(fine, p.x, p.y, p.z, auditHalf, 12, 1); int newPages = PagesDrawn; long newTris = TrisDrawn;
                var all = RenderMap(fine, p.x, p.y, p.z, auditHalf, 12, 2); int oldHoles = 0;
                var r = RenderMap(raw, p.x, p.y, p.z, auditHalf, 1e9f, 2);
                int holes = 0, ghosts = 0, lost = 0, drawn = 0; var diff = new int[N * N];
                for (int i = 0; i < a.Length; i++)
                {
                    if (old[i] == 0 && r[i] != 0) oldHoles++;
                    if (a[i] != all[i]) lost++; if (r[i] != 0) drawn++;
                    diff[i] = a[i] == 0 && r[i] != 0 ? 0xff2020 : a[i] != 0 && r[i] == 0 ? 0xffe020 : a[i];
                    if (a[i] == 0 && r[i] != 0) holes++; else if (a[i] != 0 && r[i] == 0) ghosts++;
                }
                Console.WriteLine("audit " + stage + " " + k + " at " + p.x.ToString("F2", inv) + " " + p.y.ToString("F2", inv) + " " + p.z.ToString("F2", inv) + " holes " + (holes * 100.0 / a.Length).ToString("F2", inv) + " ghosts " + (ghosts * 100.0 / a.Length).ToString("F2", inv) + " lost " + lost + " cached " + fine.FromCache + " circle " + (oldHoles * 100.0 / a.Length).ToString("F2", inv) + " pages " + oldPages + " " + newPages + " tris " + oldTris + " " + newTris);
                SaveMap(diff, Path.Combine(args[6], stage + "-" + k + ".png"));
            }
            return 0;
        }
        // --parallel <pages> <model>...: pages built on 4 threads (ModelMap.Worker)
        // must equal the same pages built one by one.
        if (args.Length >= 3 && args[0] == "--parallel")
        {
            int bad = 0;
            foreach (var file in args.Skip(2))
            {
                var pm = ModelMap.LoadWithCache(file, ModelMap.CacheFormat); var keys = new List<(int, int)>();
                for (int px = -60; px <= 60; px++) for (int pz = -60; pz <= 60; pz++) if (pm.HasPage(px, pz)) keys.Add((px, pz));
                int step = Math.Max(1, keys.Count / int.Parse(args[1])); keys = keys.Where((_, i) => i % step == 0).ToList();
                string Sum(ModelMap.Page p) { ulong h = 14695981039346656037; void Add(int v) { h = (h ^ (uint)v) * 1099511628211; } foreach (float v in p.Vertices) Add(BitConverter.SingleToInt32Bits(v)); foreach (float v in p.Normals) Add(BitConverter.SingleToInt32Bits(v)); foreach (int v in p.SlabValue) Add(v); foreach (int v in p.SlabFirstTriangle) Add(v); foreach (float v in p.CapTop) Add(BitConverter.SingleToInt32Bits(v)); return p.TriangleCount + ":" + h; }
                var w = System.Diagnostics.Stopwatch.StartNew(); var one = new ModelMap.Page(); var serial = keys.Select(k => { pm.BuildPage(k.Item1, k.Item2, null, one); return Sum(one); }).ToArray(); double a = w.Elapsed.TotalMilliseconds;
                w.Restart(); var many = new string[keys.Count]; int at = -1;
                var threads = Enumerable.Range(0, 4).Select(_ => new System.Threading.Thread(() => { var m = pm.Worker(); var p = new ModelMap.Page(); int i; while ((i = System.Threading.Interlocked.Increment(ref at)) < keys.Count) { m.BuildPage(keys[i].Item1, keys[i].Item2, null, p); many[i] = Sum(p); } })).ToArray();
                foreach (var th in threads) th.Start(); foreach (var th in threads) th.Join();
                int diff = serial.Zip(many, (x, y) => x == y ? 0 : 1).Sum(); bad += diff;
                Console.WriteLine(Path.GetFileNameWithoutExtension(file) + " pages " + keys.Count + " different " + diff + " serial " + a.ToString("F0") + "ms parallel " + w.Elapsed.TotalMilliseconds.ToString("F0") + "ms");
            }
            return bad == 0 ? 0 : 1;
        }
        // --pagetime <model> x z: builds the pages in view of x,z from the cache, one by one.
        if (args.Length >= 4 && args[0] == "--pagetime")
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var pm = ModelMap.LoadWithCache(args[1], Environment.GetEnvironmentVariable("MAPDBG_CACHE") ?? ModelMap.CacheFormat);
            float cx = float.Parse(args[2], inv), cz = float.Parse(args[3], inv); var pp = new ModelMap.Page();
            float cy = args.Length > 4 ? float.Parse(args[4], inv) : 0; long shown = 0, kept = 0; var rr = new List<(int Start, int Count, int Band)>();
            float below = 337;
            for (int pass = 0; pass < 2; pass++)
            {
                var w = System.Diagnostics.Stopwatch.StartNew(); double worst = 0; int n = 0; long tris = 0, caps = 0, pits = 0, roofs = 0;
                for (int px = ModelMap.PageOf(ModelMap.CellOf(cx - 145)); px <= ModelMap.PageOf(ModelMap.CellOf(cx + 145)); px++)
                    for (int pz = ModelMap.PageOf(ModelMap.CellOf(cz - 145)); pz <= ModelMap.PageOf(ModelMap.CellOf(cz + 145)); pz++)
                    {
                        if (!pm.HasPage(px, pz)) continue;
                        double t0 = w.Elapsed.TotalMilliseconds; pm.BuildPage(px, pz, null, pp);
                        worst = Math.Max(worst, w.Elapsed.TotalMilliseconds - t0); n++; tris += pp.TriangleCount; caps += pp.CapTriangles; pits += pp.PitTriangles; roofs += pp.RoofTriangles;
                        if (pass > 0) continue;
                        ModelMap.Runs(pp, cy, 12f, rr, 40f); foreach (var q in rr) shown += q.Count / 3;
                        ModelMap.Runs(pp, cy, 12f, rr, 40f, below); foreach (var q in rr) kept += q.Count / 3;
                    }
                Console.WriteLine(Path.GetFileNameWithoutExtension(args[1]) + " cached " + pm.FromCache + " map " + pm.Triangles + " pages " + n + " in " + w.Elapsed.TotalMilliseconds.ToString("F0") + "ms worst " + worst.ToString("F0") + "ms triangles " + tris + " pits+caps " + pits + " caps " + caps + " roofs " + roofs + " | shown " + shown + " within " + below.ToString("F0") + "m below " + kept);
            }
            return 0;
        }
        // --buildcache <model>: prepares its map cache as the game would.
        if (args.Length >= 2 && args[0] == "--layouttime")
        {
            // How long making the map for another layout takes: --layouttime model...
            foreach (string path in args.Skip(1))
            {
                var whole = ModelMap.LoadWithCache(path, ModelMap.CacheFormat); var hide = new bool[4]; hide[3] = true;
                var w = System.Diagnostics.Stopwatch.StartNew(); var other = whole.ForLayout(hide, null, new HashSet<(int, int)>());
                Console.WriteLine(Path.GetFileNameWithoutExtension(path) + ": " + whole.Triangles + " triangles, layout " + w.ElapsedMilliseconds + "ms, roofs " + other.RoofGridMs.ToString("F0") + "ms");
            }
            return 0;
        }
        if (args.Length >= 2 && args[0] == "--buildcache")
        {
            var w = System.Diagnostics.Stopwatch.StartNew(); bool built = ModelMap.BuildCache(args[1], ModelMap.CacheFormat);
            Console.WriteLine(System.IO.Path.GetFileNameWithoutExtension(args[1]) + (built ? " built in " : " current or unreadable, ") + w.Elapsed.TotalSeconds.ToString("F1") + "s");
            return 0;
        }
        // --simplify <model> <error>: triangles and time through each pass.
        if (args.Length >= 3 && args[0] == "--simplify")
        {
            var sum = new long[10]; var times = new int[10]; long start = 0, conformed = 0, end = 0, borders = 0; double ms = 0;
            ProbeSimplifier.Trace = (pass, before, after) => { sum[pass] += before - after; times[pass]++; };
            var simp = new ProbeSimplifier();
            StageModel.LoadParts(args[1], (k, name, v, nv, ix, ni) =>
            {
                if (k != StageModel.Kind.Probe) return;
                var w = System.Diagnostics.Stopwatch.StartNew();
                char c = name[name.Length - 1];
                simp.Run(v, nv, ix, ni, c == 'x' ? 0 : c == 'y' ? 1 : 2, float.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture));
                ms += w.Elapsed.TotalMilliseconds; start += ni / 3; conformed += simp.ConformedTriangles; end += simp.TriangleCount;
                var uses = new Dictionary<(int, int), int>();
                for (int i = 0; i < simp.TriangleCount * 3; i++) { int a = simp.Indices[i], b = simp.Indices[i / 3 * 3 + (i + 1) % 3]; var key = (Math.Min(a, b), Math.Max(a, b)); uses.TryGetValue(key, out int u); uses[key] = u + 1; }
                foreach (int u in uses.Values) if (u == 1) borders++;
            });
            Console.WriteLine(System.IO.Path.GetFileNameWithoutExtension(args[1]) + " error " + args[2] + ": " + start + " -> conformed " + conformed + " -> " + end + " (" + borders + " border edges) in " + ms.ToString("F0") + " ms; removed per pass " + string.Join(", ", sum) + "; runs " + string.Join(", ", times));
            return 0;
        }
        if (args.Length >= 2 && args[0] == "--loadtime")
        {
            // Load time and the time to build every page (one thread).
            var w = System.Diagnostics.Stopwatch.StartNew();
            StageModel.LoadParts(args[1], (k, name, v, nv, ix, ni) => { });
            Console.WriteLine("parse only " + w.Elapsed.TotalMilliseconds.ToString("F0") + " ms");
            w.Restart();
            var map = ModelMap.Load(args[1]);
            double load = w.Elapsed.TotalMilliseconds;
            var page = new ModelMap.Page(); int pages = 0; long tris = 0; double worst = 0;
            w.Restart();
            foreach (var key in map.PageKeys())
            {
                var t0 = w.Elapsed.TotalMilliseconds;
                map.BuildPage(key.Item1, key.Item2, null, page); pages++; tris += page.TriangleCount;
                worst = Math.Max(worst, w.Elapsed.TotalMilliseconds - t0);
            }
            Console.WriteLine(System.IO.Path.GetFileNameWithoutExtension(args[1]) + " load " + load.ToString("F0") + " ms (roof grid " + map.RoofGridMs.ToString("F0") + "), " + pages + " pages " + w.Elapsed.TotalMilliseconds.ToString("F0") + " ms (worst " + worst.ToString("F0") + "), " + tris + " triangles, file " + (new System.IO.FileInfo(args[1]).Length / 1024) + " KB");
            return 0;
        }
        if (args.Length >= 8 && args[0] == "--box")
        {
            // Page triangles whose middle lies in x0 x1 y0 y1 z0 z1: height,
            // normal, slab and roof flag (what the map keeps or cuts there).
            var map = ModelMap.Load(args[1]);
            float x0 = float.Parse(args[2]), x1 = float.Parse(args[3]), y0 = float.Parse(args[4]), y1 = float.Parse(args[5]), z0 = float.Parse(args[6]), z1 = float.Parse(args[7]);
            var page = new ModelMap.Page(); int shown = 0, roofs = 0, all = 0;
            for (int qx = (int)Math.Floor(x0 / ModelMap.PageSize); qx <= (int)Math.Floor(x1 / ModelMap.PageSize); qx++)
                for (int qz = (int)Math.Floor(z0 / ModelMap.PageSize); qz <= (int)Math.Floor(z1 / ModelMap.PageSize); qz++)
                {
                    map.BuildPage(qx, qz, null, page);
                    var v = page.Vertices;
                    for (int t = 0, s = 0; t < page.TriangleCount; t++)
                    {
                        while (s + 1 < page.SlabFirstTriangle.Count && page.SlabFirstTriangle[s + 1] <= t) s++;
                        int o = t * 9;
                        float mx = (v[o] + v[o + 3] + v[o + 6]) / 3, my = (v[o + 1] + v[o + 4] + v[o + 7]) / 3, mz = (v[o + 2] + v[o + 5] + v[o + 8]) / 3;
                        if (mx < x0 || mx > x1 || my < y0 || my > y1 || mz < z0 || mz > z1) continue;
                        all++; if (page.SlabRoof[s]) roofs++;
                        if (shown++ < (args.Length >= 9 ? int.Parse(args[8]) : 40)) Console.WriteLine("mid (" + mx.ToString("F1") + ", " + my.ToString("F1") + ", " + mz.ToString("F1") + ") n (" + page.Normals[o].ToString("F2") + ", " + page.Normals[o + 1].ToString("F2") + ", " + page.Normals[o + 2].ToString("F2") + ") slab " + page.SlabValue[s] + " roof " + page.SlabRoof[s]);
                    }
                }
            Console.WriteLine("triangles " + all + " roof " + roofs);
            return 0;
        }
        if (args.Length >= 6 && args[0] == "--spikes")
        {
            // Tall thin triangles (over 15m tall, under 2.5m across) in a box
            // x0 x1 z0 z1: in the raw model, then in the built map pages.
            float bx0 = float.Parse(args[2]), bx1 = float.Parse(args[3]), bz0 = float.Parse(args[4]), bz1 = float.Parse(args[5]);
            float spikeTop = args.Length > 6 ? float.Parse(args[6]) : float.MinValue;
            bool Spike(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz)
            {
                float x0 = Math.Min(ax, Math.Min(bx, cx)), x1 = Math.Max(ax, Math.Max(bx, cx)), z0 = Math.Min(az, Math.Min(bz, cz)), z1 = Math.Max(az, Math.Max(bz, cz));
                float h = Math.Max(ay, Math.Max(by, cy)) - Math.Min(ay, Math.Min(by, cy));
                float ymax = Math.Max(ay, Math.Max(by, cy)); return ymax > spikeTop && x1 > bx0 && x0 < bx1 && z1 > bz0 && z0 < bz1 && h > 15 && Math.Max(x1 - x0, z1 - z0) < 2.5f;
            }
            int rawHits = 0, partNo = -1;
            StageModel.LoadParts(args[1], (k, name, v, nv, ix, ni) =>
            {
                partNo++;
                for (int i = 0; i + 2 < ni; i += 3)
                {
                    int a = ix[i] * 3, b = ix[i + 1] * 3, c = ix[i + 2] * 3;
                    if (!Spike(v[a], v[a + 1], v[a + 2], v[b], v[b + 1], v[b + 2], v[c], v[c + 1], v[c + 2])) continue;
                    if (++rawHits <= 8) Console.WriteLine("raw " + k + " " + name + " part " + partNo + " (" + v[a].ToString("F1") + "," + v[a + 1].ToString("F1") + "," + v[a + 2].ToString("F1") + ") (" + v[b].ToString("F1") + "," + v[b + 1].ToString("F1") + "," + v[b + 2].ToString("F1") + ") (" + v[c].ToString("F1") + "," + v[c + 1].ToString("F1") + "," + v[c + 2].ToString("F1") + ")");
                }
            });
            var smap = ModelMap.Load(args[1]);
            int mapHits = 0;
            for (int pz = (int)Math.Floor(bz0 / ModelMap.PageSize); pz <= (int)Math.Floor(bz1 / ModelMap.PageSize); pz++)
                for (int px = (int)Math.Floor(bx0 / ModelMap.PageSize); px <= (int)Math.Floor(bx1 / ModelMap.PageSize); px++)
                {
                    var page = new ModelMap.Page();
                    smap.BuildPage(px, pz, null, page);
                    var q = page.Vertices;
                    for (int o = 0; o + 8 < q.Count; o += 9)
                    {
                        if (!Spike(q[o], q[o + 1], q[o + 2], q[o + 3], q[o + 4], q[o + 5], q[o + 6], q[o + 7], q[o + 8])) continue;
                        if (++mapHits <= 30) Console.WriteLine("map (" + q[o].ToString("F1") + "," + q[o + 1].ToString("F1") + "," + q[o + 2].ToString("F1") + ") (" + q[o + 3].ToString("F1") + "," + q[o + 4].ToString("F1") + "," + q[o + 5].ToString("F1") + ") (" + q[o + 6].ToString("F1") + "," + q[o + 7].ToString("F1") + "," + q[o + 8].ToString("F1") + ")");
                    }
                }
            Console.WriteLine("raw spikes " + rawHits + " map spikes " + mapHits);
            return 0;
        }
        if (args.Length >= 4 && args[0] == "--column")
        {
            // Every model surface over one (x,z) point: part, height, facing.
            float qx = float.Parse(args[2]), qz = float.Parse(args[3]);
            int partNo = -1;
            StageModel.LoadParts(args[1], (k, name, v, nv, ix, ni) =>
            {
                partNo++;
                for (int i = 0; i + 2 < ni; i += 3)
                {
                    int a = ix[i] * 3, b = ix[i + 1] * 3, c = ix[i + 2] * 3;
                    float area = (v[b] - v[a]) * (v[c + 2] - v[a + 2]) - (v[b + 2] - v[a + 2]) * (v[c] - v[a]);
                    if (Math.Abs(area) < 1e-9f) continue;
                    float w0 = ((v[b] - qx) * (v[c + 2] - qz) - (v[b + 2] - qz) * (v[c] - qx)) / area;
                    float w1 = ((v[c] - qx) * (v[a + 2] - qz) - (v[c + 2] - qz) * (v[a] - qx)) / area;
                    float w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    float y = w0 * v[a + 1] + w1 * v[b + 1] + w2 * v[c + 1];
                    float ux = v[b] - v[a], uy = v[b + 1] - v[a + 1], uz = v[b + 2] - v[a + 2], wx = v[c] - v[a], wy = v[c + 1] - v[a + 1], wz = v[c + 2] - v[a + 2];
                    float nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
                    float l = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
                    Console.WriteLine(y.ToString("F1") + " ny " + (ny / l).ToString("F2") + " " + k + " " + name + " part " + partNo + " tris " + ni / 3);
                    if (Environment.GetEnvironmentVariable("MAPDBG_VERBOSE") != null)
                        foreach (int q in new[] { a, b, c }) Console.WriteLine("   v (" + v[q].ToString("F2") + ", " + v[q + 1].ToString("F3") + ", " + v[q + 2].ToString("F2") + ")");
                }
            });
            return 0;
        }
        if (args.Length >= 7 && args[0] == "--maprender")
        {
            // Top-down picture of what the model map would draw around a spot
            // (all cells known): band colours, shaded by slope; magenta = the
            // top surface faces down (culled in game, shows as a hole); black = nothing.
            bool raw = Environment.GetEnvironmentVariable("MAPDBG_RAW") != null;
            if (Environment.GetEnvironmentVariable("MAPDBG_NOHIDE") != null) ModelMap.DropHiddenProbeFloors = false;
            if (Environment.GetEnvironmentVariable("MAPDBG_FACENORMALS") != null) ModelMap.UseScanNormals = false;
            float probeC = float.Parse(Environment.GetEnvironmentVariable("MAPDBG_PROBE") ?? "2", System.Globalization.CultureInfo.InvariantCulture);
            var map = Environment.GetEnvironmentVariable("MAPDBG_CACHE") is string ck ? ModelMap.LoadWithCache(args[1], ck) : raw ? ModelMap.Load(args[1], 0, 0, 0) : ModelMap.Load(args[1], 1, probeC, float.Parse(Environment.GetEnvironmentVariable("MAPDBG_ERR") ?? "0.05", System.Globalization.CultureInfo.InvariantCulture));
            if (Environment.GetEnvironmentVariable("MAPDBG_COLUMN") is string col)
                foreach (string at in col.Split(";")) { var q = at.Split(","); Console.WriteLine("column " + at + ": " + map.ColumnReport(float.Parse(q[0]), float.Parse(q[1]))); }
            if (map.FromCache) Console.WriteLine("from cache");
            Console.WriteLine("map triangles " + map.Triangles + " hidden raw " + map.HiddenRaw);
            float px = float.Parse(args[2]), py = float.Parse(args[3]), pz = float.Parse(args[4]), half = float.Parse(args[5]);
            float cut = args.Length > 7 ? float.Parse(args[7]) : 12f;
            MapRender(map, px, py, pz, half, cut, args[6]);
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
            Check(map.PageCount == 1 && (map.OccupiedCells(0, 0) & (1 | 2 | 16 | 32)) == (1 | 2 | 16 | 32), "one page, four cells (" + map.PageCount + ", " + map.OccupiedCells(0, 0) + ")");
            var page = new ModelMap.Page();
            map.BuildPage(0, 0, null, page);
            var m1 = Measure(page);
            Check(Math.Abs(m1.area - 24 * 24) < 24 * 24 * 0.05, "floor area kept " + m1.area);
            Check(m1.down == 0, "winding kept " + m1.down);
            map.BuildPage(0, 0, (x, z) => x == 0 && z == 0, page);
            var m2 = Measure(page);
            Check(m2.area > 60 && m2.area < 100 && page.TriangleCount < map.Triangles / 2, "one discovered cell, corners cut " + m2.area); // 144 - 4 x 18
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
            Check(Math.Abs(b2.area - (144 - 4 * 18)) < 1e-2, "clipped to one cell, fog corners cut (" + b2.area + ")");
            float maxX = 0, minX = 99;
            for (int o = 0; o < page.Vertices.Count; o += 3) { maxX = Math.Max(maxX, page.Vertices[o]); minX = Math.Min(minX, page.Vertices[o]); }
            Check(minX >= 12 - 1e-4 && maxX <= 24 + 1e-4, "pieces inside the cell " + minX + ".." + maxX);
            // With the cell below known (z=-1), only its two far corners are
            // cut (one of them is the triangle's own hypotenuse).
            long ringOnly = (1L << 36) - 1;
            for (int z = 0; z < ModelMap.PageCells; z++) for (int x = 0; x < ModelMap.PageCells; x++) if (!(x == 1 && z == 0)) ringOnly &= ~(1L << ModelMap.RingBit(x, z));
            big.BuildPage(0, 0, ringOnly, page);
            Check(Math.Abs(Measure(page).area - (144 - 2 * 18)) < 1e-2, "known neighbour keeps its corners (" + Measure(page).area + ")");
            // Caps (v0.7.181): ground x 0..6 under a ceiling at 10m, and a
            // solid's top at 20m (x 6..12) with nothing under it next to that
            // roof. The top is copied as a cap (a pit-list slab in its own
            // colour); with FillCaps off there are none.
            var capMap = new ModelMap(0f, 0f);
            capMap.AddPart(new float[] {
                0, 0, 0, 0, 0, 24, 6, 0, 0,   6, 0, 0, 0, 0, 24, 6, 0, 24,
                0, 10, 0, 6, 10, 0, 0, 10, 24,   6, 10, 0, 6, 10, 24, 0, 10, 24,
                6, 20, 0, 6, 20, 24, 12, 20, 0,   12, 20, 0, 6, 20, 24, 12, 20, 24 }, 18, System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Range(0, 18)), 18, 0f);
            capMap.Finish();
            capMap.BuildPage(0, 0, null, page);
            bool capAt20 = false;
            for (int s = 0; s < page.SlabCap.Count; s++) if (page.SlabCap[s] && Math.Abs((page.SlabValue[s] + 0.5f) * ModelMap.SlabHeight - 20) < ModelMap.SlabHeight) capAt20 = true;
            Check(capAt20 && page.PitTriangles > 0, "solid top next to a roof is capped (" + page.PitTriangles + " pit/cap triangles)");
            ModelMap.FillCaps = false;
            capMap.BuildPage(0, 0, null, page);
            Check(!page.SlabCap.Contains(true), "no caps when FillCaps is off");
            ModelMap.FillCaps = true;
            // A huge quad (kill plane) spanning many pages is filed under each.
            var huge = new ModelMap(0f, 0f);
            huge.AddPart(new float[] { -500, 0, -500, -500, 0, 500, 500, 0, -500 }, 3, new[] { 0, 1, 2 }, 3, 0f);
            huge.Finish();
            Check(huge.HasPage(-10, -10) && huge.HasPage(5, -5) && !huge.HasPage(20, 20), "big triangle on every page it overlaps");
            // Two gentle floor triangles sharing an edge, rising 0 -> 3.4m:
            // cut along each slab plane, area kept, every piece in one slab,
            // and the shared edge split at the same points from both sides.
            var ramp = new ModelMap(0f, 0f);
            ramp.AddPart(new float[] { 1, 0, 1, 1, 0, 11, 11, 3.4f, 1, 11, 3.4f, 11 }, 4, new[] { 0, 1, 2, 2, 1, 3 }, 6, 0f);
            ramp.Finish();
            ramp.BuildPage(0, 0, null, page);
            var mr = Measure(page);
            bool oneSlab = true; var corners = new Dictionary<(float, float, float), int>();
            for (int t = 0; t < page.TriangleCount; t++)
            {
                float lo = float.MaxValue, hi = float.MinValue;
                for (int k = 0; k < 3; k++) { int o = t * 9 + k * 3; lo = Math.Min(lo, page.Vertices[o + 1]); hi = Math.Max(hi, page.Vertices[o + 1]); var key = (page.Vertices[o], page.Vertices[o + 1], page.Vertices[o + 2]); corners[key] = corners.TryGetValue(key, out int c) ? c + 1 : 1; }
                if (ModelMap.Slab((lo + hi) / 2) != ModelMap.Slab(lo + 1e-4f) || ModelMap.Slab((lo + hi) / 2) != ModelMap.Slab(hi - 1e-4f)) oneSlab = false;
            }
            // Corners on the shared diagonal (x + z = 12) are used from both sides.
            bool shared = true;
            foreach (var kv in corners) if (Math.Abs(kv.Key.Item1 + kv.Key.Item3 - 12) < 1e-3 && kv.Key.Item1 > 1.001f && kv.Key.Item1 < 10.999f && kv.Value < 2) shared = false;
            Check(Math.Abs(mr.area - 100) < 1e-2 && oneSlab && shared && page.TriangleCount > 2 && ramp.SlabSplits == 2,
                "floors cut at slab planes (" + page.TriangleCount + " triangles, area " + mr.area.ToString("F3") + ", one slab " + oneSlab + ", shared " + shared + ", splits " + ramp.SlabSplits + ")");
            // A floor 0.16m under a wider floor is hidden and left out; one 3m
            // under it and one only half covered stay (Commencement stripes).
            var hid = new ModelMap(0f, 0f);
            hid.AddPart(new float[] { 0, 3f, 0, 0, 3f, 10, 10, 3f, 0 }, 3, new[] { 0, 1, 2 }, 3, 0f);     // cover
            hid.AddPart(new float[] { 1, 2.84f, 1, 1, 2.84f, 5, 5, 2.84f, 1 }, 3, new[] { 0, 1, 2 }, 3, 0f); // hidden
            hid.AddPart(new float[] { 1, 0f, 1, 1, 0f, 5, 5, 0f, 1 }, 3, new[] { 0, 1, 2 }, 3, 0f);       // well below
            hid.AddPart(new float[] { 6, 2.9f, 1, 6, 2.9f, 9, 14, 2.9f, 1 }, 3, new[] { 0, 1, 2 }, 3, 0f);  // half out
            hid.Finish();
            hid.BuildPage(0, 0, null, page);
            bool at284 = false, at0 = false, at29 = false;
            for (int i = 1; i < page.Vertices.Count; i += 3) { float y = page.Vertices[i]; at284 |= Math.Abs(y - 2.84f) < 1e-3; at0 |= Math.Abs(y) < 1e-3; at29 |= Math.Abs(y - 2.9f) < 1e-3; }
            Check(!at284 && at0 && at29 && hid.HiddenFloors >= 1, "hidden floor left out (" + hid.HiddenFloors + " hidden; 2.84 " + at284 + ", 0 " + at0 + ", 2.9 " + at29 + ")");
            // Shading follows the scanned slope, not the snapped one: snapping
            // moves c from x 8.6 to 9, which would tip the face (Sulfur Pools stripes).
            var tip = new ModelMap(1f, 1f);
            tip.AddPart(new float[] { 0.4f, 0, 0.4f, 0.4f, 0, 8.4f, 8.6f, 6, 0.4f }, 3, new[] { 0, 1, 2 }, 3, 1f);
            tip.Finish();
            tip.BuildPage(0, 0, null, page);
            float tnx = -48f / MathF.Sqrt(48f * 48f + 65.6f * 65.6f);
            bool tipOk = page.TriangleCount > 0;
            for (int i = 0; i < page.Normals.Count; i += 3) tipOk &= Math.Abs(page.Normals[i] - tnx) < 0.005f;
            Check(tipOk, "scanned normal kept after snapping (" + (page.TriangleCount > 0 ? page.Normals[0].ToString("F3") : "none") + " vs " + tnx.ToString("F3") + ")");
            // A probe floor 0.5m under another floor of the same part is dropped
            // before snapping (stacked Sulfur Pools layers).
            var pv = new float[] { 0, 1, 0, 0, 1, 10, 10, 1, 0, 2, 0.5f, 2, 2, 0.5f, 5, 5, 0.5f, 2 };
            var pi = new[] { 0, 1, 2, 3, 4, 5 };
            var probeHid = new ModelMap();
            int kept = probeHid.DropHiddenRaw(pv, pi, 6);
            Check(kept == 3 && probeHid.HiddenRaw == 1 && pi[0] == 0, "probe floor under a floor dropped (" + kept / 3 + " kept)");
            // Stacked floors at y=0, 10 and 40 in one cell: page slabs and runs.
            var stack = new ModelMap(0f, 0f);
            foreach (float y in new[] { 40f, 0f, 10f })
                stack.AddPart(new float[] { 1, y, 1, 1, y, 5, 5, y, 1 }, 3, new[] { 0, 1, 2 }, 3, 0f);
            stack.Finish();
            stack.BuildPage(0, 0, null, page);
            Check(page.TriangleCount == 3 && page.SlabValue.Count == 3 && page.SlabValue[0] == 0 && page.SlabValue[2] == 40 && page.Vertices[1] == 0 && page.Vertices[19] == 40, "page in slab order");
            Check(page.Normals[1] > 0.99f, "page normal up");
            var runs = new List<(int Start, int Count, int Band)>();
            ModelMap.Runs(page, 9f, 12f, runs); // floor 40 has nothing under it: a hilltop, kept
            Check(runs.Count == 3 && runs[2].Start == 6 && page.RoofTriangles == 0, "hilltops are not cut " + string.Join(",", runs));
            ModelMap.Runs(page, 9f, 100f, runs);
            Check(runs.Count == 3 && runs[2].Start == 6, "runs without cut");
            ModelMap.Runs(page, 2f, 100f, runs); // 0 and 10 differ by band (-1.5 and +8.5)
            Check(runs.Count == 3 && runs[0].Band != runs[1].Band, "three bands");
            // A canopy: floor at 0, its underside (facing down) at 5 and top
            // at 6; a hilltop at 40 elsewhere with nothing under it.
            var roof = new ModelMap(0f, 0f);
            roof.AddPart(new float[] { 1, 0, 1, 1, 0, 5, 5, 0, 1 }, 3, new[] { 0, 1, 2 }, 3, 0f);
            roof.AddPart(new float[] { 1, 5, 1, 1, 5, 5, 5, 5, 1 }, 3, new[] { 0, 2, 1 }, 3, 0f);
            roof.AddPart(new float[] { 1, 6, 1, 1, 6, 5, 5, 6, 1 }, 3, new[] { 0, 1, 2 }, 3, 0f);
            roof.AddPart(new float[] { 31, 40, 1, 31, 40, 5, 35, 40, 1 }, 3, new[] { 0, 1, 2 }, 3, 0f);
            roof.Finish();
            Check(roof.RoofBase(2, 2) == 5f && float.IsPositiveInfinity(roof.RoofBase(33, 2)), "roof map (" + roof.RoofBase(2, 2) + ", " + roof.RoofBase(33, 2) + ")");
            roof.BuildPage(0, 0, null, page);
            Check(page.TriangleCount == 4 && page.CapTriangles == 1 && page.RoofTriangles == 1, "canopy found as roof, its underside left out (" + page.RoofTriangles + ")");
            ModelMap.Runs(page, 0f, 3f, runs);
            // The canopy's backing (drawn behind everything) is the last triangle.
            int shown = 0, behind = 0; foreach (var run in runs) if (run.Start >= 9) behind += run.Count; else shown += run.Count;
            Check(shown == 6 && behind == 3 && runs[0].Start == 0, "canopy cut, floor and hilltop kept " + string.Join(",", runs));
            {
                // A big top at 6 reaching from over the canopy out over open
                // ground: only the part over the canopy is a roof (v0.7.179).
                var reach = new ModelMap(0f, 0f);
                reach.AddPart(new float[] { 1, 0, 1, 1, 0, 5, 5, 0, 1 }, 3, new[] { 0, 1, 2 }, 3, 0f);
                reach.AddPart(new float[] { 1, 5, 1, 1, 5, 5, 5, 5, 1 }, 3, new[] { 0, 2, 1 }, 3, 0f);
                reach.AddPart(new float[] { 1, 6, 1, 1, 6, 11, 21, 6, 1 }, 3, new[] { 0, 1, 2 }, 3, 0f);
                // Open ground under it all (a roof spreads only over floor with room).
                reach.AddPart(new float[] { -2, 0, -2, -2, 0, 30, 30, 0, -2 }, 3, new[] { 0, 1, 2 }, 3, 0f);
                reach.Finish();
                var rp = new ModelMap.Page();
                reach.BuildPage(0, 0, null, rp);
                // Area of the top that is roof vs open (the triangle is 100m2;
                // roof spreads a few columns past the 4x4 canopy).
                double openTop = 0, roofTop = 0; var rv = rp.Vertices;
                for (int s = 0; s < rp.SlabValue.Count; s++)
                {
                    if (rp.SlabValue[s] != 6) continue;
                    int end = s + 1 < rp.SlabValue.Count ? rp.SlabFirstTriangle[s + 1] : rp.TriangleCount;
                    for (int t = rp.SlabFirstTriangle[s]; t < end; t++)
                    {
                        int o = t * 9;
                        double a = Math.Abs((rv[o + 3] - rv[o]) * (rv[o + 8] - rv[o + 2]) - (rv[o + 5] - rv[o + 2]) * (rv[o + 6] - rv[o])) / 2;
                        if (rp.SlabRoof[s]) roofTop += a; else openTop += a;
                    }
                }
                Check(roofTop > 50 && roofTop < 75 && openTop > 25 && reach.RoofSplits > 0, "a top reaching past the canopy is cut only over it (roof " + roofTop.ToString("F1") + "m2, open " + openTop.ToString("F1") + "m2, splits " + reach.RoofSplits + ")");
            }
            ModelMap.Runs(page, 5.5f, 3f, runs);
            shown = 0; foreach (var run in runs) shown += run.Count;
            Check(shown == 9, "canopy shown when standing on it " + string.Join(",", runs));
            // Ground above the plateau is pressed onto it; ground below is untouched.
            var hill = new Raw<float> { 0, 0, 0, 0, 30, 10, 10, 30, 0 };
            var flat9 = new float[9];
            Check(ModelMap.Flatten(hill, 0, 20f, flat9, out _, out float hy, out _) && flat9[1] == 0 && flat9[4] == 20 && flat9[7] == 20 && hy > 0, "flatten to the plateau");
            Check(!ModelMap.Flatten(hill, 0, 40f, flat9, out _, out _, out _), "below the plateau untouched");
            var cliff = new Raw<float> { 0, 30, 0, 0, 50, 0, 0, 30, 10 };
            Check(ModelMap.Flatten(cliff, 0, 20f, flat9, out _, out _, out _) && flat9[4] == 20 && flat9[8] == 10, "a wall above the plateau is pressed onto it");
            var mesa = new Raw<float> { 0, 30, 0, 0, 30, 10, 10, 30, 0 };
            Check(ModelMap.Flatten(mesa, 0, 20f, flat9, out _, out _, out _) && flat9[7] == 20 && flat9[6] == 10, "a floor above makes the plateau");
            Check(!ModelMap.Backwards(0, 0, 0, 0, 0, 9, 9, 0, 0, 0, 1, 0) && ModelMap.Backwards(0, 0, 0, 9, 0, 0, 0, 0, 9, 0, 1, 0), "a triangle wound against its surface is turned");
            Check(ModelMap.Overhead(mesa, 0, 25f) && !ModelMap.Overhead(mesa, 0, 35f), "a level far overhead goes behind the map");
            { var p1 = new ModelMap.Page(); var p2 = new ModelMap.Page(); stack.BuildPage(0, 0, null, p1); stack.Worker().BuildPage(0, 0, null, p2); Check(p1.TriangleCount > 0 && p1.Vertices.SequenceEqual(p2.Vertices) && p1.Normals.SequenceEqual(p2.Normals), "a worker copy builds the same page"); }
            ModelMap.Runs(page, 9f, 12f, runs);            stack.BuildPage(0, 0, (x, z) => false, page);
            Check(page.TriangleCount == 0, "undiscovered cells left out");
        }
        // Probe parts simplified close to the scan (v0.7.190).
        {
            Func<float, float, float> hills = (u, v) => 2f * MathF.Sin(u * 0.3f) * MathF.Cos(v * 0.2f);
            var p = Probe(81, 0.5f, (u, v) => new[] { H(hills(u, v)) });
            var simp = new ProbeSimplifier();
            simp.Run(p.Vertices.ToArray(), p.VertexCount, p.Indices.ToArray(), p.Indices.Count, 2, 0.05);
            var sv = simp.Vertices; var si = simp.Indices; double worst = 0, area = 0;
            var uses = new Dictionary<(int, int), int>(); int tipped = 0;
            for (int t = 0; t < simp.TriangleCount; t++)
            {
                int a = si[t * 3] * 3, b = si[t * 3 + 1] * 3, c = si[t * 3 + 2] * 3;
                for (int i = 1; i < 8; i++) for (int j = 1; j + i < 8; j++)
                {
                    float x = i / 8f, y = j / 8f, z = 1 - x - y;
                    worst = Math.Max(worst, Math.Abs(sv[a + 2] * x + sv[b + 2] * y + sv[c + 2] * z - hills(sv[a] * x + sv[b] * y + sv[c] * z, sv[a + 1] * x + sv[b + 1] * y + sv[c + 1] * z)));
                }
                double flat = ((sv[b] - sv[a]) * (sv[c + 1] - sv[a + 1]) - (sv[b + 1] - sv[a + 1]) * (sv[c] - sv[a])) / 2; area += Math.Abs(flat);
                if (flat > 0) tipped++;
                for (int e = 0; e < 3; e++) { int q0 = si[t * 3 + e], q1 = si[t * 3 + (e + 1) % 3]; var k = (Math.Min(q0, q1), Math.Max(q0, q1)); uses.TryGetValue(k, out int n); uses[k] = n + 1; }
            }
            int inside = 0, over = 0;
            foreach (var kv in uses)
            {
                if (kv.Value > 2) over++;
                if (kv.Value != 1) continue;
                int a = kv.Key.Item1 * 3, b = kv.Key.Item2 * 3;
                bool Rim(float m, float n) => m < 0.3f && n < 0.3f || m > 39.7f && n > 39.7f;
                if (!Rim(sv[a], sv[b]) && !Rim(sv[a + 1], sv[b + 1])) inside++;
            }
            Check(simp.TriangleCount < p.TriangleCount / 2, "simplified (" + simp.TriangleCount + " of " + p.TriangleCount + ")");
            Check(worst < 0.3, "stays near the scan " + worst.ToString("F3"));
            Check(inside == 0 && over == 0, "no cracks inside (" + inside + " open edges, " + over + " shared by three)");
            Check(Math.Abs(area - 1600) < 8 && (tipped == 0 || tipped == simp.TriangleCount), "covers the scan once (" + area.ToString("F1") + "m2, " + tipped + " turned)");
        }
        // A leaning wall with nothing behind it stays; one with ground behind
        // it is a roof's side and is cut (v0.7.190).
        foreach (bool ground in new[] { false, true })
        {
            var lean = new ModelMap(0f, 0f);
            // Floor in front, ending under the lean (z 4), or going on behind.
            float far = ground ? 40f : 4f;
            lean.AddPart(new float[] { 0, 0, -10, 0, 0, far, 40, 0, far, 40, 0, -10 }, 4, new[] { 0, 1, 2, 0, 2, 3 }, 6, 0f);
            // Wall from (z 6, y 4) up to (z 3, y 20), facing -z and a little down.
            lean.AddPart(new float[] { 0, 4, 6, 40, 4, 6, 40, 20, 3, 0, 20, 3 }, 4, new[] { 0, 2, 1, 0, 3, 2 }, 6, 0f);
            lean.Finish();
            var lp = new ModelMap.Page(); lean.BuildPage(0, 0, null, lp);
            Check(ground ? lp.RoofTriangles > 0 : lp.RoofTriangles == 0, "leaning wall " + (ground ? "over ground is cut" : "of a cliff stays") + " (" + lp.RoofTriangles + ")");
            if (ground) continue;
            ModelMap.KeepSolidWalls = false; lean.BuildPage(0, 0, null, lp); ModelMap.KeepSolidWalls = true;
            Check(lp.RoofTriangles > 0, "the same wall was cut before the rule (" + lp.RoofTriangles + ")");
        }
        // The flag also has to survive the cache (v0.7.191: it did not, so the
        // game never drew the backing).
        foreach (string scene in new[] { "lakesnight", "golemplains" })
        {
            string cf = Path.Combine(Path.GetTempPath(), scene + ".scmapcache");
            var src = new ModelMap(0f, 0f);
            src.AddPart(new float[] { 0, 0, 0, 0, 0, 20, 20, 0, 0 }, 3, new[] { 0, 1, 2 }, 3, 0f);
            src.Finish(); src.SaveCache(cf, "k");
            var back = ModelMap.LoadCache(cf, "k"); File.Delete(cf);
            Check(back != null && back.HighCaps == (scene == "lakesnight"), "cached map knows its stage " + scene);
        }
        // Pages by what the tilted camera sees (v0.7.193).
        {
            var m = new ModelMap(0f, 0f);
            void Tile(int px, int pz, float y) { float x = px * ModelMap.PageSize + 10, z = pz * ModelMap.PageSize + 10; m.AddPart(new float[] { x, y, z, x, y, z + 20, x + 20, y, z }, 3, new[] { 0, 1, 2 }, 3, 0f); }
            Tile(0, 0, 0); Tile(0, 4, 0); Tile(0, 4 + 100, 0); Tile(3, 0, 0); Tile(1, 4, -200); Tile(0, -4, 0); Tile(1, -4, 90);
            m.Finish();
            var tilt = ModelMap.View.Tilted(100, 49.4f, 1.2f); var flat = ModelMap.View.Tilted(100, 90, 1.2f);
            bool Seen(int px, int pz, ModelMap.View v) => m.PageInView(px, pz, 0, 0, 0, v, 40, 0);
            Check(Seen(0, 0, tilt) && Seen(0, 0, flat), "own page in view");
            Check(!Seen(0, 4, tilt) && Seen(1, 4, tilt), "far north only when deep");
            Check(!Seen(0, 4, flat) && !Seen(1, 4, flat), "straight down depth does not matter");
            Check(!Seen(3, 0, tilt), "beside the picture left out");
            Check(!Seen(0, -4, tilt) && !Seen(1, -4, flat), "far south left out");
            Check(Seen(1, -4, tilt), "high ground just south in view");
            Check(!Seen(0, 104, tilt), "level ground far north left out");
            Check(m.RevealedInView(1, 7, 0, 200, 0, tilt, 256) == false && m.LowestGround == -200, "nothing there, lowest ground");
            Check(m.RevealedInView(1, 4, 0, 0, 0, tilt, 64) && !m.RevealedInView(0, 4, 0, 0, 0, tilt, 64), "reveal radius measured on the picture for deep ground");
            Check(m.NorthReach(0, tilt, 0) > 300 && m.NorthReach(0, flat, 0) <= 100.1f, "deep maps reach farther north");
            float south = ModelMap.DrawBelow(tilt, -2, 0, 0), north = ModelMap.DrawBelow(tilt, 4, 0, 0);
            Check(south < north && south > 0 && float.IsInfinity(ModelMap.DrawBelow(flat, 0, 0, 0)), "depth limit " + south + " " + north);
            // Ground at the limit lies on the lower edge of the picture.
            float deep = -(north - ModelMap.SlabHeight);
            Check(Math.Abs(deep * 1.2f * tilt.Cos + 5 * ModelMap.PageSize * tilt.Sin + 100) < 0.1f, "depth limit is the lower edge");
            float over = ModelMap.DrawAbove(tilt, 4, 0, 0) - ModelMap.SlabHeight;
            Check(Math.Abs(over * 1.2f * tilt.Cos + 4 * ModelMap.PageSize * tilt.Sin - 100) < 0.1f && float.IsInfinity(ModelMap.DrawAbove(flat, 4, 0, 0)), "height limit is the upper edge");
            var runs = new List<(int Start, int Count, int Band)>();
            ModelMap.Runs(new[] { 0, 30 }, new[] { false, false }, new[] { 0, 5 }, 9, 0, 12, runs, 40, null, null, 1e6f, 10 * ModelMap.SlabHeight);
            Check(runs.Count == 1 && runs[0].Start == 0 && runs[0].Count == 15, "slab over the picture not drawn");
            ModelMap.Runs(new[] { -200, 0 }, new[] { false, false }, new[] { 0, 5 }, 9, 0, 12, runs, 40, null, null, 150 * ModelMap.SlabHeight);
            Check(runs.Count == 1 && runs[0].Start == 15 && runs[0].Count == 12, "deep slab not drawn");
        }
        // A cut roof stays behind everything, at its height (all stages since
        // v0.7.193), unless that is switched off.
        foreach (bool high in new[] { false, true })
        {
            ModelMap.BackRoofs = high; var cave = new ModelMap(0f, 0f);
            cave.AddPart(new float[] { 0, 0, 0, 0, 0, 20, 20, 0, 0 }, 3, new[] { 0, 1, 2 }, 3, 0f);
            cave.AddPart(new float[] { 0, 15, 0, 0, 15, 20, 20, 15, 0 }, 3, new[] { 0, 2, 1 }, 3, 0f);
            cave.AddPart(new float[] { 0, 16, 0, 0, 16, 20, 20, 16, 0 }, 3, new[] { 0, 1, 2 }, 3, 0f);
            cave.Finish();
            var cp = new ModelMap.Page(); cave.BuildPage(0, 0, null, cp);
            Check(high ? cp.CapTriangles > 0 && cp.CapTriangles == cp.RoofTriangles : cp.CapTriangles == 0, "cut roof backing " + high + " (" + cp.CapTriangles + " of " + cp.RoofTriangles + ")");
            if (!high || cp.CapTriangles == 0) continue;
            var o9 = new float[9]; int at = (cp.TriangleCount - cp.CapTriangles) * 9;
            ModelMap.PlaceCap(cp.Vertices, at, 16, 0, 40, o9);
            Check(Math.Abs(o9[1] - 16) < 0.05 && Math.Abs(o9[4] - 16) < 0.05, "backing at the roof's height " + o9[1]);
            ModelMap.PlaceCap(cp.Vertices, at, 16, 0, 10, o9);
            Check(o9[1] == 10, "backing pressed onto the plateau " + o9[1]);
            ModelMap.PlaceCap(cp.Vertices, at, 16, -200, 40, o9);
            Check(o9[1] == -160 && o9[4] == -160 && (o9[3] != o9[0] || o9[6] != o9[0]), "backing far overhead kept on the plateau");
        }
        ModelMap.BackRoofs = true;
        WholeStageChecks();
        {
            // A random piece (part 1) over the ground (part 0), switched off.
            var m = new StageModel { Scene = "layout" };
            for (int k = 0; k < 2; k++)
            {
                m.BeginPart(StageModel.Kind.Mesh, "piece" + k); float y = k * 20f, s = k == 0 ? 60f : 10f;
                m.AddVertex(1, y, 1); m.AddVertex(1, y, s); m.AddVertex(s, y, s); m.AddVertex(s, y, 1); m.AddTriangle(0, 1, 2); m.AddTriangle(0, 2, 3);
                if (k == 1) { m.AddVertex(1, 19.5f, 1); m.AddVertex(1, 19.5f, s); m.AddVertex(s, 19.5f, s); m.AddVertex(s, 19.5f, 1); m.AddTriangle(4, 6, 5); m.AddTriangle(4, 7, 6); }
                m.EndPart();
            }
            string path = Path.Combine(Path.GetTempPath(), "sc-layout-test.scmodel"); m.Save(path);
            var whole = ModelMap.Load(path); var touched = new HashSet<(int, int)>();
            var off = whole.ForLayout(new[] { false, true }, null, touched);
            Check(whole.GapAt(5, 20, 5) < 0.1f && off.GapAt(5, 20, 5) > 19f, "a piece that is off is not in the layout's map");
            Check(off.GapAt(5, 0, 5) < 0.1f && off.GapAt(40, 0, 40) < 0.1f, "the ground stays");
            Check(touched.Contains((0, 0)), "its page is made again");
            var page = new ModelMap.Page(); off.Worker().BuildPage(0, 0, null, page); int without = page.TriangleCount; whole.Worker().BuildPage(0, 0, null, page);
            Check(without > 0 && page.TriangleCount > without, "its triangles are not drawn");
            string cache = Path.ChangeExtension(path, ".cache"); whole.SaveCache(cache, "k"); var back = ModelMap.LoadCache(cache, "k");
            Check(back != null && back.ForLayout(new[] { false, true }, null, null).GapAt(5, 20, 5) > 19f, "the cache keeps each triangle's part");
            var same = new HashSet<(int, int)>(); whole.ForLayout(new[] { false, true }, new[] { false, true }, same); Check(same.Count == 0, "an unchanged layout touches no page");
            Check(Math.Abs(whole.SightBlocked(5, 1, 18, 2, 30, 30, 40) - 9.5f) < 0.1f, "a slab in the line of sight is found");
            Check(float.IsInfinity(whole.SightBlocked(5, 1, 18, 2, 30, 12, 40)), "a roof that is cut away hides nothing");
            Check(float.IsInfinity(whole.SightBlocked(30, 1, 40, 2, 30, 12, 40)), "open ground is in plain view");
            File.Delete(path); File.Delete(cache);
            // High ground with nothing under it is never cut, so it can hide the survivor.
            var h = new StageModel { Scene = "sight" };
            foreach (var (y, z0, z1) in new[] { (0f, 20f, 60f), (30f, 1f, 18f) })
            {
                h.BeginPart(StageModel.Kind.Mesh, "ground" + y);
                h.AddVertex(1, y, z0); h.AddVertex(1, y, z1); h.AddVertex(60, y, z1); h.AddVertex(60, y, z0); h.AddTriangle(0, 1, 2); h.AddTriangle(0, 2, 3); h.EndPart();
            }
            h.Save(path); var ledge = ModelMap.Load(path); File.Delete(path);
            Check(Math.Abs(ledge.SightBlocked(5, 1, 25, 2, 30, 12, 40) - 14.5f) < 0.1f, "a high ledge in the line of sight is found");
            Check(Math.Abs(ledge.SightBlocked(5, 1, 25, 2, 30, 12, 20) - 9.5f) < 0.1f, "a pressed ledge is met at the height it is drawn");
        }
        Console.WriteLine(failed == 0 ? passed + " model scan checks passed" : failed + " model scan checks FAILED");
        return failed == 0 ? 0 : 1;
    }
}

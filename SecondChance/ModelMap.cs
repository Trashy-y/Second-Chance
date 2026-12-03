using System;
using System.Collections.Generic;

namespace SecondChance
{
    // A stage model prepared for the minimap (v0.7.151). The saved model
    // (StageModel, from the high quality scan) is far denser than a map needs:
    // ray-rebuilt ground has a vertex every 0.5m. Here it is
    //   - simplified by vertex clustering: vertices of one part that fall in
    //     the same cube merge to their average, and triangles that collapse
    //     are dropped (2m cubes for ray-rebuilt parts, 1m for exact ones);
    //   - filed by 48m page (4x4 of the fog of war's 12m cells). A triangle
    //     inside one cell is filed under its page; a bigger one (stage
    //     terrain has 300m triangles) under every page it overlaps, and is
    //     clipped to the discovered cells when a page is built.
    // A built page is one vertex buffer sorted by 1m height slab. Colouring by
    // height relative to the survivor, and cutting away everything high above
    // them, then only changes which index ranges are drawn with which
    // material: no vertex is rebuilt when they climb.
    // Pure: no Unity types; built on a worker thread.
    internal sealed class ModelMap
    {
        public const float CellSize = 12f, SlabHeight = 1f;
        public const int PageCells = 4;
        public const float PageSize = CellSize * PageCells;
        public readonly float Cluster, ProbeCluster;
        public int SourceTriangles { get; private set; }
        public int Triangles => count;
        public int Collapsed { get; private set; }
        public int BigTriangles { get; private set; }
        public int PageCount => finished != null ? finished.Count : pages.Count;

        // Nine floats (three corners) per triangle.
        private float[] tris = new float[9 * 1024];
        private int count;
        // Per page: triangle numbers; a big one is stored as ~index.
        private readonly Dictionary<(int, int), List<int>> pages = new Dictionary<(int, int), List<int>>();
        private Dictionary<(int, int), int[]> finished;
        // Per page: which of its 16 cells have any triangle (bit z*4+x).
        private readonly Dictionary<(int, int), int> occupied = new Dictionary<(int, int), int>();

        public ModelMap(float cluster = 1f, float probeCluster = 2f) { Cluster = cluster; ProbeCluster = probeCluster; }

        public static ModelMap Load(string path, float cluster = 1f, float probeCluster = 2f)
        {
            var map = new ModelMap(cluster, probeCluster);
            if (!StageModel.LoadParts(path, (kind, name, v, nv, ix, ni) => map.AddPart(v, nv, ix, ni, kind == StageModel.Kind.Probe ? map.ProbeCluster : map.Cluster))) return null;
            map.Finish();
            return map;
        }
        public static int PageOf(int cell) => (int)Math.Floor((double)cell / PageCells);
        public static int CellOf(float v) => (int)Math.Floor(v / CellSize);
        public int OccupiedCells(int px, int pz) => occupied.TryGetValue((px, pz), out int m) ? m : 0;
        public bool HasPage(int px, int pz) => finished != null ? finished.ContainsKey((px, pz)) : pages.ContainsKey((px, pz));

        // Cluster scratch, reused between parts.
        private readonly Dictionary<long, int> clusterOf = new Dictionary<long, int>();
        private int[] vertexCluster = new int[0];
        private double[] sums = new double[0];
        private int[] counts = new int[0];

        public void AddPart(float[] v, int vertexCount, int[] indices, int indexCount, float cluster)
        {
            if (finished != null) throw new InvalidOperationException("finished");
            SourceTriangles += indexCount / 3;
            if (cluster <= 0)
            {
                for (int i = 0; i + 2 < indexCount; i += 3)
                {
                    int a = indices[i] * 3, b = indices[i + 1] * 3, c = indices[i + 2] * 3;
                    Add(v[a], v[a + 1], v[a + 2], v[b], v[b + 1], v[b + 2], v[c], v[c + 1], v[c + 2]);
                }
                return;
            }
            clusterOf.Clear();
            if (vertexCluster.Length < vertexCount) vertexCluster = new int[Math.Max(vertexCount, vertexCluster.Length * 2)];
            int clusters = 0;
            float inv = 1f / cluster;
            for (int i = 0; i < vertexCount; i++)
            {
                long x = (long)Math.Floor(v[i * 3] * inv) + (1 << 20), y = (long)Math.Floor(v[i * 3 + 1] * inv) + (1 << 20), z = (long)Math.Floor(v[i * 3 + 2] * inv) + (1 << 20);
                long key = (x << 42) | (y << 21) | z;
                if (!clusterOf.TryGetValue(key, out int id)) { id = clusters++; clusterOf.Add(key, id); }
                vertexCluster[i] = id;
            }
            if (sums.Length < clusters * 3) { sums = new double[Math.Max(clusters * 3, sums.Length * 2)]; counts = new int[sums.Length / 3]; }
            Array.Clear(sums, 0, clusters * 3); Array.Clear(counts, 0, clusters);
            for (int i = 0; i < vertexCount; i++)
            {
                int id = vertexCluster[i];
                sums[id * 3] += v[i * 3]; sums[id * 3 + 1] += v[i * 3 + 1]; sums[id * 3 + 2] += v[i * 3 + 2]; counts[id]++;
            }
            for (int id = 0; id < clusters; id++) { double n = counts[id]; sums[id * 3] /= n; sums[id * 3 + 1] /= n; sums[id * 3 + 2] /= n; }
            for (int i = 0; i + 2 < indexCount; i += 3)
            {
                int a = vertexCluster[indices[i]], b = vertexCluster[indices[i + 1]], c = vertexCluster[indices[i + 2]];
                if (a == b || b == c || a == c) { Collapsed++; continue; }
                Add((float)sums[a * 3], (float)sums[a * 3 + 1], (float)sums[a * 3 + 2],
                    (float)sums[b * 3], (float)sums[b * 3 + 1], (float)sums[b * 3 + 2],
                    (float)sums[c * 3], (float)sums[c * 3 + 1], (float)sums[c * 3 + 2]);
            }
        }

        private void Add(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz)
        {
            float nx = (by - ay) * (cz - az) - (bz - az) * (cy - ay), ny = (bz - az) * (cx - ax) - (bx - ax) * (cz - az), nz = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            if (nx * nx + ny * ny + nz * nz < 1e-10f) { Collapsed++; return; }
            if (tris.Length < (count + 1) * 9) Array.Resize(ref tris, tris.Length * 2);
            int o = count * 9;
            tris[o] = ax; tris[o + 1] = ay; tris[o + 2] = az; tris[o + 3] = bx; tris[o + 4] = by; tris[o + 5] = bz; tris[o + 6] = cx; tris[o + 7] = cy; tris[o + 8] = cz;
            int x0 = CellOf(Math.Min(ax, Math.Min(bx, cx))), x1 = CellOf(Math.Max(ax, Math.Max(bx, cx)));
            int z0 = CellOf(Math.Min(az, Math.Min(bz, cz))), z1 = CellOf(Math.Max(az, Math.Max(bz, cz)));
            if (x0 == x1 && z0 == z1)
            {
                File(PageOf(x0), PageOf(z0), count);
                Mark(x0, z0);
            }
            else
            {
                BigTriangles++;
                for (int px = PageOf(x0); px <= PageOf(x1); px++)
                    for (int pz = PageOf(z0); pz <= PageOf(z1); pz++) File(px, pz, ~count);
                // Occupied cells: those the bounding box touches (close enough;
                // a page is only built when a discovered cell might show).
                if ((long)(x1 - x0 + 1) * (z1 - z0 + 1) <= 4096)
                    for (int x = x0; x <= x1; x++) for (int z = z0; z <= z1; z++) Mark(x, z);
                else
                    for (int px = PageOf(x0); px <= PageOf(x1); px++)
                        for (int pz = PageOf(z0); pz <= PageOf(z1); pz++) occupied[(px, pz)] = 0xFFFF;
            }
            count++;
        }
        private void File(int px, int pz, int entry)
        {
            if (!pages.TryGetValue((px, pz), out var list)) { list = new List<int>(); pages.Add((px, pz), list); }
            list.Add(entry);
        }
        private void Mark(int x, int z)
        {
            var key = (PageOf(x), PageOf(z));
            occupied.TryGetValue(key, out int m);
            occupied[key] = m | 1 << ((z - key.Item2 * PageCells) * PageCells + (x - key.Item1 * PageCells));
        }
        public static int Slab(float y) => (int)Math.Floor(y / SlabHeight);

        public void Finish()
        {
            if (finished != null) return;
            finished = new Dictionary<(int, int), int[]>(pages.Count);
            foreach (var pair in pages) finished[pair.Key] = pair.Value.ToArray();
            pages.Clear();
            Array.Resize(ref tris, count * 9);
            clusterOf.Clear(); vertexCluster = new int[0]; sums = new double[0]; counts = new int[0];
        }

        // ---- Pages ----

        // One page's flat-shaded triangles (three vertices each, normals per
        // face), in slab order, plus where each slab starts.
        public sealed class Page
        {
            public readonly List<float> Vertices = new List<float>(), Normals = new List<float>();
            public readonly List<int> SlabValue = new List<int>(), SlabFirstTriangle = new List<int>();
            public int TriangleCount;
            // Scratch: unsorted pieces and their slabs.
            internal readonly List<float> Pieces = new List<float>();
            internal int[] Keys = new int[0], Order = new int[0];
            public void Clear() { Vertices.Clear(); Normals.Clear(); SlabValue.Clear(); SlabFirstTriangle.Clear(); TriangleCount = 0; Pieces.Clear(); }
        }
        private readonly List<float> poly = new List<float>(), polyOut = new List<float>();

        // Fills page (px,pz) with what lies over the cells include() accepts
        // (the discovered ones; null = all), merged by slab.
        public void BuildPage(int px, int pz, Func<int, int, bool> include, Page page)
        {
            page.Clear();
            if (finished == null || !finished.TryGetValue((px, pz), out var list)) return;
            int mask = 0;
            for (int i = 0; i < PageCells * PageCells; i++)
            {
                int cx = px * PageCells + i % PageCells, cz = pz * PageCells + i / PageCells;
                if (include == null || include(cx, cz)) mask |= 1 << i;
            }
            if (mask == 0) return;
            foreach (int entry in list)
            {
                if (entry >= 0)
                {
                    int o = entry * 9;
                    int cx = CellOf((tris[o] + tris[o + 3] + tris[o + 6]) / 3f), cz = CellOf((tris[o + 2] + tris[o + 5] + tris[o + 8]) / 3f);
                    int bit = (cz - pz * PageCells) * PageCells + (cx - px * PageCells);
                    if (bit < 0 || bit >= 16 || (mask & 1 << bit) == 0) continue;
                    for (int k = 0; k < 9; k++) page.Pieces.Add(tris[o + k]);
                }
                else ClipBig(~entry, px, pz, mask, page.Pieces);
            }
            // Sort the pieces by slab.
            int n = page.Pieces.Count / 9;
            if (page.Keys.Length < n) { page.Keys = new int[Math.Max(n, page.Keys.Length * 2)]; page.Order = new int[page.Keys.Length]; }
            for (int t = 0; t < n; t++)
            {
                page.Keys[t] = Slab((page.Pieces[t * 9 + 1] + page.Pieces[t * 9 + 4] + page.Pieces[t * 9 + 7]) / 3f);
                page.Order[t] = t;
            }
            Array.Sort(page.Keys, page.Order, 0, n);
            for (int t = 0; t < n; t++)
            {
                if (t == 0 || page.Keys[t] != page.Keys[t - 1]) { page.SlabValue.Add(page.Keys[t]); page.SlabFirstTriangle.Add(page.TriangleCount); }
                Append(page.Pieces, page.Order[t] * 9, page);
            }
        }
        // A big triangle clipped to each accepted cell of the page it overlaps.
        private void ClipBig(int index, int px, int pz, int mask, List<float> output)
        {
            int o = index * 9;
            float minX = Math.Min(tris[o], Math.Min(tris[o + 3], tris[o + 6])), maxX = Math.Max(tris[o], Math.Max(tris[o + 3], tris[o + 6]));
            float minZ = Math.Min(tris[o + 2], Math.Min(tris[o + 5], tris[o + 8])), maxZ = Math.Max(tris[o + 2], Math.Max(tris[o + 5], tris[o + 8]));
            for (int i = 0; i < PageCells * PageCells; i++)
            {
                if ((mask & 1 << i) == 0) continue;
                int cx = px * PageCells + i % PageCells, cz = pz * PageCells + i / PageCells;
                float x0 = cx * CellSize, x1 = x0 + CellSize, z0 = cz * CellSize, z1 = z0 + CellSize;
                if (maxX <= x0 || minX >= x1 || maxZ <= z0 || minZ >= z1) continue;
                poly.Clear();
                for (int k = 0; k < 9; k++) poly.Add(tris[o + k]);
                Clip(0, x0, 1); Clip(0, x1, -1); Clip(2, z0, 1); Clip(2, z1, -1);
                int m = poly.Count / 3;
                for (int k = 1; k + 1 < m; k++)
                {
                    output.Add(poly[0]); output.Add(poly[1]); output.Add(poly[2]);
                    output.Add(poly[k * 3]); output.Add(poly[k * 3 + 1]); output.Add(poly[k * 3 + 2]);
                    output.Add(poly[k * 3 + 3]); output.Add(poly[k * 3 + 4]); output.Add(poly[k * 3 + 5]);
                }
            }
        }
        // Keeps the part of poly where sign*(p[axis]-plane) >= 0.
        private void Clip(int axis, float plane, int sign)
        {
            int n = poly.Count / 3; if (n == 0) return;
            polyOut.Clear();
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                float di = sign * (poly[i * 3 + axis] - plane), dj = sign * (poly[j * 3 + axis] - plane);
                if (di >= 0) { polyOut.Add(poly[i * 3]); polyOut.Add(poly[i * 3 + 1]); polyOut.Add(poly[i * 3 + 2]); }
                if ((di >= 0) != (dj >= 0))
                {
                    float t = di / (di - dj);
                    for (int k = 0; k < 3; k++) polyOut.Add(poly[i * 3 + k] + (poly[j * 3 + k] - poly[i * 3 + k]) * t);
                }
            }
            poly.Clear(); poly.AddRange(polyOut);
        }
        private static void Append(List<float> t, int o, Page page)
        {
            float ux = t[o + 3] - t[o], uy = t[o + 4] - t[o + 1], uz = t[o + 5] - t[o + 2];
            float vx = t[o + 6] - t[o], vy = t[o + 7] - t[o + 1], vz = t[o + 8] - t[o + 2];
            float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            float l = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz); if (l > 0) { nx /= l; ny /= l; nz /= l; }
            for (int i = 0; i < 9; i++) page.Vertices.Add(t[o + i]);
            for (int i = 0; i < 3; i++) { page.Normals.Add(nx); page.Normals.Add(ny); page.Normals.Add(nz); }
            page.TriangleCount++;
        }

        // Index ranges to draw and their height band (MapElevation.Band) for a
        // survivor at playerY. Slabs whose middle is more than cutAbove over
        // them are left out (cave roofs, canopies); consecutive slabs of one
        // band are one range. Start and Count are in indices (3 per triangle).
        public static void Runs(Page page, float playerY, float cutAbove, List<(int Start, int Count, int Band)> runs) =>
            Runs(page.SlabValue, page.SlabFirstTriangle, page.TriangleCount, playerY, cutAbove, runs);
        public static void Runs(IReadOnlyList<int> slabValue, IReadOnlyList<int> slabFirstTriangle, int triangleCount, float playerY, float cutAbove, List<(int Start, int Count, int Band)> runs)
        {
            runs.Clear();
            int n = slabValue.Count;
            for (int s = 0; s < n; s++)
            {
                float rel = (slabValue[s] + 0.5f) * SlabHeight - playerY;
                if (rel > cutAbove) break;
                int band = MapElevation.Band(rel);
                int first = slabFirstTriangle[s], end = s + 1 < n ? slabFirstTriangle[s + 1] : triangleCount;
                if (runs.Count > 0 && runs[runs.Count - 1].Band == band)
                {
                    var last = runs[runs.Count - 1];
                    runs[runs.Count - 1] = (last.Start, last.Count + (end - first) * 3, band);
                }
                else runs.Add((first * 3, (end - first) * 3, band));
            }
        }
    }
}

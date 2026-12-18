using System;
using System.Collections.Generic;

namespace SecondChance
{
    // Simplifies one ray-rebuilt (probe) part of a stage model for the minimap
    // (v0.7.190). Snapping those parts to 2m nodes gave stepped edges and tore
    // slivers out of walls (Siphoned Forest, Void Locus, Sundered Grove).
    // Here the surface is first made watertight, then thinned by collapsing
    // edges only while it stays within a small distance of the scan:
    //   1. Conform. The scan is rows of strips; a strip's long edge runs past
    //      corners of the next row. Those corners are put into the edge, so
    //      neighbours share vertices. A strip triangle has only one edge along
    //      a row, so it becomes a fan from its opposite corner.
    //   2. Collapse edges in passes with a rising threshold on a quadric error
    //      (squared distance to the planes each vertex has absorbed). Open
    //      borders carry a plane standing on the edge, so outlines hold too.
    // Pure: no Unity types. One instance can be reused between parts.
    internal sealed class ProbeSimplifier
    {
        public int VertexCount { get; private set; }
        public int TriangleCount { get; private set; }
        public float[] Vertices = new float[0];
        public int[] Indices = new int[0];
        public int ConformedTriangles { get; private set; }

        // Work arrays: positions (relative to the part's first vertex),
        // quadrics (10 doubles per vertex), triangles with a dead flag.
        private double[] pos = new double[0], quad = new double[0];
        private int[] tri = new int[0];
        private bool[] dead = new bool[0], dirty = new bool[0], border = new bool[0];
        private int[] refStart = new int[0], refList = new int[0], refFill = new int[0];
        private int triCount, vertCount;
        private double ox, oy, oz;

        // axis: 0, 1 or 2, the axis the part's rays ran along.
        public void Run(float[] v, int vertexCount, int[] indices, int indexCount, int axis, double maxError)
        {
            vertCount = vertexCount;
            if (pos.Length < vertexCount * 3) pos = new double[Math.Max(vertexCount * 3, pos.Length * 2)];
            if (vertexCount > 0) { ox = v[0]; oy = v[1]; oz = v[2]; }
            for (int i = 0; i < vertexCount; i++) { pos[i * 3] = v[i * 3] - ox; pos[i * 3 + 1] = v[i * 3 + 1] - oy; pos[i * 3 + 2] = v[i * 3 + 2] - oz; }
            Conform(v, vertexCount, indices, indexCount, axis);
            ConformedTriangles = triCount;
            BuildQuadrics();
            Collapse(maxError);
            Output();
        }

        // ---- Conform ----
        private const float RowKey = 100f; // 1cm
        private const double JunctionReach = 0.12;
        private void AddTri(int a, int b, int c)
        {
            if (a == b || b == c || a == c) return;
            if (tri.Length < (triCount + 1) * 3) Array.Resize(ref tri, Math.Max(3072, tri.Length * 2));
            tri[triCount * 3] = a; tri[triCount * 3 + 1] = b; tri[triCount * 3 + 2] = c; triCount++;
        }
        // Of the two axes across the rays, rows run along u; a strip's long
        // edges keep exactly the same w.
        private static void GridAxes(float[] v, int[] ix, int n, int depth, out int u, out int w)
        {
            int p = (depth + 1) % 3, q = (depth + 2) % 3; long alongP = 0, alongQ = 0;
            for (int i = 0; i + 2 < n; i += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = ix[i + e] * 3, b = ix[i + (e + 1) % 3] * 3;
                    float dp = Math.Abs(v[a + p] - v[b + p]), dq = Math.Abs(v[a + q] - v[b + q]);
                    if (dq == 0 && dp > 0.75f) alongP++; else if (dp == 0 && dq > 0.75f) alongQ++;
                }
            u = alongP >= alongQ ? p : q; w = alongP >= alongQ ? q : p;
        }
        private void Conform(float[] v, int vertexCount, int[] ix, int n, int d)
        {
            triCount = 0;
            GridAxes(v, ix, n, d, out int u, out int w);
            // Vertices per row, sorted along it.
            var byRow = new Dictionary<int, List<int>>();
            for (int i = 0; i < vertexCount; i++)
            {
                int key = (int)Math.Round(v[i * 3 + w] * RowKey);
                if (!byRow.TryGetValue(key, out var l)) byRow.Add(key, l = new List<int>());
                l.Add(i);
            }
            foreach (var l in byRow.Values) l.Sort((a, b) => { int c = v[a * 3 + u].CompareTo(v[b * 3 + u]); return c != 0 ? c : a.CompareTo(b); });
            var mid = new List<int>();
            for (int i = 0; i + 2 < n; i += 3)
            {
                int split = -1;
                for (int e = 0; e < 3; e++)
                {
                    int a = ix[i + e] * 3, b = ix[i + (e + 1) % 3] * 3;
                    if (v[a + w] == v[b + w] && Math.Abs(v[a + u] - v[b + u]) > 0.01f) { split = e; break; }
                }
                if (split < 0) { AddTri(ix[i], ix[i + 1], ix[i + 2]); continue; }
                int p = ix[i + split], q = ix[i + (split + 1) % 3], apex = ix[i + (split + 2) % 3];
                mid.Clear();
                var row = byRow[(int)Math.Round(v[p * 3 + w] * RowKey)];
                float pu = v[p * 3 + u], qu = v[q * 3 + u], lo = Math.Min(pu, qu), hi = Math.Max(pu, qu);
                int s = 0, t = row.Count;
                while (s < t) { int m = (s + t) / 2; if (v[row[m] * 3 + u] <= lo) s = m + 1; else t = m; }
                // Per column the vertex nearest the edge, if near enough.
                int best = -1; double bestD = JunctionReach; float at = float.NaN;
                for (; s < row.Count; s++)
                {
                    int c = row[s]; float cu = v[c * 3 + u];
                    if (cu >= hi) break;
                    if (cu != at) { if (best >= 0) mid.Add(best); best = -1; bestD = JunctionReach; at = cu; }
                    double f = (cu - pu) / (qu - pu), h = v[p * 3 + d] + (v[q * 3 + d] - v[p * 3 + d]) * f, dist = Math.Abs(v[c * 3 + d] - h);
                    if (dist < bestD) { bestD = dist; best = c; }
                }
                if (best >= 0) mid.Add(best);
                if (pu > qu) mid.Reverse();
                int last = p;
                foreach (int c in mid) { AddTri(last, c, apex); last = c; }
                AddTri(last, q, apex);
            }
        }

        // ---- Quadrics ----
        private void AddPlane(int vert, double a, double b, double c, double d, double weight)
        {
            int o = vert * 11;
            quad[o] += weight * a * a; quad[o + 1] += weight * a * b; quad[o + 2] += weight * a * c; quad[o + 3] += weight * a * d;
            quad[o + 4] += weight * b * b; quad[o + 5] += weight * b * c; quad[o + 6] += weight * b * d;
            quad[o + 7] += weight * c * c; quad[o + 8] += weight * c * d; quad[o + 9] += weight * d * d; quad[o + 10] += weight;
        }
        private double Area(int a, int b, int c)
        {
            a *= 3; b *= 3; c *= 3;
            double ux = pos[b] - pos[a], uy = pos[b + 1] - pos[a + 1], uz = pos[b + 2] - pos[a + 2];
            double wx = pos[c] - pos[a], wy = pos[c + 1] - pos[a + 1], wz = pos[c + 2] - pos[a + 2];
            double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
            return Math.Sqrt(nx * nx + ny * ny + nz * nz) / 2;
        }
        private double Thinness(int a, int p, int q)
        {
            a *= 3; p *= 3; q *= 3;
            double ux = pos[p] - pos[a], uy = pos[p + 1] - pos[a + 1], uz = pos[p + 2] - pos[a + 2];
            double wx = pos[q] - pos[a], wy = pos[q + 1] - pos[a + 1], wz = pos[q + 2] - pos[a + 2];
            double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
            return Math.Sqrt(nx * nx + ny * ny + nz * nz) / Math.Max(1e-12, Math.Max(ux * ux + uy * uy + uz * uz, wx * wx + wy * wy + wz * wz));
        }
        private bool Normal(int a, int b, int c, out double nx, out double ny, out double nz)
        {
            a *= 3; b *= 3; c *= 3;
            double ux = pos[b] - pos[a], uy = pos[b + 1] - pos[a + 1], uz = pos[b + 2] - pos[a + 2];
            double wx = pos[c] - pos[a], wy = pos[c + 1] - pos[a + 1], wz = pos[c + 2] - pos[a + 2];
            nx = uy * wz - uz * wy; ny = uz * wx - ux * wz; nz = ux * wy - uy * wx;
            double l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (l < 1e-12) return false;
            nx /= l; ny /= l; nz /= l; return true;
        }
        private void BuildRefs()
        {
            if (refStart.Length < vertCount + 1) { refStart = new int[Math.Max(vertCount + 1, refStart.Length * 2)]; refFill = new int[refStart.Length]; }
            Array.Clear(refStart, 0, vertCount + 1);
            for (int i = 0; i < triCount * 3; i++) refStart[tri[i] + 1]++;
            for (int i = 0; i < vertCount; i++) refStart[i + 1] += refStart[i];
            if (refList.Length < triCount * 3) refList = new int[Math.Max(triCount * 3, refList.Length * 2)];
            Array.Copy(refStart, refFill, vertCount);
            for (int i = 0; i < triCount * 3; i++) refList[refFill[tri[i]]++] = i;
        }
        private void BuildQuadrics()
        {
            if (quad.Length < vertCount * 11) quad = new double[Math.Max(vertCount * 11, quad.Length * 2)];
            Array.Clear(quad, 0, vertCount * 11);
            if (border.Length < vertCount) border = new bool[Math.Max(vertCount, border.Length * 2)];
            Array.Clear(border, 0, vertCount);
            BuildRefs();
            for (int t = 0; t < triCount; t++)
            {
                int a = tri[t * 3], b = tri[t * 3 + 1], c = tri[t * 3 + 2];
                if (!Normal(a, b, c, out double nx, out double ny, out double nz)) continue;
                double d = -(nx * pos[a * 3] + ny * pos[a * 3 + 1] + nz * pos[a * 3 + 2]);
                double area = Math.Max(1e-4, Area(a, b, c));
                AddPlane(a, nx, ny, nz, d, area); AddPlane(b, nx, ny, nz, d, area); AddPlane(c, nx, ny, nz, d, area);
                for (int e = 0; e < 3; e++)
                {
                    int p = tri[t * 3 + e], q = tri[t * 3 + (e + 1) % 3];
                    if (EdgeUses(p, q) != 1) continue;
                    border[p] = border[q] = true;
                    double ex = pos[q * 3] - pos[p * 3], ey = pos[q * 3 + 1] - pos[p * 3 + 1], ez = pos[q * 3 + 2] - pos[p * 3 + 2];
                    double bx = ey * nz - ez * ny, by = ez * nx - ex * nz, bz = ex * ny - ey * nx, l = Math.Sqrt(bx * bx + by * by + bz * bz);
                    if (l < 1e-12) continue;
                    bx /= l; by /= l; bz /= l;
                    double bd = -(bx * pos[p * 3] + by * pos[p * 3 + 1] + bz * pos[p * 3 + 2]);
                    double bw = BorderWeight * (ex * ex + ey * ey + ez * ez);
                    AddPlane(p, bx, by, bz, bd, bw); AddPlane(q, bx, by, bz, bd, bw);
                }
            }
        }
        private int EdgeUses(int p, int q)
        {
            int uses = 0;
            for (int k = refStart[p]; k < refStart[p + 1]; k++)
            {
                int t = refList[k] / 3 * 3;
                if (tri[t] == q || tri[t + 1] == q || tri[t + 2] == q) uses++;
            }
            return uses;
        }

        // ---- Collapse ----
        // Mean over the area a vertex stands for: the sum alone grew with every
        // triangle absorbed and stopped flat ground from merging.
        private const double BorderWeight = 10;
        private readonly double[] q10 = new double[11];
        private double Error(double x, double y, double z)
        {
            var q = q10;
            return q[0] * x * x + 2 * q[1] * x * y + 2 * q[2] * x * z + 2 * q[3] * x + q[4] * y * y + 2 * q[5] * y * z + 2 * q[6] * y + q[7] * z * z + 2 * q[8] * z + q[9];
        }
        // Best place for the merged vertex: an end, the middle, or the point
        // of least error when that is well defined and near the edge.
        private double Place(int a, int b, out double x, out double y, out double z)
        {
            for (int i = 0; i < 11; i++) q10[i] = quad[a * 11 + i] + quad[b * 11 + i];
            double total = q10[10]; if (total <= 0) { x = pos[a * 3]; y = pos[a * 3 + 1]; z = pos[a * 3 + 2]; return 0; }
            for (int i = 0; i < 10; i++) q10[i] /= total;
            double ax = pos[a * 3], ay = pos[a * 3 + 1], az = pos[a * 3 + 2], bx = pos[b * 3], by = pos[b * 3 + 1], bz = pos[b * 3 + 2];
            x = ax; y = ay; z = az; double best = Error(ax, ay, az), e = Error(bx, by, bz);
            if (border[a] == border[b] ? e < best : border[b]) { x = bx; y = by; z = bz; best = e; }
            if (border[a] != border[b]) return Math.Max(0, best); // the border end stays put
            double mx = (ax + bx) / 2, my = (ay + by) / 2, mz = (az + bz) / 2;
            e = Error(mx, my, mz); if (e < best) { x = mx; y = my; z = mz; best = e; }
            var q = q10;
            double det = q[0] * (q[4] * q[7] - q[5] * q[5]) - q[1] * (q[1] * q[7] - q[5] * q[2]) + q[2] * (q[1] * q[5] - q[4] * q[2]);
            if (Math.Abs(det) > 1e-3)
            {
                double sx = -(q[3] * (q[4] * q[7] - q[5] * q[5]) - q[1] * (q[6] * q[7] - q[5] * q[8]) + q[2] * (q[6] * q[5] - q[4] * q[8])) / det;
                double sy = -(q[0] * (q[6] * q[7] - q[8] * q[5]) - q[3] * (q[1] * q[7] - q[5] * q[2]) + q[2] * (q[1] * q[8] - q[6] * q[2])) / det;
                double sz = -(q[0] * (q[4] * q[8] - q[5] * q[6]) - q[1] * (q[1] * q[8] - q[6] * q[2]) + q[3] * (q[1] * q[5] - q[4] * q[2])) / det;
                double len2 = (ax - bx) * (ax - bx) + (ay - by) * (ay - by) + (az - bz) * (az - bz);
                double off2 = (sx - mx) * (sx - mx) + (sy - my) * (sy - my) + (sz - mz) * (sz - mz);
                if (off2 <= len2) { e = Error(sx, sy, sz); if (e < best) { x = sx; y = sy; z = sz; best = e; } }
            }
            return Math.Max(0, best);
        }
        // True when moving vertex a (merging with b) to (x,y,z) would turn a
        // triangle around a over or make a needle of it.
        private bool Flips(int a, int b, double x, double y, double z)
        {
            for (int k = refStart[a]; k < refStart[a + 1]; k++)
            {
                int corner = refList[k], t = corner / 3;
                if (dead[t]) continue;
                int i = corner - t * 3, p = tri[t * 3 + (i + 1) % 3], q = tri[t * 3 + (i + 2) % 3];
                if (p == b || q == b) continue;
                double ux = pos[p * 3] - x, uy = pos[p * 3 + 1] - y, uz = pos[p * 3 + 2] - z;
                double wx = pos[q * 3] - x, wy = pos[q * 3 + 1] - y, wz = pos[q * 3 + 2] - z;
                double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
                double l = Math.Sqrt(nx * nx + ny * ny + nz * nz), ul = ux * ux + uy * uy + uz * uz, wl = wx * wx + wy * wy + wz * wz;
                if (l < 1e-9) return true;
                if (!Normal(a, p, q, out double ox2, out double oy2, out double oz2)) continue;
                // The scan is full of long thin strips: a needle is refused
                // only when it is thinner than the one it replaces.
                if (l <= 0.05 * Math.Max(ul, wl) && l / Math.Max(ul, wl) < Thinness(a, p, q)) return true;
                if ((nx * ox2 + ny * oy2 + nz * oz2) / l < 0.5) return true;
            }
            return false;
        }
        // Collapsing an edge whose ends share more neighbours than the
        // triangles on it would pinch the surface together.
        private bool Pinches(int a, int b)
        {
            shared.Clear(); int common = 0, onEdge = 0;
            for (int k = refStart[a]; k < refStart[a + 1]; k++)
            {
                int t = refList[k] / 3; if (dead[t]) continue;
                bool has = false;
                for (int i = 0; i < 3; i++) { int c = tri[t * 3 + i]; if (c == b) has = true; else if (c != a) shared.Add(c); }
                if (has) onEdge++;
            }
            seen.Clear();
            for (int k = refStart[b]; k < refStart[b + 1]; k++)
            {
                int t = refList[k] / 3; if (dead[t]) continue;
                for (int i = 0; i < 3; i++) { int c = tri[t * 3 + i]; if (c != a && c != b && shared.Contains(c) && seen.Add(c)) common++; }
            }
            return common > onEdge || border[a] && border[b] && onEdge != 1;
        }
        private readonly HashSet<int> shared = new HashSet<int>(), seen = new HashSet<int>();

        private void Collapse(double maxError)
        {
            if (dead.Length < triCount) dead = new bool[Math.Max(triCount, dead.Length * 2)];
            if (dirty.Length < vertCount) dirty = new bool[Math.Max(vertCount, dirty.Length * 2)];
            double limit = maxError * maxError;
            // Flat ground first, then rising error; the last threshold is
            // repeated while it still removes a fair share.
            double[] steps = { 1e-4, 4e-3, 0.03, 0.12, 0.35, 1, 1, 1, 1, 1 };
            for (int pass = 0; pass < steps.Length && triCount > 0; pass++)
            {
                BuildRefs();
                Array.Clear(dead, 0, triCount); Array.Clear(dirty, 0, vertCount);
                double threshold = limit * steps[pass];
                int removed = 0;
                for (int t = 0; t < triCount; t++)
                {
                    if (dead[t]) continue;
                    for (int e = 0; e < 3; e++)
                    {
                        int a = tri[t * 3 + e], b = tri[t * 3 + (e + 1) % 3];
                        // A vertex takes part in one collapse per pass: its
                        // triangle list is only right until then.
                        if (dirty[a] || dirty[b]) continue;
                        if (Place(a, b, out double x, out double y, out double z) > threshold) continue;
                        if (Flips(a, b, x, y, z) || Flips(b, a, x, y, z) || Pinches(a, b)) continue;
                        // Neighbours' lists stay valid (b's triangles now
                        // name a), but a and b are done for this pass.
                        for (int k = refStart[b]; k < refStart[b + 1]; k++)
                        {
                            int corner = refList[k], u = corner / 3; if (dead[u]) continue;
                            if (tri[u * 3] == a || tri[u * 3 + 1] == a || tri[u * 3 + 2] == a) { dead[u] = true; removed++; }
                            else tri[corner] = a;
                        }
                        pos[a * 3] = x; pos[a * 3 + 1] = y; pos[a * 3 + 2] = z;
                        for (int i = 0; i < 11; i++) quad[a * 11 + i] += quad[b * 11 + i];
                        border[a] |= border[b];
                        dirty[a] = dirty[b] = true;
                        break;
                    }
                }
                int w = 0;
                for (int t = 0; t < triCount; t++)
                {
                    if (dead[t]) continue;
                    if (w != t) { tri[w * 3] = tri[t * 3]; tri[w * 3 + 1] = tri[t * 3 + 1]; tri[w * 3 + 2] = tri[t * 3 + 2]; }
                    w++;
                }
                int before = triCount; triCount = w;
                Trace?.Invoke(pass, before, w);
                if (pass >= 5 && removed < before / 25) break;
                // Flat ground keeps merging at the first threshold.
                if (pass < 5 && removed > before / 4 && repeats++ < 12) pass--;
            }
            repeats = 0;
        }
        private int repeats;
        public static Action<int, int, int> Trace; // pass, triangles before and after (offline tool)

        private void Output()
        {
            if (refFill.Length < vertCount) refFill = new int[vertCount];
            for (int i = 0; i < vertCount; i++) refFill[i] = -1;
            if (Indices.Length < triCount * 3) Indices = new int[Math.Max(triCount * 3, Indices.Length * 2)];
            int n = 0;
            for (int i = 0; i < triCount * 3; i++)
            {
                int a = tri[i];
                if (refFill[a] < 0)
                {
                    if (Vertices.Length < (n + 1) * 3) Array.Resize(ref Vertices, Math.Max(3072, Vertices.Length * 2));
                    refFill[a] = n;
                    Vertices[n * 3] = (float)(pos[a * 3] + ox); Vertices[n * 3 + 1] = (float)(pos[a * 3 + 1] + oy); Vertices[n * 3 + 2] = (float)(pos[a * 3 + 2] + oz);
                    n++;
                }
                Indices[i] = refFill[a];
            }
            VertexCount = n; TriangleCount = triCount;
        }
    }
}

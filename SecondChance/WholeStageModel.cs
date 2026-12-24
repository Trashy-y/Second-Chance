using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace SecondChance
{
    // A list outside the game's managed memory: big ones there meant collections,
    // and those are stutters (v0.7.304).
    internal sealed unsafe class Raw<T> : IDisposable, IEnumerable<T> where T : unmanaged
    {
        public T* At; public int Count; private int room;
        public Raw() { }
        public Raw(int n) { Take(n); } // not cleared
        public int Length => Count;
        public T this[int i] { get => At[i]; set => At[i] = value; } // no range check
        public Span<T> Span => new Span<T>(At, Count);
        public void Clear() => Count = 0;
        public void Size(int n) { Count = 0; Take(n); } // not cleared
        public void Room(int n) { if (n > room) Grow(n); }
        public void AddRange(Raw<T> other) { int n = other.Count; if (n == 0) return; var to = Take(n); Buffer.MemoryCopy(other.At, to, (long)n * sizeof(T), (long)n * sizeof(T)); }
        public void RemoveRange(int from, int n) { long after = (long)(Count - from - n) * sizeof(T); if (after > 0) Buffer.MemoryCopy(At + from + n, At + from, after, after); Count -= n; }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        public IEnumerator<T> GetEnumerator() { for (int i = 0; i < Count; i++) yield return this[i]; }
        public void Add(T value) { if (Count == room) Grow(Count + 1); At[Count++] = value; }
        public T* Take(int n) { if (Count + n > room) Grow(Count + n); Count += n; return At + Count - n; } // not cleared
        // Not ReAllocHGlobal: the game's Mono calls growing nothing "out of memory" (v0.7.306).
        private void Grow(int need)
        {
            int size = Math.Max(need, Math.Max(256, room + room / 2)); var to = (T*)System.Runtime.InteropServices.Marshal.AllocHGlobal((IntPtr)((long)size * sizeof(T)));
            if (At != null) { Buffer.MemoryCopy(At, to, (long)size * sizeof(T), (long)Count * sizeof(T)); System.Runtime.InteropServices.Marshal.FreeHGlobal((IntPtr)At); }
            At = to; room = size;
        }
        public Raw<T> Copy() { var a = new Raw<T>(); a.Room(Count); a.AddRange(this); return a; }
        public T[] ToArray() { var a = new T[Count]; if (Count > 0) fixed (T* to = a) Buffer.MemoryCopy(At, to, (long)Count * sizeof(T), (long)Count * sizeof(T)); return a; }
        public void Dispose() { if (At != null) System.Runtime.InteropServices.Marshal.FreeHGlobal((IntPtr)At); At = null; Count = room = 0; GC.SuppressFinalize(this); }
        ~Raw() { if (At != null) System.Runtime.InteropServices.Marshal.FreeHGlobal((IntPtr)At); }
    }
    // One light mesh of a whole stage for the X-ray view (v0.7.204). The map's
    // pages are far finer than a picture of the entire stage can show, so
    // corners are merged on a coarse grid. Scenery nobody can reach is left
    // out: stage models include props standing far outside the playable area.
    // No Unity types here: the offline tests build it too.
    internal sealed unsafe class WholeStageModel
    {
        public sealed class Chunk { public Raw<float> Position, Normal, Edge, Line; public Raw<int> Index; public void Dispose() { Position?.Dispose(); Normal?.Dispose(); Edge?.Dispose(); Line?.Dispose(); Index?.Dispose(); } }
        public readonly List<Chunk> Chunks = new List<Chunk>();
        public int SourceTriangles, SceneryTriangles, Triangles;
        // What the camera frames: the walkable ground when it is known.
        public float CentreX, CentreY, CentreZ, Radius, HalfHeight, LineEvery;

        public const float Voxel = 8f, Column = 4f, Reach = 80f, Outline = 60f, Merge = 1f;
        private const int ChunkTriangles = 24000;

        // Height lines (v0.7.241): where the surface crosses every full LineEvery
        // metres. x, y, z, distance to walkable ground per point, two to a line,
        // lifted off the surface.
        public const float LineLift = 0.5f;
        public static Raw<float> HeightLines(Raw<float> p, Raw<float> n, Raw<float> edge, Raw<int> index, float every)
        {
            var lines = new Raw<float>(); float* q = stackalloc float[4];
            for (int t = 0; t + 2 < index.Length; t += 3)
            {
                // Not on cliffs, where they pile up into noise (v0.7.251).
                int i0 = index[t] * 3, i1 = index[t + 1] * 3, i2 = index[t + 2] * 3; float ux = p[i1] - p[i0], uy = p[i1 + 1] - p[i0 + 1], uz = p[i1 + 2] - p[i0 + 2], wx = p[i2] - p[i0], wy = p[i2 + 1] - p[i0 + 1], wz = p[i2 + 2] - p[i0 + 2];
                float nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx; if (ny * ny * 3f < nx * nx + nz * nz) continue;
                float low = float.MaxValue, high = float.MinValue; for (int k = 0; k < 3; k++) { float y = p[index[t + k] * 3 + 1]; low = Math.Min(low, y); high = Math.Max(high, y); }
                for (float at = (float)Math.Ceiling(low / every) * every; at < high; at += every)
                {
                    int found = 0, start = lines.Count;
                    for (int k = 0; k < 3 && found < 2; k++)
                    {
                        int a = index[t + k], b = index[t + (k + 1) % 3]; float ya = p[a * 3 + 1], yb = p[b * 3 + 1]; if (ya < at == yb < at) continue;
                        float f = (at - ya) / (yb - ya); found++;
                        for (int c = 0; c < 3; c++) q[c] = p[a * 3 + c] + (p[b * 3 + c] - p[a * 3 + c]) * f + (n[a * 3 + c] + (n[b * 3 + c] - n[a * 3 + c]) * f) * LineLift;
                        q[3] = edge[a] + (edge[b] - edge[a]) * f; float* to = lines.Take(4); for (int c = 0; c < 4; c++) to[c] = q[c];
                    }
                    if (found < 2) lines.Count = start;
                }
            }
            return lines;
        }

        // Columns within Reach of walkable ground, as a plain grid: heavy stages
        // ask it millions of times.
        private sealed class NearGround
        {
            private readonly int x0, z0, w, h; private readonly float[] away;
            public NearGround(float[] nodes)
            {
                float ax = float.MaxValue, az = float.MaxValue, bx = float.MinValue, bz = float.MinValue;
                for (int i = 0; i < nodes.Length; i += 3) { ax = Math.Min(ax, nodes[i]); bx = Math.Max(bx, nodes[i]); az = Math.Min(az, nodes[i + 2]); bz = Math.Max(bz, nodes[i + 2]); }
                x0 = (int)Math.Floor((ax - Reach) / Column) - 1; z0 = (int)Math.Floor((az - Reach) / Column) - 1;
                w = (int)Math.Ceiling((bx + Reach) / Column) + 2 - x0; h = (int)Math.Ceiling((bz + Reach) / Column) + 2 - z0;
                away = new float[w * h]; for (int i = 0; i < away.Length; i++) away[i] = float.MaxValue;
                int r = (int)(Reach / Column); var done = new HashSet<(int, int)>();
                for (int i = 0; i < nodes.Length; i += 3)
                {
                    int cx = (int)Math.Floor(nodes[i] / Column) - x0, cz = (int)Math.Floor(nodes[i + 2] / Column) - z0;
                    if (!done.Add((cx, cz))) continue;
                    for (int z = -r; z <= r; z++) { int half = (int)Math.Sqrt(r * r - z * z); for (int x = -half; x <= half; x++) { int at = (cz + z) * w + cx + x; float d = (x * x + z * z) * Column * Column; if (d < away[at]) away[at] = d; } }
                }
                for (int i = 0; i < away.Length; i++) away[i] = away[i] == float.MaxValue ? Reach * 1.5f : (float)Math.Sqrt(away[i]);
            }
            // Metres to walkable ground, smooth between the grid's columns.
            public float Away(float x, float z)
            {
                float gx = x / Column - 0.5f - x0, gz = z / Column - 0.5f - z0; int cx = (int)Math.Floor(gx), cz = (int)Math.Floor(gz);
                if (cx < 0 || cz < 0 || cx + 1 >= w || cz + 1 >= h) return Reach * 1.5f;
                float fx = gx - cx, fz = gz - cz; int at = cz * w + cx;
                return (away[at] * (1 - fx) + away[at + 1] * fx) * (1 - fz) + (away[at + w] * (1 - fx) + away[at + w + 1] * fx) * fz;
            }
            public bool Has(float x, float z)
            {
                int cx = (int)Math.Floor(x / Column) - x0, cz = (int)Math.Floor(z / Column) - z0;
                return cx >= 0 && cz >= 0 && cx < w && cz < h && away[cz * w + cx] <= Reach;
            }
            public bool Touches(float ax, float az, float size)
            {
                for (float x = ax; x <= ax + size; x += Column) for (float z = az; z <= az + size; z += Column) if (Has(x, z)) return true;
                return false;
            }
        }
        // One number per 8m block; blocks lie within +-8km of the origin.
        private static long Block(int x, int y, int z) => (long)(x + 1024) << 24 | (long)(y + 1024) << 12 | (long)(z + 1024);
        private static (int, int, int) VoxelOf(float x, float y, float z) => ((int)Math.Floor(x / Voxel), (int)Math.Floor(y / Voxel), (int)Math.Floor(z / Voxel));

        // Whole numbers to numbers, much quicker than a Dictionary here (v0.7.304).
        private sealed class LongMap : IDisposable
        {
            private Raw<long> keys; private Raw<int> values, stamp; private int mask, count, now = 1;
            public LongMap() { Make(1 << 12); }
            private void Make(int n) { keys = new Raw<long>(); keys.Take(n); values = new Raw<int>(); values.Take(n); stamp = new Raw<int>(); int* s = stamp.Take(n); for (int i = 0; i < n; i++) s[i] = 0; mask = n - 1; }
            public void Clear() { count = 0; now++; }
            public void Dispose() { keys.Dispose(); values.Dispose(); stamp.Dispose(); }
            private static int Slot(long k) => (int)((ulong)k * 0x9E3779B97F4A7C15UL >> 32);
            // The value of this key; a new key gets value and says so.
            public int GetOrAdd(long key, int value, out bool added)
            {
                int i = Slot(key) & mask; int* s = stamp.At; long* k = keys.At;
                while (s[i] == now) { if (k[i] == key) { added = false; return values.At[i]; } i = i + 1 & mask; }
                added = true; k[i] = key; values.At[i] = value; s[i] = now; if (++count * 2 > mask) Grow();
                return value;
            }
            public void AddAll(LongMap other) { for (int j = 0; j <= other.mask; j++) if (other.stamp.At[j] == other.now) GetOrAdd(other.keys.At[j], 0, out _); }
            public bool Has(long key) { int i = Slot(key) & mask; while (stamp.At[i] == now) { if (keys.At[i] == key) return true; i = i + 1 & mask; } return false; }
            private void Grow()
            {
                var k = keys; var v = values; var s = stamp; int n = mask + 1, was = now; Make(n * 2); now = 1;
                for (int j = 0; j < n; j++) { if (s.At[j] != was) continue; int i = Slot(k.At[j]) & mask; while (stamp.At[i] == 1) i = i + 1 & mask; keys.At[i] = k.At[j]; values.At[i] = v.At[j]; stamp.At[i] = 1; }
                k.Dispose(); v.Dispose(); s.Dispose();
            }
        }
        public string Times = ""; // how long each step took, for the log

        // nodes: x,y,z of every walkable spot, or null to keep everything.
        public static WholeStageModel Build(ModelMap map, float[] nodes, int workers, Func<bool> stop = null)
        {
            // Far pages are never even built: Sundered Grove keeps a quarter of its own.
            var ground = Walkable(nodes) ? new NearGround(nodes) : null;
            var keys = map.PageKeys().Where(k => ground == null || ground.Touches(k.Item1 * ModelMap.PageSize, k.Item2 * ModelMap.PageSize, ModelMap.PageSize))
                // Neighbours end up in the same chunk, so a view of one place skips the rest.
                .OrderBy(k => (int)Math.Floor(k.Item1 / 3f)).ThenBy(k => (int)Math.Floor(k.Item2 / 3f)).ThenBy(k => k.Item1).ThenBy(k => k.Item2).ToArray();
            var parts = new Part[keys.Length]; var watch = System.Diagnostics.Stopwatch.StartNew(); var solid = new LongMap(); Func<float, float, bool> keep = ground != null ? ground.Has : (Func<float, float, bool>)null;
            try
            {
                workers = Math.Max(1, workers); int next = -1;
                Parallel.For(0, workers, new ParallelOptions { MaxDegreeOfParallelism = workers }, w => Quietly(() =>
                {
                    using var blocks = new LongMap(); using var page = new ModelMap.Plain();
                    var own = map.Worker();
                    for (int i; (i = System.Threading.Interlocked.Increment(ref next)) < keys.Length;)
                    {
                        if (stop != null && stop()) return;
                        own.BuildPlain(keys[i].Item1, keys[i].Item2, keep, page);
                        parts[i] = new Part(page); if (ground != null) MarkSolid(parts[i], blocks);
                    }
                    lock (solid) solid.AddAll(blocks);
                }));
                if (stop != null && stop()) return null;
                long made = watch.ElapsedMilliseconds; var model = FromTriangles(parts, nodes, stop, MaxTriangles, ground, solid, workers);
                if (model != null) model.Times = "pages " + made + "ms, merging " + (watch.ElapsedMilliseconds - made) + "ms, " + workers + " workers"; return model;
            }
            finally { solid.Dispose(); foreach (var part in parts) part?.Free(); }
        }
        // Background work gives way to the game's own threads (v0.7.281).
        public static void Quietly(Action work)
        {
            var thread = System.Threading.Thread.CurrentThread; var was = thread.Priority;
            try { thread.Priority = System.Threading.ThreadPriority.BelowNormal; work(); } finally { thread.Priority = was; }
        }

        // One page's triangles outside the game's managed memory: Sundered
        // Grove needs 300MB of them for a few seconds, and every collection
        // that caused was a stutter just after arriving (v0.7.281).
        private sealed class Part
        {
            public float* V, N; public readonly int Length, Skipped; private IntPtr memory;
            public Part(float[] v, float[] n, int length, NearGround near)
            {
                int kept = length;
                if (near != null)
                {
                    // Scenery is dropped here, before it is stored.
                    kept = 0;
                    for (int o = 0; o + 8 < length; o += 9)
                    {
                        if (!near.Has((v[o] + v[o + 3] + v[o + 6]) / 3f, (v[o + 2] + v[o + 5] + v[o + 8]) / 3f)) { Skipped++; continue; }
                        if (kept != o) { Array.Copy(v, o, v, kept, 9); Array.Copy(n, o, n, kept, 9); }
                        kept += 9;
                    }
                }
                Length = kept; if (kept == 0) return;
                memory = System.Runtime.InteropServices.Marshal.AllocHGlobal((IntPtr)(kept * 8L)); V = (float*)memory; N = V + kept;
                System.Runtime.InteropServices.Marshal.Copy(v, 0, (IntPtr)V, kept); System.Runtime.InteropServices.Marshal.Copy(n, 0, (IntPtr)N, kept);
            }
            public Part(ModelMap.Plain page)
            {
                Length = page.Triangles * 9; Skipped = page.Skipped; if (Length == 0) return;
                memory = System.Runtime.InteropServices.Marshal.AllocHGlobal((IntPtr)(Length * 8L)); V = (float*)memory; N = V + Length;
                Buffer.MemoryCopy(page.V.At, V, Length * 4L, Length * 4L); Buffer.MemoryCopy(page.N.At, N, Length * 4L, Length * 4L);
            }
            public void Free() { if (memory != IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeHGlobal(memory); memory = IntPtr.Zero; V = N = null; }
        }

        // Sundered Grove alone keeps 5M triangles at 1m; heavy stages are merged
        // more coarsely until they fit.
        public const int MaxTriangles = 900000;
        public float MergedAt;
        private static bool Walkable(float[] nodes) => nodes != null && nodes.Length >= 30;
        public static WholeStageModel FromTriangles(IReadOnlyList<(float[] V, float[] N)> triangles, float[] nodes, Func<bool> stop = null, int most = MaxTriangles)
        {
            var near = Walkable(nodes) ? new NearGround(nodes) : null;
            var parts = triangles.Where(p => p.V != null).Select(p => new Part((float[])p.V.Clone(), (float[])p.N.Clone(), p.V.Length, near)).ToArray();
            using var solid = new LongMap(); if (near != null) foreach (var part in parts) MarkSolid(part, solid);
            try { return FromTriangles(parts, nodes, stop, most, near, solid, 2); } finally { foreach (var part in parts) part.Free(); }
        }
        private static WholeStageModel FromTriangles(Part[] parts, float[] nodes, Func<bool> stop, int most, NearGround near, LongMap solid, int workers)
        {
            var reached = near != null ? Reached(solid, nodes) : null;
            // About a third of a stage's triangles survive the first merge.
            long source = 0; foreach (var part in parts) source += part.Length / 9 + part.Skipped;
            for (float merge = source > most * 3L ? Merge * 2.25f : Merge; ; merge *= 1.5f)
            {
                var model = Merged(parts, nodes, near, reached, stop, merge, merge * 1.5f > 4f ? int.MaxValue : most, workers);
                if (model == null || model.Triangles <= most || merge * 1.5f > 4f)
                {
                    if (model != null) { model.LineEvery = model.HalfHeight > 90f ? 20f : 10f; Parallel.ForEach(model.Chunks, new ParallelOptions { MaxDegreeOfParallelism = workers }, c => Quietly(() => c.Line = HeightLines(c.Position, c.Normal, c.Edge, c.Index, model.LineEvery))); }
                    return model;
                }
            }
        }
        private static WholeStageModel Merged(Part[] parts, float[] nodes, NearGround near, HashSet<long> reached, Func<bool> stop, float merge, int most, int workers)
        {
            var model = new WholeStageModel { MergedAt = merge };
            // Cliffs end in a clean flat base a little under the lowest ground,
            // where the hologram stands on its table (v0.7.211).
            float floor = float.NegativeInfinity;
            if (near != null) { floor = float.MaxValue; for (int i = 1; i < nodes.Length; i += 3) floor = Math.Min(floor, nodes[i]); floor -= Base; } // the very lowest: a low arena may hold few nodes (moon2)
            model.Floor = floor;
            // Neighbouring pages in a few equal runs, each merged on its own (v0.7.304).
            long all = 0; foreach (var part in parts) all += part.Length; int runs = Math.Max(1, (int)Math.Min(workers * 2, all / 9 / 60000)); var first = new int[runs + 1]; first[runs] = parts.Length; long sum = 0;
            for (int i = 0, r = 1; i < parts.Length && r < runs; i++) { sum += parts[i].Length; while (r < runs && sum >= all * r / runs) first[r++] = i + 1; }
            var some = new WholeStageModel[runs]; int kept = 0, next = -1;
            Parallel.For(0, Math.Min(workers, runs), new ParallelOptions { MaxDegreeOfParallelism = workers }, w => Quietly(() =>
            {
                for (int r; (r = System.Threading.Interlocked.Increment(ref next)) < runs;)
                {
                    some[r] = MergedRun(parts, first[r], first[r + 1], near, reached, () => stop != null && stop() || System.Threading.Volatile.Read(ref kept) > most, merge, floor, n => System.Threading.Interlocked.Add(ref kept, n));
                }
            }));
            if (stop != null && stop()) return null;
            model.Triangles = kept; if (kept > most) return model; // too fine: tried again coarser
            foreach (var r in some) { model.Chunks.AddRange(r.Chunks); model.SourceTriangles += r.SourceTriangles; model.SceneryTriangles += r.SceneryTriangles; }
            model.Frame(near != null ? nodes : null);
            return model;
        }
        private static WholeStageModel MergedRun(Part[] parts, int from, int to, NearGround near, HashSet<long> reached, Func<bool> stop, float merge, float floor, Action<int> flushed)
        {
            var model = new WholeStageModel();
            bool filter = near != null;
            using var corners = new LongMap(); using var seen = new LongMap(); long lastBlock = -1; bool lastReached = false;
            using var pos = new Raw<float>(); using var nor = new Raw<float>(); using var idx = new Raw<int>();
            var id = new int[3];
            void Flush()
            {
                if (idx.Count == 0) return;
                float* m = nor.At;
                for (int i = 0; i < nor.Count; i += 3)
                {
                    float l = (float)Math.Sqrt(m[i] * m[i] + m[i + 1] * m[i + 1] + m[i + 2] * m[i + 2]);
                    if (l > 1e-6f) { m[i] /= l; m[i + 1] /= l; m[i + 2] /= l; } else m[i + 1] = 1f;
                }
                flushed(idx.Count / 3);
                var edge = new Raw<float>(pos.Count / 3); // 0.5 is where the outline runs
                edge.Span.Clear(); if (filter) for (int i = 0; i < edge.Length; i++) edge[i] = Math.Min(1f, 0.5f * near.Away(pos.At[i * 3], pos.At[i * 3 + 2]) / Outline);
                model.Chunks.Add(new Chunk { Edge = edge, Position = pos.Copy(), Normal = nor.Copy(), Index = idx.Copy() });
                corners.Clear(); seen.Clear(); pos.Count = nor.Count = idx.Count = 0;
            }
            float* cutV = stackalloc float[18]; float* cutN = stackalloc float[18];
            for (int p = from; p < to; p++)
            {
                if (stop()) return model;
                var part = parts[p]; var v = part.V; var n = part.N; model.SourceTriangles += part.Skipped; model.SceneryTriangles += part.Skipped;
                for (int o = 0; o + 8 < part.Length; o += 9)
                {
                    model.SourceTriangles++;
                    float cx = (v[o] + v[o + 3] + v[o + 6]) / 3f, cy = (v[o + 1] + v[o + 4] + v[o + 7]) / 3f, cz = (v[o + 2] + v[o + 5] + v[o + 8]) / 3f;
                    if (filter) { long block = BlockAt(cx, cy, cz); if (block != lastBlock) { lastBlock = block; lastReached = reached.Contains(block); } if (!lastReached) { model.SceneryTriangles++; continue; } }
                    if (v[o + 1] < floor || v[o + 4] < floor || v[o + 7] < floor)
                    {
                        int left = ClipBelow(v, n, o, floor, cutV, cutN);
                        for (int q = 0; q < left; q++) Add(cutV, cutN, q * 9);
                    }
                    else Add(v, n, o);
                }
                if (idx.Count >= ChunkTriangles * 3) Flush();
            }
            Flush();
            return model;
            void Add(float* v, float* n, int o)
            {
                    float fx = n[o] + n[o + 3] + n[o + 6], fy = n[o + 1] + n[o + 4] + n[o + 7], fz = n[o + 2] + n[o + 5] + n[o + 8];
                    // Corners merge only with corners facing the same way, so
                    // ledges and thin walls keep both of their sides.
                    float ax = Math.Abs(fx), ay = Math.Abs(fy), az = Math.Abs(fz);
                    int side = ay >= ax && ay >= az ? (fy >= 0 ? 0 : 1) : ax >= az ? (fx >= 0 ? 2 : 3) : fz >= 0 ? 4 : 5;
                    for (int k = 0; k < 3; k++)
                    {
                        float x = v[o + k * 3], y = v[o + k * 3 + 1], z = v[o + k * 3 + 2];
                        long key = ((long)Math.Round(x / merge) + 65536 << 44) ^ ((long)Math.Round(y / merge) + 65536 << 24) ^ ((long)Math.Round(z / merge) + 65536 << 3) ^ side;
                        id[k] = corners.GetOrAdd(key, pos.Count / 3, out bool added);
                        if (added)
                        {
                            pos.Add(x); pos.Add(y); pos.Add(z); nor.Add(0f); nor.Add(0f); nor.Add(0f);
                        }
                        float* m = nor.At + id[k] * 3; m[0] += n[o + k * 3]; m[1] += n[o + k * 3 + 1]; m[2] += n[o + k * 3 + 2];
                    }
                    if (id[0] == id[1] || id[1] == id[2] || id[0] == id[2]) return; // smaller than the grid
                    int a = id[0], b = id[1], c = id[2];
                    if (ModelMap.Backwards(v[o], v[o + 1], v[o + 2], v[o + 3], v[o + 4], v[o + 5], v[o + 6], v[o + 7], v[o + 8], fx, fy, fz)) (b, c) = (c, b);
                    int lo = Math.Min(a, Math.Min(b, c)), hi = Math.Max(a, Math.Max(b, c));
                    seen.GetOrAdd((long)lo << 42 | (long)(a + b + c - lo - hi) << 21 | (long)hi, 0, out bool fresh); if (!fresh) return;
                    idx.Add(a); idx.Add(b); idx.Add(c);
            }
        }
        public const float Base = 25f;
        public float Floor = float.NegativeInfinity;
        // The part of a triangle above the floor, as 0 to 2 triangles.
        private static int ClipBelow(float* v, float* n, int o, float floor, float* outV, float* outN)
        {
            int count = 0; Span<float> pv = stackalloc float[12]; Span<float> pn = stackalloc float[12];
            for (int k = 0; k < 3; k++)
            {
                int a = o + k * 3, b = o + (k + 1) % 3 * 3; bool inA = v[a + 1] >= floor, inB = v[b + 1] >= floor;
                if (inA) { for (int j = 0; j < 3; j++) { pv[count * 3 + j] = v[a + j]; pn[count * 3 + j] = n[a + j]; } count++; }
                if (inA == inB) continue;
                float t = (floor - v[a + 1]) / (v[b + 1] - v[a + 1]);
                for (int j = 0; j < 3; j++) { pv[count * 3 + j] = v[a + j] + (v[b + j] - v[a + j]) * t; pn[count * 3 + j] = n[a + j] + (n[b + j] - n[a + j]) * t; }
                pv[count * 3 + 1] = floor; count++;
            }
            for (int q = 0; q + 2 < count; q++) for (int k = 0; k < 3; k++) for (int j = 0; j < 3; j++) { int from = (k == 0 ? 0 : q + k) * 3 + j; outV[q * 9 + k * 3 + j] = pv[from]; outN[q * 9 + k * 3 + j] = pn[from]; }
            return Math.Max(0, count - 2);
        }

        // Every 8m block of the model that hangs together with walkable ground.
        private static long BlockAt(float x, float y, float z) { var q = VoxelOf(x, y, z); return Block(q.Item1, q.Item2, q.Item3); }
        private static void MarkSolid(Part part, LongMap solid)
        {
            long last = -1;
            void Mark(float x, float y, float z) { long q = BlockAt(x, y, z); if (q != last) solid.GetOrAdd(last = q, 0, out _); }
            {
                var v = part.V;
                for (int o = 0; o + 8 < part.Length; o += 9)
                {
                    float cx = (v[o] + v[o + 3] + v[o + 6]) / 3f, cz = (v[o + 2] + v[o + 5] + v[o + 8]) / 3f;
                    Mark(cx, (v[o + 1] + v[o + 4] + v[o + 7]) / 3f, cz);
                    float Edge(int a, int b) { float x = v[o + a] - v[o + b], y = v[o + a + 1] - v[o + b + 1], z = v[o + a + 2] - v[o + b + 2]; return x * x + y * y + z * z; }
                    float longest = (float)Math.Sqrt(Math.Max(Edge(0, 3), Math.Max(Edge(3, 6), Edge(0, 6))));
                    int steps = Math.Min(64, 1 + (int)(longest / (Voxel * 0.6f)));
                    for (int i = 0; i <= steps; i++)
                        for (int j = 0; j <= steps - i; j++)
                        {
                            float a = i / (float)steps, b = j / (float)steps, c = 1f - a - b;
                            Mark(v[o] * a + v[o + 3] * b + v[o + 6] * c, v[o + 1] * a + v[o + 4] * b + v[o + 7] * c, v[o + 2] * a + v[o + 5] * b + v[o + 8] * c);
                        }
                }
            }
        }
        private static HashSet<long> Reached(LongMap solid, float[] nodes)
        {
            var reached = new HashSet<long>(); var open = new Queue<(int, int, int)>();
            void Around((int, int, int) p)
            {
                for (int x = p.Item1 - 1; x <= p.Item1 + 1; x++) for (int y = p.Item2 - 1; y <= p.Item2 + 1; y++) for (int z = p.Item3 - 1; z <= p.Item3 + 1; z++)
                { long q = Block(x, y, z); if (solid.Has(q) && reached.Add(q)) open.Enqueue((x, y, z)); }
            }
            for (int i = 0; i < nodes.Length; i += 3) Around(VoxelOf(nodes[i], nodes[i + 1], nodes[i + 2]));
            while (open.Count > 0) Around(open.Dequeue());
            return reached;
        }

        private void Frame(float[] nodes)
        {
            var xs = new List<float>(); var ys = new List<float>(); var zs = new List<float>();
            if (nodes != null) for (int i = 0; i < nodes.Length; i += 3) { xs.Add(nodes[i]); ys.Add(nodes[i + 1]); zs.Add(nodes[i + 2]); }
            else foreach (var c in Chunks) for (int i = 0; i < c.Position.Length; i += 3) if (c.Normal[i + 1] > 0.6f) { xs.Add(c.Position[i]); ys.Add(c.Position[i + 1]); zs.Add(c.Position[i + 2]); }
            if (xs.Count == 0) { Radius = 100f; HalfHeight = 20f; return; }
            var all = Around(xs, ys, zs);
            CentreX = all.X; CentreY = all.Y; CentreZ = all.Z; Radius = all.Radius; HalfHeight = all.HalfHeight;
            if (Radius <= MaxRadius) return;
            // Voidling's arenas lie kilometres apart: one picture of them all
            // shows nothing, so each group of ground gets its own (v0.7.209).
            var cells = new Dictionary<(int, int), List<int>>();
            (int, int) Cell(int i) => ((int)Math.Floor(xs[i] / AreaGap), (int)Math.Floor(zs[i] / AreaGap));
            for (int i = 0; i < xs.Count; i++) { if (!cells.TryGetValue(Cell(i), out var l)) cells.Add(Cell(i), l = new List<int>()); l.Add(i); }
            while (cells.Count > 0)
            {
                var open = new Queue<(int, int)>(); var group = new List<int>();
                void Take((int, int) c) { if (cells.TryGetValue(c, out var l)) { cells.Remove(c); group.AddRange(l); open.Enqueue(c); } }
                Take(cells.Keys.First());
                while (open.Count > 0) { var c = open.Dequeue(); for (int x = -1; x <= 1; x++) for (int z = -1; z <= 1; z++) Take((c.Item1 + x, c.Item2 + z)); }
                areas.Add(Around(group.ConvertAll(i => xs[i]), group.ConvertAll(i => ys[i]), group.ConvertAll(i => zs[i])));
            }
        }
        public struct Area { public float X, Y, Z, Radius, HalfHeight; }
        public const float MaxRadius = 2000f, AreaGap = 200f;
        private readonly List<Area> areas = new List<Area>();
        // What the picture shows for a survivor standing here.
        public Area AreaAt(float x, float z)
        {
            var best = new Area { X = CentreX, Y = CentreY, Z = CentreZ, Radius = Radius, HalfHeight = HalfHeight }; float near = float.MaxValue;
            foreach (var a in areas) { float d = (float)Math.Sqrt((a.X - x) * (a.X - x) + (a.Z - z) * (a.Z - z)) - a.Radius; if (d < near) { near = d; best = a; } }
            return best;
        }
        private static Area Around(List<float> xs, List<float> ys, List<float> zs)
        {
            var r = new Area();
            var sy = ys.OrderBy(q => q).ToList(); var sx = xs.OrderBy(q => q).ToList(); var sz = zs.OrderBy(q => q).ToList();
            float At(List<float> s, float q) => s[(int)(q * (s.Count - 1))];
            // A few stray nodes must not shrink the whole picture.
            r.X = (At(sx, 0.005f) + At(sx, 0.995f)) / 2f; r.Z = (At(sz, 0.005f) + At(sz, 0.995f)) / 2f;
            r.Y = (At(sy, 0.01f) + At(sy, 0.99f)) / 2f; r.HalfHeight = (At(sy, 0.99f) - At(sy, 0.01f)) / 2f;
            var far = new List<float>(xs.Count);
            for (int i = 0; i < xs.Count; i++) far.Add((float)Math.Sqrt((xs[i] - r.X) * (xs[i] - r.X) + (zs[i] - r.Z) * (zs[i] - r.Z)));
            far.Sort(); r.Radius = Math.Max(40f, At(far, 0.995f));
            return r;
        }
    }
}

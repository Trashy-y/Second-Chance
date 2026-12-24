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
        public double RoofGridMs { get; private set; }
        public int PageCount => finished != null ? finished.Count : pages.Count;

        // Nine floats (three corners) per triangle.
        private float[] tris = new float[9 * 1024];
        // Which part of the scan each triangle came from (v0.7.231), so pieces a
        // visit's random layout leaves out can be left out of the map.
        private ushort[] partOf = new ushort[1024];
        private int part = -1;
        private bool[] hidden = new bool[0];
        private bool Hidden(int t) => partOf[t] < hidden.Length && hidden[partOf[t]];
        private int count;
        // Per page: triangle numbers; a big one is stored as ~index.
        private readonly Dictionary<(int, int), List<int>> pages = new Dictionary<(int, int), List<int>>();
        private Dictionary<(int, int), int[]> finished;
        // Per page: which of its 16 cells have any triangle (bit z*4+x).
        private readonly Dictionary<(int, int), int> occupied = new Dictionary<(int, int), int>();

        public ModelMap(float cluster = 1f, float probeCluster = 2f) { Cluster = cluster; ProbeCluster = probeCluster; }

        // Probe parts are simplified to within this many metres of the scan
        // (v0.7.190); 0 = the old, quicker 2m clustering.
        public const float ProbeError = 0.05f;
        // "... -x": the axis a probe part's rays ran along, or -1.
        private static int ProbeAxis(string name)
        {
            int n = name == null ? 0 : name.Length;
            if (n < 2 || name[n - 2] != '-' && name[n - 2] != '+') return -1;
            return name[n - 1] == 'x' ? 0 : name[n - 1] == 'y' ? 1 : name[n - 1] == 'z' ? 2 : -1;
        }
        public static ModelMap Load(string path, float cluster = 1f, float probeCluster = 2f, float probeError = ProbeError)
        {
            var map = new ModelMap(cluster, probeCluster) { HighCaps = IsHighCapStage(path) };
            ProbeSimplifier simplifier = null;
            if (!StageModel.LoadParts(path, (kind, name, v, nv, ix, ni) =>
            {
                bool probe = kind == StageModel.Kind.Probe;
                map.part++;
                if (probe && map.ProbeCluster > 0) ni = map.DropHiddenRaw(v, ix, ni);
                int axis = probe && probeError > 0 ? ProbeAxis(name) : -1;
                if (axis < 0) { map.AddPart(v, nv, ix, ni, probe ? map.ProbeCluster : map.Cluster); return; }
                simplifier = simplifier ?? new ProbeSimplifier();
                simplifier.Run(v, nv, ix, ni, axis, probeError);
                map.AddPart(simplifier.Vertices, simplifier.VertexCount, simplifier.Indices, simplifier.TriangleCount * 3, 0);
                map.SourceTriangles += ni / 3 - simplifier.TriangleCount;
            })) return null;
            map.Finish();
            return map;
        }
        public IEnumerable<(int, int)> PageKeys() => finished != null ? (IEnumerable<(int, int)>)finished.Keys : pages.Keys;
        // Processed-map cache (v0.7.185): clustering a big stage takes ~2.5s
        // (Sky Meadow, Sundered Grove), so the clustered triangles and page
        // lists are saved after the first load and read back next time; the
        // roof grid is rebuilt from them. key names the source file and the
        // mod version, so a new version or a rescanned stage starts over.
        private const int CacheMagic = 0x53434d33; // "SCM3" (v0.7.231 adds each triangle's part)
        public void SaveCache(string path, string key)
        {
            if (finished == null) return;
            string tmp = path + ".tmp";
            using (var w = new System.IO.BinaryWriter(System.IO.File.Create(tmp)))
            {
                w.Write(CacheMagic); w.Write(key); w.Write(Cluster); w.Write(ProbeCluster);
                w.Write(SourceTriangles); w.Write(Collapsed); w.Write(BigTriangles); w.Write(HiddenRaw);
                w.Write(count);
                var bytes = new byte[count * 9 * 4]; Buffer.BlockCopy(tris, 0, bytes, 0, bytes.Length); w.Write(bytes);
                bytes = new byte[count]; Buffer.BlockCopy(facings, 0, bytes, 0, count); w.Write(bytes);
                bytes = new byte[count * 4]; Buffer.BlockCopy(scanNormals, 0, bytes, 0, bytes.Length); w.Write(bytes);
                bytes = new byte[count * 2]; Buffer.BlockCopy(partOf, 0, bytes, 0, bytes.Length); w.Write(bytes);
                w.Write(finished.Count);
                foreach (var pair in finished)
                {
                    w.Write(pair.Key.Item1); w.Write(pair.Key.Item2);
                    w.Write(occupied.TryGetValue(pair.Key, out int occ) ? occ : 0);
                    w.Write(pair.Value.Length);
                    bytes = new byte[pair.Value.Length * 4]; Buffer.BlockCopy(pair.Value, 0, bytes, 0, bytes.Length); w.Write(bytes);
                }
                // Roof grid (v0.7.186: rebuilding it was most of a cached
                // load on wide stages, 3–4s in game on Distant Roost).
                bool hasRoof = roofGrid != null;
                w.Write(hasRoof);
                if (hasRoof)
                {
                    w.Write(roofX0); w.Write(roofZ0); w.Write(roofColumn); w.Write(roofW); w.Write(roofH);
                    // Mostly empty columns (infinity/NaN): gzip keeps it small.
                    var ms = new System.IO.MemoryStream();
                    using (var gz = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
                    using (var gw = new System.IO.BinaryWriter(gz))
                    {
                        WriteFloats(gw, roofGrid); WriteFloats(gw, lowGrid); WriteFloats(gw, capFootGrid);
                        bytes = new byte[pitGrid.Length]; Buffer.BlockCopy(pitGrid, 0, bytes, 0, bytes.Length); gw.Write(bytes);
                    }
                    w.Write((int)ms.Length); w.Write(ms.GetBuffer(), 0, (int)ms.Length);
                }
                w.Write(CacheMagic);
            }
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            System.IO.File.Move(tmp, path);
        }
        // Null when there is no cache for this key (or it is damaged).
        public static ModelMap LoadCache(string path, string key)
        {
            try
            {
                if (!System.IO.File.Exists(path)) return null;
                using (var r = new System.IO.BinaryReader(System.IO.File.OpenRead(path)))
                {
                    if (r.ReadInt32() != CacheMagic || r.ReadString() != key) return null;
                    var map = new ModelMap(r.ReadSingle(), r.ReadSingle()) { HighCaps = IsHighCapStage(path) };
                    map.SourceTriangles = r.ReadInt32(); map.Collapsed = r.ReadInt32(); map.BigTriangles = r.ReadInt32(); map.HiddenRaw = r.ReadInt32();
                    int n = r.ReadInt32();
                    map.count = n;
                    map.tris = new float[n * 9]; Fill(r, map.tris);
                    map.facings = new sbyte[n]; Fill(r, map.facings);
                    map.scanNormals = new int[n]; Fill(r, map.scanNormals);
                    map.partOf = new ushort[n]; Fill(r, map.partOf);
                    int pagesN = r.ReadInt32();
                    map.finished = new Dictionary<(int, int), int[]>(pagesN);
                    for (int i = 0; i < pagesN; i++)
                    {
                        int px = r.ReadInt32(), pz = r.ReadInt32(), occ = r.ReadInt32(), len = r.ReadInt32();
                        var list = new int[len]; Fill(r, list);
                        map.finished[(px, pz)] = list;
                        if (occ != 0) map.occupied[(px, pz)] = occ;
                    }
                    var roofWatch = System.Diagnostics.Stopwatch.StartNew();
                    if (r.ReadBoolean())
                    {
                        map.roofX0 = r.ReadSingle(); map.roofZ0 = r.ReadSingle(); map.roofColumn = r.ReadSingle();
                        map.roofW = r.ReadInt32(); map.roofH = r.ReadInt32();
                        int cells = map.roofW * map.roofH;
                        int packed = r.ReadInt32(); long after = r.BaseStream.Position + packed;
                        using (var gz = new System.IO.Compression.GZipStream(r.BaseStream, System.IO.Compression.CompressionMode.Decompress, true))
                        using (var gr = new System.IO.BinaryReader(gz))
                        {
                            map.roofGrid = ReadFloats(gr, cells); map.lowGrid = ReadFloats(gr, cells); map.capFootGrid = ReadFloats(gr, cells);
                            map.pitGrid = new bool[cells]; Fill(gr, map.pitGrid);
                        }
                        r.BaseStream.Position = after;
                    }
                    if (r.ReadInt32() != CacheMagic) return null;
                    map.RoofGridMs = roofWatch.Elapsed.TotalMilliseconds;
                    map.FromCache = true; map.MeasurePages();
                    return map;
                }
            }
            catch (Exception) { return null; }
        }
        private static void WriteFloats(System.IO.BinaryWriter w, float[] a)
        {
            var bytes = new byte[a.Length * 4]; Buffer.BlockCopy(a, 0, bytes, 0, bytes.Length); w.Write(bytes);
        }
        private static float[] ReadFloats(System.IO.BinaryReader r, int n)
        {
            var a = new float[n]; Fill(r, a); return a;
        }
        // Straight into the array: a second copy of a big stage is 130MB the
        // game has to collect again.
        private static void Fill<T>(System.IO.BinaryReader r, T[] into) where T : struct
        {
            var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(into.AsSpan());
            while (bytes.Length > 0) { int n = r.Read(bytes); if (n <= 0) throw new System.IO.EndOfStreamException(); bytes = bytes.Slice(n); }
        }
        public bool FromCache { get; private set; }
        // Change when a prepared map would come out different: the caches are
        // rebuilt then, not on every mod update.
        public const string CacheFormat = "map-231";
        private static string CacheKey(string path, string version)
        {
            var info = new System.IO.FileInfo(path);
            return version + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks;
        }
        private static bool CacheCurrent(string cache, string key)
        {
            try
            {
                if (!System.IO.File.Exists(cache)) return false;
                using (var r = new System.IO.BinaryReader(System.IO.File.OpenRead(cache)))
                    return r.ReadInt32() == CacheMagic && r.ReadString() == key;
            }
            catch (Exception) { return false; }
        }
        // Builds one model's cache unless it is current (offline tool).
        public static bool BuildCache(string path, string version)
        {
            string key = CacheKey(path, version), cache = System.IO.Path.ChangeExtension(path, ".scmapcache");
            if (CacheCurrent(cache, key)) return false;
            var map = Load(path);
            if (map == null) return false;
            map.SaveCache(cache, key); return true;
        }
        // Builds the missing caches of every model in dir, one after another
        // (run on a low-priority thread at startup so a first visit loads
        // fast too). Returns how many were built.
        public static int WarmCaches(string dir, string version, Func<bool> stop)
        {
            int built = 0;
            if (!System.IO.Directory.Exists(dir)) return 0;
            foreach (string path in System.IO.Directory.GetFiles(dir, "*.scmodel"))
            {
                if (stop()) break;
                try
                {
                    string key = CacheKey(path, version), cache = System.IO.Path.ChangeExtension(path, ".scmapcache");
                    if (CacheCurrent(cache, key)) continue;
                    var map = Load(path);
                    if (map != null && !stop()) { map.SaveCache(cache, key); built++; }
                }
                catch (Exception) { }
            }
            return built;
        }
        // The cache next to a model, or the model itself loaded (and cached).
        public static ModelMap LoadWithCache(string path, string version)
        {
            string key = CacheKey(path, version);
            string cache = System.IO.Path.ChangeExtension(path, ".scmapcache");
            var map = LoadCache(cache, key);
            if (map != null) return map;
            // Simplifying a big stage takes several seconds, so without a cache
            // the stage starts on the quick 2m map (v0.7.190); WarmCaches
            // builds the fine one at the next start of the game.
            return Load(path, 1f, 2f, 0f);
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
        private long[] nodes = new long[0];
        private readonly Dictionary<long, (double x, double z, int n)> columnMean = new Dictionary<long, (double x, double z, int n)>();
        public static bool SnapToMean = true;

        // Stacked probe layers (v0.7.178): the ray-built Sulfur Pools ground
        // has up to three floors within ~1m at one spot. Snapped to 2m nodes
        // they were averaged together and their long strips crossed each
        // other, drawing fine dark horizontal stripes. Floors of a probe part
        // lying just under another floor of it are left out before snapping
        // (same rule as RemoveHiddenFloors, on the scanned triangles).
        public int HiddenRaw { get; private set; }
        private readonly Dictionary<long, int> rawCellOf = new Dictionary<long, int>();
        private int[] rawStart = new int[0], rawList = new int[0], rawFill = new int[0];
        private bool[] rawUp = new bool[0], rawDrop = new bool[0];
        public int DropHiddenRaw(float[] v, int[] indices, int indexCount)
        {
            if (!DropHiddenProbeFloors) return indexCount;
            int n = indexCount / 3;
            if (n < 2) return indexCount;
            if (rawUp.Length < n) { rawUp = new bool[Math.Max(n, rawUp.Length * 2)]; rawDrop = new bool[rawUp.Length]; }
            rawCellOf.Clear();
            float inv = 1f / HiddenCell;
            // Pass 1: cells per up-facing triangle, counted.
            var cellCount = new List<int>();
            for (int t = 0; t < n; t++)
            {
                int a = indices[t * 3] * 3, b = indices[t * 3 + 1] * 3, c = indices[t * 3 + 2] * 3;
                rawUp[t] = Facing(v, a, b, c, out _, out _, out _) > 0;
                if (!rawUp[t]) continue;
                int ax = (int)Math.Floor(Math.Min(v[a], Math.Min(v[b], v[c])) * inv), bx = (int)Math.Floor(Math.Max(v[a], Math.Max(v[b], v[c])) * inv);
                int az = (int)Math.Floor(Math.Min(v[a + 2], Math.Min(v[b + 2], v[c + 2])) * inv), bz = (int)Math.Floor(Math.Max(v[a + 2], Math.Max(v[b + 2], v[c + 2])) * inv);
                if ((long)(bx - ax + 1) * (bz - az + 1) > 4096) { rawUp[t] = false; continue; }
                for (int z = az; z <= bz; z++)
                    for (int x = ax; x <= bx; x++)
                    {
                        long key = ((long)x << 32) ^ (uint)z;
                        if (!rawCellOf.TryGetValue(key, out int id)) { id = cellCount.Count; rawCellOf.Add(key, id); cellCount.Add(0); }
                        cellCount[id]++;
                    }
            }
            int cells = cellCount.Count;
            if (rawStart.Length < cells + 1) rawStart = new int[Math.Max(cells + 1, rawStart.Length * 2)];
            if (rawFill.Length < cells) rawFill = new int[rawStart.Length];
            rawStart[0] = 0;
            for (int i = 0; i < cells; i++) { rawStart[i + 1] = rawStart[i] + cellCount[i]; rawFill[i] = rawStart[i]; }
            if (rawList.Length < rawStart[cells]) rawList = new int[Math.Max(rawStart[cells], rawList.Length * 2)];
            // Pass 2: fill the cell lists.
            for (int t = 0; t < n; t++)
            {
                if (!rawUp[t]) continue;
                int a = indices[t * 3] * 3, b = indices[t * 3 + 1] * 3, c = indices[t * 3 + 2] * 3;
                int ax = (int)Math.Floor(Math.Min(v[a], Math.Min(v[b], v[c])) * inv), bx = (int)Math.Floor(Math.Max(v[a], Math.Max(v[b], v[c])) * inv);
                int az = (int)Math.Floor(Math.Min(v[a + 2], Math.Min(v[b + 2], v[c + 2])) * inv), bz = (int)Math.Floor(Math.Max(v[a + 2], Math.Max(v[b + 2], v[c + 2])) * inv);
                for (int z = az; z <= bz; z++)
                    for (int x = ax; x <= bx; x++)
                        rawList[rawFill[rawCellOf[((long)x << 32) ^ (uint)z]]++] = t;
            }
            // Pass 3: a floor whose middle and corners all have another floor
            // HiddenFloorMin..HiddenFloorMax above is dropped.
            int dropped = 0;
            for (int t = 0; t < n; t++)
            {
                rawDrop[t] = false;
                if (!rawUp[t]) continue;
                int a = indices[t * 3] * 3, b = indices[t * 3 + 1] * 3, c = indices[t * 3 + 2] * 3;
                float mx = (v[a] + v[b] + v[c]) / 3f, my = (v[a + 1] + v[b + 1] + v[c + 1]) / 3f, mz = (v[a + 2] + v[b + 2] + v[c + 2]) / 3f;
                bool hidden = true;
                for (int k = -1; k <= 2 && hidden; k++)
                {
                    float x = mx, y = my, z = mz;
                    if (k >= 0) { int q = k == 0 ? a : k == 1 ? b : c; x = v[q] * 0.98f + mx * 0.02f; y = v[q + 1] * 0.98f + my * 0.02f; z = v[q + 2] * 0.98f + mz * 0.02f; }
                    hidden = RawCoveredAbove(v, indices, t, x, y, z, inv);
                }
                if (hidden) { rawDrop[t] = true; dropped++; }
            }
            if (dropped == 0) return indexCount;
            HiddenRaw += dropped;
            int w = 0;
            for (int t = 0; t < n; t++)
            {
                if (rawDrop[t]) continue;
                if (w != t) { indices[w * 3] = indices[t * 3]; indices[w * 3 + 1] = indices[t * 3 + 1]; indices[w * 3 + 2] = indices[t * 3 + 2]; }
                w++;
            }
            return w * 3;
        }
        public static bool DropHiddenProbeFloors = true;        private bool RawCoveredAbove(float[] v, int[] indices, int self, float x, float y, float z, float inv)
        {
            long key = ((long)(int)Math.Floor(x * inv) << 32) ^ (uint)(int)Math.Floor(z * inv);
            if (!rawCellOf.TryGetValue(key, out int id)) return false;
            for (int s = rawStart[id]; s < rawStart[id + 1]; s++)
            {
                int u = rawList[s];
                if (u == self) continue;
                int a = indices[u * 3] * 3, b = indices[u * 3 + 1] * 3, c = indices[u * 3 + 2] * 3;
                float ax = v[a], az = v[a + 2], bx = v[b], bz = v[b + 2], qx = v[c], qz = v[c + 2];
                float area = (bx - ax) * (qz - az) - (bz - az) * (qx - ax);
                if (Math.Abs(area) < 1e-6f) continue;
                float w0 = ((bx - x) * (qz - z) - (bz - z) * (qx - x)) / area;
                float w1 = ((qx - x) * (az - z) - (qz - z) * (ax - x)) / area;
                float w2 = 1 - w0 - w1;
                if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                float gap = w0 * v[a + 1] + w1 * v[b + 1] + w2 * v[c + 1] - y;
                if (gap >= HiddenFloorMin && gap <= HiddenFloorMax) return true;
            }
            return false;
        }

        public void AddPart(float[] v, int vertexCount, int[] indices, int indexCount, float cluster)
        {
            if (finished != null) throw new InvalidOperationException("finished");
            SourceTriangles += indexCount / 3;
            if (cluster <= 0)
            {
                for (int i = 0; i + 2 < indexCount; i += 3)
                {
                    int a = indices[i] * 3, b = indices[i + 1] * 3, c = indices[i + 2] * 3;
                    sbyte f = Facing(v, a, b, c, out float ox, out float oy, out float oz);
                    scanNormal = PackNormal(ox, oy, oz);
                    Add(v[a], v[a + 1], v[a + 2], v[b], v[b + 1], v[b + 2], v[c], v[c + 1], v[c + 2], f);
                }
                return;
            }
            // Grid snapping (v0.7.155): a vertex moves to the nearest grid node
            // across (x,z) and to its cluster's mean height. The ray-rebuilt
            // ground is long thin strips whose edges end mid-way along their
            // neighbours' (T-junctions); averaging corners per cube left thin
            // gaps between rows (dark stripes on the map). Snapped, every
            // edge of a row lies on the same grid line, so rows meet exactly
            // when seen from above.
            clusterOf.Clear();
            if (vertexCluster.Length < vertexCount) vertexCluster = new int[Math.Max(vertexCount, vertexCluster.Length * 2)];
            int clusters = 0;
            float inv = 1f / cluster;
            if (nodes.Length < vertexCount * 2) nodes = new long[Math.Max(vertexCount * 2, nodes.Length * 2)];
            for (int i = 0; i < vertexCount; i++)
            {
                long x = (long)Math.Round(v[i * 3] * inv) + (1 << 20), y = (long)Math.Floor(v[i * 3 + 1] * inv) + (1 << 20), z = (long)Math.Round(v[i * 3 + 2] * inv) + (1 << 20);
                long key = (x << 42) | (y << 21) | z;
                if (!clusterOf.TryGetValue(key, out int id))
                {
                    id = clusters++; clusterOf.Add(key, id);
                    if (nodes.Length < clusters * 2) Array.Resize(ref nodes, nodes.Length * 2);
                    nodes[id * 2] = x - (1 << 20); nodes[id * 2 + 1] = z - (1 << 20);
                }
                vertexCluster[i] = id;
            }
            if (sums.Length < clusters * 3) { sums = new double[Math.Max(clusters * 3, sums.Length * 2)]; counts = new int[sums.Length / 3]; }
            Array.Clear(sums, 0, clusters * 3); Array.Clear(counts, 0, clusters);
            for (int i = 0; i < vertexCount; i++)
            {
                int id = vertexCluster[i];
                sums[id * 3 + 1] += v[i * 3 + 1]; counts[id]++;
            }
            // Across (x,z) a node moves to the mean of all its vertices at
            // any height (v0.7.179): on the node itself, the edges of the
            // ray-built ground followed the 2m grid as stair steps. Every
            // cluster on one node still lands on the same (x,z), so rows meet.
            columnMean.Clear();
            for (int i = 0; i < vertexCount; i++)
            {
                int id = vertexCluster[i];
                long ck = (nodes[id * 2] << 32) ^ (uint)nodes[id * 2 + 1];
                columnMean.TryGetValue(ck, out var cm);
                columnMean[ck] = (cm.x + v[i * 3], cm.z + v[i * 3 + 2], cm.n + 1);
            }
            for (int id = 0; id < clusters; id++)
            {
                var cm = columnMean[(nodes[id * 2] << 32) ^ (uint)nodes[id * 2 + 1]];
                sums[id * 3] = SnapToMean ? cm.x / cm.n : nodes[id * 2] * (double)cluster;
                sums[id * 3 + 1] /= counts[id];
                sums[id * 3 + 2] = SnapToMean ? cm.z / cm.n : nodes[id * 2 + 1] * (double)cluster;
            }
            IndexNodes(clusters);
            for (int i = 0; i + 2 < indexCount; i += 3)
            {
                int a = vertexCluster[indices[i]], b = vertexCluster[indices[i + 1]], c = vertexCluster[indices[i + 2]];
                if (a == b || b == c || a == c) { Collapsed++; continue; }
                // Floor, wall or ceiling by the triangle as scanned: snapping
                // can tip a wall until it faces down. One that snapping turned
                // over is a fold, not a surface, and is dropped.
                sbyte facing = Facing(v, indices[i] * 3, indices[i + 1] * 3, indices[i + 2] * 3, out float ox, out float oy, out float oz);
                scanNormal = PackNormal(ox, oy, oz);
                double ux = sums[b * 3] - sums[a * 3], uy = sums[b * 3 + 1] - sums[a * 3 + 1], uz = sums[b * 3 + 2] - sums[a * 3 + 2];
                double wx = sums[c * 3] - sums[a * 3], wy = sums[c * 3 + 1] - sums[a * 3 + 1], wz = sums[c * 3 + 2] - sums[a * 3 + 2];
                double sx = uy * wz - uz * wy, sy = uz * wx - ux * wz, sz = ux * wy - uy * wx;
                // One that snapping turned over keeps facing the way it was
                // scanned (wound the other way): dropped, it left holes in walls.
                if (sx * ox + sy * oy + sz * oz <= 0) { Flipped++; AddSplit(a, c, b, facing); }
                else AddSplit(a, b, c, facing);
            }
        }

        public int Flipped { get; private set; }

        // T-junctions (v0.7.159): a long strip edge running along a grid line
        // passes nodes where the next row has vertices. Seen from above they
        // meet, but the edge's height there is interpolated and the
        // neighbour's is not, which leaves hairline cracks in the tilted map.
        // Such an edge is split at those vertices (the triangle becomes a fan
        // around its middle), so both sides share them exactly.
        public const float JunctionReach = 1.5f;
        private readonly Dictionary<long, int> nodeFirst = new Dictionary<long, int>();
        private int[] nodeNext = new int[0];
        private readonly List<int> ring = new List<int>();
        public int Junctions { get; private set; }
        private static long NodeKey(long x, long z) => (x + (1 << 30)) << 32 | (z + (1 << 30));
        private void IndexNodes(int clusters)
        {
            nodeFirst.Clear();
            if (nodeNext.Length < clusters) nodeNext = new int[Math.Max(clusters, nodeNext.Length * 2)];
            for (int id = 0; id < clusters; id++)
            {
                long key = NodeKey(nodes[id * 2], nodes[id * 2 + 1]);
                nodeNext[id] = nodeFirst.TryGetValue(key, out int head) ? head : -1;
                nodeFirst[key] = id;
            }
        }
        private void EdgeJunctions(int p, int q)
        {
            long px = nodes[p * 2], pz = nodes[p * 2 + 1], qx = nodes[q * 2], qz = nodes[q * 2 + 1];
            long steps = px == qx ? Math.Abs(qz - pz) : pz == qz ? Math.Abs(qx - px) : 0;
            if (steps < 2) return;
            long dx = Math.Sign(qx - px), dz = Math.Sign(qz - pz);
            double py = sums[p * 3 + 1], qy = sums[q * 3 + 1];
            for (long k = 1; k < steps; k++)
            {
                if (!nodeFirst.TryGetValue(NodeKey(px + dx * k, pz + dz * k), out int id)) continue;
                double y = py + (qy - py) * k / steps, best = JunctionReach; int pick = -1;
                for (; id >= 0; id = nodeNext[id]) { double d = Math.Abs(sums[id * 3 + 1] - y); if (d < best) { best = d; pick = id; } }
                if (pick >= 0) ring.Add(pick);
            }
        }
        private void AddSplit(int a, int b, int c, sbyte facing)
        {
            ring.Clear();
            ring.Add(a); EdgeJunctions(a, b);
            ring.Add(b); EdgeJunctions(b, c);
            ring.Add(c); EdgeJunctions(c, a);
            if (ring.Count == 3)
            {
                Add((float)sums[a * 3], (float)sums[a * 3 + 1], (float)sums[a * 3 + 2],
                    (float)sums[b * 3], (float)sums[b * 3 + 1], (float)sums[b * 3 + 2],
                    (float)sums[c * 3], (float)sums[c * 3 + 1], (float)sums[c * 3 + 2], facing);
                return;
            }
            Junctions += ring.Count - 3;
            float mx = (float)((sums[a * 3] + sums[b * 3] + sums[c * 3]) / 3), my = (float)((sums[a * 3 + 1] + sums[b * 3 + 1] + sums[c * 3 + 1]) / 3), mz = (float)((sums[a * 3 + 2] + sums[b * 3 + 2] + sums[c * 3 + 2]) / 3);
            for (int i = 0; i < ring.Count; i++)
            {
                int u = ring[i], w = ring[(i + 1) % ring.Count];
                Add(mx, my, mz, (float)sums[u * 3], (float)sums[u * 3 + 1], (float)sums[u * 3 + 2],
                    (float)sums[w * 3], (float)sums[w * 3 + 1], (float)sums[w * 3 + 2], facing);
            }
        }

        // 1 floor (faces up), -1 ceiling (faces down), -2 overhang (a wall
        // leaning out over what is below it), 0 wall.
        private static sbyte Facing(float[] v, int a, int b, int c, out float nx, out float ny, out float nz)
        {
            float ux = v[b] - v[a], uy = v[b + 1] - v[a + 1], uz = v[b + 2] - v[a + 2];
            float wx = v[c] - v[a], wy = v[c + 1] - v[a + 1], wz = v[c + 2] - v[a + 2];
            nx = uy * wz - uz * wy; ny = uz * wx - ux * wz; nz = ux * wy - uy * wx;
            float l = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            return l <= 0 ? (sbyte)0 : ny > 0.5f * l ? (sbyte)1 : ny < -0.5f * l ? (sbyte)-1 : ny < -OverhangLean * l ? (sbyte)-2 : (sbyte)0;
        }
        public static float OverhangLean = 0.1f;
        private sbyte[] facings = new sbyte[1024];
        // Shading normal per triangle as scanned (v0.7.178). Snapping to grid
        // nodes moves corners up to a metre, which tipped the long thin
        // ray-built strips by different amounts: flat Sulfur Pools ground drew
        // as dark wedge stripes. Each triangle, and every piece cut from it,
        // is shaded with the normal it was scanned with (10 bits per axis).
        private int[] scanNormals = new int[1024];
        private int scanNormal = PackNormal(0, 1, 0);
        public static bool UseScanNormals = true;
        public static int PackNormal(float x, float y, float z)
        {
            float l = (float)Math.Sqrt(x * x + y * y + z * z);
            if (l <= 0) { x = 0; y = 1; z = 0; l = 1; }
            int Q(float c) => Math.Clamp((int)Math.Round((c / l * 0.5f + 0.5f) * 1023f), 0, 1023);
            return Q(x) | Q(y) << 10 | Q(z) << 20;
        }
        public static void UnpackNormal(int p, out float x, out float y, out float z)
        {
            x = (p & 1023) / 1023f * 2f - 1f; y = (p >> 10 & 1023) / 1023f * 2f - 1f; z = (p >> 20 & 1023) / 1023f * 2f - 1f;
            float l = (float)Math.Sqrt(x * x + y * y + z * z); if (l > 0) { x /= l; y /= l; z /= l; }
        }

        private void Add(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, sbyte facing = 0)
        {
            float nx = (by - ay) * (cz - az) - (bz - az) * (cy - ay), ny = (bz - az) * (cx - ax) - (bx - ax) * (cz - az), nz = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            if (nx * nx + ny * ny + nz * nz < 1e-10f) { Collapsed++; return; }
            if (tris.Length < (count + 1) * 9) Array.Resize(ref tris, tris.Length * 2);
            if (facings.Length < count + 1) Array.Resize(ref facings, facings.Length * 2);
            facings[count] = facing;
            if (partOf.Length < count + 1) Array.Resize(ref partOf, partOf.Length * 2);
            partOf[count] = (ushort)Math.Max(0, Math.Min(part, 65535));
            if (scanNormals.Length < count + 1) Array.Resize(ref scanNormals, scanNormals.Length * 2);
            scanNormals[count] = scanNormal;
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
        // This visit's map (v0.7.231): the same stage without the hidden parts.
        // The scan holds every piece the game may switch on; triangles are
        // shared, only page lists, roofs and heights are made anew. touched
        // gets the pages that differ from the layout shown before.
        // roofs false: at once, with the old roofs; ReRoof makes them right.
        public ModelMap ForLayout(bool[] hide, bool[] before, HashSet<(int, int)> touched, bool roofs = true)
        {
            var map = (ModelMap)MemberwiseClone();
            map.hidden = hide; map.finished = new Dictionary<(int, int), int[]>(finished.Count);
            bool any = false;
            foreach (var pair in finished)
            {
                int kept = 0; bool changed = false;
                foreach (int entry in pair.Value)
                {
                    int p = partOf[entry >= 0 ? entry : ~entry];
                    bool now = p < hide.Length && hide[p], was = before != null && p < before.Length && before[p];
                    if (!now) kept++;
                    if (now != was) changed = true;
                }
                // Roofs spread a few metres, so the pages around change too.
                if (changed && touched != null)
                    for (int x = -1; x <= 1; x++) for (int z = -1; z <= 1; z++) touched.Add((pair.Key.Item1 + x, pair.Key.Item2 + z));
                if (kept == pair.Value.Length) { map.finished.Add(pair.Key, pair.Value); continue; }
                any = true;
                if (kept == 0) continue;
                var list = new int[kept]; int n = 0;
                foreach (int entry in pair.Value) if (!map.Hidden(entry >= 0 ? entry : ~entry)) list[n++] = entry;
                map.finished.Add(pair.Key, list);
            }
            if (!any) return map;
            map.pageHeights = new Dictionary<(int, int), (float, float)>(); map.lowest = float.NaN;
            map.MeasurePages();
            return roofs ? map.ReRoof() : map;
        }
        public ModelMap ReRoof()
        {
            var map = (ModelMap)MemberwiseClone(); var watch = System.Diagnostics.Stopwatch.StartNew();
            map.BuildRoofGrid();
            map.RoofGridMs = watch.Elapsed.TotalMilliseconds;
            return map;
        }
        public static int Slab(float y) => (int)Math.Floor(y / SlabHeight);

        public void Finish()
        {
            if (finished != null) return;
            finished = new Dictionary<(int, int), int[]>(pages.Count);
            foreach (var pair in pages) finished[pair.Key] = pair.Value.ToArray();
            pages.Clear();
            Array.Resize(ref tris, count * 9); Array.Resize(ref facings, count); Array.Resize(ref scanNormals, count); Array.Resize(ref partOf, count);
            var roofWatch = System.Diagnostics.Stopwatch.StartNew();
            BuildRoofGrid();
            RoofGridMs = roofWatch.Elapsed.TotalMilliseconds;
            MeasurePages();
            clusterOf.Clear(); vertexCluster = new int[0]; sums = new double[0]; counts = new int[0]; nodes = new long[0];
        }

        // ---- Pages ----

        // One page's flat-shaded triangles (three vertices each, normals per
        // face), grouped open ground first, then roofs, each in slab order,
        // plus where each slab starts.
        public sealed class Page
        {
            public readonly List<float> Vertices = new List<float>(), Normals = new List<float>();
            public readonly List<int> SlabValue = new List<int>(), SlabFirstTriangle = new List<int>();
            public readonly List<bool> SlabRoof = new List<bool>(), SlabPit = new List<bool>(), SlabCap = new List<bool>();
            public int TriangleCount, RoofTriangles, PitTriangles, CapTriangles;
            public readonly List<float> CapFoot = new List<float>(), CapTop = new List<float>();
            internal readonly List<float> PitPieces = new List<float>();
            internal readonly List<int> PitNormal = new List<int>();
            public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
            // Scratch: unsorted pieces and their sort keys.
            internal readonly List<float> Pieces = new List<float>();
            internal readonly List<sbyte> PieceFacing = new List<sbyte>();
            internal readonly List<int> PieceNormal = new List<int>();
            internal int[] Keys = new int[0], Order = new int[0];
            public void Clear()
            {
                Vertices.Clear(); Normals.Clear(); SlabValue.Clear(); SlabFirstTriangle.Clear(); SlabRoof.Clear(); SlabPit.Clear(); SlabCap.Clear(); Pieces.Clear(); PieceFacing.Clear(); PieceNormal.Clear();
                PitPieces.Clear(); PitNormal.Clear();
                TriangleCount = 0; RoofTriangles = 0; PitTriangles = 0; CapTriangles = 0; CapFoot.Clear(); CapTop.Clear();
                MinX = MinY = MinZ = float.MaxValue; MaxX = MaxY = MaxZ = float.MinValue;
            }
        }
        private List<float> poly = new List<float>(), polyOut = new List<float>();
        private int[] cornerScratch = new int[PageCells * PageCells];

        // The same map with its own BuildPage scratch, so several threads can
        // build pages at once (v0.7.198). The stage data is shared, read only.
        public ModelMap Worker(ModelMap last = null)
        {
            var w = (ModelMap)MemberwiseClone();
            if (last != null)
            {
                // The buffers of the worker's previous map, already grown.
                w.poly = last.poly; w.polyOut = last.polyOut; w.cornerScratch = last.cornerScratch; w.hiddenCells = last.hiddenCells; w.hiddenDrop = last.hiddenDrop;
                w.splitPieces = last.splitPieces; w.splitFacing = last.splitFacing; w.splitNormal = last.splitNormal; w.band = last.band;
                w.smoothIndex = last.smoothIndex; w.smoothSum = last.smoothSum; w.cornerSlot = last.cornerSlot;
                w.roofSplitOut = last.roofSplitOut; w.roofSplitFacing = last.roofSplitFacing; w.roofSplitNormal = last.roofSplitNormal; w.roofWork = last.roofWork;
                w.sightPiece = last.sightPiece; w.sightKey = last.sightKey;
                return w;
            }
            w.sightPiece = new List<float>(); w.sightKey = new int[1];
            w.poly = new List<float>(); w.polyOut = new List<float>(); w.cornerScratch = new int[cornerScratch.Length];
            w.hiddenCells = new List<int>[hiddenCells.Length]; w.hiddenDrop = new bool[0];
            w.splitPieces = new List<float>(); w.splitFacing = new List<sbyte>(); w.splitNormal = new List<int>(); w.band = new float[band.Length];
            w.smoothIndex = new int[0]; w.smoothSum = new float[0]; w.cornerSlot = new int[0];
            w.roofSplitOut = new List<float>(); w.roofSplitFacing = new List<sbyte>(); w.roofSplitNormal = new List<int>();
            w.roofWork = new float[roofWork.Length][];
            for (int i = 0; i < roofWork.Length; i++) w.roofWork[i] = new float[roofWork[i].Length];
            return w;
        }

        // Known cells around a page: 6x6 bits, page cells plus a ring of
        // neighbours, bit (z+1)*6+(x+1) for cell (x,z) of the page (-1..4).
        public static int RingBit(int x, int z) => (z + 1) * 6 + (x + 1);
        public static bool RingKnown(long known, int x, int z) => (known >> RingBit(x, z) & 1) != 0;

        // Old form: include() says which cells are discovered (null = all).
        public void BuildPage(int px, int pz, Func<int, int, bool> include, Page page)
        {
            long known = 0;
            for (int z = -1; z <= PageCells; z++)
                for (int x = -1; x <= PageCells; x++)
                    if (include == null || include(px * PageCells + x, pz * PageCells + z)) known |= 1L << RingBit(x, z);
            BuildPage(px, pz, known, page);
        }

        // Fills page (px,pz) with what lies over its known cells. A known
        // cell's outer corner (both side neighbours unknown) is cut along the
        // diagonal between its edge midpoints, so the edge of the fog of war
        // runs at 45 degrees instead of in 12m stairs.
        public void BuildPage(int px, int pz, long known, Page page)
        {
            page.Clear();
            if (finished == null || !finished.TryGetValue((px, pz), out var list)) return;
            int mask = 0;
            for (int i = 0; i < PageCells * PageCells; i++)
                if (RingKnown(known, i % PageCells, i / PageCells)) mask |= 1 << i;
            if (mask == 0) return;
            // Corner cuts per cell: 4 bits (corner sx + 2*sz).
            var corners = cornerScratch; Array.Clear(corners, 0, corners.Length);
            for (int i = 0; i < PageCells * PageCells; i++)
            {
                if ((mask & 1 << i) == 0) continue;
                int x = i % PageCells, z = i / PageCells, c = 0;
                for (int k = 0; k < 4; k++)
                {
                    int sx = k & 1, sz = k >> 1;
                    int nx = x + (sx == 1 ? 1 : -1), nz = z + (sz == 1 ? 1 : -1);
                    if (!RingKnown(known, nx, z) && !RingKnown(known, x, nz)) c |= 1 << k;
                }
                corners[i] = c;
            }
            // Ceilings (facing down) are left out: a top-down map never sees one
            // from its front, and drawn two-sided the underside of a terrain
            // mesh far below showed as a slab over everything (Distant Roost,
            // v0.7.162). The roof grid still uses them.
            foreach (int entry in list)
            {
                if (facings[entry >= 0 ? entry : ~entry] == -1 && !FillPits) continue;
                if (entry >= 0)
                {
                    int o = entry * 9;
                    float mx = (tris[o] + tris[o + 3] + tris[o + 6]) / 3f, mz = (tris[o + 2] + tris[o + 5] + tris[o + 8]) / 3f;
                    int cx = CellOf(mx), cz = CellOf(mz);
                    int bit = (cz - pz * PageCells) * PageCells + (cx - px * PageCells);
                    if (bit < 0 || bit >= 16 || (mask & 1 << bit) == 0) continue;
                    if (corners[bit] != 0 && InCutCorner(corners[bit], cx, cz, mx, mz)) continue;
                    for (int k = 0; k < 9; k++) page.Pieces.Add(tris[o + k]);
                    page.PieceFacing.Add(facings[entry]);
                    page.PieceNormal.Add(scanNormals[entry]);
                }
                else ClipBig(~entry, px, pz, mask, corners, page.Pieces, page.PieceFacing, page.PieceNormal);
            }
            TakePits(page);
            if (RemoveCoveredFloors) RemoveHiddenFloors(page);
            if (SplitFloorsAtSlabs) SplitAtSlabs(page);
            if (SplitRoofEdges) SplitMixedRoofs(page);
            int ground = page.Pieces.Count / 9;
            // Pits go last, after the roofs (key 2).
            page.Pieces.AddRange(page.PitPieces); page.PieceNormal.AddRange(page.PitNormal);
            int n = page.Pieces.Count / 9;
            if (n == 0) return;
            if (page.Keys.Length < n) { page.Keys = new int[Math.Max(n, page.Keys.Length * 2)]; page.Order = new int[page.Keys.Length]; }
            ClassifyRoofs(page.Pieces, ground, page.Keys);
            for (int t = ground; t < n; t++) page.Keys[t] = 2;
            // Caps go after the pits (key 3), copies of solid tops.
            int capStart = n;
            if (FillCaps)
            {
                var p = page.Pieces; page.CapFoot.Clear();
                for (int t = 0; t < ground; t++)
                {
                    if (page.Keys[t] == 1 && (HighCaps || BackRoofs))
                    {
                        // Roof backing (v0.7.190): see RoofBack.
                        page.CapFoot.Add(RoofBack);
                        for (int k = 0; k < 9; k++) p.Add(p[t * 9 + k]);
                        page.PieceNormal.Add(page.PieceNormal[t]);
                        continue;
                    }
                    if (page.Keys[t] != 0 || page.PieceFacing[t] != 1) continue;
                    int o = t * 9;
                    float mx = (p[o] + p[o + 3] + p[o + 6]) / 3f, my = (p[o + 1] + p[o + 4] + p[o + 7]) / 3f, mz = (p[o + 2] + p[o + 5] + p[o + 8]) / 3f;
                    float capFoot = CapFoot(mx, my, mz);
                    if (float.IsNaN(capFoot)) continue;
                    page.CapFoot.Add(capFoot);
                    for (int k = 0; k < 9; k++) p.Add(p[o + k]);
                    page.PieceNormal.Add(page.PieceNormal[t]);
                }
                int all = p.Count / 9;
                if (page.Keys.Length < all) { Array.Resize(ref page.Keys, Math.Max(all, page.Keys.Length * 2)); page.Order = new int[page.Keys.Length]; }
                for (int t = n; t < all; t++) page.Keys[t] = 3;
                capStart = n; n = all;
            }
            // Sort: open ground first, then roofs; by slab inside each group.
            for (int t = 0; t < n; t++)
            {
                int slab = Slab((page.Pieces[t * 9 + 1] + page.Pieces[t * 9 + 4] + page.Pieces[t * 9 + 7]) / 3f);
                slab = Math.Max(-(1 << 28), Math.Min((1 << 28) - 1, slab));
                page.Keys[t] = (page.Keys[t] << 29) + slab + (1 << 28);
                page.Order[t] = t;
            }
            Array.Sort(page.Keys, page.Order, 0, n);
            for (int t = 0; t < n; t++)
            {
                if (t == 0 || page.Keys[t] != page.Keys[t - 1])
                {
                    bool roof = page.Keys[t] >> 29 == 1, pit = page.Keys[t] >> 29 >= 2;
                    page.SlabValue.Add((page.Keys[t] & ((1 << 29) - 1)) - (1 << 28));
                    page.SlabRoof.Add(roof); page.SlabPit.Add(pit); page.SlabCap.Add(page.Keys[t] >> 29 == 3);
                    page.SlabFirstTriangle.Add(page.TriangleCount);
                }
                if (page.Keys[t] >> 29 == 1) page.RoofTriangles++;
                else if (page.Keys[t] >> 29 >= 2) page.PitTriangles++;
                Append(page.Pieces, page.Order[t] * 9, page, UseScanNormals ? page.PieceNormal[page.Order[t]] : -1);
                if (page.Keys[t] >> 29 == 3)
                {
                    // Sorted by the top's height, drawn at its wall's foot.
                    page.CapTriangles++;
                    page.CapTop.Add((page.Pieces[page.Order[t] * 9 + 1] + page.Pieces[page.Order[t] * 9 + 4] + page.Pieces[page.Order[t] * 9 + 7]) / 3f);
                    float footY = page.CapFoot[page.Order[t] - capStart];
                    for (int k = page.Vertices.Count - 8; k < page.Vertices.Count; k += 3) page.Vertices[k] = footY == RoofBack ? page.Vertices[k] + RoofBack : footY;
                }
            }
            SmoothNormals(page);
            // Pits face up, flat (they are drawn pressed onto one height).
            for (int i = (page.TriangleCount - page.PitTriangles) * 9; i < page.TriangleCount * 9; i += 3) { page.Normals[i] = 0; page.Normals[i + 1] = 1; page.Normals[i + 2] = 0; }
        }
        // One page for the whole-stage map (v0.7.304): only the ground itself. That
        // map is merged far coarser, so slabs, roofs, pits and caps were made for
        // nothing. All of it outside the game's managed memory.
        public sealed unsafe class Plain : IDisposable
        {
            public readonly Raw<float> V = new Raw<float>(), N = new Raw<float>(); public int Triangles, Skipped;
            internal readonly Raw<sbyte> Facing = new Raw<sbyte>(); internal readonly Raw<int> Scan = new Raw<int>(), Table = new Raw<int>(), Slot = new Raw<int>(), Next = new Raw<int>(), Entry = new Raw<int>(); internal readonly Raw<float> Sum = new Raw<float>(); internal readonly Raw<bool> Drop = new Raw<bool>();
            internal readonly int[] Head = new int[(int)(PageCells * CellSize / HiddenCell) * (int)(PageCells * CellSize / HiddenCell)];
            internal readonly List<float> BigV = new List<float>(); internal readonly List<sbyte> BigFacing = new List<sbyte>(); internal readonly List<int> BigScan = new List<int>();
            public void Dispose() { V.Dispose(); N.Dispose(); Facing.Dispose(); Scan.Dispose(); Table.Dispose(); Slot.Dispose(); Next.Dispose(); Entry.Dispose(); Sum.Dispose(); Drop.Dispose(); }
        }
        // keep: is this place near enough to be drawn at all?
        public unsafe void BuildPlain(int px, int pz, Func<float, float, bool> keep, Plain page)
        {
            page.V.Count = page.N.Count = page.Facing.Count = page.Scan.Count = 0; page.Triangles = page.Skipped = 0;
            if (finished == null || !finished.TryGetValue((px, pz), out var list)) return;
            Array.Clear(cornerScratch, 0, cornerScratch.Length);
            foreach (int entry in list)
            {
                int index = entry >= 0 ? entry : ~entry; if (facings[index] == -1) continue;
                if (entry >= 0)
                {
                    int o = entry * 9; float mx = (tris[o] + tris[o + 3] + tris[o + 6]) / 3f, mz = (tris[o + 2] + tris[o + 5] + tris[o + 8]) / 3f;
                    int bit = (CellOf(mz) - pz * PageCells) * PageCells + (CellOf(mx) - px * PageCells); if (bit < 0 || bit >= 16) continue;
                    if (keep != null && !keep(mx, mz)) { page.Skipped++; continue; }
                    float* to = page.V.Take(9); for (int k = 0; k < 9; k++) to[k] = tris[o + k];
                    page.Facing.Add(facings[entry]); page.Scan.Add(scanNormals[entry]); continue;
                }
                page.BigV.Clear(); page.BigFacing.Clear(); page.BigScan.Clear();
                ClipBig(index, px, pz, 0xffff, cornerScratch, page.BigV, page.BigFacing, page.BigScan);
                for (int t = 0; t < page.BigFacing.Count; t++)
                {
                    var b = page.BigV; int o = t * 9; if (keep != null && !keep((b[o] + b[o + 3] + b[o + 6]) / 3f, (b[o + 2] + b[o + 5] + b[o + 8]) / 3f)) { page.Skipped++; continue; }
                    float* to = page.V.Take(9); for (int k = 0; k < 9; k++) to[k] = b[o + k];
                    page.Facing.Add(page.BigFacing[t]); page.Scan.Add(page.BigScan[t]);
                }
            }
            if (RemoveCoveredFloors) RemoveHiddenFloors(page);
            int n = page.Triangles = page.Facing.Count; if (n == 0) return;
            // Each face's own normal, then corners shared as in SmoothNormals.
            float* v = page.V.At, nr = page.N.Take(n * 9);
            int corners = n * 3, size = 1024, used = 0; while (size < corners * 2) size *= 2;
            page.Table.Count = page.Slot.Count = page.Sum.Count = 0; int* table = page.Table.Take(size), slot = page.Slot.Take(corners); float* sum = page.Sum.Take(corners * 3); for (int i = 0; i < size; i++) table[i] = 0;
            for (int t = 0; t < n; t++)
            {
                float* p = v + t * 9; float ux = p[3] - p[0], uy = p[4] - p[1], uz = p[5] - p[2], wx = p[6] - p[0], wy = p[7] - p[1], wz = p[8] - p[2];
                float nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx, area = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (area > 0) { nx /= area; ny /= area; nz /= area; }
                int scan = page.Scan.At[t]; if (UseScanNormals && scan >= 0) UnpackNormal(scan, out nx, out ny, out nz);
                for (int k = 0; k < 3; k++)
                {
                    int c = t * 3 + k, id; float x = v[c * 3], y = v[c * 3 + 1], z = v[c * 3 + 2]; nr[c * 3] = nx; nr[c * 3 + 1] = ny; nr[c * 3 + 2] = nz;
                    for (int i = PlaceHash(x, y, z) & size - 1; ; i = i + 1 & size - 1)
                    {
                        int first = table[i] - 1;
                        if (first < 0) { table[i] = c + 1; id = used++; sum[id * 3] = sum[id * 3 + 1] = sum[id * 3 + 2] = 0; break; }
                        if (v[first * 3] == x && v[first * 3 + 1] == y && v[first * 3 + 2] == z) { id = slot[first]; break; }
                    }
                    slot[c] = id; sum[id * 3] += nx * area; sum[id * 3 + 1] += ny * area; sum[id * 3 + 2] += nz * area;
                }
            }
            for (int c = 0; c < corners; c++)
            {
                float* s = sum + slot[c] * 3, q = nr + c * 3; float l = (float)Math.Sqrt(s[0] * s[0] + s[1] * s[1] + s[2] * s[2]); if (l <= 0) continue;
                float sx = s[0] / l, sy = s[1] / l, sz = s[2] / l; if (sx * q[0] + sy * q[1] + sz * q[2] < 0.5f) continue;
                q[0] = sx; q[1] = sy; q[2] = sz;
            }
        }
        private static int PlaceHash(float x, float y, float z)
        {
            uint h = (uint)BitConverter.SingleToInt32Bits(x + 0f) * 0x9E3779B1u; h = (h ^ h >> 15 ^ (uint)BitConverter.SingleToInt32Bits(y + 0f)) * 0x85EBCA77u; h = (h ^ h >> 13 ^ (uint)BitConverter.SingleToInt32Bits(z + 0f)) * 0xC2B2AE3Du;
            return (int)(h ^ h >> 16) & int.MaxValue;
        }
        // The same rule as RemoveHiddenFloors for a small-map page, below.
        private static unsafe void RemoveHiddenFloors(Plain page)
        {
            float* p = page.V.At; int n = page.Facing.Count, side = (int)(PageCells * CellSize / HiddenCell); if (n < 2) return; sbyte* facing = page.Facing.At;
            float x0 = float.MaxValue, z0 = float.MaxValue; for (int i = 0; i < n * 9; i += 3) { x0 = Math.Min(x0, p[i]); z0 = Math.Min(z0, p[i + 2]); }
            var head = page.Head; for (int i = 0; i < head.Length; i++) head[i] = -1; page.Next.Count = page.Entry.Count = 0;
            for (int t = 0; t < n; t++)
            {
                if (facing[t] <= 0) continue; float* q = p + t * 9;
                int ax = Math.Max(0, (int)((Math.Min(q[0], Math.Min(q[3], q[6])) - x0) / HiddenCell)), bx = Math.Min(side - 1, (int)((Math.Max(q[0], Math.Max(q[3], q[6])) - x0) / HiddenCell));
                int az = Math.Max(0, (int)((Math.Min(q[2], Math.Min(q[5], q[8])) - z0) / HiddenCell)), bz = Math.Min(side - 1, (int)((Math.Max(q[2], Math.Max(q[5], q[8])) - z0) / HiddenCell));
                for (int z = az; z <= bz; z++) for (int x = ax; x <= bx; x++) { int at = z * side + x; page.Entry.Add(t); page.Next.Add(head[at]); head[at] = page.Entry.Count - 1; }
            }
            page.Drop.Count = 0; bool* drop = page.Drop.Take(n); int dropped = 0; int* next = page.Next.At, entry = page.Entry.At;
            for (int t = 0; t < n; t++)
            {
                drop[t] = false; if (facing[t] <= 0) continue; float* q = p + t * 9;
                float mx = (q[0] + q[3] + q[6]) / 3f, my = (q[1] + q[4] + q[7]) / 3f, mz = (q[2] + q[5] + q[8]) / 3f; bool hidden = true;
                for (int k = -1; k <= 2 && hidden; k++)
                {
                    float x = mx, y = my, z = mz; if (k >= 0) { x = q[k * 3] * 0.98f + mx * 0.02f; y = q[k * 3 + 1] * 0.98f + my * 0.02f; z = q[k * 3 + 2] * 0.98f + mz * 0.02f; }
                    int cx = (int)((x - x0) / HiddenCell), cz = (int)((z - z0) / HiddenCell); hidden = false; if (cx < 0 || cz < 0 || cx >= side || cz >= side) break;
                    for (int e = head[cz * side + cx]; e >= 0 && !hidden; e = next[e])
                    {
                        if (entry[e] == t) continue; float* u = p + entry[e] * 9;
                        float area = (u[3] - u[0]) * (u[8] - u[2]) - (u[5] - u[2]) * (u[6] - u[0]); if (Math.Abs(area) < 1e-6f) continue;
                        float w0 = ((u[3] - x) * (u[8] - z) - (u[5] - z) * (u[6] - x)) / area, w1 = ((u[6] - x) * (u[2] - z) - (u[8] - z) * (u[0] - x)) / area, w2 = 1 - w0 - w1;
                        if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                        float gap = w0 * u[1] + w1 * u[4] + w2 * u[7] - y; hidden = gap >= HiddenFloorMin && gap <= HiddenFloorMax;
                    }
                }
                if (hidden) { drop[t] = true; dropped++; }
            }
            if (dropped == 0) return; int w = 0; int* scan = page.Scan.At;
            for (int t = 0; t < n; t++) { if (drop[t]) continue; if (w != t) { for (int k = 0; k < 9; k++) p[w * 9 + k] = p[t * 9 + k]; facing[w] = facing[t]; scan[w] = scan[t]; } w++; }
            page.V.Count = w * 9; page.Facing.Count = page.Scan.Count = w;
        }
        // Ceilings are not drawn; those over a pit (IsPit at their middle)
        // move to the page's pit list, the rest are dropped.
        private void TakePits(Page page)
        {
            var p = page.Pieces; int n = p.Count / 9, w = 0;
            for (int t = 0; t < n; t++)
            {
                if (page.PieceFacing[t] == -1)
                {
                    // Middle and corners (a fifth of the way in) all over the
                    // pit: a big ceiling reaching out over a lake covered it.
                    float mx = (p[t * 9] + p[t * 9 + 3] + p[t * 9 + 6]) / 3f, mz = (p[t * 9 + 2] + p[t * 9 + 5] + p[t * 9 + 8]) / 3f;
                    bool all = IsPit(mx, mz);
                    for (int k = 0; k < 3 && all; k++) all = IsPit(p[t * 9 + k * 3] * 0.8f + mx * 0.2f, p[t * 9 + k * 3 + 2] * 0.8f + mz * 0.2f);
                    if (all) { for (int k = 0; k < 9; k++) page.PitPieces.Add(p[t * 9 + k]); page.PitNormal.Add(page.PieceNormal[t]); }
                    continue;
                }
                if (w != t) { for (int k = 0; k < 9; k++) p[w * 9 + k] = p[t * 9 + k]; page.PieceFacing[w] = page.PieceFacing[t]; page.PieceNormal[w] = page.PieceNormal[t]; }
                w++;
            }
            p.RemoveRange(w * 9, p.Count - w * 9);
            page.PieceFacing.RemoveRange(w, page.PieceFacing.Count - w);
            page.PieceNormal.RemoveRange(w, page.PieceNormal.Count - w);
        }
        // A floor lying just under another floor (Commencement's ring slab
        // 0.16m over the bowl) can never be seen from above: a floor piece
        // whose corners and middle all have another floor HiddenFloorMin..
        // HiddenFloorMax above them is left out (fewer triangles to draw).
        public static bool RemoveCoveredFloors = true;
        public const float HiddenFloorMin = 0.02f, HiddenFloorMax = 1.5f, HiddenCell = 2f;
        public int HiddenFloors { get; private set; }
        private List<int>[] hiddenCells = new List<int>[(int)(PageCells * CellSize / HiddenCell) * (int)(PageCells * CellSize / HiddenCell)];
        private bool[] hiddenDrop = new bool[0];
        private void RemoveHiddenFloors(Page page)
        {
            var p = page.Pieces;
            int n = p.Count / 9, side = (int)(PageCells * CellSize / HiddenCell);
            if (n < 2) return;
            float x0 = float.MaxValue, z0 = float.MaxValue;
            for (int i = 0; i < n * 9; i += 3) { x0 = Math.Min(x0, p[i]); z0 = Math.Min(z0, p[i + 2]); }
            foreach (var l in hiddenCells) l?.Clear();
            for (int t = 0; t < n; t++)
            {
                if (page.PieceFacing[t] <= 0) continue;
                int o = t * 9;
                int ax = Math.Max(0, (int)((Math.Min(p[o], Math.Min(p[o + 3], p[o + 6])) - x0) / HiddenCell)), bx = Math.Min(side - 1, (int)((Math.Max(p[o], Math.Max(p[o + 3], p[o + 6])) - x0) / HiddenCell));
                int az = Math.Max(0, (int)((Math.Min(p[o + 2], Math.Min(p[o + 5], p[o + 8])) - z0) / HiddenCell)), bz = Math.Min(side - 1, (int)((Math.Max(p[o + 2], Math.Max(p[o + 5], p[o + 8])) - z0) / HiddenCell));
                for (int z = az; z <= bz; z++)
                    for (int x = ax; x <= bx; x++)
                        (hiddenCells[z * side + x] ?? (hiddenCells[z * side + x] = new List<int>())).Add(t);
            }
            if (hiddenDrop.Length < n) hiddenDrop = new bool[Math.Max(n, hiddenDrop.Length * 2)];
            int dropped = 0;
            for (int t = 0; t < n; t++)
            {
                hiddenDrop[t] = false;
                if (page.PieceFacing[t] <= 0) continue;
                int o = t * 9;
                float mx = (p[o] + p[o + 3] + p[o + 6]) / 3f, my = (p[o + 1] + p[o + 4] + p[o + 7]) / 3f, mz = (p[o + 2] + p[o + 5] + p[o + 8]) / 3f;
                bool hidden = true;
                for (int k = -1; k <= 2 && hidden; k++)
                {
                    float x = mx, y = my, z = mz;
                    // Corners a hair inside, so a cover sharing the edge still counts.
                    if (k >= 0) { x = p[o + k * 3] * 0.98f + mx * 0.02f; y = p[o + k * 3 + 1] * 0.98f + my * 0.02f; z = p[o + k * 3 + 2] * 0.98f + mz * 0.02f; }
                    hidden = CoveredAbove(p, page.PieceFacing, t, x, y, z, x0, z0, side);
                }
                if (hidden) { hiddenDrop[t] = true; dropped++; }
            }
            if (dropped == 0) return;
            HiddenFloors += dropped;
            int w = 0;
            for (int t = 0; t < n; t++)
            {
                if (hiddenDrop[t]) continue;
                if (w != t) { for (int k = 0; k < 9; k++) p[w * 9 + k] = p[t * 9 + k]; page.PieceFacing[w] = page.PieceFacing[t]; page.PieceNormal[w] = page.PieceNormal[t]; }
                w++;
            }
            p.RemoveRange(w * 9, p.Count - w * 9);
            page.PieceFacing.RemoveRange(w, page.PieceFacing.Count - w);
            page.PieceNormal.RemoveRange(w, page.PieceNormal.Count - w);
        }
        private bool CoveredAbove(List<float> p, List<sbyte> facing, int self, float x, float y, float z, float x0, float z0, int side)
        {
            int cx = (int)((x - x0) / HiddenCell), cz = (int)((z - z0) / HiddenCell);
            if (cx < 0 || cz < 0 || cx >= side || cz >= side) return false;
            var list = hiddenCells[cz * side + cx];
            if (list == null) return false;
            foreach (int u in list)
            {
                if (u == self) continue;
                int o = u * 9;
                float ax = p[o], az = p[o + 2], bx = p[o + 3], bz = p[o + 5], qx = p[o + 6], qz = p[o + 8];
                float area = (bx - ax) * (qz - az) - (bz - az) * (qx - ax);
                if (Math.Abs(area) < 1e-6f) continue;
                float w0 = ((bx - x) * (qz - z) - (bz - z) * (qx - x)) / area;
                float w1 = ((qx - x) * (az - z) - (qz - z) * (ax - x)) / area;
                float w2 = 1 - w0 - w1;
                if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                float gap = w0 * p[o + 1] + w1 * p[o + 4] + w2 * p[o + 7] - y;
                if (gap >= HiddenFloorMin && gap <= HiddenFloorMax) return true;
            }
            return false;
        }

        // Colour bands change only at whole slabs (SlabHeight), but each piece
        // took one band from its middle, so on a gentle slope the band edge
        // followed the triangles' edges as a sawtooth (Wetland Aspect's
        // "water line", v0.7.163 tour). Floor pieces are cut along each slab
        // plane they cross. Crossing points are taken from the original edge
        // in a fixed vertex order, so neighbours sharing that edge get the
        // same point and no crack opens. Steep pieces (more than
        // SplitMaxSlabs slabs tall) stay whole: there a band edge is a wall.
        public static bool SplitFloorsAtSlabs = true;
        public const int SplitMaxSlabs = 8;
        // Pieces narrower than this stay whole: their teeth are a few pixels
        // (100m half-view on 512px), not worth the extra triangles.
        public const float SplitMinSpan = 3f;
        public const float TallSplit = 16f;
        public int SlabSplits { get; private set; }
        private List<float> splitPieces = new List<float>();
        private List<sbyte> splitFacing = new List<sbyte>();
        private List<int> splitNormal = new List<int>();
        private float[] band = new float[3 * 3 * 4];
        private void SplitAtSlabs(Page page)
        {
            var p = page.Pieces;
            int n = p.Count / 9;
            splitPieces.Clear(); splitFacing.Clear(); splitNormal.Clear();
            bool any = false;
            for (int t = 0; t < n; t++)
            {
                int o = t * 9;
                float y0 = p[o + 1], y1 = p[o + 4], y2 = p[o + 7];
                int lo = Slab(Math.Min(y0, Math.Min(y1, y2))), hi = Slab(Math.Max(y0, Math.Max(y1, y2)));
                float span = Math.Max(Math.Max(p[o], Math.Max(p[o + 3], p[o + 6])) - Math.Min(p[o], Math.Min(p[o + 3], p[o + 6])),
                    Math.Max(p[o + 2], Math.Max(p[o + 5], p[o + 8])) - Math.Min(p[o + 2], Math.Min(p[o + 5], p[o + 8])));
                float step = SlabHeight;
                if (page.PieceFacing[t] != 1 || lo == hi || hi - lo > SplitMaxSlabs || span < SplitMinSpan)
                {
                    // Very tall pieces are cut at TallSplit planes instead, so
                    // ground left out far overhead (Flatten's drop) ends in a
                    // clean line rather than long teeth (v0.7.179).
                    float minY = Math.Min(y0, Math.Min(y1, y2)), maxY = Math.Max(y0, Math.Max(y1, y2));
                    if (maxY - minY > TallSplit)
                    {
                        step = TallSplit;
                        lo = (int)Math.Floor(minY / step); hi = (int)Math.Floor(maxY / step);
                    }
                    else
                    {
                        for (int k = 0; k < 9; k++) splitPieces.Add(p[o + k]);
                        splitFacing.Add(page.PieceFacing[t]);
                        splitNormal.Add(page.PieceNormal[t]);
                        continue;
                    }
                }
                else SlabSplits++;
                any = true;
                for (int s = lo; s <= hi; s++)
                {
                    float bottom = s * step, top = bottom + step;
                    int m = 0;
                    for (int e = 0; e < 3; e++)
                    {
                        int a = o + e * 3, b = o + (e + 1) % 3 * 3;
                        float ya = p[a + 1], yb = p[b + 1];
                        if (ya >= bottom && ya <= top) { band[m * 3] = p[a]; band[m * 3 + 1] = ya; band[m * 3 + 2] = p[a + 2]; m++; }
                        // Planes crossed strictly inside the edge, in order from a to b.
                        if (ya < yb)
                        {
                            if (ya < bottom && yb > bottom) m = Cross(p, a, b, bottom, m);
                            if (ya < top && yb > top) m = Cross(p, a, b, top, m);
                        }
                        else if (ya > yb)
                        {
                            if (ya > top && yb < top) m = Cross(p, a, b, top, m);
                            if (ya > bottom && yb < bottom) m = Cross(p, a, b, bottom, m);
                        }
                    }
                    for (int k = 1; k + 1 < m; k++)
                    {
                        splitPieces.Add(band[0]); splitPieces.Add(band[1]); splitPieces.Add(band[2]);
                        splitPieces.Add(band[k * 3]); splitPieces.Add(band[k * 3 + 1]); splitPieces.Add(band[k * 3 + 2]);
                        splitPieces.Add(band[k * 3 + 3]); splitPieces.Add(band[k * 3 + 4]); splitPieces.Add(band[k * 3 + 5]);
                        splitFacing.Add(page.PieceFacing[t]);
                        splitNormal.Add(page.PieceNormal[t]);
                    }
                }
            }
            if (!any) return;
            p.Clear(); p.AddRange(splitPieces);
            page.PieceFacing.Clear(); page.PieceFacing.AddRange(splitFacing);
            page.PieceNormal.Clear(); page.PieceNormal.AddRange(splitNormal);
        }
        // Where edge (a,b) meets the plane y = h, from the edge's endpoints in a
        // fixed order (whichever comes first by x, z, y), written to band[m].
        private int Cross(List<float> p, int a, int b, float h, int m)
        {
            if (p[b] < p[a] || p[b] == p[a] && (p[b + 2] < p[a + 2] || p[b + 2] == p[a + 2] && p[b + 1] < p[a + 1])) { int s = a; a = b; b = s; }
            float t = (h - p[a + 1]) / (p[b + 1] - p[a + 1]);
            band[m * 3] = p[a] + (p[b] - p[a]) * t; band[m * 3 + 1] = h; band[m * 3 + 2] = p[a + 2] + (p[b + 2] - p[a + 2]) * t;
            return m + 1;
        }

        // Smooth shading: each corner takes the area-weighted mean normal of
        // the faces meeting at that point, unless that mean bends more than
        // 60 degrees from its own face (a real edge stays sharp). The ray-
        // rebuilt rock is rows of thin strips whose flat normals differ a
        // little row to row; flat shaded they read as stripes.
        private int[] smoothIndex = new int[0]; // corner number + 1 by place, a plain hash table (v0.7.304)
        private float[] smoothSum = new float[0];
        private void SmoothNormals(Page page)
        {
            int corners = page.TriangleCount * 3;
            if (corners == 0) return;
            int size = 1024; while (size < corners * 2) size *= 2; // the first corner at each place holds its slot
            if (smoothIndex.Length < size) smoothIndex = new int[size]; else Array.Clear(smoothIndex, 0, size);
            var table = smoothIndex; int mask = size - 1;
            if (smoothSum.Length < corners * 3) smoothSum = new float[corners * 3];
            var v = page.Vertices; var nr = page.Normals;
            var slot = cornerSlot.Length < corners ? (cornerSlot = new int[corners]) : cornerSlot;
            int used = 0;
            for (int c = 0; c < corners; c++)
            {
                float x = v[c * 3], y = v[c * 3 + 1], z = v[c * 3 + 2]; int id;
                for (int i = PlaceHash(x, y, z) & mask; ; i = i + 1 & mask)
                {
                    int first = table[i] - 1;
                    if (first < 0) { table[i] = c + 1; id = used++; smoothSum[id * 3] = smoothSum[id * 3 + 1] = smoothSum[id * 3 + 2] = 0; break; }
                    if (v[first * 3] == x && v[first * 3 + 1] == y && v[first * 3 + 2] == z) { id = slot[first]; break; }
                }
                slot[c] = id;
            }
            for (int t = 0; t < page.TriangleCount; t++)
            {
                int o = t * 9;
                float ux = v[o + 3] - v[o], uy = v[o + 4] - v[o + 1], uz = v[o + 5] - v[o + 2];
                float wx = v[o + 6] - v[o], wy = v[o + 7] - v[o + 1], wz = v[o + 8] - v[o + 2];
                float ax = uy * wz - uz * wy, ay = uz * wx - ux * wz, az = ux * wy - uy * wx; // length = 2 x area
                // The face's own shading normal (as scanned) weighted by area.
                float area2 = (float)Math.Sqrt(ax * ax + ay * ay + az * az);
                ax = nr[o] * area2; ay = nr[o + 1] * area2; az = nr[o + 2] * area2;
                for (int k = 0; k < 3; k++) { int id = slot[t * 3 + k]; smoothSum[id * 3] += ax; smoothSum[id * 3 + 1] += ay; smoothSum[id * 3 + 2] += az; }
            }
            for (int c = 0; c < corners; c++)
            {
                int id = slot[c];
                float sx = smoothSum[id * 3], sy = smoothSum[id * 3 + 1], sz = smoothSum[id * 3 + 2];
                float l = (float)Math.Sqrt(sx * sx + sy * sy + sz * sz);
                if (l <= 0) continue;
                sx /= l; sy /= l; sz /= l;
                if (sx * nr[c * 3] + sy * nr[c * 3 + 1] + sz * nr[c * 3 + 2] < 0.5f) continue;
                nr[c * 3] = sx; nr[c * 3 + 1] = sy; nr[c * 3 + 2] = sz;
            }
        }
        private int[] cornerSlot = new int[0];
        // True when (x,z) lies in a cut-off corner of cell (cx,cz).
        private static bool InCutCorner(int cornerBits, int cx, int cz, float x, float z)
        {
            float u = (x - cx * CellSize) / CellSize, w = (z - cz * CellSize) / CellSize;
            for (int k = 0; k < 4; k++)
            {
                if ((cornerBits & 1 << k) == 0) continue;
                float du = (k & 1) == 1 ? 1 - u : u, dw = (k >> 1) == 1 ? 1 - w : w;
                if (du + dw < 0.5f) return true;
            }
            return false;
        }
        // A big triangle clipped to each accepted cell of the page it overlaps.
        private void ClipBig(int index, int px, int pz, int mask, int[] corners, List<float> output, List<sbyte> outputFacing, List<int> outputNormal)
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
                Clip(1, 0, x0); Clip(-1, 0, -x1); Clip(0, 1, z0); Clip(0, -1, -z1);
                for (int k = 0; k < 4; k++)
                {
                    if ((corners[i] & 1 << k) == 0) continue;
                    // Keep du+dw >= 0.5 (cell units) for this corner.
                    float a = (k & 1) == 1 ? -1 : 1, b = (k >> 1) == 1 ? -1 : 1;
                    float cxEdge = (k & 1) == 1 ? x1 : x0, czEdge = (k >> 1) == 1 ? z1 : z0;
                    Clip(a, b, a * cxEdge + b * czEdge + 0.5f * CellSize);
                }
                int m = poly.Count / 3;
                for (int k = 1; k + 1 < m; k++)
                {
                    output.Add(poly[0]); output.Add(poly[1]); output.Add(poly[2]);
                    output.Add(poly[k * 3]); output.Add(poly[k * 3 + 1]); output.Add(poly[k * 3 + 2]);
                    output.Add(poly[k * 3 + 3]); output.Add(poly[k * 3 + 4]); output.Add(poly[k * 3 + 5]);
                    outputFacing.Add(facings[index]);
                    outputNormal.Add(scanNormals[index]);
                }
            }
        }
        // Keeps the part of poly where a*x + b*z >= d.
        private void Clip(float a, float b, float d)
        {
            int n = poly.Count / 3; if (n == 0) return;
            polyOut.Clear();
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                float di = a * poly[i * 3] + b * poly[i * 3 + 2] - d, dj = a * poly[j * 3] + b * poly[j * 3 + 2] - d;
                if (di >= 0) { polyOut.Add(poly[i * 3]); polyOut.Add(poly[i * 3 + 1]); polyOut.Add(poly[i * 3 + 2]); }
                if ((di >= 0) != (dj >= 0))
                {
                    float t = di / (di - dj);
                    for (int k = 0; k < 3; k++) polyOut.Add(poly[i * 3 + k] + (poly[j * 3 + k] - poly[i * 3 + k]) * t);
                }
            }
            poly.Clear(); poly.AddRange(polyOut);
        }
        private static void Append(List<float> t, int o, Page page, int scan)
        {
            float ux = t[o + 3] - t[o], uy = t[o + 4] - t[o + 1], uz = t[o + 5] - t[o + 2];
            float vx = t[o + 6] - t[o], vy = t[o + 7] - t[o + 1], vz = t[o + 8] - t[o + 2];
            float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
            float l = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz); if (l > 0) { nx /= l; ny /= l; nz /= l; }
            if (scan >= 0) UnpackNormal(scan, out nx, out ny, out nz);
            for (int i = 0; i < 9; i++) page.Vertices.Add(t[o + i]);
            for (int i = 0; i < 3; i++)
            {
                page.Normals.Add(nx); page.Normals.Add(ny); page.Normals.Add(nz);
                float x = t[o + i * 3], y = t[o + i * 3 + 1], z = t[o + i * 3 + 2];
                if (x < page.MinX) page.MinX = x; if (x > page.MaxX) page.MaxX = x;
                if (y < page.MinY) page.MinY = y; if (y > page.MaxY) page.MaxY = y;
                if (z < page.MinZ) page.MinZ = z; if (z > page.MaxZ) page.MaxZ = z;
            }
            page.TriangleCount++;
        }

        // ---- Roofs ----
        // Only roofs are cut away above the survivor: a surface with a
        // ceiling at or below it that has walkable room under it (canopies,
        // overhangs, bridges, cave roofs, upper floors). Hills and rocks have
        // no ceiling under them and keep their tops; cutting those left
        // hollow shells that the map cannot draw (their insides face away).
        // The roof map is one grid over the whole stage, made once at load:
        // per column, the lowest ceiling with room under it, spread a few
        // columns sideways (ray-rebuilt ceilings are patchy).
        public const float RoofRoom = 2.5f, RoofReach = 200f;
        public const int RoofSpread = 3, RoofMaxColumns = 6000000;
        private float roofX0, roofZ0, roofColumn = 1f;
        private int roofW, roofH;
        private float[] roofGrid;
        public float RoofColumnSize => roofColumn;

        // Large scratch arrays the collector never sees (v0.7.281).
        private sealed unsafe class Scratch : IDisposable
        {
            private readonly List<IntPtr> held = new List<IntPtr>();
            public int* Ints(int n) { var p = System.Runtime.InteropServices.Marshal.AllocHGlobal((IntPtr)(Math.Max(1L, n) * 4)); held.Add(p); return (int*)p; }
            public float* Floats(int n) => (float*)Ints(n);
            public void Dispose() { foreach (var p in held) System.Runtime.InteropServices.Marshal.FreeHGlobal(p); held.Clear(); }
        }
        private void BuildRoofGrid() { using (var scratch = new Scratch()) BuildRoofGrid(scratch); }
        private unsafe void BuildRoofGrid(Scratch scratch)
        {
            roofGrid = null;
            if (count == 0) return;
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            for (int i = 0; i < count * 9; i += 3)
            {
                minX = Math.Min(minX, tris[i]); maxX = Math.Max(maxX, tris[i]);
                minZ = Math.Min(minZ, tris[i + 2]); maxZ = Math.Max(maxZ, tris[i + 2]);
            }
            roofColumn = 1f;
            while ((double)(maxX - minX) / roofColumn * ((maxZ - minZ) / roofColumn) > RoofMaxColumns) roofColumn *= 2;
            roofX0 = minX; roofZ0 = minZ;
            roofW = (int)Math.Floor((maxX - minX) / roofColumn) + 1; roofH = (int)Math.Floor((maxZ - minZ) / roofColumn) + 1;
            // Floor heights per column, in column order (two passes: count, fill).
            int cells = roofW * roofH;
            int* start = scratch.Ints(cells + 1); for (int c = 0; c <= cells; c++) start[c] = 0;
            for (int t = 0; t < count; t++) if (facings[t] > 0 && !Hidden(t)) Rasterize(t, (col, y) => start[col + 1]++);
            for (int c = 0; c < cells; c++) start[c + 1] += start[c];
            float* floorsY = scratch.Floats(start[cells]);
            int* next = scratch.Ints(cells);
            for (int c = 0; c < cells; c++) next[c] = start[c];
            for (int t = 0; t < count; t++) if (facings[t] > 0 && !Hidden(t)) Rasterize(t, (col, y) => floorsY[next[col]++] = y);
            var lowest = new float[cells];
            for (int c = 0; c < cells; c++) lowest[c] = float.PositiveInfinity;
            var bare = new bool[cells];
            for (int t = 0; t < count; t++)
            {
                if (facings[t] >= 0 || facings[t] == -2 && !OverhangRoofs || Hidden(t)) continue;
                Rasterize(t, (col, c) =>
                {
                    if (facings[t] == -1 && !bare[col])
                    {
                        bool under = false;
                        for (int k = start[col]; k < start[col + 1] && !under; k++) under = floorsY[k] < c - 0.25f && c - floorsY[k] <= RoofReach;
                        if (!under) bare[col] = true;
                    }
                    if (c >= lowest[col]) return;
                    for (int k = start[col]; k < start[col + 1]; k++)
                    {
                        float gap = c - floorsY[k];
                        if (gap >= RoofRoom && gap <= RoofReach) { lowest[col] = c; return; }
                    }
                });
            }
            int spread = Math.Max(1, (int)Math.Round(RoofSpread / roofColumn));
            float* own = scratch.Floats(cells); for (int c = 0; c < cells; c++) own[c] = lowest[c];
            float* row = scratch.Floats(cells);
            for (int z = 0; z < roofH; z++)
            {
                int o = z * roofW;
                for (int x = 0; x < roofW; x++)
                {
                    float m = float.PositiveInfinity;
                    for (int k = Math.Max(0, x - spread); k <= Math.Min(roofW - 1, x + spread); k++) m = Math.Min(m, lowest[o + k]);
                    row[o + x] = m;
                }
            }
            for (int z = 0; z < roofH; z++)
                for (int x = 0; x < roofW; x++)
                {
                    float m = float.PositiveInfinity;
                    for (int k = Math.Max(0, z - spread); k <= Math.Min(roofH - 1, z + spread); k++) m = Math.Min(m, row[k * roofW + x]);
                    // A ceiling spread in from a neighbour does not count over
                    // ground that lies just under it (no room): that ground
                    // is the floor beneath the roof's edge, not a roof.
                    // Nor where no floor lies under it with room (v0.7.179):
                    // a rock's lip over the plain was spread into the rock's
                    // own column, its top was cut and the map looked into the
                    // hollow rock (black rims, Simulacrum Titanic Plains).
                    int col = z * roofW + x;
                    if (m < own[col])
                    {
                        bool room = false, tight = false;
                        for (int k = start[col]; k < start[col + 1]; k++)
                        {
                            float gap = m - floorsY[k];
                            if (floorsY[k] > m - RoofRoom && floorsY[k] <= m + 0.25f) tight = true;
                            else if (gap >= RoofRoom && gap <= RoofReach) room = true;
                        }
                        if (tight || !room) m = own[col];
                    }
                    lowest[col] = m;
                }
            roofGrid = lowest; pitGrid = bare;
            // Caps: lowest floor per column, and columns near a roof.
            var low = new float[cells];
            for (int c = 0; c < cells; c++)
            {
                float m = float.PositiveInfinity;
                for (int k = start[c]; k < start[c + 1]; k++) m = Math.Min(m, floorsY[k]);
                low[c] = m;
            }
            // Seeds: a column's lowest floor standing over a roof base within
            // CapSpread (a cut wall's foot nearby). Caps grow from them over
            // the same surface (neighbouring lowest floors within
            // CapGrowStep), each keeping its seed's wall foot as the height
            // it is drawn at (v0.7.184: a wide rock's middle lies far from
            // any wall, and Titanic Plains still showed thin black slivers).
            spread = Math.Max(1, (int)Math.Round(CapSpread / roofColumn));
            float* near = scratch.Floats(cells); MinAround(own, row, near, roofW, roofH, spread);
            var foot = new float[cells];
            var queue = new Queue<int>();
            for (int q = 0; q < cells; q++)
            {
                foot[q] = float.NaN;
                if (!float.IsInfinity(low[q]) && low[q] > near[q] + RoofRoom) { foot[q] = near[q]; queue.Enqueue(q); }
            }
            while (queue.Count > 0)
            {
                int q = queue.Dequeue(), qx = q % roofW, qz = q / roofW;
                for (int d = 0; d < 4; d++)
                {
                    int nx = qx + (d == 0 ? 1 : d == 1 ? -1 : 0), nz = qz + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (nx < 0 || nz < 0 || nx >= roofW || nz >= roofH) continue;
                    int nq = nz * roofW + nx;
                    if (!float.IsNaN(foot[nq]) || float.IsInfinity(low[nq]) || Math.Abs(low[nq] - low[q]) > CapGrowStep || low[nq] <= foot[q] + RoofRoom) continue;
                    foot[nq] = foot[q]; queue.Enqueue(nq);
                }
            }
            if (HighCaps) for (int q = 0; q < cells; q++) if (!float.IsNaN(foot[q])) foot[q] = SolidFoot;
            lowGrid = low; capFootGrid = foot;
        }
        // Pits (v0.7.180): a ceiling with no floor anywhere under it (the
        // lava pit under Abyssal Depths' cave roof, water under Distant
        // Roost's overhangs). Nothing was scanned there, so the tilted map
        // showed black between the floor's edge and the ground above. Such
        // ceilings are kept as pit pieces and drawn in the deepest colour,
        // pressed down to the survivor's height, while they are PitAbove..
        // PitReach over the survivor.
        public static bool FillPits = true;
        public static bool OverhangRoofs = true;
        public const float PitAbove = RoofRoom, PitReach = 60f, PitBelow = 1f;
        private bool[] pitGrid;
        public bool IsPit(float x, float z)
        {
            if (pitGrid == null) return false;
            int cx = (int)Math.Floor((x - roofX0) / roofColumn), cz = (int)Math.Floor((z - roofZ0) / roofColumn);
            return cx >= 0 && cz >= 0 && cx < roofW && cz < roofH && pitGrid[cz * roofW + cx];
        }
        // Caps (v0.7.181): a rock whose bulging sides count as roof has those
        // sides cut while its top stays, and the tilted map looked into the
        // hollow rock (black under Simulacrum Titanic Plains' rocks, Distant
        // Roost). The top of such a solid (its column's lowest floor, grown
        // from a roof's foot nearby) is copied as a cap, lowered to that foot
        // and drawn behind everything in the top's own colour, so the hollow
        // shows as rock. (Pressed to the survivor's feet instead, a top 150m
        // up over the void, Treeborn Colony, showed as a ghost 41m under its
        // plateau.)
        public static bool FillCaps = true;
        // A hollow mountain's floor can sit far up (Distant Roost at night:
        // 130m over the pool), so caps reach to RoofReach.
        public const float CapReach = 2000f; // any roof overhead is backed (v0.7.195; 200m left gaps)
        public static float CapSpread = 12f, CapGrowStep = 1.5f;
        // Stages ringed by cliffs (v0.7.190): every cap shows, however high
        // its wall's foot and top are. Elsewhere that drew ghosts of canopies
        // and islands on the void (Treeborn Colony, Iron Alluvium), and no
        // rule told the two apart, so these were picked by comparing renders.
        private static readonly HashSet<string> HighCapStages = new HashSet<string> { "snowyforest", "lakesnight", "villagenight", "blackbeach", "dampcavesimple", "itfrozenwall", "mire" };
        public static bool UseHighCaps = true;
        // By the model's or its cache's file name, which is the scene.
        public static bool IsHighCapStage(string path) => UseHighCaps && HighCapStages.Contains(System.IO.Path.GetFileNameWithoutExtension(path));
        public bool HighCaps { get; set; } // before Finish
        private const float SolidFoot = -100000f; // stands on the ground
        // On those stages a cut roof is also drawn behind everything, where
        // it really is: over a cave in the outer cliff the tilted map looked
        // through the missing roof past the stage's edge (lakesnight). Stored
        // among the caps with this added to its heights.
        // v0.7.193: on every stage (only the high caps drew ghosts).
        public static bool BackRoofs = true;
        private const float RoofBack = -200000f;
        // A cap shows only while its wall's foot is at most this far over
        // the survivor (a canopy 150m up has no wall reaching down).
        public static float CapFootAbove = 10f;
        // Where a cap triangle (stored at its foot) is drawn for a survivor
        // whose feet are at playerY: pressed just under them, or hidden.
        // Only tops pressed onto the plateau (more than flattenAbove up)
        // are checked: lower ones stand on their own walls.
        public static void PlaceCap(IReadOnlyList<float> v, int o, float topY, float playerY, float flattenAbove, float[] outBuf)
        {
            if (v[o + 1] < (RoofBack + SolidFoot) / 2)
            {
                for (int k = 0; k < 9; k++)
                {
                    float c = v[o + k]; if (k % 3 == 1) { c = Math.Min(c - RoofBack, playerY + flattenAbove); }
                    outBuf[k] = c;
                }
                return;
            }
            PressPit(v, o, playerY - PitBelow, outBuf);
            if (topY > playerY + flattenAbove && v[o + 1] > playerY + CapFootAbove) for (int k = 3; k < 9; k++) outBuf[k] = outBuf[k % 3];
        }
        private float[] lowGrid, capFootGrid;
        // Separable min over a (2r+1) square of columns.
        private static unsafe void MinAround(float* g, float* row, float* res, int w, int h, int r)
        {
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                {
                    float m = float.PositiveInfinity;
                    for (int k = Math.Max(0, x - r); k <= Math.Min(w - 1, x + r); k++) m = Math.Min(m, g[z * w + k]);
                    row[z * w + x] = m;
                }
            for (int z = 0; z < h; z++)
                for (int x = 0; x < w; x++)
                {
                    float m = float.PositiveInfinity;
                    for (int k = Math.Max(0, z - r); k <= Math.Min(h - 1, z + r); k++) m = Math.Min(m, row[k * w + x]);
                    res[z * w + x] = m;
                }
        }
        // The height a cap at this point is drawn at, or NaN when the floor
        // at height y here is not a solid's top.
        public float CapFoot(float x, float y, float z)
        {
            if (lowGrid == null) return float.NaN;
            int cx = (int)Math.Floor((x - roofX0) / roofColumn), cz = (int)Math.Floor((z - roofZ0) / roofColumn);
            if (cx < 0 || cz < 0 || cx >= roofW || cz >= roofH) return float.NaN;
            int c = cz * roofW + cx;
            return y - lowGrid[c] < RoofRoom ? capFootGrid[c] : float.NaN;
        }
        public string ColumnReport(float x, float z) // offline tool
        {
            int c = (int)Math.Floor((z - roofZ0) / roofColumn) * roofW + (int)Math.Floor((x - roofX0) / roofColumn);
            return "lowest floor " + lowGrid[c] + " roof from " + roofGrid[c] + " cap foot " + capFootGrid[c] + " pit " + pitGrid[c];
        }
        public bool IsCap(float x, float y, float z) => !float.IsNaN(CapFoot(x, y, z));
        // A pit piece pressed flat to height y, facing up.
        public static void PressPit(IReadOnlyList<float> v, int o, float y, float[] outBuf)
        {
            for (int k = 0; k < 3; k++) { outBuf[k * 3] = v[o + k * 3]; outBuf[k * 3 + 1] = y; outBuf[k * 3 + 2] = v[o + k * 3 + 2]; }
        }
        // Calls visit(column, height) for each column centre a stored triangle
        // covers (or its middle when it covers none).
        private void Rasterize(int t, Action<int, float> visit)
        {
            int o = t * 9;
            float ax = (tris[o] - roofX0) / roofColumn, ay = tris[o + 1], az = (tris[o + 2] - roofZ0) / roofColumn;
            float bx = (tris[o + 3] - roofX0) / roofColumn, by = tris[o + 4], bz = (tris[o + 5] - roofZ0) / roofColumn;
            float cx = (tris[o + 6] - roofX0) / roofColumn, cy = tris[o + 7], cz = (tris[o + 8] - roofZ0) / roofColumn;
            float area = (bx - ax) * (cz - az) - (bz - az) * (cx - ax);
            int x0 = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx)))), x1 = Math.Min(roofW - 1, (int)Math.Floor(Math.Max(ax, Math.Max(bx, cx))));
            int z0 = Math.Max(0, (int)Math.Floor(Math.Min(az, Math.Min(bz, cz)))), z1 = Math.Min(roofH - 1, (int)Math.Floor(Math.Max(az, Math.Max(bz, cz))));
            bool any = false;
            if (Math.Abs(area) > 1e-6f)
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float qx = x + 0.5f, qz = z + 0.5f;
                        float w0 = ((bx - qx) * (cz - qz) - (bz - qz) * (cx - qx)) / area;
                        float w1 = ((cx - qx) * (az - qz) - (cz - qz) * (ax - qx)) / area;
                        float w2 = 1 - w0 - w1;
                        if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                        visit(z * roofW + x, w0 * ay + w1 * by + w2 * cy);
                        any = true;
                    }
            if (!any)
            {
                int mx = (int)Math.Floor((ax + bx + cx) / 3f), mz = (int)Math.Floor((az + bz + cz) / 3f);
                if (mx >= 0 && mz >= 0 && mx < roofW && mz < roofH) visit(mz * roofW + mx, (ay + by + cy) / 3f);
            }
        }
        // Lowest ceiling with room under it at (x,z); +infinity if none.
        public float RoofBase(float x, float z)
        {
            if (roofGrid == null) return float.PositiveInfinity;
            int cx = (int)Math.Floor((x - roofX0) / roofColumn), cz = (int)Math.Floor((z - roofZ0) / roofColumn);
            return cx < 0 || cz < 0 || cx >= roofW || cz >= roofH ? float.PositiveInfinity : roofGrid[cz * roofW + cx];
        }

        // keys[t] = 1 for a roof piece, 0 otherwise.
        private void ClassifyRoofs(List<float> p, int n, int[] keys)
        {
            for (int t = 0; t < n; t++) keys[t] = RoofVotes(p, t * 9, out bool steep) != 0 && !(KeepSolidWalls && steep && SolidBehind(p, t * 9)) ? 1 : 0;
        }
        // A leaning wall with rock or nothing behind it (v0.7.190) is the side
        // of a cliff or the stage's outer wall, not a roof: cutting it showed
        // only the black outside (lakesnight). Lower ground behind
        // it means it hangs free (a canopy, bridge or arch) and may be cut.
        public static bool KeepSolidWalls = true;
        private static readonly float[] BehindSteps = { 2f, 4f, 7f, 11f };
        private bool SolidBehind(List<float> p, int o)
        {
            if (lowGrid == null) return false;
            Normal(p, o, out float nx, out _, out float nz);
            float h = (float)Math.Sqrt(nx * nx + nz * nz); if (h <= 0) return false;
            float mx = (p[o] + p[o + 3] + p[o + 6]) / 3f, my = (p[o + 1] + p[o + 4] + p[o + 7]) / 3f, mz = (p[o + 2] + p[o + 5] + p[o + 8]) / 3f;
            foreach (float d in BehindSteps)
            {
                int cx = (int)Math.Floor((mx - nx / h * d - roofX0) / roofColumn), cz = (int)Math.Floor((mz - nz / h * d - roofZ0) / roofColumn);
                if (cx >= 0 && cz >= 0 && cx < roofW && cz < roofH && lowGrid[cz * roofW + cx] < my - RoofRoom) return false;
            }
            return true;
        }
        // Which of a piece's samples sit at a roof: bit 0 the middle, bits 1-3
        // the corners (a fifth of the way in). A roof if any is. A steep wall
        // only by its middle (steep = true): a cliff face touching a roof with
        // one corner was cut away and left black gaps under the Titanic
        // Plains ring (v0.7.163).
        private int RoofVotes(List<float> p, int o, out bool steep)
        {
            Normal(p, o, out float nx, out float ny, out float nz);
            float mx = (p[o] + p[o + 3] + p[o + 6]) / 3f, my = (p[o + 1] + p[o + 4] + p[o + 7]) / 3f, mz = (p[o + 2] + p[o + 5] + p[o + 8]) / 3f;
            // Walls are judged a little inside their solid.
            float h = (float)Math.Sqrt(nx * nx + nz * nz), sx = 0, sz = 0;
            if (h > 0.3f) { sx = -nx / h * 0.5f; sz = -nz / h * 0.5f; }
            steep = h > 0.7f;
            int last = steep ? -1 : 2, votes = 0;
            for (int k = -1; k <= last; k++)
            {
                float x = mx, y = my, z = mz;
                if (k >= 0) { x = p[o + k * 3] * 0.8f + mx * 0.2f; y = p[o + k * 3 + 1] * 0.8f + my * 0.2f; z = p[o + k * 3 + 2] * 0.8f + mz * 0.2f; }
                if (y >= RoofBase(x + sx, z + sz) - 0.25f) votes |= 1 << (k + 1);
            }
            return votes;
        }
        // A big piece reaching from open ground out over an overhang was cut
        // whole as a roof when one corner sat over it, leaving long black
        // teeth in high cliffs (Distant Roost at night, v0.7.178 tour). Such
        // pieces are cut into four at their edge midpoints, down to
        // RoofSplitSpan, so each part is judged on its own ground.
        public static bool SplitRoofEdges = true;
        public const float RoofSplitSpan = 3f;
        public const int RoofSplitDepth = 6;
        public int RoofSplits { get; private set; }
        private static readonly int[] RoofParts = { 0, 3, 5, 3, 1, 4, 5, 4, 2, 3, 4, 5 };
        private List<float> roofSplitOut = new List<float>();
        private List<sbyte> roofSplitFacing = new List<sbyte>();
        private List<int> roofSplitNormal = new List<int>();
        private float[][] roofWork = { new float[18], new float[18], new float[18], new float[18], new float[18], new float[18] };
        private void SplitMixedRoofs(Page page)
        {
            var p = page.Pieces;
            int n = p.Count / 9;
            bool any = false;
            roofSplitOut.Clear(); roofSplitFacing.Clear(); roofSplitNormal.Clear();
            for (int t = 0; t < n; t++)
            {
                int start = roofSplitOut.Count;
                for (int k = 0; k < 9; k++) roofSplitOut.Add(p[t * 9 + k]);
                int added = SplitRoofPiece(roofSplitOut, start, 0);
                if (added > 1) any = true;
                for (int i = 0; i < added; i++) { roofSplitFacing.Add(page.PieceFacing[t]); roofSplitNormal.Add(page.PieceNormal[t]); }
            }
            if (!any) return;
            p.Clear(); p.AddRange(roofSplitOut);
            page.PieceFacing.Clear(); page.PieceFacing.AddRange(roofSplitFacing);
            page.PieceNormal.Clear(); page.PieceNormal.AddRange(roofSplitNormal);
        }
        // The piece at o (the last one in list) is replaced by its parts;
        // returns how many pieces now stand in its place.
        private int SplitRoofPiece(List<float> list, int o, int depth)
        {
            float span = Math.Max(Math.Max(list[o], Math.Max(list[o + 3], list[o + 6])) - Math.Min(list[o], Math.Min(list[o + 3], list[o + 6])),
                Math.Max(list[o + 2], Math.Max(list[o + 5], list[o + 8])) - Math.Min(list[o + 2], Math.Min(list[o + 5], list[o + 8])));
            if (depth >= RoofSplitDepth || span < RoofSplitSpan) return 1;
            int votes = RoofVotes(list, o, out bool steep);
            if (steep || votes == 0 || votes == 15) return 1;
            RoofSplits++;
            // Corners a, b, c and edge midpoints ab, bc, ca.
            float[] w = roofWork[depth];
            for (int k = 0; k < 9; k++) w[k] = list[o + k];
            for (int e = 0; e < 3; e++)
                for (int k = 0; k < 3; k++) w[9 + e * 3 + k] = (w[e * 3 + k] + w[(e + 1) % 3 * 3 + k]) * 0.5f;
            list.RemoveRange(o, 9);
            // a ab ca | ab b bc | ca bc c | ab bc ca (same winding as abc).
            int count = 0;
            for (int q = 0; q < 4; q++)
            {
                int at = list.Count;
                for (int v = 0; v < 3; v++)
                {
                    int src = RoofParts[q * 3 + v] * 3;
                    list.Add(w[src]); list.Add(w[src + 1]); list.Add(w[src + 2]);
                }
                count += SplitRoofPiece(list, at, depth + 1);
            }
            return count;
        }
        // Ground high above the survivor is pressed down onto a plateau at
        // `top` (hills and cliffs keep their outline but stop towering over
        // the tilted map; nothing turns hollow). Writes the triangle at o
        // into out9 and its normal; false when it lies wholly below top.
        // drop: ground wholly above it (Overhead) is pressed too, but drawn behind
        // everything (v0.7.195), so it only fills empty map. Left out, it was black
        // void beside the survivor on many stages. An upper level of the
        // stage far overhead (Sundered Grove's plateau, 200m up the cliff
        // behind the ledge) pressed onto the plateau hid half the tilted map.
        // The drop sits DropAboveFlatten times the flatten height over the
        // survivor: at 2x (80m) mesa tops just over 80m up on Abandoned
        // Aqueduct and Siren's Call turned into black holes (v0.7.177 tour),
        // so it is 4x (160m), still under that 200m plateau.
        public const float DropAboveFlatten = 4f;
        // The game draws only a triangle's front, whatever _Cull says, and some
        // stage pieces are stored wound against their surface: true when the
        // corners a, b, c must be turned to face along n (v0.7.196).
        public static bool Backwards(float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz, float nx, float ny, float nz)
        {
            float ux = bx - ax, uy = by - ay, uz = bz - az, wx = cx - ax, wy = cy - ay, wz = cz - az;
            return (uy * wz - uz * wy) * nx + (uz * wx - ux * wz) * ny + (ux * wy - uy * wx) * nz < 0;
        }
        public static bool Overhead(IReadOnlyList<float> v, int o, float drop) => v[o + 1] > drop && v[o + 4] > drop && v[o + 7] > drop;
        public static bool Flatten(List<float> v, int o, float top, float[] out9, out float nx, out float ny, out float nz)
        {
            bool any = false;
            for (int i = 0; i < 9; i++)
            {
                float c = v[o + i];
                if (i % 3 == 1 && c > top) { c = top; any = true; }
                out9[i] = c;
            }
            nx = 0; ny = 1; nz = 0;
            if (!any) return false;
            // Walls above the plateau are squashed onto it too: they join a cliff's
            // foot to its pressed top. Dropping them (v0.7.159) opened black gaps
            // under rock tops on Titanic Plains (v0.7.163).
            float ux = out9[3] - out9[0], uy = out9[4] - out9[1], uz = out9[5] - out9[2];
            float wx = out9[6] - out9[0], wy = out9[7] - out9[1], wz = out9[8] - out9[2];
            float ax = uy * wz - uz * wy, ay = uz * wx - ux * wz, az = ux * wy - uy * wx;
            float l = (float)Math.Sqrt(ax * ax + ay * ay + az * az);
            if (l > 1e-6f) { nx = ax / l; ny = ay / l; nz = az / l; }
            return true;
        }
        // Shading normal for ground pressed onto the plateau: the original
        // normal with its tilt cut to a third. Kept whole, a far cliff's big
        // triangles shaded the flat lid as a light/dark fan (Distant Roost's
        // outer wall at night, v0.7.178 tour); straight up hid the shape.
        public const float PlateauShadeTilt = 3f;
        public static void PlateauNormal(ref float nx, ref float ny, ref float nz)
        {
            float y = Math.Abs(ny) * PlateauShadeTilt + 0.5f;
            float l = (float)Math.Sqrt(nx * nx + y * y + nz * nz);
            nx /= l; ny = y / l; nz /= l;
        }
        private static void Normal(List<float> t, int o, out float nx, out float ny, out float nz)
        {
            float ux = t[o + 3] - t[o], uy = t[o + 4] - t[o + 1], uz = t[o + 5] - t[o + 2];
            float vx = t[o + 6] - t[o], vy = t[o + 7] - t[o + 1], vz = t[o + 8] - t[o + 2];
            nx = uy * vz - uz * vy; ny = uz * vx - ux * vz; nz = ux * vy - uy * vx;
            float l = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz); if (l > 0) { nx /= l; ny /= l; nz /= l; }
        }

        // Index ranges to draw and their height band (MapElevation.Band) for a
        // survivor at playerY. Roof slabs whose middle is more than cutAbove
        // over them are left out; open ground always shows. Neighbouring
        // ranges of one band are merged. Start and Count are in indices.
        public static void Runs(Page page, float playerY, float cutAbove, List<(int Start, int Count, int Band)> runs, float flattenAbove = float.PositiveInfinity, float drawBelow = float.PositiveInfinity, float drawAbove = float.PositiveInfinity) =>
            Runs(page.SlabValue, page.SlabRoof, page.SlabFirstTriangle, page.TriangleCount, playerY, cutAbove, runs, flattenAbove, page.SlabPit, page.SlabCap, drawBelow, drawAbove);
        // What the map camera sees (v0.7.193): Half is half the picture in
        // metres, the camera looks down at an angle (Sin, Cos of it), heights
        // are stretched by Vertical. A point dy over the survivor and dz north
        // of them is drawn dy*Vertical*Cos + dz*Sin up the picture, so on the
        // tilted map deep ground far north is in view while ground beside and
        // south of the survivor is not.
        public struct View
        {
            public float Half, Sin, Cos, Vertical;
            public static View Tilted(float half, float degrees, float vertical) =>
                new View { Half = half, Sin = (float)Math.Sin(degrees * Math.PI / 180), Cos = (float)Math.Cos(degrees * Math.PI / 180), Vertical = vertical };
        }
        // No page farther than this is drawn (the map reveals 256m around).
        private Dictionary<(int, int), (float, float)> pageHeights = new Dictionary<(int, int), (float, float)>();
        // While loading, on the worker, so walking never waits for it.
        public int PartCount { get; private set; }
        private void MeasurePages() { foreach (ushort p in partOf) if (p >= PartCount) PartCount = p + 1; foreach (var key in finished.Keys) PageHeights(key.Item1, key.Item2); _ = LowestGround; }
        private (float Min, float Max) PageHeights(int px, int pz)
        {
            if (pageHeights.TryGetValue((px, pz), out var h)) return h;
            float min = float.MaxValue, max = float.MinValue;
            if (finished.TryGetValue((px, pz), out var list))
                foreach (int entry in list)
                {
                    int o = (entry >= 0 ? entry : ~entry) * 9;
                    for (int k = 1; k < 9; k += 3) { float y = tris[o + k]; if (y < min) min = y; if (y > max) max = y; }
                }
            return pageHeights[(px, pz)] = (min, max);
        }
        // How far the nearest surface over or under a spot is from height y
        // (auto-check: is the ground the game has also in the model?).
        public float GapAt(float x, float y, float z)
        {
            float best = float.PositiveInfinity;
            if (!finished.TryGetValue(((int)Math.Floor(x / PageSize), (int)Math.Floor(z / PageSize)), out var list)) return best;
            foreach (int entry in list)
            {
                int o = (entry >= 0 ? entry : ~entry) * 9;
                float ax = tris[o] - x, az = tris[o + 2] - z, bx = tris[o + 3] - x, bz = tris[o + 5] - z, cx = tris[o + 6] - x, cz = tris[o + 8] - z;
                float u = bx * cz - bz * cx, v = cx * az - cz * ax, w = ax * bz - az * bx, sum = u + v + w;
                if (Math.Abs(sum) < 1e-6f || !(u >= 0 && v >= 0 && w >= 0 || u <= 0 && v <= 0 && w <= 0)) continue;
                best = Math.Min(best, Math.Abs((u * tris[o + 1] + v * tris[o + 4] + w * tris[o + 7]) / sum - y));
            }
            return best;
        }
        // How far south of a spot its line of sight to the map camera (rising
        // climb metres per metre south) first meets ground the map draws over
        // it; infinity when the spot is in plain view. Roofs over cutAbove are
        // not drawn, ground over top is drawn pressed onto it.
        private List<float> sightPiece = new List<float>(); private int[] sightKey = new int[1];
        public float SightBlocked(float x, float y, float z, float climb, float reach, float cutAbove, float top)
        {
            float best = float.PositiveInfinity;
            int px = (int)Math.Floor(x / PageSize);
            for (int pz = (int)Math.Floor(z / PageSize); pz >= (int)Math.Floor((z - reach) / PageSize); pz--)
            {
                if (!finished.TryGetValue((px, pz), out var list)) continue;
                foreach (int entry in list)
                {
                    int t = entry >= 0 ? entry : ~entry, o = t * 9, n = 0;
                    if (facings[t] == -1) continue;
                    float d0 = 0, f0 = 0;
                    for (int k = 0; k < 3; k++)
                    {
                        int a = o + k * 3, b = o + (k + 1) % 3 * 3; if (tris[a] < x == tris[b] < x) continue;
                        float s = (x - tris[a]) / (tris[b] - tris[a]), d = z - (tris[a + 2] + (tris[b + 2] - tris[a + 2]) * s);
                        float f = Math.Min(tris[a + 1] + (tris[b + 1] - tris[a + 1]) * s, top) - y - climb * d;
                        if (n++ == 0) { d0 = d; f0 = f; continue; }
                        if (f < 0 == f0 < 0) continue;
                        float at = d0 + (d - d0) * f0 / (f0 - f);
                        if (at < 0 || at > reach || at >= best) continue;
                        if (y + climb * at > y + cutAbove)
                        {
                            sightPiece.Clear(); for (int q = 0; q < 9; q++) sightPiece.Add(tris[o + q]);
                            ClassifyRoofs(sightPiece, 1, sightKey); if (sightKey[0] == 1) continue;
                        }
                        best = at;
                    }
                }
            }
            return best;
        }
        // Can anything of this page be in the picture (with margin metres to
        // spare)? Ground over flattenAbove is pressed down to it, pits and
        // caps lie at the survivor's feet.
        public bool PageInView(int px, int pz, float x, float y, float z, View view, float flattenAbove, float margin)
        {
            float x0 = px * PageSize - x, z0 = pz * PageSize - z, x1 = x0 + PageSize, z1 = z0 + PageSize, edge = view.Half + margin;
            if (x0 > edge || x1 < -edge) return false;
            var h = PageHeights(px, pz);
            float lo = Math.Min(-PitBelow, Math.Min(h.Min - y, flattenAbove)), hi = Math.Max(0, Math.Min(h.Max - y, flattenAbove)), up = view.Vertical * view.Cos;
            return hi * up + z1 * view.Sin >= -edge && lo * up + z0 * view.Sin <= edge;
        }
        // How far north a page can lie and still be in the picture: the deeper
        // the map goes, the farther its ground slides up into it (v0.7.195;
        // until then 300m, which left deep stages empty along the top).
        public float NorthReach(float y, View view, float margin) => (view.Half + margin + Math.Max(PitBelow, y - LowestGround) * view.Vertical * view.Cos) / Math.Max(0.1f, view.Sin);
        private float lowest = float.NaN;
        public float LowestGround
        {
            get
            {
                if (!float.IsNaN(lowest)) return lowest;
                float low = float.MaxValue;
                foreach (var key in finished.Keys) low = Math.Min(low, PageHeights(key.Item1, key.Item2).Min);
                return lowest = low == float.MaxValue ? 0 : low;
            }
        }
        // The reveal radius is measured on the picture for ground below the
        // survivor: ground 180m down and 300m north is drawn where level ground
        // 115m north would be, so a circle on the ground cut it off in plain view.
        public bool RevealedInView(int px, int pz, float x, float y, float z, View view, float radius)
        {
            float x0 = px * PageSize - x, z0 = pz * PageSize - z, x1 = x0 + PageSize;
            float depth = y - PageHeights(px, pz).Min;
            if (depth <= 0 || z0 <= 0 || view.Sin < 0.1f) return false;
            float nx = Math.Max(0, Math.Max(x0, -x1)), nz = Math.Max(0, z0 - depth * view.Vertical * view.Cos / view.Sin);
            return nx * nx + nz * nz <= radius * radius;
        }
        // How far under the survivor ground of a page can be and still be in
        // the picture: deeper than this, even at the page's north edge, it
        // falls off the lower edge. Sundered Grove's cliffs go down 1000m and
        // were nearly all drawn for nothing. Straight down there is no limit.
        // And how far above: higher than this, even at the page's south edge, it
        // is over the top of the picture (the upper walls of far, deep pages).
        public static float DrawAbove(View view, int pz, float z, float margin)
        {
            float up = view.Vertical * view.Cos;
            if (up < 0.05f) return float.PositiveInfinity;
            return (view.Half + margin - (pz * PageSize - z) * view.Sin) / up + SlabHeight;
        }
        public static float DrawBelow(View view, int pz, float z, float margin)
        {
            float up = view.Vertical * view.Cos;
            if (up < 0.05f) return float.PositiveInfinity;
            return Math.Max(0, view.Half + margin + ((pz + 1) * PageSize - z) * view.Sin) / up + SlabHeight;
        }
        public static void Runs(IReadOnlyList<int> slabValue, IReadOnlyList<bool> slabRoof, IReadOnlyList<int> slabFirstTriangle, int triangleCount, float playerY, float cutAbove, List<(int Start, int Count, int Band)> runs, float flattenAbove = float.PositiveInfinity, IReadOnlyList<bool> slabPit = null, IReadOnlyList<bool> slabCap = null, float drawBelow = float.PositiveInfinity, float drawAbove = float.PositiveInfinity)
        {
            runs.Clear();
            int n = slabValue.Count;
            for (int s = 0; s < n; s++)
            {
                float rel = (slabValue[s] + 0.5f) * SlabHeight - playerY;
                bool pit = slabPit != null && s < slabPit.Count && slabPit[s];
                if (!pit && (rel < -drawBelow || Math.Min(rel, flattenAbove) > drawAbove)) continue;
                bool cap = pit && slabCap != null && s < slabCap.Count && slabCap[s];
                if (pit ? rel < PitAbove || rel > (cap ? CapReach : PitReach) : slabRoof[s] && rel > cutAbove) continue;
                // Ground above the cut is drawn flattened onto the plateau
                // at flattenAbove (Flatten), so it takes that height's colour.
                // A pit is drawn in the deepest colour, a cap in its top's.
                int band = MapElevation.Band(pit && !cap ? -10000f : Math.Min(rel, flattenAbove));
                int first = slabFirstTriangle[s], end = s + 1 < n ? slabFirstTriangle[s + 1] : triangleCount;
                if (runs.Count > 0 && runs[runs.Count - 1].Band == band && runs[runs.Count - 1].Start + runs[runs.Count - 1].Count == first * 3)
                {
                    var last = runs[runs.Count - 1];
                    runs[runs.Count - 1] = (last.Start, last.Count + (end - first) * 3, band);
                }
                else runs.Add((first * 3, (end - first) * 3, band));
            }
        }
    }
}

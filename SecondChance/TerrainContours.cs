using System;
using System.Collections.Generic;

namespace SecondChance
{
    // Engine-independent contour topology. Only supplied, discovered triangles
    // contribute geometry; there is no nearest-neighbour gap filling.
    internal sealed class TerrainContours
    {
        internal struct Point
        {
            public float X, Y, Z;
            public Point(float x, float y, float z) { X = x; Y = y; Z = z; }
        }
        internal sealed class Path
        {
            public readonly List<Point> Points = new List<Point>();
            public int Level;
            public bool Closed;
            public float Length;
        }
        private struct NodeKey : IEquatable<NodeKey>
        {
            private readonly long x, z;
            private readonly int level;
            public NodeKey(Point p, int elevation)
            {
                x = (long)Math.Round(p.X * 100.0);
                z = (long)Math.Round(p.Z * 100.0);
                level = elevation;
            }
            public bool Equals(NodeKey other) => x == other.x && z == other.z && level == other.level;
            public override bool Equals(object obj) => obj is NodeKey other && Equals(other);
            public override int GetHashCode()
            {
                unchecked { return ((x.GetHashCode() * 397) ^ z.GetHashCode()) * 397 ^ level; }
            }
        }
        private struct EdgeKey : IEquatable<EdgeKey>
        {
            private readonly int a, b;
            public EdgeKey(int first, int second) { a = Math.Min(first, second); b = Math.Max(first, second); }
            public bool Equals(EdgeKey other) => a == other.a && b == other.b;
            public override bool Equals(object obj) => obj is EdgeKey other && Equals(other);
            public override int GetHashCode() { unchecked { return a * 397 ^ b; } }
        }
        private sealed class Node
        {
            public Point Position;
            public int Level;
            public readonly List<int> Edges = new List<int>(2);
        }
        private struct Span { public Point A, B; public int Level; }
        private struct LineKey : IEquatable<LineKey>
        {
            private readonly long angle, offset;
            private readonly int level;
            public LineKey(Point a, Point b, int elevation)
            {
                double dx = b.X-a.X, dz = b.Z-a.Z;
                double length = Math.Sqrt(dx*dx+dz*dz);
                dx /= length; dz /= length;
                if (dx < 0 || (dx == 0 && dz < 0)) { dx = -dx; dz = -dz; }
                angle = (long)Math.Round(Math.Atan2(dz,dx)*100000.0);
                offset = (long)Math.Round((-dz*a.X+dx*a.Z)*100.0);
                level = elevation;
            }
            public bool Equals(LineKey other) => angle == other.angle && offset == other.offset && level == other.level;
            public override bool Equals(object obj) => obj is LineKey other && Equals(other);
            public override int GetHashCode() { unchecked { return ((angle.GetHashCode()*397)^offset.GetHashCode())*397^level; } }
        }
        private readonly Dictionary<LineKey, List<Span>> lineGroups = new Dictionary<LineKey, List<Span>>();
        private readonly List<List<Span>> spanPool = new List<List<Span>>();
        private struct Edge { public int A, B; public bool Visited; }
        private readonly Dictionary<NodeKey, int> nodeIndices = new Dictionary<NodeKey, int>();
        private readonly HashSet<EdgeKey> edgeKeys = new HashSet<EdgeKey>();
        private readonly List<Node> nodes = new List<Node>();
        private readonly List<Edge> edges = new List<Edge>();
        private readonly List<Path> pathPool = new List<Path>();
        public readonly List<Path> Paths = new List<Path>();
        private int nodeCount;
        private float interval;
        public const int MaximumSegments = 60000;
        public bool BudgetReached { get; private set; }
        public int SegmentCount => edges.Count;

        public void Clear(float step)
        {
            if (float.IsNaN(step) || float.IsInfinity(step) || step < 1f)
                throw new ArgumentOutOfRangeException(nameof(step));
            interval = step;
            nodeIndices.Clear(); edgeKeys.Clear(); edges.Clear(); Paths.Clear();
            nodeCount = 0; BudgetReached = false;
        }

        private static bool Finite(Point p) =>
            !float.IsNaN(p.X) && !float.IsInfinity(p.X) &&
            !float.IsNaN(p.Y) && !float.IsInfinity(p.Y) &&
            !float.IsNaN(p.Z) && !float.IsInfinity(p.Z) &&
            Math.Abs(p.X) < 1000000f && Math.Abs(p.Y) < 1000000f && Math.Abs(p.Z) < 1000000f;

        public void AddTriangle(Point a, Point b, Point c)
        {
            if (interval < 1f) throw new InvalidOperationException("Clear must be called before adding terrain.");
            if (BudgetReached || !Finite(a) || !Finite(b) || !Finite(c)) return;
            float low = Math.Min(a.Y, Math.Min(b.Y, c.Y));
            float high = Math.Max(a.Y, Math.Max(b.Y, c.Y));
            if (high - low < 0.00001f) return; // A flat plateau has its real outline, not invented tiers.
            int first = (int)Math.Ceiling(low / interval);
            int last = (int)Math.Floor(high / interval);
            // Invalid/extreme faces must not cause an unbounded frame stall.
            if (last - first > 256) return;
            for (int level = first; level <= last && !BudgetReached; level++)
            {
                float height = level * interval;
                Point start = default, end = default, cross;
                int count = 0;
                if (Crossing(a, b, height, out cross)) { start = cross; count++; }
                if (Crossing(b, c, height, out cross)) { if (count == 0) start = cross; else end = cross; count++; }
                if (Crossing(c, a, height, out cross)) { if (count == 0) start = cross; else end = cross; count++; }
                if (count == 2) AddSegment(start, end, level);
            }
        }

        private static bool Crossing(Point a, Point b, float height, out Point result)
        {
            result = default;
            // Consistent half-open rule includes exact vertices without omitting
            // every triangle-edge intersection as the former +/-0.05 margin did.
            if (!((a.Y < height && b.Y >= height) || (b.Y < height && a.Y >= height))) return false;
            // Canonical ordering gives identical interpolation on a shared edge.
            if (a.Y > b.Y) { Point swap = a; a = b; b = swap; }
            float t = (height - a.Y) / (b.Y - a.Y);
            result = new Point(a.X + (b.X - a.X) * t, height, a.Z + (b.Z - a.Z) * t);
            return true;
        }

        private int GetNode(Point point, int level)
        {
            NodeKey key = new NodeKey(point, level);
            if (nodeIndices.TryGetValue(key, out int existing)) return existing;
            int index = nodeCount++;
            if (index == nodes.Count) nodes.Add(new Node());
            Node node = nodes[index]; node.Position = point; node.Level = level; node.Edges.Clear();
            nodeIndices.Add(key, index);
            return index;
        }

        internal void VisitSegments(Action<Point, Point, int> visitor)
        {
            foreach (Edge edge in edges)
                visitor(nodes[edge.A].Position, nodes[edge.B].Position, nodes[edge.A].Level);
        }

        internal void AddSegment(Point a, Point b, int level)
        {
            if (BudgetReached || !Finite(a) || !Finite(b)) return;
            float dx = a.X - b.X, dz = a.Z - b.Z;
            if (dx * dx + dz * dz < 0.000001f) return;
            int first = GetNode(a, level), second = GetNode(b, level);
            if (first == second || !edgeKeys.Add(new EdgeKey(first, second))) return;
            int index = edges.Count;
            edges.Add(new Edge { A = first, B = second });
            nodes[first].Edges.Add(index); nodes[second].Edges.Add(index);
            if (edges.Count >= MaximumSegments) BudgetReached = true;
        }

        public void Stitch(bool mergeOverlaps = true)
        {
            Paths.Clear();
            if (mergeOverlaps) UnionOverlaps();
            for (int i = 0; i < edges.Count; i++)
            { Edge edge = edges[i]; edge.Visited = false; edges[i] = edge; }
            // Stop at non-manifold junctions instead of connecting unrelated
            // overhangs/scan islands by an arbitrary nearest endpoint.
            for (int n = 0; n < nodeCount; n++)
                if (nodes[n].Edges.Count != 2)
                    foreach (int edge in nodes[n].Edges)
                        if (!edges[edge].Visited) Trace(n, edge);
            for (int e = 0; e < edges.Count; e++)
                if (!edges[e].Visited) Trace(edges[e].A, e);
        }

        // Wide and near scans can tessellate the same face differently. Union
        // collinear overlapping intervals before stitching so those observations
        // cannot draw competing copies or make artificial graph junctions.
        private void UnionOverlaps()
        {
            lineGroups.Clear();
            int groupCount = 0;
            foreach (Edge edge in edges)
            {
                Point a = nodes[edge.A].Position, b = nodes[edge.B].Position;
                int level = nodes[edge.A].Level;
                LineKey key = new LineKey(a, b, level);
                if (!lineGroups.TryGetValue(key, out List<Span> spans))
                {
                    if (groupCount == spanPool.Count) spanPool.Add(new List<Span>());
                    spans = spanPool[groupCount++]; spans.Clear(); lineGroups.Add(key, spans);
                }
                spans.Add(new Span { A = a, B = b, Level = level });
            }
            nodeIndices.Clear(); edgeKeys.Clear(); edges.Clear(); nodeCount = 0;
            foreach (List<Span> spans in lineGroups.Values)
            {
                Span first = spans[0];
                float dx = first.B.X-first.A.X, dz = first.B.Z-first.A.Z;
                float length = (float)Math.Sqrt(dx*dx+dz*dz); dx /= length; dz /= length;
                if (dx < 0 || (dx == 0 && dz < 0)) { dx = -dx; dz = -dz; }
                for (int i=0; i<spans.Count; i++)
                {
                    Span span = spans[i];
                    if (span.A.X*dx+span.A.Z*dz > span.B.X*dx+span.B.Z*dz)
                    { Point swap=span.A; span.A=span.B; span.B=swap; spans[i]=span; }
                }
                spans.Sort((a,b)=>(a.A.X*dx+a.A.Z*dz).CompareTo(b.A.X*dx+b.A.Z*dz));
                Span current=spans[0];
                for (int i=1; i<spans.Count; i++)
                {
                    Span next=spans[i];
                    float end=current.B.X*dx+current.B.Z*dz;
                    if (next.A.X*dx+next.A.Z*dz <= end+0.001f)
                    {
                        if (next.B.X*dx+next.B.Z*dz > end) current.B=next.B;
                    }
                    else { AddSegment(current.A,current.B,current.Level); current=next; }
                }
                AddSegment(current.A,current.B,current.Level);
            }
        }

        // Douglas-Peucker removes tessellation detail below the display scale.
        // Keep a closed path closed and retain every original open endpoint.
        public static void Simplify(Path path, float tolerance)
        {
            int count = path.Points.Count;
            if (count < 4 || tolerance <= 0) return;
            int last = path.Closed ? count : count - 1;
            bool[] keep = new bool[last + 1];
            keep[0] = keep[last] = true;
            Stack<int> ranges = new Stack<int>();
            ranges.Push(0); ranges.Push(last);
            float limit = tolerance * tolerance;
            while (ranges.Count > 0)
            {
                int end = ranges.Pop(), start = ranges.Pop(), farthest = -1;
                Point a = path.Points[start % count], b = path.Points[end % count];
                float dx = b.X-a.X, dz = b.Z-a.Z, length = dx*dx+dz*dz;
                float greatest = limit;
                for (int i=start+1; i<end; i++)
                {
                    Point p = path.Points[i % count];
                    float t = length > 0 ? Math.Max(0, Math.Min(1, ((p.X-a.X)*dx+(p.Z-a.Z)*dz)/length)) : 0;
                    float x = p.X-a.X-dx*t, z = p.Z-a.Z-dz*t;
                    float distance = x*x+z*z;
                    if (distance > greatest) { greatest=distance; farthest=i; }
                }
                if (farthest < 0) continue;
                keep[farthest] = true;
                ranges.Push(start); ranges.Push(farthest);
                ranges.Push(farthest); ranges.Push(end);
            }
            int write=0;
            for (int i=0;i<count;i++) if (keep[i]) path.Points[write++]=path.Points[i];
            // A tiny closed island still needs three vertices to enclose area.
            if (path.Closed && write < 3) { path.Points.Clear(); path.Length=0; return; }
            path.Points.RemoveRange(write,count-write);
        }

        // Small, bounded corner rounding. Preserve endpoints, elevation and sharp
        // turns; never smooth across separate paths or close an open discovery edge.
        public static void Smooth(Path path, List<Point> output)
        {
            output.Clear();
            int count = path.Points.Count;
            for (int i = 0; i < count; i++)
            {
                Point p = path.Points[i];
                if ((!path.Closed && (i == 0 || i == count - 1)) || count < 3)
                { output.Add(p); continue; }
                Point before = path.Points[(i + count - 1) % count];
                Point after = path.Points[(i + 1) % count];
                float ix = p.X - before.X, iz = p.Z - before.Z;
                float ox = after.X - p.X, oz = after.Z - p.Z;
                float il = (float)Math.Sqrt(ix * ix + iz * iz), ol = (float)Math.Sqrt(ox * ox + oz * oz);
                if (il < 0.001f || ol < 0.001f) { output.Add(p); continue; }
                float dot = (ix * ox + iz * oz) / (il * ol);
                float turn = Math.Abs(ix * oz - iz * ox) / (il * ol);
                if (dot < 0.5f || turn < 0.02f) { output.Add(p); continue; }
                float trim = Math.Min(0.6f, Math.Min(il, ol) * 0.2f);
                Point entry = new Point(p.X - ix / il * trim, p.Y, p.Z - iz / il * trim);
                Point exit = new Point(p.X + ox / ol * trim, p.Y, p.Z + oz / ol * trim);
                output.Add(entry);
                output.Add(new Point((entry.X + 2f * p.X + exit.X) * 0.25f, p.Y,
                    (entry.Z + 2f * p.Z + exit.Z) * 0.25f));
                output.Add(exit);
            }
        }

        private void Trace(int start, int firstEdge)
        {
            int pathIndex = Paths.Count;
            if (pathIndex == pathPool.Count) pathPool.Add(new Path());
            Path path = pathPool[pathIndex];
            path.Points.Clear(); path.Closed = false; path.Length = 0f; path.Level = nodes[start].Level;
            path.Points.Add(nodes[start].Position);
            int current = start, edgeIndex = firstEdge;
            while (!edges[edgeIndex].Visited)
            {
                Edge edge = edges[edgeIndex]; edge.Visited = true; edges[edgeIndex] = edge;
                int next = edge.A == current ? edge.B : edge.A;
                Point p = nodes[current].Position, q = nodes[next].Position;
                float dx = p.X - q.X, dz = p.Z - q.Z;
                path.Length += (float)Math.Sqrt(dx * dx + dz * dz);
                if (next == start) { path.Closed = true; break; }
                path.Points.Add(q);
                if (nodes[next].Edges.Count != 2) break;
                int e0 = nodes[next].Edges[0], e1 = nodes[next].Edges[1];
                edgeIndex = e0 == edgeIndex ? e1 : e0;
                current = next;
            }
            Paths.Add(path);
        }
    }
}

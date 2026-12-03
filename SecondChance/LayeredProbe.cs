using System;
using System.Collections.Generic;

namespace SecondChance
{
    // Rebuilds surfaces from rows of parallel ray hits (v0.7.149 model scan).
    // Used where the game ships a collision mesh that mods cannot read: rays
    // still hit it, so a dense grid of rays along one axis gives every surface
    // that faces mostly along that axis, as layers per column. Neighbouring
    // hits on the same side within a slope tolerance are joined into
    // triangles. Along a row, squares are merged into one strip while every
    // sample stays within Tolerance of the strip (v0.7.150: 3cm), so flat and
    // gently curved ground costs a few triangles per row, not two per square.
    // Corners are shared between triangles. Coordinates are (u, v, depth): u
    // along the row, v the row, depth along the ray. Pure: no Unity types.
    internal sealed class LayeredProbe
    {
        public struct Hit { public float Depth; public sbyte Side; }
        private readonly float u0, spacing, slope;
        public readonly float Tolerance;
        private readonly int columns;
        private List<Hit>[] prev;
        private float prevV;
        // Output: (u, v, depth) per vertex, three indices per triangle. A
        // triangle's normal has a depth component of sign -Side: front faces
        // (Side +1) face back toward the ray origin.
        public readonly List<float> Vertices = new List<float>();
        public readonly List<int> Indices = new List<int>();
        public int TriangleCount => Indices.Count / 3;
        public int VertexCount => Vertices.Count / 3;
        // Vertices of the two rows being joined, keyed by column and depth.
        private Dictionary<(int, float), int> rowA = new Dictionary<(int, float), int>(), rowB = new Dictionary<(int, float), int>();

        public LayeredProbe(float u0, float spacing, int columns, float slope = 1.6f, float tolerance = 0.03f)
        {
            this.u0 = u0; this.spacing = spacing; this.columns = columns; this.slope = spacing * slope; Tolerance = tolerance;
        }

        // Hits of one row, column by column, each list sorted by depth.
        public void AddRow(float v, List<Hit>[] row)
        {
            if (row.Length != columns) throw new ArgumentException("row length");
            if (prev != null)
            {
                Mesh(prevV, prev, v, row);
                var t = rowA; rowA = rowB; rowB = t; rowB.Clear();
            }
            prev = row; prevV = v;
        }

        private int Match(List<Hit> column, float depth, sbyte side)
        {
            int best = -1; float bestDelta = slope;
            for (int k = 0; k < column.Count; k++)
            {
                if (column[k].Side != side) continue;
                float delta = Math.Abs(column[k].Depth - depth);
                if (delta <= bestDelta) { bestDelta = delta; best = k; }
            }
            return best;
        }

        private sealed class Run
        {
            public int Start; public sbyte Side;
            public readonly List<float> Top = new List<float>(), Bottom = new List<float>(); // depths at columns Start..End+1
            public int End => Start + Top.Count - 2;
        }
        private readonly List<Run> open = new List<Run>(), next = new List<Run>();
        private readonly Stack<Run> spare = new Stack<Run>();
        private float va, vb;

        private static bool Fits(List<float> d, float last, float tolerance)
        {
            // Every sample within tolerance of the straight line from the first
            // sample to the new last one.
            float first = d[0]; int n = d.Count;
            for (int k = 1; k < n; k++)
                if (Math.Abs(d[k] - (first + (last - first) * k / n)) > tolerance) return false;
            return true;
        }

        private void Mesh(float va, List<Hit>[] a, float vb, List<Hit>[] b)
        {
            this.va = va; this.vb = vb;
            open.Clear();
            for (int i = 0; i + 1 < columns; i++)
            {
                List<Hit> c00 = a[i], c10 = a[i + 1], c01 = b[i], c11 = b[i + 1];
                next.Clear();
                ulong used11 = 0;
                for (int k = 0; k < c00.Count; k++)
                {
                    var h = c00[k];
                    int m10 = Match(c10, h.Depth, h.Side), m11 = Match(c11, h.Depth, h.Side), m01 = Match(c01, h.Depth, h.Side);
                    if (m11 >= 0 && m11 < 64) used11 |= 1UL << m11;
                    if (m10 >= 0 && m11 >= 0 && m01 >= 0)
                    {
                        float d10 = c10[m10].Depth, d11 = c11[m11].Depth, d01 = c01[m01].Depth;
                        Run run = null;
                        for (int r = 0; r < open.Count; r++)
                        {
                            var o = open[r];
                            if (o.End != i - 1 || o.Side != h.Side || o.Top[o.Top.Count - 1] != h.Depth || o.Bottom[o.Bottom.Count - 1] != d01) continue;
                            if (!Fits(o.Top, d10, Tolerance) || !Fits(o.Bottom, d11, Tolerance)) continue;
                            run = o; open.RemoveAt(r); break;
                        }
                        if (run == null)
                        {
                            run = spare.Count > 0 ? spare.Pop() : new Run();
                            run.Top.Clear(); run.Bottom.Clear(); run.Start = i; run.Side = h.Side;
                            run.Top.Add(h.Depth); run.Bottom.Add(d01);
                        }
                        run.Top.Add(d10); run.Bottom.Add(d11);
                        next.Add(run);
                    }
                    else if (m10 >= 0 && m11 >= 0) Emit(h.Side, V(i, 0, h.Depth), V(i + 1, 0, c10[m10].Depth), V(i + 1, 1, c11[m11].Depth));
                    else if (m11 >= 0 && m01 >= 0) Emit(h.Side, V(i, 0, h.Depth), V(i + 1, 1, c11[m11].Depth), V(i, 1, c01[m01].Depth));
                    else if (m10 >= 0 && m01 >= 0) Emit(h.Side, V(i, 0, h.Depth), V(i + 1, 0, c10[m10].Depth), V(i, 1, c01[m01].Depth));
                }
                // A corner surface the 00 column does not reach.
                for (int k = 0; k < c11.Count; k++)
                {
                    if (k < 64 && (used11 & (1UL << k)) != 0) continue;
                    var h = c11[k];
                    int m10 = Match(c10, h.Depth, h.Side), m01 = Match(c01, h.Depth, h.Side);
                    if (m10 >= 0 && m01 >= 0 && Match(c00, h.Depth, h.Side) < 0)
                        Emit(h.Side, V(i + 1, 0, c10[m10].Depth), V(i + 1, 1, h.Depth), V(i, 1, c01[m01].Depth));
                }
                foreach (var run in open) Close(run);
                open.Clear(); open.AddRange(next);
            }
            foreach (var run in open) Close(run);
            open.Clear();
        }

        private void Close(Run r)
        {
            int e = r.End + 1;
            int p00 = V(r.Start, 0, r.Top[0]), p10 = V(e, 0, r.Top[r.Top.Count - 1]), p11 = V(e, 1, r.Bottom[r.Bottom.Count - 1]), p01 = V(r.Start, 1, r.Bottom[0]);
            Emit(r.Side, p00, p10, p11); Emit(r.Side, p00, p11, p01);
            spare.Push(r);
        }

        // Vertex of column i in row 0 (a) or 1 (b) at this depth, shared.
        private int V(int i, int row, float depth)
        {
            var map = row == 0 ? rowA : rowB;
            if (map.TryGetValue((i, depth), out int index)) return index;
            index = Vertices.Count / 3;
            Vertices.Add(u0 + i * spacing); Vertices.Add(row == 0 ? va : vb); Vertices.Add(depth);
            map[(i, depth)] = index;
            return index;
        }

        private void Emit(sbyte side, int a, int b, int c)
        {
            float au = Vertices[a * 3], av = Vertices[a * 3 + 1];
            float n = (Vertices[b * 3] - au) * (Vertices[c * 3 + 1] - av) - (Vertices[b * 3 + 1] - av) * (Vertices[c * 3] - au);
            if (n == 0) return;
            bool flip = side > 0 ? n > 0 : n < 0;
            Indices.Add(a);
            if (flip) { Indices.Add(c); Indices.Add(b); } else { Indices.Add(b); Indices.Add(c); }
        }
    }
}

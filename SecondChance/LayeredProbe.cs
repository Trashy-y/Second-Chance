using System;
using System.Collections.Generic;

namespace SecondChance
{
    // Rebuilds surfaces from rows of parallel ray hits (v0.7.149 model scan).
    // Used where the game ships a collision mesh that mods cannot read: rays
    // still hit it, so a dense grid of rays along one axis gives every surface
    // that faces mostly along that axis, as layers per column. Neighbouring
    // hits on the same side within a slope tolerance are joined into
    // triangles; flat or planar runs along a row become one quad.
    // Coordinates are (u, v, depth): u along the row, v the row, depth along
    // the ray. Pure: no Unity types, so it is tested offline.
    internal sealed class LayeredProbe
    {
        public struct Hit { public float Depth; public sbyte Side; }
        private readonly float u0, spacing, tolerance;
        private readonly int columns;
        private List<Hit>[] prev;
        private float prevV;
        // Output triangles as (u, v, depth) triplets, three points each. A
        // triangle's normal has a depth component of sign -Side: front faces
        // (Side +1) face back toward the ray origin.
        public readonly List<float> Triangles = new List<float>();
        public int TriangleCount => Triangles.Count / 9;

        public LayeredProbe(float u0, float spacing, int columns, float slope = 1.6f)
        {
            this.u0 = u0; this.spacing = spacing; this.columns = columns; tolerance = spacing * slope;
        }

        // Hits of one row, column by column, each list sorted by depth.
        public void AddRow(float v, List<Hit>[] row)
        {
            if (row.Length != columns) throw new ArgumentException("row length");
            if (prev != null) Mesh(prevV, prev, v, row);
            prev = row; prevV = v;
        }

        private int Match(List<Hit> column, float depth, sbyte side)
        {
            int best = -1; float bestDelta = tolerance;
            for (int k = 0; k < column.Count; k++)
            {
                if (column[k].Side != side) continue;
                float delta = Math.Abs(column[k].Depth - depth);
                if (delta <= bestDelta) { bestDelta = delta; best = k; }
            }
            return best;
        }

        private struct Run { public int Start, End; public sbyte Side; public float D00, D01, Slope, LastD10, LastD11; }
        private readonly List<Run> open = new List<Run>(), next = new List<Run>();

        private void Mesh(float va, List<Hit>[] a, float vb, List<Hit>[] b)
        {
            open.Clear();
            for (int i = 0; i + 1 < columns; i++)
            {
                List<Hit> c00 = a[i], c10 = a[i + 1], c01 = b[i], c11 = b[i + 1];
                float ua = u0 + i * spacing, ub = ua + spacing;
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
                        bool extended = false;
                        for (int r = 0; r < open.Count; r++)
                        {
                            var run = open[r];
                            if (run.End != i - 1 || run.Side != h.Side || run.LastD10 != h.Depth || run.LastD11 != d01) continue;
                            int span = i + 1 - run.Start;
                            if (Math.Abs(run.D00 + run.Slope * span - d10) > 0.02f || Math.Abs(run.D01 + run.Slope * span - d11) > 0.02f) continue;
                            run.End = i; run.LastD10 = d10; run.LastD11 = d11; next.Add(run); open.RemoveAt(r); extended = true; break;
                        }
                        if (!extended) next.Add(new Run { Start = i, End = i, Side = h.Side, D00 = h.Depth, D01 = d01, Slope = d10 - h.Depth, LastD10 = d10, LastD11 = d11 });
                    }
                    else if (m10 >= 0 && m11 >= 0) Emit(h.Side, ua, va, h.Depth, ub, va, c10[m10].Depth, ub, vb, c11[m11].Depth);
                    else if (m11 >= 0 && m01 >= 0) Emit(h.Side, ua, va, h.Depth, ub, vb, c11[m11].Depth, ua, vb, c01[m01].Depth);
                    else if (m10 >= 0 && m01 >= 0) Emit(h.Side, ua, va, h.Depth, ub, va, c10[m10].Depth, ua, vb, c01[m01].Depth);
                }
                // A corner surface the 00 column does not reach.
                for (int k = 0; k < c11.Count; k++)
                {
                    if (k < 64 && (used11 & (1UL << k)) != 0) continue;
                    var h = c11[k];
                    int m10 = Match(c10, h.Depth, h.Side), m01 = Match(c01, h.Depth, h.Side);
                    if (m10 >= 0 && m01 >= 0 && Match(c00, h.Depth, h.Side) < 0)
                        Emit(h.Side, ub, va, c10[m10].Depth, ub, vb, h.Depth, ua, vb, c01[m01].Depth);
                }
                foreach (var run in open) Close(run, va, vb);
                open.Clear(); open.AddRange(next);
            }
            foreach (var run in open) Close(run, va, vb);
            open.Clear();
        }

        private void Close(Run r, float va, float vb)
        {
            float ua = u0 + r.Start * spacing, ub = u0 + (r.End + 1) * spacing;
            Emit(r.Side, ua, va, r.D00, ub, va, r.LastD10, ub, vb, r.LastD11);
            Emit(r.Side, ua, va, r.D00, ub, vb, r.LastD11, ua, vb, r.D01);
        }

        private void Emit(sbyte side, float au, float av, float ad, float bu, float bv, float bd, float cu, float cv, float cd)
        {
            // Depth component of (b-a) x (c-a) in (u, v, depth) space.
            float n = (bu - au) * (cv - av) - (bv - av) * (cu - au);
            bool flip = side > 0 ? n > 0 : n < 0;
            Triangles.Add(au); Triangles.Add(av); Triangles.Add(ad);
            if (flip) { Triangles.Add(cu); Triangles.Add(cv); Triangles.Add(cd); Triangles.Add(bu); Triangles.Add(bv); Triangles.Add(bd); }
            else { Triangles.Add(bu); Triangles.Add(bv); Triangles.Add(bd); Triangles.Add(cu); Triangles.Add(cv); Triangles.Add(cd); }
        }
    }
}

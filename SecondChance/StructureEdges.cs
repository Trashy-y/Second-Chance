using System;
using System.Collections.Generic;
using P = SecondChance.TerrainContours.Point;

namespace SecondChance
{
    // Weld UV seams before comparing adjacent face normals. Coplanar triangle
    // diagonals are discarded; only open boundaries and strong folds survive.
    internal sealed class StructureEdges
    {
        private struct Edge { public P A, B, Normal; public int Count; public bool Sharp; }
        private readonly Dictionary<(int,int,int), int> vertices = new Dictionary<(int,int,int), int>();
        private readonly Dictionary<(int,int), Edge> edges = new Dictionary<(int,int), Edge>();
        public void Clear() { vertices.Clear(); edges.Clear(); }
        private int Vertex(P p)
        {
            var key = ((int)Math.Round(p.X*100), (int)Math.Round(p.Y*100), (int)Math.Round(p.Z*100));
            if (!vertices.TryGetValue(key, out int id)) { id = vertices.Count; vertices.Add(key,id); }
            return id;
        }
        public void AddTriangle(P a, P b, P c)
        {
            if (edges.Count >= 100000) return;
            float ux=b.X-a.X, uy=b.Y-a.Y, uz=b.Z-a.Z;
            float vx=c.X-a.X, vy=c.Y-a.Y, vz=c.Z-a.Z;
            float nx=uy*vz-uz*vy, ny=uz*vx-ux*vz, nz=ux*vy-uy*vx;
            float length=(float)Math.Sqrt(nx*nx+ny*ny+nz*nz);
            if (!(length>0.0001f) || float.IsInfinity(length)) return;
            P n=new P(nx/length,ny/length,nz/length);
            int ia=Vertex(a), ib=Vertex(b), ic=Vertex(c);
            Add(ia,ib,a,b,n); Add(ib,ic,b,c,n); Add(ic,ia,c,a,n);
        }
        private void Add(int a, int b, P pa, P pb, P n)
        {
            if (a==b) return;
            var key=a<b ? (a,b) : (b,a);
            if (edges.TryGetValue(key,out Edge edge))
            {
                // Absolute dot tolerates inconsistent collider winding.
                float dot=Math.Abs(edge.Normal.X*n.X+edge.Normal.Y*n.Y+edge.Normal.Z*n.Z);
                edge.Sharp |= dot < 0.55f; edge.Count++; edges[key]=edge;
            }
            else edges.Add(key,new Edge { A=pa,B=pb,Normal=n,Count=1 });
        }
        public void Visit(Action<P,P> visitor)
        {
            foreach (Edge edge in edges.Values)
            {
                float x=edge.B.X-edge.A.X,y=edge.B.Y-edge.A.Y,z=edge.B.Z-edge.A.Z;
                if ((edge.Count==1 || edge.Sharp) && x*x+y*y+z*z>=4f)
                    visitor(edge.A,edge.B);
            }
        }
    }
}

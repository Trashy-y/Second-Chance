using System;
using System.Collections.Generic;
using P=SecondChance.TerrainContours.Point;
namespace SecondChance
{
    // The stage's shape: floor edges that no other floor triangle shares are
    // where walkable ground ends (cliff lips, wall feet, platform rims).
    // Seams the map itself introduced (12m discovery cells, 2m roof columns)
    // and tiny outlines (rocks, props) are dropped.
    internal sealed class FloorOutline
    {
        private const float Quantum=0.05f;
        private readonly Dictionary<(long,long),int> edges=new Dictionary<(long,long),int>();
        private readonly Dictionary<long,P> points=new Dictionary<long,P>();
        public readonly List<(P A,P B)> Segments=new List<(P,P)>();
        public int Components {get;private set;}
        public int DroppedComponents {get;private set;}

        public void Clear(){edges.Clear();points.Clear();Segments.Clear();Components=0;DroppedComponents=0;}

        private long Key(P p)
        {
            long x=(long)Math.Round(p.X/Quantum)&0x1FFFFF,y=(long)Math.Round(p.Y/Quantum)&0x1FFFFF,z=(long)Math.Round(p.Z/Quantum)&0x1FFFFF;
            long key=(x<<42)|(y<<21)|z;
            if(!points.ContainsKey(key))points[key]=p;
            return key;
        }
        private void Edge(P a,P b)
        {
            long ka=Key(a),kb=Key(b);if(ka==kb)return;
            var key=ka<kb?(ka,kb):(kb,ka);
            edges.TryGetValue(key,out int n);edges[key]=n+1;
        }
        public void AddFace(P a,P b,P c){Edge(a,b);Edge(b,c);Edge(c,a);}

        // A cut line the map made: both ends on the same even-metre x or z line.
        private static bool OnGrid(float u,float v)
        {
            if(Math.Abs(u-v)>0.002f) return false;
            float half=u/2f;return Math.Abs(half-(float)Math.Round(half))<0.001f;
        }

        public void Build(float minimumLength)
        {
            Segments.Clear();Components=0;DroppedComponents=0;
            var boundary=new List<(long A,long B)>();
            foreach(var pair in edges)
            {
                if(pair.Value!=1) continue;
                P a=points[pair.Key.Item1],b=points[pair.Key.Item2];
                if(OnGrid(a.X,b.X)||OnGrid(a.Z,b.Z)) continue;
                boundary.Add(pair.Key);
            }
            // Union-find over boundary vertices; keep long connected outlines.
            var parent=new Dictionary<long,long>();
            long Find(long k){while(parent[k]!=k){parent[k]=parent[parent[k]];k=parent[k];}return k;}
            foreach(var e in boundary){if(!parent.ContainsKey(e.A))parent[e.A]=e.A;if(!parent.ContainsKey(e.B))parent[e.B]=e.B;}
            foreach(var e in boundary){long ra=Find(e.A),rb=Find(e.B);if(ra!=rb)parent[ra]=rb;}
            var length=new Dictionary<long,float>();
            foreach(var e in boundary)
            {
                P a=points[e.A],b=points[e.B];long root=Find(e.A);
                length.TryGetValue(root,out float l);
                length[root]=l+(float)Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z));
            }
            foreach(var l in length.Values){if(l>=minimumLength)Components++;else DroppedComponents++;}
            foreach(var e in boundary)
                if(length[Find(e.A)]>=minimumLength) Segments.Add((points[e.A],points[e.B]));
        }
    }
}

using System;
using System.Collections.Generic;
using P=SecondChance.TerrainContours.Point;
namespace SecondChance
{
    // Only complete cell geometry is published. A frame budget cannot create a hole inside a cell.
    internal sealed class SurfaceChunkCache
    {
        internal struct Face { public P A,B,C; public Face(P a,P b,P c) { A=a;B=b;C=c; } }
        private sealed class Chunk { public int Generation; public List<Face> Faces; }
        private readonly Dictionary<(int,int),Chunk> complete=new Dictionary<(int,int),Chunk>();
        private readonly Queue<((int,int) Key,Chunk Value)> eviction=new Queue<((int,int),Chunk)>();
        private readonly Queue<(int,int)> pending=new Queue<(int,int)>();
        private readonly HashSet<(int,int)> queued=new HashSet<(int,int)>();
        private readonly SurfaceClipper clipper=new SurfaceClipper();
        private IReadOnlyList<IReadOnlyList<Face>> sources=new List<IReadOnlyList<Face>>();
        private IReadOnlyList<IReadOnlyList<Face>> activeSources;
        private List<Face> staging;
        private (int X,int Z) activeKey;
        private int generation,activeGeneration,sourceIndex,faceIndex,storedFaces;
        public int CompletedCount=>complete.Count;
        public bool HasPending=>staging!=null || pending.Count>0;
        public void Clear()
        { complete.Clear();eviction.Clear();pending.Clear();queued.Clear();staging=null;activeSources=null;sources=new List<IReadOnlyList<Face>>();generation=0;storedFaces=0; }
        public void SetSources(IReadOnlyList<IReadOnlyList<Face>> value) { sources=value;generation++; }
        public void Request(IEnumerable<(int X,int Z)> cells)
        {
            foreach(var key in cells)
                if((!complete.TryGetValue(key,out var chunk)||chunk.Generation!=generation) && queued.Add(key)) pending.Enqueue(key);
        }
        public IReadOnlyList<Face> Get((int X,int Z) key)=>complete.TryGetValue(key,out var c)?c.Faces:null;
        public bool Advance(int work)
        {
            bool changed=false;
            while(work-->0)
            {
                if(staging==null)
                {
                    if(pending.Count==0) break;
                    activeKey=pending.Dequeue();activeSources=sources;activeGeneration=generation;
                    staging=new List<Face>();sourceIndex=0;faceIndex=0;
                }
                if(sourceIndex>=activeSources.Count)
                {
                    if(complete.TryGetValue(activeKey,out var old)) storedFaces-=old.Faces.Count;
                    var chunk=new Chunk {Generation=activeGeneration,Faces=staging};
                    complete[activeKey]=chunk;storedFaces+=staging.Count;eviction.Enqueue((activeKey,chunk));
                    queued.Remove(activeKey);staging=null;activeSources=null;changed=true;
                    while((storedFaces>120000 || complete.Count>512) && eviction.Count>0)
                    {
                        var item=eviction.Dequeue();
                        if(complete.TryGetValue(item.Key,out var entry) && ReferenceEquals(entry,item.Value))
                        { storedFaces-=entry.Faces.Count;complete.Remove(item.Key); }
                    }
                    continue;
                }
                if(faceIndex>=activeSources[sourceIndex].Count) {sourceIndex++;faceIndex=0;continue;}
                Face face=activeSources[sourceIndex][faceIndex++];
                float x=activeKey.X*12f,z=activeKey.Z*12f;
                if(Math.Max(face.A.X,Math.Max(face.B.X,face.C.X))<x || Math.Min(face.A.X,Math.Min(face.B.X,face.C.X))>x+12 ||
                    Math.Max(face.A.Z,Math.Max(face.B.Z,face.C.Z))<z || Math.Min(face.A.Z,Math.Min(face.B.Z,face.C.Z))>z+12) continue;
                var polygon=clipper.Clip(face.A,face.B,face.C,x,x+12,z,z+12,-float.MaxValue,float.MaxValue);
                for(int i=1;i+1<polygon.Count;i++)
                    if(AreaSquared(polygon[0],polygon[i],polygon[i+1])>0.000001f) staging.Add(new Face(polygon[0],polygon[i],polygon[i+1]));
                // An exceptionally dense cell is deferred as a whole to validated fallback.
                if(staging.Count>24000)
                {
                    staging=complete.TryGetValue(activeKey,out var retained)?retained.Faces:new List<Face>();
                    sourceIndex=activeSources.Count;
                }
            }
            return changed;
        }
        public static float AreaSquared(P a,P b,P c)
        { float x=(b.Y-a.Y)*(c.Z-a.Z)-(b.Z-a.Z)*(c.Y-a.Y),y=(b.Z-a.Z)*(c.X-a.X)-(b.X-a.X)*(c.Z-a.Z),z=(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);return x*x+y*y+z*z; }
    }
}

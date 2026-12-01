using System;
using System.Collections.Generic;
using P=SecondChance.TerrainContours.Point;
namespace SecondChance
{
    // Only complete cell geometry is published. A frame budget cannot create a hole inside a cell.
    internal sealed class SurfaceChunkCache
    {
        internal struct Face { public P A,B,C; public Face(P a,P b,P c) { A=a;B=b;C=c; } }
        private sealed class Chunk { public int Generation; public List<Face> Faces; public bool Published; }
        private readonly Dictionary<(int,int),Chunk> complete=new Dictionary<(int,int),Chunk>();
        private readonly Queue<((int,int) Key,Chunk Value)> eviction=new Queue<((int,int),Chunk)>();
        private readonly Queue<(int,int)> pending=new Queue<(int,int)>();
        private readonly HashSet<(int,int)> queued=new HashSet<(int,int)>();
        private readonly HashSet<(int,int)> requested=new HashSet<(int,int)>(),publishedEvictions=new HashSet<(int,int)>();
        private readonly List<(int,int)> requestOrder=new List<(int,int)>();
        private readonly SurfaceClipper clipper=new SurfaceClipper();
        private IReadOnlyList<IReadOnlyList<Face>> sources=new List<IReadOnlyList<Face>>();
        private IReadOnlyList<IReadOnlyList<Face>> activeSources;
        private Dictionary<(int,int),List<Face>> index=new Dictionary<(int,int),List<Face>>(), buildingIndex;
        private List<Face> largeFaces=new List<Face>(), buildingLargeFaces;
        private int indexSource,indexFace,indexReferences;
        private List<Face> staging;
        private (int X,int Z) activeKey;
        private int generation,activeGeneration,sourceIndex,faceIndex,storedFaces;
        public int CompletedCount=>complete.Count;
        public int StoredFaces=>storedFaces;
        public int PublishedEvictions=>publishedEvictions.Count;
        public int PendingCells=>pending.Count+(staging==null?0:1);
        public bool IndexPending=>buildingIndex!=null || appending;
        public bool WaitingForPublication=>OverBudget;
        public bool HasPending=>buildingIndex!=null || appending || staging!=null || pending.Count>0;
        public void Clear()
        { appending=false;touched.Clear();complete.Clear();eviction.Clear();pending.Clear();queued.Clear();requested.Clear();requestOrder.Clear();publishedEvictions.Clear();staging=null;activeSources=null;sources=new List<IReadOnlyList<Face>>();generation=0;storedFaces=0;index.Clear();largeFaces.Clear();buildingIndex=null;buildingLargeFaces=null; }
        // Diagnostics: full index rebuilds and in-place appends.
        public int FullRebuilds,Appends;
        public void SetSources(IReadOnlyList<IReadOnlyList<Face>> value)
        {
            // v0.7.106: the scanner only appends meshes, except on eviction. Live
            // (Titanic Plains teleport) each new batch restarted the whole index
            // and re-clipped every cell, so the index stayed pending for 11s.
            bool prefix=value.Count>=sources.Count;
            for(int i=0;prefix && i<sources.Count;i++) prefix=ReferenceEquals(value[i],sources[i]);
            if(prefix && sources.Count>0)
            {
                if(buildingIndex==null && !appending){appending=true;indexSource=sources.Count;indexFace=0;touched.Clear();touchedAll=false;Appends++;}
                sources=value;
                return;
            }
            sources=value;generation++;publishedEvictions.Clear();FullRebuilds++;
            buildingIndex=new Dictionary<(int,int),List<Face>>();buildingLargeFaces=new List<Face>();
            indexSource=0;indexFace=0;indexReferences=0;appending=false;
        }
        private bool appending,touchedAll;
        private readonly HashSet<(int,int)> touched=new HashSet<(int,int)>();
        // Index construction shares the caller's frame budget. Very large faces
        // stay in a small common list so an enormous collider cannot allocate an
        // unbounded grid. Exact clipping below still preserves real openings.
        private void IndexOneFace(Face face,Dictionary<(int,int),List<Face>> target,List<Face> large,HashSet<(int,int)> changed)
        {
            int minX=(int)Math.Floor(Math.Min(face.A.X,Math.Min(face.B.X,face.C.X))/12f);
            int maxX=(int)Math.Floor(Math.Max(face.A.X,Math.Max(face.B.X,face.C.X))/12f);
            int minZ=(int)Math.Floor(Math.Min(face.A.Z,Math.Min(face.B.Z,face.C.Z))/12f);
            int maxZ=(int)Math.Floor(Math.Max(face.A.Z,Math.Max(face.B.Z,face.C.Z))/12f);
            long references=((long)maxX-minX+1)*((long)maxZ-minZ+1);
            if (references>256 || indexReferences+references>500000) {large.Add(face);if(changed!=null)touchedAll=true;return;}
            indexReferences+=(int)references;
            for(int x=minX;x<=maxX;x++) for(int z=minZ;z<=maxZ;z++)
            {
                if(!target.TryGetValue((x,z),out var bucket)) target[(x,z)]=bucket=new List<Face>();
                bucket.Add(face);
                changed?.Add((x,z));
            }
        }
        // Appended faces change only the cells they overlap: those are clipped
        // again; everything else keeps its completed geometry.
        private void FinishAppend()
        {
            appending=false;
            if(touchedAll){generation++;publishedEvictions.Clear();return;}
            foreach(var key in touched)
            {
                if(complete.TryGetValue(key,out var chunk)) chunk.Generation=-1;
                publishedEvictions.Remove(key);
                if(staging!=null && activeKey.Equals(key)) activeGeneration=-1;
                // Queue now, so no build starts before the next Request.
                if(requested.Contains(key) && queued.Add(key)) pending.Enqueue(key);
            }
            touched.Clear();
        }
        public void Request(IEnumerable<(int X,int Z)> cells)
        {
            requested.Clear();requestOrder.Clear();foreach(var key in cells)if(requested.Add(key))requestOrder.Add(key);
            publishedEvictions.RemoveWhere(key=>!requested.Contains(key));
            foreach(var key in requestOrder)
                if(!publishedEvictions.Contains(key) &&
                    (!complete.TryGetValue(key,out var chunk)||chunk.Generation!=generation) && queued.Add(key)) pending.Enqueue(key);
        }
        public IReadOnlyList<Face> Get((int X,int Z) key)=>complete.TryGetValue(key,out var c)?c.Faces:null;
        // Call only after the consumer owns a complete copy. Merely reading a
        // cell is insufficient: a cancelled display build must not lose it.
        public void Acknowledge((int X,int Z) key,IReadOnlyList<Face> faces)
        {if(complete.TryGetValue(key,out var chunk) && ReferenceEquals(chunk.Faces,faces))chunk.Published=true;}
        public bool IsPublished((int X,int Z) key,IReadOnlyList<Face> faces)=>complete.TryGetValue(key,out var c) && c.Published && ReferenceEquals(c.Faces,faces);
        public void ForgetPublication((int X,int Z) key)
        {
            publishedEvictions.Remove(key);
            if(complete.TryGetValue(key,out var chunk))chunk.Published=false;
        }
        // Relative height styling changes even when raw terrain does not.
        // Evicted source cells must be available again for that display pass.
        public void InvalidatePublications()
        {publishedEvictions.Clear();foreach(var chunk in complete.Values)chunk.Published=false;}
        private bool OverBudget=>storedFaces>240000 || complete.Count>2048;
        private bool Trim()
        {
            int remaining=eviction.Count;
            while(OverBudget && remaining-->0 && eviction.Count>0)
            {
                var item=eviction.Dequeue();
                if(!complete.TryGetValue(item.Key,out var entry) || !ReferenceEquals(entry,item.Value))continue;
                if(!entry.Published && requested.Contains(item.Key)){eviction.Enqueue(item);continue;}
                storedFaces-=entry.Faces.Count;complete.Remove(item.Key);
                if(entry.Published && entry.Generation==generation && requested.Contains(item.Key))publishedEvictions.Add(item.Key);
            }
            return !OverBudget;
        }
        public bool Advance(int work)
        {
            bool changed=false;
            while(work-->0)
            {
                // One completed cell may cross the cap. Do not produce another
                // until the renderer consumes it or it leaves the requested view.
                if(!Trim())break;
                if(buildingIndex!=null)
                {
                    if(indexSource>=sources.Count)
                    {index=buildingIndex;largeFaces=buildingLargeFaces;buildingIndex=null;buildingLargeFaces=null;continue;}
                    if(indexFace>=sources[indexSource].Count) {indexSource++;indexFace=0;continue;}
                    IndexOneFace(sources[indexSource][indexFace++],buildingIndex,buildingLargeFaces,null);continue;
                }
                if(appending)
                {
                    if(indexSource>=sources.Count){FinishAppend();continue;}
                    if(indexFace>=sources[indexSource].Count) {indexSource++;indexFace=0;continue;}
                    IndexOneFace(sources[indexSource][indexFace++],index,largeFaces,touched);continue;
                }
                if(staging==null)
                {
                    if(pending.Count==0) break;
                    activeKey=pending.Dequeue();activeGeneration=generation;
                    if(!requested.Contains(activeKey)){queued.Remove(activeKey);continue;}
                    index.TryGetValue(activeKey,out var nearby);
                    activeSources=new IReadOnlyList<Face>[] {nearby ?? (IReadOnlyList<Face>)Array.Empty<Face>(),largeFaces};
                    staging=new List<Face>();sourceIndex=0;faceIndex=0;
                }
                if(sourceIndex>=activeSources.Count)
                {
                    if(complete.TryGetValue(activeKey,out var old)) storedFaces-=old.Faces.Count;
                    var chunk=new Chunk {Generation=activeGeneration,Faces=staging};
                    complete[activeKey]=chunk;storedFaces+=staging.Count;eviction.Enqueue((activeKey,chunk));
                    queued.Remove(activeKey);staging=null;activeSources=null;changed=true;
                    // Old generation records must not keep replaced face lists alive indefinitely.
                    if(eviction.Count>complete.Count*2+64)
                    {eviction.Clear();foreach(var pair in complete) eviction.Enqueue((pair.Key,pair.Value));}
                    Trim();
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

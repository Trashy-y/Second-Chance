using System;
using System.Collections.Generic;
using UnityEngine;

namespace SecondChance
{
    // Slice readable collision geometry incrementally. No objects, materials or
    // game meshes are modified. Explored areas determine terrain fog of war.
    internal sealed class NativeTerrainContours
    {
        private struct Segment { public TerrainContours.Point A, B; public int Level; }
        private struct Feature { public Vector3 A, B; }
        private struct Face { public Vector3 A, B, C; }
        private sealed class CachedMesh
        {
            public int Id;
            public List<Segment> Segments = new List<Segment>();
            public List<Feature> Features = new List<Feature>();
            public List<SurfaceChunkCache.Face> Faces = new List<SurfaceChunkCache.Face>();
        }
        private readonly Queue<CachedMesh> cached = new Queue<CachedMesh>();
        private readonly StructureEdges structureEdges = new StructureEdges();
        private int segmentCount, featureCount, faceCount, activeId;
        private readonly List<SurfaceChunkCache.Face> activeFaces = new List<SurfaceChunkCache.Face>();
        private readonly TerrainExploration exploration=new TerrainExploration();
        private readonly SurfaceChunkCache surfaceChunks=new SurfaceChunkCache();
        private readonly List<(int X,int Z)> visibleCells=new List<(int,int)>();
        private readonly List<Face> displayCell=new List<Face>();
        private float nextSurfaceRequest;
        public int CompletedChunks=>surfaceChunks.CompletedCount;
        public int ExploredCells=>exploration.Count;
        public bool IsExplored(Vector3 p)=>exploration.Contains(Mathf.FloorToInt(p.x/12f),Mathf.FloorToInt(p.z/12f));
        private readonly SurfaceClipper surfaceClipper = new SurfaceClipper();
        private readonly Dictionary<Vector2Int,List<Face>> visibleFloors = new Dictionary<Vector2Int,List<Face>>();
        public int VisibleSurfaceCount { get; private set; }
        private readonly HashSet<int> seen = new HashSet<int>();
        private readonly Queue<MeshCollider> pending = new Queue<MeshCollider>();
        private readonly HashSet<Vector2Int> discovered = new HashSet<Vector2Int>();
        private readonly TerrainCutaway cutaway = new TerrainCutaway();
        private readonly TerrainContours slicer = new TerrainContours();
        private Vector3[] vertices;
        private int[] indices;
        private Matrix4x4 matrix;
        private int cursor;
        private float interval, nextQuery;
        public int SegmentCount => segmentCount;
        public int MeshCount => cached.Count;

        public void Clear(float step)
        {
            cached.Clear(); segmentCount=0; featureCount=0; faceCount=0; activeFaces.Clear(); visibleFloors.Clear(); VisibleSurfaceCount=0; structureEdges.Clear(); seen.Clear(); pending.Clear(); discovered.Clear();
            vertices = null; indices = null; cursor = 0; interval = step;
            cutaway.Clear(); nextQuery = 0; nextSurfaceRequest=0; exploration.Clear();surfaceChunks.Clear(); slicer.Clear(step);
        }

        public bool Update(Vector3 player, float step)
        {
            if (interval != step) Clear(step);
            if (Time.time >= nextQuery)
            {
                nextQuery = Time.time + 2f;
                foreach (Collider collider in Physics.OverlapSphere(player, 180f,
                    LayerMask.GetMask("World"), QueryTriggerInteraction.Ignore))
                {
                    MeshCollider mesh = collider as MeshCollider;
                    if (mesh && mesh.sharedMesh && mesh.sharedMesh.isReadable &&
                        seen.Add(mesh.GetInstanceID())) pending.Enqueue(mesh);
                }
            }
            bool changed = exploration.Visit(player.x,player.z);
            // Hard cap plus elapsed-time cap limits optional work per frame.
            float start = Time.realtimeSinceStartup;
            for (int budget = 0; budget < 2048; budget++)
            {
                if (indices == null)
                {
                    if (pending.Count == 0) break;
                    MeshCollider collider = pending.Dequeue();
                    if (!collider || !collider.enabled || !collider.sharedMesh) continue;
                    try
                    {
                        Mesh mesh = collider.sharedMesh;
                        vertices = mesh.vertices; indices = mesh.triangles;
                        matrix = collider.transform.localToWorldMatrix;
                        cursor = 0; activeFaces.Clear(); activeId=collider.GetInstanceID(); slicer.Clear(step); structureEdges.Clear();
                    }
                    catch (Exception) { vertices = null; indices = null; continue; }
                }
                if (cursor + 2 >= indices.Length)
                {
                    CachedMesh complete = new CachedMesh { Id=activeId };
                    slicer.VisitSegments((a,b,level) => complete.Segments.Add(new Segment { A=a, B=b, Level=level }));
                    structureEdges.Visit((a,b) => complete.Features.Add(new Feature {
                        A=new Vector3(a.X,a.Y,a.Z), B=new Vector3(b.X,b.Y,b.Z) }));
                    complete.Faces.AddRange(activeFaces); faceCount+=complete.Faces.Count;
                    cached.Enqueue(complete);
                    segmentCount+=complete.Segments.Count; featureCount+=complete.Features.Count;
                    // Eviction allows subsequent areas and revisits to be scanned;
                    // a full cache must never permanently stop the stage scanner.
                    while ((segmentCount>240000 || featureCount>32000 || faceCount>100000) && cached.Count>1)
                    {
                        CachedMesh old=cached.Dequeue(); seen.Remove(old.Id);
                        segmentCount-=old.Segments.Count; featureCount-=old.Features.Count; faceCount-=old.Faces.Count;
                    }
                    var sources=new List<IReadOnlyList<SurfaceChunkCache.Face>>();
                    foreach(var entry in cached) sources.Add(entry.Faces);
                    surfaceChunks.SetSources(sources);nextSurfaceRequest=0;
                    vertices = null; indices = null; changed = true;
                    continue;
                }
                Vector3 a0 = matrix.MultiplyPoint3x4(vertices[indices[cursor++]]);
                Vector3 b0 = matrix.MultiplyPoint3x4(vertices[indices[cursor++]]);
                Vector3 c0 = matrix.MultiplyPoint3x4(vertices[indices[cursor++]]);
                // Downward-facing undersides are hidden terrain, not extra hills.
                Vector3 normal = Vector3.Cross(b0-a0,c0-a0).normalized;
                if (normal.y >= -0.15f) slicer.AddTriangle(Point(a0), Point(b0), Point(c0));
                structureEdges.AddTriangle(Point(a0),Point(b0),Point(c0));
                if (normal.y>0.25f && activeFaces.Count<100000)
                    activeFaces.Add(new SurfaceChunkCache.Face(Point(a0),Point(b0),Point(c0)));
                if ((budget & 63) == 63 && Time.realtimeSinceStartup - start > 0.002f) break;
            }
            if(Time.time>=nextSurfaceRequest)
            {
                exploration.Visible(player.x,player.z,145f,visibleCells);
                surfaceChunks.Request(visibleCells);nextSurfaceRequest=Time.time+0.15f;
            }
            start=Time.realtimeSinceStartup;
            for(int i=0;i<32 && surfaceChunks.HasPending;i++)
            {
                changed |= surfaceChunks.Advance(64);
                if(Time.realtimeSinceStartup-start>0.002f) break;
            }
            return changed;
        }

        private static TerrainContours.Point Point(Vector3 p) => new TerrainContours.Point(p.x,p.y,p.z);
        private static Vector2Int Cell(float x,float z) => new Vector2Int(Mathf.FloorToInt(x/12f),Mathf.FloorToInt(z/12f));
        public void PrepareDiscovery(List<Vector3> samples, List<Vector3> normals)
        {
            discovered.Clear();
            foreach(var cell in exploration.Cells) discovered.Add(new Vector2Int(cell.X,cell.Z));
            cutaway.Clear();
            for (int i=0;i<samples.Count;i++)
            {
                Vector3 sample=samples[i]; Vector2Int cell=Cell(sample.x,sample.z);
                // Ray hits supply ceiling evidence, never a patchwork discovery mask.
                if (normals[i].y < 0.4f) continue;
                cutaway.Add(sample.x,sample.y,sample.z);
            }
        }
        public void AppendVisible(TerrainContours target, Vector3 player, float radius)
        {
            float radiusSquared = radius*radius;
            foreach (CachedMesh mesh in cached)
            foreach (Segment segment in mesh.Segments)
            {
                // Keep nearby traversable elevations legible. Deep void cliffs
                // and distant overhead structures stay cached for later views.
                if (segment.A.Y < player.y-24f || segment.A.Y > player.y+32f) continue;
                float dx=segment.B.X-segment.A.X, dz=segment.B.Z-segment.A.Z;
                float mx=(segment.A.X+segment.B.X)*0.5f,mz=(segment.A.Z+segment.B.Z)*0.5f;
                Vector2Int midCell=Cell(mx,mz);
                if (segment.A.Y>Ceiling(midCell,player)) continue;
                if (discovered.Contains(midCell) && discovered.Contains(Cell(segment.A.X,segment.A.Z)) &&
                    discovered.Contains(Cell(segment.B.X,segment.B.Z)))
                {
                    float px=mx-player.x,pz=mz-player.z;
                    if (px*px+pz*pz<=radiusSquared) target.AddSegment(segment.A,segment.B,segment.Level);
                    if (target.BudgetReached) return;
                    continue;
                }
                // Split only at fog boundaries. Shared endpoints remain exact,
                // so fully discovered triangles stitch across collider seams.
                int count=Mathf.Max(1,Mathf.CeilToInt(Mathf.Sqrt(dx*dx+dz*dz)/4f));
                count=Mathf.Min(count,512);
                for (int i=0;i<count;i++)
                {
                    float t0=(float)i/count,t1=(float)(i+1)/count,tm=(t0+t1)*0.5f;
                    float x=segment.A.X+dx*tm,z=segment.A.Z+dz*tm;
                    float px=x-player.x,pz=z-player.z;
                    if(px*px+pz*pz>radiusSquared || !discovered.Contains(Cell(x,z))) continue;
                    target.AddSegment(new TerrainContours.Point(segment.A.X+dx*t0,segment.A.Y,segment.A.Z+dz*t0),
                        new TerrainContours.Point(segment.A.X+dx*t1,segment.A.Y,segment.A.Z+dz*t1),segment.Level);
                    if(target.BudgetReached) return;
                }
            }
        }
        public bool HasVisibleFloor(Vector3 point)
        {
            List<Face> faces;
            if (!visibleFloors.TryGetValue(Cell(point.x,point.z),out faces)) return false;
            foreach(Face face in faces)
                if(SurfaceClipper.Covers(Point(face.A),Point(face.B),Point(face.C),Point(point))) return true;
            return false;
        }
        private float Ceiling(Vector2Int cell,Vector3 player) => cutaway.Ceiling(cell.x,cell.y,player.y);
        public void VisitVisibleSurfaces(Vector3 player,float radius,Action<Vector3,Vector3,Vector3> visitor)
        {
            visibleFloors.Clear();VisibleSurfaceCount=0;
            exploration.Visible(player.x,player.z,radius,visibleCells);
            foreach(var key in visibleCells)
            {
                var faces=surfaceChunks.Get(key);
                if(faces==null) continue; // Validated fallback remains until this whole cell is ready.
                Vector2Int cell=new Vector2Int(key.X,key.Z);
                displayCell.Clear();
                foreach(var face in faces)
                {
                    var polygon=surfaceClipper.Clip(face.A,face.B,face.C,key.X*12f,(key.X+1)*12f,
                        key.Z*12f,(key.Z+1)*12f,player.y-24f,Ceiling(cell,player));
                    for(int i=1;i+1<polygon.Count;i++)
                    {
                        var a=polygon[0];var b=polygon[i];var c=polygon[i+1];
                        if(SurfaceChunkCache.AreaSquared(a,b,c)<0.000001f) continue;
                        displayCell.Add(new Face {A=new Vector3(a.X,a.Y,a.Z),B=new Vector3(b.X,b.Y,b.Z),C=new Vector3(c.X,c.Y,c.Z)});
                    }
                }
                if(VisibleSurfaceCount+displayCell.Count>24000) continue; // Defer the whole cell.
                visibleFloors.Add(cell,new List<Face>(displayCell));
                foreach(var face in displayCell) {visitor(face.A,face.B,face.C);VisibleSurfaceCount++;}
            }
        }
        public void VisitFallback(Vector3 a,Vector3 b,Vector3 c,Vector3 player,float radius,Action<Vector3,Vector3,Vector3> visitor)
        {
            int minX=Mathf.FloorToInt(Mathf.Min(a.x,Mathf.Min(b.x,c.x))/12f),maxX=Mathf.FloorToInt(Mathf.Max(a.x,Mathf.Max(b.x,c.x))/12f);
            int minZ=Mathf.FloorToInt(Mathf.Min(a.z,Mathf.Min(b.z,c.z))/12f),maxZ=Mathf.FloorToInt(Mathf.Max(a.z,Mathf.Max(b.z,c.z))/12f);
            for(int x=minX;x<=maxX;x++) for(int z=minZ;z<=maxZ;z++)
            {
                var cell=new Vector2Int(x,z);
                float dx=(x+0.5f)*12f-player.x,dz=(z+0.5f)*12f-player.z;
                if(!discovered.Contains(cell)||dx*dx+dz*dz>radius*radius) continue;
                var polygon=surfaceClipper.Clip(Point(a),Point(b),Point(c),x*12f,(x+1)*12f,z*12f,(z+1)*12f,player.y-24f,Ceiling(cell,player));
                for(int i=1;i+1<polygon.Count;i++)
                {
                    var p=polygon[0];var q=polygon[i];var r=polygon[i+1];
                    if(SurfaceChunkCache.AreaSquared(p,q,r)>0.000001f)
                        visitor(new Vector3(p.X,p.Y,p.Z),new Vector3(q.X,q.Y,q.Z),new Vector3(r.X,r.Y,r.Z));
                }
            }
        }
        public void VisitVisibleStructures(Vector3 player, float radius, Action<Vector3,Vector3> visitor)
        {
            int budget=180;
            float radiusSq=radius*radius;
            foreach (CachedMesh mesh in cached)
            foreach (Feature edge in mesh.Features)
            {
                Vector3 middle=(edge.A+edge.B)*0.5f;
                if (middle.y<player.y-28f || middle.y>player.y+36f) continue;
                Vector3 delta=edge.B-edge.A;
                if (delta.sqrMagnitude < 36f) continue;
                int steps=Mathf.Clamp(Mathf.CeilToInt(delta.magnitude/4f),1,512);
                for (int i=0;i<steps;i++)
                {
                    float t0=(float)i/steps,t1=(float)(i+1)/steps;
                    Vector3 mid=edge.A+delta*((t0+t1)*0.5f);
                    float dx=mid.x-player.x,dz=mid.z-player.z;
                    if(dx*dx+dz*dz>radiusSq || !discovered.Contains(Cell(mid.x,mid.z))) continue;
                    Vector3 a=edge.A+delta*t0,b=edge.A+delta*t1;
                    float low=player.y-24f,high=Ceiling(Cell(mid.x,mid.z),player);
                    if(Mathf.Max(a.y,b.y)<low || Mathf.Min(a.y,b.y)>high) continue;
                    if(Mathf.Abs(b.y-a.y)>0.0001f)
                    {
                        float start=Mathf.Clamp01((low-a.y)/(b.y-a.y)),end=Mathf.Clamp01((high-a.y)/(b.y-a.y));
                        if(b.y<a.y) {float swap=start;start=end;end=swap;}
                        Vector3 origin=a,span=b-a;a=origin+span*start;b=origin+span*end;
                    }
                    visitor(a,b);
                    if (--budget<=0) return;
                }
            }
        }
    }
}

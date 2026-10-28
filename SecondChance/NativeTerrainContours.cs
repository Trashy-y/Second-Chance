using System;
using System.Collections.Generic;
using UnityEngine;

namespace SecondChance
{
    // Slice readable collision geometry incrementally. No objects, materials or
    // game meshes are modified. Raycast discoveries still determine fog of war.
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
            public List<Face> Faces = new List<Face>();
        }
        private readonly Queue<CachedMesh> cached = new Queue<CachedMesh>();
        private readonly StructureEdges structureEdges = new StructureEdges();
        private int segmentCount, featureCount, faceCount, activeId;
        private readonly List<Face> activeFaces = new List<Face>();
        private readonly SurfaceClipper surfaceClipper = new SurfaceClipper();
        private readonly Dictionary<Vector2Int,List<Face>> visibleFloors = new Dictionary<Vector2Int,List<Face>>();
        public int VisibleSurfaceCount { get; private set; }
        private readonly HashSet<int> seen = new HashSet<int>();
        private readonly Queue<MeshCollider> pending = new Queue<MeshCollider>();
        private readonly HashSet<Vector2Int> discovered = new HashSet<Vector2Int>();
        private readonly Dictionary<Vector2Int, float> lowerFloors = new Dictionary<Vector2Int, float>();
        private readonly Dictionary<Vector2Int, float> upperFloors = new Dictionary<Vector2Int, float>();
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
            nextQuery = 0; slicer.Clear(step);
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
            bool changed = false;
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
                    activeFaces.Add(new Face { A=a0, B=b0, C=c0 });
                if ((budget & 63) == 63 && Time.realtimeSinceStartup - start > 0.002f) break;
            }
            return changed;
        }

        private static TerrainContours.Point Point(Vector3 p) => new TerrainContours.Point(p.x,p.y,p.z);
        private static Vector2Int Cell(float x,float z) => new Vector2Int(Mathf.FloorToInt(x/12f),Mathf.FloorToInt(z/12f));
        public void PrepareDiscovery(List<Vector3> samples, List<Vector3> normals)
        {
            discovered.Clear();
            lowerFloors.Clear(); upperFloors.Clear();
            for (int i=0;i<samples.Count;i++)
            {
                Vector3 sample=samples[i]; Vector2Int cell=Cell(sample.x,sample.z);
                discovered.Add(cell);
                if (normals[i].y < 0.4f) continue;
                float low,high;
                if (!lowerFloors.TryGetValue(cell,out low) || sample.y<low) lowerFloors[cell]=sample.y;
                if (!upperFloors.TryGetValue(cell,out high) || sample.y>high) upperFloors[cell]=sample.y;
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
                float low,high;
                // A confirmed second floor above the survivor is a ceiling.
                // Keep its geometry cached so climbing onto it restores it.
                if (segment.A.Y>player.y+8f && lowerFloors.TryGetValue(midCell,out low) &&
                    upperFloors.TryGetValue(midCell,out high) && high-low>12f &&
                    player.y<high-5f && segment.A.Y>low+8f) continue;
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
        public void VisitVisibleSurfaces(Vector3 player,float radius,Action<Vector3,Vector3,Vector3> visitor)
        {
            visibleFloors.Clear(); VisibleSurfaceCount=0;
            int cellBudget=24000;
            float radiusSq=radius*radius;
            foreach(CachedMesh mesh in cached)
            foreach(Face face in mesh.Faces)
            {
                float minX=Mathf.Max(Mathf.Min(face.A.x,Mathf.Min(face.B.x,face.C.x)),player.x-radius);
                float maxX=Mathf.Min(Mathf.Max(face.A.x,Mathf.Max(face.B.x,face.C.x)),player.x+radius);
                float minZ=Mathf.Max(Mathf.Min(face.A.z,Mathf.Min(face.B.z,face.C.z)),player.z-radius);
                float maxZ=Mathf.Min(Mathf.Max(face.A.z,Mathf.Max(face.B.z,face.C.z)),player.z+radius);
                if(minX>maxX || minZ>maxZ || Mathf.Max(face.A.y,Mathf.Max(face.B.y,face.C.y))<player.y-24f ||
                    Mathf.Min(face.A.y,Mathf.Min(face.B.y,face.C.y))>player.y+32f) continue;
                for(int x=Mathf.FloorToInt(minX/12f);x<=Mathf.FloorToInt(maxX/12f);x++)
                for(int z=Mathf.FloorToInt(minZ/12f);z<=Mathf.FloorToInt(maxZ/12f);z++)
                {
                    // Bound boundary clipping even for extremely large shipped triangles.
                    if(--cellBudget<0 || VisibleSurfaceCount>=24000) return;
                    Vector2Int cell=new Vector2Int(x,z);
                    float dx=(x+0.5f)*12f-player.x,dz=(z+0.5f)*12f-player.z;
                    if(dx*dx+dz*dz>radiusSq || !discovered.Contains(cell)) continue;
                    float low,high;
                    float top=player.y+32f;
                    if(lowerFloors.TryGetValue(cell,out low) && upperFloors.TryGetValue(cell,out high) &&
                        high-low>12f && player.y<high-5f) top=Mathf.Min(top,low+8f);
                    var polygon=surfaceClipper.Clip(Point(face.A),Point(face.B),Point(face.C),
                        Mathf.Max(x*12f,player.x-radius),Mathf.Min((x+1)*12f,player.x+radius),
                        Mathf.Max(z*12f,player.z-radius),Mathf.Min((z+1)*12f,player.z+radius),player.y-24f,top);
                    if(polygon.Count<3) continue;
                    List<Face> bucket;
                    if(!visibleFloors.TryGetValue(cell,out bucket)) { bucket=new List<Face>(); visibleFloors.Add(cell,bucket); }
                    for(int i=1;i+1<polygon.Count;i++)
                    {
                        var a=polygon[0]; var b=polygon[i]; var c=polygon[i+1];
                        Vector3 av=new Vector3(a.X,a.Y,a.Z),bv=new Vector3(b.X,b.Y,b.Z),cv=new Vector3(c.X,c.Y,c.Z);
                        if(Vector3.Cross(bv-av,cv-av).sqrMagnitude<0.000001f) continue;
                        visitor(av,bv,cv); bucket.Add(new Face { A=av,B=bv,C=cv }); VisibleSurfaceCount++;
                    }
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
                if (Mathf.Abs(middle.y-player.y)>72f) continue;
                Vector3 delta=edge.B-edge.A;
                if (delta.sqrMagnitude < 36f) continue;
                int steps=Mathf.Clamp(Mathf.CeilToInt(delta.magnitude/4f),1,512);
                for (int i=0;i<steps;i++)
                {
                    float t0=(float)i/steps,t1=(float)(i+1)/steps;
                    Vector3 mid=edge.A+delta*((t0+t1)*0.5f);
                    float dx=mid.x-player.x,dz=mid.z-player.z;
                    if(dx*dx+dz*dz>radiusSq || !discovered.Contains(Cell(mid.x,mid.z))) continue;
                    visitor(edge.A+delta*t0,edge.A+delta*t1);
                    if (--budget<=0) return;
                }
            }
        }
    }
}

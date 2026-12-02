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
        internal struct Face { public Vector3 A, B, C; }
        private sealed class CachedMesh
        {
            public int Id;
            public Bounds Bounds;
            public SourceDiagnostic Diagnostic;
            public List<Segment> Segments = new List<Segment>();
            public List<Feature> Features = new List<Feature>();
            public List<SurfaceChunkCache.Face> Faces = new List<SurfaceChunkCache.Face>();
        }
        private readonly List<CachedMesh> cached = new List<CachedMesh>();
        private readonly HashSet<int> deferred = new HashSet<int>();
        private Vector3 queryOrigin;
        private Bounds activeBounds;
        private readonly StructureEdges structureEdges = new StructureEdges();
        private int segmentCount, featureCount, faceCount, activeId;
        [Serializable]
        internal sealed class SourceDiagnostic
        {
            public int id, triangles, floors, downward, skippedEdgeFaces;
            public string name;
            public float determinant;
        }
        private SourceDiagnostic activeDiagnostic;
        public int SourceFaces=>faceCount;
        public int Evictions {get;private set;}
        public int PendingMeshes=>pending.Count+(indices==null?0:1);
        public SourceDiagnostic[] Diagnostics()
        {
            var result=new List<SourceDiagnostic>();
            foreach(var mesh in cached) result.Add(mesh.Diagnostic);
            return result.ToArray();
        }
        private readonly List<SurfaceChunkCache.Face> activeFaces = new List<SurfaceChunkCache.Face>();
        private readonly TerrainExploration exploration=new TerrainExploration();
        private readonly RadarDiscovery radarDiscovery=new RadarDiscovery();
        private readonly List<(int X,int Z)> radarCandidates=new List<(int,int)>();
        private bool sweepDiscoveryEnabled;
        private float nextRadarDiscovery;
        private readonly SurfaceChunkCache surfaceChunks=new SurfaceChunkCache();
        private readonly List<(int X,int Z)> visibleCells=new List<(int,int)>();
        private readonly List<Face> displayCell=new List<Face>();
        private readonly ElevationContext elevationContext=new ElevationContext();
        private float nextSurfaceRequest;
        private float publicationHeight;
        private bool hasPublicationHeight;
        private bool sourcesDirty;
        public int CompletedChunks=>surfaceChunks.CompletedCount;
        public int CachedSurfaceFaces=>surfaceChunks.StoredFaces;
        public int PublishedSurfaceEvictions=>surfaceChunks.PublishedEvictions;
        public int PendingSurfaceCells=>surfaceChunks.PendingCells;
        public bool SurfaceIndexPending=>surfaceChunks.IndexPending;
        public string SurfaceIndexStats=>surfaceChunks.FullRebuilds+" rebuilds "+surfaceChunks.Appends+" appends";
        public bool SurfaceCacheWaiting=>surfaceChunks.WaitingForPublication;
        public int ExploredCells=>exploration.Count;
        private bool Known(int x,int z)=>sweepDiscoveryEnabled?radarDiscovery.Contains(x,z):exploration.Contains(x,z);
        public bool IsExplored(Vector3 p)=>Known(Mathf.FloorToInt(p.x/12f),Mathf.FloorToInt(p.z/12f));
        public int RadarRevealedCells=>radarDiscovery.Count;
        // A long jump queries the new spot's colliders now, not up to 2s later.
        public void QueryNow(){nextQuery=0;}
        public void PauseDiscovery(){radarDiscovery.Pause();nextRadarDiscovery=0;}
        private void VisibleCells(Vector3 player,float radius)
        {exploration.Visible(player.x,player.z,radius,visibleCells);if(sweepDiscoveryEnabled)visibleCells.RemoveAll(c=>!Known(c.X,c.Z));}
        private readonly Dictionary<Vector2Int,List<Face>> visibleFloors = new Dictionary<Vector2Int,List<Face>>();
        public int VisibleSurfaceCount { get; private set; }
        private readonly HashSet<int> seen = new HashSet<int>();
        private readonly Queue<MeshCollider> pending = new Queue<MeshCollider>();
        private readonly HashSet<Vector2Int> discovered = new HashSet<Vector2Int>();
        private readonly Dictionary<Vector2Int,float> ceilingCache=new Dictionary<Vector2Int,float>();
        private readonly TerrainCutaway cutaway = new TerrainCutaway {AllElevations=true};
        private readonly TerrainContours slicer = new TerrainContours();
        private List<Vector3> vertices;
        private List<int> indices;
        private readonly List<Vector3> vertexBuffer=new List<Vector3>();
        private readonly List<int> indexBuffer=new List<int>(),submeshBuffer=new List<int>();
        private readonly System.Diagnostics.Stopwatch scanWatch=new System.Diagnostics.Stopwatch();
        // Set by the plugin while the map catches up after a stage load or teleport.
        public bool CatchUp;
        private Matrix4x4 matrix;
        private int cursor;
        private float interval, nextQuery;
        public int SegmentCount => segmentCount;
        public int MeshCount => cached.Count;

        public void Clear(float step)
        {
            cached.Clear(); deferred.Clear(); queryOrigin=Vector3.zero; segmentCount=0; featureCount=0; faceCount=0; Evictions=0; activeFaces.Clear(); visibleFloors.Clear(); VisibleSurfaceCount=0; structureEdges.Clear(); seen.Clear(); pending.Clear(); discovered.Clear();
            vertices = null; indices = null; cursor = 0; interval = step;
            radarDiscovery.Clear();radarCandidates.Clear();sweepDiscoveryEnabled=false;nextRadarDiscovery=0;
            ceilingCache.Clear();cutaway.Clear(); nextQuery = 0; nextSurfaceRequest=0; hasPublicationHeight=false;sourcesDirty=false; exploration.Clear();surfaceChunks.Clear(); slicer.Clear(step);
        }

        public bool Update(Vector3 player, float step, float revealRadius, float viewRadius,RadarRevealProjection? radar=null)
        {
            if (interval != step) Clear(step);
            if (Time.time >= nextQuery)
            {
                nextQuery = Time.time + 2f;
                // Reconsider budget-rejected sources after meaningful travel,
                // never repeatedly rescan the same over-capacity stationary set.
                if ((player-queryOrigin).sqrMagnitude>=48f*48f)
                { deferred.Clear(); queryOrigin=player; }
                // Query the horizontal map footprint through the stage's height;
                // a sphere can miss the lower landing when standing on a cliff.
                float queryRadius=Mathf.Max(180f,viewRadius+24f);
                foreach (Collider collider in Physics.OverlapBox(player,
                    new Vector3(queryRadius,10000f,queryRadius),Quaternion.identity,
                    LayerMask.GetMask("World"), QueryTriggerInteraction.Ignore))
                {
                    MeshCollider mesh = collider as MeshCollider;
                    if (mesh && mesh.sharedMesh && mesh.sharedMesh.isReadable &&
                        !deferred.Contains(mesh.GetInstanceID()) && seen.Add(mesh.GetInstanceID())) pending.Enqueue(mesh);
                }
            }
            exploration.RevealRadius=revealRadius;
            bool changed = exploration.Visit(player.x,player.z);
            sweepDiscoveryEnabled=radar.HasValue;
            if(radar.HasValue && Time.time>=nextRadarDiscovery)
            {
                exploration.Visible(player.x,player.z,revealRadius,radarCandidates,false);
                changed|=radarDiscovery.Reveal(radarCandidates,player.x,player.z,radar.Value);
                nextRadarDiscovery=Time.time+0.1f;
            }
            // Hard cap plus elapsed-time cap limits optional work per frame.
            // v0.7.104: the v0.7.103 catch-up scan (32768 / 4ms) dropped Siren's
            // Call to 4 fps and no map built in 45s; back to 2048 / 2ms. The time
            // check now also covers mesh loads, which skipped the old check.
            scanWatch.Restart();
            // v0.7.110: a milder catch-up (8192 / 4ms) now that every mesh load
            // is timed; Siren's Call spent its first 3s on this scan.
            int scanCap = CatchUp ? 8192 : 2048; double scanMs = CatchUp ? 4.0 : 2.0;
            for (int budget = 0; budget < scanCap; budget++)
            {
                if (indices == null)
                {
                    if (budget > 0 && scanWatch.Elapsed.TotalMilliseconds > scanMs) break;
                    if (pending.Count == 0) break;
                    MeshCollider collider = pending.Dequeue();
                    if (!collider || !collider.enabled || !collider.sharedMesh) continue;
                    try
                    {
                        Mesh mesh = collider.sharedMesh;
                        // Reused buffers (v0.7.103): mesh.vertices/.triangles made
                        // fresh arrays per collider, feeding the GC.
                        mesh.GetVertices(vertexBuffer); indexBuffer.Clear();
                        for (int s = 0; s < mesh.subMeshCount; s++) { mesh.GetTriangles(submeshBuffer, s); indexBuffer.AddRange(submeshBuffer); }
                        vertices = vertexBuffer; indices = indexBuffer;
                        matrix = collider.transform.localToWorldMatrix;
                        activeBounds=collider.bounds;
                        activeDiagnostic=new SourceDiagnostic {id=collider.GetInstanceID(),name=collider.name+"/"+mesh.name,determinant=matrix.determinant};
                        cursor = 0; activeFaces.Clear(); activeId=collider.GetInstanceID(); slicer.Clear(step); structureEdges.Clear();
                    }
                    catch (Exception) { vertices = null; indices = null; continue; }
                }
                if (cursor + 2 >= indices.Count)
                {
                    CachedMesh complete = new CachedMesh { Id=activeId,Bounds=activeBounds,Diagnostic=activeDiagnostic };
                    slicer.VisitSegments((a,b,level) => complete.Segments.Add(new Segment { A=a, B=b, Level=level }));
                    structureEdges.Visit((a,b) => complete.Features.Add(new Feature {
                        A=new Vector3(a.X,a.Y,a.Z), B=new Vector3(b.X,b.Y,b.Z) }));
                    complete.Faces.AddRange(activeFaces); faceCount+=complete.Faces.Count;
                    cached.Add(complete);
                    segmentCount+=complete.Segments.Count; featureCount+=complete.Features.Count;
                    // Eviction allows subsequent areas and revisits to be scanned;
                    // a full cache must never permanently stop the stage scanner.
                    // The central Abyssal footprint exceeds 100k upward faces.
                    // That former limit evicted and immediately rescanned floors
                    // hundreds of times. 200k keeps that measured working set,
                    // while remaining bounded (about 7.2 MB of source vertices).
                    while ((segmentCount>240000 || featureCount>32000 || faceCount>200000) && cached.Count>1)
                    {
                        int farthest=0; float distance=-1f;
                        for(int i=0;i<cached.Count;i++)
                        {
                            Bounds bounds=cached[i].Bounds;
                            float dx=Mathf.Max(0f,Mathf.Max(bounds.min.x-player.x,player.x-bounds.max.x));
                            float dz=Mathf.Max(0f,Mathf.Max(bounds.min.z-player.z,player.z-bounds.max.z));
                            float score=dx*dx+dz*dz;
                            if(score>=distance) {distance=score;farthest=i;}
                        }
                        CachedMesh old=cached[farthest]; cached.RemoveAt(farthest);
                        seen.Remove(old.Id); deferred.Add(old.Id);
                        Evictions++;
                        segmentCount-=old.Segments.Count; featureCount-=old.Features.Count; faceCount-=old.Faces.Count;
                    }
                    sourcesDirty=true;
                    vertices = null; indices = null; changed = true;
                    continue;
                }
                Vector3 a0 = matrix.MultiplyPoint3x4(vertices[indices[cursor++]]);
                Vector3 b0 = matrix.MultiplyPoint3x4(vertices[indices[cursor++]]);
                Vector3 c0 = matrix.MultiplyPoint3x4(vertices[indices[cursor++]]);
                // Downward-facing undersides are hidden terrain, not extra hills.
                Vector3 normal = Vector3.Cross(b0-a0,c0-a0).normalized;
                activeDiagnostic.triangles++;
                if(normal.y>0.01f) activeDiagnostic.floors++;
                else if(normal.y< -0.01f) activeDiagnostic.downward++;
                if (normal.y >= 0.35f) slicer.AddTriangle(Point(a0), Point(b0), Point(c0));
                // Only upward surfaces contribute floor boundaries. Processing
                // underside and vertical triangles wastes weld/edge budget and
                // adds interior wall seams; every upward floor stays intact.
                if(normal.y>0.01f) structureEdges.AddTriangle(Point(a0),Point(b0),Point(c0));
                else activeDiagnostic.skippedEdgeFaces++;
                if (normal.y>0.01f && activeFaces.Count<100000)
                    activeFaces.Add(new SurfaceChunkCache.Face(Point(a0),Point(b0),Point(c0)));
                if ((budget & 63) == 63 && scanWatch.Elapsed.TotalMilliseconds > scanMs) break;
            }
            // Publish a completed scan batch. Restarting the spatial index for
            // every small collider can starve all floor cells during rescans.
            if(sourcesDirty && pending.Count==0 && indices==null)
            {
                var sources=new List<IReadOnlyList<SurfaceChunkCache.Face>>();
                foreach(var entry in cached) sources.Add(entry.Faces);
                surfaceChunks.SetSources(sources);nextSurfaceRequest=0;sourcesDirty=false;
            }
            if(Time.time>=nextSurfaceRequest)
            {
                VisibleCells(player,viewRadius);
                surfaceChunks.Request(visibleCells);nextSurfaceRequest=Time.time+0.15f;
            }
            scanWatch.Restart();
            const double chunkMs = 2.0;
            // v0.7.109: up to 128 x 64 units, still capped at 2ms (checked after
            // every 64): the index build sat at 2048 faces per frame (~1.7s on
            // Siren's Call) while most of the 2ms was unused.
            for(int i=0;i<128 && surfaceChunks.HasPending;i++)
            {
                changed |= surfaceChunks.Advance(64);
                if(surfaceChunks.WaitingForPublication || scanWatch.Elapsed.TotalMilliseconds>chunkMs) break;
            }
            return changed;
        }

        private static TerrainContours.Point Point(Vector3 p) => new TerrainContours.Point(p.x,p.y,p.z);
        private static Vector2Int Cell(float x,float z) => new Vector2Int(Mathf.FloorToInt(x/12f),Mathf.FloorToInt(z/12f));
        public void PrepareDiscovery(List<Vector3> samples, List<Vector3> normals){foreach(int step in PrepareDiscoverySteps(samples,normals)){}}
        // Staged (v0.7.78): every map build re-adds every scan sample, which
        // shared one 15ms live slice with the first grid step. The sets are
        // only read by the build that follows, never between its slices.
        public IEnumerable<int> PrepareDiscoverySteps(List<Vector3> samples, List<Vector3> normals)
        {
            // Not staged: exploration grows from player movement between frames,
            // and a HashSet enumerator would throw if it changed mid-walk.
            discovered.Clear();
            foreach(var cell in exploration.Cells)if(Known(cell.X,cell.Z))discovered.Add(new Vector2Int(cell.X,cell.Z));
            // Split from the samples below (live v0.7.82: one 16-17ms step ran
            // this, the walkable layers and the first grid publish together).
            yield return 0;
            ceilingCache.Clear();cutaway.Clear();
            for (int i=0;i<samples.Count;i++)
            {
                if((i & 2047)==2047) yield return 0;
                Vector3 sample=samples[i];
                // Ray hits supply ceiling evidence, never a patchwork discovery mask.
                if (normals[i].y < 0.4f) continue;
                cutaway.Add(sample.x,sample.y,sample.z);
            }
        }
        public IEnumerable<int> BuildVisibleContours(TerrainContours target, Vector3 player, float radius)
        {
            float radiusSquared = radius*radius;
            int work=0;
            foreach (CachedMesh mesh in cached)
            foreach (Segment segment in mesh.Segments)
            {
                if ((work++ & 63)==0) yield return 0;
                // Keep nearby traversable elevations legible. Deep void cliffs
                // and distant overhead structures stay cached for later views.
                float dx=segment.B.X-segment.A.X, dz=segment.B.Z-segment.A.Z;
                float mx=(segment.A.X+segment.B.X)*0.5f,mz=(segment.A.Z+segment.B.Z)*0.5f;
                Vector2Int midCell=Cell(mx,mz);
                if (segment.A.Y>Ceiling(midCell,player)) continue;
                if (discovered.Contains(midCell) && discovered.Contains(Cell(segment.A.X,segment.A.Z)) &&
                    discovered.Contains(Cell(segment.B.X,segment.B.Z)))
                {
                    float px=mx-player.x,pz=mz-player.z;
                    if (px*px+pz*pz<=radiusSquared) target.AddSegment(segment.A,segment.B,segment.Level);
                    if (target.BudgetReached) yield break;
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
                    if(target.BudgetReached) yield break;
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
        // Feed the published (post-cut) floor faces near the player to an outline.
        public IEnumerable<int> BuildFloorOutline(FloorOutline outline,Vector3 player,float radius,float minimumLength)
        {
            outline.Clear();int work=0;
            foreach(var pair in visibleFloors)
            {
                float dx=(pair.Key.x+0.5f)*12f-player.x,dz=(pair.Key.y+0.5f)*12f-player.z;
                if(dx*dx+dz*dz>(radius+9f)*(radius+9f)) continue;
                foreach(var f in pair.Value)
                {
                    if((work++ & 511)==0) yield return 0;
                    outline.AddFace(Point(f.A),Point(f.B),Point(f.C));
                }
            }
            yield return 0;
            outline.Build(minimumLength);
        }
        // Diagnostics: every floor height in this column as scanned (before the
        // roof cut) and as published to the map (after it).
        public void ProbeColumn(float x,float z,float playerY,List<float> scanned,List<float> published,
            out float cellCeiling,out float columnCeiling)
        {
            var cell=Cell(x,z);
            var faces=surfaceChunks.Get((cell.x,cell.y));
            if(faces!=null) foreach(var f in faces)
                if(SurfaceClipper.HeightAt(f.A,f.B,f.C,x,z,out float y)) scanned.Add(y);
            if(visibleFloors.TryGetValue(cell,out var shown)) foreach(var f in shown)
                if(SurfaceClipper.HeightAt(Point(f.A),Point(f.B),Point(f.C),x,z,out float y)) published.Add(y);
            cellCeiling=cutaway.Ceiling(cell.x,cell.y,playerY);
            columnCeiling=cutaway.CeilingAt(x,z,playerY);
        }
        private float Ceiling(Vector2Int cell,Vector3 player)
        {
            // (v0.7.64 skipped this cut in Grid style: it did not cause the edge
            // steps and doubled the published cells, so it was restored.)
            if(!ceilingCache.TryGetValue(cell,out float height))
                ceilingCache[cell]=height=cutaway.Ceiling(cell.x,cell.y,player.y);
            return height;
        }
        public IEnumerable<int> BuildVisibleSurfaces(Vector3 player,float radius,Action<int,int,IReadOnlyList<Face>> visitor)
        {
            if(!hasPublicationHeight || Mathf.Abs(player.y-publicationHeight)>=2f)
            {
                // Grid style keeps cells whose clip does not depend on height.
                if(!RetainUnchanged) surfaceChunks.InvalidatePublications();
                publicationHeight=player.y;hasPublicationHeight=true;
                nextSurfaceRequest=0;
            }
            // Match the renderer's cell-by-cell publication. Clearing here made
            // diagnostics report holes while the old complete GPU cells were
            // still correctly displayed during a staged rebuild.
            // Reused scratch sets (v0.7.86: fewer per-build allocations, as the
            // live GC pause kept landing in this phase).
            var publishedCells=publishedCellsBuf;publishedCells.Clear();
            Action<TerrainContours.Point,TerrainContours.Point,TerrainContours.Point> append=(a,b,c)=>
                displayCell.Add(new Face {A=new Vector3(a.X,a.Y,a.Z),B=new Vector3(b.X,b.Y,b.Z),C=new Vector3(c.X,c.Y,c.Z)});
            Action<TerrainContours.Point,TerrainContours.Point,TerrainContours.Point> collect=(a,b,c)=>
                elevationContext.Visit(a,b,c,player.y,append);
            VisibleCells(player,radius);
            yield return 0;
            RetainedPublications=0;
            foreach(var key in visibleCells)
            {
                Vector2Int cell=new Vector2Int(key.X,key.Z);
                publishedCells.Add(cell);
                var faces=surfaceChunks.Get(key);
                if(faces==null) {visitor(key.X,key.Z,null);if((++RetainedPublications&31)==0)yield return 0;continue;} // Retain previous complete display cell.
                // Grid style (v0.7.62): same source faces, published with no roof
                // cut before and none now, so the clip is identical. Live: every
                // build re-clipped all ~460 cells (127ms while walking).
                float ceiling=Ceiling(cell,player);
                if(RetainUnchanged && ceiling==float.MaxValue && surfaceChunks.IsPublished(key,faces) && visibleFloors.ContainsKey(cell) &&
                    (HasConsumerCell==null || HasConsumerCell(key.X,key.Z)) &&
                    publishedCeiling.TryGetValue(cell,out float was) && was==float.MaxValue)
                {visitor(key.X,key.Z,null);if((++RetainedPublications&31)==0)yield return 0;continue;}
                yield return 0;
                displayCell.Clear();
                int work=0;
                foreach(var face in faces)
                {
                    if ((work++ & 31)==0) yield return 0;
                    cutaway.VisitClipped(face.A,face.B,face.C,key.X,key.Z,player.y,Ceiling(cell,player),collect);
                }
                if(visibleFloors.TryGetValue(cell,out var previous)) VisibleSurfaceCount-=previous.Count;
                // The stored list is never changed after this (only replaced), so
                // the visitor may keep it instead of copying it.
                var stored=new List<Face>(displayCell);
                visibleFloors[cell]=stored;
                visitor(key.X,key.Z,stored);VisibleSurfaceCount+=stored.Count;
                surfaceChunks.Acknowledge(key,faces);publishedCeiling[cell]=ceiling;
            }
            var removedCells=removedCellsBuf;removedCells.Clear();
            foreach(var pair in visibleFloors) if(!publishedCells.Contains(pair.Key)) removedCells.Add(pair.Key);
            foreach(var cell in removedCells) {VisibleSurfaceCount-=visibleFloors[cell].Count;visibleFloors.Remove(cell);publishedCeiling.Remove(cell);surfaceChunks.ForgetPublication((cell.x,cell.y));}
        }
        // Colliders or surface cells still loading (v0.7.126).
        public bool ScanPending=>PendingMeshes>0||surfaceChunks.IndexPending||surfaceChunks.PendingCells>0;
        // Publish this cell again at the next build, even if its faces did not change.
        public void Republish(int x,int z)=>surfaceChunks.ForgetPublication((x,z));
        // Diagnostics for the map cache (v0.7.125): a cell's unclipped source
        // faces (count, order-independent hash) and the roof ceiling it was
        // last published with (NaN = not published).
        public bool CellSource(int x,int z,out int count,out ulong hash,out float ceiling)
        {
            ceiling=publishedCeiling.TryGetValue(new Vector2Int(x,z),out float c)?c:float.NaN;
            count=0;hash=0;
            var faces=surfaceChunks.Get((x,z));
            if(faces==null) return false;
            unchecked
            {
                foreach(var f in faces)
                {
                    ulong h=14695981039346656037UL;
                    h=(h^(uint)f.A.X.GetHashCode())*1099511628211UL;h=(h^(uint)f.A.Y.GetHashCode())*1099511628211UL;h=(h^(uint)f.A.Z.GetHashCode())*1099511628211UL;
                    h=(h^(uint)f.B.X.GetHashCode())*1099511628211UL;h=(h^(uint)f.B.Y.GetHashCode())*1099511628211UL;h=(h^(uint)f.B.Z.GetHashCode())*1099511628211UL;
                    h=(h^(uint)f.C.X.GetHashCode())*1099511628211UL;h=(h^(uint)f.C.Y.GetHashCode())*1099511628211UL;h=(h^(uint)f.C.Z.GetHashCode())*1099511628211UL;
                    h^=h>>30;h*=0xBF58476D1CE4E5B9UL;h^=h>>27;h*=0x94D049BB133111EBUL;h^=h>>31;
                    hash+=h;count++;
                }
            }
            return true;
        }
        // Set by the plugin in Grid style: FloorGrid hides roofs itself and keeps
        // retained cells, so unchanged publications need not be re-clipped.
        public bool RetainUnchanged;
        private readonly HashSet<Vector2Int> publishedCellsBuf=new HashSet<Vector2Int>();
        private readonly List<Vector2Int> removedCellsBuf=new List<Vector2Int>();
        // The consumer still holds this cell (a style switch or a cleared grid
        // must get every cell published again).
        public Func<int,int,bool> HasConsumerCell;
        public int RetainedPublications;
        private readonly Dictionary<Vector2Int,float> publishedCeiling=new Dictionary<Vector2Int,float>();
        // Diagnostics, reset by the caller per build: fallback patch/cell visits.
        public int FallbackCellsSkipped, FallbackCellsDrawn;
        public void VisitFallback(Vector3 a,Vector3 b,Vector3 c,Vector3 player,float radius,Action<Vector3,Vector3,Vector3> visitor)
        {
            int minX=Mathf.FloorToInt(Mathf.Min(a.x,Mathf.Min(b.x,c.x))/12f),maxX=Mathf.FloorToInt(Mathf.Max(a.x,Mathf.Max(b.x,c.x))/12f);
            int minZ=Mathf.FloorToInt(Mathf.Min(a.z,Mathf.Min(b.z,c.z))/12f),maxZ=Mathf.FloorToInt(Mathf.Max(a.z,Mathf.Max(b.z,c.z))/12f);
            for(int x=minX;x<=maxX;x++) for(int z=minZ;z<=maxZ;z++)
            {
                var cell=new Vector2Int(x,z);
                float dx=(x+0.5f)*12f-player.x,dz=(z+0.5f)*12f-player.z;
                if(!discovered.Contains(cell)||dx*dx+dz*dz>radius*radius) continue;
                // Ray-hit patches only stand in for cells the collision meshes
                // could not supply. Their straight chords across a curved ramp
                // rise above the true floor and painted it with dark triangles.
                if(visibleFloors.TryGetValue(cell,out var native) && native.Count>0) {FallbackCellsSkipped++;continue;}
                FallbackCellsDrawn++;
                cutaway.VisitClipped(Point(a),Point(b),Point(c),x,z,player.y,Ceiling(cell,player),
                    (p,q,r)=>visitor(new Vector3(p.X,p.Y,p.Z),new Vector3(q.X,q.Y,q.Z),new Vector3(r.X,r.Y,r.Z)));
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
                Vector3 delta=edge.B-edge.A;
                if (delta.sqrMagnitude < 36f || Mathf.Abs(delta.y)>0.35f*Mathf.Sqrt(delta.x*delta.x+delta.z*delta.z)) continue;
                int steps=Mathf.Clamp(Mathf.CeilToInt(delta.magnitude/4f),1,512);
                for (int i=0;i<steps;i++)
                {
                    float t0=(float)i/steps,t1=(float)(i+1)/steps;
                    Vector3 mid=edge.A+delta*((t0+t1)*0.5f);
                    float dx=mid.x-player.x,dz=mid.z-player.z;
                    if(dx*dx+dz*dz>radiusSq || !discovered.Contains(Cell(mid.x,mid.z))) continue;
                    Vector3 a=edge.A+delta*t0,b=edge.A+delta*t1;
                    float low=-float.MaxValue,high=cutaway.CeilingAt(mid.x,mid.z,player.y);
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

using System;
using System.Collections.Generic;
using System.Linq;
using SecondChance;
using UnityEngine;

// Scanner integration fixture. Physics and elapsed time are deterministic doubles;
// the actual source scanner, discovery, floor index and cutaway code are linked.
class Program
{
    static int checks;
    static void Check(bool condition,string label)
    {if(!condition) throw new Exception(label);checks++;Console.WriteLine("PASS: "+label);}
    static MeshCollider Tile(int id,float x,float z)
    {
        var vertices=new[]{new Vector3(x,0,z),new Vector3(x,0,z+8),new Vector3(x+8,0,z)};
        // Dense collision meshes exceed the former source cap collectively, but
        // each tile stays below the independent per-cell complexity safeguard.
        var triangles=new int[18000];
        for(int i=0;i<triangles.Length;i++) triangles[i]=i%3;
        return new MeshCollider {id=id,name="Ground"+id,sharedMesh=new Mesh {name="Tile",vertices=vertices,triangles=triangles}};
    }
    static void Advance(NativeTerrainContours map,int frames,Vector3 player)
    {for(int i=0;i<frames;i++) {Time.time+=0.016f;map.Update(player,4,256,145);}}
    static void Display(NativeTerrainContours map,Vector3 player)
    {
        map.PrepareDiscovery(new List<Vector3>(),new List<Vector3>());
        foreach(var step in map.BuildVisibleSurfaces(player,145,(x,z,faces)=>{})) {}
    }
    static void Main()
    {
        var colliders=new List<Collider>();
        for(int x=0;x<5;x++) for(int z=0;z<4;z++) colliders.Add(Tile(colliders.Count+1,(x-2)*24+1,(z-2)*24+1));
        Physics.colliders=colliders.ToArray();
        var player=new Vector3(0,0,0);var map=new NativeTerrainContours();
        Advance(map,500,player);Display(map,player);
        Check(map.MeshCount==20 && map.SourceFaces==120000,"120k floor source faces survive the full collider scan");
        Check(map.Evictions==0 && map.PendingMeshes==0,"stationary dense footprint settles without eviction/rescan churn");
        Check(map.VisibleSurfaceCount==120000,"completed scan batch reaches the floor index without lost faces");
        Check(colliders.Cast<MeshCollider>().All(c=>map.HasVisibleFloor(c.sharedMesh.vertices[0]+new Vector3(1,0,1))),
            "every physics-ground tile remains covered after indexing");
        int fallbackFaces=0;
        map.VisitFallback(new Vector3(2,0.5f,2),new Vector3(8,0.5f,2),new Vector3(2,0.5f,8),player,145,(a,b,c)=>fallbackFaces++);
        Check(fallbackFaces==0 && map.FallbackCellsDrawn==0 && map.FallbackCellsSkipped==1,
            "ray-hit fallback patches never paint over a cell the collision floor already covers");
        Advance(map,500,player);Display(map,player);
        Check(map.Evictions==0 && map.VisibleSurfaceCount==120000,"repeated overlap queries keep complete floor coverage stable");
        colliders.Add(Tile(21,73,1));Physics.colliders=colliders.ToArray();
        Advance(map,500,player);Display(map,player);
        Check(map.SourceFaces==126000 && map.HasVisibleFloor(new Vector3(74,0,2)),"newly discovered collider publishes alongside retained floors");
        using(var staged=map.BuildVisibleSurfaces(player,145,(x,z,faces)=>{}).GetEnumerator())
        {
            staged.MoveNext();
            Check(map.HasVisibleFloor(new Vector3(74,0,2)) && map.VisibleSurfaceCount==126000,
                "starting a staged display retains coverage of the cells still on the GPU");
        }
        for(int i=22;i<=42;i++) colliders.Add(Tile(i,300+(i-22)*12,1));
        Physics.colliders=colliders.ToArray();Advance(map,1500,player);Display(map,player);
        int evictions=map.Evictions;
        Check(map.SourceFaces<=200000 && evictions>0 && map.PendingMeshes==0,
            "over-capacity query remains bounded and finishes its source batch");
        Check(map.HasVisibleFloor(new Vector3(74,0,2)) && map.HasVisibleFloor(new Vector3(2,0,2)),
            "farther sources cannot evict the nearby floor working set");
        Advance(map,1500,player);Display(map,player);
        Check(map.Evictions==evictions && map.PendingMeshes==0,
            "repeated stationary over-capacity queries never churn or restart the floor index");
        var moved=new Vector3(500,0,0);Advance(map,1500,moved);Display(map,moved);
        Check(map.HasVisibleFloor(new Vector3(542,0,2)),
            "meaningful travel reconsiders rejected sources and loads the new nearby floor");
        map.Clear(4);Check(map.SourceFaces==0 && map.MeshCount==0 && map.Evictions==0,"stage reset clears floor sources and diagnostic counters");
        Physics.colliders=new Collider[]{Tile(301,1,73),Tile(302,73,1)};
        var sweepMap=new NativeTerrainContours();var sweepPlayer=new Vector3(5,0,5);
        void SweepAdvance(double phase)
        {
            for(int i=0;i<500;i++){Time.time+=0.016f;sweepMap.Update(sweepPlayer,4,128,145,new RadarRevealProjection(1,0,0,1,phase));}
            Display(sweepMap,sweepPlayer);
        }
        SweepAdvance(0.1);
        Check(sweepMap.HasVisibleFloor(new Vector3(2,0,74)) && !sweepMap.HasVisibleFloor(new Vector3(74,0,2)),
            "native floor publication follows the beam instead of displaying unscanned sectors");
        SweepAdvance(3.1);
        Check(sweepMap.HasVisibleFloor(new Vector3(74,0,2)) && sweepMap.HasVisibleFloor(new Vector3(2,0,74)),
            "newly swept native floors appear alongside previously revealed floors");
        SweepAdvance(9.1);
        Check(sweepMap.HasVisibleFloor(new Vector3(74,0,2)) && sweepMap.HasVisibleFloor(new Vector3(2,0,74)),
            "native floor geometry never disappears behind the rotating beam");
        var continuousMap=new NativeTerrainContours();Advance(continuousMap,500,sweepPlayer);Display(continuousMap,sweepPlayer);
        Check(continuousMap.HasVisibleFloor(new Vector3(2,0,74)) && continuousMap.HasVisibleFloor(new Vector3(74,0,2)),
            "continuous terrain maps every nearby direction independently of the icon sweep");
        var wall=Tile(401,0,0);wall.sharedMesh.vertices=new[]{new Vector3(0,0,0),new Vector3(12,0,0),new Vector3(0,80,0)};
        Physics.colliders=new Collider[]{wall,Tile(402,1,1)};
        var floorOnly=new NativeTerrainContours();Advance(floorOnly,500,new Vector3(5,0,5));Display(floorOnly,new Vector3(5,0,5));
        Check(floorOnly.SegmentCount==0 && floorOnly.HasVisibleFloor(new Vector3(2,0,2)),
            "vertical walls add no contour stripes while solid ground remains visible");
        var pressureTiles=new List<Collider>();
        for(int i=0;i<20;i++)pressureTiles.Add(Tile(500+i,(i%5)*24+11,(i/5)*24+11));
        Physics.colliders=pressureTiles.ToArray();var coalesced=new NativeTerrainContours();var center=new Vector3(48,0,48);
        bool publishedUnderPressure=false,settled=false;int publications=0;
        for(int frame=0;frame<1500;frame++){
            Time.time+=0.016f;coalesced.Update(center,4,256,145);
            if(!MapPresentation.ReadyForTerrain(coalesced.PendingMeshes,coalesced.SurfaceIndexPending,coalesced.PendingSurfaceCells,coalesced.SurfaceCacheWaiting))continue;
            publishedUnderPressure |= coalesced.SurfaceCacheWaiting;Display(coalesced,center);publications++;
            if(coalesced.SourceFaces==120000 && coalesced.PendingSurfaceCells==0 && !coalesced.SurfaceIndexPending){settled=true;break;}
        }
        Check(publishedUnderPressure && settled && publications<20,
            "coalesced display publishes bounded cache batches and settles instead of starving source preparation");
        Check(Enumerable.Range(0,20).All(i=>coalesced.HasVisibleFloor(new Vector3((i%5)*24+12,0,(i/5)*24+12))),
            "coalesced startup retains every dense floor tile across source-cell boundaries");
        var layered=new MeshCollider{id=800,name="Layered floors and hidden shell",sharedMesh=new Mesh{name="layered",
            vertices=new[]{new Vector3(1,0,1),new Vector3(1,0,9),new Vector3(9,0,1),
                new Vector3(1,-24,1),new Vector3(1,-24,9),new Vector3(9,-24,1),new Vector3(1,20,1)},
            triangles=new[]{0,1,2,3,4,5,0,2,1,0,6,1}}};
        Physics.colliders=new Collider[]{layered};var layeredMap=new NativeTerrainContours();Advance(layeredMap,500,new Vector3(5,0,5));Display(layeredMap,new Vector3(5,0,5));
        var diagnostic=layeredMap.Diagnostics().Single();
        Check(layeredMap.SourceFaces==2 && diagnostic.floors==2 && diagnostic.skippedEdgeFaces==2,
            "upward floors at both heights are retained while underside/vertical faces skip edge welding");
        Check(layeredMap.HasVisibleFloor(new Vector3(2,-24,2)) && layeredMap.HasVisibleFloor(new Vector3(2,0,2)),
            "edge optimization preserves both an upper floor and its lower walkable landing");
        Console.WriteLine(checks+" native scanner checks passed (engine doubles, not Unity performance).");
    }
}

namespace UnityEngine
{
    public class Object {public static implicit operator bool(Object value)=>value!=null;}
    public class Collider:Object {public string name;public int id;public bool enabled=true;public Transform transform=new();public int GetInstanceID()=>id;public virtual Bounds bounds=>new();public T GetComponent<T>() where T:class=>null;}
    public class BoxCollider:Collider {}
    public class Renderer:Object {public bool enabled=true;}
    public struct RaycastHit {public Vector3 point,normal;public Collider collider;}
    public struct Bounds {public Vector3 min,max;public Bounds(Vector3 c,Vector3 s){min=c-s*0.5f;max=c+s*0.5f;}public Vector3 size=>max-min;}
    public class MeshCollider:Collider {public Mesh sharedMesh;public override Bounds bounds=>new Bounds {
        min=new Vector3(sharedMesh.vertices.Min(v=>v.x),0,sharedMesh.vertices.Min(v=>v.z)),
        max=new Vector3(sharedMesh.vertices.Max(v=>v.x),0,sharedMesh.vertices.Max(v=>v.z))};}
    public class Mesh:Object {public string name;public bool isReadable=true;public Vector3[] vertices;public int[] triangles;
        public int subMeshCount=>1;
        public void GetVertices(System.Collections.Generic.List<Vector3> list){list.Clear();list.AddRange(vertices);}
        public void GetTriangles(System.Collections.Generic.List<int> list,int submesh){list.Clear();list.AddRange(triangles);}}
    public class Transform {public Matrix4x4 localToWorldMatrix=new();}
    public struct Matrix4x4 {public static Matrix4x4 identity=>new();public float determinant=>1;public Vector3 MultiplyPoint3x4(Vector3 p)=>p;}
    public struct Quaternion {public static Quaternion identity=>new();}
    public enum QueryTriggerInteraction {Ignore}
    public static class Physics {public static Collider[] colliders=Array.Empty<Collider>();public static Collider[] OverlapBox(Vector3 p,Vector3 size,Quaternion rotation,int mask,QueryTriggerInteraction trigger)=>colliders;
        public static bool Raycast(Vector3 o,Vector3 d,out RaycastHit hit,float dist,int mask,QueryTriggerInteraction q){hit=default;return false;}}
    public static class LayerMask {public static int GetMask(string value)=>1;}
    public static class Time {public static float time;public static float realtimeSinceStartup=>0;}
    public struct Vector2Int:IEquatable<Vector2Int>
    {public int x,y;public Vector2Int(int a,int b){x=a;y=b;}public bool Equals(Vector2Int p)=>x==p.x&&y==p.y;public override bool Equals(object p)=>p is Vector2Int v&&Equals(v);public override int GetHashCode()=>HashCode.Combine(x,y);}
    public struct Vector3
    {
        public float x,y,z;public Vector3(float a,float b,float c){x=a;y=b;z=c;}
        public static Vector3 zero=>new();public static Vector3 down=>new(0,-1,0);
        public static Vector3 operator +(Vector3 a,Vector3 b)=>new(a.x+b.x,a.y+b.y,a.z+b.z);
        public static Vector3 operator -(Vector3 a,Vector3 b)=>new(a.x-b.x,a.y-b.y,a.z-b.z);
        public static Vector3 operator *(Vector3 a,float s)=>new(a.x*s,a.y*s,a.z*s);
        public float sqrMagnitude=>x*x+y*y+z*z;public float magnitude=>MathF.Sqrt(sqrMagnitude);
        public Vector3 normalized=>magnitude>0?this*(1/magnitude):new();
        public static Vector3 Cross(Vector3 a,Vector3 b)=>new(a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x);
    }
    public static class Mathf
    {
        public static float Min(float a,float b)=>Math.Min(a,b);public static int Min(int a,int b)=>Math.Min(a,b);
        public static float Max(float a,float b)=>Math.Max(a,b);public static int Max(int a,int b)=>Math.Max(a,b);
        public static float Abs(float v)=>Math.Abs(v);public static float Sqrt(float v)=>MathF.Sqrt(v);
        public static int FloorToInt(float v)=>(int)MathF.Floor(v);public static int CeilToInt(float v)=>(int)MathF.Ceiling(v);
        public static int Clamp(int v,int min,int max)=>Math.Clamp(v,min,max);public static float Clamp01(float v)=>Math.Clamp(v,0,1);
    }
}

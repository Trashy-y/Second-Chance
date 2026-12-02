using System;
using System.Collections.Generic;
using UnityEngine;
namespace SecondChance
{
    // Complete 12m discovery cells share 4x4 render pages. Only dirty pages
    // rebuild; no terrain detail or elevation is discarded to reduce draw calls.
    internal sealed partial class MinimapSurfaceRenderer
    {
        private const int PageSide=4;
        private sealed class Cell
        {
            public NativeTerrainContours.Face[] Faces;
            public bool[] OffLayer; // Per face: on a stacked level other than the survivor's.
            public ulong Stamp;
            public float PlayerY,Scale,VerticalScale;
        }
        private bool[] offScratch=new bool[512];
        private sealed class Page {public GameObject Object;public Mesh Mesh;public MeshRenderer Renderer;}
        private readonly Dictionary<(int,int),Cell> cells=new Dictionary<(int,int),Cell>();
        private readonly Dictionary<(int,int),Page> pages=new Dictionary<(int,int),Page>();
        private readonly HashSet<(int,int)> touched=new HashSet<(int,int)>(),dirty=new HashSet<(int,int)>();
        private readonly List<Vector3> vertices=new List<Vector3>(),normals=new List<Vector3>();
        private readonly List<Vector2> uvs=new List<Vector2>();
        // Bands 0..12 are ordinary fills; 13..25 the dimmed off-layer fills.
        private readonly List<int>[] triangles=new List<int>[MapElevation.Bands*2];
        // World-space point -> true when it lies on another stacked walkable
        // level. Null disables layer dimming entirely.
        public Func<float,float,float,bool> OffLayer;
        public int DimmedFaces {get;private set;}
        public bool Holds(int x,int z)=>cells.ContainsKey((x,z));
        // Same faces, new survivor height: re-classify from the held copy
        // (v0.7.60; walking up a slope no longer rebuilds every grid cell).
        public bool Resubmit(int x,int z,float playerY,float scale,float verticalScale)
        {
            if(!cells.TryGetValue((x,z),out var cell)) return false;
            Submit(x,z,cell.Faces,playerY,scale,verticalScale);return true;
        }
        // Only floors within this height of the survivor are dimmed. Far levels
        // already differ by band colour; dimming a deep blue band made it near
        // black, so the game showed through the map (live Abyssal, v0.7.47).
        public float DimWithin=float.PositiveInfinity;
        private readonly Dictionary<int,Material[]> materialSets=new Dictionary<int,Material[]>();
        private readonly SurfaceClipper bandClipper=new SurfaceClipper();
        private readonly GameObject root;
        private readonly Material[] materials;
        public int PageCount=>pages.Count;
        public int PendingPages=>dirty.Count;
        // Direction toward the (orthographic, fixed-pitch) map camera in page
        // space. Each face is emitted once, wound to face this direction. This
        // shows exactly the side the former duplicated back-to-back pair
        // showed, including steep slopes seen from behind, at half the cost.
        private float viewX,viewY=1,viewZ;
        public void SetViewDirection(float x,float y,float z)
        {
            float length=(float)Math.Sqrt(x*x+y*y+z*z);
            if(!(length>1e-6f)) return;
            x/=length;y/=length;z/=length;
            if(Math.Abs(x-viewX)+Math.Abs(y-viewY)+Math.Abs(z-viewZ)<1e-4f) return;
            viewX=x;viewY=y;viewZ=z;
            foreach(var key in cells.Keys) dirty.Add(PageKey(key.Item1,key.Item2));
        }
        public MinimapSurfaceRenderer(Transform parent,Material[] palette)
        {
            root=new GameObject("SecondChanceCachedTerrainCells");root.transform.SetParent(parent,false);
            materials=new Material[MapElevation.Bands*2];
            for(int i=0;i<MapElevation.Bands;i++)
            {
                materials[i]=palette[MapElevation.FillMaterial+i];
                materials[MapElevation.Bands+i]=palette[MapElevation.DimFillMaterial+i];
            }
            for(int i=0;i<triangles.Length;i++) triangles[i]=new List<int>();
        }
        public void Show(bool value) {if(root) root.SetActive(value);}
        public void Begin() {touched.Clear();}
        private static (int,int) PageKey(int x,int z)=>((int)Math.Floor((double)x/PageSide),(int)Math.Floor((double)z/PageSide));
        private static ulong Mix(ulong hash,int value)=>unchecked((hash^(uint)value)*1099511628211UL);
        private static ulong MixPoint(ulong hash,Vector3 p)
        {return Mix(Mix(Mix(hash,p.x.GetHashCode()),p.y.GetHashCode()),p.z.GetHashCode());}
        public void Submit(int x,int z,IReadOnlyList<NativeTerrainContours.Face> faces,float playerY,float scale,float verticalScale)
        {
            var key=(x,z);touched.Add(key);
            if(faces==null) return;
            if(faces.Count==0)
            {if(Remove(key)) dirty.Add(PageKey(x,z));return;}
            ulong stamp=Mix(Mix(14695981039346656037UL,scale.GetHashCode()),verticalScale.GetHashCode());
            // Classified into a scratch buffer (v0.7.123): a new bool[] for every
            // submitted cell, changed or not, was build garbage.
            bool[] off=null;
            if(OffLayer!=null)
            {
                if(offScratch.Length<faces.Count) offScratch=new bool[Math.Max(faces.Count,offScratch.Length*2)];
                off=offScratch;Array.Clear(off,0,faces.Count);
            }
            for(int index=0;index<faces.Count;index++)
            {
                var face=faces[index];
                stamp=MixPoint(MixPoint(MixPoint(stamp,face.A),face.B),face.C);
                if(off!=null && Math.Abs((face.A.y+face.B.y+face.C.y)/3f-playerY)<=DimWithin)
                {
                    // Classify by centroid; the flag joins the stamp so only cells
                    // whose layer assignment changed are rebuilt.
                    off[index]=OffLayer((face.A.x+face.B.x+face.C.x)/3f,(face.A.y+face.B.y+face.C.y)/3f,(face.A.z+face.B.z+face.C.z)/3f);
                    if(off[index])stamp=Mix(stamp,0x5A5A);
                }
                int low=MapElevation.Band(Math.Min(face.A.y,Math.Min(face.B.y,face.C.y))-playerY);
                int high=MapElevation.Band(Math.Max(face.A.y,Math.Max(face.B.y,face.C.y))-playerY);
                stamp=Mix(Mix(stamp,low),high);
                // Moving a band plane through a slope changes its clipped colors,
                // even if its average triangle height remains in the same band.
                if(low!=high)stamp=Mix(stamp,playerY.GetHashCode());
            }
            bool held=cells.TryGetValue(key,out var cell);
            if(held && cell.Stamp==stamp) return;
            int n=faces.Count;
            if(held) DimmedFaces-=Count(cell.OffLayer);
            else {cell=new Cell();cells[key]=cell;}
            // A changed cell keeps its arrays when the face count matches
            // (v0.7.123: 23MB of copies per Siren's Call load drove GCs).
            if(cell.Faces==null || cell.Faces.Length!=n) cell.Faces=new NativeTerrainContours.Face[n];
            if(!ReferenceEquals(faces,cell.Faces)) for(int i=0;i<n;i++) cell.Faces[i]=faces[i];
            if(off==null) cell.OffLayer=null;
            else
            {
                if(cell.OffLayer==null || cell.OffLayer.Length!=n) cell.OffLayer=new bool[n];
                Array.Copy(off,cell.OffLayer,n);
            }
            DimmedFaces+=Count(cell.OffLayer);
            cell.Stamp=stamp;cell.PlayerY=playerY;cell.Scale=scale;cell.VerticalScale=verticalScale;
            dirty.Add(PageKey(x,z));
        }
        // Diagnostics: what this renderer holds in the column at (x,z): each
        // face height, its colour band and whether it was dimmed off-layer.
        public bool ProbeColumn(float x,float z,List<(float Y,int Band,bool Off)> hits,out float playerY)
        {
            playerY=float.NaN;
            var key=((int)Math.Floor(x/12f),(int)Math.Floor(z/12f));
            if(!cells.TryGetValue(key,out var cell)) return false;
            playerY=cell.PlayerY;
            for(int i=0;i<cell.Faces.Length;i++)
            {
                var f=cell.Faces[i];
                if(SurfaceClipper.HeightAt(Point(f.A),Point(f.B),Point(f.C),x,z,out float y))
                    hits.Add((y,MapElevation.Band(y-cell.PlayerY),cell.OffLayer!=null && cell.OffLayer[i]));
            }
            return true;
        }
        private static int Count(bool[] flags){int n=0;if(flags!=null)foreach(bool f in flags)if(f)n++;return n;}
        private bool Remove((int,int) key)
        {
            if(!cells.TryGetValue(key,out var cell))return false;
            DimmedFaces-=Count(cell.OffLayer);cells.Remove(key);return true;
        }
        // Tests can flush synchronously. Unity uses the staged iterator below.
        public void End() {foreach(int step in EndBuild()) {}}
        public IEnumerable<int> EndBuild()
        {
            var removed=new List<(int,int)>();
            foreach(var pair in cells) if(!touched.Contains(pair.Key)) removed.Add(pair.Key);
            foreach(var key in removed) {Remove(key);dirty.Add(PageKey(key.Item1,key.Item2));}
            var pending=new List<(int,int)>(dirty);
            foreach(var key in pending)
            {
                yield return 0;
                foreach(int step in BuildPage(key)) yield return step;
                dirty.Remove(key); // Cancellation leaves unfinished pages dirty.
            }
        }
        private IEnumerable<int> BuildPage((int X,int Z) key)
        {
            vertices.Clear();normals.Clear();uvs.Clear();foreach(var list in triangles) list.Clear();
            int work=0;
            for(int x=0;x<PageSide;x++) for(int z=0;z<PageSide;z++)
            {
                if(!cells.TryGetValue((key.X*PageSide+x,key.Z*PageSide+z),out var cell)) continue;
                // v0.7.115 cached each cell's clipped triangles; it saved no
                // measurable time and its arrays were the largest build garbage
                // (32MB per Siren's Call load), so v0.7.123 clips directly again.
                for(int index=0;index<cell.Faces.Length;index++)
                {
                    var face=cell.Faces[index];
                    if((work++ & 63)==0) yield return 0;
                    int layer=cell.OffLayer!=null && cell.OffLayer[index]?MapElevation.Bands:0;
                    int low=MapElevation.Band(Math.Min(face.A.y,Math.Min(face.B.y,face.C.y))-cell.PlayerY);
                    int high=MapElevation.Band(Math.Max(face.A.y,Math.Max(face.B.y,face.C.y))-cell.PlayerY);
                    if(low==high){AppendFace(face.A,face.B,face.C,low+layer,cell);continue;}
                    // Color follows real elevation planes, not the source mesh's
                    // arbitrary diagonal. Splitting preserves every bit of floor.
                    var a=Point(face.A);var b=Point(face.B);var c=Point(face.C);
                    for(int band=low;band<=high;band++)
                    {
                        var polygon=bandClipper.Clip(a,b,c,
                            Math.Min(a.X,Math.Min(b.X,c.X)),Math.Max(a.X,Math.Max(b.X,c.X)),
                            Math.Min(a.Z,Math.Min(b.Z,c.Z)),Math.Max(a.Z,Math.Max(b.Z,c.Z)),
                            MapElevation.LowerBoundary(band)+cell.PlayerY,MapElevation.LowerBoundary(band+1)+cell.PlayerY);
                        for(int i=1;i+1<polygon.Count;i++)
                            AppendFace(Vector(polygon[0]),Vector(polygon[i]),Vector(polygon[i+1]),band+layer,cell);
                    }
                }
            }
            if(vertices.Count==0)
            {if(pages.TryGetValue(key,out var empty)) {Destroy(empty);pages.Remove(key);}yield break;}
            if(!pages.TryGetValue(key,out var page))
            {
                page=new Page {Object=new GameObject("SecondChanceTerrainPage_"+key.X+"_"+key.Z),Mesh=new Mesh()};
                page.Object.transform.SetParent(root.transform,false);
                page.Mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;page.Mesh.MarkDynamic();
                page.Object.AddComponent<MeshFilter>().sharedMesh=page.Mesh;
                page.Renderer=page.Object.AddComponent<MeshRenderer>();
                page.Renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;page.Renderer.receiveShadows=false;
                pages.Add(key,page);
            }
            int mask=0,count=0;
            for(int i=0;i<triangles.Length;i++) if(triangles[i].Count>0) {mask|=1<<i;count++;}
            if(!materialSets.TryGetValue(mask,out var usedMaterials))
            {
                usedMaterials=new Material[count];int target=0;
                for(int i=0;i<triangles.Length;i++) if((mask&(1<<i))!=0) usedMaterials[target++]=materials[i];
                materialSets.Add(mask,usedMaterials);
            }
            // Publish the complete replacement without yielding during upload.
            page.Mesh.Clear();page.Mesh.SetVertices(vertices);page.Mesh.SetNormals(normals);page.Mesh.SetUVs(0,uvs);
            page.Mesh.subMeshCount=count;int submesh=0;
            for(int i=0;i<triangles.Length;i++) if(triangles[i].Count>0) page.Mesh.SetTriangles(triangles[i],submesh++,false);
            page.Renderer.sharedMaterials=usedMaterials;
            page.Mesh.RecalculateBounds();
        }
        private static TerrainContours.Point Point(Vector3 p)=>new TerrainContours.Point(p.x,p.y,p.z);
        private static Vector3 Vector(TerrainContours.Point p)=>new Vector3(p.X,p.Y,p.Z);
        private void AppendFace(Vector3 a,Vector3 b,Vector3 c,int band,Cell cell)
        {
            Vector3 cross=Vector3.Cross(b-a,c-a);
            if(cross.x*cross.x+cross.y*cross.y+cross.z*cross.z<1e-12f)return;
            Vector3 normal=cross.normalized;int first=vertices.Count;
            Vector3 sa=Scale(a,cell.Scale,cell.VerticalScale),sb=Scale(b,cell.Scale,cell.VerticalScale),sc=Scale(c,cell.Scale,cell.VerticalScale);
            vertices.Add(sa);vertices.Add(sb);vertices.Add(sc);
            // Facing is decided in page space (after the positive axis scale).
            Vector3 scaled=Vector3.Cross(sb-sa,sc-sa);
            bool facing=scaled.x*viewX+scaled.y*viewY+scaled.z*viewZ>=0;
            // A face turned to the camera is lit on the side that is seen
            // (v0.7.91): keeping the source normal lit steep faces seen from
            // behind (arch undersides in the tilted view) as near-black.
            if(!facing) normal=new Vector3(-normal.x,-normal.y,-normal.z);
            for(int i=0;i<3;i++){normals.Add(normal);uvs.Add(Vector2.zero);}
            var list=triangles[band];
            if(facing){list.Add(first);list.Add(first+1);list.Add(first+2);}
            else {list.Add(first+2);list.Add(first+1);list.Add(first);}
        }
        private static Vector3 Scale(Vector3 p,float horizontal,float vertical)=>new Vector3(p.x*horizontal,p.y*vertical,p.z*horizontal);
        private static void Destroy(Page page) {if(page.Object) UnityEngine.Object.Destroy(page.Object);if(page.Mesh) UnityEngine.Object.Destroy(page.Mesh);}
        public void Clear() {foreach(var page in pages.Values) Destroy(page);pages.Clear();cells.Clear();DimmedFaces=0;touched.Clear();dirty.Clear();materialSets.Clear();}
    }
}

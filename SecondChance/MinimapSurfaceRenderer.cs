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
            public ulong Stamp;
            public float PlayerY,Scale,VerticalScale;
        }
        private sealed class Page {public GameObject Object;public Mesh Mesh;public MeshRenderer Renderer;}
        private readonly Dictionary<(int,int),Cell> cells=new Dictionary<(int,int),Cell>();
        private readonly Dictionary<(int,int),Page> pages=new Dictionary<(int,int),Page>();
        private readonly HashSet<(int,int)> touched=new HashSet<(int,int)>(),dirty=new HashSet<(int,int)>();
        private readonly List<Vector3> vertices=new List<Vector3>(),normals=new List<Vector3>();
        private readonly List<Vector2> uvs=new List<Vector2>();
        private readonly List<int>[] triangles=new List<int>[MapElevation.Bands];
        private readonly Dictionary<int,Material[]> materialSets=new Dictionary<int,Material[]>();
        private readonly GameObject root;
        private readonly Material[] materials;
        public int PageCount=>pages.Count;
        public int PendingPages=>dirty.Count;
        public MinimapSurfaceRenderer(Transform parent,Material[] palette)
        {
            root=new GameObject("SecondChanceCachedTerrainCells");root.transform.SetParent(parent,false);
            materials=new Material[MapElevation.Bands];
            for(int i=0;i<MapElevation.Bands;i++) {materials[i]=palette[MapElevation.FillMaterial+i];triangles[i]=new List<int>();}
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
            {if(cells.Remove(key)) dirty.Add(PageKey(x,z));return;}
            ulong stamp=Mix(Mix(14695981039346656037UL,scale.GetHashCode()),verticalScale.GetHashCode());
            foreach(var face in faces)
            {
                stamp=MixPoint(MixPoint(MixPoint(stamp,face.A),face.B),face.C);
                stamp=Mix(stamp,MapElevation.Band((face.A.y+face.B.y+face.C.y)/3f-playerY));
            }
            if(cells.TryGetValue(key,out var cell) && cell.Stamp==stamp) return;
            var copy=new NativeTerrainContours.Face[faces.Count];
            for(int i=0;i<copy.Length;i++) copy[i]=faces[i];
            cells[key]=new Cell {Faces=copy,Stamp=stamp,PlayerY=playerY,Scale=scale,VerticalScale=verticalScale};
            dirty.Add(PageKey(x,z));
        }
        // Tests can flush synchronously. Unity uses the staged iterator below.
        public void End() {foreach(int step in EndBuild()) {}}
        public IEnumerable<int> EndBuild()
        {
            var removed=new List<(int,int)>();
            foreach(var pair in cells) if(!touched.Contains(pair.Key)) removed.Add(pair.Key);
            foreach(var key in removed) {cells.Remove(key);dirty.Add(PageKey(key.Item1,key.Item2));}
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
                foreach(var face in cell.Faces)
                {
                    if((work++ & 63)==0) yield return 0;
                    Vector3 normal=Vector3.Cross(face.B-face.A,face.C-face.A).normalized;
                    int first=vertices.Count;
                    vertices.Add(Scale(face.A,cell.Scale,cell.VerticalScale));
                    vertices.Add(Scale(face.B,cell.Scale,cell.VerticalScale));
                    vertices.Add(Scale(face.C,cell.Scale,cell.VerticalScale));
                    for(int i=0;i<3;i++) {normals.Add(normal);uvs.Add(Vector2.zero);}
                    var list=triangles[MapElevation.Band((face.A.y+face.B.y+face.C.y)/3f-cell.PlayerY)];
                    list.Add(first);list.Add(first+1);list.Add(first+2);
                    list.Add(first+2);list.Add(first+1);list.Add(first);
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
        private static Vector3 Scale(Vector3 p,float horizontal,float vertical)=>new Vector3(p.x*horizontal,p.y*vertical,p.z*horizontal);
        private static void Destroy(Page page) {if(page.Object) UnityEngine.Object.Destroy(page.Object);if(page.Mesh) UnityEngine.Object.Destroy(page.Mesh);}
        public void Clear() {foreach(var page in pages.Values) Destroy(page);pages.Clear();cells.Clear();touched.Clear();dirty.Clear();materialSets.Clear();}
    }
}

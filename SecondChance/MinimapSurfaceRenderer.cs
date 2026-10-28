using System;
using System.Collections.Generic;
using UnityEngine;
namespace SecondChance
{
    // Native fills publish per complete terrain cell. Unchanged cells keep their
    // GPU mesh; a shared display-face budget can no longer evict visible detail.
    internal sealed class MinimapSurfaceRenderer
    {
        private sealed class Cell { public GameObject Object; public Mesh Mesh; public ulong Stamp; public bool HasStamp; }
        private readonly Dictionary<(int,int),Cell> cells=new Dictionary<(int,int),Cell>();
        private readonly HashSet<(int,int)> touched=new HashSet<(int,int)>();
        private readonly List<(int,int)> removed=new List<(int,int)>();
        private readonly List<Vector3> vertices=new List<Vector3>(),normals=new List<Vector3>();
        private readonly List<Vector2> uvs=new List<Vector2>();
        private readonly List<int>[] triangles=new List<int>[MapElevation.Bands];
        private readonly GameObject root;
        private readonly Material[] materials;
        public MinimapSurfaceRenderer(Transform parent,Material[] palette)
        {
            root=new GameObject("SecondChanceCachedTerrainCells");root.transform.SetParent(parent,false);
            materials=new Material[MapElevation.Bands];
            for(int i=0;i<MapElevation.Bands;i++) {materials[i]=palette[MapElevation.FillMaterial+i];triangles[i]=new List<int>();}
        }
        public void Show(bool value) {if(root) root.SetActive(value);}
        public void Begin() {touched.Clear();}
        private static ulong Mix(ulong hash,int value)=>unchecked((hash^(uint)value)*1099511628211UL);
        private static ulong MixPoint(ulong hash,Vector3 p)
        {return Mix(Mix(Mix(hash,p.x.GetHashCode()),p.y.GetHashCode()),p.z.GetHashCode());}
        public void Submit(int x,int z,IReadOnlyList<NativeTerrainContours.Face> faces,float playerY,float scale,float verticalScale)
        {
            var key=(x,z);touched.Add(key);
            if(faces==null) return; // Retain previous complete cell while source is pending.
            if(faces.Count==0)
            {
                if(cells.TryGetValue(key,out var empty)) {Destroy(empty);cells.Remove(key);}
                return;
            }
            ulong stamp=14695981039346656037UL;
            foreach(var face in faces)
            {
                stamp=MixPoint(MixPoint(MixPoint(stamp,face.A),face.B),face.C);
                float elevation=(face.A.y+face.B.y+face.C.y)/3f-playerY;
                stamp=Mix(stamp,MapElevation.Band(elevation));
            }
            if(cells.TryGetValue(key,out var cell) && cell.HasStamp && cell.Stamp==stamp) return;
            if(cell==null)
            {
                cell=new Cell {Object=new GameObject("SecondChanceTerrainCell_"+x+"_"+z),Mesh=new Mesh()};
                cell.Object.transform.SetParent(root.transform,false);
                cell.Mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;cell.Mesh.MarkDynamic();
                cell.Object.AddComponent<MeshFilter>().sharedMesh=cell.Mesh;
                var renderer=cell.Object.AddComponent<MeshRenderer>();renderer.sharedMaterials=materials;
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;renderer.receiveShadows=false;
                cells.Add(key,cell);
            }
            vertices.Clear();normals.Clear();uvs.Clear();foreach(var list in triangles) list.Clear();
            foreach(var face in faces)
            {
                Vector3 normal=Vector3.Cross(face.B-face.A,face.C-face.A).normalized;
                int first=vertices.Count;
                vertices.Add(Scale(face.A,scale,verticalScale));vertices.Add(Scale(face.B,scale,verticalScale));vertices.Add(Scale(face.C,scale,verticalScale));
                for(int i=0;i<3;i++) {normals.Add(normal);uvs.Add(Vector2.zero);}
                float y=(face.A.y+face.B.y+face.C.y)/3f-playerY;
                var list=triangles[MapElevation.Band(y)];
                list.Add(first);list.Add(first+1);list.Add(first+2);
                list.Add(first+2);list.Add(first+1);list.Add(first);
            }
            cell.Mesh.Clear();cell.Mesh.SetVertices(vertices);cell.Mesh.SetNormals(normals);cell.Mesh.SetUVs(0,uvs);
            cell.Mesh.subMeshCount=MapElevation.Bands;for(int i=0;i<MapElevation.Bands;i++) cell.Mesh.SetTriangles(triangles[i],i,false);
            cell.Mesh.RecalculateBounds();cell.Stamp=stamp;cell.HasStamp=true;
        }
        private static Vector3 Scale(Vector3 p,float horizontal,float vertical)=>new Vector3(p.x*horizontal,p.y*vertical,p.z*horizontal);
        public void End()
        {
            removed.Clear();foreach(var pair in cells) if(!touched.Contains(pair.Key)) removed.Add(pair.Key);
            foreach(var key in removed) {Destroy(cells[key]);cells.Remove(key);}
        }
        private static void Destroy(Cell cell) {if(cell.Object) UnityEngine.Object.Destroy(cell.Object);if(cell.Mesh) UnityEngine.Object.Destroy(cell.Mesh);}
        public void Clear() {foreach(var cell in cells.Values) Destroy(cell);cells.Clear();touched.Clear();}
    }
}

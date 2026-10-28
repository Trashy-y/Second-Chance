using System;
using System.Collections.Generic;
using System.Linq;
using SecondChance;
using UnityEngine;
namespace UnityEngine {
 public class Object {public bool destroyed;public static implicit operator bool(Object o)=>o!=null&&!o.destroyed;public static void Destroy(Object o){if(o!=null)o.destroyed=true;}}
 public class Transform {public Transform parent;public void SetParent(Transform p,bool world){parent=p;}}
 public class GameObject:Object {public static List<GameObject> All=new();public string name;public bool activeSelf=true;public Transform transform=new();public GameObject(string n){name=n;All.Add(this);}public void SetActive(bool v){activeSelf=v;}public T AddComponent<T>() where T:new()=>new T();}
 public class Material {}
 public struct Vector2 {public static Vector2 zero=>new();}
 public struct Vector3 {public float x,y,z;public Vector3(float a,float b,float c){x=a;y=b;z=c;}public static Vector3 operator -(Vector3 a,Vector3 b)=>new(a.x-b.x,a.y-b.y,a.z-b.z);public static Vector3 operator *(Vector3 a,float s)=>new(a.x*s,a.y*s,a.z*s);public Vector3 normalized {get{float l=MathF.Sqrt(x*x+y*y+z*z);return l==0?new():new(x/l,y/l,z/l);}}public static Vector3 Cross(Vector3 a,Vector3 b)=>new(a.y*b.z-a.z*b.y,a.z*b.x-a.x*b.z,a.x*b.y-a.y*b.x);}
 public class Mesh:Object {public static List<Mesh> All=new();public static int Uploads;public Mesh(){All.Add(this);}public Rendering.IndexFormat indexFormat;public int subMeshCount;public Vector3[] Vertices;public int[][] Triangles=new int[MapElevation.Bands][];public void MarkDynamic(){}public void Clear(){}public void SetVertices(List<Vector3> v){Vertices=v.ToArray();Uploads++;}public void SetNormals(List<Vector3> v){}public void SetUVs(int ch,List<Vector2> v){}public void SetTriangles(List<int> v,int i,bool bounds){Triangles[i]=v.ToArray();}public void RecalculateBounds(){}}
 public class MeshFilter {public Mesh sharedMesh;}
 public class MeshRenderer {public Material[] sharedMaterials;public Rendering.ShadowCastingMode shadowCastingMode;public bool receiveShadows;}
}
namespace UnityEngine.Rendering {public enum IndexFormat{UInt32}public enum ShadowCastingMode{Off}}
namespace SecondChance {internal class NativeTerrainContours {internal struct Face {public Vector3 A,B,C;}}}
class Program {
 static int checks;static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);checks++;}
 static void Main(){
  var renderer=new MinimapSurfaceRenderer(new Transform(),Enumerable.Range(0,MapElevation.MaterialCount).Select(_=>new Material()).ToArray());
  var face=new NativeTerrainContours.Face{A=new(0,0,0),B=new(12,0,0),C=new(0,0,12)};
  var faces=Enumerable.Repeat(face,16000).ToArray();
  renderer.Begin();renderer.Submit(0,0,faces,0,0.05f,MapElevation.VerticalScale);renderer.Submit(1,0,faces,0,0.05f,MapElevation.VerticalScale);renderer.End();
  Check(Mesh.All.Sum(m=>m.Vertices.Length)==96000,"two completed cells retain all 32000 faces beyond the old shared 24000 limit");
  Check(Mesh.All[0].Vertices[1].x==0.6f && Mesh.All[0].Vertices[2].z==0.6f,"cell geometry retains exact world-to-map scale for icon registration");
  int uploads=Mesh.Uploads;
  renderer.Begin();renderer.Submit(0,0,faces,0,0.05f,MapElevation.VerticalScale);renderer.Submit(1,0,faces,0,0.05f,MapElevation.VerticalScale);renderer.End();
  Check(Mesh.Uploads==uploads,"unchanged terrain reuses its GPU meshes without uploads");
  renderer.Begin();renderer.Submit(0,0,null,0,0.05f,MapElevation.VerticalScale);renderer.Submit(1,0,faces,0,0.05f,MapElevation.VerticalScale);renderer.End();
  Check(Mesh.Uploads==uploads && !Mesh.All[0].destroyed,"pending source replacements retain the prior complete cell");
  renderer.Begin();renderer.Submit(0,0,faces,20,0.05f,MapElevation.VerticalScale);renderer.Submit(1,0,faces,0,0.05f,MapElevation.VerticalScale);renderer.End();
  Check(Mesh.Uploads==uploads+1 && Mesh.All[0].Triangles[MapElevation.Band(-20)].Length==96000,"height-band changes update only the affected cell at unchanged world anchors");
  renderer.Begin();renderer.Submit(0,0,faces,20,0.05f,MapElevation.VerticalScale);renderer.End();
  Check(Mesh.All[1].destroyed && !Mesh.All[0].destroyed,"cells outside the active view are released without dropping retained cells");
  renderer.Show(false);Check(!GameObject.All.First().activeSelf,"classic mode hides the separate native-fill root");
  renderer.Begin();
  var deep=new[]{new NativeTerrainContours.Face{A=new(0,-160,0),B=new(12,-160,0),C=new(0,-160,12)}};
  renderer.Submit(2,0,deep,0,0.05f,MapElevation.VerticalScale);renderer.End();
  Check(Mesh.All.Last().Vertices[0].y==-160*MapElevation.VerticalScale,"deep floor retains the same compressed height transform as map icon projection");
  Check(Mesh.All.Last().Triangles[0].Length==6,"deep floor receives the lowest gradient band without being discarded");
  renderer.Clear();Check(Mesh.All.All(m=>m.destroyed),"stage cleanup releases every owned cell mesh");
  Console.WriteLine(checks+" cached renderer checks passed (engine doubles).");
 }
}

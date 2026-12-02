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
 public class MeshRenderer {public static List<MeshRenderer> All=new();public MeshRenderer(){All.Add(this);}public Material[] sharedMaterials;public Rendering.ShadowCastingMode shadowCastingMode;public bool receiveShadows;}
}
namespace UnityEngine.Rendering {public enum IndexFormat{UInt32}public enum ShadowCastingMode{Off}}
namespace SecondChance {internal class NativeTerrainContours {internal struct Face {public Vector3 A,B,C;}}}
class Program {
 static int checks;static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS: "+text);checks++;}
 static void Main(){
  var palette=Enumerable.Range(0,MapElevation.MaterialCount).Select(_=>new Material()).ToArray(); var renderer=new MinimapSurfaceRenderer(new Transform(),palette);
  var face=new NativeTerrainContours.Face{A=new(0,0,0),B=new(12,0,0),C=new(0,0,12)};
  var faces=Enumerable.Repeat(face,16000).ToArray();
  renderer.Begin();renderer.Submit(0,0,faces,0,0.05f,MapElevation.VerticalScale);renderer.Submit(4,0,faces,0,0.05f,MapElevation.VerticalScale);renderer.End();
  Check(Mesh.All.Sum(m=>m.Vertices.Length)==96000,"two completed cells retain all 32000 faces beyond the old shared 24000 limit");
  Check(Mesh.All[0].Vertices[1].x==0.6f && Mesh.All[0].Vertices[2].z==0.6f,"cell geometry retains exact world-to-map scale for icon registration");
  int uploads=Mesh.Uploads;
  renderer.Begin();renderer.Submit(0,0,faces,0,0.05f,MapElevation.VerticalScale);renderer.Submit(4,0,faces,0,0.05f,MapElevation.VerticalScale);renderer.End();
  Check(Mesh.Uploads==uploads,"unchanged terrain reuses its GPU meshes without uploads");
  renderer.Begin();renderer.Submit(0,0,null,0,0.05f,MapElevation.VerticalScale);renderer.Submit(4,0,faces,0,0.05f,MapElevation.VerticalScale);renderer.End();
  Check(Mesh.Uploads==uploads && !Mesh.All[0].destroyed,"pending source replacements retain the prior complete cell");
  renderer.Begin();renderer.Submit(0,0,faces,20,0.05f,MapElevation.VerticalScale);renderer.Submit(4,0,faces,0,0.05f,MapElevation.VerticalScale);renderer.End();
  Check(Mesh.Uploads==uploads+1 && Mesh.All[0].Triangles[0].Length==48000 && MeshRenderer.All[0].sharedMaterials[0]==palette[MapElevation.FillMaterial+MapElevation.Band(-20)],"height-band changes update only the affected cell at unchanged world anchors");
  renderer.Begin();renderer.Submit(0,0,faces,20,0.05f,MapElevation.VerticalScale);renderer.End();
  Check(Mesh.All[1].destroyed && !Mesh.All[0].destroyed,"cells outside the active view are released without dropping retained cells");
  renderer.Show(false);Check(!GameObject.All.First().activeSelf,"classic mode hides the separate native-fill root");
  renderer.Begin();
  var deep=new[]{new NativeTerrainContours.Face{A=new(0,-160,0),B=new(12,-160,0),C=new(0,-160,12)}};
  renderer.Submit(2,0,deep,0,0.05f,MapElevation.VerticalScale);renderer.End();
  Check(Mesh.All.Single(m=>!m.destroyed).Vertices[0].y==-160*MapElevation.VerticalScale,"deep floor retains the same compressed height transform as map icon projection");
  Check(Mesh.All.Single(m=>!m.destroyed).Triangles[0].Length==3,"deep floor receives the lowest gradient band without being discarded, as one camera-facing triangle");
  renderer.Clear();Check(Mesh.All.All(m=>m.destroyed),"stage cleanup releases every owned cell mesh");
  Mesh.All.Clear();MeshRenderer.All.Clear();Mesh.Uploads=0;
  var grouped=new MinimapSurfaceRenderer(new Transform(),palette);
  void SubmitGroup(bool change=false)
  {
   grouped.Begin();
   for(int x=0;x<4;x++) for(int z=0;z<4;z++) {
    float h=change&&x==0&&z==0?2:0;
    var f=new NativeTerrainContours.Face{A=new(x*12,h,z*12),B=new(x*12+12,h,z*12),C=new(x*12,h,z*12+12)};
    grouped.Submit(x,z,new[]{f},0,0.05f,MapElevation.VerticalScale);
   }
  }
  SubmitGroup();grouped.End();
  Check(grouped.PageCount==1 && Mesh.All.Single().Vertices.Length==48,"sixteen neighboring cells share one draw page without losing any faces");
  Check(Mesh.All[0].subMeshCount==1 && MeshRenderer.All[0].sharedMaterials.Length==1,"pages submit only nonempty elevation bands with the matching material");
  int before=Mesh.Uploads;SubmitGroup();grouped.End();
  Check(Mesh.Uploads==before,"unchanged grouped cells retain the same GPU page");
  var old=Mesh.All[0].Vertices;SubmitGroup(true);
  using(var staged=grouped.EndBuild().GetEnumerator()) {
   staged.MoveNext();staged.MoveNext();
   Check(Mesh.Uploads==before && ReferenceEquals(old,Mesh.All[0].Vertices),"partial page assembly leaves the complete old page visible");
  }
  Check(grouped.PendingPages==1,"cancelling a page assembly keeps its replacement pending");
  SubmitGroup(true);grouped.End();
  Check(Mesh.Uploads==before+1 && Mesh.All[0].Vertices.Length==48 && grouped.PendingPages==0,"cancelled page resumes and swaps exactly one complete replacement");
  grouped.Begin();grouped.Submit(-1,0,new[]{face},0,0.05f,MapElevation.VerticalScale);grouped.Submit(0,0,new[]{face},0,0.05f,MapElevation.VerticalScale);grouped.End();
  Check(grouped.PageCount==2,"negative cell coordinates land on the correct side of a page boundary");
  grouped.Clear();Check(Mesh.All.All(m=>m.destroyed),"grouped stage cleanup releases every published page");
  Mesh.All.Clear();MeshRenderer.All.Clear();
  var slope=new MinimapSurfaceRenderer(new Transform(),palette);
  var slopeFaces=new[]{new NativeTerrainContours.Face{A=new(0,0,0),B=new(12,24,0),C=new(0,0,12)},
   new NativeTerrainContours.Face{A=new(12,24,0),B=new(12,24,12),C=new(0,0,12)}};
  void Slope(float y){slope.Begin();slope.Submit(0,0,slopeFaces,y,1,1);slope.End();}
  Slope(0);var slopeMesh=Mesh.All.Single();double area=0;bool correctBands=true;
  for(int i=0;i<slopeMesh.Vertices.Length;i+=3){var a=slopeMesh.Vertices[i];var b=slopeMesh.Vertices[i+1];var c=slopeMesh.Vertices[i+2];area+=Math.Abs((b.x-a.x)*(c.z-a.z)-(b.z-a.z)*(c.x-a.x))/2;}
  var slopeMaterials=MeshRenderer.All.Single().sharedMaterials;
  for(int bandIndex=0;bandIndex<slopeMesh.subMeshCount;bandIndex++){
   int band=Array.IndexOf(palette,slopeMaterials[bandIndex])-MapElevation.FillMaterial;
   foreach(int i in slopeMesh.Triangles[bandIndex])correctBands &= slopeMesh.Vertices[i].y>=MapElevation.LowerBoundary(band)-0.0001 && slopeMesh.Vertices[i].y<=MapElevation.LowerBoundary(band+1)+0.0001;
  }
  Check(Math.Abs(area-144)<0.001,"height-band clipping retains the full floor area across both source triangles without overlap or holes");
  Check(correctBands && slopeMesh.subMeshCount==4,"slope colors meet at actual height planes instead of the source triangle diagonal");
  bool covered=true;
  for(float x=0.25f;x<12;x+=0.5f)for(float z=0.25f;z<12;z+=0.5f){
   bool hit=false;int expected=MapElevation.Band(x*2);
   for(int sub=0;sub<slopeMesh.subMeshCount;sub++){
    if(Array.IndexOf(palette,slopeMaterials[sub])!=MapElevation.FillMaterial+expected)continue;
    var indices=slopeMesh.Triangles[sub];
    for(int i=0;i<indices.Length;i+=3){
     var a=slopeMesh.Vertices[indices[i]];var b=slopeMesh.Vertices[indices[i+1]];var c=slopeMesh.Vertices[indices[i+2]];
     hit |= SurfaceClipper.Covers(new(a.x,a.y,a.z),new(b.x,b.y,b.z),new(c.x,c.y,c.z),new(x,x*2,z));
    }
   }
   covered &= hit;
  }
  Check(covered,"all576 slope probes stay covered by the correct height color across the source diagonal");
  int slopeUploads=Mesh.Uploads;Slope(0.5f);
  Check(Mesh.Uploads==slopeUploads+1,"moving a color boundary through a slope refreshes the page even when average face bands stay unchanged");
  slopeUploads=Mesh.Uploads;Slope(0.5f);
  Check(Mesh.Uploads==slopeUploads,"unchanged clipped slope pages remain cached");
  slope.Clear();
  Mesh.All.Clear();MeshRenderer.All.Clear();
  var varied=new MinimapSurfaceRenderer(new Transform(),palette);var random=new Random(727);
  bool areasPreserved=true,sourcePreserved=true,colorsCorrect=true;
  for(int trial=0;trial<1000;trial++){
   float aY=(float)(random.NextDouble()*400-200),bY=(float)(random.NextDouble()*400-200),cY=(float)(random.NextDouble()*400-200);
   float playerY=(float)(random.NextDouble()*100-50);
   var source=new NativeTerrainContours.Face{A=new(0,aY,0),B=new(12,bY,0),C=new(0,cY,12)};
   varied.Begin();varied.Submit(0,0,new[]{source},playerY,1,1);varied.End();
   var mesh=Mesh.All.Single();double projectedArea=0;
   for(int i=0;i<mesh.Vertices.Length;i+=3){var a=mesh.Vertices[i];var b=mesh.Vertices[i+1];var c=mesh.Vertices[i+2];projectedArea+=Math.Abs((b.x-a.x)*(c.z-a.z)-(b.z-a.z)*(c.x-a.x))/2;}
   areasPreserved &= Math.Abs(projectedArea-72)<0.002;
   foreach(var p in mesh.Vertices)sourcePreserved &= p.x>=-0.0001 && p.z>=-0.0001 && p.x+p.z<=12.0001 && Math.Abs(p.y-(aY+(bY-aY)*p.x/12+(cY-aY)*p.z/12))<0.002;
   var materials=MeshRenderer.All.Single().sharedMaterials;
   for(int sub=0;sub<mesh.subMeshCount;sub++){
    int band=Array.IndexOf(palette,materials[sub])-MapElevation.FillMaterial;
    foreach(int i in mesh.Triangles[sub])colorsCorrect &= mesh.Vertices[i].y-playerY>=MapElevation.LowerBoundary(band)-0.002 && mesh.Vertices[i].y-playerY<=MapElevation.LowerBoundary(band+1)+0.002;
   }
  }
  Check(areasPreserved && sourcePreserved,"1000 varied steep and negative-height slopes preserve complete area and exact source surfaces");
  Check(colorsCorrect,"all clipped vertices stay inside their actual color band across varied player elevations");
  varied.Clear();
  // Single-sided emission: every face is wound toward the map camera.
  Mesh.All.Clear();MeshRenderer.All.Clear();
  var facing=new MinimapSurfaceRenderer(new Transform(),palette);
  static float Toward(Mesh m,int sub,int t,float vx,float vy,float vz){
   var idx=m.Triangles[sub];var a=m.Vertices[idx[t]];var b=m.Vertices[idx[t+1]];var c=m.Vertices[idx[t+2]];
   var n=Vector3.Cross(b-a,c-a);return n.x*vx+n.y*vy+n.z*vz;}
  var upWound=new NativeTerrainContours.Face{A=new(0,0,0),B=new(0,0,12),C=new(12,0,0)};
  var downWound=new NativeTerrainContours.Face{A=new(0,0,0),B=new(12,0,0),C=new(0,0,12)};
  facing.Begin();facing.Submit(0,0,new[]{upWound,downWound},0,1,1);facing.End();
  var flat=Mesh.All.Single();
  Check(flat.Triangles[0].Length==6 && Toward(flat,0,0,0,1,0)>0 && Toward(flat,0,3,0,1,0)>0,"flat floors are emitted once each and wound toward an overhead camera regardless of source winding");
  // Steep slope facing north (+Z), away from the south-side tilted map camera.
  var north=new NativeTerrainContours.Face{A=new(0,0,0),B=new(12,0,0),C=new(0,20,-4)};
  facing.Begin();facing.Submit(0,0,new[]{north},0,1,1);facing.End();
  int uploadsBeforeView=Mesh.Uploads;
  facing.SetViewDirection(0,28,-24);
  facing.Begin();facing.Submit(0,0,new[]{north},0,1,1);facing.End();
  var steep=Mesh.All.Single(m=>!m.destroyed);
  Check(Mesh.Uploads==uploadsBeforeView+1,"a changed camera direction re-uploads otherwise unchanged pages");
  bool allToward=true;
  for(int sub=0;sub<steep.subMeshCount;sub++)for(int t=0;t<steep.Triangles[sub].Length;t+=3)allToward&=Toward(steep,sub,t,0,28,-24)>=0;
  Check(allToward,"steep slopes seen from behind stay visible: their single triangle faces the tilted camera");
  facing.Begin();facing.Submit(0,0,new[]{north},0,1,1);facing.End();
  Check(Mesh.Uploads==uploadsBeforeView+1,"an unchanged camera direction keeps cached pages");
  facing.Clear();
  // Off-layer faces use the dimmed fill of the same band; only flag changes re-upload.
  Mesh.All.Clear();MeshRenderer.All.Clear();
  var layered=new MinimapSurfaceRenderer(new Transform(),palette);
  bool dimUpper=true;layered.OffLayer=(x,y,z)=>dimUpper && y>10;
  var lower=new NativeTerrainContours.Face{A=new(0,0,0),B=new(0,0,12),C=new(12,0,0)};
  var upper=new NativeTerrainContours.Face{A=new(0,15,0),B=new(0,15,12),C=new(12,15,0)};
  void Layered(){layered.Begin();layered.Submit(0,0,new[]{lower,upper},0,1,1);layered.End();}
  Layered();
  var layeredMats=MeshRenderer.All.Single().sharedMaterials;
  Check(layered.DimmedFaces==1 && layeredMats.Contains(palette[MapElevation.FillMaterial+MapElevation.Band(0)]) &&
   layeredMats.Contains(palette[MapElevation.DimFillMaterial+MapElevation.Band(15)]) &&
   !layeredMats.Contains(palette[MapElevation.FillMaterial+MapElevation.Band(15)]),"a stacked level other than the survivor's uses its band's dimmed fill");
  int layeredUploads=Mesh.Uploads;Layered();
  Check(Mesh.Uploads==layeredUploads,"unchanged floor-layer assignment keeps the cached page");
  dimUpper=false;Layered();
  Check(Mesh.Uploads==layeredUploads+1 && layered.DimmedFaces==0 &&
   MeshRenderer.All.Single().sharedMaterials.Contains(palette[MapElevation.FillMaterial+MapElevation.Band(15)]),"changing floors restores full color to the newly current level");
  layered.Begin();layered.End();
  Check(layered.DimmedFaces==0,"released cells release their dimmed-face count");
  // Floor probe: reports every held face in the column with its band and dimming.
  dimUpper=true;layered.Begin();
  layered.Submit(0,0,new[]{
   new NativeTerrainContours.Face{A=new Vector3(0,0,0),B=new Vector3(12,0,0),C=new Vector3(0,0,12)},
   new NativeTerrainContours.Face{A=new Vector3(0,20,0),B=new Vector3(12,20,0),C=new Vector3(0,20,12)}},0,1,1);
  layered.End();
  var probed=new List<(float Y,int Band,bool Off)>();
  bool held=layered.ProbeColumn(2,2,probed,out float probeY);
  Check(held && probeY==0 && probed.Count==2 && probed.Any(p=>p.Y==0 && p.Band==MapElevation.SurvivorBand && !p.Off)
   && probed.Any(p=>p.Y==20 && p.Band==MapElevation.Band(20) && p.Off),"floor probe reports each stacked face's height, band and dimming");
  probed.Clear();
  Check(!layered.ProbeColumn(50,50,probed,out _) && probed.Count==0,"floor probe reports a column the map does not hold");
  // v0.7.48: a stacked level far from the survivor keeps full colour (dimming a
  // deep band made it near black, so the game showed through the map).
  layered.DimWithin=10;Layered();
  Check(layered.DimmedFaces==0 && MeshRenderer.All.Last().sharedMaterials.Contains(palette[MapElevation.FillMaterial+MapElevation.Band(15)]),
   "with a 10m dimming range, a stacked level 15m away keeps its full band colour");
  layered.DimWithin=20;Layered();
  Check(layered.DimmedFaces==1,"a stacked level inside the dimming range is still dimmed");
  layered.DimWithin=float.PositiveInfinity;
  layered.Clear();
  // v0.7.115/123: a cell changed in place (same face count, reused arrays) and its
  // changed cell must match a page built from scratch.
  {
   var cachedSlope=new[]{new NativeTerrainContours.Face{A=new(0,0,0),B=new(12,30,0),C=new(0,15,12)},new NativeTerrainContours.Face{A=new(12,30,0),B=new(12,-20,12),C=new(0,15,12)}};
   NativeTerrainContours.Face[] Flat(float h)=>new[]{new NativeTerrainContours.Face{A=new(12,h,0),B=new(24,h,0),C=new(12,h,12)}};
   var cachedR=new MinimapSurfaceRenderer(new Transform(),palette);
   cachedR.Begin();cachedR.Submit(0,0,cachedSlope,0,0.05f,MapElevation.VerticalScale);cachedR.Submit(1,0,Flat(0),0,0.05f,MapElevation.VerticalScale);cachedR.End();
   cachedR.Begin();cachedR.Submit(0,0,cachedSlope,0,0.05f,MapElevation.VerticalScale);cachedR.Submit(1,0,Flat(9),0,0.05f,MapElevation.VerticalScale);cachedR.End();
   var cachedMesh=Mesh.All.Last(m=>!m.destroyed);
   var freshR=new MinimapSurfaceRenderer(new Transform(),palette);
   freshR.Begin();freshR.Submit(0,0,cachedSlope,0,0.05f,MapElevation.VerticalScale);freshR.Submit(1,0,Flat(9),0,0.05f,MapElevation.VerticalScale);freshR.End();
   var freshMesh=Mesh.All.Last(m=>!m.destroyed);
   bool same=cachedMesh!=freshMesh && cachedMesh.Vertices.Length>9 && cachedMesh.Vertices.SequenceEqual(freshMesh.Vertices) && cachedMesh.subMeshCount==freshMesh.subMeshCount;
   for(int i=0;same && i<cachedMesh.subMeshCount;i++) same=cachedMesh.Triangles[i].SequenceEqual(freshMesh.Triangles[i]);
   Check(same,"a page rebuilt after one cell changed in place (reused arrays) matches one built from scratch");
   cachedR.Clear();freshR.Clear();
  }
  Console.WriteLine(checks+" cached renderer checks passed (engine doubles).");
 }
}

using UnityEngine;
using UnityEngine.UI;
namespace SecondChance
{
    // Ordinary UI texture triangles provide a soft trailing sector without
    // introducing a new shader or changing world-to-map projection.
    internal sealed class MinimapSweepImage : RawImage
    {
        public bool SweepEnabled;
        private void Update(){if(SweepEnabled) SetVerticesDirty();}
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            if(!SweepEnabled){base.OnPopulateMesh(mesh);return;}
            mesh.Clear();Rect r=rectTransform.rect,uv=uvRect;
            const int steps=96;
            for(int i=0;i<steps;i++)
            {
                float ageA=RadarSweep.Trail*i/steps,ageB=RadarSweep.Trail*(i+1)/steps;
                float a=(float)RadarSweep.Head(Time.unscaledTime)-ageA/RadarSweep.Period*Mathf.PI*2;
                float b=(float)RadarSweep.Head(Time.unscaledTime)-ageB/RadarSweep.Period*Mathf.PI*2;
                Vector2 p=Edge(a,r),q=Edge(b,r);
                Color ca=color,cb=color;ca.a*=Mathf.Pow(1-ageA/RadarSweep.Trail,0.65f);cb.a*=Mathf.Pow(1-ageB/RadarSweep.Trail,0.65f);
                int n=mesh.currentVertCount;
                mesh.AddVert(r.center,(ca+cb)*0.5f,new Vector2(uv.x+uv.width*0.5f,uv.y+uv.height*0.5f));
                mesh.AddVert(r.center+p,ca,new Vector2(uv.x+(p.x/r.width+0.5f)*uv.width,uv.y+(p.y/r.height+0.5f)*uv.height));
                mesh.AddVert(r.center+q,cb,new Vector2(uv.x+(q.x/r.width+0.5f)*uv.width,uv.y+(q.y/r.height+0.5f)*uv.height));
                mesh.AddTriangle(n,n+1,n+2);
            }
        }
        private static Vector2 Edge(float angle,Rect rect)
        {
            Vector2 d=new Vector2(Mathf.Sin(angle),Mathf.Cos(angle));
            float length=Mathf.Min(rect.width*0.5f/Mathf.Max(0.00001f,Mathf.Abs(d.x)),rect.height*0.5f/Mathf.Max(0.00001f,Mathf.Abs(d.y)));
            return d*length;
        }
    }
}

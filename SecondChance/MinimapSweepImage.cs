using UnityEngine;
using UnityEngine.UI;
namespace SecondChance
{
    // Ordinary UI texture triangles provide a soft trailing sector without
    // introducing a new shader or changing world-to-map projection.
    internal sealed class MinimapSweepImage : RawImage
    {
        public bool SweepEnabled;
        public float CutawayFraction {get;private set;}
        public void SetCutaway(float value)
        {
            value=System.Math.Max(0,System.Math.Min(0.95f,value));
            if(CutawayFraction==value)return;
            CutawayFraction=value;SetVerticesDirty();
        }
        public bool Whole {get;private set;}
        public void SetWhole(bool value){if(Whole==value)return;Whole=value;SetVerticesDirty();}
        private void Update(){if(SweepEnabled) SetVerticesDirty();}
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();Rect r=rectTransform.rect,uv=uvRect;
            const int steps=96;
            if(Whole)
            {
                // The floating model: the picture as it is, clear around it.
                for(int i=0;i<4;i++)
                {
                    float x=i==1||i==2?0.5f:-0.5f,y=i>1?0.5f:-0.5f;
                    Vertex(mesh,r,uv,new Vector2(x*r.width,y*r.height),color);
                }
                mesh.AddTriangle(0,2,1);mesh.AddTriangle(0,3,2);
                return;
            }
            if(!SweepEnabled && CutawayFraction>0)
            {
                // The local route replaces the upper view here. Leaving both
                // textures beneath the survivor blended unrelated floor layers.
                for(int i=0;i<steps;i++)
                {
                    Vector2 p=Edge(-i*Mathf.PI*2/steps,r),q=Edge(-((i+1)%steps)*Mathf.PI*2/steps,r);
                    for(int band=0;band<8;band++)
                    {
                        float a=band/8f,b=(band+1)/8f;
                        Color ca=color,cb=color;
                        ca.a=MapPresentation.BaseCutawayAlpha(color.a,1-a);cb.a=MapPresentation.BaseCutawayAlpha(color.a,1-b);
                        Ring(mesh,r,uv,p,q,CutawayFraction*(0.78f+0.22f*a),CutawayFraction*(0.78f+0.22f*b),ca,cb);
                    }
                    Ring(mesh,r,uv,p,q,CutawayFraction,1f,color,color);
                }
                return;
            }
            if(!SweepEnabled)
            {
                // Full disc (v0.7.77): one shared ring of vertices that closes on
                // itself. Starting it at the sweep head (an angle that grows with
                // game time) left the first and last wedges computed from
                // different rounded angles, a hairline crack from the centre to
                // the rim (live v0.7.72-76: a thin teal line in a random direction).
                int c=mesh.currentVertCount;
                mesh.AddVert(r.center,color,new Vector2(uv.x+uv.width*0.5f,uv.y+uv.height*0.5f));
                for(int i=0;i<steps;i++)
                {
                    Vector2 p=Edge(-i*Mathf.PI*2/steps,r);
                    mesh.AddVert(r.center+p,color,new Vector2(uv.x+(p.x/r.width+0.5f)*uv.width,uv.y+(p.y/r.height+0.5f)*uv.height));
                }
                for(int i=0;i<steps;i++) mesh.AddTriangle(c,c+1+i,c+1+(i+1)%steps);
                return;
            }
            for(int i=0;i<steps;i++)
            {
                float trail=RadarSweep.Trail;
                float ageA=trail*i/steps,ageB=trail*(i+1)/steps;
                // Wrapped before the float cast: the raw head loses precision after hours.
                float head=(float)(RadarSweep.Head(Time.unscaledTime)%(System.Math.PI*2));
                float a=head-ageA/RadarSweep.Period*Mathf.PI*2;
                float b=head-ageB/RadarSweep.Period*Mathf.PI*2;
                Vector2 p=Edge(a,r),q=Edge(b,r);
                Color ca=color,cb=color;
                if(SweepEnabled){ca.a*=RadarSweep.EchoAlpha(ageA);cb.a*=RadarSweep.EchoAlpha(ageB);}
                int n=mesh.currentVertCount;
                mesh.AddVert(r.center,(ca+cb)*0.5f,new Vector2(uv.x+uv.width*0.5f,uv.y+uv.height*0.5f));
                mesh.AddVert(r.center+p,ca,new Vector2(uv.x+(p.x/r.width+0.5f)*uv.width,uv.y+(p.y/r.height+0.5f)*uv.height));
                mesh.AddVert(r.center+q,cb,new Vector2(uv.x+(q.x/r.width+0.5f)*uv.width,uv.y+(q.y/r.height+0.5f)*uv.height));
                mesh.AddTriangle(n,n+1,n+2);
            }
        }
        private static void Ring(VertexHelper mesh,Rect rect,Rect uv,Vector2 p,Vector2 q,float inner,float outer,Color a,Color b)
        {
            int n=mesh.currentVertCount;
            Vertex(mesh,rect,uv,p*inner,a);Vertex(mesh,rect,uv,q*inner,a);
            Vertex(mesh,rect,uv,q*outer,b);Vertex(mesh,rect,uv,p*outer,b);
            mesh.AddTriangle(n,n+1,n+2);mesh.AddTriangle(n,n+2,n+3);
        }
        private static void Vertex(VertexHelper mesh,Rect rect,Rect uv,Vector2 p,Color tint)
        {
            mesh.AddVert(rect.center+p,tint,new Vector2(uv.x+(p.x/rect.width+0.5f)*uv.width,uv.y+(p.y/rect.height+0.5f)*uv.height));
        }
        private static Vector2 Edge(float angle,Rect rect)
        {
            Vector2 d=new Vector2(Mathf.Sin(angle),Mathf.Cos(angle));
            float length=Mathf.Min(rect.width,rect.height)*0.5f;
            return d*length;
        }
    }
}

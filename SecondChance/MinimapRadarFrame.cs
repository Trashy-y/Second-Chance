using UnityEngine;
using UnityEngine.UI;
namespace SecondChance
{
    // Geometry-only scope rim; faint backing keeps the game visible behind it.
    internal sealed class MinimapRadarFrame : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();Rect rect=rectTransform.rect;
            float radius=Mathf.Min(rect.width,rect.height)*0.5f;
            const int steps=128;
            Color backing=new Color(0.045f,0.05f,0.055f,0.08f);
            Color rim=new Color(0.64f,0.69f,0.72f,0.68f);
            for(int i=0;i<steps;i++)
            {
                float a=i*Mathf.PI*2/steps,b=(i+1)*Mathf.PI*2/steps;
                Vector2 p=new Vector2(Mathf.Sin(a),Mathf.Cos(a)),q=new Vector2(Mathf.Sin(b),Mathf.Cos(b));
                int n=mesh.currentVertCount;
                mesh.AddVert(rect.center,backing,Vector2.zero);
                mesh.AddVert(rect.center+p*(radius-2f),backing,Vector2.zero);
                mesh.AddVert(rect.center+q*(radius-2f),backing,Vector2.zero);
                mesh.AddVert(rect.center+p*(radius-2f),rim,Vector2.zero);
                mesh.AddVert(rect.center+q*(radius-2f),rim,Vector2.zero);
                mesh.AddVert(rect.center+p*radius,rim,Vector2.zero);
                mesh.AddVert(rect.center+q*radius,rim,Vector2.zero);
                mesh.AddTriangle(n,n+1,n+2);
                mesh.AddTriangle(n+3,n+5,n+6);mesh.AddTriangle(n+3,n+6,n+4);
            }
            // Fixed cardinal ticks; the longer bright north tick avoids a text label.
            for(int i=0;i<4;i++)
            {
                float angle=i*Mathf.PI*0.5f;
                Vector2 direction=new Vector2(Mathf.Sin(angle),Mathf.Cos(angle));
                Vector2 side=new Vector2(-direction.y,direction.x)*(i==0?1.6f:1f);
                Vector2 outer=rect.center+direction*(radius-2f),inner=rect.center+direction*(radius-(i==0?12f:8f));
                Color tick=i==0?new Color(0.91f,0.89f,0.72f,0.95f):new Color(0.64f,0.69f,0.72f,0.75f);
                int n=mesh.currentVertCount;
                mesh.AddVert(inner-side,tick,Vector2.zero);mesh.AddVert(inner+side,tick,Vector2.zero);
                mesh.AddVert(outer+side,tick,Vector2.zero);mesh.AddVert(outer-side,tick,Vector2.zero);
                mesh.AddTriangle(n,n+1,n+2);mesh.AddTriangle(n,n+2,n+3);
            }
        }
    }
}

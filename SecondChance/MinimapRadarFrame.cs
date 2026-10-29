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
        }
    }
}

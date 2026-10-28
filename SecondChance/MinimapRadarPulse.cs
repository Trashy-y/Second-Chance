using UnityEngine;
using UnityEngine.UI;
namespace SecondChance
{
    // A small clipped HUD mesh; no textures, terrain rebuilds or shader lookups.
    internal sealed class MinimapRadarPulse : MaskableGraphic
    {
        private float started=-10f;
        private const float Duration=0.75f;
        public void Trigger()
        {
            if(Time.unscaledTime-started<1.2f) return;
            started=Time.unscaledTime;SetVerticesDirty();
        }
        private void Update()
        { if(Time.unscaledTime-started<=Duration+0.1f) SetVerticesDirty(); }
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            float t=(Time.unscaledTime-started)/Duration;
            if(t<0 || t>1) return;
            Rect rect=rectTransform.rect;
            float radius=Mathf.Sqrt(rect.width*rect.width+rect.height*rect.height)*0.5f*t;
            Color tint=new Color(0.48f,0.94f,0.82f,0.32f*(1f-t));
            const int segments=80;
            for(int i=0;i<segments;i++)
            {
                float a=i*Mathf.PI*2/segments,b=(i+1)*Mathf.PI*2/segments;
                Vector2 p=new Vector2(Mathf.Cos(a),Mathf.Sin(a)),q=new Vector2(Mathf.Cos(b),Mathf.Sin(b));
                int index=mesh.currentVertCount;
                mesh.AddVert(rect.center+p*Mathf.Max(0,radius-1f),tint,Vector2.zero);
                mesh.AddVert(rect.center+p*(radius+1f),tint,Vector2.zero);
                mesh.AddVert(rect.center+q*(radius+1f),tint,Vector2.zero);
                mesh.AddVert(rect.center+q*Mathf.Max(0,radius-1f),tint,Vector2.zero);
                mesh.AddTriangle(index,index+1,index+2);mesh.AddTriangle(index,index+2,index+3);
            }
        }
    }
}

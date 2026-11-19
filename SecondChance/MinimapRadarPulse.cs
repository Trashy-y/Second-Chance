using UnityEngine;
using UnityEngine.UI;
namespace SecondChance
{
    // A continuous clockwise scanner beam, using the same screen-space clock.
    internal sealed class MinimapRadarPulse : MaskableGraphic
    {
        public void Trigger() { SetVerticesDirty(); }
        private void Update() { SetVerticesDirty(); }
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();Rect rect=rectTransform.rect;
            float angle=(float)RadarSweep.Head(Time.unscaledTime);
            Vector2 d=new Vector2(Mathf.Sin(angle),Mathf.Cos(angle));
            float length=Mathf.Min(rect.width,rect.height)*0.5f;
            // Faint, and starting clear of the survivor marker: a bold line from
            // the centre was being read as the facing direction.
            Vector2 side=new Vector2(-d.y,d.x)*0.5f,tip=rect.center+d*length,root=rect.center+d*(length*0.18f);
            Color tint=new Color(0.48f,0.94f,0.82f,0.2f);
            mesh.AddVert(root-side,tint,Vector2.zero);mesh.AddVert(tip-side,tint,Vector2.zero);
            mesh.AddVert(tip+side,tint,Vector2.zero);mesh.AddVert(root+side,tint,Vector2.zero);
            mesh.AddTriangle(0,1,2);mesh.AddTriangle(0,2,3);
        }
    }
}

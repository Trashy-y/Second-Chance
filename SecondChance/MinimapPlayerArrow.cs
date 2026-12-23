using UnityEngine;
using UnityEngine.UI;
namespace SecondChance
{
    // The player occupies the map origin. Keep its arrow in the HUD overlay so
    // an upper floor cannot depth-occlude it in the all-elevation view.
    // A dark-backed locator ring plus a large outlined arrow make "where am I"
    // readable over any terrain colour.
    internal sealed class MinimapPlayerArrow : MaskableGraphic
    {
        // White is the one bright tone the height colours never use (v0.7.203);
        // the old yellow arrow blended into gold ground above the survivor.
        // Tip, left tail, notch, right tail.
        private static readonly Vector2[] Body={new Vector2(0,12),new Vector2(-8.5f,-9),new Vector2(0,-4.5f),new Vector2(8.5f,-9)};
        private static readonly Vector2[] Outline={new Vector2(0,17.5f),new Vector2(-13,-14),new Vector2(0,-7.5f),new Vector2(13,-14)};
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            // Locator: faint dark disc, then a white ring with a dark edge.
            Disc(mesh,17f,new Color(0.02f,0.03f,0.03f,0.3f));
            Ring(mesh,16f,19.5f,new Color(0.02f,0.03f,0.03f,0.85f));
            Ring(mesh,17f,18.5f,new Color(1f,1f,1f,0.95f));
            Arrow(mesh,Outline,new Color(0.02f,0.025f,0.025f,1f));
            Arrow(mesh,Body,Color.white);
        }
        private static void Arrow(VertexHelper mesh,Vector2[] points,Color tint)
        {
            int start=mesh.currentVertCount;
            foreach(var p in points)mesh.AddVert(p,tint,Vector2.zero);
            mesh.AddTriangle(start,start+2,start+1);mesh.AddTriangle(start,start+3,start+2);
        }
        private static void Disc(VertexHelper mesh,float radius,Color tint)
        {
            const int steps=32;int centre=mesh.currentVertCount;
            mesh.AddVert(Vector2.zero,tint,Vector2.zero);
            for(int i=0;i<=steps;i++){float a=i*Mathf.PI*2/steps;mesh.AddVert(new Vector2(Mathf.Sin(a),Mathf.Cos(a))*radius,tint,Vector2.zero);}
            for(int i=0;i<steps;i++)mesh.AddTriangle(centre,centre+1+i,centre+2+i);
        }
        private static void Ring(VertexHelper mesh,float inner,float outer,Color tint)
        {
            const int steps=32;int start=mesh.currentVertCount;
            for(int i=0;i<=steps;i++)
            {
                float a=i*Mathf.PI*2/steps;var d=new Vector2(Mathf.Sin(a),Mathf.Cos(a));
                mesh.AddVert(d*inner,tint,Vector2.zero);mesh.AddVert(d*outer,tint,Vector2.zero);
            }
            for(int i=0;i<steps;i++){int n=start+i*2;mesh.AddTriangle(n,n+1,n+3);mesh.AddTriangle(n,n+3,n+2);}
        }
    }
}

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
        // Compact: roughly the original arrow size; the ring does the locating.
        private const float Scale=0.8f;
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            // Locator: soft dark disc, then a thin bright ring the terrain cannot hide.
            Disc(mesh,10.5f,new Color(0.02f,0.03f,0.03f,0.5f));
            Ring(mesh,9.3f,10.5f,new Color(1f,0.88f,0.3f,0.85f));
            Vector2[] points={new Vector2(-2,-8),new Vector2(2,-8),new Vector2(-2,1),new Vector2(2,1),
                new Vector2(-7,1),new Vector2(0,10),new Vector2(7,1)};
            for(int pass=0;pass<2;pass++)
            {
                float scale=Scale*(pass==0?1.3f:1f);int start=mesh.currentVertCount;
                Color tint=pass==0?new Color(0.02f,0.025f,0.025f,1):new Color(1,0.85f,0.2f,1);
                foreach(var p in points) mesh.AddVert(p*scale,tint,Vector2.zero);
                mesh.AddTriangle(start,start+1,start+3);mesh.AddTriangle(start,start+3,start+2);
                mesh.AddTriangle(start+4,start+6,start+5);
            }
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

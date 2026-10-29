using UnityEngine;
using UnityEngine.UI;
namespace SecondChance
{
    // Small text-free height cue beside an icon; its world anchor stays untouched.
    internal sealed class MinimapElevationBadge : MaskableGraphic
    {
        public int Direction {get;private set;}
        public void SetDirection(int value){if(Direction==value)return;Direction=value;SetVerticesDirty();}
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();if(Direction==0)return;
            for(int pass=0;pass<2;pass++)
            {
                Color tint=pass==0?new Color(0.015f,0.025f,0.03f,color.a):color;
                float width=pass==0?1.5f:0.7f;
                Segment(mesh,new Vector2(-3,-1*Direction),new Vector2(0,2*Direction),width,tint);
                Segment(mesh,new Vector2(0,2*Direction),new Vector2(3,-1*Direction),width,tint);
            }
        }
        private static void Segment(VertexHelper mesh,Vector2 a,Vector2 b,float width,Color tint)
        {
            Vector2 delta=b-a;float length=Mathf.Sqrt(delta.x*delta.x+delta.y*delta.y);
            Vector2 side=new Vector2(-delta.y,delta.x)*(width/length);int n=mesh.currentVertCount;
            mesh.AddVert(a-side,tint,Vector2.zero);mesh.AddVert(a+side,tint,Vector2.zero);
            mesh.AddVert(b+side,tint,Vector2.zero);mesh.AddVert(b-side,tint,Vector2.zero);
            mesh.AddTriangle(n,n+1,n+2);mesh.AddTriangle(n,n+2,n+3);
        }
    }
}

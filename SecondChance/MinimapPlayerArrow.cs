using UnityEngine;
using UnityEngine.UI;
namespace SecondChance
{
    // The player occupies the map origin. Keep its arrow in the HUD overlay so
    // an upper floor cannot depth-occlude it in the all-elevation view.
    internal sealed class MinimapPlayerArrow : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Vector2[] points={new Vector2(-2,-8),new Vector2(2,-8),new Vector2(-2,1),new Vector2(2,1),
                new Vector2(-7,1),new Vector2(0,10),new Vector2(7,1)};
            for(int pass=0;pass<2;pass++)
            {
                float scale=pass==0?1.2f:1f;int start=mesh.currentVertCount;
                Color tint=pass==0?new Color(0.025f,0.035f,0.035f,1):new Color(1,0.85f,0.2f,1);
                foreach(var p in points) mesh.AddVert(p*scale,tint,Vector2.zero);
                mesh.AddTriangle(start,start+1,start+3);mesh.AddTriangle(start,start+3,start+2);
                mesh.AddTriangle(start+4,start+6,start+5);
            }
        }
    }
}

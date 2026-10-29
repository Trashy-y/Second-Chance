using UnityEngine;
namespace SecondChance
{
    internal sealed partial class MinimapSurfaceRenderer
    {
        public int SweepVisiblePages {get;private set;}
        public void UpdateSweep(Camera camera,bool enabled)
        {
            SweepVisiblePages=0;
            foreach(var page in pages.Values)
            {
                bool visible=true;
                if(enabled)
                {
                    Bounds bounds=page.Mesh.bounds;
                    Vector3 c=camera.WorldToViewportPoint(root.transform.TransformPoint(bounds.center));
                    float radius=0;
                    for(int i=0;i<8;i++)
                    {
                        Vector3 offset=new Vector3((i&1)==0?-bounds.extents.x:bounds.extents.x,(i&2)==0?-bounds.extents.y:bounds.extents.y,(i&4)==0?-bounds.extents.z:bounds.extents.z);
                        Vector3 corner=camera.WorldToViewportPoint(root.transform.TransformPoint(bounds.center+offset));
                        radius=Mathf.Max(radius,new Vector2(corner.x-c.x,corner.y-c.y).magnitude);
                    }
                    visible=RadarSweep.Visible(c.x-0.5f,c.y-0.5f,radius,Time.unscaledTime);
                }
                page.Renderer.enabled=visible;
                if(visible) SweepVisiblePages++;
            }
        }
    }
}

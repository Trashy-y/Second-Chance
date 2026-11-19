using UnityEngine;
namespace SecondChance
{
    internal sealed partial class MinimapSurfaceRenderer
    {
        public int SweepVisiblePages {get;private set;}
        // Express the camera direction in page space so face winding can be
        // chosen there. InverseTransformVector includes ancestor scale, which
        // is what facing requires; a mirrored ancestor reverses winding.
        public void SetView(Camera camera)
        {
            if(!camera || !root) return;
            Vector3 local=root.transform.InverseTransformVector(-camera.transform.forward);
            Vector3 s=root.transform.lossyScale;
            if(s.x*s.y*s.z<0) local=-local;
            SetViewDirection(local.x,local.y,local.z);
        }
        public void UpdateSweep(Camera camera,bool enabled)
        {
            SweepVisiblePages=0;
            Vector3 xAxis=Vector3.zero,yAxis=Vector3.zero,zAxis=Vector3.zero;
            bool affine=enabled && camera.orthographic;
            if(affine)
            {
                // Use vectors rather than subtracting projected distant points:
                // translation must not reduce precision in large stages.
                Matrix4x4 view=camera.projectionMatrix*camera.worldToCameraMatrix*root.transform.localToWorldMatrix;
                xAxis=view.MultiplyVector(Vector3.right)*0.5f;
                yAxis=view.MultiplyVector(Vector3.up)*0.5f;
                zAxis=view.MultiplyVector(Vector3.forward)*0.5f;
            }
            foreach(var page in pages.Values)
            {
                bool visible=true;
                if(enabled)
                {
                    Bounds bounds=page.Mesh.bounds;
                    Vector3 c=camera.WorldToViewportPoint(root.transform.TransformPoint(bounds.center));
                    float radius=0;
                    if(affine)
                        radius=ProjectedBounds.Radius(xAxis.x*bounds.extents.x,xAxis.y*bounds.extents.x,
                            yAxis.x*bounds.extents.y,yAxis.y*bounds.extents.y,
                            zAxis.x*bounds.extents.z,zAxis.y*bounds.extents.z);
                    else for(int i=0;i<8;i++)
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

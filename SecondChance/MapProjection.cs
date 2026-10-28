using System;
namespace SecondChance
{
    internal static class MapProjection
    {
        // Maps camera viewport coordinates through the actual displayed texture region.
        public static bool TryPanel(float vx,float vy,float depth,float uvX,float uvY,float uvWidth,float uvHeight,
            float width,float height,float margin,out float x,out float y)
        {
            x=y=0;
            if(depth<=0 || width<=0 || height<=0 || Math.Abs(uvWidth)<0.00001f || Math.Abs(uvHeight)<0.00001f) return false;
            float u=(vx-uvX)/uvWidth,v=(vy-uvY)/uvHeight;
            if(float.IsNaN(u+v)||float.IsInfinity(u+v)) return false;
            x=(u-0.5f)*width;y=(v-0.5f)*height;
            return u>=margin/width && u<=1-margin/width && v>=margin/height && v<=1-margin/height;
        }
    }
}

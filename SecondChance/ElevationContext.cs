using System;
using P=SecondChance.TerrainContours.Point;
namespace SecondChance
{
    // Higher layers remain present as world-aligned hologram hatching. Opaque
    // upper floors would hide the very lower routes the all-height view reveals.
    internal sealed class ElevationContext
    {
        private readonly SurfaceClipper solid=new SurfaceClipper(),hatch=new SurfaceClipper();
        public void Visit(P a,P b,P c,float playerY,Action<P,P,P> visitor)
        {
            float minX=Math.Min(a.X,Math.Min(b.X,c.X)),maxX=Math.Max(a.X,Math.Max(b.X,c.X));
            float minZ=Math.Min(a.Z,Math.Min(b.Z,c.Z)),maxZ=Math.Max(a.Z,Math.Max(b.Z,c.Z));
            float threshold=playerY+24;
            if(Math.Max(a.Y,Math.Max(b.Y,c.Y))<=threshold) {visitor(a,b,c);return;}
            var polygon=solid.Clip(a,b,c,minX,maxX,minZ,maxZ,-float.MaxValue,threshold);
            for(int i=1;i+1<polygon.Count;i++) Emit(polygon[0],polygon[i],polygon[i+1],visitor);
            for(float x=(float)Math.Floor(minX/4)*4;x<=maxX;x+=4)
            {
                var strip=hatch.Clip(a,b,c,x,x+0.65f,minZ,maxZ,threshold,float.MaxValue);
                for(int i=1;i+1<strip.Count;i++) Emit(strip[0],strip[i],strip[i+1],visitor);
            }
        }
        private static void Emit(P a,P b,P c,Action<P,P,P> visitor)
        {if(SurfaceChunkCache.AreaSquared(a,b,c)>0.000001f) visitor(a,b,c);}
    }
}

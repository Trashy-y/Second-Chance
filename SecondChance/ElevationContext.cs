using System;
using P=SecondChance.TerrainContours.Point;
namespace SecondChance
{
    // Preserve whole floor triangles at every height. Confirmed local roofs
    // are handled separately by TerrainCutaway, never by decorative holes.
    internal sealed class ElevationContext
    {
        public void Visit(P a,P b,P c,float playerY,Action<P,P,P> visitor)
        {
            if(SurfaceChunkCache.AreaSquared(a,b,c)>0.000001f)visitor(a,b,c);
        }
    }
}

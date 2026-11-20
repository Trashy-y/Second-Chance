using System;
using System.Collections.Generic;
namespace SecondChance
{
    // A height range across a hillside is not evidence of a roof. Require two
    // hits in the same narrow vertical column before cutting the upper floor.
    internal sealed class TerrainCutaway
    {
        public bool AllElevations {get;set;}
        private float DefaultCeiling(float playerY)=>AllElevations?float.MaxValue:playerY+32f;
        private readonly Dictionary<(int X,int Z),(float Low,float High)> columns =
            new Dictionary<(int,int),(float,float)>();
        public void Clear() => columns.Clear();
        public void Add(float x,float y,float z)
        {
            if(float.IsNaN(x+y+z) || float.IsInfinity(x+y+z)) return;
            var key=((int)Math.Floor(x/2f),(int)Math.Floor(z/2f));
            if(columns.TryGetValue(key,out var value))
                columns[key]=(Math.Min(value.Low,y),Math.Max(value.High,y));
            else columns[key]=(y,y);
        }
        public float CeilingAt(float x,float z,float playerY)
        {
            return ColumnCeiling((int)Math.Floor(x/2f),(int)Math.Floor(z/2f),playerY);
        }
        // The cut sits above the column's lowest floor, but never below the
        // survivor's own feet plus headroom: a column spanning a lower floor,
        // the survivor's ledge and a roof must not erase the ledge itself.
        public const float Headroom=4f;
        private static float RoofCut(float low,float playerY)=>Math.Max(low+8f,playerY+Headroom);
        private float ColumnCeiling(int x,int z,float playerY)
        {
            if(columns.TryGetValue((x,z),out var pair) && pair.High-pair.Low>12f &&
                Math.Abs(playerY-pair.Low)<=12f && playerY<pair.High-5f)
                return Math.Min(DefaultCeiling(playerY),RoofCut(pair.Low,playerY));
            return DefaultCeiling(playerY);
        }
        private readonly SurfaceClipper clipper=new SurfaceClipper();
        // A roof in one 2m column must not cut an adjacent slope across the whole
        // 12m cache cell. Subdivide only confirmed roof cells at their true columns.
        public void VisitClipped(TerrainContours.Point a,TerrainContours.Point b,TerrainContours.Point c,
            int cellX,int cellZ,float playerY,float coarseCeiling,
            Action<TerrainContours.Point,TerrainContours.Point,TerrainContours.Point> visitor)
        {
            float size=coarseCeiling<playerY+32f?2f:12f;
            float minX=Math.Min(a.X,Math.Min(b.X,c.X)),maxX=Math.Max(a.X,Math.Max(b.X,c.X));
            float minZ=Math.Min(a.Z,Math.Min(b.Z,c.Z)),maxZ=Math.Max(a.Z,Math.Max(b.Z,c.Z));
            for(float x=cellX*12f;x<(cellX+1)*12f;x+=size)
            for(float z=cellZ*12f;z<(cellZ+1)*12f;z+=size)
            {
                if(maxX<x || minX>x+size || maxZ<z || minZ>z+size) continue;
                float high=size==12f?DefaultCeiling(playerY):CeilingAt(x+1,z+1,playerY);
                var polygon=clipper.Clip(a,b,c,x,x+size,z,z+size,AllElevations?-float.MaxValue:playerY-24f,high);
                for(int i=1;i+1<polygon.Count;i++)
                    if(SurfaceChunkCache.AreaSquared(polygon[0],polygon[i],polygon[i+1])>0.000001f)
                        visitor(polygon[0],polygon[i],polygon[i+1]);
            }
        }
        public float Ceiling(int cellX,int cellZ,float playerY)
        {
            float top=DefaultCeiling(playerY);
            for(int x=cellX*6;x<(cellX+1)*6;x++)
            for(int z=cellZ*6;z<(cellZ+1)*6;z++)
                if(columns.TryGetValue((x,z),out var pair) && pair.High-pair.Low>12f &&
                    Math.Abs(playerY-pair.Low)<=12f && playerY<pair.High-5f)
                    top=Math.Min(top,RoofCut(pair.Low,playerY));
            return top;
        }
    }
}

using System;
using System.Collections.Generic;
namespace SecondChance
{
    // A height range across a hillside is not evidence of a roof. Require two
    // hits in the same narrow vertical column before cutting the upper floor.
    internal sealed class TerrainCutaway
    {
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
        public float Ceiling(int cellX,int cellZ,float playerY)
        {
            float top=playerY+32f;
            for(int x=cellX*6;x<(cellX+1)*6;x++)
            for(int z=cellZ*6;z<(cellZ+1)*6;z++)
                if(columns.TryGetValue((x,z),out var pair) && pair.High-pair.Low>12f &&
                    Math.Abs(playerY-pair.Low)<=12f && playerY<pair.High-5f)
                    top=Math.Min(top,pair.Low+8f);
            return top;
        }
    }
}

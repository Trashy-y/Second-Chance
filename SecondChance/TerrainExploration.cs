using System;
using System.Collections.Generic;
namespace SecondChance
{
    internal sealed class TerrainExploration
    {
        public const float CellSize=12f;
        public float RevealRadius=128f;
        private readonly HashSet<(int X,int Z)> cells=new HashSet<(int,int)>();
        private bool hasPrevious;
        private float previousX,previousZ,previousRadius;
        public int Count=>cells.Count;
        public IEnumerable<(int X,int Z)> Cells=>cells;
        public bool Contains(int x,int z)=>cells.Contains((x,z));
        public void Clear() { cells.Clear(); hasPrevious=false; }
        public bool Visit(float x,float z)
        {
            if(float.IsNaN(x+z)||float.IsInfinity(x+z)) return false;
            int before=cells.Count;
            float dx=x-previousX,dz=z-previousZ;
            float distance=(float)Math.Sqrt(dx*dx+dz*dz);
            // A large reveal disk is unchanged at HUD scale after sub-metre steps.
            // Accumulate movement from the last actual reveal, including radius edits.
            if(hasPrevious && distance<1f && RevealRadius==previousRadius) return false;
            // Interpolate ordinary movement, but do not reveal a corridor across teleports.
            int steps=hasPrevious && distance<=96 ? Math.Max(1,(int)Math.Ceiling(distance/6)) : 1;
            for(int i=1;i<=steps;i++)
            {
                float px=steps==1?x:previousX+dx*i/steps,pz=steps==1?z:previousZ+dz*i/steps;
                int cx=(int)Math.Floor(px/CellSize),cz=(int)Math.Floor(pz/CellSize);
                int extent=(int)Math.Ceiling(RevealRadius/CellSize);
                for(int ox=-extent;ox<=extent;ox++) for(int oz=-extent;oz<=extent;oz++)
                {
                    int a=cx+ox,b=cz+oz;
                    float nx=Math.Max(a*CellSize,Math.Min(px,(a+1)*CellSize));
                    float nz=Math.Max(b*CellSize,Math.Min(pz,(b+1)*CellSize));
                    if((nx-px)*(nx-px)+(nz-pz)*(nz-pz)<=RevealRadius*RevealRadius) cells.Add((a,b));
                }
            }
            hasPrevious=true; previousX=x; previousZ=z; previousRadius=RevealRadius;
            return cells.Count!=before;
        }
        public void Visible(float x,float z,float radius,List<(int X,int Z)> output,bool sortByDistance=true)
        {
            output.Clear();
            foreach(var c in cells)
            {
                float dx=(c.X+0.5f)*CellSize-x,dz=(c.Z+0.5f)*CellSize-z;
                if(dx*dx+dz*dz<=radius*radius) output.Add(c);
            }
            if(sortByDistance) output.Sort((a,b)=>Distance(a,x,z).CompareTo(Distance(b,x,z)));
        }
        private static float Distance((int X,int Z) c,float x,float z)
        { float dx=(c.X+0.5f)*CellSize-x,dz=(c.Z+0.5f)*CellSize-z;return dx*dx+dz*dz; }
    }
}

using System;
using System.Collections.Generic;
namespace SecondChance
{
    internal readonly struct RadarRevealProjection
    {
        public readonly float Xx,Xy,Zx,Zy;
        public readonly double Time;
        public RadarRevealProjection(float xx,float xy,float zx,float zy,double time)
        {Xx=xx;Xy=xy;Zx=zx;Zy=zy;Time=time;}
    }
    // Discovery is persistent in world cells. Rotation changes where NEW cells
    // are admitted, never the opacity or visibility of cells already mapped.
    internal sealed class RadarDiscovery
    {
        private readonly HashSet<(int,int)> known=new HashSet<(int,int)>();
        private bool hasClock;
        private double previousTime;
        public int Count=>known.Count;
        public bool Contains(int x,int z)=>known.Contains((x,z));
        public void Pause(){hasClock=false;}
        public void Clear(){known.Clear();Pause();}
        public bool Reveal(IEnumerable<(int X,int Z)> candidates,float playerX,float playerZ,RadarRevealProjection projection)
        {
            double now=projection.Time;
            float determinant=projection.Xx*projection.Zy-projection.Xy*projection.Zx;
            if(double.IsNaN(now)||double.IsInfinity(now)||float.IsNaN(playerX+playerZ+determinant)||
                float.IsInfinity(playerX+playerZ+determinant)||Math.Abs(determinant)<1e-12)return false;
            double elapsed=hasClock && now>=previousTime?now-previousTime:0;
            // Include the interval traversed between updates, not just a thin
            // instantaneous line. Long staged builds cannot skip a sector.
            double window=Math.Min(RadarSweep.Period,elapsed+0.15);
            int before=known.Count;
            foreach(var key in candidates)
            {
                if(known.Contains(key))continue;
                float dx=(key.X+0.5f)*TerrainExploration.CellSize-playerX;
                float dz=(key.Z+0.5f)*TerrainExploration.CellSize-playerZ;
                // Immediate local ground keeps the survivor oriented at startup.
                if(dx*dx+dz*dz<=24f*24f || RadarSweep.Age(
                    dx*projection.Xx+dz*projection.Zx,dx*projection.Xy+dz*projection.Zy,now)<=window)
                    known.Add(key);
            }
            hasClock=true;previousTime=now;
            return known.Count!=before;
        }
    }
}

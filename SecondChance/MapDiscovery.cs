using System;
using System.Collections.Generic;

namespace SecondChance
{
    // Persist only visited volumes, not every scanner-visible object on the stage.
    // Height is included so a chest on a bridge is not revealed from far below.
    internal sealed class MapDiscovery
    {
        private readonly HashSet<(int, int, int)> cells = new HashSet<(int, int, int)>();
        private const float CellSize = 8f;
        private (int,int,int,int)? lastVisit;
        public int Count => cells.Count;
        public void Clear() { cells.Clear(); lastVisit=null; }
        public void Visit(float x, float y, float z, float radius=128f)
        {
            if (!Finite(x) || !Finite(y) || !Finite(z)) return;
            int cx = Cell(x), cy = Cell(y), cz = Cell(z);
            int extent=(int)Math.Ceiling(Math.Max(64,Math.Min(512,radius))/CellSize);
            if (lastVisit == (cx,cy,cz,extent)) return;
            // The previous disk is already in cells. Subtract its row interval
            // before inserting, so walking at 512m does not rehash every volume.
            for (int dx = -extent; dx <= extent; dx++)
            {
                int cellX=cx+dx;
                int reach=(int)Math.Floor(Math.Sqrt(extent*extent-dx*dx));
                int first=cz-reach,last=cz+reach;
                for (int dy = -4; dy <= 4; dy++)
                {
                    int cellY=cy+dy;
                    if(lastVisit.HasValue)
                    {
                        var old=lastVisit.Value;
                        int oldDx=cellX-old.Item1;
                        if(Math.Abs(oldDx)<=old.Item4 && Math.Abs(cellY-old.Item2)<=4)
                        {
                            int oldReach=(int)Math.Floor(Math.Sqrt(old.Item4*old.Item4-oldDx*oldDx));
                            AddRow(cellX,cellY,first,Math.Min(last,old.Item3-oldReach-1));
                            AddRow(cellX,cellY,Math.Max(first,old.Item3+oldReach+1),last);
                            continue;
                        }
                    }
                    AddRow(cellX,cellY,first,last);
                }
            }
            lastVisit=(cx,cy,cz,extent);
        }
        private void AddRow(int x,int y,int first,int last)
        { for(int z=first;z<=last;z++) cells.Add((x,y,z)); }
        public bool Contains(float x, float y, float z) =>
            Finite(x) && Finite(y) && Finite(z) && cells.Contains((Cell(x), Cell(y), Cell(z)));
        private static int Cell(float v) => (int)Math.Floor(v / CellSize);
        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}

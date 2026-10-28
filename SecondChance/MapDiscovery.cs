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
            lastVisit=(cx,cy,cz,extent);
            for (int dx = -extent; dx <= extent; dx++)
                for (int dy = -4; dy <= 4; dy++)
                    for (int dz = -extent; dz <= extent; dz++)
                        if (dx * dx + dz * dz <= extent*extent)
                            cells.Add((cx + dx, cy + dy, cz + dz));
        }
        public bool Contains(float x, float y, float z) =>
            Finite(x) && Finite(y) && Finite(z) && cells.Contains((Cell(x), Cell(y), Cell(z)));
        private static int Cell(float v) => (int)Math.Floor(v / CellSize);
        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}

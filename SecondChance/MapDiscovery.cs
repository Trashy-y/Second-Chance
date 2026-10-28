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
        private (int,int,int)? lastVisit;
        public int Count => cells.Count;
        public void Clear() { cells.Clear(); lastVisit=null; }
        public void Visit(float x, float y, float z)
        {
            if (!Finite(x) || !Finite(y) || !Finite(z)) return;
            int cx = Cell(x), cy = Cell(y), cz = Cell(z);
            if (lastVisit == (cx,cy,cz)) return;
            lastVisit=(cx,cy,cz);
            for (int dx = -16; dx <= 16; dx++)
                for (int dy = -4; dy <= 4; dy++)
                    for (int dz = -16; dz <= 16; dz++)
                        if (dx * dx + dz * dz <= 256)
                            cells.Add((cx + dx, cy + dy, cz + dz));
        }
        public bool Contains(float x, float y, float z) =>
            Finite(x) && Finite(y) && Finite(z) && cells.Contains((Cell(x), Cell(y), Cell(z)));
        private static int Cell(float v) => (int)Math.Floor(v / CellSize);
        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}

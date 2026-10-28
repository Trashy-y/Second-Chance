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
        public int Count => cells.Count;
        public void Clear() => cells.Clear();
        public void Visit(float x, float y, float z)
        {
            if (!Finite(x) || !Finite(y) || !Finite(z)) return;
            int cx = Cell(x), cy = Cell(y), cz = Cell(z);
            for (int dx = -8; dx <= 8; dx++)
                for (int dy = -2; dy <= 2; dy++)
                    for (int dz = -8; dz <= 8; dz++)
                        if (dx * dx + dz * dz <= 64)
                            cells.Add((cx + dx, cy + dy, cz + dz));
        }
        public bool Contains(float x, float y, float z) =>
            Finite(x) && Finite(y) && Finite(z) && cells.Contains((Cell(x), Cell(y), Cell(z)));
        private static int Cell(float v) => (int)Math.Floor(v / CellSize);
        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    }
}

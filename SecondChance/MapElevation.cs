using System;
namespace SecondChance
{
    // A continuous height range, quantized to ordinary material colors so the
    // established game shader remains usable. No terrain is rejected by height.
    internal static class MapElevation
    {
        public const int Bands=13;
        public const int FillMaterial=21, ContourMaterial=FillMaterial+Bands;
        public const int MaterialCount=ContourMaterial+Bands;
        public const float VerticalScale=0.06f;
        private static readonly float[] boundaries={-96,-60,-36,-20,-10,-4,4,10,20,36,60,96};
        public static float LowerBoundary(int band)=>band<=0?-float.MaxValue:band>=Bands?float.MaxValue:boundaries[band-1];
        // Finer steps around the survivor distinguish ordinary hills; distant
        // elevations retain broad bands without removing deep floors.
        public static int Band(float relativeY)
        {
            float height=Math.Abs(relativeY);
            int step=height<4?0:height<10?1:height<20?2:height<36?3:height<60?4:height<96?5:6;
            return 6+(relativeY<0?-step:step);
        }
    }
}

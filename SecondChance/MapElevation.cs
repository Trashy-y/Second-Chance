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
        public const float VerticalScale=0.03f;
        public static int Band(float relativeY) => Math.Max(0,Math.Min(Bands-1,(int)Math.Floor((relativeY+104f)/16f)));
    }
}

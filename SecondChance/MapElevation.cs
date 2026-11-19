using System;
namespace SecondChance
{
    // A continuous height range, quantized to ordinary material colors so the
    // established game shader remains usable. No terrain is rejected by height.
    internal static class MapElevation
    {
        public const int Bands=13;
        public const int FillMaterial=21, ContourMaterial=FillMaterial+Bands;
        // Same hues, darker: floors on a stacked level other than the survivor's.
        public const int DimFillMaterial=ContourMaterial+Bands;
        public const int MaterialCount=DimFillMaterial+Bands;
        public const float DimValue=0.38f;
        public const int SurvivorBand=Bands/2; // |relative height| < 4m.
        // Readability: the survivor's own height reads brightest; neighbours
        // stay clear; distant heights recede. Hue (height) is unchanged.
        // Returns (color value multiplier, emission multiplier).
        public static (float Value,float Emission) Emphasis(int band)
        {
            int distance=Math.Abs(band-SurvivorBand);
            return distance==0?(1.25f,3.2f):distance==1?(1f,1.4f):distance==2?(0.8f,0.6f):(0.62f,0.3f);
        }
        public static bool IsFill(int material)=>material>=FillMaterial && material<ContourMaterial;
        public static bool IsContour(int material)=>material>=ContourMaterial && material<DimFillMaterial;
        public static bool IsDimFill(int material)=>material>=DimFillMaterial && material<MaterialCount;
        public const float VerticalScale=0.06f;
        private static readonly float[] boundaries={-96,-60,-36,-20,-10,-4,4,10,20,36,60,96};
        private static readonly float[] heights={0,4,10,20,36,60,96};
        private static readonly (float R,float G,float B)[] palette={
            (0.13f,0.09f,0.34f), // Deep violet: far below.
            (0.055f,0.21f,0.43f), // Blue.
            (0.055f,0.34f,0.40f), // Cyan.
            (0.12f,0.37f,0.37f), // Teal: survivor level, retained from30.
            (0.34f,0.43f,0.14f), // Lime.
            (0.48f,0.36f,0.18f), // Amber.
            (0.48f,0.16f,0.12f)  // Coral: far above.
        };
        public static float LowerBoundary(int band)=>band<=0?-float.MaxValue:band>=Bands?float.MaxValue:boundaries[band-1];
        public static float HeightPosition(float relativeY)
        {
            if(float.IsNaN(relativeY))return 0.5f;
            float height=Math.Abs(relativeY);int step=1;
            while(step<heights.Length && height>heights[step])step++;
            if(step==heights.Length)return relativeY<0?0:1;
            float fraction=(height-heights[step-1])/(heights[step]-heights[step-1]);
            return 0.5f+(relativeY<0?-1:1)*(step-1+fraction)/12f;
        }
        // Floor, contour and icon hues share one palette. Bright variants only
        // normalize value; they never invent a different height/color scale.
        public static (float R,float G,float B) Tint(float position,bool bright)
        {
            float t=Math.Max(0,Math.Min(1,position));
            float scaled=t*(palette.Length-1);int index=Math.Min(palette.Length-2,(int)scaled);
            float a=scaled-index;var low=palette[index];var high=palette[index+1];
            float r=low.R+(high.R-low.R)*a,g=low.G+(high.G-low.G)*a,b=low.B+(high.B-low.B)*a;
            float scale=bright?1f/Math.Max(r,Math.Max(g,b)):1f;
            return(r*scale,g*scale,b*scale);
        }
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

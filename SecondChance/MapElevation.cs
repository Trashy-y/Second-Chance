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
        public const float DimValue=0.55f;
        public const int SurvivorBand=Bands/2; // |relative height| < 8m (v0.7.188: was 4m; a small incline read as far off the ground).
        // Readability: the survivor's own height reads brightest; neighbours
        // stay clear; distant heights recede. Hue (height) is unchanged.
        // Returns (color value multiplier, emission multiplier).
        public static (float Value,float Emission) Emphasis(int band)
        {
            int distance=Math.Abs(band-SurvivorBand);
            return distance==0?(1.25f,3.2f):distance==1?(1f,1.4f):distance==2?(0.92f,0.6f):(0.85f,0.3f);
        }
        public static bool IsFill(int material)=>material>=FillMaterial && material<ContourMaterial;
        public static bool IsContour(int material)=>material>=ContourMaterial && material<DimFillMaterial;
        public static bool IsDimFill(int material)=>material>=DimFillMaterial && material<MaterialCount;
        public const float VerticalScale=0.06f;
        private static readonly float[] boundaries={-96,-64,-44,-28,-16,-8,8,16,28,44,64,96};
        private static readonly float[] heights={0,8,16,28,44,64,96};
        // Cool below, teal at the survivor's level, warm above (v0.7.201). The
        // old browns above all looked alike: 10m up read the same as 60m up.
        // Far above turns to dark rust so big roofs do not shout.
        private static readonly (float R,float G,float B)[] palette={
            (0.07f,0.10f,0.30f),  // -96m: navy, still clearly floor.
            (0.07f,0.13f,0.38f),
            (0.07f,0.17f,0.47f),
            (0.08f,0.23f,0.57f),
            (0.10f,0.33f,0.66f),
            (0.12f,0.46f,0.70f),  // -8m: light blue.
            (0.16f,0.58f,0.55f),  // Survivor level: bright teal.
            (0.42f,0.64f,0.30f),  // +8m: green.
            (0.72f,0.66f,0.26f),  // +16m: gold.
            (0.78f,0.50f,0.20f),  // +28m: orange.
            (0.62f,0.33f,0.18f),
            (0.48f,0.23f,0.15f),
            (0.36f,0.16f,0.13f)   // +96m: dark rust, recedes.
        };
        // Colour ramp for the stage model: RampSpan metres of relative height
        // across a texture, the survivor in the middle (v0.7.201).
        public const float RampSpan=256f;
        public static (float R,float G,float B) Ramp(float relativeY)
        {
            var c=Tint(HeightPosition(relativeY),false);
            float value=1f+0.2f*(1f-Math.Min(1f,Math.Abs(relativeY)/8f));
            return(Math.Min(1f,c.R*value),Math.Min(1f,c.G*value),Math.Min(1f,c.B*value));
        }
        public static float LowerBoundary(int band)=>band<=0?-float.MaxValue:band>=Bands?float.MaxValue:boundaries[band-1];
        public static float HeightPosition(float relativeY)
        {
            if(float.IsNaN(relativeY))return 0.5f;
            float height=Math.Abs(relativeY);int step=1;
            // Within 4m counts as level, then blends to the next colour by 8m.
            if(height<8)height=Math.Max(0,(height-4)*2);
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
            int step=height<8?0:height<16?1:height<28?2:height<44?3:height<64?4:height<96?5:6;
            return 6+(relativeY<0?-step:step);
        }
    }
}

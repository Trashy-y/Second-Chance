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
        private static readonly float[] heights={0,4,10,20,36,60,96};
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
            float a=t<=0.5f?t*2:(t-0.5f)*2;
            float r=t<=0.5f?0.075f+(0.12f-0.075f)*a:0.12f+(0.48f-0.12f)*a;
            float g=t<=0.5f?0.19f+(0.37f-0.19f)*a:0.37f+(0.36f-0.37f)*a;
            float b=t<=0.5f?0.34f+(0.37f-0.34f)*a:0.37f+(0.18f-0.37f)*a;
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

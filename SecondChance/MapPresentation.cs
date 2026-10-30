using System;
namespace SecondChance
{
    internal static class MapPresentation
    {
        public static float ViewZoom(bool expanded)=>expanded?12f:5f;
        public static int RelativeHeight(float delta)
            =>float.IsNaN(delta)||float.IsInfinity(delta)||Math.Abs(delta)<=6f?0:delta>0?1:-1;
        public static float BaseCutawayAlpha(float opacity,float localWeight)
        {
            opacity=Math.Max(0,Math.Min(1,opacity));localWeight=Math.Max(0,Math.Min(1,localWeight));
            float denominator=1-opacity*localWeight;
            return denominator<=0.000001f?0:opacity*(1-localWeight)/denominator;
        }
        public static bool ReadyForTerrain(int meshes,bool indexPending,int cells,bool waitingForPublication)
            =>meshes==0 && !indexPending && (cells==0 || waitingForPublication);
        public static bool TryHeading(float screenX,float screenY,out float degrees)
        {
            degrees=0;
            if(float.IsNaN(screenX+screenY)||float.IsInfinity(screenX+screenY)||screenX*screenX+screenY*screenY<1e-10f)return false;
            degrees=-(float)(Math.Atan2(screenX,screenY)*180/Math.PI);
            return true;
        }
    }
}

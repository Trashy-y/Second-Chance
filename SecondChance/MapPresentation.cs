using System;
namespace SecondChance
{
    internal static class MapPresentation
    {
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

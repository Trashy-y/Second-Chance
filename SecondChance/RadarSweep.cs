using System;
namespace SecondChance
{
    // Screen-space clockwise sweep; terrain and markers use the same clock.
    internal static class RadarSweep
    {
        public const float Period=8f, Trail=2.25f;
        public static double Head(double time)=>time/Period*Math.PI*2;
        public static double Age(double x,double y,double time)
        {
            double turns=(Head(time)-Math.Atan2(x,y))/(Math.PI*2);
            return (turns-Math.Floor(turns))*Period;
        }
        public static float Alpha(double x,double y,double time)
        {
            double age=Age(x,y,time);
            return age>=Trail?0:(float)Math.Pow(1-age/Trail,0.65);
        }
        // Conservative angular circle intersection: pages crossing the beam
        // remain enabled until their last visible corner has faded.
        public static bool Visible(double x,double y,double radius,double time)
        {
            double distance=Math.Sqrt(x*x+y*y);
            if(distance<=radius) return true;
            double margin=Math.Asin(Math.Min(1,radius/distance))*Period/(Math.PI*2);
            double age=Age(x,y,time);
            return age<=Trail+margin || age>=Period-margin;
        }
    }
}

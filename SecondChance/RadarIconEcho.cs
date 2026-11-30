using System;
namespace SecondChance
{
    // A return exists only after the beam actually crosses this icon. Terrain
    // does not use this clock or its fading/culling behavior.
    internal sealed class RadarIconEcho
    {
        private double previousTime=double.NaN,lastPing=double.NegativeInfinity;
        // When the beam last crossed this icon (negative infinity if never).
        public double LastPing=>lastPing;
        public float Sample(double x,double y,double now)
        {
            if(double.IsNaN(x+y+now)||double.IsInfinity(x+y+now))return 0;
            double elapsed=double.IsNaN(previousTime)||now<previousTime?0:now-previousTime;
            if(now<previousTime)lastPing=double.NegativeInfinity;
            double age=RadarSweep.Age(x,y,now);
            if(age<=Math.Min(0.25,elapsed+0.025))lastPing=now-age;
            previousTime=now;
            double since=now-lastPing;
            return RadarSweep.EchoAlpha(since);
        }
    }
}

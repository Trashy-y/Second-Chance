using System;
using SecondChance;
static class RadarIconEchoTests
{
    public static void Run(Action<bool,string> check)
    {
        var echo=new RadarIconEcho();
        check(echo.Sample(1,0,0)==0,"a new chest echo stays hidden before the beam reaches it");
        double quarter=RadarSweep.Period/4;
        check(echo.Sample(1,0,quarter)>0.99f,"a chest appears when the faster beam crosses its position");
        check(echo.Sample(1,0,quarter+0.5)>0.99f,"interactable returns remain fully present during the brief hold before fading");
        check(echo.Sample(1,0,quarter+1)>0 && echo.Sample(1,0,quarter+1)<1,"a pinged icon fades while the terrain remains independent");
        check(echo.Sample(1,0,quarter+RadarSweep.Trail)==0,"an old interactable echo is culled after its trail expires");
        check(echo.Sample(1,0,quarter+RadarSweep.Period)>0.99f,"the next rotation pings the same chest again");
        check(System.Math.Abs(echo.LastPing-(quarter+RadarSweep.Period))<0.05,"the ping time marks the beam crossing so the map can ring the item once");
        var north=new RadarIconEcho();
        north.Sample(0,1,RadarSweep.Period-0.02);
        check(north.Sample(0,1,RadarSweep.Period+0.02)>0.9f,"frame intervals crossing the angular seam do not miss a ping");
        var unseen=new RadarIconEcho();
        check(unseen.Sample(-1,0,0)==0,"an unobserved return is not fabricated from a fading angular sector");
        check(unseen.Sample(double.NaN,0,1)==0,"invalid icon projection cannot create a radar return");
        check(echo.Sample(1,0,0)==0,"a reset clock clears a stale icon return instead of flashing it");
    }
}

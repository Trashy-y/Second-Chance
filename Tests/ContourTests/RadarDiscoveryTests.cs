using System;
using SecondChance;
static class RadarDiscoveryTests
{
    public static void Run(Action<bool,string> check)
    {
        var cells=new[]{(0,0),(0,8),(8,0),(0,-8),(-8,0)};
        RadarRevealProjection At(double time)=>new(1,0,0,1,time);
        var radar=new RadarDiscovery();radar.Reveal(cells,6,6,At(0));
        check(radar.Contains(0,0) && radar.Contains(0,8) && !radar.Contains(8,0),
            "startup shows immediate local ground and the beam sector without revealing the future quarter");
        radar.Reveal(cells,6,6,At(RadarSweep.Period/4));
        check(radar.Contains(8,0) && radar.Contains(0,8) && !radar.Contains(0,-8),
            "clockwise sweep adds new terrain while earlier terrain remains mapped");
        radar.Reveal(cells,6,6,At(RadarSweep.Period/2));radar.Reveal(cells,6,6,At(RadarSweep.Period*3/4));
        check(radar.Count==5,"a complete sweep discovers each candidate direction");
        radar.Reveal(new[]{(0,0)},6,6,At(RadarSweep.Period));
        check(radar.Count==5,"leaving an area or reducing reveal radius never erases discoveries");
        radar.Clear();radar.Reveal(cells,6,6,At(0));radar.Reveal(cells,6,6,At(RadarSweep.Period+1));
        check(radar.Count==5,"a long staged build cannot skip the angular sectors crossed between updates");
        radar.Clear();radar.Reveal(cells,6,6,At(0));radar.Pause();radar.Reveal(cells,6,6,At(120));
        check(radar.Contains(0,8) && !radar.Contains(8,0),"reenabling the map preserves knowledge without counting hidden rotations as new scans");
        radar.Clear();radar.Reveal(cells,6,6,new(0,-1,1,0,0));
        check(radar.Contains(-8,0) && !radar.Contains(0,8),"heading rotation maps the visible beam into the correct world direction");
        radar.Clear();radar.Reveal(cells,6,6,new(0,0,0,0,0));
        check(radar.Count==0,"invalid projection cannot reveal an arbitrary part of the map");
        radar.Clear();check(radar.Count==0,"stage reset clears persistent radar discovery");
    }
}

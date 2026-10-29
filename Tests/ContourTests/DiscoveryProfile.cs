using System;
using System.Diagnostics;
using System.Linq;
using SecondChance;
static class DiscoveryProfile
{
    // Operation-level desktop measurements, never a substitute for Unity frame captures.
    public static void Run()
    {
        for(int i=0;i<4;i++)new MapDiscovery().Visit(0,0,0,512);
        foreach(int radius in new[]{256,512})
        {
            var icons=new MapDiscovery();var terrain=new TerrainExploration{RevealRadius=radius};
            var timer=new Stopwatch();double[] samples=new double[600];
            long allocated=GC.GetAllocatedBytesForCurrentThread();
            timer.Start();icons.Visit(0,0,0,radius);terrain.Visit(0,0);timer.Stop();
            double initial=timer.Elapsed.TotalMilliseconds;
            for(int i=0;i<samples.Length;i++)
            {
                // Three metres per 0.2-second check, with turns and a raised route.
                float x=(float)Math.Sin(i*0.012)*250,z=(float)Math.Cos(i*0.012)*250;
                float y=i>=200 && i<400?24:0;
                timer.Restart();icons.Visit(x,y,z,radius);terrain.Visit(x,z);timer.Stop();
                samples[i]=timer.Elapsed.TotalMilliseconds;
            }
            allocated=GC.GetAllocatedBytesForCurrentThread()-allocated;
            Array.Sort(samples);
            Console.WriteLine($"radius={radius}m initial={initial:F3}ms walking600: median={samples[299]:F3}ms p95={samples[569]:F3}ms max={samples[599]:F3}ms allocated={allocated}B iconVolumes={icons.Count} terrainCells={terrain.Count}");
            int count=icons.Count;timer.Restart();
            for(int i=0;i<600;i++)icons.Visit(-100,0,100,radius);
            timer.Stop();
            Console.WriteLine($"radius={radius}m stationary600={timer.Elapsed.TotalMilliseconds:F3}ms (first visit may add volumes; previous count={count}, final={icons.Count})");
        }
    }
}

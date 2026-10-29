using System;
using System.Collections.Generic;
using System.Linq;
using SecondChance;
using P=SecondChance.TerrainContours.Point;

// A source triangle crossing a cell boundary becomes multiple display faces.
// This footprint stays under the 200k source budget but exceeds the clipped
// cache budget. The consumer keeps published geometry just as the renderer does.
static class CachePressureTests
{
    public static void Run()
    {
        var sources=new List<SurfaceChunkCache.Face>();
        var keys=new List<(int,int)>();
        for(int tile=0;tile<20;tile++)
        {
            float x=tile*36;
            keys.Add((tile*3,0));keys.Add((tile*3+1,0));
            for(int row=0;row<6000;row++)
            {
                float z=0.001f+row*0.0019f;
                sources.Add(new(new P(x,0,z),new P(x+24,0,z),new P(x,0,z+0.001f)));
            }
        }
        var cache=new SurfaceChunkCache();
        cache.SetSources(new List<IReadOnlyList<SurfaceChunkCache.Face>>{sources});
        var delivered=new Dictionary<(int,int),IReadOnlyList<SurfaceChunkCache.Face>>();
        int publications=0;
        for(int pass=0;pass<1200;pass++)
        {
            cache.Request(keys);
            if(cache.Advance(4096))
            {
                publications++;
                foreach(var key in keys)
                {
                    var faces=cache.Get(key);
                    if(faces!=null)delivered[key]=faces;
                }
            }
        }
        int settledPublications=publications;
        for(int pass=0;pass<400;pass++)
        {
            cache.Request(keys);
            if(cache.Advance(4096))publications++;
        }
        Console.WriteLine($"Pressure: sourceFaces={sources.Count}, deliveredCells={delivered.Count}/{keys.Count}, extraPublications={publications-settledPublications}, pending={cache.HasPending}");
        if(delivered.Count!=keys.Count)throw new Exception("Cache pressure must not lose a completed floor cell before the renderer receives it");
        if(publications!=settledPublications || cache.HasPending)throw new Exception("A stationary published footprint must settle instead of rebuilding evicted cells forever");
    }
}

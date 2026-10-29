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
        void Consume()
        {
            foreach(var key in keys)
            {
                var faces=cache.Get(key);
                if(faces!=null){delivered[key]=faces;cache.Acknowledge(key,faces);}
            }
        }
        void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS: "+label);}
        int publications=0;
        // A cancelled consumer has not acknowledged anything. It must be able
        // to resume from complete cells rather than find them already evicted.
        cache.Request(keys);
        for(int pass=0;pass<200;pass++)cache.Advance(4096);
        Check(cache.WaitingForPublication && cache.Get(keys[0])!=null,
            "pressure waits for an unconsumed replacement without evicting the first floor");
        Check(cache.StoredFaces<=264001 && cache.CompletedCount<=2049,
            "backpressure bounds residency to the cache budget plus one complete cell");
        Consume();
        for(int pass=0;pass<1200;pass++)
        {
            cache.Request(keys);
            if(cache.Advance(4096))
            {
                publications++;
                Consume();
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
        Check(cache.PublishedEvictions>0 && cache.StoredFaces<=264001,
            "delivered floor copies permit bounded raw-cache eviction without repeat work");
        float area=delivered.Values.SelectMany(f=>f).Sum(f=>Math.Abs((f.B.X-f.A.X)*(f.C.Z-f.A.Z)-(f.B.Z-f.A.Z)*(f.C.X-f.A.X))*0.5f);
        Check(Math.Abs(area-1440)<1,"all clipped source area survives pressure without filling the gaps between tiles");
        void Settle()
        {
            for(int pass=0;pass<1200;pass++){cache.Request(keys);if(cache.Advance(4096))Consume();}
            Check(!cache.HasPending,"changed display context settles after complete publication");
        }
        // Zooming out again may happen before the scanner's next Request.
        // Explicit consumer release must therefore invalidate the eviction memo.
        var evicted=keys.First(k=>cache.Get(k)==null);
        delivered.Remove(evicted);cache.ForgetPublication(evicted);Settle();
        Check(delivered.ContainsKey(evicted),"a released display cell is reconstructed on immediate return");
        var original=delivered.ToDictionary(p=>p.Key,p=>p.Value);
        var evictedBeforeHeightChange=keys.Where(k=>cache.Get(k)==null).ToArray();
        cache.InvalidatePublications();Settle();
        Check(evictedBeforeHeightChange.All(k=>!ReferenceEquals(original[k],delivered[k])),
            "relative-height changes revisit every previously evicted source cell");
        var raised=sources.Select(f=>new SurfaceChunkCache.Face(new(f.A.X,12,f.A.Z),new(f.B.X,12,f.B.Z),new(f.C.X,12,f.C.Z))).ToList();
        cache.SetSources(new List<IReadOnlyList<SurfaceChunkCache.Face>>{raised});Settle();
        Check(delivered.Values.SelectMany(f=>f).All(f=>f.A.Y==12 && f.B.Y==12 && f.C.Y==12),
            "a new source generation replaces all old displayed terrain under pressure");
        cache.Request(Array.Empty<(int,int)>());
        cache.Request(keys);Settle();
        Check(delivered.Count==40,"leaving and revisiting the footprint preserves complete floor coverage");
        cache.Clear();Check(cache.CompletedCount==0 && cache.PublishedEvictions==0 && cache.StoredFaces==0 && !cache.HasPending,
            "stage cleanup discards publication memos and resident terrain");
    }
}

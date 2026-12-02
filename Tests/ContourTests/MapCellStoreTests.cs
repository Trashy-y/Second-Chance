using System;
using System.Collections.Generic;
using System.IO;
using SecondChance;
using P=SecondChance.TerrainContours.Point;

static class MapCellStoreTests
{
    public static void Run(Action<bool,string> check)
    {
        // Two floors over part of a cell, so samples carry 0, 1 and 2 levels.
        var faces=new List<(P A,P B,P C)>{
            (new P(0,1,0),new P(0,1,12),new P(12,1,0)),(new P(12,1,0),new P(0,1,12),new P(12,1,12)),
            (new P(0,7,0),new P(0,7,6),new P(6,7,0))};
        var live=new FloorGrid();live.SetCell(0,0,faces,77);
        check(live.TryGetSamples(0,0,out ulong hash,out float[] heights,out int[] start)&&hash==77,"a sampled grid cell exposes its samples for the map cache");
        var store=new MapCellStore{Scene="test"};store.Put(0,0,hash,heights,start);
        var ms=new MemoryStream();MapCellStore.Write(ms,store.Snapshot());
        check(!store.Dirty,"a saved snapshot leaves the store clean");
        ms.Position=0;var loaded=new MapCellStore();
        check(loaded.Read(ms,"test")&&loaded.Count==1,"a saved map cache reads back");
        check(loaded.TryGet(0,0,out var e)&&e.Hash==77&&Same(e.Heights,heights)&&Same(e.Start,start),"a cell read from disk has the same samples and hash");
        var restored=new FloorGrid();restored.ImportCell(0,0,e.Heights,e.Start,e.Hash);
        check(restored.Unchanged(0,0,77)&&!restored.Unchanged(0,0,78),"an imported cell is valid for the same faces and resampled for different ones");
        live.Analyze();restored.Analyze();
        var a=new List<(P A,P B,P C)>();var b=new List<(P A,P B,P C)>();live.CellFaces(0,0,a);restored.CellFaces(0,0,b);
        bool same=a.Count==b.Count&&a.Count>0;
        for(int i=0;same&&i<a.Count;i++) same=Eq(a[i].A,b[i].A)&&Eq(a[i].B,b[i].B)&&Eq(a[i].C,b[i].C);
        check(same,"an imported cell draws exactly like the cell it was sampled from ("+a.Count+" / "+b.Count+" faces)");
        // Damaged or foreign files are ignored, never half-loaded.
        var bytes=ms.ToArray();
        var cut=new MapCellStore();
        check(!cut.Read(new MemoryStream(bytes,0,bytes.Length-5),"test")&&cut.Count==0,"a truncated map cache is ignored");
        var other=(byte[])bytes.Clone();other[4]^=0xFF;
        check(!new MapCellStore().Read(new MemoryStream(other),"test"),"a map cache from another file version is ignored");
        check(MapCellStore.FileName("a/b:c.d")=="a_b_c_d.scmap","scene names become safe file names");
    }
    private static bool Eq(P a,P b)=>a.X==b.X&&a.Y==b.Y&&a.Z==b.Z;
    private static bool Same<T>(T[] a,T[] b){if(a.Length!=b.Length)return false;for(int i=0;i<a.Length;i++)if(!EqualityComparer<T>.Default.Equals(a[i],b[i]))return false;return true;}
}

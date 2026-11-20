using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SecondChance;
using P=SecondChance.TerrainContours.Point;

// Replays an in-game sc_dump_floor file through FloorGrid exactly as the map
// build does and writes plain-text triangles/segments for an offline render:
//   src.tri   source faces    (x1 z1 x2 z2 x3 z3 dy)
//   grid.tri  drawn faces     (same format, dy relative to the player)
//   edge.seg  outline         (x1 z1 x2 z2)
//   samples.txt one line per 1m sample: x z levels(dy..) kept flags
static class FloorReplay
{
    public static void Run(string dump,string outDir)
    {
        var inv=CultureInfo.InvariantCulture;
        var lines=File.ReadAllLines(dump);
        var head=lines[0].Split(' ');
        float px=float.Parse(head[1],inv),py=float.Parse(head[2],inv),pz=float.Parse(head[3],inv),roof=float.Parse(head[5],inv);
        var grid=new FloorGrid{PlayerY=py};
        var src=new StringBuilder();var cells=new List<(int,int)>();
        for(int n=1;n<lines.Length;)
        {
            var c=lines[n++].Split(' ');int cx=int.Parse(c[1]),cz=int.Parse(c[2]),count=int.Parse(c[3]);
            var faces=new List<(P,P,P)>();
            for(int i=0;i<count;i++)
            {
                var v=Array.ConvertAll(lines[n++].Split(' '),s=>float.Parse(s,inv));
                var f=(new P(v[0],v[1],v[2]),new P(v[3],v[4],v[5]),new P(v[6],v[7],v[8]));
                faces.Add(f);
                src.AppendLine(Tri(f.Item1,f.Item2,f.Item3,py));
            }
            grid.SetCell(cx,cz,faces,1);cells.Add((cx,cz));
        }
        grid.Analyze();
        var drawn=new StringBuilder();var output=new List<(P A,P B,P C)>();
        foreach(var (cx,cz) in cells){output.Clear();grid.CellFaces(cx,cz,output,roof);foreach(var f in output)drawn.AppendLine(Tri(f.A,f.B,f.C,py));}
        var edge=new List<(P A,P B)>();grid.Outline(edge,roof,40);
        var seg=new StringBuilder();foreach(var s in edge)seg.AppendLine(string.Format(inv,"{0} {1} {2} {3}",s.A.X,s.A.Z,s.B.X,s.B.Z));
        var samples=new StringBuilder();
        foreach(var (cx,cz) in cells)
            for(int i=0;i<12;i++)for(int j=0;j<12;j++)
            {
                int x=cx*12+i,z=cz*12+j;var levels=grid.LevelsAt(x,z);if(levels.Length==0)continue;
                samples.Append(x).Append(' ').Append(z).Append(grid.IsFilled(x,z)?" F":" -");
                for(int l=0;l<levels.Length;l++){var info=grid.PatchInfo(x,z,l);samples.Append(' ').Append((levels[l]-py).ToString("F1",inv)).Append(info.Kept?"k":"d").Append(info.Size);}
                samples.AppendLine();
            }
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir,"src.tri"),src.ToString());
        File.WriteAllText(Path.Combine(outDir,"grid.tri"),drawn.ToString());
        File.WriteAllText(Path.Combine(outDir,"edge.seg"),seg.ToString());
        File.WriteAllText(Path.Combine(outDir,"samples.txt"),samples.ToString());
        File.WriteAllText(Path.Combine(outDir,"player.txt"),string.Format(inv,"{0} {1} {2}",px,py,pz));
        Console.WriteLine($"replayed {cells.Count} cells, {edge.Count} edge segments, components {grid.Components}");
    }
    private static string Tri(P a,P b,P c,float py)=>string.Format(CultureInfo.InvariantCulture,"{0:F2} {1:F2} {2:F2} {3:F2} {4:F2} {5:F2} {6:F1}",a.X,a.Z,b.X,b.Z,c.X,c.Z,(a.Y+b.Y+c.Y)/3f-py);
}

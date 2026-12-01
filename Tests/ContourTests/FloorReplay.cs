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
        var grid=new FloorGrid{PlayerY=py,Rescue=Environment.GetEnvironmentVariable("NORESCUE")==null};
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
        double worstCell=0,allCells=0,worstFields=0;bool worstGc=false;int gcCells=0;int worstSlots=0,maxSlots=0,worstFaces=0;
        for(int pass=0;pass<3;pass++)
        {
            worstCell=0;allCells=0;
            foreach(var (cx,cz) in cells)
            {
                int gcBefore=GC.CollectionCount(0);
                var w=System.Diagnostics.Stopwatch.StartNew();grid.CellFaces(cx,cz,output,roof);double ms=w.Elapsed.TotalMilliseconds;allCells+=ms;
                if(GC.CollectionCount(0)!=gcBefore) gcCells++;
                maxSlots=Math.Max(maxSlots,grid.LastFieldSlots);
                if(ms>worstCell){worstCell=ms;worstSlots=grid.LastFieldSlots;worstFaces=output.Count;worstGc=GC.CollectionCount(0)!=gcBefore;}
            }
        }
        Console.WriteLine($"faces: all cells {allCells:F1} ms, worst cell {worstCell:F2} ms ({worstSlots} sheets, {worstFaces} faces; most sheets in a window {maxSlots}; GC during worst cell {worstGc}, cells with a GC {gcCells}) (third pass, desktop .NET)");
        foreach(var (cx,cz) in cells){output.Clear();grid.CellFaces(cx,cz,output,roof);foreach(var f in output)drawn.AppendLine(Tri(f.A,f.B,f.C,py));}
        // Top-down raster (4 px/m) of the highest drawn face, as map bands; 'f'
        // marks pixels whose top face is flat (all corners at one height).
        {
            const int Res=4;int minX=int.MaxValue,minZ=int.MaxValue,maxX=int.MinValue,maxZ=int.MinValue;
            foreach(var (cx,cz) in cells){minX=Math.Min(minX,cx*12);minZ=Math.Min(minZ,cz*12);maxX=Math.Max(maxX,cx*12+12);maxZ=Math.Max(maxZ,cz*12+12);}
            int w=(maxX-minX)*Res,h=(maxZ-minZ)*Res;var top=new float[w*h];var flat=new bool[w*h];for(int i=0;i<top.Length;i++)top[i]=float.NegativeInfinity;
            foreach(var (cx,cz) in cells)
            {
                output.Clear();grid.CellFaces(cx,cz,output,roof);
                foreach(var f in output)
                {
                    bool isFlat=f.A.Y==f.B.Y&&f.B.Y==f.C.Y;
                    int i0=(int)Math.Floor((Math.Min(f.A.X,Math.Min(f.B.X,f.C.X))-minX)*Res),i1=(int)Math.Ceiling((Math.Max(f.A.X,Math.Max(f.B.X,f.C.X))-minX)*Res);
                    int j0=(int)Math.Floor((Math.Min(f.A.Z,Math.Min(f.B.Z,f.C.Z))-minZ)*Res),j1=(int)Math.Ceiling((Math.Max(f.A.Z,Math.Max(f.B.Z,f.C.Z))-minZ)*Res);
                    for(int i=Math.Max(0,i0);i<=Math.Min(w-1,i1);i++)for(int j=Math.Max(0,j0);j<=Math.Min(h-1,j1);j++)
                    {
                        float x=minX+(i+0.5f)/Res,z=minZ+(j+0.5f)/Res;
                        float d=(f.B.X-f.A.X)*(f.C.Z-f.A.Z)-(f.C.X-f.A.X)*(f.B.Z-f.A.Z);if(Math.Abs(d)<1e-9f)continue;
                        float u=((x-f.A.X)*(f.C.Z-f.A.Z)-(f.C.X-f.A.X)*(z-f.A.Z))/d,v=((f.B.X-f.A.X)*(z-f.A.Z)-(x-f.A.X)*(f.B.Z-f.A.Z))/d;
                        if(u<-1e-4f||v<-1e-4f||u+v>1+1e-4f)continue;
                        float y=f.A.Y+(f.B.Y-f.A.Y)*u+(f.C.Y-f.A.Y)*v;
                        if(y>top[i+j*w]){top[i+j*w]=y;flat[i+j*w]=isFlat;}
                    }
                }
            }
            var raster=new StringBuilder();raster.Append(minX).Append(' ').Append(minZ).Append(' ').Append(w).Append(' ').Append(h).Append(' ').Append(Res).AppendLine();
            for(int j=0;j<h;j++){for(int i=0;i<w;i++){float t=top[i+j*w];raster.Append(float.IsNegativeInfinity(t)?'.':(char)((flat[i+j*w]?'a':'A')+MapElevation.Band(t-py)));}raster.AppendLine();}
            Directory.CreateDirectory(outDir);File.WriteAllText(Path.Combine(outDir,"bands.txt"),raster.ToString());
        }
        var edge=new List<(P A,P B)>();grid.Outline(edge,roof,40);
        var seg=new StringBuilder();foreach(var s in edge)seg.AppendLine(string.Format(inv,"{0} {1} {2} {3}",s.A.X,s.A.Z,s.B.X,s.B.Z));
        // Walls exactly as AppendGridOutline places them (chained lines, 6m
        // search). walls.txt: x z topDy belowDy|none, for edges within WALLR m.
        {
            var chained=new List<List<P>>();FloorGrid.Chain(edge,chained,6f);
            float wallR=float.Parse(Environment.GetEnvironmentVariable("WALLR")??"40",inv);
            var walls=new StringBuilder();int made=0,missing=0,missingHigh=0;
            foreach(var line in chained)
                for(int i=1;i<line.Count;i++)
                {
                    var p=line[i-1];var q=line[i];
                    float mx=(p.X+q.X)*0.5f,mz=(p.Z+q.Z)*0.5f;
                    if((mx-px)*(mx-px)+(mz-pz)*(mz-pz)>wallR*wallR) continue;
                    float ex=q.X-p.X,ez=q.Z-p.Z,length=(float)Math.Sqrt(ex*ex+ez*ez);if(length<1e-3f) continue;
                    float nx=-ez/length,nz=ex/length,topY=Math.Min(p.Y,q.Y);
                    float below=float.NaN;
                    for(int reach=1;reach<=6&&float.IsNaN(below);reach++)
                    {
                        below=grid.DrawnBelow(mx+nx*reach,mz+nz*reach,topY,1.5f,roof);
                        float other=grid.DrawnBelow(mx-nx*reach,mz-nz*reach,topY,1.5f,roof);
                        if(float.IsNaN(below)||!float.IsNaN(other)&&other>below) below=other;
                    }
                    if(float.IsNaN(below)){missing++;if(topY-py>3f) missingHigh++;}else made++;
                    walls.AppendLine(string.Format(inv,"{0:F1} {1:F1} {2:F1} {3}",mx,mz,topY-py,float.IsNaN(below)?"none":(below-py).ToString("F1",inv)));
                }
            File.WriteAllText(Path.Combine(outDir,"walls.txt"),walls.ToString());
            Console.WriteLine($"walls within {wallR}m: {made} made, {missing} without a floor below ({missingHigh} of them more than 3m above the player)");
            // Step walls (v0.7.92). stepwalls.txt: x z topDy belowDy sameSheet(0|1).
            var steps=new List<(P A,P B,float Below)>();var stepText=new StringBuilder();
            foreach(bool same in new[]{true,false})
            {
                foreach(int _ in grid.StepWallSteps(steps,roof,3f,same)){}
                int near=0;
                foreach(var s in steps)
                {
                    float mx=(s.A.X+s.B.X)*0.5f,mz=(s.A.Z+s.B.Z)*0.5f;
                    if((mx-px)*(mx-px)+(mz-pz)*(mz-pz)>wallR*wallR) continue;
                    near++;
                    stepText.AppendLine(string.Format(inv,"{0:F1} {1:F1} {2:F1} {3:F1} {4}",mx,mz,s.A.Y-py,s.Below-py,same?1:0));
                }
                Console.WriteLine($"step walls (same sheet {same}): {steps.Count} total, {near} within {wallR}m");
            }
            File.WriteAllText(Path.Combine(outDir,"stepwalls.txt"),stepText.ToString());
        }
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

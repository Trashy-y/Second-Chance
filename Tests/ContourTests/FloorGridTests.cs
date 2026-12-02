using System.Linq;
using System;
using System.Collections.Generic;
using SecondChance;
using P=SecondChance.TerrainContours.Point;
static class FloorGridTests
{
    // Floor covered in plan (x,z), in m². Coverage checks used to count triangles,
    // but flat runs merge into long quads since v0.7.120.
    static double PlanArea(List<(P A,P B,P C)> faces){double s=0;foreach(var f in faces) s+=Math.Abs((f.B.X-f.A.X)*(f.C.Z-f.A.Z)-(f.B.Z-f.A.Z)*(f.C.X-f.A.X))*0.5;return s;}
    // Unit quads, each split into two triangles, clipped to one 12m cell.
    static IEnumerable<(P,P,P)> Tiles(int cellX,int cellZ,Func<int,int,float?> height)
    {
        for(int i=0;i<12;i++) for(int j=0;j<12;j++)
        {
            float x=cellX*12+i,z=cellZ*12+j;var h=height((int)x,(int)z);if(h==null)continue;
            float y=h.Value;
            yield return (new P(x,y,z),new P(x+1,y,z),new P(x+1,y,z+1));
            yield return (new P(x,y,z),new P(x+1,y,z+1),new P(x,y,z+1));
        }
    }
    static IEnumerable<(P,P,P)> Strip(float x0,float z0,float x1,float z1,float y)
    {
        yield return (new P(x0,y,z0),new P(x1,y,z0),new P(x1,y,z1));
        yield return (new P(x0,y,z0),new P(x1,y,z1),new P(x0,y,z1));
    }
    static IEnumerable<(P,P,P)> Concat(IEnumerable<(P,P,P)> a,IEnumerable<(P,P,P)> b){foreach(var f in a)yield return f;foreach(var f in b)yield return f;}

    public static void Run(Action<bool,string> check)
    {
        var grid=new FloorGrid();
        grid.SetCell(0,0,Tiles(0,0,(x,z)=>0f));grid.SetCell(1,0,Tiles(1,0,(x,z)=>0f));
        grid.Analyze();
        bool everySample=true;
        for(int x=0;x<24;x++)for(int z=0;z<12;z++)everySample&=grid.LevelsAt(x,z).Length==1 && grid.Kept(x,z,0);
        check(everySample && grid.Components==1 && grid.ComponentAt(0,0,0)==grid.ComponentAt(23,11,0),
            "a flat floor across two 12m cells samples every metre as one continuous patch");

        {
            // v0.7.75: analysis buffers are bufGrid between runs. A grid that
            // grows, shrinks and grows again must match one built freshGrid.
            (P,P,P)[] Scene(int cx,int cz)=>Concat(
                Tiles(cx,cz,(x,z)=>x%12>=4&&x%12<=6&&z%12>=4&&z%12<=6?(float?)null:x*0.3f),
                Tiles(cx,cz,(x,z)=>(x+z)%9<3?(float?)(x*0.3f+8f):null)).ToArray();
            var bufGrid=new FloorGrid();
            for(int cx=0;cx<4;cx++)for(int cz=0;cz<4;cz++) bufGrid.SetCell(cx,cz,Scene(cx,cz));
            bufGrid.Analyze();
            for(int cx=0;cx<4;cx++) bufGrid.RemoveCell(cx,3);
            bufGrid.Analyze();
            for(int cz=0;cz<3;cz++) bufGrid.SetCell(4,cz,Scene(4,cz));
            bufGrid.Analyze();
            var freshGrid=new FloorGrid();
            for(int cx=0;cx<5;cx++)for(int cz=0;cz<3;cz++) freshGrid.SetCell(cx,cz,Scene(cx,cz));
            freshGrid.Analyze();
            bool same=bufGrid.Components==freshGrid.Components && bufGrid.Sheets==freshGrid.Sheets && bufGrid.FilledHoles==freshGrid.FilledHoles && freshGrid.FilledHoles>0;
            for(int cx=0;cx<5;cx++)for(int cz=0;cz<3;cz++) same&=bufGrid.Signature(cx,cz,float.PositiveInfinity,24)==freshGrid.Signature(cx,cz,float.PositiveInfinity,24);
            for(int x=0;x<60;x++)for(int z=0;z<36;z++)
                for(int l=0;l<freshGrid.LevelsAt(x,z).Length;l++) same&=bufGrid.Kept(x,z,l)==freshGrid.Kept(x,z,l);
            check(same,"reused analysis buffers give the same patches, sheets and fills as a fresh grid after cells leave and arrive");
        }

        grid.Clear();
        grid.SetCell(0,0,Concat(Tiles(0,0,(x,z)=>0f),Strip(0,5,12,7,8)));
        grid.Analyze();
        check(grid.LevelsAt(4,6).Length==2 && grid.LevelsAt(4,2).Length==1,"a bridge over ground keeps two stacked levels only under the bridge");
        check(grid.Components==2 && grid.ComponentAt(4,6,0)!=grid.ComponentAt(4,6,1),"the bridge and the ground below are separate walkable patches");

        grid.Clear();
        grid.SetCell(0,0,Concat(Tiles(0,0,(x,z)=>0f),Strip(3,3,5,5,3)));
        grid.Analyze();
        check(grid.Components==1 && grid.DroppedIslands==1 && !grid.Kept(3,3,1) && grid.Kept(3,3,0),
            "a 2m rock top is dropped as an island while the ground under it stays");

        grid.Clear();
        grid.SetCell(0,0,Tiles(0,0,(x,z)=>x==5&&z==5?(float?)null:0f));
        grid.Analyze();
        check(grid.FilledHoles==1 && grid.IsFilled(5,5) && grid.LevelsAt(5,5).Length==1 && grid.Components==1,
            "a one-metre pinhole in a floor is filled");

        grid.Clear();
        grid.SetCell(0,0,Tiles(0,0,(x,z)=>x*1f));
        grid.Analyze();
        check(grid.Components==1,"a walkable ramp (1m rise per metre) stays one patch");
        grid.Clear();
        grid.SetCell(0,0,Tiles(0,0,(x,z)=>x*3f));
        grid.Analyze();
        check(grid.Components==12,"terraces 3m apart split into separate patches at each cliff step");

        // Live tuning (v0.7.43): small real floor stays, 2m gaps close.
        grid.Clear();
        grid.SetCell(0,0,Tiles(0,0,(x,z)=>x<2&&z<2?(float?)0f:null));
        grid.Analyze();
        check(grid.Components==1 && grid.DroppedIslands==0 && grid.Kept(0,0,0),
            "a small floor fragment with nothing below it is kept, not dropped as an island");
        grid.Clear();
        grid.SetCell(0,0,Tiles(0,0,(x,z)=>(x==5||x==6)&&z==5?(float?)null:0f));
        grid.Analyze();
        check(grid.FilledHoles==2 && grid.LevelsAt(5,5).Length==1 && grid.LevelsAt(6,5).Length==1,"a 2m gap in a floor is filled");
        grid.Clear();
        grid.SetCell(0,0,Tiles(0,0,(x,z)=>x*2f));
        grid.Analyze();
        check(grid.Components==1,"a rough 2m-per-metre slope stays one connected patch");

        // Switchback (live v0.7.43 bug): a ramp joins a ledge at 0m to the
        // floor 6m below, making one patch. The ledge must still be drawn at 0m.
        grid.Clear();
        grid.SetCell(0,0,Concat(Tiles(0,0,(x,z)=>x>=6&&z>=10?-(x-5f):-6f),Tiles(0,0,(x,z)=>x<6?(float?)0f:null)));
        grid.Analyze();
        check(grid.LevelsAt(2,5).Length==2 && grid.ComponentAt(2,5,0)==grid.ComponentAt(2,5,1),
            "a switchback ramp joins the ledge and the floor below into one patch");
        var ledgeFaces=new List<(P A,P B,P C)>();grid.CellFaces(0,0,ledgeFaces);
        bool ledgeDrawn=false,noTornFace=true;
        foreach(var f in ledgeFaces)
        {
            float lo=Math.Min(f.A.Y,Math.Min(f.B.Y,f.C.Y)),hi=Math.Max(f.A.Y,Math.Max(f.B.Y,f.C.Y));
            noTornFace&=hi-lo<=FloorGrid.MaxStep*2;
            if(f.A.X<5&&Math.Abs(f.A.Y)<0.01f&&Math.Abs(f.B.Y)<0.01f&&Math.Abs(f.C.Y)<0.01f) ledgeDrawn=true;
        }
        check(ledgeDrawn && noTornFace,"the ledge over the floor below is drawn at its own height, not pulled down to the lower floor");

        // Phase 2 output: smooth quads.
        var faces=new List<(P A,P B,P C)>();
        grid.Clear();
        grid.SetCell(0,0,Tiles(0,0,(x,z)=>x*1f));
        grid.Analyze();grid.CellFaces(0,0,faces);
        bool onRamp=true;
        foreach(var f in faces) foreach(var p in new[]{f.A,f.B,f.C})
            if(p.X>=1 && p.X<=11) onRamp&=Math.Abs(p.Y-(p.X-0.5f))<0.001f; // Corners average the steps either side.
        check(PlanArea(faces)>=121 && onRamp,"grid quads smooth a 1m staircase into one continuous ramp with shared corners");
        grid.Clear();
        grid.SetCell(0,0,Concat(Tiles(0,0,(x,z)=>x==5&&z==5?(float?)null:0f),Strip(3.2f,8.2f,4.8f,9.8f,3)));
        grid.Analyze();grid.CellFaces(0,0,faces);
        bool flat=true;foreach(var f in faces)flat&=f.A.Y==0&&f.B.Y==0&&f.C.Y==0;
        check(PlanArea(faces)>=121 && flat,"the grid draws the filled pinhole and no quads for a dropped rock top");
        check(Math.Abs((faces[0].B.X-faces[0].A.X)*(faces[0].C.Z-faces[0].A.Z)-(faces[0].B.Z-faces[0].A.Z)*(faces[0].C.X-faces[0].A.X))>0.5f,
            "grid quads are full-size triangles, not slivers");
        // v0.7.45: change cache and array-based analysis speed.
        grid.Clear();
        grid.SetCell(0,0,Tiles(0,0,(x,z)=>0f),42);
        check(grid.Unchanged(0,0,42) && !grid.Unchanged(0,0,43) && !grid.Unchanged(0,0,0) && !grid.Unchanged(1,0,42),
            "a cell sampled from identical faces is recognised and skipped; any change or missing hash resamples");
        grid.Clear();
        for(int cx=0;cx<30;cx++)for(int cz=0;cz<30;cz++)
            grid.SetCell(cx,cz,Concat(Tiles(cx,cz,(x,z)=>(float)Math.Sin(x*0.2)*3f),Tiles(cx,cz,(x,z)=>(x+z)%7==0?(float?)20f:null)));
        var watch=System.Diagnostics.Stopwatch.StartNew();grid.Analyze();watch.Stop();
        Console.WriteLine($"  (grid analysis: 900 cells, {grid.Components} patches, {grid.DroppedIslands} dropped, {watch.Elapsed.TotalMilliseconds:F0} ms desktop .NET; holes/union/patches/enclosed {string.Join("/",grid.PhaseMs.Select(v=>v.ToString("F0")))} ms)");
        check(watch.Elapsed.TotalMilliseconds<1500 && grid.Kept(5,5,0),"900 cells (Abyssal-sized view) analyse in well under the old ~4s");
        {var perf=new List<(P A,P B,P C)>();var perfLines=new List<(P A,P B)>();watch.Restart();int perfFaces=0;
        for(int cx=0;cx<30;cx++)for(int cz=0;cz<30;cz++){grid.CellFaces(cx,cz,perf);perfFaces+=perf.Count;}
        double facesMs=watch.Elapsed.TotalMilliseconds;watch.Restart();grid.Outline(perfLines);
        Console.WriteLine($"  (smooth faces: 900 cells {perfFaces} triangles {facesMs:F0} ms, outline {watch.Elapsed.TotalMilliseconds:F0} ms desktop .NET)");
        check(facesMs<1500,"smooth faces for 900 cells build in reasonable time");}
        {
            // v0.7.107: the faces pass primes the outline cache with identical runs.
            FloorGrid Make()
            {
                var g=new FloorGrid();
                for(int cx=0;cx<4;cx++)for(int cz=0;cz<4;cz++)
                    g.SetCell(cx,cz,Concat(Tiles(cx,cz,(x,z)=>(x-20)*(x-20)+(z-20)*(z-20)<150?(float?)null:(float)Math.Sin(x*0.3)*2f),Tiles(cx,cz,(x,z)=>x>8&&x<30&&z>10&&z<18?(float?)12f:null)));
                g.Analyze();return g;
            }
            var plain=Make();var freshRuns=new List<(P A,P B)>();plain.Outline(freshRuns,float.PositiveInfinity,24);
            var primed=Make();var scratchFaces=new List<(P A,P B,P C)>();
            for(int cx=0;cx<4;cx++)for(int cz=0;cz<4;cz++) primed.CellFaces(cx,cz,scratchFaces,float.PositiveInfinity,24);
            var primedRuns=new List<(P A,P B)>();primed.Outline(primedRuns,float.PositiveInfinity,24);
            check(freshRuns.Count>0 && primed.OutlineReused==16 && freshRuns.SequenceEqual(primedRuns),"outline runs primed by the faces pass equal a fresh outline");
        }
        {
            // v0.7.108: step walls cached per 5x5 cell block equal a fresh build.
            float? Ground(int x,int z)=>(x/7+z/5)%3==0?6f:(float)Math.Sin(z*0.2)*2f;
            var g=new FloorGrid();
            for(int cx=0;cx<12;cx++)for(int cz=0;cz<12;cz++) g.SetCell(cx,cz,Tiles(cx,cz,Ground));
            g.Analyze();g.PlayerY=0;g.PlayerZ=50;
            var cachedWalls=new List<(P A,P B,float Below)>();
            foreach(int _ in g.StepWallSteps(cachedWalls,float.PositiveInfinity,3f,false,true,24)){}
            g.SetCell(3,3,Tiles(3,3,(x,z)=>x<40?14f:Ground(x,z)));g.Analyze();
            int reusedBefore=g.StepWallsReused;
            foreach(int _ in g.StepWallSteps(cachedWalls,float.PositiveInfinity,3f,false,true,24)){}
            var freshWalls=new List<(P A,P B,float Below)>();
            foreach(int _ in g.StepWallSteps(freshWalls,float.PositiveInfinity,3f,false,true)){}
            string Key((P A,P B,float Below) w)=>$"{w.A.X},{w.A.Y},{w.A.Z},{w.B.X},{w.B.Z},{w.Below}";
            var a=cachedWalls.Select(Key).OrderBy(s=>s).ToList();var b=freshWalls.Select(Key).OrderBy(s=>s).ToList();
            check(freshWalls.Count>0 && g.StepWallsReused-reusedBefore>0 && a.SequenceEqual(b),
                $"step walls reused per cell block equal a fresh build after one cell changes ({g.StepWallsReused-reusedBefore} cells reused, {freshWalls.Count} walls)");
        }
        // v0.7.47 (live Abyssal): a cave roof far above hides only where floor lies under it.
        grid.Clear();
        grid.SetCell(0,0,Concat(Tiles(0,0,(x,z)=>x<8?(float?)0f:null),Tiles(0,0,(x,z)=>x>=4?(float?)60f:null)));
        grid.Analyze();grid.HiddenRoofSamples=0;grid.CellFaces(0,0,faces,20f);
        bool roofOverFloor=false,roofBeyond=false,floorShown=false;
        foreach(var f in faces){if(f.A.Y>=59&&f.A.X<8)roofOverFloor=true;if(f.A.Y>=59&&f.A.X>=8)roofBeyond=true;if(f.A.Y<1&&f.A.X>=4)floorShown=true;}
        ulong roofA=grid.Signature(0,0,20f,40),roofB=grid.Signature(0,0,70f,40),roofC=grid.Signature(0,0,20f,40);
        check(roofA!=roofB && roofA==roofC,"a cell's fingerprint follows the roof height when it has a level above it");
        check(!roofOverFloor && roofBeyond && floorShown && grid.HiddenRoofSamples==48,
            "a roof 60m above hides where floor lies under it, so that floor shows; roof with nothing under it stays");
        grid.CellFaces(0,0,faces);
        bool roofShown=false;foreach(var f in faces)roofShown|=f.A.Y>=59&&f.A.X<7;check(roofShown,"with no roof height set, every kept level is drawn");
        // v0.7.64: cave roofs are hidden per sample (replaces the 2m column cut).
        grid.Clear();
        grid.SetCell(0,0,Concat(Concat(Tiles(0,0,(x,z)=>0f),Tiles(0,0,(x,z)=>x<6?(float?)16f:null)),Tiles(0,0,(x,z)=>x>=8?(float?)6f:null)));
        grid.Analyze();grid.PlayerY=1f;grid.CellFaces(0,0,faces);
        bool caveRoof=false,ledge=false,caveFloor=false;
        foreach(var f in faces){if(f.A.Y>15f)caveRoof=true;if(Math.Abs(f.A.Y-6f)<0.5f)ledge=true;if(f.A.Y<0.5f&&f.A.X<5f)caveFloor=true;}
        grid.PlayerY=16f;grid.CellFaces(0,0,faces);
        bool roofFromAbove=false;foreach(var f in faces) roofFromAbove|=f.A.Y>15f;
        grid.PlayerY=float.NaN;
        check(!caveRoof && ledge && caveFloor && roofFromAbove,"a cave roof 16m over the survivor's floor is hidden per sample; a 6m ledge stays; standing on the roof shows it");
        // v0.7.51: enclosed holes of any shape (up to MaxHole) join the floor.
        grid.Clear();
        grid.SetCell(0,0,Tiles(0,0,(x,z)=>x>=3&&x<=7&&z>=3&&z<=7?(float?)null:0f));
        grid.Analyze();
        bool holeFilled=true;for(int x=3;x<=7;x++)for(int z=3;z<=7;z++)holeFilled&=grid.LevelsAt(x,z).Length==1&&grid.Kept(x,z,0)&&grid.ComponentAt(x,z,0)==grid.ComponentAt(0,0,0);
        check(holeFilled && grid.FilledHoles==25,"a 5x5m enclosed hole in a floor is filled seamlessly into the floor's patch");
        grid.Clear();
        grid.SetCell(0,0,Tiles(0,0,(x,z)=>x>=3&&x<=8&&z>=3&&z<=8?(float?)null:x*0.5f));
        grid.Analyze();
        Console.WriteLine($"  (slope hole: levels {string.Join(",",grid.LevelsAt(6,5).ToArray())}, filled {grid.FilledHoles}, patches {grid.Components})");
        check(grid.LevelsAt(6,5).Length==1 && Math.Abs(grid.LevelsAt(6,5)[0]-3f)<0.75f && grid.Components==1,"a hole in a slope is filled following the slope, not as a flat plug");
        grid.Clear();
        grid.SetCell(0,0,Tiles(0,0,(x,z)=>x>=8&&z>=3&&z<=7?(float?)null:0f));
        grid.Analyze();
        check(grid.LevelsAt(10,5).Length==0,"a gap open to unexplored ground is not invented");
        // v0.7.51: outlines where a patch ends; merged into straight runs.
        grid.Clear();
        for(int cx=0;cx<3;cx++)for(int cz=0;cz<3;cz++)
            grid.SetCell(cx,cz,Tiles(cx,cz,(x,z)=>x>=14&&x<=21&&z>=14&&z<=21?5f:0f));
        grid.Analyze();
        var outline=new List<(P A,P B)>();grid.Outline(outline);
        float outlineLength=0;bool level=true;
        foreach(var s in outline){outlineLength+=(float)Math.Sqrt((s.A.X-s.B.X)*(s.A.X-s.B.X)+(s.A.Z-s.B.Z)*(s.A.Z-s.B.Z));level&=s.A.Y==s.B.Y&&(s.A.Y==0||s.A.Y==5);}
        check(outlineLength>52 && outlineLength<64.01f && level,
            $"an 8m platform is outlined on its lip and on the wall foot below ({outlineLength:F1}m, corners rounded); unexplored edges get none");
        // v0.7.52: outline runs chain into smoothed polylines; speckle is dropped.
        var stairs=new List<(P A,P B)>();
        for(int i=0;i<8;i++){stairs.Add((new P(i,0,i),new P(i+1,0,i)));stairs.Add((new P(i+1,0,i),new P(i+1,0,i+1)));}
        stairs.Add((new P(20,0,20),new P(22,0,20))); // 2m speckle.
        var lines=new List<List<P>>();FloorGrid.Chain(stairs,lines,6f);
        bool diagonal=true;foreach(var p in lines[0])diagonal&=Math.Abs(p.X-p.Z)<=0.51f;
        check(lines.Count==1 && lines[0].Count>10 && diagonal,"a 1m staircase outline chains into one line smoothed onto its diagonal; a 2m speckle is dropped");
        // v0.7.57: floor edges are smooth 0.5 contours of a blurred patch field.
        grid.Clear();
        for(int cx=0;cx<2;cx++)for(int cz=0;cz<2;cz++) grid.SetCell(cx,cz,Tiles(cx,cz,(x,z)=>x+z<=12?0f:(float?)null));
        grid.Analyze();
        var cut=new List<(P A,P B,P C)>();grid.CellFaces(0,0,cut);
        float reach=0;bool inside=true;foreach(var f in cut) foreach(var p in new[]{f.A,f.B,f.C}){inside&=p.X+p.Z<=13.8f;reach=Math.Max(reach,p.X+p.Z);}
        check(inside && reach>13.2f,"a stair-stepped floor edge facing empty ground is drawn as a straight diagonal through the steps, no 1m teeth");
        bool Covered(List<(P A,P B,P C)> faces,float px,float pz)
        {
            foreach(var f in faces)
            {
                float d1=(px-f.B.X)*(f.A.Z-f.B.Z)-(f.A.X-f.B.X)*(pz-f.B.Z),d2=(px-f.C.X)*(f.B.Z-f.C.Z)-(f.B.X-f.C.X)*(pz-f.C.Z),d3=(px-f.A.X)*(f.C.Z-f.A.Z)-(f.C.X-f.A.X)*(pz-f.A.Z);
                bool neg=d1<-1e-4f||d2<-1e-4f||d3<-1e-4f,pos=d1>1e-4f||d2>1e-4f||d3>1e-4f;
                if(!(neg&&pos)) return true;
            }
            return false;
        }
        grid.Clear();
        for(int cx=0;cx<2;cx++)for(int cz=0;cz<2;cz++) grid.SetCell(cx,cz,Tiles(cx,cz,(x,z)=>x+z<=12?0f:(float?)6f));
        grid.Analyze();grid.CellFaces(0,0,cut);
        bool lip=true,cliffFlat=true;int uncovered=0;
        foreach(var f in cut)
        {
            var ps=new[]{f.A,f.B,f.C};bool high=ps[0].Y>3f;
            foreach(var p in ps){cliffFlat&=(p.Y>3f)==high;if(high&&p.X>2.5f&&p.Z>2.5f)lip&=p.X+p.Z>=13.2f;}
        }
        for(float px=0.6f;px<12.5f;px+=0.25f) for(float pz=0.6f;pz<12.5f;pz+=0.25f) if(!Covered(cut,px,pz)) uncovered++;
        check(lip && cliffFlat && uncovered==0,"a stair-stepped cliff lip and the floor below meet on one smooth diagonal: no teeth and no gap");
        // Live v0.7.57: ground that mixes patches sample by sample stays covered.
        grid.Clear();
        for(int cx=0;cx<2;cx++)for(int cz=0;cz<2;cz++) grid.SetCell(cx,cz,Tiles(cx,cz,(x,z)=>((x>>1)+(z>>1))%2==0?0f:6f));
        grid.Analyze();grid.CellFaces(0,0,cut);
        int mixedGaps=0;for(float px=2.6f;px<12f;px+=0.25f) for(float pz=2.6f;pz<12f;pz+=0.25f) if(!Covered(cut,px,pz)) mixedGaps++; // 12..12.5 is the next cell's squares.
        check(mixedGaps==0,$"a floor mixing 2m patches at two heights is fully covered ({mixedGaps} uncovered points)");
        // Long treads (3m run, 1m rise) also smooth: the outline stays near one line.
        grid.Clear();
        for(int cx=0;cx<2;cx++)for(int cz=0;cz<2;cz++) grid.SetCell(cx,cz,Tiles(cx,cz,(x,z)=>3*z<=x+9?0f:(float?)null));
        grid.Analyze();
        var edge=new List<(P A,P B)>();grid.Outline(edge,float.PositiveInfinity,1);
        var onEdge=new List<P>();foreach(var s in edge) foreach(var p in new[]{s.A,s.B}) if(p.X>4f && p.X<20f && p.Z>2f && p.Z<22f) onEdge.Add(p);
        float mx=0,mz=0;foreach(var p in onEdge){mx+=p.X;mz+=p.Z;}mx/=Math.Max(1,onEdge.Count);mz/=Math.Max(1,onEdge.Count);
        float sxx=0,sxz=0;foreach(var p in onEdge){sxx+=(p.X-mx)*(p.X-mx);sxz+=(p.X-mx)*(p.Z-mz);}
        float slope=sxz/Math.Max(1e-6f,sxx),worst=0;foreach(var p in onEdge) worst=Math.Max(worst,Math.Abs(p.Z-(mz+slope*(p.X-mx))));
        check(onEdge.Count>10 && worst<0.3f && Math.Abs(slope-1/3f)<0.05f,$"a 3m-tread staircase edge is drawn as one smooth slope (worst {worst:F2}m off the line, slope {slope:F2})");
        // Live v0.7.59: the faces must follow that line too (no rescued 1m squares at the edge's corners).
        float beyond=0;
        for(int cx=0;cx<2;cx++)for(int cz=0;cz<2;cz++){grid.CellFaces(cx,cz,cut);foreach(var f in cut) foreach(var p in new[]{f.A,f.B,f.C}) if(p.X>4f&&p.X<20f) beyond=Math.Max(beyond,p.Z-(mz+slope*(p.X-mx)));}
        check(beyond<0.1f,$"the floor faces of a 3m-tread edge stay inside the smooth line ({beyond:F2}m beyond)");
        // v0.7.69 (live Abyssal dump): a cliff lip over a floor 20m below, both
        // one patch through a 2m-step wall. The lip must still end on a smooth
        // line, not in whole 1m squares stepping over the floor below.
        grid.Clear();
        for(int cx=0;cx<3;cx++)for(int cz=0;cz<3;cz++)
        {
            var lipSource=new List<(P,P,P)>(Tiles(cx,cz,(x,z)=>0f));
            lipSource.AddRange(Tiles(cx,cz,(x,z)=>x/3+z/3<=5?20f:(float?)null));
            lipSource.AddRange(Tiles(cx,cz,(x,z)=>z==0 && x>=18 && x<=26?20f-2f*(x-17):(float?)null));
            grid.SetCell(cx,cz,lipSource);
        }
        grid.Analyze();
        check(grid.ComponentAt(2,2,1)==grid.ComponentAt(30,30,0),"the lip and the floor below form one patch through the wall (test setup)");
        float lipBeyond=0;var lipFaces=new List<(P A,P B,P C)>();
        for(int cx=0;cx<3;cx++)for(int cz=0;cz<3;cz++){grid.CellFaces(cx,cz,lipFaces);foreach(var f in lipFaces) if(f.A.Y>15f&&f.B.Y>15f&&f.C.Y>15f) foreach(var p in new[]{f.A,f.B,f.C}) if(p.X>4f&&p.X<14f&&p.Z>4f&&p.Z<14f) lipBeyond=Math.Max(lipBeyond,(p.X+p.Z-19.5f)/1.4142f);}
        check(grid.DrawnBelow(30.5f,30.5f,20f,1.5f,float.PositiveInfinity)==0f && float.IsNaN(grid.DrawnBelow(30.5f,30.5f,1f,1.5f,float.PositiveInfinity)),
            "a wall under the lip reaches the floor 20m below; nothing lies under the floor itself");
        check(lipBeyond<0.8f,$"a cliff lip joined to the floor below by its wall still ends on a smooth line ({lipBeyond:F2}m beyond)");
        // v0.7.71 (live Abyssal dump): a roof joined to the floor under it by a
        // gentle ramp is one sheet. Where it is hidden (floor below), no roof
        // squares may be drawn over that floor.
        grid.Clear();
        for(int cx=0;cx<3;cx++)for(int cz=0;cz<3;cz++)
        {
            var roofSource=new List<(P,P,P)>(Tiles(cx,cz,(x,z)=>0f));
            roofSource.AddRange(Tiles(cx,cz,(x,z)=>z>20?(float?)null:x<=8?25f:x<=32?25f-(x-8):(float?)null));
            grid.SetCell(cx,cz,roofSource);
        }
        grid.Analyze();
        check(grid.SheetAt(4,4,1)==grid.SheetAt(4,4,0),"the roof and the floor under it form one sheet through the ramp (test setup)");
        int roofDrawn=0;var roofFaces=new List<(P A,P B,P C)>();
        for(int cx=0;cx<3;cx++)for(int cz=0;cz<3;cz++){grid.CellFaces(cx,cz,roofFaces,20f);foreach(var f in roofFaces) if(f.A.Y>20f||f.B.Y>20f||f.C.Y>20f) roofDrawn++;}
        check(roofDrawn==0,$"a roof hidden over a floor draws nothing even when a ramp joins them ({roofDrawn} roof faces)");
        // v0.7.65: 3m blocks stepping diagonally (blocky source floor) also smooth.
        grid.Clear();
        for(int cx=0;cx<3;cx++)for(int cz=0;cz<3;cz++) grid.SetCell(cx,cz,Tiles(cx,cz,(x,z)=>x/3+z/3<=5?0f:(float?)null));
        grid.Analyze();
        var blockEdge=new List<(P A,P B)>();grid.Outline(blockEdge,float.PositiveInfinity,1);
        float blockWorst=0;int blockPoints=0;
        foreach(var s in blockEdge) foreach(var p in new[]{s.A,s.B}) if(p.X>4f&&p.X<14f&&p.Z>4f&&p.Z<14f){blockPoints++;blockWorst=Math.Max(blockWorst,Math.Abs(p.X+p.Z-19.5f)/1.4142f);}
        check(blockPoints>6 && blockWorst<0.8f,$"a diagonal edge made of 3m blocks is drawn close to a straight line ({blockWorst:F2}m worst off)");
        // v0.7.59: per-cell fingerprints let unchanged cells skip faces and outline.
        grid.Clear();
        for(int cx=0;cx<4;cx++)for(int cz=0;cz<4;cz++) grid.SetCell(cx,cz,Tiles(cx,cz,(x,z)=>x>=14&&x<=21&&z>=14&&z<=21?5f:0f));
        grid.Analyze();
        ulong near=grid.Signature(1,1,float.PositiveInfinity,40),far=grid.Signature(3,3,float.PositiveInfinity,40);
        var first=new List<(P A,P B)>();grid.Outline(first,float.PositiveInfinity,40);
        grid.SetCell(0,3,Tiles(0,3,(x,z)=>1f));grid.Analyze();
        bool farSame=grid.Signature(3,3,float.PositiveInfinity,40)==far,nearSame=grid.Signature(1,1,float.PositiveInfinity,40)==near;
        grid.SetCell(1,1,Tiles(1,1,(x,z)=>x==13&&z==13?2f:(x>=14&&x<=21&&z>=14&&z<=21?5f:0f)));grid.Analyze();
        bool nearChanged=grid.Signature(1,1,float.PositiveInfinity,40)!=near;
        var cached=new List<(P A,P B)>();grid.Outline(cached,float.PositiveInfinity,40);int reused=grid.OutlineReused;
        var fresh=new FloorGrid();
        for(int cx=0;cx<4;cx++)for(int cz=0;cz<4;cz++) fresh.SetCell(cx,cz,cx==0&&cz==3?Tiles(0,3,(x,z)=>1f):cx==1&&cz==1?Tiles(1,1,(x,z)=>x==13&&z==13?2f:(x>=14&&x<=21&&z>=14&&z<=21?5f:0f)):Tiles(cx,cz,(x,z)=>x>=14&&x<=21&&z>=14&&z<=21?5f:0f));
        fresh.Analyze();var expected=new List<(P A,P B)>();fresh.Outline(expected,float.PositiveInfinity,40);
        var a1=cached.Select(s=>s.ToString()).OrderBy(s=>s).ToList();var a2=expected.Select(s=>s.ToString()).OrderBy(s=>s).ToList();
        check(farSame && nearSame && nearChanged && reused>0 && a1.SequenceEqual(a2),$"a cell's fingerprint ignores changes beyond its border and catches changes inside; cached outlines match a fresh build ({reused} cells reused)");
        // v0.7.52: unchanged grids skip analysis (steady-state power saving).
        int version=grid.Version;grid.Analyze();
        bool skipped=grid.Version==version;
        grid.SetCell(0,0,Tiles(0,0,(x,z)=>1f));grid.Analyze();
        check(skipped && grid.Version==version+1 && grid.LevelsAt(0,0)[0]==1f,"analysis is skipped while no cell changed and re-runs after a change");
        grid.Clear();grid.SetCell(0,0,Tiles(0,0,(x,z)=>0f));
        grid.RemoveCell(0,0);
        check(grid.CellCount==0 && grid.LevelsAt(1,1).Length==0,"removing a cell forgets its samples");
    }
}

using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using SecondChance;
using P = SecondChance.TerrainContours.Point;
class Program
{
    static int checks;
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; Console.WriteLine("PASS: " + message); }
    static void Pyramid(TerrainContours map, float x = 0, float floor = 0)
    {
        P top = new(x, floor + 16, 0);
        P[] rim = { new(x-16,floor,-16), new(x+16,floor,-16), new(x+16,floor,16), new(x-16,floor,16) };
        for (int i=0; i<4; i++) map.AddTriangle(rim[i], rim[(i+1)%4], top);
    }
    static float Height(float x, float z) =>
        4f + 76f*(float)Math.Exp(-((x+45)*(x+45)/2300f+(z+18)*(z+18)/1700f)) +
        56f*(float)Math.Exp(-((x-42)*(x-42)/1600f+(z-30)*(z-30)/2000f)) +
        31f*(float)Math.Exp(-((x-40)*(x-40)/900f+(z+62)*(z+62)/700f));
    static void Main(string[] args)
    {
        if(args.Length>0 && args[0]=="--cache-pressure") {CachePressureTests.Run();return;}
        if(args.Length>0 && args[0]=="--discovery-profile") {DiscoveryProfile.Run();return;}
        if(args.Length>2 && args[0]=="--replay-floor") {FloorReplay.Run(args[1],args[2]);return;}
        MapPresentationTests.Run(Check);RadarDiscoveryTests.Run(Check);RadarIconEchoTests.Run(Check);RenderGateTests.Run(Check);WalkableLayerTests.Run(Check);ReadabilityTests.Run(Check);FloorGridTests.Run(Check);MapCellStoreTests.Run(Check);
        Check(Math.Abs(ProjectedBounds.Radius(2,0,0,3,0,0)-Math.Sqrt(13))<0.00002,
            "orthographic bounds include both projected horizontal extents");
        Check(ProjectedBounds.Radius(0,0,0,0,0,0)>0,
            "degenerate bounds round outward at the sweep boundary");
        Check(Math.Abs(ProjectedBounds.Radius(2,1,-1,3,0.5f,-2)-ProjectedBounds.Radius(-2,-1,-1,3,0.5f,-2))<0.00001,
            "reflected terrain transforms preserve conservative bounds");
        var boundsRandom=new Random(724);bool allCornersCovered=true,angularCoverage=true;
        for(int sample=0;sample<1000;sample++)
        {
            var axes=new float[6];for(int i=0;i<6;i++)axes[i]=(float)(boundsRandom.NextDouble()*2-1);
            float radius=ProjectedBounds.Radius(axes[0],axes[1],axes[2],axes[3],axes[4],axes[5]);
            double exact=0;
            for(int signs=0;signs<8;signs++)
            {
                double x=((signs&1)==0?1:-1)*axes[0]+((signs&2)==0?1:-1)*axes[2]+((signs&4)==0?1:-1)*axes[4];
                double y=((signs&1)==0?1:-1)*axes[1]+((signs&2)==0?1:-1)*axes[3]+((signs&4)==0?1:-1)*axes[5];
                exact=Math.Max(exact,Math.Sqrt(x*x+y*y));
            }
            allCornersCovered &= radius>=exact-0.000001 && radius-exact<0.00002;
            for(int phase=0;phase<24;phase++)
                angularCoverage &= !RadarSweep.Visible(2,3,exact,phase*0.5) || RadarSweep.Visible(2,3,radius,phase*0.5);
        }
        Check(allCornersCovered,"affine bounds cover every corner of1000 skewed rotated and scaled projections without inflating the footprint");
        Check(angularCoverage,"optimized bounds never cull an original visible page across the complete radar rotation");
        Check(RadarSweep.Alpha(0,1,0)==1,"sweep reveals directly under the beam");
        Check(RadarSweep.Alpha(1,0,0)==0,"future quarter has not been revealed");
        Check(RadarSweep.Alpha(-1,0,0)>0,"previous quarter fades behind the beam");
        Check(Math.Abs(RadarSweep.Alpha(1,0,2)-RadarSweep.Alpha(1,0,2+RadarSweep.Period))<0.00001,"sweep wraps without discontinuity after a complete rotation");
        Check(RadarSweep.Alpha(0,1,0.5)>RadarSweep.Alpha(0,1,1.5) && RadarSweep.Alpha(0,1,1.5)>0,"shorter icon trail dims older returns before the next rotation");
        Check(!RadarSweep.Visible(1,0,0.01,0),"fully faded terrain page is culled");
        Check(RadarSweep.Visible(0,1,0.01,0),"page intersecting beam is kept");
        Check(RadarSweep.Visible(0,0,1,0),"page surrounding player stays drawable");
        Check(RadarSweep.Visible(0.01,1,0.05,0),"conservative page extent keeps the entering edge");
        Check(MapElevation.Band(10)>MapElevation.Band(0) && MapElevation.Band(-10)<MapElevation.Band(0) && MapElevation.Band(6)==MapElevation.Band(0),"a small incline keeps the survivor colour; hills above and below the survivor have distinct colors");
        bool heightMonotone=true,hueMatches=true;float previousPosition=-1,previousHue=361;
        for(int i=-1200;i<=1200;i++){
            float y=i/10f,position=MapElevation.HeightPosition(y);var floorTint=MapElevation.Tint(position,false);var iconTint=MapElevation.Tint(position,true);
            float max=Math.Max(iconTint.R,Math.Max(iconTint.G,iconTint.B)),min=Math.Min(iconTint.R,Math.Min(iconTint.G,iconTint.B));
            float hue=max==iconTint.R?(iconTint.G-iconTint.B)/(max-min):max==iconTint.G?2+(iconTint.B-iconTint.R)/(max-min):4+(iconTint.R-iconTint.G)/(max-min);
            hue*=60;if(hue<0)hue+=360;
            heightMonotone &= position>=previousPosition && hue<=previousHue+0.001;
            previousPosition=position;previousHue=hue;
            hueMatches &= Math.Abs(floorTint.R/floorTint.B-iconTint.R/iconTint.B)<0.00001 && Math.Abs(floorTint.G/floorTint.B-iconTint.G/iconTint.B)<0.00001;
        }
        Check(heightMonotone,"elevation hue runs one way, navy and blue below through survivor teal to green, gold, orange and rust above");
        Check(hueMatches,"floor and bright interactable gradients use identical hues at every relative elevation");
        var nearTint=MapElevation.Tint(0.5f,false);
        Check(nearTint.R==0.16f && nearTint.G==0.58f && nearTint.B==0.55f && MapElevation.HeightPosition(-96)==0 && MapElevation.HeightPosition(96)==1,
            "survivor level is the bright teal tone and the gradient saturates at the same outer height range");
        bool bandsExact=true;
        for(int band=0;band<MapElevation.Bands;band++){var a=MapElevation.Tint(band/(float)(MapElevation.Bands-1),false);bandsExact&=!(float.IsNaN(a.R));}
        var below=MapElevation.Tint(5/12f,false);var above=MapElevation.Tint(7/12f,false);
        Check(bandsExact && below.B>below.R*3 && above.G>above.B*2 && above.R>nearTint.R*2,"just-below terrain is clearly blue and just-above terrain is clearly green");
        bool rampSmooth=true; var lastRamp=MapElevation.Ramp(-130); for(int i=-1299;i<=1300;i++){ var c=MapElevation.Ramp(i/10f); rampSmooth&=Math.Abs(c.R-lastRamp.R)+Math.Abs(c.G-lastRamp.G)+Math.Abs(c.B-lastRamp.B)<0.03f; lastRamp=c; }
        Check(rampSmooth,"height colours change gradually, no step over 0.03 in 10cm");
        Check(MapElevation.Ramp(3.9f).R==nearTint.R*(1f+0.2f*(1f-3.9f/8f)) || MapElevation.HeightPosition(3.9f)==0.5f && MapElevation.HeightPosition(-3.9f)==0.5f,"ground within 4m reads as the survivor level");
        float Step(float a,float b){var p=MapElevation.Ramp(a);var q=MapElevation.Ramp(b);return Math.Abs(p.R-q.R)+Math.Abs(p.G-q.G)+Math.Abs(p.B-q.B);}
        Check(Step(8,16)>0.2f && Step(16,28)>0.2f && Step(28,44)>0.2f && Step(44,64)>0.2f && Step(0,-8)>0.2f && Step(-8,-28)>0.2f && Step(-28,-64)>0.2f,"every main height reads as a different colour");
        var timing=new FrameTimingCapture(4,2);
        timing.Add(float.NaN);timing.Add(-1);timing.Add(float.PositiveInfinity);
        timing.Add(100);timing.Add(200);
        Check(!timing.Complete,"frame capture ignores invalid intervals and warmup samples");
        timing.Add(10);timing.Add(20);timing.Add(40);timing.Add(60);timing.Add(1000);
        var timingReport=timing.Finish();
        Check(timingReport.count==4 && timingReport.meanMs==32.5f,"bounded frame capture stops exactly at its sample limit");
        Check(timingReport.medianMs==20 && timingReport.p95Ms==60 && timingReport.p99Ms==60,"frame percentiles include the slow tail with nearest-rank statistics");
        Check(timingReport.framesOver25ms==2 && timingReport.framesOver33ms==2 && timingReport.framesOver50ms==1,"frame capture counts visible stall thresholds");
        timingReport.frameMilliseconds[0]=999;
        Check(timing.Finish().frameMilliseconds[0]==10,"exported frame arrays cannot mutate captured samples");
        bool incompleteRejected=false;
        try{new FrameTimingCapture(2,0).Finish();}catch(InvalidOperationException){incompleteRejected=true;}
        Check(incompleteRejected,"incomplete capture cannot be reported as a valid benchmark");
        var cutaway=new TerrainCutaway();
        cutaway.Add(1,0,1);cutaway.Add(9,30,9);
        Check(cutaway.Ceiling(0,0,0)==32,"a hillside height range across one cell cannot fabricate a ceiling");
        cutaway.Add(1,24,1);
        Check(cutaway.Ceiling(0,0,0)==8,"paired hits in the same vertical column cut a confirmed overhead floor");
        Check(cutaway.Ceiling(0,0,24)==56,"standing on the upper platform restores its surface");
        Check(cutaway.Ceiling(0,0,-30)==2,"a distant lower floor cannot cut unrelated terrain around the player");
        Check(cutaway.CeilingAt(9,9,0)==32,"an overhead column cannot cut the neighbouring slope corner");
        float rampArea=0;
        cutaway.VisitClipped(new(4,12,4),new(12,12,4),new(4,12,12),0,0,0,cutaway.Ceiling(0,0,0),
            (a,b,c)=>rampArea+=Math.Abs((b.X-a.X)*(c.Z-a.Z)-(b.Z-a.Z)*(c.X-a.X))*0.5f);
        Check(Math.Abs(rampArea-32)<0.001f,"roof cutaway preserves every square metre of an adjacent raised slope corner");
        float roofArea=0;
        cutaway.VisitClipped(new(0,24,0),new(2,24,0),new(0,24,2),0,0,0,cutaway.Ceiling(0,0,0),
            (a,b,c)=>roofArea+=1);
        Check(roofArea==0,"spatial cutaway still hides the confirmed overhead surface itself");
        // Survivor on a ledge 10m above the column's lowest floor, under a roof at 24m.
        Check(cutaway.Ceiling(0,0,10)==14 && cutaway.CeilingAt(1,1,10)==14,
            "a roof cut never falls below the survivor's own feet");
        float ledgeArea=0;
        cutaway.VisitClipped(new(0,10,0),new(2,10,0),new(0,10,2),0,0,10,cutaway.Ceiling(0,0,10),(a,b,c)=>ledgeArea+=1);
        float ledgeRoof=0;
        cutaway.VisitClipped(new(0,24,0),new(2,24,0),new(0,24,2),0,0,10,cutaway.Ceiling(0,0,10),(a,b,c)=>ledgeRoof+=1);
        Check(ledgeArea>0 && ledgeRoof==0,"the survivor's own ledge stays on the map while the roof above it is still cut");
        cutaway.Clear();Check(cutaway.Ceiling(0,0,0)==32,"stage reset clears ceiling evidence");
        // Floor outline: a platform split by the 12m cell grid (with a T-junction
        // on the cut line) outlines only its true rim; a 2m rock is dropped.
        var outline=new FloorOutline();
        void Quad(float x0,float z0,float x1,float z1,float y=0)
        {outline.AddFace(new(x0,y,z0),new(x1,y,z0),new(x1,y,z1));outline.AddFace(new(x0,y,z0),new(x1,y,z1),new(x0,y,z1));}
        Quad(0.3f,0.3f,12,20.3f);
        Quad(12,0.3f,24.3f,10);Quad(12,10,24.3f,20.3f);
        Quad(40.3f,40.3f,41.8f,41.8f,5); // Rock top: 6m around, under the 8m minimum.
        outline.Build(8);
        float rim=outline.Segments.Sum(s=>MathF.Sqrt((s.A.X-s.B.X)*(s.A.X-s.B.X)+(s.A.Z-s.B.Z)*(s.A.Z-s.B.Z)));
        Check(outline.Components==1 && outline.DroppedComponents==1 && Math.Abs(rim-88)<0.01f, // 24m x 20m platform.
            "floor outline traces the platform rim only, ignoring the map's own cell cuts and tiny props");
        Check(outline.Segments.All(s=>!(Math.Abs(s.A.X-12)<0.01f && Math.Abs(s.B.X-12)<0.01f)),
            "no outline is drawn along a 12m discovery-cell boundary");
        outline.Clear();Check(outline.Segments.Count==0,"outline reset clears every edge");
        var allHeights=new TerrainCutaway {AllElevations=true};
        float deepArea=0,highArea=0;
        allHeights.VisitClipped(new(0,-160,0),new(12,-160,0),new(0,-160,12),0,0,0,float.MaxValue,
            (a,b,c)=>deepArea+=Math.Abs((b.X-a.X)*(c.Z-a.Z)-(b.Z-a.Z)*(c.X-a.X))/2);
        allHeights.VisitClipped(new(0,180,0),new(12,180,0),new(0,180,12),0,0,0,float.MaxValue,
            (a,b,c)=>highArea+=Math.Abs((b.X-a.X)*(c.Z-a.Z)-(b.Z-a.Z)*(c.X-a.X))/2);
        Check(deepArea==72 && highArea==72,"all-elevation mode retains floors far below cliffs and above the player");
        allHeights.Add(1,0,1);allHeights.Add(1,40,1);
        Check(allHeights.CeilingAt(1,1,0)==8 && allHeights.CeilingAt(9,9,0)==float.MaxValue,
            "all-elevation mode cuts only a confirmed local roof and leaves other heights visible");
        Check(MapElevation.Band(-10000)==0 && MapElevation.Band(0)==6 && MapElevation.Band(10000)==12,
            "height gradient covers the entire elevation range without an overflow or missing band");
        var context=new ElevationContext();float contextArea=0,nearArea=0;bool exactContextHeight=true;
        context.Visit(new(0,100,0),new(12,100,0),new(0,100,12),0,(a,b,c)=>{
            contextArea+=Math.Abs((b.X-a.X)*(c.Z-a.Z)-(b.Z-a.Z)*(c.X-a.X))/2;
            exactContextHeight &= a.Y==100 && b.Y==100 && c.Y==100;
        });
        context.Visit(new(0,-100,0),new(12,-100,0),new(0,-100,12),0,(a,b,c)=>
            nearArea+=Math.Abs((b.X-a.X)*(c.Z-a.Z)-(b.Z-a.Z)*(c.X-a.X))/2);
        Check(contextArea==72 && exactContextHeight,"upper floors retain their entire solid area at exact height without hatch holes");
        Check(nearArea==72,"all lower floor area remains solid in the height-context view");
        var explored=new TerrainExploration();explored.Visit(-2,-2);
        Check(explored.Contains(-1,-1) && explored.Contains(0,0),"continuous exploration fills nearby cells across negative coordinates");
        Check(!explored.Contains(20,0),"continuous exploration does not reveal distant terrain");
        Check(explored.Contains(9,0) && explored.Contains(-10,-1),"expanded reveal reaches terrain roughly 120m away on either side");
        Check(!explored.Contains(9,9),"expanded reveal retains a circular boundary instead of uncovering distant diagonal corners");
        explored.Visit(70,-2);
        Check(Enumerable.Range(0,6).All(x=>explored.Contains(x,0)),"ordinary movement leaves a continuous explored corridor");
        explored.Visit(400,-2);
        Check(!explored.Contains(20,0),"teleports do not reveal the space between destinations");
        int exploredCount=explored.Count;explored.Visit(float.NaN,0);
        Check(explored.Count==exploredCount,"invalid exploration cannot add cells");
        explored.Clear();Check(explored.Count==0,"stage reset clears continuous terrain exploration");
        explored.RevealRadius=256;explored.Visit(0,0);
        Check(explored.Contains(20,0),"adjusted 256m reveal reaches terrain beyond the former radius");
        var sortedCells=new List<(int X,int Z)>();var radarCells=new List<(int X,int Z)>();
        explored.Visible(0,0,256,sortedCells);explored.Visible(0,0,256,radarCells,false);
        Check(sortedCells.Count==radarCells.Count && sortedCells.ToHashSet().SetEquals(radarCells),"unsorted radar discovery keeps exactly the same reveal footprint without repeated distance sorting");
        explored.Clear();explored.RevealRadius=128;
        var chunks=new SurfaceChunkCache();
        var square=new List<SurfaceChunkCache.Face> {
            new(new(0,0,0),new(24,0,0),new(24,0,12)),new(new(0,0,0),new(24,0,12),new(0,0,12)) };
        chunks.SetSources(new List<IReadOnlyList<SurfaceChunkCache.Face>> {square});
        chunks.Request(new[]{(0,0),(1,0)});chunks.Advance(1);
        Check(chunks.Get((0,0))==null,"exhausting a frame budget never publishes a partial terrain cell");
        while(chunks.HasPending) chunks.Advance(1);
        float CellArea(IReadOnlyList<SurfaceChunkCache.Face> faces)=>faces.Sum(f=>Math.Abs((f.B.X-f.A.X)*(f.C.Z-f.A.Z)-(f.B.Z-f.A.Z)*(f.C.X-f.A.X))*0.5f);
        Check(Math.Abs(CellArea(chunks.Get((0,0)))-144)<0.001f && Math.Abs(CellArea(chunks.Get((1,0)))-144)<0.001f,
            "adjoining completed chunks retain every square metre across their common seam");
        {
            // v0.7.106: appended sources re-clip only the cells they overlap.
            var appendCache=new SurfaceChunkCache();
            var first=new List<IReadOnlyList<SurfaceChunkCache.Face>>{square};
            appendCache.SetSources(first);appendCache.Request(new[]{(0,0),(1,0),(2,0)});while(appendCache.HasPending) appendCache.Advance(64);
            var keptRight=appendCache.Get((1,0));
            var patch=new List<SurfaceChunkCache.Face>{new(new(1,5,1),new(4,5,1),new(1,5,4)),new(new(25,5,1),new(28,5,1),new(25,5,4))};
            appendCache.SetSources(new List<IReadOnlyList<SurfaceChunkCache.Face>>{square,patch});
            Check(appendCache.IndexPending && appendCache.FullRebuilds==1 && appendCache.Appends==1,"an appended source extends the index instead of rebuilding it");
            appendCache.Request(new[]{(0,0),(1,0),(2,0)});while(appendCache.HasPending) appendCache.Advance(64);
            Check(appendCache.Get((0,0)).Any(f=>f.A.Y==5) && appendCache.Get((2,0)).Any(f=>f.A.Y==5) && ReferenceEquals(keptRight,appendCache.Get((1,0))),
                "appended faces reach the cells they overlap; untouched cells keep their geometry");
        }
        var previousChunk=chunks.Get((0,0));
        var raised=square.Select(f=>new SurfaceChunkCache.Face(new(f.A.X,12,f.A.Z),new(f.B.X,12,f.B.Z),new(f.C.X,12,f.C.Z))).ToList();
        chunks.SetSources(new List<IReadOnlyList<SurfaceChunkCache.Face>> {raised});chunks.Request(new[]{(0,0)});chunks.Advance(1);
        Check(ReferenceEquals(previousChunk,chunks.Get((0,0))),"old completed geometry remains while its replacement is incomplete");
        while(chunks.HasPending) chunks.Advance(1);
        Check(chunks.Get((0,0)).All(f=>f.A.Y==12 && f.B.Y==12 && f.C.Y==12),"replacement swaps all cell faces together at their real elevation");
        chunks.SetSources(new List<IReadOnlyList<SurfaceChunkCache.Face>> {new List<SurfaceChunkCache.Face> {
            new(new(0,0,0),new(3,0,0),new(0,0,12)),new(new(9,0,0),new(12,0,0),new(12,0,12)) }});
        chunks.Request(new[]{(0,0)});while(chunks.HasPending) chunks.Advance(1);
        Check(chunks.Get((0,0)).All(f=>!SurfaceClipper.Covers(f.A,f.B,f.C,new(6,0,6))),"chunk filling preserves a genuine gap between separate terrain islands");
        chunks.Clear();Check(chunks.CompletedCount==0 && !chunks.HasPending,"stage reset discards both completed and pending surfaces");
        var indexed=new SurfaceChunkCache();
        var remote=Enumerable.Range(0,2000).Select(i=>new SurfaceChunkCache.Face(new(10000+i*24,0,0),new(10012+i*24,0,0),new(10000+i*24,0,12))).ToList();
        indexed.SetSources(new List<IReadOnlyList<SurfaceChunkCache.Face>> {square,remote});
        while(indexed.HasPending) indexed.Advance(64);
        indexed.Request(new[]{(0,0)});indexed.Advance(16);
        Check(!indexed.HasPending && Math.Abs(CellArea(indexed.Get((0,0)))-144)<0.001f,
            "indexed cell completes within a small work budget regardless of thousands of distant faces");
        indexed.Clear();indexed.SetSources(new List<IReadOnlyList<SurfaceChunkCache.Face>> {new List<SurfaceChunkCache.Face> {
            new(new(-500,0,-500),new(500,0,-500),new(-500,0,500)) }});
        indexed.Request(new[]{(-1,-1)});while(indexed.HasPending) indexed.Advance(16);
        Check(CellArea(indexed.Get((-1,-1)))>100,"enormous triangles retain exact coverage through the bounded common list");
        indexed.Clear();indexed.SetSources(new List<IReadOnlyList<SurfaceChunkCache.Face>>());
        indexed.Request(Enumerable.Range(0,900).Select(i=>(i,0)));while(indexed.HasPending) indexed.Advance(64);
        Check(indexed.CompletedCount==900,"wide nearby reveal retains completed cells instead of repeatedly evicting them");
        float panelX,panelY;
        Check(MapProjection.TryPanel(0.25f,0.75f,10,0,0,1,1,200,200,7,out panelX,out panelY) && panelX==-50 && panelY==50,
            "icon projection maps texture coordinates to the correct panel quadrant");
        Check(MapProjection.TryPanel(0.25f,0.75f,10,0,0,1,1,320,320,7,out panelX,out panelY) && panelX==-80 && panelY==80,
            "expanding the map scales icon positions with the terrain");
        Check(MapProjection.TryPanel(0.25f,0.75f,10,0.25f,0.25f,0.5f,0.5f,200,200,0,out panelX,out panelY) && panelX==-100 && panelY==100,
            "cropped texture UVs keep map icons registered");
        Check(MapProjection.TryPanel(0.25f,0.75f,10,0,1,1,-1,200,200,7,out panelX,out panelY) && panelX==-50 && panelY==-50,
            "flipped texture UVs do not invert marker placement incorrectly");
        Check(!MapProjection.TryPanel(0.5f,0.5f,-1,0,0,1,1,200,200,7,out panelX,out panelY),"icons behind the map camera are hidden");
        Check(!MapProjection.TryPanel(0.01f,0.5f,10,0,0,1,1,200,200,7,out panelX,out panelY),"icons near the border are hidden instead of shifted away from their world anchors");
        Check(!MapProjection.TryPanel(float.NaN,0.5f,10,0,0,1,1,200,200,7,out panelX,out panelY),"invalid icon projections cannot enter the HUD");
        var clipper=new SurfaceClipper();
        var clipped=clipper.Clip(new(-10,-10,-10),new(30,30,-10),new(-10,-10,30),0,12,0,12,-5,20);
        Check(clipped.Count>=3 && clipped.All(p=>p.X>=0 && p.X<=12 && p.Z>=0 && p.Z<=12),"native surface is clipped exactly at explored cell boundaries");
        Check(clipped.All(p=>Math.Abs(p.Y-p.X)<0.0001f),"surface clipping preserves the source slope rather than flattening terrain");
        clipped=clipper.Clip(new(0,0,0),new(20,20,0),new(0,0,20),0,20,0,20,4,8);
        Check(clipped.Count>=3 && clipped.All(p=>p.Y>=4 && p.Y<=8),"cutaway clips crossing faces at the elevation window");
        Check(clipper.Clip(new(100,0,100),new(110,0,100),new(100,0,110),0,12,0,12,-5,5).Count==0,"unexplored native geometry produces no filled surface");
        Check(clipper.Clip(new(float.NaN,0,0),new(1,0,0),new(0,0,1),0,12,0,12,-5,5).Count==0,"invalid mesh positions are rejected by the surface clipper");
        Check(SurfaceClipper.Covers(new(0,0,0),new(12,12,0),new(0,0,12),new(3,3,3)) &&
            !SurfaceClipper.Covers(new(0,0,0),new(12,12,0),new(0,0,12),new(3,15,3)),"fallback coverage distinguishes stacked floors at the same horizontal position");
        Check(!SurfaceClipper.Covers(new(0,0,0),new(12,0,0),new(0,0,12),new(11,0,11)),"native triangle bounds do not fill holes outside the triangle");
        var discovery=new MapDiscovery();
        Check(!discovery.Contains(0,0,0), "unvisited stage has no known interactables");
        discovery.Visit(-2,-20,-2);
        Check(discovery.Contains(-10,-20,-10), "nearby discovery handles negative world coordinates");
        Check(discovery.Contains(120,-20,-2), "interactable discovery reaches the enlarged nearby terrain area");
        Check(!discovery.Contains(160,-20,0), "distant scanner targets remain undiscovered");
        Check(!discovery.Contains(-2,50,-2), "an overhead chest is not discovered from far below");
        int volumes=discovery.Count; discovery.Visit(-2,-20,-2);
        Check(discovery.Count==volumes,"standing still does not grow discovery storage");
        discovery.Visit(100,0,100);
        Check(discovery.Contains(-10,-20,-10),"discovery persists after leaving an area");
        discovery.Clear(); Check(discovery.Count==0,"stage reset discards discovered volumes");
        discovery.Visit(float.NaN,0,0); Check(discovery.Count==0,"invalid positions cannot reveal terrain");
        discovery.Visit(0,0,0,128);Check(!discovery.Contains(240,0,0),"small radius leaves far interactables undiscovered");
        discovery.Visit(0,0,0,256);Check(discovery.Contains(240,0,0),"increasing radius while stationary immediately reveals farther interactables");
        discovery.Visit(0,0,0,64);Check(discovery.Contains(240,0,0),"reducing radius preserves already discovered interactables");
        var frontier=new MapDiscovery();
        var expectedVolumes=new HashSet<(int,int,int)>();
        var visits=new[]{(0,0,0,64),(1,0,1,64),(-2,1,3,64),(-2,1,3,128),
            (-3,7,-2,64),(200,-10,-200,64),(0,0,0,512),(1,1,1,512),(1,1,1,64)};
        bool exactFrontier=true;
        foreach(var v in visits)
        {
            frontier.Visit(v.Item1*8,v.Item2*8,v.Item3*8,v.Item4);
            int extent=v.Item4/8;
            for(int x=-extent;x<=extent;x++) for(int z=-extent;z<=extent;z++)
                if(x*x+z*z<=extent*extent) for(int y=-4;y<=4;y++)
                    expectedVolumes.Add((v.Item1+x,v.Item2+y,v.Item3+z));
            exactFrontier &= frontier.Count==expectedVolumes.Count && expectedVolumes.All(p=>frontier.Contains(p.Item1*8,p.Item2*8,p.Item3*8));
        }
        Check(exactFrontier,"frontier discovery exactly matches full disks across diagonal movement, elevation, teleports and radius edits");
        frontier.Clear();frontier.Visit(0,0,0,64);
        Check(frontier.Count==1773,"stage reset also resets frontier subtraction history");
        var edges=new StructureEdges(); var features=new List<(P,P)>();
        edges.AddTriangle(new(0,0,0),new(10,0,0),new(10,0,10));
        edges.AddTriangle(new(0,0,0),new(10,0,10),new(0,0,10));
        edges.Visit((a,b)=>features.Add((a,b)));
        Check(features.Count==4,"flat platform keeps its four sides and removes its diagonal");
        edges.Clear(); features.Clear();
        edges.AddTriangle(new(0,0,0),new(10,0,0),new(0,0,10));
        edges.AddTriangle(new(0,0,0),new(0,10,0),new(10,0,0));
        edges.Visit((a,b)=>features.Add((a,b)));
        Check(features.Count==5,"a right angle structure retains its shared corner edge");
        edges.Clear(); features.Clear(); edges.Visit((a,b)=>features.Add((a,b)));
        Check(features.Count==0,"stage reset removes old structure edges");
        var map = new TerrainContours(); map.Clear(4); Pyramid(map); map.Stitch();
        Check(map.Paths.Count == 3 && map.Paths.All(p=>p.Closed), "adjacent triangles form three closed elevation rings");
        Check(map.Paths.All(p=>p.Points.Count==4), "shared endpoints connect without duplicate closing vertex");
        Check(map.Paths.All(p=>p.Points.All(v=>v.Y==p.Level*4)), "every point lies on an absolute 4m height plane");
        Check(map.Paths.Select(p=>p.Level).Order().SequenceEqual(new[]{1,2,3}), "exact-height triangle vertices do not punch gaps or add peak spikes");
        int segments=map.SegmentCount; Pyramid(map); map.Stitch();
        Check(map.Paths.Count==3, "restitching existing terrain is stable");
        // Stitch is called after all faces; Clear restarts the graph for each rebuild.
        map.Clear(4); Pyramid(map); Pyramid(map); map.Stitch();
        Check(map.SegmentCount==segments && map.Paths.Count==3, "duplicate scans do not duplicate contour strokes");
        map.Clear(4);
        map.AddTriangle(new(0,0,0),new(16,16,0),new(16,16,16));
        map.AddTriangle(new(0,0,0),new(16,16,16),new(0,0,16));
        for(int x=0;x<16;x+=4) for(int z=0;z<16;z+=4) {
            map.AddTriangle(new(x,x,z),new(x+4,x+4,z),new(x+4,x+4,z+4));
            map.AddTriangle(new(x,x,z),new(x+4,x+4,z+4),new(x,x,z+4));
        }
        map.Stitch();
        Check(map.Paths.Count==4 && map.Paths.All(p=>!p.Closed && Math.Abs(p.Length-16)<0.01),
            "overlapping wide and fine scans union into single continuous contours");
        map.Clear(4); Pyramid(map, -40); Pyramid(map,40); map.Stitch();
        Check(map.Paths.Count==6 && map.Paths.All(p=>p.Closed), "disconnected terrain islands never join across undiscovered space");
        map.Clear(4); Pyramid(map,0,-20); map.Stitch();
        Check(map.Paths.Count==3 && map.Paths.All(p=>p.Level<0), "negative world heights retain correctly aligned levels");
        map.Clear(4);
        map.AddTriangle(new(0,0,0),new(0,8,1),new(0.2f,0,0)); map.Stitch();
        Check(map.SegmentCount==1 && map.Paths[0].Length<1.5f, "sub-1.5m intersections are retained for stitching");
        map.Clear(4); map.AddTriangle(new(0,4,0),new(20,4,0),new(0,4,20)); map.Stitch();
        Check(map.Paths.Count==0, "flat platforms do not receive fabricated contour layers");
        map.Clear(4); map.AddTriangle(new(0,0,0),new(0,8,10),new(10,0,0)); map.Stitch();
        Check(map.Paths.Count==1 && !map.Paths[0].Closed, "unexplored triangle boundary remains an open path");
        var smooth=new List<P>(); var original=map.Paths[0]; TerrainContours.Smooth(original,smooth);
        Check(smooth[0].X==original.Points[0].X && smooth[^1].Z==original.Points[^1].Z, "rounding preserves open endpoints");
        map.Clear(4); Pyramid(map); map.Stitch(); TerrainContours.Smooth(map.Paths[0],smooth);
        Check(smooth.All(p=>p.Y==map.Paths[0].Level*4), "rounding cannot drift between elevation levels");
        map.Clear(4); map.AddTriangle(new(float.NaN,0,0),new(1,8,2),new(2,0,3)); map.Stitch();
        Check(map.Paths.Count==0, "invalid physics samples are rejected safely");
        bool invalid=false; try { map.Clear(0); } catch(ArgumentOutOfRangeException) { invalid=true; }
        Check(invalid,"invalid contour spacing is rejected");
        map.Clear(4); Pyramid(map); map.Stitch(); map.Clear(8); Pyramid(map); map.Stitch();
        Check(map.Paths.Count==1 && map.Paths[0].Points.All(p=>p.Y==8), "stage reset and spacing changes discard old topology");
        map.Clear(1); for(int i=0;i<30000 && !map.BudgetReached;i++)
            map.AddTriangle(new(i*3,0,0),new(i*3,8,2),new(i*3+2,0,0));
        Check(map.BudgetReached && map.SegmentCount==TerrainContours.MaximumSegments,"extreme input obeys bounded segment budget");
        var dense=new TerrainContours.Path { Level=1,Closed=true };
        for(int i=0;i<720;i++) { double angle=i*Math.PI/360; dense.Points.Add(new((float)Math.Cos(angle)*40,4,(float)Math.Sin(angle)*40)); }
        TerrainContours.Simplify(dense,0.3f);
        Check(dense.Closed && dense.Points.Count>=24 && dense.Points.Count<100,"display-scale simplification retains a closed curved hill with fewer vertices");
        Check(dense.Points.All(p=>p.Y==4),"simplification preserves exact contour elevation");
        var open=new TerrainContours.Path(); for(int i=0;i<=100;i++) open.Points.Add(new(i,8,0));
        TerrainContours.Simplify(open,0.3f);
        Check(open.Points.Count==2 && open.Points[0].X==0 && open.Points[1].X==100 && !open.Closed,"simplification preserves open fog boundaries");
        map.Clear(4); Pyramid(map); map.Stitch(false);
        Check(map.Paths.Count==3 && map.Paths.All(p=>p.Closed),"native topology joins without redundant overlap rebuilding");
        map.Clear(4); var watch=Stopwatch.StartNew();
        var triangles=new List<float[]>();
        const int n=96; const float step=2.5f;
        for(int i=0;i<n;i++) for(int j=0;j<n;j++) {
            float x=(i-n/2)*step,z=(j-n/2)*step;
            // Leave an undiscovered swath on one side: its contour endpoints must stay open.
            if(x>70 && z<-30) continue;
            P a=new(x,Height(x,z),z),b=new(x+step,Height(x+step,z),z),
              c=new(x+step,Height(x+step,z+step),z+step),d=new(x,Height(x,z+step),z+step);
            map.AddTriangle(a,b,c); map.AddTriangle(a,c,d);
            triangles.Add(new[]{a.X,a.Y,a.Z,b.X,b.Y,b.Z,c.X,c.Y,c.Z});
            triangles.Add(new[]{a.X,a.Y,a.Z,c.X,c.Y,c.Z,d.X,d.Y,d.Z});
        }
        map.Stitch(); watch.Stop();
        Check(map.Paths.Count>15 && map.Paths.Any(p=>p.Closed) && map.Paths.Any(p=>!p.Closed),"curved multi-hill terrain produces continuous rings and open fog edges");
        Check(!map.BudgetReached,"representative 96x96 terrain stays inside geometry budget");
        var export=map.Paths.Select(path=>{
            var points=new List<P>(); TerrainContours.Smooth(path,points);
            return new {path.Level,path.Closed,path.Length,Points=points.Select(p=>new[]{p.X,p.Y,p.Z}).ToArray()};
        }).ToArray();
        Directory.CreateDirectory(args[0]);
        File.WriteAllText(Path.Combine(args[0],"contours.json"),JsonSerializer.Serialize(new{Paths=export,Triangles=triangles}));
        Console.WriteLine($"{checks} contour checks passed. Synthetic terrain: {triangles.Count} triangles, {map.SegmentCount} segments, {map.Paths.Count} paths, {watch.Elapsed.TotalMilliseconds:F2} ms (desktop .NET, not Unity).");
    }
}

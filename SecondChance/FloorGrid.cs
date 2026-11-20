using System;
using System.Collections.Generic;
using P=SecondChance.TerrainContours.Point;
namespace SecondChance
{
    // Grid map core: the published floor faces of each 12m discovery cell are
    // sampled on a 1m grid. Each sample keeps one height per distinct walkable
    // level (stacked floors = several levels). Analyze then fills holes, links
    // neighbouring samples into walkable patches and drops small patches that
    // stand on other floor (rock tops, props). Pure: no Unity types.
    // Storage is per-cell arrays with integer node ids: the first version keyed
    // dictionaries by coordinate tuples and cost ~4s CPU per build on Abyssal.
    internal sealed class FloorGrid
    {
        public const int Side=12;              // Samples per 12m cell edge (1m step).
        private const int Count=Side*Side;
        public const float LevelGap=2.5f;      // Heights closer than this are one level.
        // Largest rise between 1m neighbours that still joins one patch. Live
        // Abyssal at 1.5m split rough slopes into ~5000 fragments.
        public const float MaxStep=2.5f;
        // Small patches standing on top of another floor (rock tops, props) are
        // dropped. Small patches with nothing below are real floor and stay.
        public const int MinIsland=6;

        private sealed class Cell
        {
            public float[][] Levels;           // Per sample, ascending.
            public float[][] Fill;             // Per sample: filled hole {h}, or null.
            public int[] Base;                 // Per sample: first node id.
            public ulong Hash;                 // Input faces fingerprint.
            public int[] Mark;                 // Hole search visit stamps.
        }
        // Enclosed holes up to this many samples (m²) are filled from their rim.
        public const int MaxHole=300;
        private int markStamp;
        private readonly Dictionary<(int X,int Z),Cell> cells=new Dictionary<(int,int),Cell>();
        private int[] nodeComponent=Array.Empty<int>();
        private bool[] componentKept=Array.Empty<bool>();
        private int[] componentSize=Array.Empty<int>(),componentStacked=Array.Empty<int>();
        private readonly List<float> scratch=new List<float>();
        private static readonly float[] None=Array.Empty<float>();

        public int CellCount=>cells.Count;
        public IEnumerable<(int X,int Z)> CellKeys=>cells.Keys;
        public bool HasCell(int cellX,int cellZ)=>cells.ContainsKey((cellX,cellZ));
        // Diagnostics from the last completed analysis (not cleared mid-analysis).
        public int Components {get;private set;}
        public int DroppedIslands {get;private set;}
        public int FilledHoles {get;private set;}
        public int ResampledCells {get;private set;}

        // Bumped by each analysis that ran; analysis is skipped while no cell
        // changed (steady state: standing still re-analysed ~450 cells per build).
        public int Version {get;private set;}
        private bool changed=true;
        public void Clear()
        {
            changed=true;lastCell=null;
            cells.Clear();nodeComponent=Array.Empty<int>();componentKept=Array.Empty<bool>();
            componentSize=Array.Empty<int>();componentStacked=Array.Empty<int>();
            Components=0;DroppedIslands=0;FilledHoles=0;ResampledCells=0;
        }
        public void RemoveCell(int cellX,int cellZ){if(cells.Remove((cellX,cellZ))){changed=true;lastCell=null;}}
        // True when this cell was already sampled from identical faces.
        public bool Unchanged(int cellX,int cellZ,ulong hash)=>hash!=0 && cells.TryGetValue((cellX,cellZ),out var c) && c.Hash==hash;

        // Replace one cell's samples from its faces (already clipped to the cell).
        public void SetCell(int cellX,int cellZ,IEnumerable<(P A,P B,P C)> faces,ulong hash=0){foreach(int step in SetCellSteps(cellX,cellZ,faces,hash)){}}
        // Staged: yields every 256 faces so a dense cell cannot stall a frame.
        public IEnumerable<int> SetCellSteps(int cellX,int cellZ,IEnumerable<(P A,P B,P C)> faces,ulong hash=0)
        {
            var raw=new List<float>[Count];
            float originX=cellX*Side,originZ=cellZ*Side;
            int work=0;
            foreach(var f in faces)
            {
                if((++work & 255)==0) yield return 0;
                float minX=Math.Min(f.A.X,Math.Min(f.B.X,f.C.X)),maxX=Math.Max(f.A.X,Math.Max(f.B.X,f.C.X));
                float minZ=Math.Min(f.A.Z,Math.Min(f.B.Z,f.C.Z)),maxZ=Math.Max(f.A.Z,Math.Max(f.B.Z,f.C.Z));
                int i0=Math.Max(0,(int)Math.Ceiling(minX-originX-0.5f)),i1=Math.Min(Side-1,(int)Math.Floor(maxX-originX-0.5f));
                int j0=Math.Max(0,(int)Math.Ceiling(minZ-originZ-0.5f)),j1=Math.Min(Side-1,(int)Math.Floor(maxZ-originZ-0.5f));
                for(int i=i0;i<=i1;i++) for(int j=j0;j<=j1;j++)
                    if(SurfaceClipper.HeightAt(f.A,f.B,f.C,originX+i+0.5f,originZ+j+0.5f,out float y))
                        (raw[i*Side+j]??=new List<float>()).Add(y);
            }
            var cell=new Cell{Levels=new float[Count][],Fill=new float[Count][],Base=new int[Count],Hash=hash};
            for(int k=0;k<Count;k++) cell.Levels[k]=Levels(raw[k]);
            cells[(cellX,cellZ)]=cell;ResampledCells++;changed=true;lastCell=null;
        }

        // Sorted ascending; each level is the top of a cluster closer than LevelGap.
        private static float[] Levels(List<float> heights)
        {
            if(heights==null||heights.Count==0) return None;
            heights.Sort();
            var result=new List<float>();float top=heights[0];
            for(int i=1;i<heights.Count;i++)
            {
                if(heights[i]-top<LevelGap) top=heights[i];
                else {result.Add(top);top=heights[i];}
            }
            result.Add(top);return result.ToArray();
        }

        private bool Locate(int x,int z,out Cell cell,out int k)
        {
            int cx=x>=0?x/Side:-((-x-1)/Side)-1,cz=z>=0?z/Side:-((-z-1)/Side)-1;
            k=(x-cx*Side)*Side+(z-cz*Side);
            // Most lookups are neighbours in the same cell: skip the dictionary.
            if(lastCell!=null && cx==lastX && cz==lastZ){cell=lastCell;return true;}
            if(!cells.TryGetValue((cx,cz),out cell)) return false;
            lastCell=cell;lastX=cx;lastZ=cz;return true;
        }
        private Cell lastCell;private int lastX,lastZ;
        // Levels at a global 1m sample, including a filled hole.
        public float[] LevelsAt(int x,int z)
        {
            if(!Locate(x,z,out var cell,out int k)) return None;
            return cell.Levels[k].Length==0 && cell.Fill[k]!=null?cell.Fill[k]:cell.Levels[k];
        }
        public bool IsFilled(int x,int z)=>Locate(x,z,out var cell,out int k) && cell.Levels[k].Length==0 && cell.Fill[k]!=null;
        // Patch id at a level, or -1.
        public int ComponentAt(int x,int z,int level)
        {
            if(!Locate(x,z,out var cell,out int k) || level<0 || level>=LevelsAt(x,z).Length) return -1;
            int node=cell.Base[k]+level;
            return node<nodeComponent.Length?nodeComponent[node]:-1;
        }
        public bool Kept(int x,int z,int level){int c=ComponentAt(x,z,level);return c>=0 && c<componentKept.Length && componentKept[c];}
        // Diagnostics for one sample level: patch size, stacked samples, kept.
        public (int Size,int Stacked,bool Kept) PatchInfo(int x,int z,int level)
        {int c=ComponentAt(x,z,level);return c<0||c>=componentSize.Length?(0,0,false):(componentSize[c],componentStacked[c],componentKept[c]);}

        public void Analyze(){foreach(int step in AnalyzeSteps()){}}
        private static float[] Sample(Cell c,int k)=>c.Levels[k].Length==0&&c.Fill[k]!=null?c.Fill[k]:c.Levels[k];
        private static int FindRoot(int[] parent,int n){while(parent[n]!=n){parent[n]=parent[parent[n]];n=parent[n];}return n;}
        // Union every pair of levels within one step between two adjacent samples.
        private static void Join(Cell cell,int k,float[] own,Cell other,int ok,int[] parent)
        {
            var levels=Sample(other,ok);
            for(int a=0;a<own.Length;a++)
                for(int b=0;b<levels.Length;b++)
                    if(Math.Abs(levels[b]-own[a])<=MaxStep)
                    {int ra=FindRoot(parent,cell.Base[k]+a),rb=FindRoot(parent,other.Base[ok]+b);if(ra!=rb)parent[ra]=rb;}
        }
        // Staged for the map build: yields every few thousand samples.
        public IEnumerable<int> AnalyzeSteps()
        {
            if(!changed) yield break; // Cleared at the end: an abandoned run re-runs.
            int work=0;
            var keys=new List<(int X,int Z)>(cells.Keys);
            // 1) Holes: an empty sample with at least 2 of its 4 neighbours on one
            // level (within MaxStep) is filled. Two passes close gaps up to 2m
            // wide and round concave corners; convex edges never grow.
            foreach(var key in keys) Array.Clear(cells[key].Fill,0,Count);
            var pass=new List<(Cell Cell,int K,float H)>();
            int filledCount=0;
            for(int round=0;round<2;round++)
            {
                pass.Clear();
                foreach(var key in keys)
                {
                    var cell=cells[key];
                    for(int k=0;k<Count;k++)
                    {
                        if((++work & 4095)==0) yield return 0;
                        if(cell.Levels[k].Length!=0 || cell.Fill[k]!=null) continue;
                        int x=key.X*Side+k/Side,z=key.Z*Side+k%Side;
                        scratch.Clear();
                        foreach(var (dx,dz) in Neighbours)foreach(float v in LevelsAt(x+dx,z+dz))scratch.Add(v);
                        if(scratch.Count<2) continue;
                        int best=0;float bestSum=0;
                        foreach(float candidate in scratch)
                        {
                            int count=0;float sum=0;
                            foreach(var (dx,dz) in Neighbours)
                                foreach(float v in LevelsAt(x+dx,z+dz))
                                    if(Math.Abs(v-candidate)<=MaxStep){count++;sum+=v;break;}
                            if(count>best){best=count;bestSum=sum;}
                        }
                        // Three sides (v0.7.55): two let every diagonal staircase
                        // edge grow 2m into empty space. Enclosed holes of any
                        // shape are filled by step 4 instead.
                        if(best>=3) pass.Add((cell,k,bestSum/best));
                    }
                }
                foreach(var fill in pass) fill.Cell.Fill[fill.K]=new[]{fill.H};
                filledCount+=pass.Count;
            }
            // 2) Node ids, then union neighbouring levels within MaxStep.
            int nodes=0;
            foreach(var key in keys)
            {
                var cell=cells[key];
                for(int k=0;k<Count;k++){cell.Base[k]=nodes;nodes+=(cell.Levels[k].Length==0&&cell.Fill[k]!=null?1:cell.Levels[k].Length);}
            }
            var parent=new int[nodes];for(int i=0;i<nodes;i++)parent[i]=i;
            foreach(var key in keys)
            {
                var cell=cells[key];
                // Neighbour cells across the +x and +z edges, looked up once per cell.
                cells.TryGetValue((key.X+1,key.Z),out var eastCell);cells.TryGetValue((key.X,key.Z+1),out var northCell);
                for(int k=0;k<Count;k++)
                {
                    if((++work & 2047)==0) yield return 0;
                    var own=Sample(cell,k);
                    if(own.Length==0) continue;
                    int i=k/Side,j=k%Side;
                    // +x neighbour: same cell unless on the last column.
                    if(i+1<Side) Join(cell,k,own,cell,k+Side,parent);
                    else if(eastCell!=null) Join(cell,k,own,eastCell,j,parent);
                    if(j+1<Side) Join(cell,k,own,cell,k+1,parent);
                    else if(northCell!=null) Join(cell,k,own,northCell,i*Side,parent);
                }
            }
            // 3) Patch ids, sizes and the island rule.
            var component=new int[nodes];var rootId=new int[nodes];for(int i=0;i<nodes;i++)rootId[i]=-1;
            var size=new List<int>();var stacked=new List<int>();
            foreach(var key in keys)
            {
                var cell=cells[key];
                for(int k=0;k<Count;k++)
                {
                    if((++work & 4095)==0) yield return 0;
                    int levels=cell.Levels[k].Length==0&&cell.Fill[k]!=null?1:cell.Levels[k].Length;
                    for(int l=0;l<levels;l++)
                    {
                        int root=FindRoot(parent,cell.Base[k]+l);
                        if(rootId[root]<0){rootId[root]=size.Count;size.Add(0);stacked.Add(0);}
                        int id=rootId[root];component[cell.Base[k]+l]=id;size[id]++;
                        if(levels>1) stacked[id]++;
                    }
                }
            }
            var kept=new bool[size.Count];int components=0,dropped=0;
            for(int c=0;c<size.Count;c++)
            {
                // Drop only small patches that mostly stand on other floor.
                kept[c]=size[c]>=MinIsland || stacked[c]*2<=size[c];
                if(kept[c])components++; else dropped++;
            }
            // 4) Enclosed holes (v0.7.51, "make the ground seamless"): an empty
            // region fully surrounded by known samples, mostly rimmed by one kept
            // patch, joins that patch. Heights grow inward from the rim, so a
            // hole in a slope is filled with the slope, not a flat plug.
            var extra=new List<int>();
            int stamp=++markStamp;
            var region=new List<(Cell C,int K,int X,int Z)>();var stack=new Stack<(Cell C,int K,int X,int Z)>();
            var votes=new Dictionary<int,int>();var heights=new Dictionary<(int,int),float>();
            int CompOf(Cell c,int k,int level)=>component[c.Base[k]+level];
            foreach(var key in keys)
            {
                var cell=cells[key];
                if(cell.Mark==null) cell.Mark=new int[Count];
                for(int k=0;k<Count;k++)
                {
                    if((++work & 2047)==0) yield return 0;
                    if(cell.Levels[k].Length!=0 || cell.Fill[k]!=null || cell.Mark[k]==stamp) continue;
                    region.Clear();votes.Clear();stack.Clear();
                    bool open=false;int rim=0;
                    cell.Mark[k]=stamp;stack.Push((cell,k,key.X*Side+k/Side,key.Z*Side+k%Side));
                    while(stack.Count>0)
                    {
                        // Large open empty areas are walked too: stay staged
                        // (live v0.7.51: a 216ms slice from one unbroken walk).
                        if((++work & 1023)==0) yield return 0;
                        var s=stack.Pop();region.Add(s);
                        if(region.Count>MaxHole*4){open=true;continue;} // Keep marking, stop counting.
                        foreach(var (dx,dz) in Neighbours)
                        {
                            if(!Locate(s.X+dx,s.Z+dz,out var other,out int ok)){open=true;continue;}
                            if(other.Mark==null) other.Mark=new int[Count];
                            if(other.Levels[ok].Length==0 && other.Fill[ok]==null)
                            {
                                if(other.Mark[ok]!=stamp){other.Mark[ok]=stamp;stack.Push((other,ok,s.X+dx,s.Z+dz));}
                                continue;
                            }
                            rim++;
                            int n=other.Levels[ok].Length==0?1:other.Levels[ok].Length;
                            for(int l=0;l<n;l++){int c=CompOf(other,ok,l);votes.TryGetValue(c,out int v);votes[c]=v+1;}
                        }
                    }
                    if(open || region.Count>MaxHole || rim==0) continue;
                    int best=-1,bestVotes=0;
                    foreach(var pair in votes) if(pair.Value>bestVotes && kept[pair.Key]){best=pair.Key;bestVotes=pair.Value;}
                    if(best<0 || bestVotes*10<rim*7) continue;
                    // Grow heights inward from the rim levels that belong to `best`.
                    heights.Clear();
                    float RimLevel(int x,int z)
                    {
                        if(heights.TryGetValue((x,z),out float h)) return h;
                        if(!Locate(x,z,out var c,out int kk)) return float.NaN;
                        var lv=c.Levels[kk].Length==0&&c.Fill[kk]!=null?c.Fill[kk]:c.Levels[kk];
                        for(int l=0;l<lv.Length;l++) if(CompOf(c,kk,l)==best) return lv[l];
                        return float.NaN;
                    }
                    for(int remaining=region.Count,guard=0;remaining>0 && guard<region.Count;guard++)
                    {
                        var round=new List<((int,int) At,float H)>();
                        yield return 0;
                        foreach(var s in region)
                        {
                            if(heights.ContainsKey((s.X,s.Z))) continue;
                            float sum=0;int count=0;
                            foreach(var (dx,dz) in Neighbours){float h=RimLevel(s.X+dx,s.Z+dz);if(!float.IsNaN(h)){sum+=h;count++;}}
                            if(count>0) round.Add(((s.X,s.Z),sum/count));
                        }
                        if(round.Count==0) break;
                        foreach(var r in round) heights[r.At]=r.H;
                        remaining-=round.Count;
                    }
                    // Relax (Gauss-Seidel): each sample becomes the mean of its
                    // neighbours, so slopes interpolate smoothly across the hole.
                    for(int iteration=0,iterations=Math.Min(60,12+region.Count/4);iteration<iterations;iteration++)
                    {
                        if((++work & 63)==0) yield return 0;
                        foreach(var s in region)
                        {
                            if(!heights.ContainsKey((s.X,s.Z))) continue;
                            float sum=0;int count=0;
                            foreach(var (dx,dz) in Neighbours){float h=RimLevel(s.X+dx,s.Z+dz);if(!float.IsNaN(h)){sum+=h;count++;}}
                            if(count>0) heights[(s.X,s.Z)]=sum/count;
                        }
                    }
                    foreach(var s in region)
                    {
                        if(!heights.TryGetValue((s.X,s.Z),out float h)) continue;
                        s.C.Fill[s.K]=new[]{h};s.C.Base[s.K]=nodes+extra.Count;extra.Add(best);size[best]++;filledCount++;
                    }
                }
            }
            if(extra.Count>0)
            {
                var grown=new int[nodes+extra.Count];Array.Copy(component,grown,nodes);
                for(int i=0;i<extra.Count;i++) grown[nodes+i]=extra[i];
                component=grown;
            }
            nodeComponent=component;componentKept=kept;componentSize=size.ToArray();componentStacked=stacked.ToArray();
            Components=components;DroppedIslands=dropped;FilledHoles=filledCount;Version++;changed=false;
        }

        // One smooth 1m quad (two triangles) per kept sample level in this cell.
        // Each corner averages the heights of the samples around it that belong
        // to the same patch, so neighbouring quads meet without steps or gaps.
        // Samples hidden as roof by CellFaces; the caller resets it per build.
        public int HiddenRoofSamples;
        // roofAbove: a level higher than this (world Y) is not drawn where a kept
        // floor lies under it in the same sample. Live (Abyssal): a cave roof
        // 60-86m up covered the floor 28m below the survivor in dark grey.
        public void CellFaces(int cellX,int cellZ,List<(P A,P B,P C)> output,float roofAbove=float.PositiveInfinity)
        {
            output.Clear();
            if(!cells.ContainsKey((cellX,cellZ))) return;
            for(int i=0;i<Side;i++) for(int j=0;j<Side;j++)
            {
                int x=cellX*Side+i,z=cellZ*Side+j;
                var levels=LevelsAt(x,z);
                for(int l=0;l<levels.Length;l++)
                {
                    if(!Kept(x,z,l)) continue;
                    if(levels[l]>roofAbove && FloorBelow(x,z,levels,l)) {HiddenRoofSamples++;continue;}
                    int c=ComponentAt(x,z,l);
                    P a=new P(x,Corner(x,z,c,levels[l]),z),b=new P(x+1,Corner(x+1,z,c,levels[l]),z);
                    P d=new P(x,Corner(x,z+1,c,levels[l]),z+1),e=new P(x+1,Corner(x+1,z+1,c,levels[l]),z+1);
                    // Diagonal edges (v0.7.55): where the patch ends on exactly two
                    // adjacent sides, drop the outer corner so a 1m staircase fills
                    // as a straight diagonal, matching the smoothed outline.
                    // Cliff lips (v0.7.56): a side also ends where the neighbour
                    // only has floor well below us. The cut-off half is then
                    // drawn at that lower floor, so the drop shows no gap.
                    float own=levels[l];
                    float low=float.NegativeInfinity;int lowComp=-1;
                    bool east=Ends(x+1,z,own,roofAbove,ref low,ref lowComp),west=Ends(x-1,z,own,roofAbove,ref low,ref lowComp);
                    bool north=Ends(x,z+1,own,roofAbove,ref low,ref lowComp),south=Ends(x,z-1,own,roofAbove,ref low,ref lowComp);
                    int cut=east&&north&&!west&&!south?1:east&&south&&!west&&!north?2:west&&north&&!east&&!south?3:west&&south&&!east&&!north?4:0;
                    if(cut==1) output.Add((a,d,b));
                    else if(cut==2) output.Add((a,d,e));
                    else if(cut==3) output.Add((a,e,b));
                    else if(cut==4) output.Add((b,d,e));
                    else {output.Add((a,e,b));output.Add((a,d,e));}
                    if(cut!=0 && lowComp>=0)
                    {
                        P la=new P(x,Corner(x,z,lowComp,low),z),lb=new P(x+1,Corner(x+1,z,lowComp,low),z);
                        P ld=new P(x,Corner(x,z+1,lowComp,low),z+1),le=new P(x+1,Corner(x+1,z+1,lowComp,low),z+1);
                        output.Add(cut==1?(lb,ld,le):cut==2?(la,le,lb):cut==3?(la,ld,le):(la,ld,lb));
                        CliffFills++;
                    }
                }
            }
        }
        // Corner (cx,cz) touches samples (cx-1..cx, cz-1..cz). A ramp can join two
        // stacked floors into one patch, so from each neighbour take the level of
        // this patch nearest our own height (live: a switchback ledge was drawn
        // at the floor 30m below because the first match was used).
        // Stage shape (v0.7.51): edges where a drawn patch ends — cliff lips,
        // wall feet, drops to another level. Unknown (unloaded) neighbours and
        // small patches (< minPatch samples) give no outline. Collinear 1m edges
        // merge into runs while their height stays on a straight line.
        public void Outline(List<(P A,P B)> output,float roofAbove=float.PositiveInfinity,int minPatch=24){foreach(int step in OutlineSteps(output,roofAbove,minPatch)){}}
        public IEnumerable<int> OutlineSteps(List<(P A,P B)> output,float roofAbove=float.PositiveInfinity,int minPatch=24)
        {
            output.Clear();
            var open=new List<(int Comp,P A,P B)>();var next=new List<(int Comp,P A,P B)>();
            foreach(var key in new List<(int X,int Z)>(cells.Keys))
            {
                yield return 0;
                for(int side=0;side<4;side++)
                    for(int u=0;u<Side;u++)
                    {
                        open.Clear();
                        for(int v=0;v<Side;v++)
                        {
                            next.Clear();
                            int x=side<2?key.X*Side+u:key.X*Side+v,z=side<2?key.Z*Side+v:key.Z*Side+u;
                            var levels=LevelsAt(x,z);
                            for(int l=0;l<levels.Length;l++)
                            {
                                if(!Drawn(x,z,levels,l,roofAbove)) continue;
                                int c=ComponentAt(x,z,l);
                                if(componentSize[c]<minPatch) continue;
                                int nx=x+(side==0?1:side==1?-1:0),nz=z+(side==2?1:side==3?-1:0);
                                if(!Locate(nx,nz,out _,out _) || Joined(nx,nz,c,levels[l],roofAbove)) continue;
                                // Corners of this side, ordered along the run direction.
                                int ax=side==0?x+1:x,az=side==2?z+1:z;
                                int bx=side<2?ax:ax+1,bz=side<2?az+1:az;
                                P a=new P(ax,Corner(ax,az,c,levels[l]),az),b=new P(bx,Corner(bx,bz,c,levels[l]),bz);
                                int found=-1;
                                for(int r=0;r<open.Count;r++)
                                    if(open[r].Comp==c && open[r].B.X==a.X && open[r].B.Z==a.Z && Math.Abs(open[r].B.Y-a.Y)<0.5f){found=r;break;}
                                if(found>=0)
                                {
                                    var run=open[found];open.RemoveAt(found);
                                    // Extend while the old end stays on the straight line A..b.
                                    float t=(float)Math.Sqrt((run.B.X-run.A.X)*(run.B.X-run.A.X)+(run.B.Z-run.A.Z)*(run.B.Z-run.A.Z));
                                    float y=run.A.Y+(b.Y-run.A.Y)*t/(t+1f);
                                    if(Math.Abs(y-run.B.Y)<0.25f){next.Add((c,run.A,b));continue;}
                                    output.Add((run.A,run.B));
                                }
                                next.Add((c,a,b));
                            }
                            foreach(var run in open) output.Add((run.A,run.B));
                            open.Clear();open.AddRange(next);
                        }
                        foreach(var run in open) output.Add((run.A,run.B));
                    }
            }
        }

        // Joins outline runs into polylines (shared corner, similar height),
        // drops short ones (speckle around small bumps) and cuts each corner by
        // up to half a metre, so 1m staircases on diagonal edges become straight
        // diagonals while long straight edges keep their shape.
        public static void Chain(List<(P A,P B)> segments,List<List<P>> output,float minLength)
        {
            output.Clear();
            var ends=new Dictionary<(int,int),List<int>>();
            (int,int) At(P p)=>((int)Math.Round(p.X),(int)Math.Round(p.Z));
            for(int i=0;i<segments.Count;i++)
                foreach(var p in new[]{segments[i].A,segments[i].B})
                {if(!ends.TryGetValue(At(p),out var list))ends[At(p)]=list=new List<int>(2);list.Add(i);}
            var used=new bool[segments.Count];
            int Next(P end)
            {
                if(!ends.TryGetValue(At(end),out var list)) return -1;
                foreach(int i in list) if(!used[i] && (Math.Abs(segments[i].A.Y-end.Y)<1.5f && At(segments[i].A).Equals(At(end)) || Math.Abs(segments[i].B.Y-end.Y)<1.5f && At(segments[i].B).Equals(At(end)))) return i;
                return -1;
            }
            P Other(int i,P end)=>At(segments[i].A).Equals(At(end)) && Math.Abs(segments[i].A.Y-end.Y)<1.5f?segments[i].B:segments[i].A;
            for(int s=0;s<segments.Count;s++)
            {
                if(used[s]) continue;
                used[s]=true;
                var forward=new List<P>{segments[s].A,segments[s].B};
                for(int i=Next(forward[forward.Count-1]);i>=0;i=Next(forward[forward.Count-1])){used[i]=true;forward.Add(Other(i,forward[forward.Count-1]));}
                var backward=new List<P>();P head=segments[s].A;
                for(int i=Next(head);i>=0;i=Next(head)){used[i]=true;head=Other(i,head);backward.Add(head);}
                backward.Reverse();backward.AddRange(forward);
                float length=0;for(int i=1;i<backward.Count;i++)length+=Distance(backward[i-1],backward[i]);
                if(length<minLength) continue;
                bool closed=backward.Count>3 && At(backward[0]).Equals(At(backward[backward.Count-1]));
                output.Add(Smooth(backward,closed));
            }
        }
        private static float Distance(P a,P b)=>(float)Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Z-b.Z)*(a.Z-b.Z));
        private static P Toward(P from,P to,float d){float l=Distance(from,to);if(l<1e-6f)return from;float t=d/l;return new P(from.X+(to.X-from.X)*t,from.Y+(to.Y-from.Y)*t,from.Z+(to.Z-from.Z)*t);}
        private static List<P> Smooth(List<P> line,bool closed)
        {
            int n=closed?line.Count-1:line.Count;
            var result=new List<P>(n*2+1);
            for(int i=0;i<n;i++)
            {
                bool end=!closed && (i==0||i==n-1);
                if(end){result.Add(line[i]);continue;}
                P prev=line[(i-1+n)%n],cur=line[i],next=line[(i+1)%n];
                result.Add(Toward(cur,prev,Math.Min(0.5f,Distance(cur,prev)*0.5f)));
                result.Add(Toward(cur,next,Math.Min(0.5f,Distance(cur,next)*0.5f)));
            }
            if(closed && result.Count>0) result.Add(result[0]);
            return result;
        }
        // The floor ends toward (x,z): known ground with no drawn level at or
        // above one step below us. A floor there at our height or higher (a
        // wall foot) keeps the square whole. The highest lower floor seen is
        // returned in low/lowComp so the caller can fill the cut at the drop.
        public int CliffFills;
        private bool Ends(int x,int z,float own,float roofAbove,ref float low,ref int lowComp)
        {
            if(!Locate(x,z,out _,out _)) return false;
            var levels=LevelsAt(x,z);
            float best=float.NegativeInfinity;int bestComp=-1;
            for(int l=0;l<levels.Length;l++)
            {
                if(!Drawn(x,z,levels,l,roofAbove)) continue;
                if(levels[l]>=own-MaxStep) return false;
                if(levels[l]>best){best=levels[l];bestComp=ComponentAt(x,z,l);}
            }
            if(bestComp>=0 && best>low){low=best;lowComp=bestComp;}
            return true;
        }
        private bool Drawn(int x,int z,float[] levels,int l,float roofAbove)=>Kept(x,z,l) && !(levels[l]>roofAbove && FloorBelow(x,z,levels,l));
        // A neighbour continues patch c (within one step of `own`) and is drawn.
        private bool Joined(int x,int z,int c,float own,float roofAbove)
        {
            var levels=LevelsAt(x,z);
            for(int l=0;l<levels.Length;l++)
                if(ComponentAt(x,z,l)==c && Math.Abs(levels[l]-own)<=MaxStep && Drawn(x,z,levels,l,roofAbove)) return true;
            return false;
        }
        private bool FloorBelow(int x,int z,float[] levels,int l)
        {
            for(int k=0;k<levels.Length;k++) if(levels[k]<levels[l] && Kept(x,z,k)) return true;
            return false;
        }
        private float Corner(int cx,int cz,int c,float own)
        {
            float sum=0;int n=0;
            for(int dx=-1;dx<=0;dx++) for(int dz=-1;dz<=0;dz++)
            {
                var levels=LevelsAt(cx+dx,cz+dz);
                float best=float.NaN,distance=MaxStep;
                for(int l=0;l<levels.Length;l++)
                    if(ComponentAt(cx+dx,cz+dz,l)==c && Math.Abs(levels[l]-own)<=distance){distance=Math.Abs(levels[l]-own);best=levels[l];}
                if(!float.IsNaN(best)){sum+=best;n++;}
            }
            return n==0?own:sum/n;
        }
        private static readonly (int,int)[] Neighbours={(1,0),(-1,0),(0,1),(0,-1)};
        private static readonly (int,int)[] Forward={(1,0),(0,1)};
    }
}

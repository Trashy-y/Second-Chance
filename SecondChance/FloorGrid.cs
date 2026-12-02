using System;
using System.Collections.Generic;
using P=SecondChance.TerrainContours.Point;
namespace SecondChance
{
    // A read-only view of one sample's levels inside a cell's flat heights array.
    internal readonly struct FloorLevels
    {
        private readonly float[] data;private readonly int start;
        public readonly int Length;
        public FloorLevels(float[] data,int start,int length){this.data=data;this.start=start;Length=length;}
        public float this[int i]=>i>=0&&i<Length?data[start+i]:throw new IndexOutOfRangeException();
        public float[] ToArray(){var a=new float[Length];if(Length>0)Array.Copy(data,start,a,0,Length);return a;}
        public Enumerator GetEnumerator()=>new Enumerator(this);
        public struct Enumerator
        {
            private readonly FloorLevels levels;private int i;
            public Enumerator(FloorLevels levels){this.levels=levels;i=-1;}
            public bool MoveNext()=>++i<levels.Length;
            public float Current=>levels[i];
        }
    }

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

        // Flat storage (v0.7.81): one heights array per cell instead of one small
        // array per sample. ~180k tiny arrays made every Mono GC mark slow
        // (live v0.7.78: a 17ms GC pause in one build slice).
        private sealed class Cell
        {
            public float[] Heights;            // All samples' levels, ascending per sample.
            public int[] Start;                // Per sample: first index in Heights; [Count] = end.
            public float[] Fill;               // Per sample: filled hole height, or NaN.
            public int[] Base;                 // Per sample: first node id.
            public ulong Hash;                 // Input faces fingerprint.
            public int[] Mark;                 // Hole search visit stamps.
            public int Own(int k)=>Start[k+1]-Start[k];
            public bool HasFill(int k)=>!float.IsNaN(Fill[k]);
            public FloorLevels Sample(int k){int n=Start[k+1]-Start[k];return n==0&&!float.IsNaN(Fill[k])?new FloorLevels(Fill,k,1):new FloorLevels(Heights,Start[k],n);}
            public void ClearFill(){for(int k=0;k<Fill.Length;k++)Fill[k]=float.NaN;}
        }
        // Enclosed holes up to this many samples (m²) are filled from their rim.
        public const int MaxHole=300;
        private int markStamp;
        private readonly Dictionary<(int X,int Z),Cell> cells=new Dictionary<(int,int),Cell>();
        private int[] nodeComponent=Array.Empty<int>();
        private bool[] componentKept=Array.Empty<bool>();
        private int[] componentSize=Array.Empty<int>(),componentStacked=Array.Empty<int>();
        private readonly List<float> scratch=new List<float>();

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
            changed=true;lastCell=null;outlineCache.Clear();signatures.Clear();
            cells.Clear();nodeComponent=Array.Empty<int>();componentKept=Array.Empty<bool>();
            componentSize=Array.Empty<int>();componentStacked=Array.Empty<int>();
            nodeSheet=Array.Empty<int>();sheetSize=Array.Empty<int>();sheetComponent=Array.Empty<int>();Sheets=0;
            Components=0;DroppedIslands=0;FilledHoles=0;ResampledCells=0;
        }
        public void RemoveCell(int cellX,int cellZ){if(cells.Remove((cellX,cellZ))){changed=true;lastCell=null;}}
        // True when this cell was already sampled from identical faces.
        public bool Unchanged(int cellX,int cellZ,ulong hash)=>hash!=0 && cells.TryGetValue((cellX,cellZ),out var c) && c.Hash==hash;

        // Bump whenever SetCellSteps samples differently (spacing, LevelGap,
        // AppendLevels): saved map caches of an older format are then ignored.
        public const int SampleFormat=1;
        public int ImportedCells {get;private set;}
        // A cell's samples for the disk cache. The arrays are never changed
        // after sampling (analysis writes Fill/Base/Mark only), so they are shared.
        public bool TryGetSamples(int cellX,int cellZ,out ulong hash,out float[] heights,out int[] start)
        {
            if(cells.TryGetValue((cellX,cellZ),out var c)){hash=c.Hash;heights=c.Heights;start=c.Start;return true;}
            hash=0;heights=null;start=null;return false;
        }
        // Restore a cell sampled earlier (same hash = same faces) without resampling.
        public void ImportCell(int cellX,int cellZ,float[] heights,int[] start,ulong hash)
        {
            if(heights==null||start==null||start.Length!=Count+1||start[Count]!=heights.Length) throw new ArgumentException("bad cell samples");
            var cell=new Cell{Heights=heights,Start=start,Fill=new float[Count],Base=new int[Count],Hash=hash};
            cell.ClearFill();
            cells[(cellX,cellZ)]=cell;ImportedCells++;changed=true;lastCell=null;
        }

        // Replace one cell's samples from its faces (already clipped to the cell).
        public void SetCell(int cellX,int cellZ,IEnumerable<(P A,P B,P C)> faces,ulong hash=0){foreach(int step in SetCellSteps(cellX,cellZ,faces,hash)){}}
        // Staged: yields every 256 faces so a dense cell cannot stall a frame.
        public IEnumerable<int> SetCellSteps(int cellX,int cellZ,IEnumerable<(P A,P B,P C)> faces,ulong hash=0)
        {
            // Reused sample lists (v0.7.82): a teleport resamples ~1200 cells, and
            // fresh per-sample lists were ~170k short-lived objects (a 12.6ms GC
            // in the live expanded-view teleport). Builds sample one cell at a time.
            var raw=rawBuf;
            for(int k=0;k<Count;k++) raw[k]?.Clear();
            float originX=cellX*Side,originZ=cellZ*Side;
            int work=0;
            foreach(var f in faces)
            {
                float minX=Math.Min(f.A.X,Math.Min(f.B.X,f.C.X)),maxX=Math.Max(f.A.X,Math.Max(f.B.X,f.C.X));
                float minZ=Math.Min(f.A.Z,Math.Min(f.B.Z,f.C.Z)),maxZ=Math.Max(f.A.Z,Math.Max(f.B.Z,f.C.Z));
                int i0=Math.Max(0,(int)Math.Ceiling(minX-originX-0.5f)),i1=Math.Min(Side-1,(int)Math.Floor(maxX-originX-0.5f));
                int j0=Math.Max(0,(int)Math.Ceiling(minZ-originZ-0.5f)),j1=Math.Min(Side-1,(int)Math.Floor(maxZ-originZ-0.5f));
                // Yield by sampled points, not faces (live v0.7.66: a 54ms slice;
                // one big face can cover all 144 samples of the cell).
                work+=4+Math.Max(0,i1-i0+1)*Math.Max(0,j1-j0+1);
                if(work>=1024){work=0;yield return 0;}
                for(int i=i0;i<=i1;i++) for(int j=j0;j<=j1;j++)
                    if(SurfaceClipper.HeightAt(f.A,f.B,f.C,originX+i+0.5f,originZ+j+0.5f,out float y))
                        (raw[i*Side+j]??=new List<float>()).Add(y);
            }
            var flat=flatBuf;flat.Clear();var start=new int[Count+1];
            for(int k=0;k<Count;k++){start[k]=flat.Count;AppendLevels(raw[k],flat);}
            start[Count]=flat.Count;
            var cell=new Cell{Heights=flat.ToArray(),Start=start,Fill=new float[Count],Base=new int[Count],Hash=hash};
            cell.ClearFill();
            cells[(cellX,cellZ)]=cell;ResampledCells++;changed=true;lastCell=null;
        }

        private readonly List<float>[] rawBuf=new List<float>[Count];
        private readonly List<float> flatBuf=new List<float>();
        // Sorted ascending; each level is the top of a cluster closer than LevelGap.
        private static void AppendLevels(List<float> heights,List<float> result)
        {
            if(heights==null||heights.Count==0) return;
            heights.Sort();
            float top=heights[0];
            for(int i=1;i<heights.Count;i++)
            {
                if(heights[i]-top<LevelGap) top=heights[i];
                else {result.Add(top);top=heights[i];}
            }
            result.Add(top);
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
        public FloorLevels LevelsAt(int x,int z)
        {
            if(!Locate(x,z,out var cell,out int k)) return default;
            return cell.Sample(k);
        }
        public bool IsFilled(int x,int z)=>Locate(x,z,out var cell,out int k) && cell.Own(k)==0 && cell.HasFill(k);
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
        private static int FindRoot(int[] parent,int n){while(parent[n]!=n){parent[n]=parent[parent[n]];n=parent[n];}return n;}
        // Union every pair of levels within one step between two adjacent samples.
        private static void Join(Cell cell,int k,FloorLevels own,Cell other,int ok,int[] parent,int[] sheetParent)
        {
            var levels=other.Sample(ok);
            for(int a=0;a<own.Length;a++)
                for(int b=0;b<levels.Length;b++)
                {
                    float d=Math.Abs(levels[b]-own[a]);
                    if(d>MaxStep) continue;
                    int ra=FindRoot(parent,cell.Base[k]+a),rb=FindRoot(parent,other.Base[ok]+b);if(ra!=rb)parent[ra]=rb;
                    if(d<=SheetStep){ra=FindRoot(sheetParent,cell.Base[k]+a);rb=FindRoot(sheetParent,other.Base[ok]+b);if(ra!=rb)sheetParent[ra]=rb;}
                }
        }
        // Drawing splits patches into sheets (v0.7.69): neighbours within
        // SheetStep. Live Abyssal: a cliff wall chained a lip and the floor
        // 30m below into one patch, so its blurred field was solid and the lip
        // ended in whole 1m squares (the south stair steps). Fragments (small
        // sheets of a larger patch, e.g. wall samples) are not drawn.
        public const float SheetStep=1.6f;
        public const int MinSheet=12;
        private int[] nodeSheet=Array.Empty<int>(),sheetSize=Array.Empty<int>(),sheetComponent=Array.Empty<int>();
        public int SheetAt(int x,int z,int level)
        {
            if(!Locate(x,z,out var cell,out int k) || level<0 || level>=LevelsAt(x,z).Length) return -1;
            int node=cell.Base[k]+level;
            return node<nodeSheet.Length?nodeSheet[node]:-1;
        }
        private bool Fragment(int sheet)
        {
            if(sheet<0 || sheet>=sheetSize.Length) return true;
            int c=sheetComponent[sheet];
            return sheetSize[sheet]<MinSheet && sheetSize[sheet]<componentSize[c];
        }
        public int Sheets {get;private set;}
        // Staged for the map build: yields every few thousand samples.
        public readonly double[] PhaseMs=new double[4];
        private int[] parentBuf=Array.Empty<int>(),sheetParentBuf=Array.Empty<int>(),rootIdBuf=Array.Empty<int>(),sheetRootBuf=Array.Empty<int>();
        private readonly int[][] componentBuf={Array.Empty<int>(),Array.Empty<int>()},sheetBuf={Array.Empty<int>(),Array.Empty<int>()};
        private int bufferSlot;
        // Grow with 25% headroom so a walk that adds a few cells does not reallocate.
        private static void Reserve(ref int[] buffer,int n){if(buffer.Length<n) buffer=new int[n+n/4];}
        private static void Grow(ref int[] buffer,int keep,int n){if(buffer.Length>=n) return;var g=new int[n+n/4];Array.Copy(buffer,g,keep);buffer=g;}
        public IEnumerable<int> AnalyzeSteps()
        {
            if(!changed) yield break; // Cleared at the end: an abandoned run re-runs.
            int work=0;
            var keys=new List<(int X,int Z)>(cells.Keys);
            // Per-step wall time (includes time between yields in game; exact in tests).
            var phase=System.Diagnostics.Stopwatch.StartNew();
            void Lap(int p){PhaseMs[p]=phase.ElapsedTicks*1000.0/System.Diagnostics.Stopwatch.Frequency;phase.Restart();}
            // 1) Holes: an empty sample with at least 2 of its 4 neighbours on one
            // level (within MaxStep) is filled. Two passes close gaps up to 2m
            // wide and round concave corners; convex edges never grow.
            foreach(var key in keys) cells[key].ClearFill();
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
                        if(cell.Own(k)!=0 || cell.HasFill(k)) continue;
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
                foreach(var fill in pass) fill.Cell.Fill[fill.K]=fill.H;
                filledCount+=pass.Count;
            }
            Lap(0);
            // 2) Node ids, then union neighbouring levels within MaxStep.
            int nodes=0;
            foreach(var key in keys)
            {
                var cell=cells[key];
                for(int k=0;k<Count;k++){cell.Base[k]=nodes;nodes+=cell.Sample(k).Length;}
            }
            // Node-sized arrays are reused across runs (v0.7.75): ~6 fresh
            // 300k-entry arrays per run were the suspected GC spike in the
            // 24ms analyse slice. Published arrays alternate between two slots,
            // so the copy readers hold is never the one being written.
            int slot=bufferSlot;
            Reserve(ref parentBuf,nodes);Reserve(ref sheetParentBuf,nodes);
            Reserve(ref componentBuf[slot],nodes);Reserve(ref sheetBuf[slot],nodes);
            var parent=parentBuf;var sheetParent=sheetParentBuf;
            for(int i=0;i<nodes;i++){parent[i]=i;sheetParent[i]=i;if((i&65535)==65535) yield return 0;}
            foreach(var key in keys)
            {
                var cell=cells[key];
                // Neighbour cells across the +x and +z edges, looked up once per cell.
                cells.TryGetValue((key.X+1,key.Z),out var eastCell);cells.TryGetValue((key.X,key.Z+1),out var northCell);
                for(int k=0;k<Count;k++)
                {
                    if((++work & 2047)==0) yield return 0;
                    var own=cell.Sample(k);
                    if(own.Length==0) continue;
                    int i=k/Side,j=k%Side;
                    // +x neighbour: same cell unless on the last column.
                    if(i+1<Side) Join(cell,k,own,cell,k+Side,parent,sheetParent);
                    else if(eastCell!=null) Join(cell,k,own,eastCell,j,parent,sheetParent);
                    if(j+1<Side) Join(cell,k,own,cell,k+1,parent,sheetParent);
                    else if(northCell!=null) Join(cell,k,own,northCell,i*Side,parent,sheetParent);
                }
            }
            Lap(1);
            // 3) Patch ids, sizes and the island rule.
            var component=componentBuf[slot];var sheet=sheetBuf[slot];
            Reserve(ref rootIdBuf,nodes);Reserve(ref sheetRootBuf,nodes);
            var rootId=rootIdBuf;var sheetRoot=sheetRootBuf;
            for(int i=0;i<nodes;i++){rootId[i]=-1;sheetRoot[i]=-1;if((i&65535)==65535) yield return 0;}
            var size=new List<int>();var stacked=new List<int>();
            var sheetSizes=new List<int>();
            foreach(var key in keys)
            {
                var cell=cells[key];
                for(int k=0;k<Count;k++)
                {
                    if((++work & 4095)==0) yield return 0;
                    int levels=cell.Sample(k).Length;
                    for(int l=0;l<levels;l++)
                    {
                        int root=FindRoot(parent,cell.Base[k]+l);
                        if(rootId[root]<0){rootId[root]=size.Count;size.Add(0);stacked.Add(0);}
                        int id=rootId[root];component[cell.Base[k]+l]=id;size[id]++;
                        if(levels>1) stacked[id]++;
                        int sroot=FindRoot(sheetParent,cell.Base[k]+l);
                        if(sheetRoot[sroot]<0){sheetRoot[sroot]=sheetSizes.Count;sheetSizes.Add(0);}
                        sheet[cell.Base[k]+l]=sheetRoot[sroot];sheetSizes[sheetRoot[sroot]]++;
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
            Lap(2);
            var extra=new List<int>();
            int stamp=++markStamp;
            var region=new List<(Cell C,int K,int X,int Z)>();var stack=new Stack<(Cell C,int K,int X,int Z)>();
            var votes=new Dictionary<int,int>();var heights=new Dictionary<(int,int),float>();
            var rimSheet=new Dictionary<int,int>();var extraSheet=new List<int>();
            int CompOf(Cell c,int k,int level)=>component[c.Base[k]+level];
            foreach(var key in keys)
            {
                var cell=cells[key];
                if(cell.Mark==null) cell.Mark=new int[Count];
                for(int k=0;k<Count;k++)
                {
                    if((++work & 2047)==0) yield return 0;
                    if(cell.Own(k)!=0 || cell.HasFill(k) || cell.Mark[k]==stamp) continue;
                    region.Clear();votes.Clear();stack.Clear();rimSheet.Clear();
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
                            if(other.Own(ok)==0 && !other.HasFill(ok))
                            {
                                if(other.Mark[ok]!=stamp){other.Mark[ok]=stamp;stack.Push((other,ok,s.X+dx,s.Z+dz));}
                                continue;
                            }
                            rim++;
                            int n=other.Own(ok)==0?1:other.Own(ok);
                            for(int l=0;l<n;l++){int c=CompOf(other,ok,l);votes.TryGetValue(c,out int v);votes[c]=v+1;if(!rimSheet.ContainsKey(c))rimSheet[c]=sheet[other.Base[ok]+l];}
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
                        var lv=c.Sample(kk);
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
                        s.C.Fill[s.K]=h;s.C.Base[s.K]=nodes+extra.Count;extra.Add(best);size[best]++;filledCount++;
                        int fillSheet=rimSheet[best];extraSheet.Add(fillSheet);sheetSizes[fillSheet]++;
                    }
                }
            }
            int total=nodes+extra.Count;
            if(extra.Count>0)
            {
                Grow(ref componentBuf[slot],nodes,total);Grow(ref sheetBuf[slot],nodes,total);
                component=componentBuf[slot];sheet=sheetBuf[slot];
                for(int i=0;i<extra.Count;i++){component[nodes+i]=extra[i];sheet[nodes+i]=extraSheet[i];}
            }
            var owner=new int[sheetSizes.Count];
            // Staged (live v0.7.73: a 24ms analysis slice with ~300k nodes),
            // before anything is published so readers never mix old and new.
            // Buffers may be longer than `total`; entries past it are stale and
            // never addressed (every node id comes from a live cell's Base).
            for(int n=0;n<total;n++){owner[sheet[n]]=component[n];if((n&65535)==65535) yield return 0;}
            bufferSlot=slot^1;
            nodeComponent=component;componentKept=kept;componentSize=size.ToArray();componentStacked=stacked.ToArray();
            nodeSheet=sheet;sheetSize=sheetSizes.ToArray();sheetComponent=owner;Sheets=sheetSizes.Count;
            Lap(3);Components=components;DroppedIslands=dropped;FilledHoles=filledCount;Version++;changed=false;
        }

        // Smooth floor edges (v0.7.57): each patch's drawn samples form a 0/1
        // field that is blurred (1-4-6-4-1, 5m) and contoured at 0.5 with
        // marching squares over the sample centres. Straight edges stay where
        // the 1m squares ended, while stair steps of any tread length become
        // smooth lines. Two floors that meet (a cliff lip and the floor below)
        // have complementary fields, so their contours coincide: no teeth, no
        // gap. Live (Abyssal v0.7.56): multi-metre steps stayed visible with
        // per-square corner cuts.
        // Samples hidden as roof by CellFaces; the caller resets it per build.
        public int HiddenRoofSamples;
        // 7-tap binomial (v0.7.65): live Abyssal edges kept 2-3m steps from
        // blocky source floors that the 5-tap blur could not round.
        private const int Pad=3,FieldSide=Side+1+2*Pad;
        private const float Iso=0.5f;
        private static readonly float[] Kernel={1/64f,6/64f,15/64f,20/64f,15/64f,6/64f,1/64f};
        private static readonly int[] CornerX={0,1,1,0},CornerZ={0,0,1,1};
        private readonly Dictionary<int,int> fieldSlot=new Dictionary<int,int>();
        private readonly List<int> fieldComps=new List<int>();
        private readonly List<bool[]> fieldOcc=new List<bool[]>();
        private readonly List<float[]> fieldValue=new List<float[]>();
        private readonly bool[] fieldKnown=new bool[FieldSide*FieldSide];
        private readonly float[] blurRow=new float[FieldSide*FieldSide];
        private readonly float[] cornerValue=new float[4],cornerHeight=new float[4];
        private readonly P[] polygon=new P[8];

        // Builds the blurred field of every patch drawn around cell (cellX,cellZ).
        private void BuildFields(int cellX,int cellZ,float roofAbove,bool countRoof)
        {
            fieldSlot.Clear();fieldComps.Clear();Array.Clear(unionOcc,0,unionOcc.Length);Array.Clear(hiddenOcc,0,hiddenOcc.Length);
            int x0=cellX*Side-Pad,z0=cellZ*Side-Pad;
            fieldX0=x0;fieldZ0=z0;int cached=0;
            for(int i=0;i<FieldSide;i++) for(int j=0;j<FieldSide;j++)
            {
                int x=x0+i,z=z0+j,index=i+j*FieldSide;
                fieldKnown[index]=Locate(x,z,out var cell,out int sampleK);
                cacheStart[index]=cached;cacheCount[index]=0;
                if(!fieldKnown[index]) continue;
                var levels=cell.Sample(sampleK);
                if(cacheHeight.Length<cached+levels.Length)
                {
                    int size=Math.Max(cacheHeight.Length*2,cached+levels.Length+64);
                    Array.Resize(ref cacheHeight,size);Array.Resize(ref cacheSheet,size);Array.Resize(ref cacheHidden,size);
                }
                cacheCount[index]=levels.Length;
                // One Locate per sample (v0.7.112): SheetAt, Kept and Hidden each
                // located the sample again (fields were 70% of grid faces CPU).
                bool fast=LoadSample(cell,sampleK,levels);
                for(int l=0;l<levels.Length;l++)
                {
                    int at=cached+l;
                    cacheHeight[at]=levels[l];cacheSheet[at]=fast?sampleSheet[l]:SheetAt(x,z,l);cacheHidden[at]=true;
                    if(!(fast?sampleKept[l]:Kept(x,z,l))) continue;
                    if(fast?SampleHidden(levels,l,roofAbove):Hidden(x,z,levels,l,roofAbove))
                    {
                        if(countRoof && i>=Pad && i<Pad+Side && j>=Pad && j<Pad+Side) HiddenRoofSamples++;
                        hiddenOcc[index]=true;
                        continue;
                    }
                    cacheHidden[at]=false;
                    int c=cacheSheet[at];
                    if(Fragment(c)) continue;
                    if(!fieldSlot.TryGetValue(c,out int slot))
                    {
                        slot=fieldComps.Count;fieldSlot[c]=slot;fieldComps.Add(c);
                        if(fieldOcc.Count<=slot){fieldOcc.Add(new bool[FieldSide*FieldSide]);fieldValue.Add(new float[FieldSide*FieldSide]);fieldRescued.Add(new bool[FieldSide*FieldSide]);fieldNear.Add(new float[FieldSide*FieldSide]);fieldMean.Add(0);fieldSamples.Add(0);}
                        else {Array.Clear(fieldOcc[slot],0,FieldSide*FieldSide);fieldMean[slot]=0;fieldSamples[slot]=0;}
                        Array.Clear(fieldRescued[slot],0,FieldSide*FieldSide);
                    }
                    fieldOcc[slot][index]=true;unionOcc[index]=true;fieldMean[slot]+=levels[l];fieldSamples[slot]++;
                }
                cached+=levels.Length;
            }
            // Live (Abyssal v0.7.57): rough ground mixes patches sample by
            // sample, so every patch's blur fell under 0.5 and whole areas
            // vanished. Where a drawn sample is covered by no patch's contour,
            // its own patch takes it at full strength (1, so the contours of
            // two such neighbours still meet). At a clean cliff the floor below
            // covers the lip's cut corner instead, keeping that edge smooth.
            for(int slot=0;slot<fieldComps.Count;slot++){fieldMean[slot]/=Math.Max(1,fieldSamples[slot]);Blur(fieldOcc[slot],fieldValue[slot]);}
            // Rescue looks only at sheets near this one's height (v0.7.69): a
            // floor 20m below made every lip sample "inside floor", so lip
            // corners came back as whole 1m squares.
            // Inside floor (sheets near this height together) yet no sheet's
            // contour covers it. Live v0.7.59: without the union test, every
            // convex corner of an edge facing empty ground was rescued as a
            // whole 1m square (teeth again). Decided on the plain blurs first.
            for(int slot=0;slot<fieldComps.Count;slot++)
            {
                // Only drawn samples under the contour can be rescued (few):
                // the near sums are computed there and at their 4 neighbours.
                var occ=fieldOcc[slot];var rescued=fieldRescued[slot];var near=fieldNear[slot];var value=fieldValue[slot];
                Array.Clear(rescued,0,rescued.Length);
                if(!Rescue) continue;
                for(int i=Pad;i<FieldSide-Pad;i++) for(int j=Pad;j<FieldSide-Pad;j++)
                {
                    int index=i+j*FieldSide;
                    if(!occ[index] || value[index]>=Iso) continue;
                    float nearSum=NearSum(slot,index,out float nearMax);
                    if(nearMax>=Iso || nearSum<Iso) continue;
                    rescued[index]=true;near[index]=nearSum;
                    near[index+1]=NearSum(slot,index+1,out _);near[index-1]=NearSum(slot,index-1,out _);
                    near[index+FieldSide]=NearSum(slot,index+FieldSide,out _);near[index-FieldSide]=NearSum(slot,index-FieldSide,out _);
                }
            }
            for(int slot=0;slot<fieldComps.Count;slot++)
            {
                var occ=fieldOcc[slot];var value=fieldValue[slot];var rescued=fieldRescued[slot];
                for(int i=Pad;i<FieldSide-Pad;i++) for(int j=Pad;j<FieldSide-Pad;j++)
                {
                    int index=i+j*FieldSide;
                    if(!occ[index] || value[index]>=Iso) continue;
                    if(rescued[index]){value[index]=1f;continue;}
                    // Thin features (1m ledges, line ends) would blur away: keep
                    // a drawn sample with at most 3 drawn samples in its 3x3.
                    // Hidden roof counts as present (v0.7.71): a roof seen only
                    // through a 1-2m gap in the floor below is thin because of
                    // the cut, and kept as 1m blocks it drew stair steps; the
                    // floor below's blur covers such gaps instead.
                    int count=0;
                    for(int dx=-1;dx<=1;dx++) for(int dz=-1;dz<=1;dz++){int at=index+dx+dz*FieldSide;if(occ[at]||hiddenOcc[at]) count++;}
                    if(KeepThin && count<=3) value[index]=Iso+0.05f;
                }
            }
        }
        // Sheets whose mean heights in the window differ by more than this are
        // separate floors for the rescue (a lip and the floor below it).
        public const float RescueSpan=6f;
        private float NearSum(int slot,int index,out float nearMax)
        {
            float sum=0;nearMax=0;
            // The blur fills only the centre; the ring outside it reads as empty.
            int i=index%FieldSide,j=index/FieldSide;
            if(i<Pad || j<Pad || i>=FieldSide-Pad || j>=FieldSide-Pad) return 0;
            for(int other=0;other<fieldComps.Count;other++)
            {
                if(Math.Abs(fieldMean[other]-fieldMean[slot])>RescueSpan) continue;
                float v=fieldValue[other][index];sum+=v;if(v>nearMax) nearMax=v;
            }
            return sum;
        }
        public int LastFieldSlots=>fieldComps.Count; // Diagnostics (replay).
        // Highest drawn level at the 1m sample under (x,z) that lies more than
        // `gap` below `top`; NaN when none. Walls under floor edges use it
        // (v0.7.72): the tilted map showed the black background between a
        // ledge and the floor below it.
        public float DrawnBelow(float x,float z,float top,float gap,float roofAbove)
        {
            int sx=(int)Math.Floor(x),sz=(int)Math.Floor(z);
            var levels=LevelsAt(sx,sz);float best=float.NaN;
            for(int l=0;l<levels.Length;l++)
            {
                float h=levels[l];
                if(h>top-gap || !(float.IsNaN(best)||h>best)) continue;
                if(Drawn(sx,sz,levels,l,roofAbove) && !Fragment(SheetAt(sx,sz,l))) best=h;
            }
            return best;
        }
        private readonly List<bool[]> fieldRescued=new List<bool[]>();
        private readonly List<float[]> fieldNear=new List<float[]>();
        private readonly List<float> fieldMean=new List<float>();
        private readonly List<int> fieldSamples=new List<int>();
        private readonly bool[] unionOcc=new bool[FieldSide*FieldSide],hiddenOcc=new bool[FieldSide*FieldSide];
        // Diagnostics toggles (sc_map_edges); both on by default.
        public bool Rescue=true,KeepThin=true;
        // Unknown (unloaded) samples carry no weight, so an edge facing
        // unexplored ground is not eaten away; they are never inside.
        private readonly float[] blurWeight=new float[FieldSide*FieldSide];
        private void Blur(bool[] occ,float[] value)
        {
            for(int j=0;j<FieldSide;j++) for(int i=Pad;i<FieldSide-Pad;i++)
            {
                float sum=0,weight=0;
                for(int t=-Pad;t<=Pad;t++){int at=i+t+j*FieldSide;if(!fieldKnown[at]) continue;weight+=Kernel[t+Pad];if(occ[at]) sum+=Kernel[t+Pad];}
                blurRow[i+j*FieldSide]=sum;blurWeight[i+j*FieldSide]=weight;
            }
            for(int i=Pad;i<FieldSide-Pad;i++) for(int j=Pad;j<FieldSide-Pad;j++)
            {
                int index=i+j*FieldSide;
                if(!fieldKnown[index]){value[index]=0;continue;}
                float sum=0,weight=0;
                for(int t=-Pad;t<=Pad;t++){int at=i+(j+t)*FieldSide;sum+=blurRow[at]*Kernel[t+Pad];weight+=blurWeight[at]*Kernel[t+Pad];}
                value[index]=weight>0?sum/weight:0;
            }
        }
        // Fingerprint of everything CellFaces and OutlineSteps read for a cell
        // (the cell plus Pad samples around it): known samples, levels, drawn
        // state, which levels share a patch (local ids, so renumbering after an
        // analysis does not count) and whether the patch is outline-sized.
        // Equal fingerprints mean equal faces, so unchanged cells skip the
        // fields and marching squares (v0.7.59; most cells while walking).
        private readonly Dictionary<int,int> localIds=new Dictionary<int,int>();
        // Memo per cell: a new roof height only matters to a cell with a level
        // above it (old or new), so most cells keep their fingerprint when the
        // survivor climbs (live v0.7.61: 42ms of outline per height change).
        private readonly Dictionary<(int,int),(int Version,float Roof,int MinPatch,ulong Hash,float Top)> signatures=new Dictionary<(int,int),(int,float,int,ulong,float)>();
        public ulong Signature(int cellX,int cellZ,float roofAbove,int minPatch)
        {
            // Cave roofs make PlayerY+4 a second threshold.
            float threshold=float.IsNaN(PlayerY)?roofAbove:Math.Min(roofAbove,PlayerY+CaveHeadroom);
            if(signatures.TryGetValue((cellX,cellZ),out var memo) && memo.Version==Version && memo.MinPatch==minPatch &&
                (memo.Roof==threshold || memo.Top<=threshold && memo.Top<=memo.Roof)) return memo.Hash;
            ulong result=ComputeSignature(cellX,cellZ,roofAbove,minPatch,out float top);
            signatures[(cellX,cellZ)]=(Version,threshold,minPatch,result,top);
            return result;
        }
        private ulong ComputeSignature(int cellX,int cellZ,float roofAbove,int minPatch,out float top)
        {
            const ulong Prime=1099511628211UL;
            ulong hash=14695981039346656037UL;
            top=float.NegativeInfinity;
            localIds.Clear();
            int x0=cellX*Side-Pad,z0=cellZ*Side-Pad;
            unchecked
            {
                for(int i=0;i<FieldSide;i++) for(int j=0;j<FieldSide;j++)
                {
                    int x=x0+i,z=z0+j;
                    if(!Locate(x,z,out var cell,out int sampleK)){hash=(hash^0xABCDu)*Prime;continue;}
                    var levels=cell.Sample(sampleK);
                    hash=(hash^(ulong)(levels.Length+1))*Prime;
                    bool fast=LoadSample(cell,sampleK,levels);
                    for(int l=0;l<levels.Length;l++)
                    {
                        if(levels[l]>top) top=levels[l];
                        int c=fast?sampleSheet[l]:SheetAt(x,z,l);
                        if(!localIds.TryGetValue(c,out int local)){local=localIds.Count;localIds[c]=local;}
                        bool kept=(fast?sampleKept[l]:Kept(x,z,l)) && !Fragment(c);
                        bool drawn=kept && !(fast?SampleHidden(levels,l,roofAbove):Hidden(x,z,levels,l,roofAbove));
                        bool large=c>=0 && c<sheetSize.Length && sheetSize[c]>=minPatch;
                        hash=(hash^(uint)BitConverter.SingleToInt32Bits(levels[l]))*Prime;
                        hash=(hash^(ulong)(local*8+(kept?1:0)+(drawn?2:0)+(large?4:0)))*Prime;
                    }
                }
            }
            return hash;
        }
        // Level of patch c at a sample nearest `near` (within 2 steps).
        // Per field sample, filled by BuildFields (v0.7.107): levels, sheet ids
        // and hidden flags (exact for kept levels; others read as hidden).
        // Marching squares read each sample ~12 times through Locate/SheetAt/
        // Hidden; grid faces were the largest map build cost (~0.4ms per cell).
        private int fieldX0,fieldZ0;
        private readonly int[] cacheStart=new int[FieldSide*FieldSide],cacheCount=new int[FieldSide*FieldSide];
        private float[] cacheHeight=new float[1024];private int[] cacheSheet=new int[1024];private bool[] cacheHidden=new bool[1024];
        private bool InField(int x,int z,out int index)
        {
            int i=x-fieldX0,j=z-fieldZ0;
            index=i+j*FieldSide;
            return i>=0 && j>=0 && i<FieldSide && j<FieldSide;
        }
        private bool LevelNear(int x,int z,int c,float near,out float h)
        {
            if(InField(x,z,out int index))
            {
                h=near;float closest=MaxStep*2;bool hit=false;
                for(int at=cacheStart[index],end=at+cacheCount[index];at<end;at++)
                {
                    float d=Math.Abs(cacheHeight[at]-near);
                    if(d<=closest && cacheSheet[at]==c){closest=d;h=cacheHeight[at];hit=true;}
                }
                return hit;
            }
            h=near;var levels=LevelsAt(x,z);float best=MaxStep*2;bool found=false;
            for(int l=0;l<levels.Length;l++)
            {
                float d=Math.Abs(levels[l]-near);
                if(d<=best && SheetAt(x,z,l)==c){best=d;h=levels[l];found=true;}
            }
            return found;
        }
        // Height of patch c at a sample; off the patch, the mean of its neighbours.
        private float HeightAt(int x,int z,int c,float near)
        {
            if(LevelNear(x,z,c,near,out float h)) return h;
            float sum=0;int n=0;
            for(int dx=-1;dx<=1;dx++) for(int dz=-1;dz<=1;dz++) if((dx|dz)!=0 && LevelNear(x+dx,z+dz,c,near,out h)){sum+=h;n++;}
            return n>0?sum/n:near;
        }
        // Reference heights of patch c in the square at sample (x,z): every
        // level of c at the first corner that has one (stacked ramps), or a
        // neighbour's level when only the blur reaches this square.
        private readonly List<float> refs=new List<float>(4);
        // Hidden levels never give a reference (v0.7.71): a roof joined to the
        // floor under it by a ramp is the same sheet, and its hidden level drew
        // roof squares over that floor (1m blocks of roof in the floor).
        private void SquareRefs(int x,int z,int c,bool[] occ,int index,float roofAbove)
        {
            refs.Clear();
            // Cached path: the window covers the square and its 1-sample ring.
            if(InField(x-1,z-1,out _) && InField(x+2,z+2,out _))
            {
                for(int k=0;k<4 && refs.Count==0;k++)
                {
                    if(!occ[index+CornerX[k]+CornerZ[k]*FieldSide]) continue;
                    InField(x+CornerX[k],z+CornerZ[k],out int at0);
                    for(int at=cacheStart[at0],end=at+cacheCount[at0];at<end;at++)
                    {
                        if(cacheSheet[at]!=c || cacheHidden[at]) continue;
                        bool near=false;foreach(float r in refs) near|=Math.Abs(r-cacheHeight[at])<=MaxStep*2;
                        if(!near) refs.Add(cacheHeight[at]);
                    }
                }
                if(refs.Count>0) return;
                for(int dx=-1;dx<=2 && refs.Count==0;dx++) for(int dz=-1;dz<=2 && refs.Count==0;dz++)
                {
                    InField(x+dx,z+dz,out int at0);
                    for(int at=cacheStart[at0],end=at+cacheCount[at0];at<end;at++) if(cacheSheet[at]==c && !cacheHidden[at]){refs.Add(cacheHeight[at]);break;}
                }
                return;
            }
            for(int k=0;k<4 && refs.Count==0;k++)
            {
                if(!occ[index+CornerX[k]+CornerZ[k]*FieldSide]) continue;
                var levels=LevelsAt(x+CornerX[k],z+CornerZ[k]);
                for(int l=0;l<levels.Length;l++)
                {
                    if(SheetAt(x+CornerX[k],z+CornerZ[k],l)!=c || Hidden(x+CornerX[k],z+CornerZ[k],levels,l,roofAbove)) continue;
                    bool near=false;foreach(float r in refs) near|=Math.Abs(r-levels[l])<=MaxStep*2;
                    if(!near) refs.Add(levels[l]);
                }
            }
            if(refs.Count>0) return;
            for(int dx=-1;dx<=2 && refs.Count==0;dx++) for(int dz=-1;dz<=2 && refs.Count==0;dz++)
            {
                var levels=LevelsAt(x+dx,z+dz);
                for(int l=0;l<levels.Length;l++) if(SheetAt(x+dx,z+dz,l)==c && !Hidden(x+dx,z+dz,levels,l,roofAbove)){refs.Add(levels[l]);break;}
            }
        }
        // Where the 0.5 contour crosses the square side from corner k to k+1,
        // computed from the lower sample so neighbouring squares agree exactly.
        private P Crossing(int x,int z,int k)
        {
            int k2=(k+1)&3;
            int a=CornerX[k]+CornerZ[k]<=CornerX[k2]+CornerZ[k2]?k:k2,b=a==k?k2:k;
            float t=(Iso-cornerValue[a])/(cornerValue[b]-cornerValue[a]);
            float h=cornerValue[a]>=Iso?cornerHeight[a]:cornerHeight[b];
            return new P(x+0.5f+CornerX[a]+(CornerX[b]-CornerX[a])*t,h,z+0.5f+CornerZ[a]+(CornerZ[b]-CornerZ[a])*t);
        }
        private P CornerPoint(int x,int z,int k)=>new P(x+0.5f+CornerX[k],cornerHeight[k],z+0.5f+CornerZ[k]);

        // Smooth floor faces of one cell (see above). roofAbove: a level higher
        // than this (world Y) is not drawn where a kept floor lies under it in
        // the same sample. Live (Abyssal): a cave roof 60-86m up covered the
        // floor 28m below the survivor in dark grey.
        public void CellFaces(int cellX,int cellZ,List<(P A,P B,P C)> output,float roofAbove=float.PositiveInfinity,int outlineMinPatch=-1)
        {
            CellFacesCore(cellX,cellZ,output,roofAbove);
            if(outlineMinPatch>=0 && cells.ContainsKey((cellX,cellZ))) PrimeOutline(cellX,cellZ,roofAbove,outlineMinPatch);
        }
        // Diagnostics (v0.7.111): CPU split of CellFaces in Stopwatch ticks.
        public long FieldTicks,MarchTicks;
        private readonly System.Diagnostics.Stopwatch facesClock=new System.Diagnostics.Stopwatch();
        private void CellFacesCore(int cellX,int cellZ,List<(P A,P B,P C)> output,float roofAbove)
        {
            output.Clear();
            if(!cells.ContainsKey((cellX,cellZ))) return;
            facesClock.Restart();
            BuildFields(cellX,cellZ,roofAbove,true);
            FieldTicks+=facesClock.ElapsedTicks;facesClock.Restart();
            CellFacesMarch(cellX,cellZ,output,roofAbove);
            MarchTicks+=facesClock.ElapsedTicks;
        }
        private void CellFacesMarch(int cellX,int cellZ,List<(P A,P B,P C)> output,float roofAbove)
        {
            for(int slot=0;slot<fieldComps.Count;slot++)
            {
                int c=fieldComps[slot];var occ=fieldOcc[slot];var value=fieldValue[slot];
                // Flat full squares in a column merge into one quad (v0.7.120):
                // two triangles per 1m square made every later stage (submit,
                // band clip, page build, publish) handle ~288 faces per cell.
                int runX=0,runZ0=0,runZ1=-1;float runH=0;
                void FlushRun()
                {
                    if(runZ1<runZ0) return;
                    P p0=new P(runX+0.5f,runH,runZ0+0.5f),p1=new P(runX+1.5f,runH,runZ0+0.5f),p2=new P(runX+1.5f,runH,runZ1+1.5f),p3=new P(runX+0.5f,runH,runZ1+1.5f);
                    output.Add((p0,p2,p1));output.Add((p0,p3,p2));
                    runZ1=runZ0-1;
                }
                for(int i=0;i<Side;i++) for(int j=0;j<Side;j++)
                {
                    int index=(i+Pad)+(j+Pad)*FieldSide,mask=0;
                    for(int k=0;k<4;k++){cornerValue[k]=value[index+CornerX[k]+CornerZ[k]*FieldSide];if(cornerValue[k]>=Iso) mask|=1<<k;}
                    if(mask==0) {FlushRun();continue;}
                    int x=cellX*Side+i,z=cellZ*Side+j;
                    SquareRefs(x,z,c,occ,index,roofAbove);
                    if(mask==15 && refs.Count==1)
                    {
                        for(int k=0;k<4;k++) cornerHeight[k]=HeightAt(x+CornerX[k],z+CornerZ[k],c,refs[0]);
                        float h=cornerHeight[0];
                        if(cornerHeight[1]==h && cornerHeight[2]==h && cornerHeight[3]==h)
                        {
                            if(runZ1>=runZ0 && runX==x && runZ1==z-1 && runH==h) runZ1=z;
                            else {FlushRun();runX=x;runZ0=z;runZ1=z;runH=h;}
                            continue;
                        }
                    }
                    FlushRun();
                    bool heightsReady=mask==15 && refs.Count==1; // Sloped full square: heights above.
                    foreach(float reference in refs)
                    {
                        if(!heightsReady) for(int k=0;k<4;k++) cornerHeight[k]=HeightAt(x+CornerX[k],z+CornerZ[k],c,reference);
                        bool saddle=mask==5||mask==10;
                        if(saddle && (cornerValue[0]+cornerValue[1]+cornerValue[2]+cornerValue[3])*0.25f<Iso)
                        {
                            // Two separate corners: one triangle each.
                            for(int k=0;k<4;k++)
                                if((mask>>k&1)!=0) output.Add((CornerPoint(x,z,k),Crossing(x,z,(k+3)&3),Crossing(x,z,k)));
                            continue;
                        }
                        int n=0;
                        for(int k=0;k<4;k++)
                        {
                            bool inside=(mask>>k&1)!=0;
                            if(inside) polygon[n++]=CornerPoint(x,z,k);
                            if(inside!=((mask>>((k+1)&3)&1)!=0)) polygon[n++]=Crossing(x,z,k);
                        }
                        // Counter-clockwise in (x,z); faces keep the clockwise order.
                        for(int p=1;p+1<n;p++) output.Add((polygon[0],polygon[p+1],polygon[p]));
                    }
                }
                FlushRun();
                // A rescued sample (no patch's contour covered it) also draws its
                // whole 1m square: where four patches meet at a corner, the
                // contours alone would leave a small diamond open.
                for(int i=0;i<Side;i++) for(int j=0;j<Side;j++)
                {
                    int index=(i+Pad)+(j+Pad)*FieldSide;
                    // Only well inside floor: on a rough rim the squares were 1m
                    // teeth (live v0.7.60); there the contour at strength 1 bevels.
                    var near=fieldNear[slot];
                    if(!occ[index] || !fieldRescued[slot][index] || near[index+1]<Iso || near[index-1]<Iso || near[index+FieldSide]<Iso || near[index-FieldSide]<Iso) continue;
                    int x=cellX*Side+i,z=cellZ*Side+j;var levels=LevelsAt(x,z);
                    for(int l=0;l<levels.Length;l++)
                    {
                        if(SheetAt(x,z,l)!=c || !Kept(x,z,l) || Hidden(x,z,levels,l,roofAbove)) continue;
                        float h=levels[l];
                        P a=new P(x,h,z),b=new P(x+1,h,z),d=new P(x,h,z+1),e=new P(x+1,h,z+1);
                        output.Add((a,e,b));output.Add((a,d,e));
                    }
                }
            }
        }
        // Stage shape: the same 0.5 contours as the faces, so outlines follow
        // the smooth edges. Squares touching unknown (unloaded) samples and
        // small patches (< minPatch samples) give no outline.
        public void Outline(List<(P A,P B)> output,float roofAbove=float.PositiveInfinity,int minPatch=24){foreach(int step in OutlineSteps(output,roofAbove,minPatch)){}}
        public IEnumerable<int> OutlineSteps(List<(P A,P B)> output,float roofAbove=float.PositiveInfinity,int minPatch=24)
        {
            output.Clear();
            int reused=0;OutlineReused=0;
            foreach(var key in new List<(int X,int Z)>(cells.Keys))
            {
                ulong signature=Signature(key.X,key.Z,roofAbove,minPatch);
                if(outlineCache.TryGetValue(key,out var cached) && cached.Signature==signature)
                {
                    output.AddRange(cached.Lines);OutlineReused++;
                    if((++reused&31)==0) yield return 0;
                    continue;
                }
                yield return 0;
                int start=output.Count;
                BuildFields(key.X,key.Z,roofAbove,false);
                OutlineFromFields(key.X,key.Z,output,roofAbove,minPatch);
                StoreOutline(key,signature,output,start);
            }
            if(outlineCache.Count>cells.Count){var gone=new List<(int,int)>();foreach(var k in outlineCache.Keys) if(!cells.ContainsKey(k)) gone.Add(k);foreach(var k in gone) outlineCache.Remove(k);}
        }
        private void StoreOutline((int X,int Z) key,ulong signature,List<(P A,P B)> output,int start)
        {
            if(outlineCache.TryGetValue(key,out var old)) old.Lines.Clear();
            var stored=old.Lines??new List<(P,P)>();
            for(int i=start;i<output.Count;i++) stored.Add(output[i]);
            outlineCache[key]=(signature,stored);
        }
        // Outline runs of one cell from the fields BuildFields just made.
        private void OutlineFromFields(int cellX,int cellZ,List<(P A,P B)> output,float roofAbove,int minPatch)
        {
            for(int slot=0;slot<fieldComps.Count;slot++)
            {
                int c=fieldComps[slot];
                if(sheetSize[c]<minPatch) continue;
                var occ=fieldOcc[slot];var value=fieldValue[slot];
                for(int i=0;i<Side;i++) for(int j=0;j<Side;j++)
                {
                    int index=(i+Pad)+(j+Pad)*FieldSide,mask=0;bool known=true;
                    for(int k=0;k<4;k++)
                    {
                        int at=index+CornerX[k]+CornerZ[k]*FieldSide;
                        cornerValue[k]=value[at];known&=fieldKnown[at];
                        if(cornerValue[k]>=Iso) mask|=1<<k;
                    }
                    if(mask==0||mask==15||!known) continue;
                    int x=cellX*Side+i,z=cellZ*Side+j;
                    SquareRefs(x,z,c,occ,index,roofAbove);
                    foreach(float reference in refs)
                    {
                        for(int k=0;k<4;k++) cornerHeight[k]=HeightAt(x+CornerX[k],z+CornerZ[k],c,reference);
                        if(mask==5||mask==10)
                        {
                            bool joined=(cornerValue[0]+cornerValue[1]+cornerValue[2]+cornerValue[3])*0.25f>=Iso;
                            for(int k=0;k<4;k++)
                                if(((mask>>k&1)!=0)!=joined) output.Add((Crossing(x,z,(k+3)&3),Crossing(x,z,k)));
                            continue;
                        }
                        P first=default;bool has=false;
                        for(int k=0;k<4;k++)
                            if(((mask>>k&1)!=0)!=((mask>>((k+1)&3)&1)!=0))
                            {
                                var p=Crossing(x,z,k);
                                if(has) output.Add((first,p));else{first=p;has=true;}
                            }
                    }
                }
            }
        }
        // The faces pass also fills the outline cache (v0.7.107): the outline
        // pass rebuilt the same fields for every changed cell a second time.
        private readonly List<(P A,P B)> outlineScratch=new List<(P,P)>();
        private void PrimeOutline(int cellX,int cellZ,float roofAbove,int minPatch)
        {
            ulong signature=Signature(cellX,cellZ,roofAbove,minPatch);
            if(outlineCache.TryGetValue((cellX,cellZ),out var cached) && cached.Signature==signature) return;
            outlineScratch.Clear();
            OutlineFromFields(cellX,cellZ,outlineScratch,roofAbove,minPatch);
            StoreOutline((cellX,cellZ),signature,outlineScratch,0);
        }
        // Per-cell outline runs by Signature (v0.7.59): walking changes few cells.
        private readonly Dictionary<(int,int),(ulong Signature,List<(P,P)> Lines)> outlineCache=new Dictionary<(int,int),(ulong,List<(P,P)>)>();
        public int OutlineReused;

        // Joins outline runs into polylines (shared corner, similar height),
        // drops short ones (speckle around small bumps) and cuts each corner by
        // up to half a metre, so 1m staircases on diagonal edges become straight
        // diagonals while long straight edges keep their shape.
        public static void Chain(List<(P A,P B)> segments,List<List<P>> output,float minLength){foreach(int step in ChainSteps(segments,output,minLength)){}}
        // Staged (v0.7.84): live Titanic Plains (1348 cells) spent 18.6ms in
        // one synchronous chain call. The caller reads output only after the end.
        public static IEnumerable<int> ChainSteps(List<(P A,P B)> segments,List<List<P>> output,float minLength)
        {
            output.Clear();
            var ends=new Dictionary<(int,int),List<int>>(segments.Count);
            (int,int) At(P p)=>((int)Math.Round(p.X*8),(int)Math.Round(p.Z*8));
            void AddEnd(P p,int i){var key=At(p);if(!ends.TryGetValue(key,out var list))ends[key]=list=new List<int>(2);list.Add(i);}
            for(int i=0;i<segments.Count;i++)
            {
                if((i&2047)==2047) yield return 0;
                AddEnd(segments[i].A,i);AddEnd(segments[i].B,i);
            }
            yield return 0;
            var used=new bool[segments.Count];
            int Next(P end)
            {
                if(!ends.TryGetValue(At(end),out var list)) return -1;
                foreach(int i in list) if(!used[i] && (Math.Abs(segments[i].A.Y-end.Y)<1.5f && At(segments[i].A).Equals(At(end)) || Math.Abs(segments[i].B.Y-end.Y)<1.5f && At(segments[i].B).Equals(At(end)))) return i;
                return -1;
            }
            P Other(int i,P end)=>At(segments[i].A).Equals(At(end)) && Math.Abs(segments[i].A.Y-end.Y)<1.5f?segments[i].B:segments[i].A;
            int work=0;
            for(int s=0;s<segments.Count;s++)
            {
                if(used[s]) continue;
                // Each line walks its own segments: count those, not loop turns.
                if(work>=1024){work=0;yield return 0;}
                used[s]=true;
                var forward=new List<P>{segments[s].A,segments[s].B};
                for(int i=Next(forward[forward.Count-1]);i>=0;i=Next(forward[forward.Count-1])){used[i]=true;forward.Add(Other(i,forward[forward.Count-1]));}
                var backward=new List<P>();P head=segments[s].A;
                for(int i=Next(head);i>=0;i=Next(head)){used[i]=true;head=Other(i,head);backward.Add(head);}
                backward.Reverse();backward.AddRange(forward);work+=backward.Count;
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
        // Step walls (v0.7.92): drops between neighbouring 1m samples. On
        // Titanic Plains a ramp joins a 28m rock top to the ground, so the
        // top's cliff is no patch edge: the outline drew no wall there and the
        // tilted view showed the black background under the rock. Each entry
        // is the shared sample edge (A,B at the top height) and the drawn
        // floor height below it. sameSheet: only drops inside one sheet.
        // cacheMinPatch >= 0 (v0.7.108): a cell's walls read samples at most
        // StepReach (< 2 cells) away, so they are reused while the Signatures of
        // the 5x5 cells around it are unchanged. Blocks touching unloaded ground
        // (skirts follow the survivor) are always rebuilt. Live Siren's Call
        // rebuilt ~23k walls on every grid change (679ms of build CPU).
        public IEnumerable<int> StepWallSteps(List<(P A,P B,float Below)> output,float roofAbove,float minDrop,bool sameSheet,bool skirts=false,int cacheMinPatch=-1)
        {
            output.Clear();int work=0;
            StepFloorReset();
            ulong mode=(ulong)BitConverter.SingleToInt32Bits(minDrop)*31+(sameSheet?7UL:3UL)+(skirts?11UL:5UL);
            if(cacheMinPatch<0) stepCache.Clear();
            foreach(var key in new List<(int X,int Z)>(cells.Keys))
            {
                ulong block=0;bool complete=cacheMinPatch>=0;
                if(complete)
                {
                    const ulong Prime=1099511628211UL;
                    unchecked
                    {
                        block=14695981039346656037UL^mode;
                        for(int dx=-2;dx<=2 && complete;dx++) for(int dz=-2;dz<=2 && complete;dz++)
                        {
                            if(!cells.ContainsKey((key.X+dx,key.Z+dz))){complete=false;break;}
                            block=(block^Signature(key.X+dx,key.Z+dz,roofAbove,cacheMinPatch))*Prime;
                        }
                    }
                    if(complete && stepCache.TryGetValue(key,out var hit) && hit.Hash==block)
                    {
                        output.AddRange(hit.Walls);StepWallsReused++;
                        if((++work&31)==0) yield return 0;
                        continue;
                    }
                }
                if((++work&7)==0) yield return 0;
                if(StepFloorStale()) StepFloorReset();
                int start=output.Count;
                StepWallsCell(key,output,roofAbove,minDrop,sameSheet,skirts);
                if(complete)
                {
                    if(!stepCache.TryGetValue(key,out var old) || old.Walls==null) old.Walls=new List<(P,P,float)>();
                    old.Walls.Clear();for(int i=start;i<output.Count;i++) old.Walls.Add(output[i]);
                    stepCache[key]=(block,old.Walls);
                }
                else stepCache.Remove(key);
            }
            if(stepCache.Count>cells.Count){var gone=new List<(int,int)>();foreach(var k in stepCache.Keys) if(!cells.ContainsKey(k)) gone.Add(k);foreach(var k in gone) stepCache.Remove(k);}
        }
        private readonly Dictionary<(int,int),(ulong Hash,List<(P,P,float)> Walls)> stepCache=new Dictionary<(int,int),(ulong,List<(P,P,float)>)>();
        public int StepWallsReused;
        // Drawn and not a fragment, per node, memoised for one step wall pass:
        // each sample was tested by itself and by up to 4 neighbours' scans.
        private byte[] stepFloor=Array.Empty<byte>();private int stepFloorVersion=-1;private float stepFloorPlayerY=float.NaN;
        private void StepFloorReset()
        {
            if(stepFloor.Length<nodeSheet.Length) stepFloor=new byte[nodeSheet.Length+nodeSheet.Length/4];
            else Array.Clear(stepFloor,0,stepFloor.Length);
            stepFloorVersion=Version;stepFloorPlayerY=PlayerY;
        }
        private bool StepFloorStale()=>stepFloorVersion!=Version || !stepFloorPlayerY.Equals(PlayerY);
        private bool StepFloor(int x,int z,FloorLevels levels,int l,float roofAbove)
        {
            if(Locate(x,z,out var cell,out int k))
            {
                int node=cell.Base[k]+l;
                if(node>=0 && node<stepFloor.Length && node<nodeSheet.Length)
                {
                    byte state=stepFloor[node];
                    if(state!=0) return state==1;
                    bool floor=Drawn(x,z,levels,l,roofAbove) && !Fragment(nodeSheet[node]);
                    stepFloor[node]=floor?(byte)1:(byte)2;
                    return floor;
                }
            }
            return Drawn(x,z,levels,l,roofAbove) && !Fragment(SheetAt(x,z,l));
        }
        private void StepWallsCell((int X,int Z) key,List<(P A,P B,float Below)> output,float roofAbove,float minDrop,bool sameSheet,bool skirts)
        {
                int x0=key.X*Side,z0=key.Z*Side;
                for(int i=0;i<Side;i++) for(int j=0;j<Side;j++)
                {
                    int x=x0+i,z=z0+j;var levels=LevelsAt(x,z);
                    for(int l=0;l<levels.Length;l++)
                    {
                        if(!StepFloor(x,z,levels,l,roofAbove)) continue;
                        int sheet=SheetAt(x,z,l);
                        float h=levels[l];
                        for(int d=0;d<4;d++)
                        {
                            // Look outward up to StepReach samples (v0.7.93): live
                            // v0.7.92 left thin black slivers where the next sample
                            // was only cliff-face fragment or had no floor at all.
                            float below=float.NaN;int belowLevel=-1,bx=0,bz=0;bool joined=false,unknown=false;
                            for(int reach=1;reach<=StepReach && !joined && belowLevel<0;reach++)
                            {
                                int nx=x+StepDX[d]*reach,nz=z+StepDZ[d]*reach;
                                if(!Locate(nx,nz,out _,out _)){unknown=true;break;}
                                var near=LevelsAt(nx,nz);
                                for(int m=0;m<near.Length;m++)
                                {
                                    float g=near[m];
                                    if(g>h+minDrop || !StepFloor(nx,nz,near,m,roofAbove)) continue;
                                    if(g>=h-minDrop){joined=true;break;}
                                    if(float.IsNaN(below)||g>below){below=g;belowLevel=m;bx=nx;bz=nz;}
                                }
                            }
                            if(joined) continue;
                            if(belowLevel<0)
                            {
                                // Skirt (v0.7.96): at the edge of the loaded area the
                                // tilted view showed black under raised ground (Distant
                                // Roost, Rallypoint). Drop to 30m under the survivor.
                                // Not from ground far overhead (v0.7.97): on Siren's Call
                                // those skirts hung as tall curtains in front of the view.
                                // High ground keeps its skirt only where the skirt's top
                                // lands well below the survivor on the tilted screen
                                // (v0.7.100): then it hangs over empty background (Distant
                                // Roost rock stripes), not over the survivor (Siren's Call,
                                // where ground 100m up south of you rose past the arrow).
                                if(!unknown || !skirts) continue;
                                if(!float.IsNaN(PlayerY) && h>PlayerY+SkirtMaxRise &&
                                   (float.IsNaN(PlayerZ) || TiltedScreenRise(z-PlayerZ,h-PlayerY)>-SkirtScreenClear)) continue;
                                below=Math.Min(h-SkirtMin,(float.IsNaN(PlayerY)?h:PlayerY)-SkirtDepth);
                                AddStep(output,x,z,d,h,below);
                                continue;
                            }
                            // Drops to another sheet are mostly outline-walled already;
                            // step walls only close the seams there (v0.7.94), and not
                            // for huge drops: the arch top 146m up drew tall streaks.
                            if(SheetAt(bx,bz,belowLevel)!=sheet && (sameSheet || h-below>OtherSheetMaxDrop)) continue;
                            AddStep(output,x,z,d,h,below);
                        }
                    }
                }
        }
        // The edge between the two sample centres (x+0.5, z+0.5).
        private static void AddStep(List<(P A,P B,float Below)> output,int x,int z,int d,float h,float below)
        {
            float ex=x+0.5f+StepDX[d]*0.5f,ez=z+0.5f+StepDZ[d]*0.5f;
            float sx=StepDZ[d]*0.5f,sz=StepDX[d]*0.5f;
            output.Add((new P(ex-sx,h,ez-sz),new P(ex+sx,h,ez+sz),below));
        }
        public const float SkirtMin=4f,SkirtDepth=30f,SkirtMaxRise=15f,SkirtScreenClear=25f;
        // Height on the tilted map's screen, in world metres, of a point dz north
        // and dh above the survivor: 49.4 degree pitch, holographic vertical scale
        // 0.06 against 0.05 horizontal.
        public static float TiltedScreenRise(float dz,float dh)=>0.76f*dz+0.78f*dh;
        private static readonly int[] StepDX={1,-1,0,0},StepDZ={0,0,1,-1};
        private const int StepReach=20;
        public const float OtherSheetMaxDrop=80f;
        private bool Drawn(int x,int z,FloorLevels levels,int l,float roofAbove)=>Kept(x,z,l) && !Hidden(x,z,levels,l,roofAbove);
        // Survivor height for cave roofs (NaN: off). Set by the caller per build.
        public float PlayerY=float.NaN,PlayerZ=float.NaN;
        public const float CaveHeadroom=4f,CaveSpan=12f,CaveNear=12f;
        // A level is hidden as roof: far overhead (roofAbove) with floor under
        // it, or a cave roof (v0.7.64) - more than 12m over a kept floor within
        // 12m of the survivor and above max(that floor + 8m, survivor + 4m).
        // This replaces TerrainCutaway's 2m-column roof cut in Grid style,
        // whose square cuts drew 2m stair steps along cave floors.
        private bool Hidden(int x,int z,FloorLevels levels,int l,float roofAbove)
        {
            float h=levels[l];
            if(h>roofAbove && FloorBelow(x,z,levels,l)) return true;
            if(float.IsNaN(PlayerY) || h<=PlayerY+CaveHeadroom) return false;
            for(int k=0;k<levels.Length;k++)
            {
                float low=levels[k];
                if(low<h-CaveSpan && h>low+8f && Math.Abs(PlayerY-low)<=CaveNear && Kept(x,z,k)) return true;
            }
            return false;
        }
        // A neighbour continues patch c (within one step of `own`) and is drawn.
        private bool Joined(int x,int z,int c,float own,float roofAbove)
        {
            var levels=LevelsAt(x,z);
            for(int l=0;l<levels.Length;l++)
                if(ComponentAt(x,z,l)==c && Math.Abs(levels[l]-own)<=MaxStep && Drawn(x,z,levels,l,roofAbove)) return true;
            return false;
        }
        // Hidden() for the sample whose kept flags are in sampleKept.
        private readonly bool[] sampleKept=new bool[16];private readonly int[] sampleSheet=new int[16];
        // Kept flags and sheet ids of every level at one located sample, read
        // straight from the node arrays (same bounds checks as Kept/SheetAt).
        private bool LoadSample(Cell cell,int k,FloorLevels levels)
        {
            if(levels.Length>sampleKept.Length) return false;
            int baseNode=cell.Base[k];
            for(int l=0;l<levels.Length;l++)
            {
                int node=baseNode+l;
                int comp=node<nodeComponent.Length?nodeComponent[node]:-1;
                sampleKept[l]=comp>=0 && comp<componentKept.Length && componentKept[comp];
                sampleSheet[l]=node<nodeSheet.Length?nodeSheet[node]:-1;
            }
            return true;
        }
        private bool SampleHidden(FloorLevels levels,int l,float roofAbove)
        {
            float h=levels[l];
            if(h>roofAbove)
                for(int k=0;k<levels.Length;k++) if(levels[k]<h && sampleKept[k]) return true;
            if(float.IsNaN(PlayerY) || h<=PlayerY+CaveHeadroom) return false;
            for(int k=0;k<levels.Length;k++)
            {
                float low=levels[k];
                if(low<h-CaveSpan && h>low+8f && Math.Abs(PlayerY-low)<=CaveNear && sampleKept[k]) return true;
            }
            return false;
        }
        private bool FloorBelow(int x,int z,FloorLevels levels,int l)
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

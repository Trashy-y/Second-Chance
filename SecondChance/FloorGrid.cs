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
        }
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

        public void Clear()
        {
            cells.Clear();nodeComponent=Array.Empty<int>();componentKept=Array.Empty<bool>();
            componentSize=Array.Empty<int>();componentStacked=Array.Empty<int>();
            Components=0;DroppedIslands=0;FilledHoles=0;ResampledCells=0;
        }
        public void RemoveCell(int cellX,int cellZ)=>cells.Remove((cellX,cellZ));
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
            cells[(cellX,cellZ)]=cell;ResampledCells++;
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
            return cells.TryGetValue((cx,cz),out cell);
        }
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
        // Staged for the map build: yields every few thousand samples.
        public IEnumerable<int> AnalyzeSteps()
        {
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
                        if(best>=2) pass.Add((cell,k,bestSum/best));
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
            int Find(int n){while(parent[n]!=n){parent[n]=parent[parent[n]];n=parent[n];}return n;}
            foreach(var key in keys)
            {
                var cell=cells[key];
                for(int k=0;k<Count;k++)
                {
                    if((++work & 2047)==0) yield return 0;
                    int x=key.X*Side+k/Side,z=key.Z*Side+k%Side;
                    var own=cell.Levels[k].Length==0&&cell.Fill[k]!=null?cell.Fill[k]:cell.Levels[k];
                    if(own.Length==0) continue;
                    foreach(var (dx,dz) in Forward)
                    {
                        if(!Locate(x+dx,z+dz,out var other,out int ok)) continue;
                        var levels=other.Levels[ok].Length==0&&other.Fill[ok]!=null?other.Fill[ok]:other.Levels[ok];
                        for(int a=0;a<own.Length;a++)
                            for(int b=0;b<levels.Length;b++)
                                if(Math.Abs(levels[b]-own[a])<=MaxStep)
                                {int ra=Find(cell.Base[k]+a),rb=Find(other.Base[ok]+b);if(ra!=rb)parent[ra]=rb;}
                    }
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
                        int root=Find(cell.Base[k]+l);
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
            nodeComponent=component;componentKept=kept;componentSize=size.ToArray();componentStacked=stacked.ToArray();
            Components=components;DroppedIslands=dropped;FilledHoles=filledCount;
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
                    output.Add((a,e,b));output.Add((a,d,e));
                }
            }
        }
        // Corner (cx,cz) touches samples (cx-1..cx, cz-1..cz). A ramp can join two
        // stacked floors into one patch, so from each neighbour take the level of
        // this patch nearest our own height (live: a switchback ledge was drawn
        // at the floor 30m below because the first match was used).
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

using System;
using System.Collections.Generic;
namespace SecondChance
{
    // "Which floor am I on?" from the stage's own AI ground-node graph.
    // Nodes are visited in walking-distance order from the survivor. Each map
    // column records one claim per distinct walkable level that reaches it, in
    // that order. A column with a single level never dims anything, so only
    // genuinely stacked places (bridges, overhangs, lower routes) are affected;
    // there, the level reached first by walking is the survivor's own floor.
    // Engine-free so it can be tested without Unity.
    internal sealed class WalkableLayerField
    {
        public float ColumnSize = 3f;     // Map column width, metres.
        public float ClaimRadius = 5f;    // Horizontal reach of one node.
        public float LayerGap = 6f;       // Vertical split between two levels.
        public float JumpPenalty = 4f;    // Walking is preferred to drops/jumps.
        private struct Claim { public float Height, Distance; }
        private Dictionary<(int,int),List<Claim>> columns=new Dictionary<(int,int),List<Claim>>();
        private float[] nx,ny,nz;
        private List<(int To,float Cost)>[] adjacency;
        private int lastStart=-1;
        public int NodeCount=>nx==null?0:nx.Length;
        public int StackedColumns {get;private set;}
        public int Version {get;private set;}
        public bool Ready=>lastStart>=0;

        public void Clear(){columns.Clear();building.Clear();nx=ny=nz=null;adjacency=null;lastStart=-1;StackedColumns=0;Version++;}

        // Load the graph once per stage. links(i) yields (target, needsJump).
        public void SetGraph(int count,Func<int,(float X,float Y,float Z)> position,Func<int,IEnumerable<(int To,bool Jump)>> links)
        {
            Clear();
            nx=new float[count];ny=new float[count];nz=new float[count];
            adjacency=new List<(int,float)>[count];
            for(int i=0;i<count;i++){var p=position(i);nx[i]=p.X;ny[i]=p.Y;nz[i]=p.Z;}
            for(int i=0;i<count;i++)
            {
                var list=new List<(int,float)>();
                foreach(var link in links(i))
                {
                    if(link.To<0||link.To>=count||link.To==i)continue;
                    float dx=nx[link.To]-nx[i],dy=ny[link.To]-ny[i],dz=nz[link.To]-nz[i];
                    float cost=(float)Math.Sqrt(dx*dx+dy*dy+dz*dz);
                    if(link.Jump)cost=cost*JumpPenalty+10f;
                    list.Add((link.To,cost));
                }
                adjacency[i]=list;
            }
        }

        // Recompute only when the survivor's nearest node changes. Returns true
        // when the classification may have changed.
        public bool Update(int start)
        {
            int before=Version;
            foreach(int step in UpdateSteps(start)){}
            return Version!=before;
        }
        // Staged (v0.7.84): the whole-stage walk took one 16ms live slice on
        // Abyssal whenever the nearest node changed. Results are built into a
        // second table and swapped in at the end, so IsOffLayer keeps answering
        // from the previous walk meanwhile; an abandoned walk changes nothing.
        public IEnumerable<int> UpdateSteps(int start)
        {
            if(nx==null||start<0||start>=nx.Length||start==lastStart)yield break;
            int count=nx.Length;var graph=adjacency;
            if(distanceBuf.Length<count){distanceBuf=new float[count];doneBuf=new bool[count];}
            var distance=distanceBuf;var done=doneBuf;
            for(int i=0;i<count;i++){distance[i]=float.PositiveInfinity;done[i]=false;}
            building.Clear();buildingStacked=0;
            var queue=new SortedSet<(float D,int N)>();
            distance[start]=0;queue.Add((0,start));
            int work=0;
            while(queue.Count>0)
            {
                if((++work&255)==0)
                {
                    yield return 0;
                    if(adjacency!=graph)yield break; // A new stage graph was loaded meanwhile.
                }
                var top=queue.Min;queue.Remove(top);
                int node=top.N;if(done[node])continue;done[node]=true;
                ClaimColumns(node);
                foreach(var (to,cost) in graph[node])
                {
                    float next=top.D+cost;
                    if(next<distance[to]){distance[to]=next;queue.Add((next,to));}
                }
            }
            var old=columns;columns=building;building=old;
            lastStart=start;StackedColumns=buildingStacked;Version++;
        }
        private Dictionary<(int,int),List<Claim>> building=new Dictionary<(int,int),List<Claim>>();
        private int buildingStacked;
        private float[] distanceBuf=Array.Empty<float>();private bool[] doneBuf=Array.Empty<bool>();

        private (int,int) Column(float x,float z)=>((int)Math.Floor(x/ColumnSize),(int)Math.Floor(z/ColumnSize));

        private void ClaimColumns(int node)
        {
            var columns=building;
            float x=nx[node],y=ny[node],z=nz[node];
            var (minX,minZ)=Column(x-ClaimRadius,z-ClaimRadius);
            var (maxX,maxZ)=Column(x+ClaimRadius,z+ClaimRadius);
            for(int cx=minX;cx<=maxX;cx++)for(int cz=minZ;cz<=maxZ;cz++)
            {
                float dx=(cx+0.5f)*ColumnSize-x,dz=(cz+0.5f)*ColumnSize-z;
                float d=(float)Math.Sqrt(dx*dx+dz*dz);
                if(d>ClaimRadius)continue;
                if(!columns.TryGetValue((cx,cz),out var claims))columns[(cx,cz)]=claims=new List<Claim>(2);
                int same=-1;
                for(int i=0;i<claims.Count;i++)if(Math.Abs(claims[i].Height-y)<=LayerGap){same=i;break;}
                if(same<0){if(claims.Count==1)buildingStacked++;claims.Add(new Claim{Height=y,Distance=d});}
                // A horizontally closer node of the same level refines its height.
                else if(d<claims[same].Distance)claims[same]=new Claim{Height=y,Distance=d};
            }
        }

        // True only where several walkable levels share this column and the
        // point belongs to a level other than the survivor's walk-nearest one.
        public bool IsOffLayer(float x,float y,float z)
        {
            if(lastStart<0||float.IsNaN(x+y+z))return false;
            if(!columns.TryGetValue(Column(x,z),out var claims)||claims.Count<2)return false;
            int best=0;float bestGap=Math.Abs(y-claims[0].Height);
            for(int i=1;i<claims.Count;i++){float gap=Math.Abs(y-claims[i].Height);if(gap<bestGap){bestGap=gap;best=i;}}
            return best!=0;
        }
    }
}

using System;
using System.Collections.Generic;
using SecondChance;
static class WalkableLayerTests
{
    sealed class Graph
    {
        public readonly List<(float X,float Y,float Z)> Nodes=new();
        public readonly List<List<(int,bool)>> Links=new();
        public int Add(float x,float y,float z){Nodes.Add((x,y,z));Links.Add(new List<(int,bool)>());return Nodes.Count-1;}
        public void Link(int a,int b,bool jump=false){Links[a].Add((b,jump));Links[b].Add((a,jump));}
        public WalkableLayerField Field(){var f=new WalkableLayerField();f.SetGraph(Nodes.Count,i=>Nodes[i],i=>Links[i]);return f;}
    }
    public static void Run(Action<bool,string> check)
    {
        // Ground floor y=0 on a 5m grid (x 0..60, z 0..20). A bridge deck at
        // y=15 crosses it along z=10 (x 15..45). The deck reaches the ground
        // only through a long detour far away, as a real ramp elsewhere would.
        var g=new Graph();var grid=new int[13,5];
        for(int x=0;x<=12;x++)for(int z=0;z<=4;z++)grid[x,z]=g.Add(x*5,0,z*5);
        for(int x=0;x<=12;x++)for(int z=0;z<=4;z++){if(x<12)g.Link(grid[x,z],grid[x+1,z]);if(z<4)g.Link(grid[x,z],grid[x,z+1]);}
        var deck=new List<int>();for(int x=15;x<=45;x+=5)deck.Add(g.Add(x,15,10));
        for(int i=0;i+1<deck.Count;i++)g.Link(deck[i],deck[i+1]);
        int far1=g.Add(200,15,0),far2=g.Add(200,0,0);
        g.Link(deck[0],far1);g.Link(far1,far2);g.Link(far2,grid[12,4]);
        var field=g.Field();
        check(!field.IsOffLayer(30,0,10),"before any position is known nothing is dimmed");
        check(field.Update(grid[6,2]),"a new nearest node recomputes the floor field");
        check(!field.Update(grid[6,2]),"the same nearest node does not recompute");
        check(field.StackedColumns>0,"columns under the bridge record two walkable levels");
        check(!field.IsOffLayer(30,0,10) && field.IsOffLayer(30,15,10),"standing on the ground floor dims the bridge above it, not the floor");
        check(!field.IsOffLayer(58,0,2) && !field.IsOffLayer(2,0,2),"single-level open ground away from the bridge is never dimmed");
        check(!field.IsOffLayer(30,2,10),"floor slightly off its node height still matches the survivor's level");
        field.Update(deck[3]);
        check(field.IsOffLayer(30,0,10) && !field.IsOffLayer(30,15,10),"standing on the bridge dims the ground floor below it instead");
        check(!field.IsOffLayer(500,0,500),"areas no ground node reaches are left undimmed");
        check(!field.IsOffLayer(float.NaN,0,0),"invalid points are never dimmed");

        // A hillside: nodes climb 4m per 5m with no stacking; nothing dims.
        var hill=new Graph();int previous=-1;
        for(int i=0;i<12;i++){int n=hill.Add(i*5,i*4,0);if(previous>=0)hill.Link(previous,n);previous=n;}
        var slope=hill.Field();slope.Update(0);
        bool anyDim=false;for(float x=0;x<=55;x+=1)anyDim|=slope.IsOffLayer(x,x*0.8f,0);
        check(!anyDim,"a continuous hillside is one walkable level and is never dimmed");

        // Disconnected upper ledge over the floor: unreachable, so not claimed.
        var split=new Graph();int a=split.Add(0,0,0),b=split.Add(5,0,0),c=split.Add(0,20,0),d=split.Add(5,20,0);
        split.Link(a,b);split.Link(c,d);
        var islands=split.Field();islands.Update(a);
        check(!islands.IsOffLayer(2,20,0) && !islands.IsOffLayer(2,0,0),"levels the survivor cannot reach do not create false stacking");

        // Ledge above a floor reached only by dropping: the floor is the other level.
        var drop=new Graph();int ledge=drop.Add(0,10,0),landing=drop.Add(5,0,0),under=drop.Add(1,0,0);
        drop.Link(ledge,landing,jump:true);drop.Link(landing,under);
        var dropField=drop.Field();dropField.Update(ledge);
        check(!dropField.IsOffLayer(0,10,0) && dropField.IsOffLayer(0,0,0),"from a ledge, the floor reached only by dropping is the other level");
        dropField.Update(under);
        check(dropField.IsOffLayer(0,10,0) && !dropField.IsOffLayer(0,0,0),"from the floor below, the ledge overhead is the other level");
    }
}

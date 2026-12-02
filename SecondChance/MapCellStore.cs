using System;
using System.Collections.Generic;
using System.IO;
namespace SecondChance
{
    // Every grid cell sampled on this stage, kept after the cell leaves the view
    // and saved to a local file per scene (v0.7.124). Built only from the
    // player's own game, never shipped. Each entry carries the hash of the faces
    // it was sampled from, so the live scan validates it: a cell whose faces now
    // hash differently is simply resampled. Pure: no Unity types.
    internal sealed class MapCellStore
    {
        public struct Entry { public ulong Hash; public float[] Heights; public int[] Start; }
        private const int Magic=0x50414D53; // "SMAP"
        // Bump with FloorGrid.SampleFormat or any change to the layout below.
        private const int FileVersion=1;
        private readonly Dictionary<(int X,int Z),Entry> cells=new Dictionary<(int,int),Entry>();
        public string Scene;
        public bool Dirty {get;private set;}
        public int Count=>cells.Count;
        public int Hits,Imports,Verified;
        public void Clear(){cells.Clear();Dirty=false;Scene=null;Hits=0;Imports=0;Verified=0;}
        public bool TryGet(int x,int z,out Entry entry)=>cells.TryGetValue((x,z),out entry);
        public void Put(int x,int z,ulong hash,float[] heights,int[] start)
        {
            if(hash==0||heights==null||start==null) return;
            if(cells.TryGetValue((x,z),out var old)&&old.Hash==hash) return;
            cells[(x,z)]=new Entry{Hash=hash,Heights=heights,Start=start};Dirty=true;
        }
        public void Remove(int x,int z){if(cells.Remove((x,z)))Dirty=true;}
        // The arrays are never changed after sampling, so a snapshot can be
        // written on another thread while the game keeps adding cells.
        public List<KeyValuePair<(int X,int Z),Entry>> Snapshot(){Dirty=false;return new List<KeyValuePair<(int,int),Entry>>(cells);}

        public static void Write(Stream stream,List<KeyValuePair<(int X,int Z),Entry>> entries)
        {
            int side=FloorGrid.Side,count=side*side;
            var w=new BinaryWriter(stream);
            var keep=new List<KeyValuePair<(int X,int Z),Entry>>();
            foreach(var e in entries) if(Valid(e.Value,count,true)) keep.Add(e);
            w.Write(Magic);w.Write(FileVersion);w.Write(FloorGrid.SampleFormat);w.Write(side);w.Write(keep.Count);
            foreach(var pair in keep)
            {
                var e=pair.Value;
                w.Write(pair.Key.X);w.Write(pair.Key.Z);w.Write(e.Hash);
                for(int k=0;k<count;k++) w.Write((byte)(e.Start[k+1]-e.Start[k]));
                w.Write(e.Heights.Length);
                foreach(float h in e.Heights) w.Write(h);
            }
            w.Flush();
        }
        // Replaces the contents; false (and empty) for a file from another
        // version or one that does not parse. Never throws on bad data.
        public bool Read(Stream stream,string scene)
        {
            Clear();Scene=scene;
            int side=FloorGrid.Side,count=side*side;
            try
            {
                var r=new BinaryReader(stream);
                if(r.ReadInt32()!=Magic||r.ReadInt32()!=FileVersion||r.ReadInt32()!=FloorGrid.SampleFormat||r.ReadInt32()!=side) return false;
                int n=r.ReadInt32();
                if(n<0||n>1000000) return false;
                var levels=new byte[count];
                for(int i=0;i<n;i++)
                {
                    int x=r.ReadInt32(),z=r.ReadInt32();ulong hash=r.ReadUInt64();
                    if(r.Read(levels,0,count)!=count) {cells.Clear();return false;}
                    var start=new int[count+1];
                    for(int k=0;k<count;k++) start[k+1]=start[k]+levels[k];
                    int length=r.ReadInt32();
                    if(length!=start[count]) {cells.Clear();return false;}
                    var heights=new float[length];
                    for(int k=0;k<length;k++) heights[k]=r.ReadSingle();
                    var e=new Entry{Hash=hash,Heights=heights,Start=start};
                    if(!Valid(e,count,false)) {cells.Clear();return false;}
                    cells[(x,z)]=e;
                }
                return true;
            }
            catch(EndOfStreamException){cells.Clear();return false;}
            catch(IOException){cells.Clear();return false;}
        }
        private static bool Valid(Entry e,int count,bool writing)
        {
            if(e.Hash==0||e.Heights==null||e.Start==null||e.Start.Length!=count+1||e.Start[0]!=0||e.Start[count]!=e.Heights.Length) return false;
            for(int k=0;k<count;k++){int n=e.Start[k+1]-e.Start[k];if(n<0||n>255) return false;}
            foreach(float h in e.Heights) if(float.IsNaN(h)||float.IsInfinity(h)) return false;
            return true;
        }
        // A scene name as a safe file name.
        public static string FileName(string scene)
        {
            var chars=scene.ToCharArray();var bad=Path.GetInvalidFileNameChars();
            for(int i=0;i<chars.Length;i++) if(Array.IndexOf(bad,chars[i])>=0||chars[i]=='.') chars[i]='_';
            return new string(chars)+".scmap";
        }
    }
}

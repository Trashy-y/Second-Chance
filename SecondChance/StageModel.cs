using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SecondChance
{
    // A stage's solid collision geometry as one triangle model (v0.7.149), made
    // by the model scan from the player's own game and kept only on this PC
    // (BepInEx/cache/SecondChance/Models/<scene>.scmodel). World space, metres.
    // Each part records where it came from:
    //   Mesh      an exact copy of a readable collision mesh
    //   Shape     an exact box, sphere or capsule collider
    //   Visual    the visible model standing in for an unreadable collider of the same size
    //   Probe     rebuilt from dense ray hits on an unreadable collider
    // Pure: no Unity types.
    internal sealed class StageModel
    {
        public enum Kind : byte { Mesh = 0, Shape = 1, Visual = 2, Probe = 3 }
        public sealed class Part
        {
            public Kind Kind; public string Name;
            public int FirstVertex, VertexCount, FirstIndex, IndexCount;
        }
        private const int Magic = 0x444D4353; // "SCMD"
        public const int FileVersion = 2; // v2 (v0.7.150): files are gzip-compressed
        public string Scene = "";
        public readonly List<float> Vertices = new List<float>(); // x,y,z
        public readonly List<int> Indices = new List<int>();
        public readonly List<Part> Parts = new List<Part>();
        public int VertexCount => Vertices.Count / 3;
        public int TriangleCount => Indices.Count / 3;

        private Part open;
        public void BeginPart(Kind kind, string name)
        {
            EndPart();
            open = new Part { Kind = kind, Name = name ?? "", FirstVertex = VertexCount, FirstIndex = Indices.Count };
        }
        public int AddVertex(float x, float y, float z) { Vertices.Add(x); Vertices.Add(y); Vertices.Add(z); return VertexCount - 1; }
        // Indices are relative to the open part's first vertex.
        public void AddTriangle(int a, int b, int c) { int o = open.FirstVertex; Indices.Add(o + a); Indices.Add(o + b); Indices.Add(o + c); }
        public void EndPart()
        {
            if (open == null) return;
            open.VertexCount = VertexCount - open.FirstVertex; open.IndexCount = Indices.Count - open.FirstIndex;
            if (open.IndexCount > 0) Parts.Add(open);
            else { Vertices.RemoveRange(open.FirstVertex * 3, Vertices.Count - open.FirstVertex * 3); }
            open = null;
        }

        public void Write(Stream stream)
        {
            EndPart();
            var w = new BinaryWriter(stream, Encoding.UTF8);
            w.Write(Magic); w.Write(FileVersion); w.Write(Scene);
            w.Write(Parts.Count);
            foreach (var p in Parts)
            {
                w.Write((byte)p.Kind); w.Write(p.Name);
                w.Write(p.VertexCount);
                for (int i = 0; i < p.VertexCount * 3; i++) w.Write(Vertices[p.FirstVertex * 3 + i]);
                w.Write(p.IndexCount);
                for (int i = 0; i < p.IndexCount; i++) w.Write(Indices[p.FirstIndex + i] - p.FirstVertex);
            }
            w.Flush();
        }

        // Null for a file from another version or one that does not parse.
        public static StageModel Read(Stream stream)
        {
            try
            {
                var r = new BinaryReader(stream, Encoding.UTF8);
                if (r.ReadInt32() != Magic || r.ReadInt32() != FileVersion) return null;
                var m = new StageModel { Scene = r.ReadString() };
                int parts = r.ReadInt32();
                if (parts < 0 || parts > 1000000) return null;
                for (int k = 0; k < parts; k++)
                {
                    var kind = (Kind)r.ReadByte(); string name = r.ReadString();
                    m.BeginPart(kind, name);
                    int vertices = r.ReadInt32();
                    if (vertices < 0 || vertices > 50000000) return null;
                    for (int i = 0; i < vertices; i++) m.AddVertex(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    int indices = r.ReadInt32();
                    if (indices < 0 || indices % 3 != 0) return null;
                    for (int i = 0; i < indices; i += 3)
                    {
                        int a = r.ReadInt32(), b = r.ReadInt32(), c = r.ReadInt32();
                        if ((uint)a >= (uint)vertices || (uint)b >= (uint)vertices || (uint)c >= (uint)vertices) return null;
                        m.AddTriangle(a, b, c);
                    }
                    m.EndPart();
                }
                return m;
            }
            catch (EndOfStreamException) { return null; }
            catch (IOException) { return null; }
        }

        // The file on disk is the stream above, gzip-compressed.
        public void Save(string path)
        {
            using (var file = File.Create(path))
            using (var zip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionLevel.Fastest))
                Write(zip);
        }
        public static StageModel Load(string path)
        {
            try
            {
                using (var file = File.OpenRead(path))
                using (var zip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress))
                using (var buffered = new BufferedStream(zip, 1 << 16))
                    return Read(buffered);
            }
            catch (InvalidDataException) { return null; }
        }

        // Streams the parts of a saved model one at a time (v0.7.151, the
        // minimap's loader): only the largest part is held, not the whole file
        // (Sundered Grove is 8M triangles). The arrays are reused between parts;
        // the callback gets vertex floats (x,y,z) and indices relative to the part.
        public static bool LoadParts(string path, Action<Kind, string, float[], int, int[], int> part)
        {
            try
            {
                using (var file = File.OpenRead(path))
                using (var zip = new System.IO.Compression.GZipStream(file, System.IO.Compression.CompressionMode.Decompress))
                using (var buffered = new BufferedStream(zip, 1 << 16))
                    return ReadParts(buffered, part);
            }
            catch (InvalidDataException) { return false; }
        }
        public static bool ReadParts(Stream stream, Action<Kind, string, float[], int, int[], int> part)
        {
            try
            {
                var r = new BinaryReader(stream, Encoding.UTF8);
                if (r.ReadInt32() != Magic || r.ReadInt32() != FileVersion) return false;
                r.ReadString();
                int parts = r.ReadInt32();
                if (parts < 0 || parts > 1000000) return false;
                float[] v = new float[0]; int[] ix = new int[0];
                for (int k = 0; k < parts; k++)
                {
                    var kind = (Kind)r.ReadByte(); string name = r.ReadString();
                    int vertices = r.ReadInt32();
                    if (vertices < 0 || vertices > 50000000) return false;
                    if (v.Length < vertices * 3) v = new float[vertices * 3];
                    for (int i = 0; i < vertices * 3; i++) v[i] = r.ReadSingle();
                    int indices = r.ReadInt32();
                    if (indices < 0 || indices % 3 != 0 || indices > 300000000) return false;
                    if (ix.Length < indices) ix = new int[indices];
                    for (int i = 0; i < indices; i++)
                    {
                        int a = r.ReadInt32();
                        if ((uint)a >= (uint)vertices) return false;
                        ix[i] = a;
                    }
                    part(kind, name, v, vertices, ix, indices);
                }
                return true;
            }
            catch (EndOfStreamException) { return false; }
            catch (IOException) { return false; }
        }

        // Wavefront OBJ, one group per part, for Blender or any 3D viewer.
        public void WriteObj(TextWriter w)
        {
            EndPart();
            var inv = CultureInfo.InvariantCulture;
            w.WriteLine("# Second Chance stage model: " + Scene + " (" + VertexCount + " vertices, " + TriangleCount + " triangles)");
            w.WriteLine("# Unity world space, metres; OBJ x is mirrored so the handedness matches.");
            for (int i = 0; i < Vertices.Count; i += 3)
                w.Write("v " + (-Vertices[i]).ToString("0.###", inv) + " " + Vertices[i + 1].ToString("0.###", inv) + " " + Vertices[i + 2].ToString("0.###", inv) + "\n");
            foreach (var p in Parts)
            {
                w.Write("g " + p.Kind + "_" + Safe(p.Name) + "\n");
                for (int i = p.FirstIndex; i < p.FirstIndex + p.IndexCount; i += 3)
                    w.Write("f " + (Indices[i] + 1) + " " + (Indices[i + 2] + 1) + " " + (Indices[i + 1] + 1) + "\n");
            }
            w.Flush();
        }
        private static string Safe(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) ? c : '_');
            return sb.ToString();
        }
    }
}

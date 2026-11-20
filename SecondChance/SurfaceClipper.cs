using System;
using System.Collections.Generic;

namespace SecondChance
{
    // Clips actual stage triangles to a discovered cell and elevation window.
    // Reused buffers avoid per-face allocations during optional map rebuilds.
    internal sealed class SurfaceClipper
    {
        private readonly List<TerrainContours.Point> a = new List<TerrainContours.Point>(12);
        private readonly List<TerrainContours.Point> b = new List<TerrainContours.Point>(12);
        public IReadOnlyList<TerrainContours.Point> Clip(TerrainContours.Point p, TerrainContours.Point q,
            TerrainContours.Point r, float minX, float maxX, float minZ, float maxZ, float minY, float maxY)
        {
            a.Clear(); b.Clear();
            if (!Finite(p) || !Finite(q) || !Finite(r)) return a;
            a.Add(p); a.Add(q); a.Add(r);
            Plane(0,minX,true); Plane(0,maxX,false);
            Plane(2,minZ,true); Plane(2,maxZ,false);
            Plane(1,minY,true); Plane(1,maxY,false);
            return a;
        }
        private static bool Finite(TerrainContours.Point p) =>
            !float.IsNaN(p.X+p.Y+p.Z) && !float.IsInfinity(p.X+p.Y+p.Z);
        private static float Value(TerrainContours.Point p,int axis) => axis==0?p.X:axis==1?p.Y:p.Z;
        private void Plane(int axis,float boundary,bool greater)
        {
            b.Clear();
            if(a.Count==0) return;
            TerrainContours.Point previous=a[a.Count-1];
            float pv=Value(previous,axis)-boundary;
            bool pin=greater?pv>=0:pv<=0;
            foreach(TerrainContours.Point current in a)
            {
                float cv=Value(current,axis)-boundary;
                bool cin=greater?cv>=0:cv<=0;
                if(cin!=pin)
                {
                    float t=pv/(pv-cv);
                    b.Add(new TerrainContours.Point(previous.X+(current.X-previous.X)*t,
                        previous.Y+(current.Y-previous.Y)*t,previous.Z+(current.Z-previous.Z)*t));
                }
                if(cin) b.Add(current);
                previous=current; pv=cv; pin=cin;
            }
            a.Clear(); a.AddRange(b);
        }
        // Diagnostics: the triangle's height at (x,z) when it covers that column.
        public static bool HeightAt(TerrainContours.Point a, TerrainContours.Point b,
            TerrainContours.Point c, float x, float z, out float y)
        {
            y=0;
            float denominator=(b.Z-c.Z)*(a.X-c.X)+(c.X-b.X)*(a.Z-c.Z);
            if(Math.Abs(denominator)<0.00001f) return false;
            float u=((b.Z-c.Z)*(x-c.X)+(c.X-b.X)*(z-c.Z))/denominator;
            float v=((c.Z-a.Z)*(x-c.X)+(a.X-c.X)*(z-c.Z))/denominator;
            float w=1-u-v;
            if(u<-0.001f || v<-0.001f || w<-0.001f) return false;
            y=u*a.Y+v*b.Y+w*c.Y;return true;
        }
        public static bool Covers(TerrainContours.Point a, TerrainContours.Point b,
            TerrainContours.Point c, TerrainContours.Point p)
        {
            float denominator=(b.Z-c.Z)*(a.X-c.X)+(c.X-b.X)*(a.Z-c.Z);
            if(Math.Abs(denominator)<0.00001f) return false;
            float u=((b.Z-c.Z)*(p.X-c.X)+(c.X-b.X)*(p.Z-c.Z))/denominator;
            float v=((c.Z-a.Z)*(p.X-c.X)+(a.X-c.X)*(p.Z-c.Z))/denominator;
            float w=1-u-v;
            return u>=-0.001f && v>=-0.001f && w>=-0.001f &&
                Math.Abs(u*a.Y+v*b.Y+w*c.Y-p.Y)<2.5f;
        }
    }
}

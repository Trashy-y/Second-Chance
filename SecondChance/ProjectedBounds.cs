using System;
namespace SecondChance
{
    // Orthographic projection is affine: project the three extent axes once,
    // then combine their signs. Opposite corners have the same distance.
    internal static class ProjectedBounds
    {
        public static float Radius(float xx,float xy,float yx,float yy,float zx,float zy)
        {
            double maximum=0;
            for(int signs=0;signs<4;signs++)
            {
                double x=xx+((signs&1)==0?yx:-yx)+((signs&2)==0?zx:-zx);
                double y=xy+((signs&1)==0?yy:-yy)+((signs&2)==0?zy:-zy);
                maximum=Math.Max(maximum,x*x+y*y);
            }
            // Round outward, so a page touching the beam is never lost to
            // floating point differences between the two projection methods.
            return (float)Math.Sqrt(maximum)+0.00001f;
        }
    }
}

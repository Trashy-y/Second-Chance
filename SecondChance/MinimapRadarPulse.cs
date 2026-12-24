using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
namespace SecondChance
{
    // A clockwise radar sweep on the same screen-space clock as the icon echoes:
    // a soft phosphor wedge, no line at its front (it read as a crack in the
    // map; v0.7.299), and an
    // expanding ping ring wherever the beam passes over an item.
    internal sealed class MinimapRadarPulse : MaskableGraphic
    {
        private struct Ring { public Vector2 Position; public float Start; }
        public static bool Soft; // over the floating model a bright wedge looked like a pane of glass
        internal static float TestHead=float.NaN; // the auto-check's "sweepat": the sweep held still
        private const int LeadSteps=8,TrailSteps=28,RingSteps=24,MaxRings=32;
        private const float LeadAngle=0.3f,TrailAngle=0.75f,RingLife=0.9f,RingStart=3f,RingEnd=17f;
        private static readonly Color Phosphor=new Color(0.48f,0.94f,0.82f,1f);
        private readonly List<Ring> rings=new List<Ring>();
        public void Trigger() { SetVerticesDirty(); }
        // Position is in panel coordinates, relative to the map centre.
        public void Ping(Vector2 position)
        {
            if(rings.Count>=MaxRings) rings.RemoveAt(0);
            rings.Add(new Ring{Position=position,Start=Time.unscaledTime});
        }
        private void Update() { SetVerticesDirty(); }
        private static Vector2 Dir(float angle)=>new Vector2(Mathf.Sin(angle),Mathf.Cos(angle));
        private static Color Tint(float alpha){Color c=Phosphor;c.a=alpha;return c;}
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();Rect rect=rectTransform.rect;Vector2 centre=rect.center;
            float now=Time.unscaledTime;
            float head=float.IsNaN(TestHead)?(float)(RadarSweep.Head(now)%(System.Math.PI*2)):TestHead;
            float outer=Mathf.Min(rect.width,rect.height)*0.5f;
            // Start clear of the survivor marker so the beam is not read as the facing direction.
            float inner=outer*0.18f;

            // Phosphor wedge: brightest at the beam, soft on every side.
            int start=mesh.currentVertCount;
            for(int i=-LeadSteps;i<=TrailSteps;i++)
            {
                float t=i<0?-i/(float)LeadSteps:i/(float)TrailSteps;
                Vector2 d=Dir(head-(i<0?-t*LeadAngle:t*TrailAngle));
                float fade=(Soft?0.11f:0.2f)*(i<0?Mathf.SmoothStep(1f,0f,t):(1-t)*(1-t));
                mesh.AddVert(centre+d*inner,Tint(fade*0.2f),Vector2.zero);
                mesh.AddVert(centre+d*outer*0.8f,Tint(fade),Vector2.zero);
                mesh.AddVert(centre+d*outer,Tint(0f),Vector2.zero);
            }
            for(int i=0;i<LeadSteps+TrailSteps;i++)
                for(int k=0;k<2;k++)
                {
                    int a=start+i*3+k;
                    mesh.AddTriangle(a,a+1,a+4);mesh.AddTriangle(a,a+4,a+3);
                }

            // Ping rings: expand and fade from each item the beam just crossed.
            rings.RemoveAll(r=>now-r.Start>=RingLife||now<r.Start);
            foreach(var ring in rings)
            {
                float t=(now-ring.Start)/RingLife;
                float radius=Mathf.Lerp(RingStart,RingEnd,1-(1-t)*(1-t));
                float alpha=0.85f*Mathf.Pow(1-t,1.5f);
                Vector2 p=centre+ring.Position;
                start=mesh.currentVertCount;
                for(int i=0;i<RingSteps;i++)
                {
                    Vector2 d=Dir(i*Mathf.PI*2/RingSteps);
                    mesh.AddVert(p+d*(radius-0.8f),Tint(alpha),Vector2.zero);
                    mesh.AddVert(p+d*(radius+0.8f),Tint(alpha),Vector2.zero);
                }
                for(int i=0;i<RingSteps;i++)
                {
                    int a=start+i*2,b=start+(i+1)%RingSteps*2;
                    mesh.AddTriangle(a,a+1,b+1);mesh.AddTriangle(a,b+1,b);
                }
            }
        }
    }
}

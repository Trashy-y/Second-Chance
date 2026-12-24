using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
namespace SecondChance
{
    // A clockwise radar sweep on the same screen-space clock as the icon echoes:
    // a bright leading edge with a phosphor wedge fading behind it, and an
    // expanding ping ring wherever the beam passes over an item.
    internal sealed class MinimapRadarPulse : MaskableGraphic
    {
        private struct Ring { public Vector2 Position; public float Start; }
        public static bool Soft; // over the floating model a bright wedge looked like a pane of glass
        private const int TrailSteps=28,RingSteps=24,MaxRings=32;
        private const float TrailAngle=0.75f,RingLife=0.9f,RingStart=3f,RingEnd=17f;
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
            float head=(float)(RadarSweep.Head(now)%(System.Math.PI*2));
            float outer=Mathf.Min(rect.width,rect.height)*0.5f;
            // Start clear of the survivor marker so the beam is not read as the facing direction.
            float inner=outer*0.18f;

            // Phosphor wedge: brightest just behind the beam, fading to nothing.
            int start=mesh.currentVertCount;
            for(int i=0;i<=TrailSteps;i++)
            {
                float t=i/(float)TrailSteps;
                Vector2 d=Dir(head-t*TrailAngle);
                float fade=(1-t)*(1-t);
                mesh.AddVert(centre+d*inner,Tint((Soft?0.02f:0.05f)*fade),Vector2.zero);
                mesh.AddVert(centre+d*outer,Tint((Soft?0.09f:0.2f)*fade),Vector2.zero);
            }
            for(int i=0;i<TrailSteps;i++)
            {
                int a=start+i*2;
                mesh.AddTriangle(a,a+1,a+3);mesh.AddTriangle(a,a+3,a+2);
            }

            // Leading edge: a thin line, brighter toward the rim.
            Vector2 dir=Dir(head),side=new Vector2(-dir.y,dir.x)*0.75f;
            Vector2 root=centre+dir*inner,tip=centre+dir*outer;
            start=mesh.currentVertCount;
            mesh.AddVert(root-side,Tint(Soft?0.05f:0.15f),Vector2.zero);mesh.AddVert(tip-side,Tint(Soft?0.22f:0.6f),Vector2.zero);
            mesh.AddVert(tip+side,Tint(Soft?0.22f:0.6f),Vector2.zero);mesh.AddVert(root+side,Tint(Soft?0.05f:0.15f),Vector2.zero);
            mesh.AddTriangle(start,start+1,start+2);mesh.AddTriangle(start,start+2,start+3);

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

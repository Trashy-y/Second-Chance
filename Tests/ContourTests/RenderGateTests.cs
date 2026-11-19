using System;
using SecondChance;
static class RenderGateTests
{
    public static void Run(Action<bool,string> check)
    {
        var gate=new MinimapRenderGate();
        check(gate.ShouldRender(1,2,3,5,0,10f,0.001f),"the first map frame always renders");
        check(!gate.ShouldRender(1,2,3,5,0,10.016f,0.001f),"an unchanged pivot, zoom and scene reuses the last map texture");
        check(!gate.ShouldRender(1.0005f,2,3,5,0,10.03f,0.001f),"sub-tolerance idle jitter does not force a redraw");
        check(gate.ShouldRender(1.01f,2,3,5,0,10.05f,0.001f),"player movement redraws the map");
        check(gate.ShouldRender(1.01f,2,3,12,0,10.06f,0.001f),"a zoom change redraws the map");
        check(gate.ShouldRender(1.01f,2,3,12,1,10.07f,0.001f),"a scene mesh or style change redraws the map");
        check(!gate.ShouldRender(1.01f,2,3,12,1,10.10f,0.001f),"the redraw is not repeated for the same state");
        check(gate.ShouldRender(1.01f,2,3,12,1,10.08f+MinimapRenderGate.MaxInterval,0.001f),"a stale texture is refreshed after the staleness ceiling");
        gate.Invalidate();
        check(gate.ShouldRender(1.01f,2,3,12,1,10.40f,0.001f),"invalidation (key press, map toggled) forces a redraw");
        check(gate.ShouldRender(1.01f,2,3,12,1,1f,0.001f),"a clock that runs backwards (new session) redraws rather than freezing");
        check(gate.Rendered==7 && gate.Skipped==3,"render and skip counters account for every frame");
    }
}

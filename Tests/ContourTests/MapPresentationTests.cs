using System;
using SecondChance;
static class MapPresentationTests
{
    public static void Run(Action<bool,string> check)
    {
        check(!MapPresentation.ReadyForTerrain(1,false,0,false) && !MapPresentation.ReadyForTerrain(0,true,0,false),
            "source scanning and indexing finish before a costly display build can pause their progress");
        check(!MapPresentation.ReadyForTerrain(0,false,12,false) && MapPresentation.ReadyForTerrain(0,false,0,false),
            "ordinary cell completion coalesces into one coherent terrain publication");
        check(MapPresentation.ReadyForTerrain(0,false,12,true),
            "cache backpressure always permits publication so waiting for all cells cannot deadlock");
        check(MapPresentation.RelativeHeight(20)==1 && MapPresentation.RelativeHeight(-20)==-1,
            "interactable height cues distinguish above from below using physical anchor height");
        check(MapPresentation.RelativeHeight(6)==0 && MapPresentation.RelativeHeight(-6)==0 && MapPresentation.RelativeHeight(0)==0,
            "nearby elevations keep neutral icons inside the six-metre band");
        check(MapPresentation.RelativeHeight(float.NaN)==0 && MapPresentation.RelativeHeight(float.PositiveInfinity)==0,
            "invalid target heights cannot produce a misleading directional height cue");
        bool opacityStable=true;
        for(int i=0;i<=1000;i++){
            float weight=i/1000f,localAlpha=0.62f*weight,baseAlpha=MapPresentation.BaseCutawayAlpha(0.62f,weight);
            opacityStable &= Math.Abs(localAlpha+baseAlpha*(1-localAlpha)-0.62f)<0.00001;
        }
        check(opacityStable,"cutaway crossfade preserves total opacity through the feather instead of producing a dark ring");
        check(MapPresentation.BaseCutawayAlpha(0.62f,1)==0 && Math.Abs(MapPresentation.BaseCutawayAlpha(0.62f,0)-0.62f)<0.00001,
            "cutaway keeps the upper center absent and restores the normal outer map opacity");
        check(MapPresentation.ViewZoom(false)==5 && MapPresentation.ViewZoom(true)==12,
            "compact and expanded view states select close and overview zoom together");
        bool cardinals=MapPresentation.TryHeading(0,1,out float n)&&Math.Abs(n)<0.001 &&
            MapPresentation.TryHeading(1,0,out float e)&&Math.Abs(e+90)<0.001 &&
            MapPresentation.TryHeading(0,-1,out float s)&&Math.Abs(Math.Abs(s)-180)<0.001 &&
            MapPresentation.TryHeading(-1,0,out float w)&&Math.Abs(w-90)<0.001;
        check(cardinals,"north-up map arrow points correctly for every cardinal viewing direction");
        check(MapPresentation.TryHeading(2,3,out float a)&&MapPresentation.TryHeading(20,30,out float b)&&Math.Abs(a-b)<0.001,
            "arrow heading follows direction without depending on projection scale or zoom");
        check(!MapPresentation.TryHeading(0,0,out _)&&!MapPresentation.TryHeading(float.NaN,1,out _),
            "vertical-only or invalid aim keeps the previous usable arrow heading");
    }
}

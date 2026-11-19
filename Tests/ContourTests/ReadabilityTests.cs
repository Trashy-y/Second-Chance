using System;
using SecondChance;
static class ReadabilityTests
{
    public static void Run(Action<bool,string> check)
    {
        var own=MapElevation.Emphasis(MapElevation.SurvivorBand);
        check(MapElevation.Band(0)==MapElevation.SurvivorBand && MapElevation.Band(3.9f)==MapElevation.SurvivorBand,"ground within 4m of the survivor is the survivor band");
        bool falling=true;
        for(int d=1;d<=6;d++)
        {
            var nearer=MapElevation.Emphasis(MapElevation.SurvivorBand+d-1);
            var above=MapElevation.Emphasis(MapElevation.SurvivorBand+d);
            var below=MapElevation.Emphasis(MapElevation.SurvivorBand-d);
            falling&=(d<=3?above.Emission<nearer.Emission:above.Emission<=nearer.Emission) && above.Value<=nearer.Value && above==below;
        }
        check(falling,"floor emphasis falls off symmetrically with height distance from the survivor");
        check(own.Emission>=2*MapElevation.Emphasis(MapElevation.SurvivorBand+1).Emission,"the survivor's own height glows at least twice as strongly as its neighbours");
        check(MapElevation.IsFill(MapElevation.FillMaterial) && MapElevation.IsContour(MapElevation.ContourMaterial) &&
            MapElevation.IsDimFill(MapElevation.DimFillMaterial) && !MapElevation.IsContour(MapElevation.DimFillMaterial) &&
            MapElevation.IsDimFill(MapElevation.MaterialCount-1),"fill, contour and dimmed-fill material ranges do not overlap");
    }
}

# All-elevation map and radar pulse — v0.7.16

Baseline: `2d80a32` (tested v0.7.15). Discovery optimization committed separately as `2f3bf0b` before the elevation changes.

## Changes

- `SecondChance/MapDiscovery.cs`: subtract the previous reveal disk row by row. Discovery at 512m no longer rehashes every existing volume. Tests compare the result against full disks across movement, height changes, teleports and radius edits.
- `SecondChance/MapElevation.cs`: 13 material bands at 16m intervals relative to the survivor, clamped at the extreme bands. Vertical map scale is 0.03 versus 0.05 horizontally; icon projection uses the same transform.
- `SecondChance/NativeTerrainContours.cs`: collect terrain throughout the horizontal view footprint with a tall overlap box. Remove the fixed elevation display window from contours and structures. Keep complete-cell publication and cached geometry.
- `SecondChance/TerrainCutaway.cs`: optional all-elevation mode retains deep and high floors. Only confirmed local overhead columns cut roofs. Legacy cutaway behavior remains available for comparison tests.
- `SecondChance/ElevationContext.cs`: upper surfaces more than 24m above the survivor use sparse, world-aligned hatching instead of an opaque fill. Their contours retain their full real elevation. Lower floors stay solid without a depth cutoff. This addresses upper rocks/roofs covering the lower routes.
- `SecondChance/MinimapSurfaceRenderer.cs`: native cells use the height-band materials and the shared vertical scale, retaining unchanged GPU meshes.
- `SecondChance/MinimapRadarPulse.cs`: clipped 0.75-second expanding HUD ring after a completed map update, with a 1.2-second cooldown. No terrain rebuild, generated texture, or new shader lookup is required for animation.
- `SecondChance/MinimapPlayerArrow.cs`: player arrow is drawn in the HUD above terrain so upper layers cannot obscure it.
- `SecondChance/SecondChancePlugin.cs`: connect the above components, create gradient materials with the existing Hopoo shader, stage contour drawing per path, and skip redundant native contour overlap merging.
- `SecondChance/SecondChance.csproj`: assembly version 0.7.16.
- `Tests/ContourTests/Program.cs`, `ContourTests.csproj`: elevation retention, local roof behavior, gradient bands, hatching coverage and frontier discovery checks.
- `Tests/SurfaceRendererTests/Program.cs`, `SurfaceRendererTests.csproj`: deep-floor transform and gradient material assignment checks.

## Verification

Release build: 0 errors, 0 warnings. 86 terrain/discovery/projection checks, 10 cached-renderer checks and 20 radar/retry/lifecycle checks pass (116 total). The renderer/lifecycle checks use engine doubles.

Recovery/radar method comparison against audited v0.7.9 `4185d69` remains exact for UpdateRecovery, OnCharacterDeath, TryAutomaticRetry, GuardRetryButton, RefreshOwnedRadarMarkers and ClearOwnedRadarMarkers. Minimap default remains false and the known shader is unchanged.

Desktop .NET discovery benchmark, 100 successive 8m moves: at 512m, median insertion time decreased from 3.174ms to 0.070ms; p95 from 5.993ms to 0.117ms. This is a local algorithm benchmark, not a Unity frame-time measurement. Discovered volume counts match. Initial disk allocation and hash-table growth still have costs.

The first all-height Titanic Plains build revealed an upper rock obscuring the player/nearby floor. `Verification/elevation-titanic-first.png` records this failed visual check, which prompted the hatching and HUD arrow refinement. Its diagnostic export is retained separately; it is not the final renderer result.

Final refined candidate is installed only in the isolated Thunderstore ContourTest profile. Live checks through Thunderstore reached both Titanic Plains and Abyssal Depths. Titanic Plains: 61,811 native displayed faces, 0.015px icon projection error, worst staged CPU slice 5.8ms. Abyssal Depths: 1,944 native displayed faces plus validated ray fallback, 25/25 visible/known interactables, 0.017px icon error, worst slice 6.5ms. Hatching removes the opaque upper-rock obstruction seen in the first test; the HUD arrow remains visible. A radar pulse was captured in the final Titanic screenshot. F6 hid/restored the panel and all overlays. F8 successfully returned the living survivor from (-83.95, -149.34, -259.58) to the recorded Abyssal stage spawn. Two hearts remained visible throughout. No Second Chance map/visual exceptions were recorded. These slice timings exclude some scan/index work and are not a complete frame-time benchmark; final cave readability feedback is pending. Recovery dependencies still produce upstream version compatibility warnings; no new death-system compatibility claim is made by these map changes.

DLL SHA256: 6E1275F7F405FE26CBBD0162C90BA3911984181E3DFD6BF50983C40A827FC5FC

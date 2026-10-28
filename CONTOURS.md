# v0.7.10 contour build verification

The requested direction is a readable Risk of Rain 2 minimap inspired by cyan terrain contours, with clear objectives. It is deliberately not a literal recreation of the reference artwork.

## Result

The holographic map uses world-height contours from readable collision meshes, stitched and rounded into continuous paths. Major/minor levels use different widths and colors. A faint dark floor fill shows discovered walkable terrain, a yellow arrow marks the survivor, and fog edges remain open. A steeper camera and reduced vertical scale prevent deep cliffs and arches from dominating nearby routes. The panel anchors to the upper left at (24,-170) HUD units, below currency; both compact and expanded sizes grow away from the objective panel.

Minimap/Enabled still defaults to false. Classic reconstruction, existing controls, proven shader, and exception isolation are retained. No recovery/radar method was rewritten for this feature.

## Exact source changes since audited v0.7.9 (4185d69)

| File | Change |
|---|---|
| SecondChance/SecondChancePlugin.cs | Contour config/integration, cyan materials on existing shader, joined ribbons, quiet floors, camera/height changes, HUD relocation/frame, diagnostic JSON/PNG export, version 0.7.10. |
| SecondChance/TerrainContours.cs | New independent triangle slicing, duplicate/overlap handling, connected paths, bounded geometry, simplification and rounding. |
| SecondChance/NativeTerrainContours.cs | New incremental read-only collision-mesh cache, discovered-area mask, elevation/cutaway filtering. |
| SecondChance/SecondChance.csproj | Version 0.7.10; installed game/mod assembly references retained. |
| Tests/ContourTests/ContourTests.csproj and Program.cs | Independent contour regression harness (24 checks). |
| README.md, CONTOURS.md, Verification/* | Controls, build/install details and evidence. |
| dist/SecondChance.dll and SecondChance.pdb | Live-tested experimental binary and symbols. |

`Verification/recovery-source-comparison.json` confirms UpdateRecovery, OnCharacterDeath, TryAutomaticRetry, GuardRetryButton, RefreshOwnedRadarMarkers and ClearOwnedRadarMarkers are identical to 4185d69.

## Build identification

.NET SDK 10.0.402, target netstandard2.1, Release against the installed Risk of Rain 2 1.5.0#1224 assemblies and Dev2 mod dependencies. Final source build: **0 warnings, 0 errors** (`Verification/contour-release-build.log`).

The packaged `dist/SecondChance.dll` is the exact DLL installed and exercised in SecondChance-ContourTest:

`8D0031E3CD294FADD4FFCD38ABD65E67F5B375F238C6C9563EC8042351E84A3F`

The subsequent source verification build hashes to `A410A74C9CE3502865F975F033F1E94A486CBD1CAD1D1F1C57956108D5A77332`. C# sources are unchanged; the SDK embeds the newer Git revision (`0.7.10+eb55e551b4df3b35f1e175803103d240a7045101`) in informational version metadata. The packaged DLL remains the exact live-tested binary.

## Evidence and limits

- 24 contour topology/simplification checks pass; they cover closed/open shapes, exact-height vertices, duplicate and overlapping inputs, negative heights, invalid data, reset, geometry budget, rounding and simplified endpoints. These are algorithm checks, not Unity screenshots.
- 19 existing radar/retry/lifecycle engine-double checks pass.
- Thunderstore Manager launched every successful modded test using the isolated SecondChance-ContourTest profile and a separate in-game profile. Original Dev profiles and source project remain untouched.
- Actual HUD observation showed the map below currency with the objective fully visible on the right. Final RenderTexture capture is `Verification/contour-live.png`; its geometry is from Titanic Plains, not synthetic hills.
- Final terrain export: 36 cached readable collider meshes; 230 rendered paths / 2,666 contour ribbon segments. Throttled rebuild: **11.5 ms, 12.3 ms maximum in that sample**, versus approximately 71 ms in the first native-mesh experiment. Earlier normal gameplay held roughly 60 FPS. No claim is made about every stage or hardware configuration.
- Live ordinary-death retry restored the same checkpoint and consumed the counter. The second retry reached **2/2**; the next defeat logged no retries remaining and removed manual Retry. Hearts reflected the balance. The final post-defeat RenderTexture capture used DebugToolkit respawn/peace only after the natural retry observations; it is not evidence of special-death revival.
- F8 input remained responsive in the final binary; earlier normal-run testing confirmed teleport to the captured stage spawn with minimap enabled. Source recovery comparison and regression tests also pass.
- No Second Chance minimap exception was observed. The native cache and ribbon geometry have explicit resource budgets; very large maps can reach those budgets. Unexplored edges and unreadable collision meshes can still produce incomplete contours. This remains an experimental optional minimap.
- Installed R2API warns that it targets game 1.4.1 while the game is 1.5.0. ReviveAPI logs IL-hook failures for TeamDeathArtifactManager, DoppelgangerInvasionManager and CharacterMaster.IsDeadAndOutOfLivesServer. Full special/void revival compatibility therefore remains unverified; those pre-existing dependency warnings were not hidden or treated as a successful gameplay test.

Filtered live evidence is in `Verification/contour-live.log`. No installed game/mod dependency DLLs are redistributed.

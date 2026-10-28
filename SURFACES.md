# v0.7.12 continuous surface minimap

Experimental, single-player, disabled by default. Start modded play through Thunderstore Mod Manager. Only SecondChance-ContourTest received this DLL; the original Downloads source and Dev profiles are untouched.

## Baselines

- Audited recovery baseline v0.7.9: `4185d69`; original baseline tag at `0ee7e14`.
- Tested v0.7.11: `a45a6ef`, tagged `before-native-surface-map`.
- Initial native-surface candidate preserved before this implementation: `c2463c3`, tagged `before-continuous-surface-gaps`.

## Exact production changes from v0.7.11

| File | Change |
| --- | --- |
| `SecondChance/SurfaceClipper.cs` | New reusable clipping of real triangles to explored cells and height bounds; retains slopes and genuine voids. |
| `SecondChance/TerrainExploration.cs` | New continuous 32m exploration in 12m cells, movement interpolation, teleport discontinuity, stage reset. Terrain discovery no longer depends on missed ray hits. |
| `SecondChance/SurfaceChunkCache.cs` | New staged complete-cell cache, nearest-first requests, retain old completed geometry until replacement is finished, whole-cell budget handling and bounded eviction. |
| `SecondChance/TerrainCutaway.cs` | New same-column paired-floor evidence, with player proximity to lower floor; hillside ranges alone cannot hide terrain. |
| `SecondChance/MapProjection.cs` | New pure UV-aware viewport-to-panel projection, crop/flip/finite/depth/margin handling. Hidden out-of-view icons are not clamped away from their real location. |
| `SecondChance/NativeTerrainContours.cs` | Cache upward collision faces, publish complete chunks, continuous fog mask, exact cutaway clipping, validated fallback underlay, limit structures to 180 strokes and nearby elevation window. |
| `SecondChance/MinimapInteractables.cs` | Stable target-local footprint/support anchors, native ping sprites, actual RawImage UV mapping, independent screen-pixel matrix diagnostics. Moving targets carry anchors with them. |
| `SecondChance/SecondChancePlugin.cs` | Native surface fills with fallback kept underneath, sparse major contours, icon projection in isolated LateUpdate, richer export, corrected escaped heart glyphs, version 0.7.12. |
| `SecondChance/SecondChance.csproj` | Assembly version 0.7.12; installed local assembly references preserved. |

`Tests/ContourTests/ContourTests.csproj` and `Program.cs` link and exercise the new pure production helpers. README and this report document the result; `Verification/continuous-*` records checks, live exports and HUD images. `dist/SecondChance.dll` and `.pdb` contain the tested Release build.

No game geometry or shader is modified. `Hopoo Games/Deferred/Standard` remains the only map shader. Classic mode is retained. F5 does not own map icons. Recovery runs before optional map work; terrain and LateUpdate icon failures disable only the map. Both map and radar defaults remain false, although explicit F6/F5 choices are saved in the test profile config.

## Build and automated checks

- Release: **0 errors, 0 warnings**, `Verification/continuous-build.log`.
- **66** geometry/exploration/cache/cutaway/discovery/projection checks pass, `continuous-tests.log`.
- **19** existing production-method regression checks using engine doubles pass, `continuous-recovery-regression.log`.
- Recovery source normalization versus audited v0.7.9: unchanged `UpdateRecovery`, `OnCharacterDeath`, `TryAutomaticRetry`, `GuardRetryButton`, `RefreshOwnedRadarMarkers`, `ClearOwnedRadarMarkers`; `recovery-source-comparison.json`.
- `git diff --check` passes.
- DLL SHA256: `748492C26DBDF8F7518AD20AD5620946E993511C8A93DB77D1EEFFB1074A0EBB`.

Initial regression invocation lacked DOTNET_CLI_HOME and stopped at the sandbox-protected default .dotnet folder. Rerunning with the workspace-local CLI home produced the passing log above; this was not a code/test failure.

## Live evidence

All runs launched through **Thunderstore Mod Manager → Modded**, with the isolated SecondChanceContourTest game profile and redirected test ProperSave directory. Peace/god mode was enabled before exiting each fresh pod; these visual runs do not test death recovery.

1. Candidate C29D5C647BD83E06CB6819D50C18041A5FDB10D017297BB7BCD090AE71B9E403: forest landing export, 136 complete chunks, 526 native surface faces, 2 markers, maximum projection error 0.012px. `continuous-test1-pod.*` and full HUD PNG.
2. Same candidate on Titanic Plains: 33 complete chunks, 1460 native surface faces, expanded chest projection 0.027px. `continuous-test2-expanded.*`. Teleport to the observed cliff ledge and F8 returned to captured stage spawn; both hearts remained. See `continuous-test2-ledge-hud.png`, `continuous-test2-f8-hud.png`, `continuous-test2.log`. Tall cliff strokes and hillside ceiling evidence prompted the final cutaway correction.
3. Final DLL (hash above), fresh Titanic Plains seed **15167898836423962656**: continuous local slope fill with the rectangular cutaway holes absent in the inspected area; 136 completed chunks, 2105 native surface faces, 127 structure strokes. Full HUD: `continuous-test3-ground-hud.png`, `continuous-test3-chest-hud.png`; RenderTexture and world-anchor JSON: `continuous-test3-chest.*`.
4. Final chest anchor: interaction transform plus nearby supporting terrain at (122.319, 11.897, -210.734), 0.280m above the object's origin and on the nearby slope. Chest projection error **0.0087px**, all visible markers maximum **0.0365px**. These compare the viewport runtime placement with an independent camera matrix and screen-space RectTransform positions; they do not certify every prefab's physical anchor.
5. Buying the chest reduced money from 515 to 490, opened it, and removed its map chest icon. Pod battery panel marker remained; `continuous-test3-opened-hud.png`.
6. F5 on / F6 off retained native radar indicators. F5 off removed them cleanly; F6 on restored the map. `continuous-test3-radar-map-off-hud.png`, `continuous-test3-both-off-hud.png`. Recovery hearts stayed visible. The final isolated run is paused with radar off and the map explicitly on.
7. No Second Chance map/radar/export exception appeared in final `continuous-test3.log`. Existing base-game warnings and installed ReviveAPI/R2API compatibility warnings remain.

The RenderTexture snapshots exclude UI marker overlays. Use HUD screenshots for icon evidence. Earlier `surface-test*` images/logs are pre-correction candidates, not the packaged DLL.

## Limits and remaining live coverage

- Final forced-scan sample: **26.2ms mesh rebuild**, worst 26.2ms over 45 rebuilds. This optional display rebuild still has a noticeable frame cost; complete-cell publication prevents partial geometry but does not eliminate the full Unity mesh upload. Native collision slicing and chunk building are separately throttled to approximately 2ms each per frame, with hard work limits.
- Source cache caps: 100k floor faces, 240k contour segments, 32k structure edges; completed clipped cache 120k faces / 512 chunks; 24k faces per display and per dense cell. Extreme or unreadable geometry falls back or defers whole cells. Missing source collision data cannot be guaranteed gap-free.
- Actual disconnected islands, undiscovered areas and the elevation cutaway intentionally remain empty. Live inspection covers local Titanic Plains slopes and a candidate forest landing, not every stage.
- Raised-platform chest alignment, rotating-camera comparison on a raised structure, and complete underpass traversal are **not yet verified live**. Stacked-floor cutaway/restoration and panel/crop/flip projection are covered by production-helper tests. The attempted cliff teleport did not establish a raised-platform chest case.
- Two ordinary-death retries and special-death revival were not deliberately repeated during these peaceful visual tests. Their audited source is retained and regression tests pass. Installed ReviveAPI still reports three IL hook failures on game 1.5.0#1224; full special-death compatibility remains unresolved, as documented in the baseline audit.

# v0.7.11 isometric map pass

Baseline tag: `before-isometric-interactable-map` at `2ffebdf` (v0.7.10). Implementation commits: `f5b6592`, `c60d007`, `c2a3f96`.

## Exact production changes

- `SecondChance/SecondChancePlugin.cs`: orthographic camera at equal XYZ offsets; equal horizontal/vertical terrain scale in holographic mode; refresh camera on F7; closer default view; upper-left panel retained at (24,-170), below currency; brighter muted blue/teal floors; native structure ribbons; discovered icon integration and stage cleanup; export counts; version 0.7.11 and version-derived startup log. Validated raycast platform rims now remain visible alongside native terrain, because some shipped structures have unreadable collision meshes.
- `SecondChance/NativeTerrainContours.cs`: incremental sharp-edge extraction; bounded per-mesh cache with eviction/revisiting, replacing a permanently saturated cache; fog-clipped structure strokes with a 450-stroke render budget and a 72m elevation range. Existing contour cutaway is retained.
- `SecondChance/StructureEdges.cs`: welded collision triangle boundaries and strong folds; coplanar triangulation diagonals discarded. Geometry is read, never modified in game.
- `SecondChance/MapDiscovery.cs`: persistent visited 8m volumes around the survivor, including height. No distant scanner revelation. Cleared on stage change.
- `SecondChance/MinimapInteractables.cs`: native ping sprites, warm ivory with dark edging; screen projection follows rotation/zoom/resize; scanner-eligible targets only; inactive/opened/destroyed targets removed every 0.5s; independent ownership from F5 and real equipment.
- `SecondChance/SecondChance.csproj`: version 0.7.11; informational version excludes Git revision so an identical source rebuild does not change merely because HEAD moved.

The map remains disabled by default. A profile that previously opted in retains its enabled setting. Disabled maps do no discovery, collider processing, icon refresh or rendering. Existing Hopoo shader is retained.

## Build and checks

Release build against installed game/BepInEx/ReviveAPI assemblies: **0 errors, 0 warnings**. See `Verification/isometric-build.log`.

35 topology, discovery and structure checks pass; 19 existing production-method radar/retry/lifecycle checks pass (engine doubles). See `Verification/isometric-tests.log` and `Verification/isometric-recovery-regression.log`.

Normalized source comparison against audited v0.7.9 confirms unchanged bodies for UpdateRecovery, OnCharacterDeath, TryAutomaticRetry, GuardRetryButton, RefreshOwnedRadarMarkers and ClearOwnedRadarMarkers. See `Verification/recovery-source-comparison.json`.

## Live test record

All launches use Thunderstore Mod Manager, isolated **SecondChance-ContourTest** profile and **SecondChanceContourTest** game profile. Original Downloads source, Dev profiles and original saves remain untouched.

Test 1 loaded v0.7.11, SHA256 `C2BDE136DB6181150C5BD30FCC6EF3F5131BC58BA8CF166C03FC7BB9CBE7C143`. Snow stage: 89 cached meshes / 8,739 contour segments / 239 visible structure strokes / 1 discovered visible interactable. UI objective clearance confirmed. Terrain picture `Verification/isometric-test1.png` showed insufficient floor contrast, prompting the follow-up patch. This intermediate DLL is not the release candidate.

Revised candidate installed and launched for test 2: SHA256 `85D047EDA78362D7BF43E6448FE06451CEDA9A4995A7A1499794CE3325DD715D`.

Test 2 showed stronger floor contrast and recognizable structure edges, but reached 900 structure strokes on a dense stage (147 cached meshes / 31,913 contour segments). Picture: `Verification/isometric-test2.png`. The survivor died during setup before peaceful mode was enabled; DebugToolkit respawn/peace restored it for the terrain export, with the report overlay still active. This is not a successful recovery test. A final readability patch reduces small structure edges (<6m), halves the structure/rim budgets, and skips alternating minor tiers. Test 3 validated that patch as recorded below. Do not interpret the automated checks as complete gameplay coverage. Installed R2API targets game 1.4.1 while this game is 1.5.0; ReviveAPI reports three existing IL-hook failures. Special-death revival remains a dependency compatibility limitation.


## Final candidate and live results

Final tested DLL SHA256: `A1DD76E87A54C1EE032D7CA6E60973EE320D65DA60584EC72560B612563F952C`. The packaged DLL is byte-identical to the DLL loaded for test 3. No configuration that enables the minimap is included.

Test 3 launched through Thunderstore with peaceful mode enabled before leaving the initial pod. On Titanic Plains (stage 2), native collision slicing reached 68 cached meshes / 156,990 cached contour segments; the 450-stroke structure render cap held. Final terrain contained 1,347 floor faces and 140 wall faces. Visited discovery volumes increased from 245 to 694 after moving to a nearby large structure and returning. These are diagnostic geometry counts, not draw-call or frame-time measurements.

- The panel stayed below currency and clear of objectives. Full HUD pictures: `Verification/isometric-test3-chest-opened-hud.png`, `Verification/isometric-test3-final-hud.png`.
- Two nearby native chest symbols appeared with F5 off. Opening the spawned $25 chest removed its icon after refresh; the other chest stayed marked. Export counts changed from 2/2 to 1/1. This directly tests chests; other object types follow the game's scanner eligibility and native ping sprites but have not each been manually exercised.
- F6 hid the map and all map icons, then restored discovery. F5 revealed world indicators while the map was off, and a second F5 removed those indicators. Restoring F6 did not restore the F5 world reveal.
- F8 completed with the map active, including return from (108.12,-150.49,-149.95) to the saved (-56.95,-150.25,-305.18) spawn. Both pink hearts remained visible. Recovery source comparison and 19 regression checks remain passing; special-death revival is not newly certified.
- The game displayed approximately 59–61 FPS at the observed static views with peaceful mode enabled. This does not establish combat performance or worst-case stage timing.
- Blue floor contrast and sparse elevation tiers improved readability. Large structure contours remain dense in overlapping areas and some raycast patches are visibly angular; this is an experimental navigation view, with partial structure coverage for unreadable shipped collision meshes.

Pictures were posted in chat for each live test iteration. `isometric-test3-start.png`, `isometric-test3-titanic.png`, and `isometric-test3-final.png` are terrain RenderTexture exports, which omit the overlaid HUD interactable symbols; the `*-hud.png` pictures include them. `Verification/isometric-test3-live.log` preserves Second Chance and dependency evidence. The isolated test run was left paused in peaceful mode, with F5 off and the experimental map on for inspection.

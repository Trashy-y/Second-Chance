# PAUSED — Second Chance v0.7.17 resume handoff

User explicitly requested pausing after this version is packaged to conserve usage. Do not resume development, restart/control the game, or change files until the user asks to resume. The overall goal is incomplete; do not mark complete from passing unit checks.

## Authoritative state

Repository: C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\outputs\SecondChance
Workspace parent: C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my
Implementation commit: 8df3311 (v0.7.17 floor-cache candidate, diagnostics, currency positioning and scanner regression).
A subsequent packaging commit contains this handoff, current dist artifacts and saved verification outputs. Inspect git log/status rather than assuming an old working tree.
Audited recovery baseline: 4185d69. Previous paused baseline: af5e416; previous implementation: 4ff60eb (v0.7.16).

Final local/dist and installed ContourTest DLL SHA256:
002E24D8F3C27ADD41604F7216D0C1B02949BDE180D033AFF2E1DF0DF1044287

The final DLL was installed with the game process absent. Copying the final PDB into the profile failed twice with 'user-mapped section open'. Do not claim installed symbols match. The matching final PDB is safely in dist and in the archive; replace the profile PDB after its holder releases it on resume. No need to change the DLL to address this. Original Downloads source and other profiles remain untouched.

## User feedback still to resolve

Height colors distinguish elevation well and walls look good. Floors remain mediocre with many holes. High terrain obscures the player's local route/marker. Map must be horizontally centered beneath the visible coin UI. Preserve the larger adjustable reveal, stable detail, smooth movement and readable stage shapes. Every live test must provide a map picture in chat.

## What changed in v0.7.17

NativeTerrainContours.cs:49,130,156 — source batches now publish to SurfaceChunkCache only when pending colliders and the active mesh are finished. Previously every small completed collider restarted the spatial index. The source floor-face limit is now 200,000 instead of 100,000, based on reproduced central-Abyssal cache churn. Other segment/feature/chunk budgets remain. Diagnostics expose retained sources, floor/downward counts, transform determinants, evictions and pending meshes.

SecondChancePlugin.cs:1501 — IncludeCurrencyRect reuses a four-corner array without a per-frame delegate allocation. PositionMinimapUnderCurrency (1511) uses MoneyRoot bounds for horizontal centre and active coin rows for vertical clearance, updating during enabled map work to handle expansion/layout. This still needs a visual check; do not assert perfect alignment yet.

SecondChancePlugin.cs:4219 — on-demand physics floor probes compare actual ground positions/normals with accepted world winding and rendered floor coverage. CurrencyHierarchy (4244) exports descendants and HUD-local corners to diagnose alignment. CCTestPosition (4267) adds solo-only debug command sc_test_position x y z, using TeleportHelper and cancelling velocity, for repeatable comparisons. Do not confuse this test command with the untouched F8 safe-spawn method.

SecondChance.csproj and PluginVersion: 0.7.17. No new terrain shader or camera/cutaway implementation was added. Current tall-wall behavior remains v0.7.16 hatching and confirmed-column roof clipping.

Tests/NativeTerrainTests links the actual native scanner/index/cutaway against deterministic engine doubles. Seven assertions cover >100k source faces (120k), every floor tile covered, no stationary eviction/rescan churn, stable repeated overlap queries, additive source discovery and stage reset. These establish a regression scenario, not Unity performance or complete cave coverage.

## Evidence that changed the diagnosis

Verification/resume-diagnostic-reference-area.json:
At (-83.95,-149.34,-259.58) in Abyssal Depths, BEFORE the cache fix: 758 source evictions; 44 pending sources; 97,594 retained upward source faces; 4,221 displayed faces. 54 of 71 physics-confirmed floors lacked native coverage. Physics and world-winding normals agreed, with determinant 1 for main floors. Therefore the measured issue is cache churn/index starvation, not mirrored-floor rejection at these samples.

Other cave location (-140.65,-138.52,-612.75): no evictions; all 40 floor probes covered in close view; overview 103,259 displayed faces, 132 meshes and 0.015px maximum icon error. See resume-diagnostic-abyssal-close.json and overview.json plus screenshots. This explains why some areas looked good while central areas lost floors.

Verification/resume-diagnostic-first.log incidentally exercised the regular retry limit while controls were interrupted: consumed 1/2, consumed 2/2, then 'No retries remaining. Run ends.' Special-death compatibility remains unproven; existing R2API/ReviveAPI game-version/hook warnings persist. v0.7.16's older live F8 evidence remains in ELEVATION.md/Verification.

Live verification of the actual floor-cache fix was NOT completed. v0.7.17 was launched through Thunderstore, but user stopped Computer Use with physical Escape twice. User then requested packaging and pausing. Last read-only process check found no Risk of Rain 2 process. Do not assume the game is still open or a particular stage/location on resume.

## Validation and preserved systems

Final Release build: 0 warnings, 0 errors against local game/mod assemblies.
123 checks pass: 86 contour/discovery/projection + 10 cached renderer + 20 radar/retry/lifecycle + 7 native scanner. Saved outputs: Verification/floor-cache-*-tests.txt.
work/verify-recovery-source.py: six methods match 4185d69 — UpdateRecovery, OnCharacterDeath, TryAutomaticRetry, GuardRetryButton, RefreshOwnedRadarMarkers, ClearOwnedRadarMarkers.

Preserve F8 safe-stage teleport and velocity cancel; ReviveAPI special/void recovery and 3s invulnerability; exactly two regular retries/run via ProperSave/RetryButton and pink hearts; solo use; independent reversible F5 owned native radar. Map remains off by default. Preserve Hopoo Games/Deferred/Standard. Optional map errors stay isolated from recovery. Do not rewrite recovery in response to these floor/culling issues.

## Resume steps

1. Read this and FLOOR-CACHE.md; inspect Git, dist/installed hashes, process/log state. Replace profile PDB when unlocked; keep DLL/hash correspondence recorded.
2. Launch only Thunderstore Mod Manager -> SecondChance-ContourTest -> Modded. Never launch the game exe directly. Load the isolated ProperSave checkpoint if still available; otherwise start a test run and use next_stage dampcavesimple. Enter god 1; no_enemies 1 explicitly. Exit any pod promptly so existing safe-spawn capture remains valid.
3. F6 enable if needed. Use sc_test_position -83.95 -149.34 -259.58. Allow staged collider/index work to settle. Run sc_export_contours, copy JSON/PNG/log into Verification and capture the full HUD map picture for chat. Compare source evictions, pending sources and ground coverage against the failing reference-area JSON. Test close + F9 overview, movement and repeated revisits. If 200k/other budgets still churn, diagnose each budget and source working set; do not simply declare success or keep raising limits blindly.
4. Inspect the new currencyHierarchy descendant rectangles and HUD-local corners. Align to the actual visible currency background/row if MoneyRoot still has padding. Validate both compact/expanded F11 and HUD layout changes.
5. Address high native walls AFTER restoring floor coverage. Existing NativeTerrainContours.BuildVisibleContours and VisitVisibleStructures still lack camera-facing cutaway; legacy HideMinimapWallAt exists but is not applied to them. Preserve lower floors and adjacent slopes. Avoid global height caps or rebuilding all terrain just to follow yaw.
6. A possible design considered but NOT implemented: a small camera-aligned lower-route inset composited softly around the player marker, using a narrow secondary camera with a horizontal oblique clip plane and existing UI material. It could expose floors without yaw-triggered full-mesh rebuilds. This is only a candidate idea, requires clipping/projection/performance proof and no unsupported shader. Prefer a simpler approach if equally effective; do not mistake it for an accepted implementation.
7. Verify cliff lower routes, recognizable Titanic Plains structures and tight Abyssal passages; show pictures each live test. Check interactable registration, F6/F8, retained detail and walking stutter. Ask for visual feedback before claiming final readability. Update reports, built dist, installed DLL, hashes, Git and package.

## Environment / commands

Test profile:
C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest
Plugin: BepInEx\plugins\SecondChance\SecondChance.dll/.pdb
Config: BepInEx\config\com.secondchance.ror2.cfg
Log: BepInEx\LogOutput.log
Exports: BepInEx\SecondChance-contour-snapshot.json/.png (PNG is raw map texture; full HUD screenshots include icons/arrow/pulse).
ProperSave data redirects to workspace work\contour-game-profile\saves.

From workspace parent:
$env:DOTNET_CLI_HOME=Join-Path (Get-Location) 'work/dotnet-home'
$env:MSBuildEnableWorkloadResolver='false'
dotnet build outputs/SecondChance/SecondChance/SecondChance.csproj -c Release --no-restore
dotnet run --project outputs/SecondChance/Tests/ContourTests/ContourTests.csproj -c Release --no-restore -- work/contour-preview
dotnet run --project outputs/SecondChance/Tests/SurfaceRendererTests/SurfaceRendererTests.csproj -c Release --no-restore
dotnet run --project outputs/SecondChance/Tests/NativeTerrainTests/NativeTerrainTests.csproj -c Release --no-restore
& outputs/SecondChance/Tests/RunRegression.ps1
Python: C:\Users\evolu\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe

Computer use skill: C:\Users\evolu\.codex\plugins\cache\openai-bundled\computer-use\26.1023.51421\skills\computer-use\SKILL.md (read guidance/confirmations). Use node_repl + @oai/sky, fresh returned app/window objects, one input then fresh observation. Minimized game may capture another app: activate game and refresh, never act on unrelated/Codex UI. Respect input guard and physical Escape. User control authorization existed, but pause supersedes it until explicit resume. No new subagents authorized.

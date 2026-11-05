# Second Chance — AI agent handoff

Revised November 5, 2026. Operational context for the next agent; beginner tutorials and repeated history have been removed. Read supporting evidence only when needed for the selected task.

## State, authority and invariants

- **Polish goal paused and incomplete.** This documentation task does not resume implementation or testing. The previous functional goal was accepted complete at v0.7.30.
- Source/candidate/last verified installed build: **v0.7.32**, experimental. November 5 read-only inspection found matching DLL hashes and no running game. Reobserve state on resume; October game location, cheats and saves are historical.
- Git implementation/evidence checkpoint: `61f7b04` / `polish-v0.7.32-weekly-pause`; original November documentation: `19c5415`. Inspect current HEAD/status before editing and preserve a baseline.
- Single-player only. Preserve F8 safe-spawn teleport, special/void revival with 3s protection, exactly two shared automatic/manual regular-death retries per run, and two pink HUD hearts. Do not rewrite recovery for map polish. Keep recovery before optional visuals and isolate map failures.
- Preserve **`Hopoo Games/Deferred/Standard`** shader. A previous unsupported shader broke initialization and F8.
- Prior authorization covers Thunderstore test launches, normal restarts and controls **when development is resumed**. Read the current Computer Use skill; respect new Escape, input guards and contrary directions. Prefer user-controlled gameplay when practical.
- Show a **full HUD/minimap screenshot in chat for every live test/stage checkpoint**, captioned with build, stage, view and change; preserve before/after evidence. Terrain exports alone omit final icons/compositing.
- At **10% weekly usage remaining**, consult the user as requested, save comprehensive state/evidence/hashes/backups and a Git checkpoint, then pause if incomplete. Check actual quota; do not assume renewal. Old one-shot automation was recorded deleted after firing; no new unattended schedule without a request.

## File locations

Aliases below are absolute. Workspace and repository both have `work` folders; ProperSave uses the **workspace** one.

```text
WORKSPACE = C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my
REPO      = C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\outputs\SecondChance
PROFILE   = C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest
GAME      = C:\Program Files (x86)\Steam\steamapps\common\Risk of Rain 2
SAVES     = C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\work\contour-game-profile\saves\ProperSave\Saves
```

| Purpose | Path using aliases |
|---|---|
| Maintained project, no `.sln` | `REPO\SecondChance\SecondChance.csproj` |
| Source / Release output | `REPO\SecondChance\*.cs` / `REPO\SecondChance\bin\Release\netstandard2.1` |
| Preserved current DLL/PDB | `REPO\candidates\v0.7.32` |
| **Stale distribution v0.7.21** | `REPO\dist` — do not deploy as latest |
| Installed DLL/PDB destination | `PROFILE\BepInEx\plugins\SecondChance` |
| Second Chance / ProperSave configs | `PROFILE\BepInEx\config\com.secondchance.ror2.cfg` / `com.KingEnderBrine.ProperSave.cfg` in the same directory |
| Log / dependency inventory | `PROFILE\BepInEx\LogOutput.log` / `PROFILE\mods.yml` |
| Local game references | `GAME\Risk of Rain 2_Data\Managed` |
| Tests / evidence / ignored scratch | `REPO\Tests` / `REPO\Verification` / `REPO\work` |

Other verified locations:

- Historical original: `C:\Users\evolu\Downloads\SecondChance-v0.1.0-rollback\SecondChance-Starter\SecondChance\SecondChance.csproj` (audit found v0.7.9 despite folder name). Older starter: `C:\Users\evolu\Documents\SecondChance`. Do not edit these.
- Steam progression saves: `C:\Program Files (x86)\Steam\userdata\323620366\632360\remote\UserProfiles`. Distinct from ProperSave BINs; Thunderstore profiles do not guarantee progression-save isolation.
- Visual Studio: `C:\Program Files\Microsoft Visual Studio\18\Community`; SDK: `C:\Program Files\dotnet\sdk\10.0.402`.
- Python: `C:\Users\evolu\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe`.
- Other profiles: `Default`, `reAL`, `SecondChance-Dev`, `SecondChance-Dev2`. Leave untouched; project defaults to **Dev2 for compile references**, not installation.

## Behavior and saved configuration

Plugin GUID `com.secondchance.ror2`. F8 records safe ground after ~0.30s grounded within 30s of observing the stage, teleports a living survivor and clears motor velocity; UI focus suppresses input. Revival selects VoidDeath or fatal damage ≥ prior health when prior health is ≥90%; this is a heuristic. Retry guard persists run seed/count, shares manual/automatic clicks, increments before invocation and waits up to 15s for automatic eligibility.

| Control | Current behavior |
|---|---|
| F5 | Independent native world radar; clean up only owned markers. |
| F6 | Map toggle; off means no map scanning/processing/rendering. **Default ON** supersedes original default-off request. |
| F7 / F10 | Legacy outline comparison / filled-surface debug toggle; leave surfaces on normally. |
| F9 or F11 | Same combined compact/close ↔ expanded/zoomed-out toggle; size 220/336, zoom 5/12. |
| `[` / `]` | Reveal radius ±64m, range 64–512m, default 256m. |

Map is circular/translucent, north-up (+Z north, +X east), centered above right equipment slot, with rotating aim arrow. Main texture 512²; local cutaway 256² spans half the panel. Terrain persists/updates during movement; eight-second sweep affects **interactable discovery/fade only**, with 0.75s hold and 3.5s total return. Physical anchors/projected icon positions must remain accurate; opened/ineligible objects disappear. Discovery is radius-limited horizontally and ~32m vertically.

Shared player-relative terrain/icon palette: violet→blue→cyan→teal→lime→amber→coral, 13 bands, height knots 4/10/20/36/60/96m; chevrons beyond ~6m. Preserve real voids, lower routes, slopes and detail; do not invent bridges or delete floors by Y threshold.

November 5 saved state: map ON, F5 ON (source F5 default false), radius256, contour interval4, scan interval0.55s, max retries2, `UsedRetries=0`, `RunSeed=5075751066572716445`. ProperSave: cloud=false, resilient=true, root `WORKSPACE\work\contour-game-profile\saves`, with appended `ProperSave\Saves`. Live BINs were `8cf8b316-1433-440f-a1b9-4dd7536b797e.bin` (Oct29) and newer `f19d4c8c-8362-4c5d-8c0f-1a83a2838007.bin` (Oct30). Old backups lack newer state; identify intended run before restoration. Last historical log reports game `1.5.0#1224`, not a fresh November launch.

## Build, dependencies and deployment

Plugin target **netstandard2.1**, tests **net10.0**. Do not retarget plugin to match SDK/tests. Local game/BepInEx/ReviveAPI references use `Private=false`; restore does not fetch game assemblies.

| Dependency / package | DLL relative to PROFILE |
|---|---|
| BepInExPack5.4.2122, core assembly5.4.21.0 | `BepInEx\core\BepInEx.dll` |
| Revive_API1.3.4 — hard dependency | `BepInEx\plugins\Brynzananas-Revive_API\ReviveAPI.dll` |
| ProperSave3.1.2 — soft load dependency, needed for retries | `BepInEx\plugins\KingEnderBrine-ProperSave\ProperSave\ProperSave.dll` |
| RetryButton1.0.2 — soft load dependency, needed for retries | `BepInEx\plugins\Goorakh-RetryButton\RespawnButton\RespawnButton.dll` |
| RiskOfOptions2.8.6 — optional | `BepInEx\plugins\Rune580-Risk_Of_Options\RiskOfOptions\RiskOfOptions.dll` |
| DebugToolkit3.24.0 — optional test tools | `BepInEx\plugins\IHarbHD-DebugToolkit\DebugToolkit.dll` |

See `mods.yml` for supporting R2API/patchers; preserve known versions during comparisons. Aerolt/Rebindables were disabled. Package and DLL assembly versions differ.

Build instructions, not a claim of a new build in this documentation revision:

```powershell
$repo = 'C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\outputs\SecondChance'
$profile = 'C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest'
$managed = 'C:\Program Files (x86)\Steam\steamapps\common\Risk of Rain 2\Risk of Rain 2_Data\Managed'
Set-Location -LiteralPath $repo
$env:DOTNET_CLI_HOME = Join-Path $repo 'work\dotnet-home'
$env:MSBuildEnableWorkloadResolver = 'false'
dotnet build .\SecondChance\SecondChance.csproj -c Release "-p:GameManagedDir=$managed" "-p:ModProfileDir=$profile"
if ($LASTEXITCODE -ne 0) { throw 'Build failed; do not deploy.' }
```

Run appropriate checks after changes (restore assets as needed):

```powershell
.\Tests\RunRegression.ps1
.\Tests\RunRadarUiTests.ps1
dotnet run --project .\Tests\ContourTests\ContourTests.csproj -c Release -- .\work\contour-preview
dotnet run --project .\Tests\NativeTerrainTests\NativeTerrainTests.csproj -c Release
dotnet run --project .\Tests\SurfaceRendererTests\SurfaceRendererTests.csproj -c Release
& 'C:\Users\evolu\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe' .\Tests\VerifyRecoverySource.py
```

Fixtures substitute engine objects; they do not prove Unity appearance, GPU cost or save reloads. Python audit compares six recovery/F5 methods with `4185d69`; review intentional changes rather than silently replacing its baseline.

Deploy/rollback procedure:

1. Quit normally and confirm no game process. Back up installed DLL/PDB, both configs and all current checkpoint BINs **outside plugins**.
2. Preserve successful output under a new versioned candidate; update both csproj Version and PluginVersion for a new version. Never overwrite old candidates with different bytes.
3. Copy only matching `SecondChance.dll/.pdb` into the installed destination above. Verify SHA256 and recursively check for duplicates. Build does not auto-deploy; do not copy game/dependency DLLs.
4. Launch **Thunderstore → Risk of Rain 2 → SecondChance-ContourTest → Modded**. Verify fresh `Loading [Second Chance <version>]` log; disk hash alone does not prove runtime loading.
5. For rollback use a preserved pair. Restore saves separately, only with matching run-seed/retry state and backups of newer files; leave Steam XMLs untouched.

Verified candidate32/installed DLL SHA256: `4594063AC56286F91A450C38B5E52B931F9973624F4CE0FBFB35C194EB835281`.
Matching candidate32 PDB SHA256: `854C84EB884FEEF85060398A4A7C97CD05E1232E3226DBC00EEAD9E57E15BFF7`.

## Code navigation

Files under `REPO\SecondChance`; inspect actual implementation before patching.

| Area | Files / entry points |
|---|---|
| Lifecycle/recovery/F5/HUD/legacy raycasts | `SecondChancePlugin.cs`: `UpdateRecovery`, `OnCharacterDeath`, `CanReviveForTesting`, `OnReviveStarted`, `GuardRetryButton`, `TryAutomaticRetry`, `RefreshOwnedRadarMarkers`, `ClearOwnedRadarMarkers` |
| Profiling | `SecondChanceProfiling.cs` (partial plugin), `FrameTimingCapture.cs` |
| Native scanning/cell publication | `NativeTerrainContours.cs`, `SurfaceChunkCache.cs`, `SurfaceClipper.cs` |
| Floor pages/bands/edges | `MinimapSurfaceRenderer.cs`, `StructureEdges.cs`, `TerrainContours.cs` |
| Cutaway/local camera | `TerrainCutaway.cs`, `ElevationContext.cs`, `MinimapRouteWindow.cs` |
| Palette/projection/discovery | `MapElevation.cs`, `MapPresentation.cs`, `MapProjection.cs`, `ProjectedBounds.cs`, `MapDiscovery.cs`, `TerrainExploration.cs` |
| Compositing/frame/beam/arrow | `MinimapSweepImage.cs`, `MinimapRadarFrame.cs`, `MinimapRadarPulse.cs`, `MinimapPlayerArrow.cs` |
| Icons/elevation/echo | `MinimapInteractables.cs`, `MinimapElevationBadge.cs`, `RadarSweep.cs`, `RadarIconEcho.cs` |
| Retained comparison infrastructure | `RadarDiscovery.cs`, `MinimapSurfaceSweep.cs`; names do not imply terrain is currently sweep-culled |

Pipeline: explored volume → bounded collision indexing → complete12m cells → 4×4-cell pages → height-clipped floor meshes → tilted north-up main/registered route cameras → circular HUD and physical icon projection. Retain completed data during replacement; source/index/cache/upload queues are separate. Version32 skips underside/vertical faces for **edge welding**, preserving upward floors. Retain legacy raycasts for fallback/cutaway/comparison; avoid reactivating full-mesh rebuilds. Historical private `ChestRevealer.RevealedObject` compile fix must remain; `using static` cannot fix accessibility.

## Outstanding tasks, in recommended order

1. **Expanded Abyssal performance.** Historical off/compact/expanded means16.76/17.10/18.92ms; expanded p95/p99=33.35/33.37ms. Optional visual CPU1.87/2.40ms compact/expanded. Settled snapshot: ~198,902 upward source faces,217,210 displayed faces,344 meshes,40 monsters. Investigate `MinimapRouteWindow.Render`: UI dirtying plus synchronous `camera.Render()` every enabled frame. Redundant-work reduction is **proposed, not implemented**. Caching must invalidate for terrain uploads/transforms, camera/projection/zoom, height/material colors, F6/F7, scene reset/recreation; measure main-camera/GPU too. Do not freeze movement or sacrifice quality.
2. **Moving floor/cutaway fidelity.** User accepted improvements but reported startup triangles, gaps, clutter and ambiguous lower paths. Validate cold/settled walking, climbing, cliffs, overhangs and revisits in both views. Point probes/empty queues cannot prove complete readable floors. Preserve genuine gaps and lower levels; the tilted camera makes blindly removing reverse faces unsafe.
3. **First-stage retry failure.** Regular Blind Pest death51s into snowyforest left Retry disabled and timed out15s; no retry consumed. ProperSave3.1.2 `Saving.StageOnStageStartGlobal` skips `Loading.FirstRunStage`; RetryButton needs `Loading.CurrentSave`. Later stages saved normally. Inspect initial scene/RNG/checkpoint ordering before a bounded fix; never force null-save reload, use another run, fake stage counts or bypass allowance. Evidence: `Verification\v0732-first-stage-no-save.log`, `v0732-first-stage-dependency-evidence.txt`. Fresh later checkpoint reload/exhaustion, special revival/protection and F5 cleanup also remain pending.
4. **Realistic loop acceptance.** Complete moving combat/looting with representative leveling/items, stage/time/difficulty, enemies/interactables and teleporter/boss load, both views. Include Titanic Plains (`golemplains`) and layered Abyssal (`dampcavesimple`); stage6 entry strengthens actual-loop evidence. Preserve icon anchors.
5. **Release cleanup after validation.** Reconcile historical README/control/version text, promote validated candidate to dist, record final hashes/package metadata. Backup ZIPs are not release packages. No public upload authorized; exclude game DLLs, personal saves/logs/development artifacts from eventual packaging.

## Evidence and test operations

Historical32 Release:0 warnings/errors;142 contour,21 native,20 regression checks. UI15 last run31; renderer25 last run27. Live F8 passed32 Sky Meadow; F5/void revival not freshly retested32.

Oct29 five-stage data used debug transitions, calibrated time, six added items/stage and protected level-one Commando with natural spawning often capped40. **Stationary simulation, not completed ordinary loop; stage6 never entered.**

| Scene / stage | Items | Mean frame ms off/compact/expanded | Ground probes |
|---|---:|---|---:|
| village /1 | 6 | 16.67/16.68/16.70 | 66/66 |
| goolake /2 | 12 | 16.67/16.67/16.70 | 32/32 |
| frozenwall /3 | 18 | 16.70/16.70/16.71 | 26/26 |
| dampcavesimple /4 | 24 | 16.76/17.10/18.92 | 71/71 |
| skymeadow /5 | 30 | 16.68/16.70/16.71 | 80/80 |

Most samples were capped; no headroom claim. Sampled icon errors0–0.01874px are not universal pixel proof. Pair equivalent position/load/build; avoid screenshots/builds/packing/repeated tool activity during timed windows. Optional callback CPU excludes automatic main-camera/full GPU cost. Attribute historical compatibility/pool/addressable warnings by actual stack.

F2 console commands in established setup (unique labels; back up before altering runs):

| Command | Purpose |
|---|---|
| `sc_export_contours` | PROFILE\BepInEx\SecondChance-contour-snapshot.json/.png; raw PNG lacks HUD/icons. |
| `sc_load_state label` | Stage/time/difficulty/inventory/enemies/interactables/view/queues. |
| `sc_profile_frames label` |120warmup+1,200sample frames; console closed, foreground quiet. |
| `sc_profile_views label` / `sc_profile_views cancel` | Off/compact/expanded,12s settling each, restores original state; ~105s at observed FPS. |
| `sc_test_position -83.95 -149.34 -259.58` | Historical central Abyssal reference, scene-specific. |
| `sc_clear_minimap`, `sc_floor_contrast 0.25` | Cold-start reset / debug emission comparison0–0.5. |
| `god 1` / `god 0`, `no_enemies 0` / `no_enemies 1` | Protection on/off; natural spawning enabled/disabled. Reverify after launch. |
| `random_items 6`, `fixed_time 1500`, `next_stage dampcavesimple` | Simulation tools; not ordinary progression. |

Triage: wrong build→profile/hash/duplicates/fresh log; references→overrides/dependency nesting; F8→alive/UI/safe spawn; missing map→F6/F7/F10 and MINIMAP/VISUALS logs; gaps→source/index/cell/page queues versus real voids; saves→custom root/first-stage skip. Copy logs before relaunch overwrites them.

## Archives and deeper records

Under `WORKSPACE\outputs`: `SecondChance-v0.7.32-polish-checkpoint.zip`, `SecondChance-v0.7.32-full-history.bundle`, `SecondChance-v0.7.32-backup-checksums.json`, `RESTORE-SecondChance-v0.7.32.md`. They predate November documentation/newer save state. Verify checksums and restore into a **new directory**, not over maintained source.

Git baselines: `0ee7e14`/`baseline-v0.7.9`, `4185d69`/`audited-v0.7.9`, `baseline-polish-v0.7.30`, palette/view `b1dc3d8`, implementation/profiling `9b7a400`.

- [POLISH-HANDOFF.md](POLISH-HANDOFF.md): detailed October implementation/investigations; historical runtime state.
- [POLISH-RESULTS-v0732.md](POLISH-RESULTS-v0732.md), [summary.json](Verification/v0732-stage-matrix/summary.json), `Verification\v0732-stage-matrix\{scene}`: reports, exports, HUD pictures.
- [Session notes](POLISH-SESSION-2026-10-29.md), [v30 details](RESUME-0730.md), [original audit](AUDIT.md): earlier decisions.
- `Verification\checkpoint-polish-session-start`, `checkpoint-v0732-weekly-pause`, stage-matrix folders: matching historical save/config/log snapshots.

**First action after explicit resume:** reobserve source/config/process/saves/quota; preserve current state/Git baseline; select one outstanding issue above. Then bounded patch → appropriate checks → candidate/hash → deployment → comparable live evidence → update handoff with exact changes and remaining requirements. Do not declare completion without requirement-by-requirement evidence.

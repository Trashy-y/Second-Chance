# Second Chance: complete beginner and developer handoff

Prepared November 5, 2026. This guide explains Risk of Rain 2, modding, the Second Chance code, the files on this PC, building and installation, testing, and unfinished work. No previous game, C#, or modding knowledge is assumed.

**Working version: v0.7.32, experimental. The development goal remains paused and incomplete.** This documentation request does not resume game testing or development.

## Contents

1. Start here and current status
2. Game, mod, and vocabulary
3. Where the files are
4. Loader and dependencies
5. Controls and configuration
6. How the code works
7. Open, build, and check the project
8. Install and launch
9. Test and collect evidence
10. Current issues and remaining work
11. Troubleshooting
12. Git, backups, restoration, and another PC
13. Resume checklist and references

## 1. Start here and current status

- Edit the maintained project under **`outputs\SecondChance`**, not a historical Downloads copy.
- Launch tests through **Thunderstore Mod Manager → Risk of Rain 2 → SecondChance-ContourTest → Modded**. Ordinary Steam Play or opening the executable is not the established modded launch procedure.
- The installed DLL matches preserved **candidate v0.7.32**. **`dist\SecondChance.dll` is still v0.7.21**. Copying `dist` downgrades the test build.
- Saving C# source does not update the game. You must **build → copy the DLL/PDB → restart through Thunderstore**. This project does not automatically deploy its build output.
- Quit the game normally before replacing DLLs or restoring saves/configuration. Keep backup DLLs outside the profile's `BepInEx\plugins` tree, where they could otherwise load as duplicates.
- The mod is designed for **local single-player**. Multiplayer is outside its supported scope.
- Preserve working recovery and the known shader. Minimap errors must not prevent F8, revival, or retries.
- The minimap now defaults **ON for new configurations**, following the user's later instruction. The original request to default it off is historical. F6 still completely disables map work.
- Expanded Abyssal performance, moving-floor validation, and the first-stage checkpoint/retry limitation remain unfinished.

### What was checked November 5

The source still declares v0.7.32. Git was at `61f7b04` before this guide. The installed DLL and candidate32 hashes match. No `Risk of Rain 2` process was found during the read-only inspection. The saved config currently has map ON, F5 radar ON, radius 256m, UsedRetries 0, and run seed `5075751066572716445`.

These settings differ from the October 29 pause snapshot. A second ProperSave file was written October 30. **Do not assume the old open game, cheats, survivor location, seed, or retry state still describes today's state.** No new game launch, build, deployment, or gameplay test was performed to prepare this guide. The historical mod goal remains paused.

## 2. Game, mod, and vocabulary

### Risk of Rain 2 in plain language

Risk of Rain 2 (RoR2) is a 3D action game made with Unity. You control a survivor, fight enemies, collect items that change your abilities, activate a teleporter, and progress through levels. Difficulty increases as the attempt continues. A **run** is one attempt; a **stage** is one level within it. Death can end a solo run.

The **HUD** is the interface over the game: health, currency, objectives, skills, equipment, and this mod's hearts/map. **Equipment** is a separate usable item with its own slot. **Interactables** are things you use in the world, such as chests, shrines, printers, and teleporters. The game's **Director** manages enemy/interactable spawning budgets. A **loop** returns progression to earlier stage groups; this project requests at least five stages of validation, with stage-six entry useful proof of progression.

### Second Chance's features

1. **F8 unstuck teleport:** records the first safe stage-start position, then returns a living survivor to it and clears motor velocity. Current code needs about 0.30 seconds continuously grounded within 30 seconds of observing the stage. F8 cannot use a position that was never recorded and ignores input while the UI has focus.
2. **Special/void death revival:** selects ReviveAPI when the death has the explicit VoidDeath flag or looks like a one-shot from at least 90% health with damage at least the prior health. The revived body gets three seconds of hidden invulnerability. This is a heuristic, not perfect knowledge of every attack.
3. **Two ordinary-death stage retries per run:** ProperSave provides a checkpoint; RetryButton provides reload UI; Second Chance guards both automatic and manual clicks with one saved counter. Two pink HUD hearts show the balance. Reloading a checkpoint loses progress made after it. The allowance is two per run, not two per stage. The first-stage/no-checkpoint case currently fails to supply this behavior.
4. **F5 native radar:** independent Radar Scanner-like in-world interactable markers. Second Chance owns its marker instances, so disabling it can remove only its own indicators.
5. **F6 minimap:** circular, translucent, north-up terrain view above the right-side equipment slot. The yellow player arrow follows aim; the map does not rotate with the player.

Map terrain stays visible and updates as the player moves. The rotating sweep finds/fades **interactable icons only**. It does not erase terrain or gate its updates. Opened/ineligible objects should leave scanner results. Icons use physical world anchors and height cues.

The shared height palette progresses violet → blue → cyan → teal → lime → amber → coral. Lower terrain is toward violet/blue, nearby toward teal, and higher terrain toward lime/amber/coral. Height is relative to the player, so climbing can legitimately change an object's color. Bright icons follow the same hues; up/down chevrons indicate differences beyond roughly six metres. Real cliffs, islands, lower paths and voids must remain real—solid-looking floors must not invent bridges.

### Essential terms

| Term | Meaning here |
|---|---|
| C# / `.cs` | Human-readable programming language/source files. Edit these to change behavior. |
| `.csproj` | XML project file describing target framework, build settings and library references. |
| `.sln` | Optional Visual Studio container. This maintained project has no solution file; open its `.csproj`. |
| Build / compile | Translate source into a library. A passing build does not prove appearance or gameplay. |
| DLL / assembly | Compiled library. `SecondChance.dll` is loaded by the mod loader; do not double-click it to run it. |
| PDB | Debug symbols connecting errors to source lines. Keep the matching PDB with its DLL; it is not another mod. |
| IDE | Development editor, here Visual Studio. |
| .NET SDK | Compiler/build tools on the PC. Different from the framework/API target used by the game plugin. |
| BepInEx | Loader that finds and starts mod plugins during modded launch. |
| Dependency | Another library needed at compile time, runtime, or both. |
| Profile | Separate mod-manager files/settings. This does not automatically isolate all Steam game saves. |
| Config / `.cfg` | Saved settings. Existing values generally survive a new DLL and override defaults. |
| Log / `.log` | Text record of loading, events, warnings and errors. |
| Git commit / tag | Recoverable source checkpoint / named label for a checkpoint. |
| Mesh / triangle | Surfaces described with connected triangles. Triangle patterns can indicate partial builds, overlap, shading or real geometry. |
| Collider | Physics/collision geometry, which may differ from a decorative visible model. |
| Raycast | Physics query along a line to find a surface. Retained alongside native collision-mesh floors in this project. |
| Transform / projection | Conversion between world positions, miniature map coordinates, camera views and HUD pixels. |
| World axes | X/Z are horizontal, Y is height. World +Z is map north; +X east. |
| RenderTexture | Image buffer rendered by a Unity camera and displayed by the HUD. |
| CPU / GPU | Processor / graphics processor. CPU callback time is not total GPU rendering cost. |
| Frame time | Time per frame; about 16.67ms corresponds to 60 FPS. A frame cap/vsync can hide spare capacity. |

### Enough C# to navigate the project

A **class** groups data and behavior. `SecondChancePlugin` is the main plugin class. `partial` lets its methods live in two files that compile into one class. A **method** performs an operation, such as `UpdateRecovery`; a **field** stores state; a **constant** holds a fixed value. `using RoR2;` makes game type names available. A **namespace** groups names. Attributes such as `[BepInPlugin(...)]` supply loader metadata.

`Awake` sets up the plugin; `Update` runs repeatedly during gameplay; `LateUpdate` runs later in the frame. An **event subscription** listens for something such as a death. `if` selects behavior, `return` exits a method, and `try/catch` handles failures. Recovery deliberately runs before optional visuals. Numeric thresholds affect real behavior, not just appearance.

Do not paste a second tutorial plugin class into this existing mod. Learn concepts separately, then make one small, reviewable change here.

## 3. Where the files are

Copy full directory paths into File Explorer's address bar and press Enter. AppData can be hidden in ordinary browsing; its full path still works.

| Purpose | Exact path |
|---|---|
| Conversation workspace | `C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my` |
| Maintained Git repository | `C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\outputs\SecondChance` |
| Active project to open | `C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\outputs\SecondChance\SecondChance\SecondChance.csproj` |
| Main source | `C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\outputs\SecondChance\SecondChance\SecondChancePlugin.cs` |
| Fresh Release output | `C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\outputs\SecondChance\SecondChance\bin\Release\netstandard2.1` |
| Preserved latest DLL/PDB | `C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\outputs\SecondChance\candidates\v0.7.32` |
| Old accepted distribution, v0.7.21 | `C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\outputs\SecondChance\dist` |
| Historical original VS project | `C:\Users\evolu\Downloads\SecondChance-v0.1.0-rollback\SecondChance-Starter\SecondChance\SecondChance.csproj` |
| Older separate starter | `C:\Users\evolu\Documents\SecondChance` |
| Game installation | `C:\Program Files (x86)\Steam\steamapps\common\Risk of Rain 2` |
| Game/Unity reference libraries | `C:\Program Files (x86)\Steam\steamapps\common\Risk of Rain 2\Risk of Rain 2_Data\Managed` |
| All Thunderstore RoR2 profiles | `C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles` |
| Active test profile | `C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest` |
| **Installed DLL/PDB destination** | `C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest\BepInEx\plugins\SecondChance` |
| Live Second Chance config | `C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest\BepInEx\config\com.secondchance.ror2.cfg` |
| Live BepInEx log | `C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest\BepInEx\LogOutput.log` |
| ProperSave config | `C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest\BepInEx\config\com.KingEnderBrine.ProperSave.cfg` |
| **Actual stage checkpoint directory** | `C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\work\contour-game-profile\saves\ProperSave\Saves` |
| Workspace test support/log folder | `C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\work\contour-game-profile` |
| Existing Steam game profile saves | `C:\Program Files (x86)\Steam\userdata\323620366\632360\remote\UserProfiles` |
| Verified Visual Studio installation | `C:\Program Files\Microsoft Visual Studio\18\Community` |
| Installed .NET SDK directory | `C:\Program Files\dotnet\sdk\10.0.402` |
| Verified bundled Python | `C:\Users\evolu\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe` |

**Workspace and repository are different folders.** Both contain a `work` folder. ProperSave points to the workspace one. The workspace support folder also contains a BepInEx tree; it is not the live Thunderstore plugin destination.

Steam UserProfiles are ordinary game progression/profile saves, not ProperSave stage-checkpoint BIN files. Do not replace a profile XML with a checkpoint BIN. Profile switching in Thunderstore does not guarantee Steam progression isolation.

Other existing Thunderstore profiles are `Default`, `reAL`, `SecondChance-Dev`, and `SecondChance-Dev2`. Leave them alone during ContourTest work. The build reads mod libraries from Dev2 by default, but does not install there.

The original Downloads project exists but is historical. Despite its `v0.1.0-rollback` folder name, the original audit identified v0.7.9 code there. Older source ZIPs also remain in Downloads. Use the maintained repository, source version and hashes rather than folder labels to choose a build.

### Repository layout

```text
outputs\SecondChance\
  .git\                       Full local Git history
  SecondChance\               C# implementation and project
    bin\Release\netstandard2.1\  Rebuildable compiler output
    obj\                      Rebuildable intermediate files
  Tests\                      Local fixtures and scripts
  candidates\v0.7.xx\         Preserved versioned DLL/PDB pairs
  dist\                       Older accepted v0.7.21
  Verification\               Logs, screenshots, exports, timing and save backups
  work\                       Ignored scratch/test output
  POLISH-HANDOFF.md            Detailed October pause/next tasks
  POLISH-RESULTS-v0732.md       Historical runtime summary
  COMPLETE-BEGINNER-HANDOFF.md This guide
```

`.gitignore` excludes compiler output, `.vs`, `*.user`, and repository scratch `work`. Preserve deliberate candidate binaries and evidence; a temporary build folder is not a permanent backup.

### Exact build identities and archives

Installed and candidate32 DLL SHA256:

```text
4594063AC56286F91A450C38B5E52B931F9973624F4CE0FBFB35C194EB835281
```

Matching PDB SHA256:

```text
854C84EB884FEEF85060398A4A7C97CD05E1232E3226DBC00EEAD9E57E15BFF7
```

Old dist21 DLL: `1B76D140D813FFEA651F28099D959917DDA70409450CEEC2C8A4D59071F4A007`. Accepted polish starting candidate30: `C74EB4A5810A257873154601D28D5BCF9C929053DC71C3B62E02D66260941C65`.

These historical v32 recovery artifacts are beside the repository, under the workspace's **`outputs`** directory:

- `SecondChance-v0.7.32-polish-checkpoint.zip`: source, candidates, evidence and October handoff.
- `SecondChance-v0.7.32-full-history.bundle`: complete Git history through that checkpoint.
- `SecondChance-v0.7.32-backup-checksums.json`: hashes and paths.
- `RESTORE-SecondChance-v0.7.32.md`: restoration notes.

Their absolute parent is `C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\outputs`. Earlier backups remain there. These old archives predate this beginner guide.

## 4. Loader and dependencies

```text
C# source + .csproj + local library references
                   ↓ build
SecondChance.dll + matching SecondChance.pdb
                   ↓ copy while game is closed
ContourTest\BepInEx\plugins\SecondChance\
                   ↓ Thunderstore Modded launch
BepInEx discovers plugin → checks dependencies → runs setup
                   ↓
RoR2 frames/events → recovery, radar, HUD and map
```

The main class inherits `BaseUnityPlugin`, carries `[BepInPlugin]` metadata, and has GUID **`com.secondchance.ror2`**. The GUID is its stable identity and determines its config filename. Do not casually change it.

| Component | Role and verified local version |
|---|---|
| RoR2 / Unity | Game and engine APIs from the game's Managed directory. |
| BepInEx 5 | Loader, base plugin, config and logging. Core assembly 5.4.21.0; BepInExPack package 5.4.2122. |
| Revive_API | Revival integration, **hard dependency**. Package 1.3.4; DLL assembly version 1.0.0.0 is a different identifier. |
| ProperSave | Checkpoints, package 3.1.2. Soft dependency for loading, functionally required for checkpoint retries. |
| RetryButton | Reload UI, package 1.0.2. Its library is **RespawnButton.dll**. Soft loading dependency, functionally required for retries. |
| RiskOfOptions | Optional settings UI ecosystem, package 2.8.6. Core behavior should not require it. |
| DebugToolkit | Optional developer commands/cheats, package 3.24.0. Not required for ordinary recovery/map behavior. |
| R2API/support patchers | Installed supporting ecosystem and dependencies of other mods. Preserve the known test set unless investigating compatibility deliberately. |

Package versions are recorded in the profile's `mods.yml`; they need not match DLL assembly versions. Relevant paths **inside the active profile** are:

```text
BepInEx\core\BepInEx.dll
BepInEx\plugins\Brynzananas-Revive_API\ReviveAPI.dll
BepInEx\plugins\KingEnderBrine-ProperSave\ProperSave\ProperSave.dll
BepInEx\plugins\Goorakh-RetryButton\RespawnButton\RespawnButton.dll
BepInEx\plugins\Rune580-Risk_Of_Options\RiskOfOptions\RiskOfOptions.dll
BepInEx\plugins\IHarbHD-DebugToolkit\DebugToolkit.dll
```

The current profile also has RoR2BepInExPack 1.49.0, MiscFixes 1.6.2, FixPluginTypesSerialization 1.1.0, BepInEx_GUI 3.0.3, SeekersPatcher 1.4.4, HookGenPatcher 1.2.9, ZioConfigFile 1.0.2, ZioRiskOfOptions 1.0.0, R2API_Core 5.3.0, Networking 1.0.4, ContentManagement 1.1.0 and Prefab 1.1.1 enabled. Aerolt 4.3.0 and Rebindables 1.0.5 are installed but disabled. These are the observed environment, not a claim that Second Chance directly uses every package.

The project references `RoR2.dll`, Unity/HG libraries, KinematicCharacterController, Rewired_Core, LegacyResourcesAPI, the game networking library, BepInEx and ReviveAPI. `Private="false"` prevents bundling those references into the mod output. **Copy only SecondChance DLL/PDB when installing this mod, not the game's Managed libraries or other mods' DLLs.**

The [community First Mod guide](https://risk-of-thunder.github.io/R2Wiki/Mod-Creation/Getting-Started/First-Mod/) explains isolated development profiles, building and installing plugins. [BepInEx's plugin guide](https://docs.bepinex.dev/v5.4.16/articles/dev_guide/plugin_tutorial/2_plugin_start.html) explains metadata/references. Apply their concepts to this existing project rather than recreating it from a template.

## 5. Controls and configuration

| Control | Current behavior |
|---|---|
| F5 | Toggle native world radar, independent of map icons. |
| F6 | Toggle map and optional scanning/rendering work. |
| F7 | Terrain view versus retained legacy outline comparison. |
| F8 | Return living player to captured safe stage-start position. |
| F9 **or** F11 | Same combined toggle: compact/close versus expanded/zoomed-out. Old independent size/zoom descriptions are obsolete. |
| F10 | Developer comparison toggle for filled surfaces; can make the map look incomplete. Leave surfaces on for ordinary tests. |
| `[` / `]` | Reveal radius −/+64m, limited to 64–512m; default 256m. Requires enabled map. |
| F2 | Console in the established modded setup; not a universal vanilla binding or guaranteed without the console tools. |

Compact/expanded sizes are 220/336 HUD units and camera zoom values 5/12. Larger orthographic zoom shows a wider area. Main texture is 512×512; local cutaway is 256×256 and spans half the panel width. The cutaway exposes nearby lower routes beneath upper geometry. F7 changes rendering style, not the core discovery goal.

`com.secondchance.ror2.cfg` is plain text at the exact path in section 3. Close the game before editing to avoid conflicting runtime writes. Current meaningful settings:

```ini
[Interactable Radar]
Enabled = true
ToggleKey = F5

[Minimap]
Enabled = true
RevealRadiusMeters = 256
RadiusDecreaseKey = LeftBracket
RadiusIncreaseKey = RightBracket
ToggleKey = F6
ContourInterval = 4
NearbyScanIntervalSeconds = 0.55

[Stage Retry]
MaximumRetries = 2

[Unstuck]
Key = F8
```

These are November 5 saved values. F5 defaults false in source but is currently saved true. Existing settings override defaults. MaximumRetries is constrained to two. **Do not edit `[Internal Retry State]` to gain retries or swap run seeds**; it belongs with the matching run/save backup.

ProperSave currently uses local storage (`UseCloudStorage = false`), `Resilient = true`, and:

```ini
SavesDirectory = C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\work\contour-game-profile\saves
```

ProperSave adds `ProperSave\Saves` below that root. The directory now contains `8cf8b316-1433-440f-a1b9-4dd7536b797e.bin` and the newer `f19d4c8c-8362-4c5d-8c0f-1a83a2838007.bin`. Identify the intended run before restoring one; alphabetical order or a new timestamp does not establish which run the user wants.

## 6. How the code works

All source filenames here are inside the repository's `SecondChance` subfolder, unless stated otherwise.

### Recovery and lifecycle

`SecondChancePlugin.cs` registers the plugin, reads config, subscribes to the death event, registers a ReviveAPI callback, and tracks the run/stage/player. `UpdateRecovery` runs before optional visuals. `OnCharacterDeath` selects the revival or checkpoint-retry route. `CanReviveForTesting` and `OnReviveStarted` are actual runtime methods despite the historical word “Testing.” A replacement revived body receives the temporary buff.

`GuardRetryButton` wraps the dependency's `RespawnButton` click callback. Automatic and manual clicks go through one guard, which increments the persisted counter before invoking the dependency. `TryAutomaticRetry` waits up to 15 seconds for an eligible button. Further retries are disabled after two uses. A new run seed resets the counter; restoring the same run must retain its count. Hearts display the remaining balance.

`RefreshOwnedRadarMarkers` and `ClearOwnedRadarMarkers` manage F5's separately owned native markers. Originally, accessing the game's private `ChestRevealer.RevealedObject` caused a compile error. Preserve the audited compatibility approach: adding a `using static` directive cannot make a private type public.

### Map pipeline

1. Discovery records nearby explored space using the configurable radius.
2. `NativeTerrainContours` queries collision meshes and incrementally reads usable triangles within bounded per-frame work. Upward source floors retain actual slopes/elevations. Version 32 skips underside/vertical triangles for floor-edge welding. Retained raycasts support legacy rendering, fallback and cutaway evidence.
3. `SurfaceChunkCache` spatially indexes sources into 12m cells and publishes complete clipped cells. Old completed data remains during replacement preparation. Publication acknowledgements and pressure handling prevent repeated rebuilding/eviction churn.
4. `TerrainCutaway` and `ElevationContext` help distinguish confirmed overhead surfaces from hills. A local route view exposes nearby lower paths. “Below the player” is not a reason to discard a floor.
5. `MinimapSurfaceRenderer` groups 4×4 cells into render pages, stages dirty-page work and uploads completed replacements. Height bands clip at actual height planes instead of coloring each source triangle uniformly.
6. A tilted, fixed north-up camera renders miniature geometry into the main texture. A registered local camera provides the cutaway. The circular HUD composites textures, frame, arrow, beam and icons above equipment.
7. Interactable world anchors project through the same terrain/camera/HUD transform. The sweep gates/fades icons, while terrain remains continuous.

Source/index/cache/upload queues are distinct. A full queue should be diagnosed, not “fixed” by raising every cap. A complete floor must retain real holes, lower paths and recognizable geometry.

### Source-file map

| File | Responsibility |
|---|---|
| `SecondChancePlugin.cs` | Orchestration, config, recovery, radar, HUD placement, retained raycast/legacy meshes, builds and diagnostic exports. |
| `SecondChanceProfiling.cs` | Load metadata and explicit frame/paired-view capture commands. |
| `FrameTimingCapture.cs` | Bounded frame samples, percentiles and report data. |
| `NativeTerrainContours.cs` | Collision-source scanning, native floors/structures and publication coordination. |
| `SurfaceChunkCache.cs` | Spatial index, complete cell storage, queues and publication/pressure bookkeeping. |
| `SurfaceClipper.cs` | Polygon clipping against cell/height boundaries. |
| `MinimapSurfaceRenderer.cs` | Cached page meshes, band clipping/materials and completed-page upload. |
| `TerrainContours.cs` | Terrain slices, segments, paths and contour processing. |
| `StructureEdges.cs` | Welded triangle boundaries/folds; removes coplanar internal diagonals. |
| `TerrainCutaway.cs` | Confirmed roof-column clipping while preserving adjacent slopes/lower routes. |
| `ElevationContext.cs` | Supporting elevation/cutaway context. |
| `MapElevation.cs` | Shared seven-color palette, relative height, 13 bands and compression. |
| `MapPresentation.cs` | View zoom, height relation, heading, blending/readiness helpers. |
| `MinimapRouteWindow.cs` | Registered local camera, route texture/compositing and projection diagnostics. |
| `MinimapSweepImage.cs` | Circular main-image geometry and cutaway blending. |
| `MinimapRadarFrame.cs` | Rim and translucent backing. |
| `MinimapRadarPulse.cs` | Animated scanner beam/ping graphic. |
| `MinimapPlayerArrow.cs` | Procedural yellow heading marker. |
| `MinimapInteractables.cs` | Eligibility, physical anchors, sprites, projection, removal and height/echo state. |
| `MinimapElevationBadge.cs` | Up/down marker cues. |
| `RadarSweep.cs` | Eight-second rotation; 0.75s hold and 3.5s total icon return. |
| `RadarIconEcho.cs` | Per-icon observation/fade state. |
| `MapProjection.cs`, `ProjectedBounds.cs` | Projection and bounds helpers. |
| `MapDiscovery.cs`, `TerrainExploration.cs` | Persistent interactable/terrain discovery support. |
| `RadarDiscovery.cs`, `MinimapSurfaceSweep.cs` | Retained discovery/page-sweep infrastructure and comparisons; not proof the current terrain is sweep-culled. |
| `AssemblyPermissions.cs` | Assembly permission/access metadata; inspect before altering. |

The known terrain shader is **`Hopoo Games/Deferred/Standard`**. An unsupported shader previously caused initialization trouble. Preserve it and keep optional failures isolated from recovery.

Version 31 added richer shared hues without increasing the 13 bands/materials, combined F9/F11 size+zoom and added load metadata. Version 32 excluded hidden underside/vertical faces from edge welding and added quiet paired profiling. It did not replace the renderer or solve every floor/performance problem.

Earlier development moved from raycast patches, wall/overhang reconstruction and expensive full rebuilds to world-aligned scanning, throttling, native mesh floors, complete-cell publication and cached pages. Those historical paths remain for support/comparison. Do not accidentally reactivate old full-rebuild or sweep-terrain behavior during cleanup.

## 7. Open, build, and check the project

### Visual Studio

1. Open Visual Studio → **Open a project or solution** → select the maintained `SecondChance.csproj` from section 3. Close an automatically opened Downloads project if necessary.
2. In Solution Explorer, open `SecondChancePlugin.cs` and verify `PluginVersion = "0.7.32"` at this checkpoint.
3. Choose **Release**, then **Build → Build Solution**. This is a library project; the green Start button does not launch the correctly modded game.
4. Read Build output. Missing game/mod references are path/dependency problems, not automatically logic errors.
5. Output appears in `SecondChance\bin\Release\netstandard2.1`. Building alone does not install it.

The plugin targets **netstandard2.1**; local test executables target **net10.0**. Today's SDK is 10.0.402. The SDK can build a library for an older compatible API target. **Do not retarget the plugin to net10.0 because the SDK/tests use 10.** Generic BepInEx tutorials may show other targets; retain this project's verified one.

### Reproducible PowerShell build

Open PowerShell yourself and paste the following. These are instructions for a future build, not a claim that this documentation task reran one.

```powershell
$repo = 'C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\outputs\SecondChance'
$testProfile = 'C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest'
$gameManaged = 'C:\Program Files (x86)\Steam\steamapps\common\Risk of Rain 2\Risk of Rain 2_Data\Managed'
Set-Location -LiteralPath $repo
$env:DOTNET_CLI_HOME = Join-Path $repo 'work\dotnet-home'
$env:MSBuildEnableWorkloadResolver = 'false'

dotnet --list-sdks
dotnet build .\SecondChance\SecondChance.csproj -c Release "-p:GameManagedDir=$gameManaged" "-p:ModProfileDir=$testProfile"
if ($LASTEXITCODE -ne 0) { throw 'Build failed. Do not install its output.' }
Get-Item .\SecondChance\bin\Release\netstandard2.1\SecondChance.dll
```

The explicit properties read references from the chosen game/test profile. Without overrides, the project uses the installed game's Managed directory and **SecondChance-Dev2** for mod libraries. Both exist today. These properties do not choose the runtime launch profile.

`dotnet build` restores dependencies as needed. Use `--no-restore` only after a successful restore and when intermediate assets still exist. On a new machine, `dotnet restore .\SecondChance\SecondChance.csproj` may be necessary and may require network access. Restore does not install proprietary game libraries. [Microsoft documents the build switches here](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-build).

For a future version, update both `PluginVersion` in the C# file and `<Version>` in the `.csproj`. Preserve the new DLL/PDB under a matching new candidate folder; never overwrite an old versioned candidate with different bytes. Another SDK/build context can produce a different hash, so record it rather than claiming it matches the preserved candidate.

### Local checks

From the repository, after restoring relevant test projects:

```powershell
.\Tests\RunRegression.ps1
.\Tests\RunRadarUiTests.ps1
dotnet run --project .\Tests\ContourTests\ContourTests.csproj -c Release -- .\work\contour-preview
dotnet run --project .\Tests\NativeTerrainTests\NativeTerrainTests.csproj -c Release
dotnet run --project .\Tests\SurfaceRendererTests\SurfaceRendererTests.csproj -c Release
& 'C:\Users\evolu\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe' .\Tests\VerifyRecoverySource.py
```

Regression fixtures exercise actual extracted retry/radar/lifecycle methods with substitute engine objects. Contour tests cover geometry/discovery/palette/projection/timing helpers. Native tests exercise scanner/cache/publication with deterministic physics/time substitutes. Renderer/UI tests check mesh/coverage/compositing calculations. They do not run Unity or prove appearance, FPS, death timing or real save reloads.

The Python audit compares six recovery/F5 method bodies against Git baseline `4185d69`, writes `Verification\recovery-source-comparison.json`, and fails on differences. A deliberate recovery fix needs real review/tests; do not change the baseline just to silence it.

Historical version-32 evidence: Release build **0 warnings/errors**, **142 contour**, **21 native**, and **20 regression** checks. Fifteen UI checks were freshly run on 31, not 32. Twenty-five renderer checks were last run on 27. These are saved historical results, not new tests performed November 5.

## 8. Install and launch

### File Explorer installation

1. Quit the game normally and confirm it is absent from Task Manager.
2. Back up current DLL/PDB, Second Chance config, ProperSave config and relevant checkpoint files **outside the plugins tree**.
3. Choose the source deliberately: `candidates\v0.7.32` for this preserved build, or the exact fresh Release output/new candidate for your change. **Do not use `dist` for the latest candidate.**
4. **Copy**, rather than move, `SecondChance.dll` and matching `SecondChance.pdb` into the installed destination in section 3. Replace only those files.
5. Check for duplicate SecondChance DLLs under this profile's `BepInEx\plugins`. A backup in a different plugin subfolder can still load. Keep one installed copy.
6. Leave dependent mods in their managed directories, and preserve other profiles/base game files.
7. Launch through **Thunderstore → Risk of Rain 2 → SecondChance-ContourTest → Modded**. Confirm the version in the new log.

Do not put C# source, the project/repository, `obj`, unrelated libraries or the game's Managed directory into plugins. A copied DLL does not update an assembly already loaded by an open game process.

### PowerShell: back up and install preserved candidate32

This procedure changes files **when the next developer runs it**. It does not launch the game. Use it only when installation is intended. Change the candidate source deliberately for future versions.

```powershell
$repo = 'C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\outputs\SecondChance'
$workspace = 'C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my'
$testProfile = 'C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest'
$pluginDir = Join-Path $testProfile 'BepInEx\plugins\SecondChance'
$candidateDir = Join-Path $repo 'candidates\v0.7.32'
$saveDir = Join-Path $workspace 'work\contour-game-profile\saves\ProperSave\Saves'

if (Get-Process -Name 'Risk of Rain 2' -ErrorAction SilentlyContinue) {
    throw 'Quit the game normally before installing.'
}
foreach ($name in @('SecondChance.dll','SecondChance.pdb')) {
    if (!(Test-Path -LiteralPath (Join-Path $candidateDir $name))) { throw "Missing candidate: $name" }
}
$backupDir = Join-Path $repo ('Verification\manual-install-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Path $backupDir -ErrorAction Stop | Out-Null
New-Item -ItemType Directory -Path (Join-Path $backupDir 'plugin') | Out-Null
New-Item -ItemType Directory -Path (Join-Path $backupDir 'saves') | Out-Null
foreach ($name in @('SecondChance.dll','SecondChance.pdb')) {
    $installedFile = Join-Path $pluginDir $name
    if (Test-Path -LiteralPath $installedFile) {
        Copy-Item -LiteralPath $installedFile -Destination (Join-Path $backupDir 'plugin')
    }
}
foreach ($name in @('com.secondchance.ror2.cfg','com.KingEnderBrine.ProperSave.cfg')) {
    $cfg = Join-Path $testProfile ('BepInEx\config\' + $name)
    if (Test-Path -LiteralPath $cfg) { Copy-Item -LiteralPath $cfg -Destination $backupDir }
}
Get-ChildItem -LiteralPath $saveDir -Filter '*.bin' -File |
    Copy-Item -Destination (Join-Path $backupDir 'saves')

New-Item -ItemType Directory -Path $pluginDir -Force | Out-Null
foreach ($name in @('SecondChance.dll','SecondChance.pdb')) {
    Copy-Item -LiteralPath (Join-Path $candidateDir $name) -Destination $pluginDir -Force
    $a = (Get-FileHash -LiteralPath (Join-Path $candidateDir $name) -Algorithm SHA256).Hash
    $b = (Get-FileHash -LiteralPath (Join-Path $pluginDir $name) -Algorithm SHA256).Hash
    if ($a -ne $b) { throw "Installed hash mismatch: $name" }
}
Get-ChildItem -LiteralPath (Join-Path $testProfile 'BepInEx\plugins') -Recurse -Filter 'SecondChance.dll' -File |
    Select-Object FullName
```

This preserves all current checkpoint BIN files but does not restore them or change their retry counter. Keep the backup directory. A future build should have its own version/hash/checkpoint rather than silently replacing candidate32.

### First launch check

Open Thunderstore, select the correct game/profile and click Modded. Allow normal Steam initialization. Use the manager's profile-folder command if uncertain where it launches from. The manually copied SecondChance plugin may not appear as an independently managed package in `mods.yml`.

Inspect `BepInEx\LogOutput.log` for **`Loading [Second Chance 0.7.32]`** when using the preserved candidate. A historical log or matching disk hash alone does not prove a new process loaded the DLL. Start/load only a backed-up solo test run. Check hearts, safe-spawn message, map placement, arrow and actual interactable positions. Confirm cheat states explicitly before protected tests; do not assume they survived a restart.

## 9. Test and collect evidence

### Console commands

Use F2 in the established test setup, type a command, then press Enter. Choose new descriptive labels to avoid overwriting evidence. Commands below may write diagnostics, move the player or change the run, so use a designated backed-up test run.

| Command | Result / limitation |
|---|---|
| `sc_export_contours` | Saves `SecondChance-contour-snapshot.json` and `.png` in the active profile's BepInEx directory. Enabled map/run required. JSON includes queues, sampled floors, markers and registration. PNG is raw terrain texture, not full HUD/icons. |
| `sc_load_state example_start` | Writes `SecondChance-load-example_start.json`: stage/time/difficulty, inventory, actual enemies/interactables, view and map queues. |
| `sc_profile_frames example_compact` | 120 warmup + 1,200 sampled frames in the current view. Close console and keep the foreground game quiet. |
| `sc_profile_views example_stage` | Off/compact/expanded with 12s settling each, then restores starting view/enabled state. About 105s at observed FPS; longer on slower frames. |
| `sc_profile_views cancel` | Cancels paired capture and restores starting view. |
| `sc_test_position -83.95 -149.34 -259.58` | Teleports to the historical central Abyssal reference; only meaningful in that scene. |
| `sc_clear_minimap` | Clears discovered terrain for explicit cold-start testing. Emptiness after clearing is expected. |
| `sc_floor_contrast 0.25` | Debug emission comparison, default 0.25, allowed 0–0.5; does not change geometry/opacity. |
| `god 1` / `god 0` | DebugToolkit protection on/off. Turning off in a crowd can cause immediate death. |
| `no_enemies 0` / `no_enemies 1` | Enable/disable natural spawning. A no-enemies run is not a combat-load test. |
| `random_items 6` | Adds six default-distribution random items; not proof of normal looting. |
| `fixed_time 1500` | Sets run timer to 1,500 seconds (25 minutes), changing scaling for simulation. |
| `next_stage dampcavesimple` | Debug transition; verify actual stage count/load. Not an ordinary teleporter victory. |

Scene code names used in evidence: `village` (stage-one test), `goolake` (Abandoned Aqueduct), `frozenwall` (Rallypoint Delta), `dampcavesimple` (Abyssal Depths), `skymeadow` (Sky Meadow), and planned `golemplains` (Titanic Plains). Code identifiers can differ from display names/variants.

### Meaningful visual and performance checks

- Compare compact/expanded at useful matching locations. Walk hills, ramps, cliffs and beneath overhangs; change height/aim, revisit terrain and open chests. Check physical object anchors and removal after use.
- Take a **full HUD screenshot** at each meaningful stage/visual checkpoint, captioned with build, stage, view and change. Keep before/after shots for significant changes. A terrain-only PNG cannot prove compositing or icon placement.
- After queues settle, inspect source meshes, surface cells/index, render pages, evictions and ground probes. Zero pending work does not prove an attractive/correct map.
- Pair map-off/compact/expanded captures under comparable load. Avoid screenshots, builds, Git packing and repeated tool activity during timed windows. Record changing enemy counts and test conditions. A capped 60 FPS picture does not prove spare headroom.
- `meanMapCpuMs` covers optional visual Update/LateUpdate callbacks, including synchronous route-camera work. It excludes automatic main-camera/full GPU cost. `maxMapCallbackCpuMs` is the largest callback, not the maximum game frame.
- Verify F8 on/off-map, F5 reversibility, special revival/protection, actual checkpoint loading, shared automatic/manual counting, two retries and blocked additional retry. Preserve matching save/config state.

### Historical five-stage v32 evidence

October 29 testing used debug transitions, calibrated time, six added ordinary items per stage, natural spawning and a god-protected level-one Commando. It was **stationary high-population simulation**, not ordinary combat/loot progression. Stage six was not entered. All three views were sampled on every stage; render queues were settled at report completion.

| Scene / stage | Items | Mean frame ms: off / compact / expanded | Ground probes |
|---|---:|---|---:|
| village / 1 | 6 | 16.67 / 16.68 / 16.70 | 66/66 |
| goolake / 2 | 12 | 16.67 / 16.67 / 16.70 | 32/32 |
| frozenwall / 3 | 18 | 16.70 / 16.70 / 16.71 | 26/26 |
| dampcavesimple / 4 | 24 | 16.76 / 17.10 / 18.92 | 71/71 |
| skymeadow / 5 | 30 | 16.68 / 16.70 / 16.71 | 80/80 |

Most samples hit the frame cap. Abyssal expanded p95/p99 reached 33.35/33.37ms, which remains a performance problem. Point coverage does not establish every floor/layer/pixel. Exported marker errors were 0–0.01874px. F8 passed live32 in Sky Meadow; F5 and special/void revival were not freshly retested32.

Raw reports, terrain exports and HUD PNGs are under `Verification\v0732-stage-matrix\{scene}`. See [the results](POLISH-RESULTS-v0732.md) and [machine-readable summary](Verification/v0732-stage-matrix/summary.json). Those screenshots are evidence from October, not fresh November tests.

## 10. Current issues and remaining work

### First-stage checkpoint/retry failure: unresolved recovery limitation

An ordinary Blind Pest death 51 seconds into a fresh snowyforest run produced a visible but disabled Retry button and a 15-second auto-retry timeout. No retry was consumed. Inspection of local ProperSave 3.1.2 showed that `Saving.StageOnStageStartGlobal` skips a save on `Loading.FirstRunStage`. RetryButton only enables reload when `ProperSave.Loading.CurrentSave` exists. Later transitions created saves normally.

This explains the first-stage failure; it was **not fixed** by map work. Unchanged recovery source does not prove every dependency integration works. A fresh live retry check after an actual checkpoint is also pending.

The next developer must inspect initial scene/RNG/checkpoint ordering before implementing a small first-stage solution. Do not force-enable a null-save button, load an older run's checkpoint, fake stage counts, or bypass the two-retry guard. Review and integration-test any recovery change. Evidence: `Verification\v0732-first-stage-no-save.log` and `v0732-first-stage-dependency-evidence.txt`.

### Expanded Abyssal performance: measured and unresolved

At the central reference, about 198,902 upward source faces, 217,210 displayed faces and 344 source meshes were retained with no pending work/source evictions. Forty natural monsters were active. Expanded frame mean was 18.92ms versus 16.76ms off, with 33.35ms p95. Compact mean was 17.10ms. Optional map CPU averaged 1.87ms compact / 2.40ms expanded. Quality-preserving optimization and repeat quiet comparisons are required.

A specific investigation point is `MinimapRouteWindow.Render`: it dirties the route UI geometry and calls synchronous `camera.Render()` every enabled frame. Avoiding redundant UI invalidation or reusing an exactly unchanged rendered image could help. **That optimization is proposed, not implemented.** A render cache must invalidate for terrain/camera transforms, projection, height/material/color changes, staged mesh uploads, zoom, F7/F6, scene reset and camera recreation. Terrain must not freeze during walking. Automatic main-camera/GPU work needs measurement too.

Version32 already skipped underside/vertical triangles for edge welding—about 55% of source triangles in that Abyssal snapshot—while retaining upward floors. It did not eliminate all buried geometry. Low Y alone does not mean unplayable. The map camera is tilted, so simply removing reverse triangles can hide valid steep surfaces.

### Floor fidelity, buildup and cutaway clarity: incomplete movement validation

The user reported improvements after27/28 but also triangle-heavy startup, ambiguous floors, clutter, and tall geometry obscuring the player. Complete cells, retained pages, native floors, larger cutaway and height colors improved the design. They do not establish stable readable output during continuous movement through every hill/overhang.

Still check apparent holes, transient triangles, overlaps, jagged cutaways, lost detail and ambiguous lower routes in both views. Preserve real voids, disconnected platforms and lower walkable levels. Do not close gaps by inventing surfaces or solve clutter by deleting all lower geometry. The original raycast map is retained for future development/comparison; avoid discarding it casually.

### Realistic load and full-loop acceptance: incomplete

Five distinct stages have controlled data, but ordinary moving combat/looting, representative survivor leveling, teleporter/boss load and stage-six entry remain unproven. Continue both views in open Titanic Plains and tight layered areas with actual stage/time/difficulty/enemy/interactable/inventory metadata. A level-one immortal survivor accumulating 40 enemies is a useful stress case with limitations, not proof of average gameplay.

### Compatibility and release documentation

Historical logs show R2API/game-build compatibility warnings, pool/job warnings and unrelated addressable/shader errors. Inspect the actual stack/subsystem rather than assuming every warning is the map or dismissing new map failures as unrelated. The last inspected log reports game build `1.5.0#1224`; that is a recorded value, not a fresh game launch November5. Game and dependency updates can change compatibility.

The old top README contains historical version30 text, independent F9/F11 behavior and conflicting `dist` installation advice. Use this guide/current source for32. Before a final release, reconcile those documents, promote only a verified candidate to distribution and prepare correct package metadata. A repository backup ZIP is **not automatically a Thunderstore-uploadable mod package**. Consult current packaging requirements and declare the real dependencies. Exclude game DLLs, personal saves, diagnostic logs and development artifacts from a public package. No public upload is part of this handoff.

## 11. Troubleshooting

| Symptom | Check / response |
|---|---|
| DLL exists but plugin does not load | Correct profile/Modded launch; fresh loader log; ReviveAPI hard dependency; duplicate GUID/DLL; exact installation path. |
| Old version still runs | Built but never copied? Copied `dist`? Wrong profile? Game never restarted? Compare disk hash and new loader message. |
| Missing RoR2/BepInEx/ReviveAPI references | Verify GameManagedDir/ModProfileDir and actual dependency nesting. Restore does not fetch game DLLs. |
| Private native-type compiler error | Preserve the audited radar-access fix. A `using` does not change accessibility. Inspect the API/assembly before altering it. |
| Tests will not run | .NET10 SDK/runtime and restored test assets are required. Keep plugin target netstandard2.1. |
| F8 has no effect | Living solo player? UI focused? Safe-spawn message recorded? Grounded 0.30s within capture window? Inspect UNSTUCK input/teleport logs. |
| Hearts/retries unexpected | Match run seed, checkpoint and UsedRetries. Both click routes share the guard. Do not reset the counter to conceal failures. |
| Gray Retry button on first stage | Known missing-checkpoint limitation. Verify actual ProperSave state; do not force a fabricated reload. |
| Map absent | F6/config, F7/F10 comparison state, active body/HUD, MINIMAP/VISUALS errors. Recovery should remain available after map failures. |
| Map icons differ from F5 markers | Independent systems. Check sweep echo timing, visited area, scanner eligibility, physical anchor and elevation. |
| Colors change during climbing | Relative-height palette legitimately follows player Y. Compare actual heights before diagnosing a color bug. |
| Triangles/gaps | Source/index/cell/page queues; cold versus settled output; real void versus missing floor; cutaway, overlap and F10 state. Use full HUD and diagnostics. |
| FPS says60 but headroom unknown | Frame cap/vsync can hide cost. Use quiet paired timing and meaningful CPU/GPU data. |
| Save missing | ProperSave custom root versus profile/Steam saves; first-stage skip; intended BIN/run. Back up existing files before restoration. |
| Shader exception | Preserve known Hopoo shader and inspect stack. Optional setup must not block recovery. |

Read-only log search:

```powershell
$testProfile = 'C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest'
Select-String -LiteralPath (Join-Path $testProfile 'BepInEx\LogOutput.log') -Pattern 'Second Chance|MINIMAP|VISUALS|RETRY|REVIVE|UNSTUCK'
```

Copy logs into a uniquely named Verification checkpoint before another launch changes them. Include build hash, scene, view, configuration, exact action and expected/actual behavior in bug reports.

## 12. Git, backups, restoration, and another PC

### Source control

Read-only commands, from the repository:

```powershell
git status --short
git log -5 --oneline
git tag --list
git diff --stat
git diff -- SecondChance/SecondChancePlugin.cs
```

Important historical checkpoints:

| Checkpoint | Meaning |
|---|---|
| `0ee7e14` / `baseline-v0.7.9` | Preserved original project before fixes. |
| `4185d69` / `audited-v0.7.9` | Audited recovery/radar baseline used by source comparison. |
| `baseline-polish-v0.7.30` | Baseline accepted before the new polish objective. |
| `b1dc3d8` | Seven-color palette and combined view state. |
| `9b7a400` | Version32 source changes and profiling. |
| `61f7b04` / `polish-v0.7.32-weekly-pause` | October evidence/handoff preservation checkpoint. |

Before new code changes, inspect existing work and commit intentionally selected files with a descriptive message. If identity is missing, choose the appropriate local author; prior automation used `Codex <codex@local.invalid>` per command. Do not invent the human's identity, change global settings unnecessarily or delete unknown work with reset/clean commands.

### Restore code into a new directory

Extract a source ZIP into a **new folder** or clone the full-history bundle into a new checkout. Do not overwrite the maintained tree merely to inspect an older version.

```powershell
$bundle = 'C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\outputs\SecondChance-v0.7.32-full-history.bundle'
$newCheckout = 'C:\Users\evolu\Documents\Codex\SecondChance-restored-copy'
if (Test-Path -LiteralPath $newCheckout) { throw 'Choose a new directory.' }
git clone $bundle $newCheckout
```

The historical bundle ends at its recorded checkpoint and predates this guide. Use the restored project's references/build procedure and verify archive hashes. For an installed-DLL rollback, close the game, back up the current pair and copy the chosen preserved DLL/PDB pair. A binary rollback does not automatically roll back settings or saved runs.

### Restore a run separately

Back up the whole current checkpoint BIN set, Second Chance retry config and ProperSave config before restoration. Identify the intended backup by recorded run metadata/date. While the game is closed, restore the intended matching save and retry-state snapshot, then use the ProperSave Load UI in the designated test setup. Do not replace newer saves blindly or restore an entire old configuration without reviewing newer preferences. Never mix retry-state seeds/counts from unrelated runs.

Historical locations inside Verification:

- `checkpoint-polish-session-start`: original human October29 20:10 save/config/log.
- `checkpoint-v0732-weekly-pause`: October29 stage-five simulation pause snapshot.
- `v0732-stage-matrix\goolake`, `dampcavesimple`, and `skymeadow`: additional stage snapshots/backups.

The newer October30 live save was not in those older archives. Preserve it before any rollback. Ordinary Steam profile XMLs are a separate save category and should remain untouched during a stage-checkpoint restore.

### Continue on another PC

1. Transfer maintained source/history, this guide, and deliberately chosen personal save/config backups.
2. Install the game and Thunderstore Mod Manager. Create a separate test profile and install the required compatible dependencies plus manager-resolved requirements.
3. Install suitable Visual Studio/.NET SDK support. Plugin target remains netstandard2.1; tests currently need .NET10.
4. Override project paths for that machine. `C:\Users\evolu`, Steam account323620366 and these Steam/Thunderstore paths are not portable constants.
5. Set ProperSave to a real existing local root. Do not leave a nonexistent old PC user path and assume saves remain isolated.
6. Build, preserve a candidate, install its DLL/PDB with the game closed, and launch via the new profile's Modded button. Verify basic recovery before trusting a transferred run.

Do not redistribute game assemblies as a substitute for installing the game. Record deliberate game/mod upgrades before comparing performance; “update all” changes the reproducibility environment.

## 13. Resume checklist and references

The polish goal is still paused. A later explicit resume can continue it. No further automation is scheduled; the October one-shot was deleted after firing. Check actual current quota and user directions rather than relying on old times.

Recommended next steps after resume:

1. Read this guide, POLISH-HANDOFF, results and actual current source/config/save/log. Back up newer state; preserve recovery/shader behavior.
2. Address measured expanded Abyssal rendering cost, beginning with redundant route UI/camera work. Any cache must invalidate correctly. Use matching position/load/build comparisons, full HUD pictures and coverage/projection data.
3. Validate stable readable floors during continuous walking, climbing, cliff/overhang transitions and revisits in both views. Preserve true gaps and lower routes.
4. Complete loop/ordinary gameplay evidence, including stage6 Titanic Plains where practical, survivor progression and teleporter/boss load.
5. Resolve and live-test first-stage recovery safely; verify later checkpoint retries, two-use exhaustion, special revival/protection, F5 cleanup and F8.
6. Reconcile stale README/distribution metadata, preserve final hashes/Git/evidence, and only then consider release acceptance.

The user requested comprehensive handoffs at **10% remaining usage** and explicitly chose the **weekly** safeguard when weekly allowance reached10% despite five-hour credits remaining. Consult before that handoff when applicable, preserve source/install/test state and screenshots, then pause if incomplete. Do not schedule another unattended run without a new scheduling request or idle/spend tokens to fill a window.

For a future AI controlling the PC: read the currently available Computer Use skill and use its supported tools with fresh state. Old window IDs/coordinates are obsolete. Prior authorization covers Thunderstore test launches/restarts and game controls when the goal is resumed, subject to a new physical Escape, contrary user direction, lock screen or input guard. Show map pictures for live tests. This document is not an instruction to resume a paused session or override current user directions.

### Local evidence and learning resources

- [POLISH-HANDOFF.md](POLISH-HANDOFF.md): detailed October32 state, exact source changes, issue investigation and next work. Its game/cheat/save state is historical, superseded by fresh observation.
- [POLISH-RESULTS-v0732.md](POLISH-RESULTS-v0732.md) and [raw summary](Verification/v0732-stage-matrix/summary.json).
- [Session notes](POLISH-SESSION-2026-10-29.md), [prior30details](RESUME-0730.md), [original audit](AUDIT.md).
- [Risk of Thunder First Mod guide](https://risk-of-thunder.github.io/R2Wiki/Mod-Creation/Getting-Started/First-Mod/): community setup/build/install concepts.
- [Assembly References](https://risk-of-thunder.github.io/R2Wiki/Mod-Creation/C%23-Programming/Assembly-References/): reference concepts; this project uses local installed libraries.
- [BepInEx5 plugin guide](https://docs.bepinex.dev/v5.4.16/articles/dev_guide/plugin_tutorial/2_plugin_start.html): metadata/class/project basics. Generic examples may use a different target framework.
- [Microsoft dotnet build reference](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-build): outputs, restore and build options.

External references were checked November5,2026. They are learning material, not instructions to replace the established project, delete files, or perform unrelated cleanup. Current source, hashes and verified local evidence determine this mod's actual behavior and paths.

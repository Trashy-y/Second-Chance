# Second Chance v0.7.21 � experimental rotating radar candidate

Read `CURRENT-HANDOFF.md` for active testing state. The circular translucent native view now uses a clockwise twelve-second radar sweep and 7.5-second fading trail, shared by terrain, local cutaway and interactable icons. Fully faded floor render pages are disabled without discarding cached terrain. F7 retains the continuous legacy comparison. Ordinary hills receive finer near-player height bands and every 4m contour. **Late-stage performance and gameplay readability still need validation.**

Single-player Risk of Rain 2 / BepInEx 5 mod. The recovery systems from the audited v0.7.9 baseline are retained. The original Downloads project and Dev profiles are untouched; live tests use **SecondChance-ContourTest** in **Thunderstore Mod Manager**.

## Map

F6 toggles the minimap, which remains **disabled by default**. Explicitly enabling it is remembered in the profile config. F7 selects the retained classic view, F9 changes zoom, F10 toggles surfaces, and F11 expands the panel. **[ / ] decrease/increase reveal by 64m**, between 64m and 512m. The default is **256m**. This setting is saved as `Minimap/RevealRadiusMeters`; reducing it keeps previously discovered areas and interactables.

The holographic view fills upward-facing triangles from the real collision meshes, retaining their slopes. A continuous explored area (a configurable radius around the survivor) replaces the sparse ray-hit discovery mask. Complete 12m terrain chunks publish together; previous completed geometry and validated raycast underlay remain while replacements build. This avoids partial cell holes and premature removal of fallback terrain. Major 16m and minor 4m contour tiers remain consistent when native fills arrive. Horizontal contour ribbons and crossed structure ribbons retain their visibility while the map rotates; validated legacy rims persist over native fills. Confirmed overhead floors require paired hits in the same narrow vertical column. Cutaway clipping stays within each affected 2m column instead of removing an adjacent slope across a whole 12m cache cell. All elevations remain in the native terrain view. Thirteen height bands shade lower terrain blue, nearby terrain teal and higher terrain amber. Higher surfaces use sparse hatching to expose lower routes; confirmed local roof columns still cut away. Height is mildly compressed with the same transform applied to icons. The player arrow stays above terrain in the HUD. A rotating scanner beam reveals and fades the terrain and icons. The panel is on the **right, immediately above the character abilities**, leaving objectives and the left drone/teammate list clear. Placement follows the real skill HUD in compact and expanded sizes.

Map icons use native RoR2 ping sprites in warm ivory, revealed only after visiting nearby volumes (the adjustable reveal radius horizontally and roughly 32m vertically). Discovery persists on return and resets at a stage change. Scanner-eligible chests, shrines, printers, teleporters and other interactables are included; opened/inactive targets are removed every half-second. Icons use a stable physical footprint or interaction transform with nearby support, stored relative to their target. LateUpdate projects them through the terrain transform, map camera, and actual texture UV rectangle, following rotation, zoom and panel size. F5 does not control these map icons.

The map retains the proven Hopoo shader. Exceptions in map/radar work remain isolated from recovery. Disabled map state performs no terrain scans, mesh processing or camera rendering.

## Recovery and radar

- F8 returns to the captured safe stage spawn and stops motor velocity.
- Special/void one-shot deaths use the existing ReviveAPI route and temporary invulnerability.
- Ordinary deaths allow exactly two stage retries per run through RetryButton and ProperSave. Automatic and manual clicks share the counter; pink hearts show the balance.
- F5 toggles independently owned native scanner-style interactable indicators. Disabling removes only this mod's indicators.

ProperSave and RetryButton are required for retries; ReviveAPI is a hard dependency. RiskOfOptions and DebugToolkit are optional. Installed R2API/ReviveAPI produce game-version/hook compatibility warnings on this PC; full special-death revival compatibility is not established by the contour tests.

## Build and checks

```powershell
dotnet build .\SecondChance\SecondChance.csproj -c Release
.\Tests\RunRegression.ps1
dotnet run --project .\Tests\ContourTests\ContourTests.csproj -c Release -- .\work\contour-preview
dotnet run --project .\Tests\NativeTerrainTests\NativeTerrainTests.csproj -c Release
```

The plugin targets netstandard2.1 and builds against installed local game/mod assemblies, without distributing those assemblies. Override `GameManagedDir` and `ModProfileDir` MSBuild properties on another PC. The default paths match this installation's game and SecondChance-Dev2 profile.

Verification: Release build has **0 warnings and 0 errors**. **86 terrain/discovery/projection, 20 radar/retry/lifecycle, and 10 cached-renderer checks pass**; the latter use engine doubles. Native terrain is spatially indexed within a frame budget. Outline geometry is staged across frames while the previous mesh remains visible. Filled native terrain uses independent cached cell meshes, avoiding the former shared 24,000-face display cap and retaining unchanged GPU geometry. Heading changes no longer request full mesh rebuilds. The preceding v0.7.14 was tested live through Thunderstore; the user reported that walking stutter was gone, then requested the larger adjustable radius and persistent detail. v0.7.15 radius controls passed a live 256m → 320m → 256m check, including config persistence. F7 comparison was captured at the same coastal spawn before the final cached-fill change. The final cached renderer passed a live Thunderstore check: 41,444 native faces retained, 0.020px icon projection error, and F6 hide/reenable passed. See `ELEVATION.md` for the v0.7.16 file changes, Titanic Plains/Abyssal Depths checks and limits; `MAP-READABILITY.md` records the preceding pass. Previous reports retain historical results.

The known working game shader and all recovery methods remain intact. The minimap is still experimental: overlapping-floor rendering and stage recognition need further gameplay feedback. Installed ReviveAPI compatibility warnings remain outside the scope of these map changes.

`sc_export_contours` writes diagnostic JSON and a PNG of the minimap RenderTexture into the active profile's BepInEx directory. It requires an enabled map and an active run. JSON includes completed chunk counts, world anchors, expected/actual icon positions, and screen-pixel projection error. The RenderTexture PNG excludes overlaid UI icons; use the saved full HUD screenshots to inspect those.

## Install / launch

Launch modded play using **Thunderstore Mod Manager → Modded**. For manual installation, back up the existing plugin, replace its DLL with `dist/SecondChance.dll`, and avoid installing a second copy. The provided DLL is an experimental test build; it has been installed only in the isolated contour test profile here.

Git history includes `baseline-v0.7.9` (`0ee7e14`), the audited v0.7.9 (`4185d69`), and separate contour commits. `AUDIT.md` describes the historical v0.7.9 audit.

Current source/bin/installed test candidate: **v0.7.24**. v0.7.22 right-side placement passed live compact/expanded checks. v0.7.23 adds explicit bounded frame captures; native/legacy/off held60FPS in stationary centralAbyssal samples. v0.7.24 reduces sweep-bound projection work without discarding geometry and trials subtle floor emission on the established shader; Titanic visual/coverage/frame/chest checks passed within their documented limits; final Abyssal validation is unfinished. Release build0warnings/errors;107 contour checks pass, including conservative bounds coverage. Accepted dist remainsv0.7.21. Read SESSION-2026-10-29.md before resuming. The scheduled04:27wake arrived late; the human explicitly started a new09:30–14:30Eastern session.



# Second Chance v0.7.12 — experimental continuous surface minimap

Single-player Risk of Rain 2 / BepInEx 5 mod. The recovery systems from the audited v0.7.9 baseline are retained. The original Downloads project and Dev profiles are untouched; live tests use **SecondChance-ContourTest** in **Thunderstore Mod Manager**.

## Map

F6 toggles the minimap, which remains **disabled by default**. Explicitly enabling it is remembered in the profile config. F7 selects the retained classic view, F9 changes zoom, F10 toggles surfaces, and F11 expands the panel.

The holographic view fills upward-facing triangles from the real collision meshes, retaining their slopes. A continuous explored area (roughly 32m around the survivor) replaces the sparse ray-hit discovery mask. Complete 12m terrain chunks publish together; previous completed geometry and validated raycast underlay remain while replacements build. This avoids partial cell holes and premature removal of fallback terrain. Only major 16m contour tiers remain over native fills. Confirmed overhead floors require paired hits in the same narrow vertical column, so a steep hillside cannot masquerade as a roof. Fills and sparse structure lines share the nearby elevation cutaway (24m below / 32m above). The panel is on the **upper left, below currency**, leaving objectives clear.

Map icons use native RoR2 ping sprites in warm ivory, revealed only after visiting nearby volumes (roughly 32m horizontally and 16m vertically). Discovery persists on return and resets at a stage change. Scanner-eligible chests, shrines, printers, teleporters and other interactables are included; opened/inactive targets are removed every half-second. Icons use a stable physical footprint or interaction transform with nearby support, stored relative to their target. LateUpdate projects them through the terrain transform, map camera, and actual texture UV rectangle, following rotation, zoom and panel size. F5 does not control these map icons.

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
```

The plugin targets netstandard2.1 and builds against installed local game/mod assemblies, without distributing those assemblies. Override `GameManagedDir` and `ModProfileDir` MSBuild properties on another PC. The default paths match this installation's game and SecondChance-Dev2 profile.

Verification: Release build has 0 warnings and 0 errors. **66 terrain/discovery/projection checks and 19 recovery/radar/lifecycle checks pass**; the latter use engine doubles. Live testing through Thunderstore confirmed continuous local floor fills on Titanic Plains, chest projection (0.009 screen pixels in the final sample), removal after opening, objective clearance, and F5/F6 independence and cleanup. F8 return passed on the preceding continuous-cache candidate with identical recovery code. The final sample recorded a 26.2ms throttled mesh rebuild; the separate native-mesh and chunk-processing phases each target about 2ms per frame. These limits are not a guarantee of smooth performance on every stage. Raised-platform chest alignment and full overlapping-floor traversal remain unverified live. See `SURFACES.md` for exact changes, hashes and evidence. `ISOMETRIC.md`, `CONTOURS.md`, and `AUDIT.md` retain historical validation.

`sc_export_contours` writes diagnostic JSON and a PNG of the minimap RenderTexture into the active profile's BepInEx directory. It requires an enabled map and an active run. JSON includes completed chunk counts, world anchors, expected/actual icon positions, and screen-pixel projection error. The RenderTexture PNG excludes overlaid UI icons; use the saved full HUD screenshots to inspect those.

## Install / launch

Launch modded play using **Thunderstore Mod Manager → Modded**. For manual installation, back up the existing plugin, replace its DLL with `dist/SecondChance.dll`, and avoid installing a second copy. The provided DLL is an experimental test build; it has been installed only in the isolated contour test profile here.

Git history includes `baseline-v0.7.9` (`0ee7e14`), the audited v0.7.9 (`4185d69`), and separate contour commits. `AUDIT.md` describes the historical v0.7.9 audit.

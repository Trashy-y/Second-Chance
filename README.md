# Second Chance v0.7.11 — experimental isometric minimap

Single-player Risk of Rain 2 / BepInEx 5 mod. The recovery systems from the audited v0.7.9 baseline are retained. The original Downloads project and Dev profiles are untouched; live tests use **SecondChance-ContourTest** in **Thunderstore Mod Manager**.

## Map

F6 toggles the minimap, which remains **disabled by default**. Explicitly enabling it is remembered in the profile config. F7 selects the retained classic view, F9 changes zoom, F10 toggles surfaces, and F11 expands the panel.

The holographic view draws connected cyan elevation contours on an absolute height grid, displays alternate minor tiers (8m at the default spacing), emphasizes 16m tiers, and simplifies detail below the display scale. It slices readable collision meshes in bounded batches and uses raycast discoveries for fog of war. An orthographic isometric camera and equal horizontal/vertical scale restore visible depth. Contours retain a nearby elevation window (24m below / 32m above the survivor), while sparse collision-mesh boundaries and sharp folds identify structures up to 72m above/below. Coplanar triangulation diagonals are discarded. Confirmed ceilings are hidden while below them. Walkable floor patches provide a quiet background. The panel is on the **upper left, below currency**, leaving objectives clear.

Map icons use native RoR2 ping sprites in warm ivory, revealed only after visiting nearby volumes (roughly 32m horizontally and 16m vertically). Discovery persists on return and resets at a stage change. Scanner-eligible chests, shrines, printers, teleporters and other interactables are included; opened/inactive targets are removed every half-second. Icon position follows map rotation, zoom and panel size. F5 does not control these map icons.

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

Verification: 35 contour/discovery/structure checks and 19 radar/retry/lifecycle checks pass. The latter use engine doubles. Live v0.7.11 testing confirmed objective clearance, discovered chest icons and removal after opening, F5/F6 toggle independence, and F8 return from a distant structure. Automatic checkpoint retry was checked in the preceding v0.7.10 pass; it was not repeated in peaceful v0.7.11 testing. The previous v0.7.10 live timing was 11.5ms per throttled rebuild (12.3ms maximum in that sample), reduced from approximately 71ms during development; this is not a guarantee for every stage. See `ISOMETRIC.md` for v0.7.11 changes and validation. `CONTOURS.md` records the historical v0.7.10 results.

`sc_export_contours` writes diagnostic JSON and a PNG of the minimap RenderTexture into the active profile's BepInEx directory. It requires an enabled map and an active run.

## Install / launch

Launch modded play using **Thunderstore Mod Manager → Modded**. For manual installation, back up the existing plugin, replace its DLL with `dist/SecondChance.dll`, and avoid installing a second copy. The provided DLL is an experimental test build; it has been installed only in the isolated contour test profile here.

Git history includes `baseline-v0.7.9` (`0ee7e14`), the audited v0.7.9 (`4185d69`), and separate contour commits. `AUDIT.md` describes the historical v0.7.9 audit.

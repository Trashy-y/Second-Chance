# Second Chance v0.7.10 — contour development build

The current source adds continuous cyan height contours to the optional F6 minimap. This remains experimental and disabled by default. Launch modded tests through **Thunderstore Mod Manager**, using the isolated **SecondChance-ContourTest** profile.

The contour engine slices terrain at 4m intervals, joins shared endpoints, removes duplicate strokes, rounds corners, and emphasizes every fourth elevation. Readable native collision meshes are processed in bounded batches; raycast discoveries mask unexplored regions. The classic map and raycast reconstruction are retained. F8, radar and recovery logic are separate from this work.

Build: `dotnet build .\SecondChance\SecondChance.csproj -c Release`. Latest build: zero warnings and errors. The 20 contour topology checks and 19 recovery/radar/lifecycle engine-double checks pass. These checks do not prove in-game appearance or ReviveAPI compatibility.

**Live visual verification is in progress.** Earlier raycast-only contours were visibly fragmented. A live export found 32 readable nearby collider meshes, motivating the native geometry implementation. Do not treat the older `dist/` binaries or audit ZIP as v0.7.10 releases.

`sc_export_contours` exports diagnostic JSON and the minimap's own PNG to the test profile's BepInEx folder. It is available only with an active run and enabled minimap.

The v0.7.9 audit below is historical; its installation and validation status describe that earlier build.

---
# Second Chance v0.7.9 — audited experimental build

Risk of Rain 2 / BepInEx 5, for local single-player use. This is a working copy of the existing Visual Studio project; the original Downloads project and installed profile were not modified.

The unmodified v0.7.9 failed to compile against the installed game because `ChestRevealer.RevealedObject` is private. This patch compiles with zero warnings/errors. **In-game validation is still pending.** See [AUDIT.md](AUDIT.md) for findings, exact changes, dependencies and the test checklist.

## Build

Open `SecondChance/SecondChance.csproj` in Visual Studio, or run from this directory:

```powershell
dotnet build .\SecondChance\SecondChance.csproj -c Release -p:NuGetAudit=false
```

Requires the installed .NET SDK (verified with 10.0.402). Plugin output targets `netstandard2.1`. There are no NuGet package dependencies or floating assembly versions. Builds use the installed game's Unity/RoR2 libraries and the profile's BepInEx/ReviveAPI DLLs; referenced libraries are not copied to output.

Defaults match this PC:

- Game: `C:\Program Files (x86)\Steam\steamapps\common\Risk of Rain 2\Risk of Rain 2_Data\Managed`
- Profile: `%USERPROFILE%\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-Dev2`

Override paths when needed:

```powershell
dotnet build .\SecondChance\SecondChance.csproj -c Release -p:GameManagedDir="D:\Games\Risk of Rain 2\Risk of Rain 2_Data\Managed" -p:ModProfileDir="D:\Profiles\SecondChance-Dev"
```

ProperSave and RetryButton are required for stage retry behavior. Build warnings identify their absence. Runtime soft dependencies establish their loading order and log missing plugins without blocking F8. ReviveAPI remains a hard dependency. RiskOfOptions and DebugToolkit are optional and are not compiled into this mod.

## Controls and defaults

- F8: captured safe spawn teleport; cancels motor velocity.
- Void/near-full-health one-shot death: existing ReviveAPI route; 3 seconds of invulnerability on the new body.
- Regular deaths: two stage retries per run using the existing RetryButton/ProperSave loader. Both automatic and manual clicks consume the persistent counter. Two pink HUD hearts track the balance.
- F5: native scanner-style interactable indicators within 500 units. Off on fresh config, remembered on toggle. The inspected Dev2 profile already has radar enabled.
- F6: experimental minimap, **off by default**. Stored `Minimap/Enabled=true` explicitly opts in on subsequent launches. The inspected Dev2 config has it false.
- F7/F9/F10/F11: existing minimap style/zoom/surfaces/size controls while the minimap is enabled.

The unfinished minimap is retained. Disabled means no map panel creation, camera creation/rendering, terrain scans, point growth or mesh rebuilds. Previously created visuals are deactivated on disable, stage exit, lost body or plugin disable. Its original shaders and terrain algorithms are unchanged.

Radar uses the same game indicator prefab and icon lookup as Radar Scanner with independently owned objects. It does not add private `RevealedObject` components or modify their shared lifetime. Existing native scanner components take precedence. Cleanup affects only this mod's objects; real scanner effects may remain after F5 is turned off.

## Verification and installation

```powershell
.\Tests\RunRegression.ps1
```

This runs 19 ownership, retry and minimap lifecycle checks using extracted production methods with engine doubles. It does not run Unity or load a save. Logs and assembly hashes are under `Verification/`.

`dist/SecondChance.dll` and its PDB contain the verified Release build. For an in-game test, back up the profile's existing DLL and config, then replace only the existing SecondChance DLL in `BepInEx/plugins/SecondChance/`. Do not install a second copy. No installation has been performed by this audit.

Git baseline: `0ee7e14`, tag `baseline-v0.7.9`. The patched changes are committed separately. Source plugin version remains `0.7.9`; use the commit and DLL SHA256 in AUDIT.md to identify this experimental patch.

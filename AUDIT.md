# v0.7.9 audit — October 28, 2026

## Outcome

The original project source **does not compile against the installed game assemblies**: CS0122, `ChestRevealer.RevealedObject` inaccessible. The patched project builds successfully, **0 warnings, 0 errors**, using local assemblies. All **19 regression checks pass**. Recovery source is preserved with targeted retry-limit and single-player guards. **Unity visuals, revival timing and real checkpoint loading have not been tested in game.**

No new gameplay feature was added. No installed DLL, profile config, save or original project file was changed.

## Project and baseline

Actual Visual Studio project inspected:

`C:\Users\evolu\Downloads\SecondChance-v0.1.0-rollback\SecondChance-Starter\SecondChance\SecondChance.csproj`

Despite the folder name, its plugin source declares version 0.7.9. Its project metadata/README remained at 0.1.0 and its ReviveAPI HintPath was relative to the old Downloads location. The separate Documents/SecondChance starter is genuinely 0.1.0.

The Downloads `SecondChance-v0.7.9-recovery-radar-source.zip` contains source, README and a diff, but no project. Ignoring formatting/import order, the actual Visual Studio source differs from that ZIP only by the attempted `using static RoR2.ChestRevealer` fix. That import cannot make a private nested type accessible.

A full copy of the existing source/project was committed before edits: `0ee7e14`, tag `baseline-v0.7.9`.

Original plugin SHA256: `0C0D93ECE85733340819AC157913F332C84B5BB7C8226A40A4001130DB5ABBD5`.

## Dependencies and build setup

- .NET SDK 10.0.402; plugin target netstandard2.1.
- Installed game under `C:\Program Files (x86)\Steam\steamapps\common\Risk of Rain 2`.
- BepInEx 5, RoR2, Unity, HG, networking and character-controller assemblies are locally available.
- ReviveAPI plugin 1.3.4; ProperSave 3.1.2; RetryButton/RespawnButton plugin 1.0.2 in `SecondChance-Dev2`.
- RiskOfOptions and DebugToolkit are installed but optional; no compile-time reference was added to them.
- `SecondChance-Dev` has ProperSave and ReviveAPI but **no RetryButton DLL**. The build now defaults to Dev2, which has the required retry stack.
- Dev2 config: Interactable Radar Enabled=true, Minimap Enabled=false, MaximumRetries=2. Fresh-config defaults for both visual toggles remain false. Existing config values are respected.
- Removed floating NuGet references and corrected assembly version metadata to 0.7.9. The local reference paths are configurable MSBuild properties. Referenced game/mod DLLs are never packaged.
- `Verification/dependencies.json` records the exact inspected DLL paths, assembly identities and SHA256 hashes.

## Findings and changes

### SecondChance/SecondChancePlugin.cs

1. Removed the inaccessible private `RevealedObject` reference. Radar now creates the game's `PoiPositionIndicator` prefab and uses `PingIndicator.GetInteractableIcon`, matching the installed scanner's visual setup. Reflection resolves the private component type only for read-only coexistence checks, inside the optional radar error boundary.
2. Native game IL showed `RevealedObject` uses a shared dictionary and lifetime. Infinite lifetime could absorb equipment refreshes, and removing the component could erase their effect. Independently owned indicator GameObjects avoid that shared state. Existing native markers take precedence on the next 0.75-second refresh; their lifetime/state is never changed. A short visual overlap until that refresh is possible.
3. Radar ignores inactive/used/distant interactables, avoids duplicate indicators, and removes its objects on toggle-off, death/lost body, stage change/exit, lost authority and plugin disable/destroy. Objects are deactivated before deferred Unity destruction.
4. Extracted the existing recovery block into `UpdateRecovery` and call it before optional HUD/radar/map code. The extracted block is **verbatim identical** to the original, including spawn capture, teleport, motor velocity reset and 3-second post-revival buff. Optional visual exceptions therefore cannot skip recovery earlier in that frame.
5. Preserved minimap default=false and scan gating. Fixed reactivation of a retained minimap root/camera after an enabled stage transition or returning from menus. Hide the panel/root/camera on disabled or inactive lifecycle paths. Reset scan timers only on an actual inactive-to-active transition.
6. Added guarded cleanup for optional visuals and minimap point clearing, including partial initialization failures. The complete existing minimap HUD/render/scan/shader method block is **verbatim preserved**; no shader change or terrain algorithm rewrite was made.
7. The baseline's retry counter increased only inside the automatic path. After its 15-second timeout, manual clicks could bypass the limit. A reversible button event guard now increments/persists the counter before invoking the original RetryButton event for either path. Exhausted/recreated buttons remain blocked. The original loader and save integration are retained.
8. Constrained MaximumRetries to exactly 2, preserving its existing config key and internal used-count/run-seed keys. Kept the two pink hearts and existing death classification. Added explicit single-player/server guards. Multiplayer is outside this build's scope.
9. Added soft dependency declarations/diagnostics for ProperSave and RetryButton. ReviveAPI stays a hard dependency. Disabled/destroyed plugin instances cannot accept revival callbacks retained by ReviveAPI.

### SecondChance/SecondChance.csproj

Replaced NuGet/floating references and fragile relative ReviveAPI path with installed assembly references, overridable `GameManagedDir`/`ModProfileDir`, correct 0.7.9 assembly version, and path/dependency checks. No automatic deployment target.

### Other files

- `.gitignore`: ignore regression scratch directory `/work/`.
- `README.md`: replaced stale 0.1.0 instructions with current build/install/defaults/testing instructions.
- `Tests/RunRegression.ps1`, `Tests/Regression.cs.template`: production-method regression harness with engine doubles; generated code goes under ignored `work/`.
- `Verification/baseline-build.log`, `release-build.log`, `regression.log`, `dependencies.json`: evidence.
- `dist/SecondChance.dll`, `SecondChance.pdb`: compiled plugin only.
- `AUDIT.md`: this report.
- `AssemblyPermissions.cs`: unchanged.

## Verification results

- Unmodified source + installed game assemblies: FAILED, CS0122, private scanner component. See baseline-build.log.
- Patched actual project, Release: PASSED, 0 warnings / 0 errors. See release-build.log.
- Regression harness: PASSED, 19 checks. Tests execute extracted production methods, covering eligibility/range, duplicate prevention, scanner precedence/expiry, cleanup, automatic/manual retry accounting, third-click rejection, recreated buttons, event restoration and map visibility/throttling. These are engine-double tests, not game integration tests.
- Source comparison confirmed original recovery block, revival-start callback and all minimap render/scan/shader methods preserved verbatim.
- `git diff --check`: passed.

Release DLL SHA256: `6226372BF6B887343E60C8708FBCB1DA3827CB55574B50C7B87C9D083458B018`.

## Required in-game smoke test

Use a backed-up local solo Dev2 profile. Keep Minimap/Enabled=false initially.

1. Confirm `Second Chance 0.7.9 loaded`, no minimap panel/camera work, two pink hearts, and normal FPS. Dev2's saved radar switch is already true; set false if testing a fully dormant visual startup.
2. Wait for safe-start capture; walk away; press F8. Confirm saved-position teleport and cancelled momentum. Check chat/menu focus still suppresses input. Repeat on another stage.
3. Toggle F5 repeatedly; open a chest, move beyond 500 units and change stages. Verify owned markers disappear. Activate real Radar Scanner before and during F5, then turn F5 off: native equipment effects must retain their normal lifetime. Check pings and destroyed interactables for stale markers.
4. Trigger a void/special death and a qualifying fatal hit from at least 90% health. Verify automatic revival and roughly 3 seconds of invulnerability, with no heart consumed. Confirm repeated special-death recoveries still work.
5. Trigger an ordinary death: RetryButton should load the protected ProperSave stage checkpoint, with one heart left. Repeat on this or a later stage: zero hearts. Third ordinary death must end the run and hide/block RetryButton. Verify the counter persists through checkpoint reloads and a continued run, and resets for a new run.
6. Test manual retry after a delayed report/automatic timeout; it must consume one retry. Confirm no extra load from double-clicking or a recreated defeat panel. The harness verifies this control flow; real UI ordering remains to be checked.
7. Opt in to F6 only after recovery passes. Toggle off again: panel and camera must stop immediately. Change stages and exit the run with the minimap enabled: no orphan map rendering in menus; the next enabled stage should reactivate correctly. Check F8 while the minimap is active and inspect any MINIMAP/RADAR error logs.

The existing run identity still uses the run seed. As in the baseline, manually starting a distinct run with the identical seed cannot be distinguished from a restored run by that field alone. Persistent run identity/ProperSave lifecycle redesign was outside this targeted patch.

# Second Chance — Risk of Rain 2 (SOURCE STARTER)

Version 0.1.0 / Milestone 1: **F8 emergency unstuck**.

This zip contains **editable C# source**, not a compiled mod. A DLL must be built on your Windows PC using Visual Studio 2026. It has **not yet been compiled or tested in the game**; changes to game APIs may require adjustments.

## Setup (Windows)

1. Install Visual Studio Community 2026 with the **.NET desktop development** workload.
2. In **r2modman**, select Risk of Rain 2 and create a separate profile called `SecondChance-Dev`.
3. In that profile install **BepInExPack**. If building hooks in later milestones, also install **HookGenPatcher** and the needed **R2API** components. Version 0.1.0 has no hooks and does not require those extra runtime packages.
4. Extract this zip to a normal work folder, e.g. `Documents\RoR2-Modding\SecondChance-Starter` (not inside the game).
5. Open `SecondChance\SecondChance.csproj` with Visual Studio. Allow NuGet package restore to complete. The project draws its compiler reference assemblies from NuGet rather than copying game DLLs.
6. Choose **Build > Build Solution** (or `Ctrl+Shift+B`). If Visual Studio reports a package-restore or missing-method problem, save the exact error and fix it before continuing.
7. From `SecondChance\bin\Debug\netstandard2.1\`, copy `SecondChance.dll` into the *test profile's* `BepInEx\plugins\SecondChance\` directory. In r2modman, find the profile location under **Settings > Browse profile folder**. Copy the `.pdb` alongside it if available (helps debugging).
8. Add Enforcer and its dependencies to your test profile; use **Start modded**.
9. In a private single-player run, wait until the chat reports a safe stage-start position, walk a short distance, and press **F8**. You should return to the saved start location.
10. Do not test it for the first time during a multi-hour run. Validate it on at least two stages and with Enforcer's dash / ground slam.

## How it works

- `Update()` runs once per Unity frame.
- `Stage.instance` identifies a newly loaded stage and resets our stored coordinates.
- `LocalUserManager.GetFirstLocalUser().cachedBody` identifies your survivor.
- `body.characterMotor.isGrounded` tells us when the survivor is standing on terrain.
- `body.footPosition` is recorded **only once** in a new stage after 0.30 seconds grounded. It is a practical approximation of the stage start (not an engine-provided spawn marker). If you run before it saves, it may differ slightly from the true spawn.
- `Input.GetKeyDown(F8)` requests recovery, while `TeleportHelper.TeleportBody()` performs the actual teleport.
- We zero out survivor velocity immediately after teleporting to avoid repeated clipping.

## Limitations / safety

- `F8` cannot rescue a survivor who has *already died*. Death recovery is a later milestone.
- In unusual stages or with altered characters, a safe grounded position might not be captured within the first 30 seconds. The feature then refuses to teleport rather than guessing.
- If the game has a special stage entrance or scripted spawn, the saved first grounded point may not be usable. Test before relying on it.
- This is built for offline/single-player use and not designed or tested for multiplayer.
- Other mods using F8 might conflict. Change `Key` in `BepInEx/config/com.secondchance.ror2.cfg` after first launch if needed.
- This version does not yet have automated checkpoint backups, and should not be trusted to preserve a run.

## Planned features (not implemented yet)

1. F8 unstuck to stage-start position — **first prototype in this zip**.
2. Revive from Void / one-shot death near last safe death position, with brief invulnerability and unlimited uses.
3. Regular-death restart at protected stage-start checkpoint, unlimited retries.
4. ProperSave integration; protect a stage checkpoint separately from a Continue / Save & Quit save; explore exact mid-stage snapshots later.
5. Minimap: fog of war ON, discovery radius **50 m**, discovered chests / shrines / teleporter ON, nearby enemies ON; map toggle M; persist exploration if mid-stage saving becomes available.

## Sources / references

- Risk of Thunder First Mod: https://risk-of-thunder.github.io/R2Wiki/Mod-Creation/Getting-Started/First-Mod/
- Assembly references: https://risk-of-thunder.github.io/R2Wiki/Mod-Creation/C%23-Programming/Assembly-References/
- Official example plugin: https://github.com/risk-of-thunder/ExamplePlugin
- BepInExPack: https://thunderstore.io/c/riskofrain2/p/bbepis/BepInExPack/

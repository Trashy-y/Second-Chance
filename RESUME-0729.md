# Resume Second Chance v0.7.29 — October 29 evening

This is the current handoff. Read before RESUME-0728.md, which retains startup/coalescing and north-up details; RESUME-0727.md retains the solid-floor/color-clipping work. The full goal remains active and incomplete. Preserve useful missed-chest reveal, text-free RoR2-like HUD, complete stable floors/slopes, recognizable stage shapes, smooth walking and performance, exact icons, F7 reference and every recovery feature. Human controls are preferred to conserve usage. Save a comprehensive handoff and pause at10%remaining if incomplete. Usage around19:34was73%primary used/74%weekly used, not at pause threshold.

## Latest human feedback and authorization

Human28feedback: fixed map/turning arrow work well enough, floor triangles settle into a coherent mesh much better; placement and radar timing remain accepted. Visual interpretation is still confusing. They asked us to watch while they moved, make the panel slightly larger, and add clear above/below/near elevation information for interactables.

We passively observed two unobstructed28game snapshots while the human moved (game clock17:47and18:19). The map stayed north-up and the arrow changed with aim; nearby routes shifted under the player. Upper and locally clipped floor views visibly blend near the survivor. Code inspection confirms both textures were composited there at0.62alpha. This informed29's central mask. These are snapshots, not a continuous video or a walking frame benchmark. Images were automatically shown in chat. No screenshots were saved from tool payloads; user's earlier settled27image remains local.

Computer Use used only node_repl+@oai/sky after reading skill/guidance/api/confirmations. Initial capture was chat-occluded; one activate_window attempt was blocked by the input guard. We did not retry activation or send movement/key/text inputs. The human brought game forward and continued controlling it. Later physicalEscape stopped the closure inventory before29install. We stopped that turn;29remained uninstalled. The human then explicitly said **"installation is ready"**, resuming installation. Fresh sky.list_apps returned no game app, shell process check found no game, then29was installed. No subsequent Escape. Do not treat automatic goal continuations as authorization to bypass a future Escape.

## Exact build and installation state

Source, Release bin, candidates/v0.7.29 and installed ContourTest DLL/PDB are29. Final DLL SHA256:
**2F0AB63B95016E5255C5B0818C2E8A139A86D1AE1DF9F31C61FF1E2C6D3643BE**.

Installed around19:35:58Eastern into:
C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest\BepInEx\plugins\SecondChance

Current preinstall save/config/log backup: Verification/checkpoint-v0729-preinstall. No save/config replacement, no other profiles touched. Preserved run has one retry used; protection flags must not be assumed. Keep checkpoint/retry state intact.28candidate retained, hashD21630915B548857F243B4D834B3DC014696050DB16EADD9A16F1F4299F37C14. Accepted dist remains21, hash1B76D140D813FFEA651F28099D959917DDA70409450CEEC2C8A4D59071F4A007.

User told29installed and to launch Thunderstore→SecondChance-ContourTest→Modded. No live29evidence or acceptance yet. Always launch viaThunderstore, never direct executable. Replace DLL only with game closed and human ready. App/window handles from the prior run are stale; get fresh returned objects if Computer Use is needed. Prefer human controls. Post a map picture in chat for every live test.

## Changes in29

- SecondChancePlugin.cs / project version29. Compact size200→220HUDunits (+10%); expanded320→336(+5%). Same primary-equipment anchor and right-screen clamp. Larger expanded circle may clamp farther left on a narrow HUD; verify visual alignment. No change to world range, zoom,512maintexture, accepted8secondbeam/2.25secondicontrail, north-up view or startup coalescing.
- MinimapSweepImage.cs: SetCutaway and ordinary UI ring geometry make the upper-view image transparent beneath the local route's solid center, with matching0.78feather transition. Outer map keeps accepted opacity and exact UV mapping. No new shader, world geometry removal or source-cache change. Route view now replaces the center instead of being double-exposed over the upper view.
- MinimapRouteWindow.cs: applies the base-image cutaway only after successful route camera rendering; disabling/hiding/clearing the route restores full base texture. Route failure cleanup also restores it. Same0.50fraction/256route texture from28. Preserve fallback when the route is unavailable.
- MapPresentation.cs: RelativeHeight classifies an interactable's physical anchor relative to survivor foot height. Within±6m is neutral, above+6m is above, below-6m is below; invalid heights neutral. No icon anchor changes.
- MinimapInteractables.cs: icons above are amber with an up-chevron badge; below are blue with down-chevron; near are ivory without a badge. Color and badge share radar alpha; opened/inactive cleanup unchanged. Badge is a child of the owned icon, disposed with it, and counter-rotates the fallback diamond icon so height direction remains screen-up/down. Export marker metadata adds relativeHeight and heightRelation(-1/0/+1). Badge offsets do not alter the icon center or projection diagnostic.
- MinimapElevationBadge.cs new tiny geometry-only UI chevron with dark outline, no text or shader lookup. Hidden for near-height targets to limit clutter.

## Checks

Final Release build against local assemblies:0warnings/errors, Verification/v0729-build.txt.
135contour/discovery/projection/echo/presentation checks: v0729-contour-tests.txt; includes height classification and neutral threshold.
15radar UI geometry checks: v0729-ui-tests.txt; verifies no upper image under central cutaway, exact UVs/circle, outside opacity, restoration when disabled, above/below mirrored chevrons, shared fade and no near-height clutter.
20recovery/F5/lifecycle checks: v0729-recovery-tests.txt. VerifyRecoverySource.py reports all six audited method bodies exactly unchanged versus4185d69. Recovery/F5 source did not change afterward.
19native scanner checks last passed28;25renderer checks last passed27. No corresponding production changes29, so did not repeat them. Desktop tests and snapshots do not prove Unity walking frame time.

During test development the first badge mirroring assertion incorrectly compared vertex order after reflection; corrected to compare mirrored geometric point sets. Production badge geometry did not need a shape change. Final15UIchecks pass. Final candidate hash above supersedes the interim29hash7D0F...before height cues; do not install that interim binary.

## Remaining live work

1. Let human launch29throughThunderstore, confirm loaded29and check map errors. Compare clarity near survivor on raised/lower routes: the local floor should replace upper imagery centrally, with a feathered boundary, no new opaque hole or UV shift. Verify F6/F7/F9/F11 transitions restore full view correctly and recovery remains isolated.
2. Check above/near/below chest/shrine cues from known positions. Amber/up means>6m above, blue/down means>6m below, ivory means within±6m. Confirm physical icon positions stay correct and opened targets disappear. The old vertical discovery band of roughly32m remains; this patch only labels discovered targets, not all stage heights.
3. Verify slightly larger panel stays above equipment and inside screen at both sizes. Preserve accepted compass and sweep behavior.
4. Still need meaningful walking frame data and fresh29geometry/icon export. F2 sc_profile_frames v0729_walk, close console and walk about25seconds, then sc_export_contours. Human controls are preferred. Latest raw JSON remains26dated19:04before current changes; it has81/81ground probes and~0.012pxiconerror but20pendingrenderpages, not settled29proof.
5. Reassess clutter from evidence. Preserve floor geometry, consistent height colors and sparse contours; no return to dense wall stripes or decorative floor hatching. F7 remains shape reference. Titanic comparison and late-stage performance still need validation; current main test is Abyssal.
6. Save fresh results, handoff, Git/source/candidate/hash and ZIP/bundle/checksums. At10%remaining do the comprehensive handoff/pause if incomplete. Native goal API retains an old paused record with no resume/edit API; explicit human resume governs. No replacement goal or automation created.

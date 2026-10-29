# Resume Second Chance v0.7.28 — October 29 evening

Read this first. RESUME-0727.md preserves detailed floor/renderer work and prior evidence. The full goal remains active and incomplete: useful missed-chest reveal, text-free game-like HUD, complete stable floors/slopes, recognizable stage features, smooth walking and optimized rendering, accurate icons, every Second Chance recovery feature. Preserve the user's 10%-remaining detailed-handoff-and-pause safeguard. Let the human control tests to conserve usage.

## Latest human feedback

On27the human confirmed floors are much clearer once settled, and accepted equipment placement and sweep timing. Remaining startup problem: scattered triangles appear before the floor meshes become coherent, especially while moving. They requested a fixed compass orientation rather than player-following map rotation, with an arrow showing aim direction. They also requested a larger circle around the survivor and explicitly clarified **larger cutaway**, not a bigger player marker. Settled27screenshot: Verification/v0727-user-settled-floor.png. Some contour clutter remains visible. F9 overview was already accepted as wide enough; keep current range/zoom. Terrain stays continuous; sweep affects interactables only. Preserve normal floor focus and F7 legacy geometry comparison.

## Current installation and backups

Source, Release bin, candidates/v0.7.28 and installed ContourTest DLL/PDB are28. DLL SHA256:
**D21630915B548857F243B4D834B3DC014696050DB16EADD9A16F1F4299F37C14**.

Human explicitly confirmed "Game is closed—install v0.7.28". sky.list_apps then returned no Risk of Rain2app; shell process check also returned no match. Installed around19:22Eastern into C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest\BepInEx\plugins\SecondChance. No config/save replacement. Preinstall save/config/log copied into Verification/checkpoint-v0728-preinstall.27candidate retained, hash2A9BE578AA2D5DC55D3B627D09B49FA586F52BF1D056F5FE3E9154E4F969194C. Accepted dist still21, hash1B76D140D813FFEA651F28099D959917DDA70409450CEEC2C8A4D59071F4A007.

User told28installed and to launch Thunderstore→SecondChance-ContourTest→Modded. They retain controls. No live28acceptance yet. Preserved run has one retry used; do not assume protective debug flags or zero retries. Never reset the checkpoint just to simplify a map test. Only launch through Thunderstore, never directly. Install only with game absent and user ready.

## Changes in28

- SecondChancePlugin.cs / project version28. Rotation pivot is fixed Quaternion.identity. Camera position(0,28,-24) preserves the tilted pitch while world+Z is north/up and+X east/right. Both styles use fixed orientation. Geometry, icon and route transforms remain shared.
- HUD arrow is retained in _minimapHudArrow. LateUpdate projects flattened aim direction through the actual terrain/camera matrices, then rotates the arrow in screen space. Vertical-only/invalid aim preserves the last usable heading. Turning the survivor no longer rotates the map or sweep. No new shader.
- MinimapRadarFrame.cs adds four cardinal ticks with a longer/brighter north tick, retaining the text-free UI.
- MinimapRouteWindow.cs enlarges the cutaway from0.36to0.50of map width (about39%larger diameter). Route texture192→256maintains detail density. Same registered XY projection, feathered edge, local height clip and per-frame camera remain. No source floors deleted.
- MapPresentation.cs new pure helper defines heading math and display readiness. Source scanning/indexing finish before a costly display build pauses scanner work. Ordinary pending floor cells coalesce before display. Crucially, cache backpressure permits early publication even with pending cells so the bounded cache cannot deadlock. Existing complete pages stay displayed while new data prepares.
- In normal terrain view, raycast floor fallback patches wait until source/index/cell preparation settles; they no longer appear as temporary scattered triangles during native loading. F7 retains legacy fallback behavior. Genuine unreadable/missing-native regions can still use validated ray fallback after preparation. Initial terrain may remain blank longer before the first coherent cohort; live startup latency must be measured. Do not claim the entire startup issue solved solely from tests.
- Accepted placement,8secondperiod/2.25secondiconfade, radius/zoom, solid floor height-band colors, F5 and recovery bodies remain unchanged.

## Checks

Release build against local assemblies:0warnings/errors, Verification/v0728-build.txt.
132contour/discovery/projection/echo/presentation checks, v0728-contour-tests.txt. Cardinal aim, scale invariance, invalid aim, coalescing and cache-pressure escape covered.
19native scanner checks, v0728-native-tests.txt. New120k-face fixture straddles cell boundaries above cache budget: display coalesces, publishes bounded batches under pressure, settles without starvation, retains all20floor tiles.
8UIgeometry checks, v0728-ui-tests.txt; circle/feathered cutaway geometry retained. Actual larger-camera projection is still a live check.
20recovery/F5/lifecycle checks, v0728-recovery-tests.txt. VerifyRecoverySource.py confirms all six audited bodies unchanged versus4185d69.
25renderer checks last passed27, including1,000varied slopes; renderer production code unchanged28, so not repeated. Tests are engine doubles / desktop geometry, not Unity frame time or visual acceptance.

## Computer Use this continuation

Read computer-use SKILL.md plus guidance/api/confirmations. Used node_repl+@oai/sky only. Listed apps, selected the unique returned game window and requested ONE read-only capture. It was occluded by the chat window; the map was not visible, so it provides no map evidence. No activation, click, key, text, movement or other game input was sent. Later list_apps verified game closed before installation. No new Escape. Do not automate Codex UI. The screenshot was automatically displayed in chat; do not decode/re-emit it for inspection. Human-provided settled27picture is saved instead.

If later testing requires Computer Use, rehydrate fresh returned window objects, follow the skill, honor physicalEscape, and provide a map picture in chat for every live test. Prefer human controls; no need to take over to gather ordinary exports.

## Next

1. Let user launch28throughThunderstore. Confirm fresh log version and absence/presence of map errors. Verify world orientation stays fixed through full turns; arrow points correctly along actual routes/cardinal directions, icons stay registered and sweep is independent of aim.
2. Compare freshly loaded terrain and walking into new areas versus27startup. Existing floors must stay stable; new native cells should arrive coherently rather than prompting repeated whole-map fallback builds. Check time to first usable map and whether continuous travel delays updates too long. If blank-start delay is excessive, optimize measured scanner/index/page staging without returning to temporary noisy floor triangles or raising caps blindly.
3. Verify larger cutaway exposes nearby routes and remains aligned at both F9zooms and F11sizes. Check routeProjectionError from sc_export_contours and actual visual edge. Solid upper floors still occlude distant lower paths outside cutaway; current scope deliberately enlarges local visibility rather than deleting layers.
4. Some clutter remains; judge after north-up/larger cutaway. Preserve floor geometry and recognizable shapes. Do not add back vertical walls or dense4mcontours without evidence. F7 remains the modeling reference.
5. Still need meaningful walking frame capture, floor probes and current icon/opened-removal evidence. F2 sc_profile_frames v0728_walk, close console and walk about25seconds, then sc_export_contours. Latest raw export before28is still26dated19:04, with81/81ground probes but20pending render pages; do not claim settled28coverage. No current walking report exists.
6. Update current handoff, Git, candidate hashes and restore archives after evidence or changes. At10% remaining, finish comprehensive handoff and pause if incomplete. No new automation or replacement goal. Native goal API cannot resume/edit its old paused record; explicit human resume governs.

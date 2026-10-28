# Adjustable reveal and stable map detail — v0.7.15 candidate

Baseline before the first changes: `a1c7e8f` (preserved v0.7.13 candidate). The subsequent v0.7.14 work is committed as `2d118f9`. Initial original baseline remains `0ee7e14`; audited recovery baseline is `4185d69`.

## Exact implementation changes

- `SecondChance/SecondChancePlugin.cs`: text-free square slate/silver HUD below currency; staged CPU mesh work targeting 1.5ms slices with atomic Unity mesh publication; source scans pause while a build reads them; cancel unfinished work on disable/stage clear. Rotation and translation continue every frame. Remove heading-triggered full rebuilds. Keep minor contours when native terrain appears; retain validated legacy rims. Up-facing contour ribbons and crossed structure ribbons preserve visibility while rotating. Configurable reveal defaults to 256m, accepts 64–512m, and adjusts in 64m steps with configurable [ / ] keys. F9 remains independent zoom.
- `SecondChance/MinimapSurfaceRenderer.cs`: separate cached native cell meshes; completed visible cells no longer compete for a shared display-face budget. Reuse GPU geometry when its content/elevation band is unchanged, retain prior completed cells while sources are pending, and destroy cells leaving the active view or on stage cleanup. Uses the same existing floor materials and world scale.
- `SecondChance/TerrainExploration.cs`: larger adjustable reveal disks; interpolate ordinary movement, avoid corridors across teleports, accumulate sub-metre movement before revealing again.
- `SecondChance/MapDiscovery.cs`: shared radius for interactables; preserve discovered volumes; avoid revisiting an unchanged position/radius. Height remains bounded to nearby floors.
- `SecondChance/MinimapInteractables.cs`: pass configured radius into discovery; existing world-anchor projection remains unchanged.
- `SecondChance/NativeTerrainContours.cs`: build visible cells/contour segments incrementally, cache ceilings per build, query native terrain for the active view radius, retain steep upward-facing slope corners, apply cutaway per narrow column.
- `SecondChance/SurfaceChunkCache.cs`: build a spatial face index incrementally; clip only candidate faces for each cell; keep huge faces in a bounded-index fallback list; retain up to 2,048 cells / 240,000 faces; compact obsolete eviction records so they cannot retain old geometry indefinitely. Complete-cell publication and genuine openings are preserved.
- `SecondChance/TerrainCutaway.cs`: narrow-column ceilings and exact subdivision of confirmed roof cells; adjacent slope area remains intact.
- `SecondChance/SecondChance.csproj`: version 0.7.15; same installed game/mod assembly references.
- `Tests/ContourTests/Program.cs`: radius edits while stationary, persistent discovery after reducing radius, distant-face indexing, huge triangles, wide cache retention, and adjacent-slope/roof cutaway coverage.
- `Tests/Regression.cs.template`, `Tests/RunRegression.ps1`: exercise production cancellation when an unfinished minimap build is disabled.

## Verification

- Release build: 0 errors, 0 warnings.
- 79 terrain/discovery/projection checks, 20 radar/retry/lifecycle checks, and 8 cached renderer checks pass (107 total).
- Source comparison: UpdateRecovery, OnCharacterDeath, TryAutomaticRetry, GuardRetryButton, RefreshOwnedRadarMarkers, and ClearOwnedRadarMarkers match audited v0.7.9 exactly.
- Minimap default is still false. F5 remains independent. Known working shader remains `Hopoo Games/Deferred/Standard`.
- v0.7.14 was launched through Thunderstore's ContourTest profile. F6 hide/reenable passed; two pink hearts remained visible. F8 received input but the pod had not yet provided a valid safe spawn, so that check did not establish a successful teleport. No Second Chance minimap exceptions were recorded. Pre-index candidate icon error was 0.016 pixels. Its worst measured mesh slice was 10ms, so the 1.5ms scheduling target is not a hard maximum; Unity uploads and individual operations remain atomic.
- User gameplay feedback on the final indexed v0.7.14: “stutter is gone”; radius remained too small and detail disappeared during movement/loading. v0.7.15 addresses those follow-ups. Radius controls were checked live (256m → 320m → 256m) with saved config values. F7 comparison was captured at one coastal spawn: the enhanced view retained curving coast/cliff shapes around the same platform outlines visible in classic mode. A follow-up export showed nativeSurfaceFaces exactly 24,000, confirming the shared display cap could still discard detail; independent cached cell meshes now replace that cap. The final renderer was then tested through Thunderstore: 41,444 native surface faces retained, 835 complete chunks, 0.020px icon projection error, and no Second Chance map exceptions. F6 hid and restored the complete cached terrain; F9 close/overview and F11 expanded view worked. Worst recorded CPU slice was 6.6ms (whole staged build 68.6ms, spread across frames). These diagnostics are not a sustained walking frame-time benchmark. The isolated character is left with DebugToolkit protection and enemy spawning disabled for continued inspection.

## Evidence

`Verification/wide-smooth-final.png` shows the indexed v0.7.14 in a moving test run. `wide-smooth-test1.png/.json/.log` record the preceding candidate. `adjustable-detail-build.log`, `adjustable-detail-tests.log`, `adjustable-detail-regression.log`, and `adjustable-detail-cached-renderer-tests.log` cover v0.7.15. `adjustable-detail-holographic-overview.png` and `adjustable-detail-legacy-overview.png` capture the comparison before the final fill-cache fix. Existing upstream R2API/ReviveAPI compatibility warnings remain; these checks do not prove special-death hook compatibility on the installed game revision.

Final live evidence: Verification/adjustable-detail-final.json, Verification/adjustable-detail-final.log, and Verification/adjustable-detail-final.png. Final DLL SHA256: ACEE9749D0AFA0DB5BE63575781859EF805BC8996F89ED90036E14602E950387.


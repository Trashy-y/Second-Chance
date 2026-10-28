# v0.7.17 candidate — floor cache investigation

Development resumed from af5e416. Candidate is incomplete: floor retention needs live verification, tall-wall culling remains pending, and currency alignment needs a final visual check.

## Evidence

At (-83.95, -149.34, -259.58) in Abyssal Depths, the diagnostic scanner recorded 758 whole-source evictions, 44 pending meshes, 97,594 retained source faces and only 4,221 displayed native faces. Of 71 physics-confirmed ground probes, 54 lacked native coverage. Physics normals agreed with transformed winding normals; mirrored-floor rejection was not the cause in these samples. See Verification/resume-diagnostic-reference-area.json.

A different cave location (-140.65, -138.52, -612.75) settled with no evictions. Close view retained all 40 floor probes; overview reached 103,259 displayed faces and 0.015 px maximum icon projection error. This is a failure tied to the larger overlapping source working set, not a stage-wide absence of readable collision floors.

The unprotected test run also exercised ordinary recovery: log records retries 1/2 and 2/2, then No retries remaining. Run ends. This was incidental testing; it does not validate special-death compatibility.

## Candidate changes

- NativeTerrainContours.cs: bounded per-source diagnostics; 200k upward-face cache replaces 100k after measured Abyssal cache churn; publish sources once per completed collider batch instead of restarting the floor index after every collider.
- SecondChancePlugin.cs: align minimap from native currency bounds each enabled update, preserving resize/layout response. Export floor probes, source/cache statistics, currency hierarchy. Add solo-only sc_test_position x y z debug command for repeatable comparisons. Recovery methods and known shader unchanged.
- SecondChance.csproj: candidate version 0.7.17.
- Tests/NativeTerrainTests: link actual scanner/index/cutaway with physics/time doubles. Seven checks cover 120k retained floor faces, complete per-tile coverage, settled overlap queries, additive discovery, and stage cleanup. These do not measure Unity frame time.

Release build: 0 warnings, 0 errors. Existing 86 contour + 10 renderer + 20 lifecycle/radar/retry checks passed before the scanner fixture; seven scanner checks also pass. Six audited recovery/radar method bodies match 4185d69. Current candidate has not yet completed live validation.

## Next live check

Launch only Thunderstore Mod Manager, SecondChance-ContourTest, Modded. Load the saved Abyssal test run. Enable god/no_enemies explicitly, F6 if needed. Use sc_test_position -83.95 -149.34 -259.58, wait for the staged scanner/index to settle, then sc_export_contours. Check evictions, pending source count, coverage probes and screenshot against the failing JSON. Test F9 overview and walking/rotation for retained detail. Show a map picture for each test. Inspect exported currencyHierarchy before another alignment adjustment. Restore lower-floor coverage before judging tall-wall cutaway changes.

Computer Use was stopped with Escape once; user subsequently explicitly authorized game control again. v0.7.17 candidate was installed in ContourTest and launched through Thunderstore. A later allocation-only currency helper refactor is built locally but not yet installed; do not confuse local DLL with that running candidate.

Packaging update: final DLL hash 002E24D8F3C27ADD41604F7216D0C1B02949BDE180D033AFF2E1DF0DF1044287 matches dist and installed ContourTest DLL. The allocation-only helper is included. Profile PDB remains locked after two attempts; matching final PDB is in dist/archive. Development paused at explicit user request; use PAUSED-HANDOFF.md as the authoritative continuation entry point.

# v0.7.12 native surface renderer

Baseline: `before-native-surface-map` at `a45a6ef` (tested v0.7.11). The user authorized changing the rendering approach to improve readability.

## Changes

- `SecondChance/SurfaceClipper.cs` (new): allocation-reusing triangle clipping against explored 12m cells and the elevation cutaway. Actual triangle slopes are retained. Barycentric point coverage keeps a fallback floor on a different level and avoids filling holes outside a triangle.
- `SecondChance/NativeTerrainContours.cs`: retains upward-facing collision triangles during the existing incremental mesh pass, caps the cache at 100,000 faces in addition to the prior contour/edge limits, and builds fog-clipped filled surfaces with bounded cell work and a 24,000-face output budget. Existing ceiling detection remains active. Native structures are limited to 180 short strokes to reduce clutter.
- `SecondChance/SecondChancePlugin.cs`: uses the real mesh faces as primary floor fills in holographic mode. Raycast patches and their outlines are suppressed where a native floor covers the same point and height; unreadable meshes retain the legacy fallback. When native fills are present, only major 16m contour tiers remain. Adds native-surface counts to diagnostics; version becomes 0.7.12.
- `SecondChance/SecondChance.csproj`: version 0.7.12.
- `Tests/ContourTests/ContourTests.csproj`, `Program.cs`: link the production clipper and add seven geometry checks.

No game mesh is changed. Raycasts are still used for discovery, ceiling evidence, and fallback geometry, but are no longer the primary floor reconstruction method on readable terrain. Classic mode is retained. The proven shader, disabled-by-default setting, upper-left placement, and native interactable markers are retained. Recovery and F5 method bodies compare unchanged against the audited v0.7.9 source.

## Build and checks

Local Release build: 0 warnings, 0 errors (`Verification/surface-build.log`). 42 geometry/discovery checks and 19 recovery/radar/lifecycle checks pass (`surface-tests.log`, `surface-recovery-regression.log`). The latter use engine doubles; they do not certify installed ReviveAPI hook compatibility.

Test DLL SHA256: `42E6D5EFF9FC4C9D507B877767F8D89977FD6E9E542D1D354005C019D73E97B1`.

Live visual validation is in progress in the isolated Thunderstore profile. No newer build is packaged until the live result has been inspected.

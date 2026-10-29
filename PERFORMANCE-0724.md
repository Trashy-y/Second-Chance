# v0.7.24 performance and floor contrast trial

This is a candidate, not a claim that every minimap requirement is complete. Accepted sweep timing remains 12 seconds per rotation with a 7.5-second fading trail. UI alpha and circular frame are unchanged.

## Measured before the optimization

v0.7.23, central Abyssal Depths, expanded overview, protected solo character, fixed world/camera position, 120 warmup frames then 1,200 measured frames. Console closed, game foreground, no screenshots/input during sampling.

| Mode | Mean ms | p95 ms | Frames above 25 ms |
| --- | ---: | ---: | ---: |
| Native | 16.6674 | 16.6844 | 0 |
| Legacy F7 | 16.6674 | 16.6843 | 0 |
| Off F6 | 16.6674 | 16.6842 | 0 |

These samples are limited by the game's 60 FPS cap. They prove stable stationary frame delivery at this location, not spare GPU/CPU headroom, walking performance or a worst-case late-stage result. Raw reports are under Verification/v0723-central_*_a.json.

Settled central native export: 199,499 retained source faces, 204,308 displayed faces, no pending source meshes or render pages, 71/71 floor probes covered, maximum icon error 0.0114 pixels, route Camera.Render CPU average 1.3747 ms. The auxiliary camera's CPU submission time is not GPU duration.

Titanic Plains v0.7.23 spawn: 88,971 source faces, 104,040 displayed faces, no pending meshes/pages, 54/54 covered probes, maximum icon error 0.0087 px. Source diagnostics show the largest cached mesh has 26,107 upward triangles here, and 21,829 in central Abyssal; neither hits the independent 100k per-mesh source safeguard.

## What changed in 24

MinimapSurfaceSweep previously projected each page centre and all eight corners through TransformPoint and Camera.WorldToViewportPoint every frame. In the orthographic map, projection is affine. The camera/root matrix now projects three basis vectors once per frame. Each page still projects its centre; its extent radius is obtained by four signed sums of the projected axes. Opposite corners have equal length. The resulting disk matches the old corner bound, rounded outward by 0.00001 viewport units to avoid false culling from float rounding. A perspective fallback preserves the previous method if camera type changes.

For 91 pages, this removes 728 TransformPoint/WorldToViewportPoint corner pairs per frame. This is a reduction in work, not a measured FPS gain. Terrain cells, faces, contours, material bands, icon anchors and sweep clock are unchanged. ProjectedBounds.cs has deterministic coverage tests for 1,000 skewed/reflected/scaled cases plus a full sweep comparison: the optimized radius never culls a page the original radius would show. Total contour checks: 107. Production Release: zero warnings/errors.

Native filled floor materials also receive 0.25 emission through the already-used _EmColor/_EmPower properties of Hopoo Games/Deferred/Standard, guarded with HasProperty. This aims to keep floor tints readable in dark stages while leaving contour cores stronger. The alpha, geometry, height bands and legacy style are unchanged. sc_floor_contrast 0..0.5 allows a reversible visual comparison during the same process; its default is 0.25 and it resets on restart. Live validation is recorded separately in SESSION-2026-10-29.md.

## Limits and next useful measurements

The shared contour mesh still draws behind the masked UI sector; only filled terrain pages are culled by sweep. Pages enclosing the player remain conservatively active. The route camera still submits a second view. Do not claim all faded terrain rendering is eliminated.

Before a broader renderer rewrite, obtain a protected walking sample and inspect late-stage/overhang cases. Watch the SurfaceChunkCache 240k stored-face / 2,048 chunk limits: a visible footprint exceeding its budget could cause repeated eviction/request work even though the display retains old complete pages. This is a code-review concern, not a reproduced live defect; current controlled exports settle below the cap. Do not increase caps or discard geometry without evidence.

The first 24 checkpoint load was left unprotected too long and died to a Beetle. Logs prove the exhausted two-retry limit blocked another automatic/manual retry. Continuing ended and removed that isolated ProperSave checkpoint. A new isolated run was started (seed 1874669462031419827), with both pink hearts reset normally; god1/no_enemies1/kill_all were explicitly applied and verified. Do not describe the old checkpoint as still available or compare different seeds as identical interactable layouts. Original Downloads and Dev profiles remain untouched.

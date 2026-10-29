# Goal audit — v0.7.26, October 29 evening

The previous turn made progress: source changed, tests passed, the candidate was installed after human confirmation that the game was closed, and Git/restore artifacts were saved. This turn confirms the loaded version, measures discovery work, and records the human's acceptance of F9 range. The full goal remains incomplete.

| Requirement | Current authoritative evidence | Conclusion / next evidence |
|---|---|---|
| Reveal missed interactables at a useful distance | Config is adjustable 64–512m, default256m. Human replied **“F9 overview is wide enough”** this turn. MapDiscovery tests verify enlarged discovery, persistence and radius changes. | Overview range is accepted. Preserve it; do not expand the camera or radius without new evidence. Actual chest visibility and sweep clarity still need the current build's feedback. |
| Remove text from map UI | EnsureMinimapHud creates frame, texture, pulse and arrow; no label/Text component. Human25 HUD screenshots contain no map text. | Satisfied in the inspected UI. Keep notifications outside the map. |
| Fix slope-corner holes without inventing floors | Exact clipping, same-column cutaway and area-preservation tests pass. Earlier Titanic live probe sets passed;25cache-pressure fixture retains40/40cells with no repeated stationary publications. | Useful examples and synthetic correctness are proven. Current26 Abyssal floor coverage is not yet verified. Need fresh floor probes plus visual comparison; do not claim every stage is gap-free. |
| Eliminate walking stutter, optimize without losing quality | Bounded staged builds, grouped cached pages and25pressure fix are in source. Earlier capped stationary frame samples are documented separately. This turn's desktop discovery profile has sub-millisecond median/p95 but occasional higher samples. | No new Unity walking measurement yet. User was given sc_profile_frames v0726_walk; inspect its report before further optimization. Desktop/JIT results cannot prove Unity smoothness or identify the source of a game hitch. |
| Combine readable legacy shapes with clear floors/depth | Human25 normal/F7 screenshots show excessive contour clutter and simpler legacy solid silhouettes.26keeps solid cliffs/rims plus native floors and only major contours, with no wide contour underlay. | Implemented candidate; not accepted visually yet. Pending human comparison and fresh export. |
| Fit the RoR2 HUD and preserve recognizable stage geometry | Circular translucent text-free HUD, existing shader, native interactable sprites;26uses actual equipment image bounds with6HUDunit gap. | Equipment placement was broadly acceptable on25but too high.26placement and style need visual confirmation in compact/expanded sizes. Recognizability across Titanic/Abyssal remains a live acceptance task. |
| Latest sweep behavior |26production terrain update has no radar-discovery context, no sweep masking or page culling. Icon echo helper is gated to actual beam crossings and uses6speriod/3.75strail. Tests cover first ping, fade, expiration, repeated rotation and angular seam. | Local behavior verified. Human must confirm steady terrain and icon-only returns in game. |
| Accurate icons and preservation of recovery | Shared transform/physical footprint anchors retained; earlier live chest opening/removal and small projection error documented. Six audited recovery/F5 bodies remain identical;20regression checks pass.25log also records ordinary death→RetryButton→1/2consumed→checkpoint restore. | No recovery rewrite. Current26 projection/opened-removal check still pending. Special-death live compatibility remains a historical limitation, not something map tests prove. |

## Discovery profile

`dotnet run --project Tests/ContourTests/ContourTests.csproj -c Release --no-restore -- --discovery-profile`

The opt-in fixture measures the actual MapDiscovery and TerrainExploration classes together for600checks along a turning route with a raised section. It is a desktop .NET operation profile, not a game benchmark. Raw output: v0726-discovery-profile.txt.

-256m: median0.078ms, p950.407ms, max5.070ms; initial7.811ms; ~8.8MB allocated over the route.
-512m: median0.149ms, p950.500ms, max7.426ms; initial12.504ms; ~18.2MB allocated over the route.

These results do not justify replacing discovery storage before a Unity walking capture. Stationary600check totals include an initial relocation to the stationary point; do not quote them as a pure stationary-loop microbenchmark. No production code or installed DLL changed during this audit.

## Next

Let the human keep controls. Read the pending26visual feedback, fresh log and exports. Preserve the10%-remaining handoff/pause safeguard. Do not mark the full goal complete from this audit.

# v0.7.20 rotating radar candidate

Requested by the user after reporting v0.7.19 smoother. Baseline commit b6c68ea preserves the prior candidate.

Changed files:
- RadarSweep.cs: pure shared clockwise angular age/fade and conservative circle-sector visibility.
- MinimapSweepImage.cs: UI textured sector using the existing UI rendering path. No shader lookup.
- MinimapSurfaceSweep.cs / MinimapSurfaceRenderer.cs: disable fully faded cached floor pages using projected mesh bounds. No discovery reset or geometry removal.
- MinimapRadarPulse.cs: continuous beam sharing the sweep clock.
- MinimapInteractables.cs: fade scanner icons in place, retain original projection and native icons.
- MinimapRouteWindow.cs: fade the local cutaway with the same sweep.
- MapElevation.cs: finer near-player height thresholds, all distant layers retained.
- SecondChancePlugin.cs: wire sweep, export visible-page count/timing, retain every 4m contour.
- SecondChance.csproj: version0.7.20.
- ContourTests project/Program: ten sweep/hill checks.
- README/CURRENT-HANDOFF: active status and known limits.

Build: Release using installed RoR2/Unity/BepInEx/ReviveAPI references; 0warnings,0errors. 96 contour/sweep +18 cached renderer +12 native scanner +20 lifecycle/retry/radar checks passed (146total). Six recovery/radar method bodies match audited baseline. These engine-double checks do not prove Unity performance.

Installed DLL and PDB after normal console quit; launched only through Thunderstore SecondChance-ContourTest Modded. DLL SHA256 57F7B8F3EFA91D1D56CBA4A0E3FD2A4AC372A6F93507DAB54E8F83A2008C3A6F; dist matches. Runtime log confirms0.7.20. Human loaded checkpoint and began live test; guard respected. v0720-live-sweep.png shows active sector and fading icons; BepInEx log window obscures its top. No same-position FPS or page-count measurement yet. The checkpoint restored one previously used retry and safe spawn correctly. This session did not repeat F8 or death recovery live.

Limits / next checks:
- Shared contour mesh still submits; only floor-page draws are culled. Late-stage performance is unproven.
- Floor page bounds are conservative and pages around the player may stay enabled throughout the rotation.
- Local cutaway uses a tessellated feathered circle; inspect for faint residual visibility close to its center when the sector has faded.
- Need controlled overview export when all source/render queues settle, visible-page count, same-position FPS, icon projection, F6/F7/F8, raised route and Titanic Plains checks.
- Pending user feedback on sweep lifetime and hill clarity. Goal stays active.

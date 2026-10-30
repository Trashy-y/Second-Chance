# v0.7.32 stage simulation evidence

Five distinct stages; debug stage transitions and timer calibration, six additional ordinary random items per stage. God mode protects a level-one Commando; natural enemy spawning stays enabled. This is stationary high-population stress, not a completed ordinary-play loop. Stage six was not entered. Both views were timed on every stage.

| Scene | Stage/items | Monsters compact/expanded | Frame mean off/compact/expanded ms | Map-related CPU compact/expanded ms | Ground probes |
|---|---|---|---|---|---|
| village | 1 / 6 | 40.0 / 40.0 | 16.67 / 16.68 / 16.70 | 1.33 / 1.64 | 66/66 |
| goolake | 2 / 12 | 15.2 / 17.2 | 16.67 / 16.67 / 16.70 | 1.18 / 1.52 | 32/32 |
| frozenwall | 3 / 18 | 40.0 / 40.0 | 16.70 / 16.70 / 16.71 | 1.40 / 1.99 | 26/26 |
| dampcavesimple | 4 / 24 | 40.0 / 40.0 | 16.76 / 17.10 / 18.92 | 1.87 / 2.40 | 71/71 |
| skymeadow | 5 / 30 | 38.3 / 40.0 | 16.68 / 16.70 / 16.71 | 1.51 / 1.69 | 80/80 |

Most samples hit the 60 FPS cap; they do not demonstrate spare headroom. Central Abyssal expanded p95 was33.35ms, a remaining performance defect. CPU instrumentation covers optional-visual Update and LateUpdate callbacks (including synchronous route-camera rendering), not automatic main-camera or GPU cost. Monster populations varied during sequential samples. No builds, screenshots or Git work ran during the timed windows; short tool/clock boundaries remain a limitation. Ground probes establish coverage only at sampled positions, not every pixel or layer.

All paired sequences completed and restored the original view. Render queues were zero at report completion. Full metadata and raw frame intervals are retained in each stage folder. Snapshots were exported before the sequence, so compare their timestamp/position to the per-view load metadata rather than claiming identical states.

## Full HUD screenshots

- [Verification\v0732-stage-matrix\dampcavesimple\compact-hud.png](Verification\v0732-stage-matrix\dampcavesimple\compact-hud.png)
- [Verification\v0732-stage-matrix\dampcavesimple\expanded-hud.png](Verification\v0732-stage-matrix\dampcavesimple\expanded-hud.png)
- [Verification\v0732-stage-matrix\dampcavesimple\expanded-start-hud.png](Verification\v0732-stage-matrix\dampcavesimple\expanded-start-hud.png)
- [Verification\v0732-stage-matrix\frozenwall\compact-start-hud.png](Verification\v0732-stage-matrix\frozenwall\compact-start-hud.png)
- [Verification\v0732-stage-matrix\frozenwall\expanded-hud.png](Verification\v0732-stage-matrix\frozenwall\expanded-hud.png)
- [Verification\v0732-stage-matrix\goolake\compact-hud.png](Verification\v0732-stage-matrix\goolake\compact-hud.png)
- [Verification\v0732-stage-matrix\goolake\expanded-hud.png](Verification\v0732-stage-matrix\goolake\expanded-hud.png)
- [Verification\v0732-stage-matrix\goolake\expanded-start-hud.png](Verification\v0732-stage-matrix\goolake\expanded-start-hud.png)
- [Verification\v0732-stage-matrix\skymeadow\compact-start-hud.png](Verification\v0732-stage-matrix\skymeadow\compact-start-hud.png)
- [Verification\v0732-stage-matrix\skymeadow\expanded-hud.png](Verification\v0732-stage-matrix\skymeadow\expanded-hud.png)
- [Verification\v0732-stage-matrix\village\compact-hud.png](Verification\v0732-stage-matrix\village\compact-hud.png)
- [Verification\v0732-stage-matrix\village\expanded-hud.png](Verification\v0732-stage-matrix\village\expanded-hud.png)

# T12 results

## Summary

This task only measures the published guidance path. No planner decision changed. Shop 2 Finish, Area C Finish with leave off, and Area C Intermediate with leave off keep the T11b fingerprints, hours, diesel, assist counts, and drivability warnings. The boundary is the valid-cell mask (`Grid.ContainsWorldXy` and `Grid.MetresOutside`), not an AGD polygon. `LeaveField.Push` is set from `AllowLeaveField` for the whole engine run (`HaulBuilderEngine.cs:63`, and again in `GuidancePlanner.cs:234`). Unset stays inside (`LeaveField.Allowed` is true only when that scope is true).

Almost all of the centreline that leaves the mask is blade-up, and almost all of that length is a join-repair connector or a transit-planner manual assist. Blade-down centrelines barely leave. The machine footprint (7 ft either side of a 14 ft width) leaves on a much larger set of edge lanes, lineups, and exits whose centreline stays in the mask. Of the blade-up segments whose centreline leaves, only a small share can be replaced by an in-field path from the existing Dubins connector, hard-wall join, or transit planner without moving either end. Replacing those few legs changes deterministic time by about +0.012 h on Shop 2 and by a few thousandths of an hour downward on both Area C runs.

## Build and tests

- Build: pass (Release). The pre-existing SixLabors.ImageSharp 2.1.7 NU1902 and NU1903 warnings remain.
- Tests: `BoundaryCrossingMeasureTests` — 3 passed, 0 failed, 0 skipped.
- Failed test names: none in that filter. The fast suite was not re-run.

## Reference runs

Settings: Shop 2 Finish uses `settings/shop2.json` (`allowLeaveField` false). Both Area C runs use the T11b copy `output/profiles/T11b/area-c-noleave.json` (`allowLeaveField` false). Intermediate adds `--plan-profile Intermediate`. AgGrade Designer was not edited.

Area B, the cross-road field, Area C with leave on, and the Shop 2 entry run were not re-run. This task does not change the haul list. Their numbers are not estimated here.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness | Drivability warnings | Hauls with cut but no dump | Matches baseline? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish, leave off | 3036 | 182.00968464817942 | 227.51210581022428 | 7824.314742177686 | 99.860 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 | 8 | 0 | yes, `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68` |
| Area C | Finish, leave off | 152 | 9.917044229602318 | 12.396305287002898 | 420.59254693024 | 43.190 | 1010.386 | 840.991 | 37.548 / 144 | 7.464 / 183 | 8.625 | 0 | 0 | yes, `75186f9b24323d58b3f65db91f422f51b58c42c07cd7f54c257e0eb1a96cd9f7` |
| Area C | Intermediate, leave off | 78 | 3.9698058251455612 | 4.962257281431952 | 171.7399847015956 | 76.148 | 913.776 | 761.472 | 74.001 / 181 | 144.158 / 1310 | 14.966 | 0 | 0 | yes, `24c04d00c52c9e645fa271a11e38ec5dadba04289db208de524ee71a5e799640` |

Manual assists, from the published lifecycle: Shop 2 653, Area C Finish 156, Area C Intermediate 26. These three fields have no east road, so the lifecycle clock is the published clock.

## Acceptance checks

- Shop 2 Finish fingerprint `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`: PASS. 3036 hauls, 182.00968464817942 h, scheduled 227.51210581022428 h, diesel $7824.314742177686, 653 assists.
- Area C Finish leave off fingerprint `75186f9b24323d58b3f65db91f422f51b58c42c07cd7f54c257e0eb1a96cd9f7`: PASS. 152 hauls, 9.917044229602318 h, scheduled 12.396305287002898 h, diesel $420.59254693024, 156 assists, 0 drivability warnings.
- Area C Intermediate leave off fingerprint `24c04d00c52c9e645fa271a11e38ec5dadba04289db208de524ee71a5e799640`: PASS. 78 hauls, 3.9698058251455612 h, scheduled 4.962257281431952 h, diesel $171.7399847015956, 26 assists, 0 drivability warnings.
- No planning or guidance behaviour change: PASS. The published segments are not rewritten. `LifecycleJoinRepair.TryHardWall` is called only by the measure. The join-repair mark is a side set the planner does not read. `summary.json` is written before the measure runs. Guidance timing of the published segments matches the published deterministic and scheduled hours on all three fields.

## What was measured

A stretch is a contiguous run of 0.1 m samples outside the mask. A piece with one end outside contributes half its length. The max distance is the farthest sample, so it can be short by up to about half a sample. Histogram bins are that stretch max: under 0.5 m, 0.5–2, 2–5, 5–10, over 10 m. A point exactly on a cell's far edge can fail `ContainsWorldXy` (floor indexing steps into the next bin) while `MetresOutside` is 0, because the valid cell rectangle is closed on that edge. Those samples count as outside with distance 0 and fall in the under-0.5 m bin.

The footprint is the centreline shifted 7 ft (2.1336 m) to each side. `EquipmentWidthFt` is 14. The existing leaving-connector line counts repaired connectors only (transit, return, grade turn, manual assist) with a vertex half-step. This measure counts every published phase, sampled at 0.1 m, so its centreline metres are a little higher. Both are reported. They are not forced to match.

### Shop 2 Finish

Published leaving line: 1473 connectors, 35117.45473619043 m outside, farthest 18.736404438270256 m west on route 25 TurnToGrade. Sides north 244, east 647, south 417, west 643. Warnings if leaving were forbidden: 1284. Published drivability warnings stay 8.

Centreline: 1944 stretches, 35227.599 m outside, max 18.736404 m west. Histogram: 313, 654, 300, 340, 337.

Footprint: 6036 stretches, 63353.474 m outside, max 20.868594 m west. Histogram: 757, 3514, 943, 446, 376.

Centreline by phase (blade, phase, origin, stretches, metres, max m):

| Blade | Phase | Origin | Stretches | Metres | Max m |
|---|---|---|---|---|---|
| up | TurnToGrade | join repair | 265 | 12462.598 | 18.736 |
| up | Transit | join repair | 432 | 10299.889 | 18.141 |
| up | ManualAssist | transit planner manual assist | 1036 | 7313.952 | 2.609 |
| up | TransitToNextCut | join repair | 188 | 5127.113 | 13.537 |
| down | Fill | coverage lane | 2 | 7.834 | 1.295 |
| down | Grade | coverage lane | 2 | 7.834 | 1.295 |
| down | Cut | coverage lane | 4 | 5.330 | 0.431 |
| up | Transit | lifecycle planner transit | 7 | 1.195 | 0.137 |
| up | TurnToGrade | lifecycle planner straight (corridor bridge or sampled join) | 6 | 1.056 | 0.107 |
| up | ExitFill | lifecycle planner exit straight | 1 | 0.399 | 0.066 |
| up | LineupGrade | lifecycle planner lineup | 1 | 0.399 | 0.066 |

Blade-up centreline is 35206.600 m. Blade-down centreline is 20.999 m. The published connector total is 35117.455 m. The extra centreline metres are the 0.1 m sample against that connector's vertex half-step, plus about 21 m of blade-down centreline the connector line does not count.

Footprint by phase, largest first: join-repair grade turns 264 stretches / 12729.510 m (max 20.869); manual assist 1091 / 11762.040 m (max 4.724); join-repair transits 436 / 11201.623 m (max 20.274); join-repair returns 185 / 5808.873 m (max 15.670); cut lanes 412 / 2932.842 m (max 2.015); lifecycle straight grade turns 563 / 2925.463 m; cut lineups 691 / 2799.010 m; fill exits 544 / 1879.272 m; fill lanes 244 / 1854.533 m; grade lineups 493 / 1743.016 m; grade lanes 216 / 1667.121 m; lifecycle transits 306 / 1523.961 m; cut exits 204 / 1398.500 m; fill lineups 111 / 761.218 m; grade exits 103 / 708.003 m; lifecycle straight transits 39 / 703.542 m; lifecycle returns 126 / 678.635 m; lifecycle straight returns 8 / 276.311 m.

Blade-down runs with the centreline outside: 8. Blade-down runs with only the footprint outside: 756. Edge cells touched by those runs: 547. An edge cell is a valid cell with a north, east, south, or west neighbour missing or invalid. Volume is design supply for cut, design demand for fill, and demand or else supply for grade. A cell is billed once, to the first outside blade-down run that samples it. Edge cut 1240.084 BCY, edge fill 992.842 BCY, edge grade 0 BCY.

Blade-up centreline crossings (one segment, not one stretch): 1485. Avoidable without moving either end: 44. Not avoidable: 1441. The 44 winners were Dubins 29, hard-wall join 3, transit search 12, manual assist 0. Forward-detour searches used while measuring: 2254. Reasons the other 1441 cannot be replaced:

| Count | Why |
|---|---|
| 789 | heading correction exceeds the 30 deg operator limit |
| 646 | only an exterior curve fits (EXTERIOR_MANUAL_CURVE) |
| 5 | the search result still samples outside the mask (AUTO_FORWARD_DETOUR) |
| 1 | positional fallback contains a cusp or direction reversal |

Replacing the 44 avoidable legs, with manual-assist overhead left at the published 0 so an assist costs its motion: deterministic hours 182.009684648179 to 182.021451119919, added 0.011766471739 h. Scheduled 227.512105810224 to 227.526813899899, added 0.014708089674 h. Diesel at the published rate $42.988453 per deterministic hour: added $0.505822.

### Area C Finish, leave off

Published leaving line: 313 connectors, 6386.40135215256 m, farthest 18.422087691355735 m east on route 5 TurnToGrade. Sides north 146, east 168, south 167, west 147. Warnings if leaving were forbidden: 273. Published drivability warnings: 0.

Centreline: 538 stretches, 6438.113 m, max 18.422088 m east. Histogram: 136, 208, 89, 60, 45.

Footprint: 1408 stretches, 9723.105 m, max 20.554424 m south. Histogram: 358, 713, 206, 63, 68.

Centreline by phase:

| Blade | Phase | Origin | Stretches | Metres | Max m |
|---|---|---|---|---|---|
| up | Transit | join repair | 100 | 2361.074 | 14.166 |
| up | TurnToGrade | join repair | 31 | 1522.912 | 18.422 |
| up | ManualAssist | transit planner manual assist | 318 | 1325.635 | 2.573 |
| up | TransitToNextCut | join repair | 53 | 1203.015 | 12.311 |
| down | Cut | coverage lane | 22 | 20.315 | 0.772 |
| down | Grade | coverage lane | 2 | 1.639 | 0.259 |
| down | Fill | coverage lane | 2 | 1.639 | 0.259 |
| up | TransitToNextCut | lifecycle planner transit | 3 | 0.698 | 0.097 |
| up | Transit | lifecycle planner transit | 4 | 0.589 | 0.090 |
| up | TurnToGrade | lifecycle planner straight (corridor bridge or sampled join) | 1 | 0.399 | 0.161 |
| up | ExitFill | lifecycle planner exit straight | 1 | 0.099 | 0.010 |
| up | LineupGrade | lifecycle planner lineup | 1 | 0.099 | 0.010 |

Blade-up centreline is 6414.520 m. Blade-down centreline is 23.593 m. The published connector total is 6386.401 m.

Footprint by phase, largest first: join-repair transits 109 / 2611.723 m (max 16.233); manual assist 274 / 2287.448 m (max 4.387); join-repair grade turns 31 / 1543.346 m (max 20.554); join-repair returns 52 / 1345.257 m (max 14.433); cut lanes 169 / 423.857 m; cut lineups 140 / 281.177 m; lifecycle transits 92 / 232.773 m; fill lanes 91 / 170.399 m; fill exits 88 / 134.454 m; grade lanes 70 / 124.589 m; cut exits 64 / 119.020 m; grade lineups 69 / 108.587 m; lifecycle straight grade turns 56 / 106.382 m; lifecycle returns 38 / 94.923 m; fill lineups 36 / 81.202 m; grade exits 27 / 56.789 m; lifecycle straight transits 2 / 1.181 m.

Blade-down runs with the centreline outside: 17. Footprint only: 175. Edge cells: 192. Edge cut 94.675 BCY, edge fill 57.043 BCY, edge grade 0 BCY.

Blade-up centreline crossings: 324. Avoidable: 15. Not avoidable: 309. Winners: Dubins 12, hard-wall join 0, transit search 3, manual assist 0. Forward-detour searches: 459.

| Count | Why |
|---|---|
| 168 | only an exterior curve fits (EXTERIOR_MANUAL_CURVE) |
| 134 | heading correction exceeds the 30 deg operator limit |
| 5 | positional fallback contains a cusp or direction reversal |
| 1 | the search result still samples outside the mask (AUTO_FORWARD_DETOUR) |
| 1 | leaves from outside the mask (Transit) |

The last row is a published end that is already outside. The builders refuse an outside pose when leaving is forbidden, and moving the pose would move the work.

Replacing the 15 avoidable legs: deterministic hours 9.917044229602 to 9.913827188928, added −0.003217040675 h. Scheduled 12.396305287003 to 12.39228398616, added −0.004021300843 h. Diesel at $42.411079 per deterministic hour: added −$0.136438. The in-field replacements are slightly shorter than the published legs.

### Area C Intermediate, leave off

Published leaving line: 42 connectors, 660.7036242987491 m, farthest 16.208888970504344 m south on route 57 TurnToGrade. Sides north 19, east 18, south 23, west 23. Warnings if leaving were forbidden: 25. Published drivability warnings: 0.

Centreline: 86 stretches, 665.927 m, max 16.233409 m south. Histogram: 37, 32, 9, 3, 5.

Footprint: 500 stretches, 1804.718 m, max 18.285895 m south. Histogram: 167, 288, 32, 5, 8.

Centreline by phase:

| Blade | Phase | Origin | Stretches | Metres | Max m |
|---|---|---|---|---|---|
| up | TurnToGrade | join repair | 6 | 221.267 | 16.233 |
| up | ManualAssist | transit planner manual assist | 52 | 184.034 | 2.412 |
| up | Transit | join repair | 8 | 167.795 | 9.826 |
| up | TransitToNextCut | join repair | 9 | 88.172 | 4.596 |
| down | Cut | coverage lane | 4 | 3.872 | 0.430 |
| up | TurnToGrade | lifecycle planner transit | 2 | 0.299 | 0.034 |
| up | Transit | lifecycle planner transit | 3 | 0.288 | 0.047 |
| up | TransitToNextCut | lifecycle planner transit | 2 | 0.199 | 0.007 |

Blade-up centreline is 662.055 m. Blade-down centreline is 3.872 m. The published connector total is 660.704 m.

Footprint by phase, largest first: manual assist 50 / 414.750 m (max 4.151); join-repair grade turns 6 / 233.976 m (max 18.286); lifecycle transits 99 / 210.516 m; join-repair transits 8 / 198.441 m (max 11.959); lifecycle grade turns 101 / 197.743 m; cut lanes 94 / 196.838 m; join-repair returns 8 / 121.349 m (max 6.475); fill lanes 32 / 75.088 m; grade lanes 30 / 73.504 m; lifecycle returns 24 / 50.169 m; cut lineups 29 / 18.904 m; grade lineups 13 / 10.073 m; fill lineups 4 / 2.267 m; join-repair fill exits 2 / 1.100 m.

Blade-down runs with the centreline outside: 3. Footprint only: 65. Edge cells: 149. Edge cut 88.374 BCY, edge fill 43.442 BCY, edge grade 0 BCY.

Blade-up centreline crossings: 48. Avoidable: 8. Not avoidable: 40. Winners: Dubins 4, hard-wall join 0, transit search 3, manual assist 1. Forward-detour searches: 57.

| Count | Why |
|---|---|
| 21 | only an exterior curve fits (EXTERIOR_MANUAL_CURVE) |
| 15 | heading correction exceeds the 30 deg operator limit |
| 3 | the search result still samples outside the mask (AUTO_FORWARD_DETOUR) |
| 1 | positional fallback contains a cusp or direction reversal |

Replacing the 8 avoidable legs: deterministic hours 3.969805825146 to 3.967571528723, added −0.002234296423 h. Scheduled 4.962257281432 to 4.959464410904, added −0.002792870528 h. Diesel at $43.261558 per deterministic hour: added −$0.096659.

### Why leave-off still draws these paths

Checks that consult `AllowLeaveField` (through `LeaveField.Allowed`):

- `ConnectorPlanner.Connect` (`ConnectorPlanner.cs:158`) refuses an outside endpoint, and otherwise keeps a word that stays inside or fails with "Every minimum-radius Dubins candidate leaves the raw field."
- `TransitPlanner` gentle bend (`TransitPlanner.cs:1222`) rejects a sample outside the mask when leave is off.
- `TransitPlanner` alignment (`TransitPlanner.cs:1321`) refuses a heading correction over 30 degrees. That is a refusal, not a path that leaves. It is the largest "not avoidable" reason on Shop 2 (789 of 1441).
- `RunSequencer.AvailableStraight` (`RunSequencer.cs:2177`) clips the lineup to the last in-field sample when leave is off. That is why lineups are almost absent from the centreline tables and show up in the footprint.
- `RunSequencer.CanBeginTurn` (`RunSequencer.cs:1961`) treats a turn that leaves as legal when leave is on, and checks a 90 degree arc when leave is off.
- `FlowRibbonContinuation.TurnIsAllowed` (`FlowRibbonContinuation.cs:438`) checks the flag for haul search. It does not build the published lifecycle path.

Builders that still emit an outside path when leave is off:

- `LifecycleJoinRepair.TryRepair` reads `LeaveField.Allowed` (`LifecycleJoinRepair.cs:312`) and then accepts the curve with `PathIsDrivable(..., true)` (`LifecycleJoinRepair.cs:329`). The comment there says a tangent curve that had to leave the mask is still a legal join. `BuildTangentPath` (`LifecycleJoinRepair.cs:497` and `:520`) keeps the shortest leaving Dubins word when no in-field tangent exists, unless `LeaveFieldMeasure.RejectsOutsidePaths` is set. The published repair does not set that. The shadow repair does, which is the "warnings if leaving were forbidden" count. Join repair is the longest centreline class on every field.
- `TransitPlanner.ConnectUncached` (`TransitPlanner.cs:513`) calls `TryExteriorConnector` (`TransitPlanner.cs:958`) after the in-field attempts fail. The exterior connector does not read `LeaveField.Allowed`. It uses the one-cell strip (`FieldEdgePolicy`, allowance = one cell) and can return `EXTERIOR_MANUAL_CURVE` with success and `LeavesField` true. That is the second-largest refusal when the measure treats the mask as a hard wall (646 on Shop 2, 168 on Area C Finish, 21 on Area C Intermediate).
- `LifecyclePlanner.BuildDirectCorridorBridge` (`LifecyclePlanner.cs:2292`) accepts points that sit in the same one-cell strip and can mark `MANUAL_EDGE_CORRIDOR_BRIDGE`. It does not read `LeaveField`. On these three runs the centreline length from lifecycle straights and transits is about 1–3 m. The footprint of those same legs is hundreds to thousands of metres, because the body crosses while the centreline stays in.
- `LifecyclePlanner.AppendDirectJoin` (`LifecyclePlanner.cs:3088`) draws a two-point straight between the poses when the transit fails, including a heading past 30 degrees. There is no field test. T11b made a pass without ribbon drive points do this. On these three runs that straight is a small part of the centreline.
- `TripGuidance.PreferField` (`TripGuidance.cs:4463`) prefers an in-field word, and when none stays inside still draws the shorter leaving path (`TripGuidance.cs:4486`). These three runs have no east road, so this builder did not produce their published field path.

Coverage lanes do not inset by half the equipment width. The centreline of a cut, fill, or grade run on an edge cell usually stays in the mask (8, 17, and 3 runs on the three fields). The 7 ft offset does not (756, 175, and 65 further runs).

## Anything outside the brief

The measure records which published segments join repair rebuilt, and it calls `LifecycleJoinRepair.TryHardWall` while scoring avoidability. Planning does not read the mark set and does not call `TryHardWall`. No published point, hour, or diesel figure moved. Output dumps under `output/profiles/T12/` were not committed.

## Questions / concerns for the architect

The published path leaves because a few builders treat "success" as a legal join even when the sample is outside the mask. The existing hard-wall tools, pointed at the same two poses, can replace only 44 of 1485 Shop 2 blade-up crossings, 15 of 324 on Area C Finish, and 8 of 48 on Area C Intermediate. Doing so adds 0.012 deterministic hours and $0.51 on Shop 2, and shortens both Area C clocks by a few thousandths of an hour. The rest are refused by a rule that already exists: the 30 degree heading limit, the one-cell exterior curve, a cusp in the positional fallback, or an end pose that is already outside.

Should the published join repair stop using `PathIsDrivable(..., true)` and the leaving-word fallback at `LifecycleJoinRepair.cs:329` and `:520` when `AllowLeaveField` is false, and use the same hard-wall path the shadow repair already builds?

Should `TryExteriorConnector` (`TransitPlanner.cs:513`, method at `:958`) and `BuildDirectCorridorBridge` (`LifecyclePlanner.cs:2292`) refuse the one-cell strip when leave is off? Today a successful exterior curve is still a success.

`AppendDirectJoin` (`LifecyclePlanner.cs:3088`) has no field test. On these runs it is a small centreline length. Is the T11b straight join still what you want when the boundary is a hard wall?

The footprint of edge lanes is a separate question from the centreline. Shop 2 has 756 blade-down runs whose centreline stays in and whose body does not, on 547 edge cells carrying 1240.084 BCY of design cut and 992.842 BCY of design fill. Grade volume on those cells is 0 on all three fields. Should a hard wall include the machine body, or only the tractor centreline?

Headings past 30 degrees are the largest Shop 2 refusal (789). Those poses have no in-field connector under the current operator limit. Should that limit stay a refusal?

`TripGuidance.PreferField` (`TripGuidance.cs:4486`) still draws a leaving path for a road course. It did not produce these three field paths. Say if a later hard-wall change should include it.

## Output locations

- `output/profiles/T12/shop2-finish/` — `summary.json`, `boundary.txt`, `trace.txt`, `stats.txt`, `drivability.txt`, `predicted.agd`
- `output/profiles/T12/area-c-finish-noleave/` — same set
- `output/profiles/T12/area-c-intermediate-noleave/` — same set

`boundary.txt` is the measurement. `summary.json` is the plan, written first.

## Commit

Branch `profiles`. Work commit `e9f38a4`, message "Measure field-boundary crossings with leave-field off so a later fix can see what leaves, without changing the plan."

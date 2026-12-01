# T08 results

## Summary
The blade-up cap now declines a piece when the driven hop to it (exit straight, forward connector, entry straight) is longer than the cap. Earlier hops on the same haul do not add up, and a finished haul is not split. The trace reports the longest single driven gap, the longest per-haul total, the total driven blade-up, and the pieces declined. The curve report and the drivability check both judge an isolated join by the existing 8° allowance and everything else by the heading change over one turning radius (22.5 ft, 6.86 m) against the existing 1.02/R limit. Leave-field counts every connector the guidance drives. Finish haul-list fingerprints match T07. The measured gap on a capped run is still longer than the cap, because the connector the lifecycle actually drives is longer than the connector priced while the piece is being chosen. That is reported below and was not given a second fix.

## Kept and reverted
Kept from the stopped run, because it is decisions 1 and 3: the per-hop cap, the driven-distance estimate at the existing decline sites (flow ribbon, leftover packer, sweep passes), the four measurement figures, `NoteLifecycle` on every connector, and the shadow repair that runs even when leaving is allowed so the forbidden-warning line is measured.

Reverted: the change to how `GuidanceTiming` counts tight curves, and the two timing tests that went with it. The speed model is the T07 code. The published curve count comes from the drivability window, not from the timing chord.

## Build and tests
- Build: pass (`ProfileReport` Release, and the test project). ImageSharp 2.1.7 vulnerability warnings are the pre-existing ones.
- Tests: the fast suite (`Category!=Slow`) from a side output folder was 362 passed, 6 failed, 0 skipped, 368 total. Two of those six (`DebugTraceTests.EnabledTraceWritesOptionsAndDecisions`, `DebugTraceTests.TraceOnWithoutAFileNameIsRejected`) look for `DotNET/Fixtures` four levels above the assembly. The side folder is one level short, so they throw "AGD file not found". Re-run from the default `bin/Release/net8.0` output, both passed. Counting that re-run, the suite is 364 passed, 4 failed, 0 skipped.
- The four failures are from the T07 list of ten. The other six from that list passed in this run:
  - `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup` — cut exit lineup 0.00 m is under 0.95 of the equipment length.
  - `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan` — 44 cells off the finish tolerance, worst -1222.8 mm at (0, 6).
  - `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut` — no cut depth reported as left out.
  - `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength` — the deferred cells are labelled field-edge heading, not the short-run reason.
- T07's other six (the curvature throws on routes 35, 37, and 39, the cache release, the guidance-progress route, and the route-image count) passed. The window no longer treats a short chord as a tight curve, which is the check those throws were hitting.
- No `testhost` or `dotnet` process was left running. See the end of this file.

## Reference runs
Settings are the T07 files. Finish passes `--plan-profile Finish` and does not set the cap, so the cap stays 0. Area C Intermediate passes `--plan-profile Intermediate` and does not set the cap, so the preset stays 30 m. Andy's row is the Designer header on the Area C source: Finish, grade tolerance 25.4 mm, min load 25%, residue sweep on, cap 29.8704 m, lineup Current, allow leave yes. The Designer AGD is gone. The source AGD is the known re-export (different cell count and volumes from the temp AGD in the Designer trace).

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness | Drivability warnings | Hauls with cut but no dump | Matches baseline? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish | 3036 | 182.010 | 227.512 | 7824.31 | 99.9 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 mm | 8 | 0 | yes, fingerprint `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68` |
| Area B | Finish | 86 | 6.077 | 7.597 | 262.50 | 64.7 | 856.621 | 713.837 | 22.890 / 52 | 0.913 / 21 | 18.606 mm | 0 | 0 | yes, `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b` |
| Area C | Finish | 163 | 11.193 | 13.991 | 487.43 | 40.6 | 1018.847 | 846.764 | 20.130 / 80 | 9.666 / 236 | 6.774 mm | 0 | 0 | yes, `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605` |
| Cross-road | Finish | 3043 | 191.122 | 238.902 | 8210.96 | 99.2 | 46447.352 | 38706.126 | 120.340 / 379 | 0.717 / 20 | 11.931 mm | 10 | 0 | yes, `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216` |
| Area C | Intermediate | 71 | 3.524 | 4.406 | 154.66 | 80.3 | 876.609 | 730.505 | 146.031 / 340 | 140.262 / 1272 | 20.714 mm | 0 | 0 | no. T07 was `ef0a798e725abc866910354c245082e0e4864fede19e02cc3cd2516c9e36d4c0`. This run is `8618d463577aa946cd301efce6c3dcde04572374766e5429175850c65c7ee4eb` |
| Area C | Andy 29.8704 m | 63 | 3.814 | 4.767 | 167.06 | 87.9 | 851.963 | 709.969 | 184.367 / 424 | 147.816 / 1309 | 21.563 mm | 0 | 0 | no. Designer trace was 77 hauls, fingerprint `b2f273e0…`. CLI before this cap change was 76 hauls, `89867b7b2f768e80d1a6cbe1bc0ac2cb57d150e0dac21eaae5dda132ab1e558a` |

Area B, Area C Finish, and cross-road hours, diesel, roughness, cut, dumped, residue, and land plane match the T07 stats to the recorded digit. Shop 2 cut, dumped, residue, land plane, and roughness match T07. Shop 2 hours and diesel do not. See the question below.

Shop 2 warnings went from 6 to 8. Cross-road went from 5 to 10. Both counts equal the curve count. Cross-road hours did not move. The extra warnings are the far side of a manual assist, which the old check did not report once the route had already failed. Cross-road routes 548, 2654, 2664, 2753, and 2860 are the same five as T07. Each now has `ExitCut` meeting `ManualAssist` and `ManualAssist` meeting `LineupCut`. Shop 2 kept routes 513, 2558, 2768, and 2890, each with both sides, and no longer warns on T07 routes 1449 and 2680.

### Area C Intermediate, before and after
T07, cap as a straight-line sum: fingerprint `ef0a798e…`, 73 hauls, 3.646 det h, 4.557 sched h, $159.77, mean load 79.84%, residue 105.97 BCY / 261 cells, roughness 16.977 mm, drivability 0, manual assists 0, blade-up total 2355.2 m and longest haul sum 165.3 m.

This run, same preset (30 m, Join1m, not edited): fingerprint `8618d463…`, 71 hauls, 3.524 det h, 4.406 sched h, $154.66, mean load 80.3%, residue 146.031 BCY / 340 cells, roughness 20.714 mm, drivability 0, cycle violations 0, manual assists 0, longest single gap 95.6 m, longest per-haul total 242.4 m, total 2688.5 m, pieces declined 2245.

### Cap sweep
The preset was not changed. Each row sets only `--max-blade-up-m`. "Off" is 0. Andy's other settings stay as in the trace header. Intermediate's other settings stay the preset.

| Settings | Cap m | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Residue BCY | Longest single gap m | Longest per-haul total m | Total blade-up m | Pieces declined |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Andy | off | 75 | 4.599 | 5.749 | 199.08 | 79.0 | 80.950 | 130.776 | 348.541 | 5213.980 | 0 |
| Andy | 29.8704 | 63 | 3.814 | 4.767 | 167.06 | 87.9 | 184.367 | 205.021 | 391.815 | 4348.682 | 4030 |
| Andy | 60 | 63 | 3.780 | 4.725 | 165.52 | 87.9 | 186.812 | 206.319 | 391.815 | 4349.980 | 3852 |
| Andy | 100 | 74 | 4.344 | 5.431 | 188.26 | 79.4 | 97.499 | 130.776 | 348.541 | 4636.389 | 27 |
| Andy | 150 | 75 | 4.599 | 5.749 | 199.08 | 79.0 | 80.950 | 130.776 | 348.541 | 5213.980 | 0 |
| Andy | 200 | 75 | 4.599 | 5.749 | 199.08 | 79.0 | 80.950 | 130.776 | 348.541 | 5213.980 | 0 |
| Intermediate | off | 75 | 3.949 | 4.937 | 173.32 | 79.5 | 69.636 | 98.653 | 207.405 | 3505.527 | 0 |
| Intermediate | 30 (preset) | 71 | 3.524 | 4.406 | 154.66 | 80.3 | 146.031 | 95.574 | 242.408 | 2688.519 | 2245 |
| Intermediate | 60 | 75 | 3.777 | 4.722 | 165.89 | 78.7 | 81.774 | 98.653 | 207.405 | 3268.651 | 13 |
| Intermediate | 100 | 75 | 3.949 | 4.937 | 173.32 | 79.5 | 69.636 | 98.653 | 207.405 | 3505.527 | 0 |
| Intermediate | 150 | 75 | 3.949 | 4.937 | 173.32 | 79.5 | 69.636 | 98.653 | 207.405 | 3505.527 | 0 |
| Intermediate | 200 | 75 | 3.949 | 4.937 | 173.32 | 79.5 | 69.636 | 98.653 | 207.405 | 3505.527 | 0 |

Andy at 150 m and 200 m is the same plan as Andy with the cap off (`d9750be4…`). Intermediate at 100 m, 150 m, and 200 m is the same plan as Intermediate with the cap off (`332ddf19…`).

## Acceptance checks
- Cap is the driven hop between consecutive cut pieces, checked while the piece is chosen, and a finished haul is not split: PASS as a planning rule. The measured hop on the published path is still over the cap. See the question.
- Trace labels are longest single driven gap, longest per-haul total, total driven blade-up, and pieces declined: PASS. Andy's trace line is "Longest single driven gap 205.0 m, longest per-haul total 391.8 m, total driven blade-up 4348.7 m. Pieces declined 4030."
- Cap sweep on Area C Intermediate and on Andy's settings, preset left at 30 m: PASS. Table above.
- Finish fingerprints unchanged: PASS. Shop 2 `44540fe7…`, Area B `5b499caa…`, Area C `31992f7c…`, cross-road `9684d1c2…`.
- Curve report and drivability use the same window and the same count: PASS. Area C Finish 0 and 0. Area C Intermediate 0 and 0. Andy 0 and 0. Shop 2 8 and 8. Cross-road 10 and 10.
- Path builder not changed for curves: PASS. No path-builder edit.
- Tight bends, per leg: PASS as a report. Area C Finish, Area C Intermediate, and Andy's 29.87 m run have 0 window bends on lineup, cut, transit, fill, grade, and exit, and 0 joins. The tightest window on each is 6.856 m, which is the tractor radius and is inside the 1.02 allowance, so it is not a bend. Shop 2 has 0 window bends on those legs and 8 joins: `ExitCut` to `ManualAssist` on routes 513 (170°), 2558 (180°), 2768 (177°), and 2890 (175°), and `ManualAssist` to `LineupCut` on the same four routes (136°, 180°, 177°, 174°).
- Leave field counts every connector: PASS as a measurement. Andy's published path (cap 29.87 m, 63 hauls) reports 173 leaving connectors, 4506.4 m outside, farthest 20.70 m north on route 56 Transit. Sides: north 67, east 91, south 108, west 79. Warnings if leaving were forbidden: 0. The 191 connectors, 5333.1 m, and 15.58 m farthest were the scan of the pre-change path (76 hauls, `output/profiles/T08/area-c-andy-before/measurement.txt`, route 4 TurnToGrade). That haul list is not the one this cap builds.
- Pre-existing failures did not grow: PASS. 4 of the old 10 still fail. None were added.
- Processes closed: PASS.

## Anything outside the brief
`DotNET/ProfileReport/MeasurementDump.cs` writes `measurement.txt` beside each run (gaps, the window bends, and the leaving connectors). The stopped run's dump was the evidence the decisions used. It now reports the window instead of the timing chord.

The shadow repair runs when leaving is allowed, on a copy, so "warnings if leaving were forbidden" is a number instead of "not measured". The published segments are the ones repaired with leaving allowed. Area C Finish, where leaving is allowed and this shadow is new, kept the T07 fingerprint and the T07 hours.

## Questions / concerns for the architect
The priced hop is shorter than the hop the lifecycle drives. On Andy at 29.87 m the longest published gap is 205.0 m (route 63, straight 112.46 m, ExitCut 13.0 + Transit 179.1 + LineupCut 13.0, from (704155.8, 4036019.7) to (704053.4, 4035973.1)). All 51 gaps on that run are over 30 m. At a 100 m cap the planner declines 27 pieces and the longest published gap is still 130.8 m. At 150 m and 200 m it declines nothing, and the plan matches the cap-off plan, whose longest gap is also 130.8 m. Intermediate at the 30 m preset declines 2245 pieces and the longest published gap is 95.6 m. Those long transits are between cut runs of a haul that was already accepted. I did not add a second decline at that point.

The 9–12° vertices about (704037, 4035968) to (704046, 4035973) do not fail the window. No Area C run has a window tighter than 6.856 m. A bend fails only when the net heading change over 6.86 m is more than 1.02 radians (about 58°). Separate 9° kinks inside that window stay under the limit. I did not change the path builder.

Shop 2 Finish keeps the haul list, the volumes, and the roughness, and the loaded guidance is 64.3 m longer than the T07 trace (1,747,217.993 m to 1,747,282.280 m). Unloaded distance is the same to the recorded digit (999,942.2399 m). Deterministic hours move from 182.000 to 182.010, scheduled from 227.500 to 227.512, diesel from 7823.86 to 7824.31. The cap is off and the timing model was reverted. Area C Finish, Area B, and cross-road match T07 hours to the digit, including Area C where the new shadow runs. I do not have a cause for the Shop 2 64 m.

Andy's leave-field count is 173 / 4506.4 m / 20.70 m, not 191 / 5.3 km / 15.6 m. The 191 figures are the pre-change haul list. Cap-off Andy (75 hauls) is 182 connectors, 4884.7 m, farthest 23.96 m south on route 48 Transit.

## Output locations
- `output/profiles/T08/shop2-finish`, `area-b-finish`, `area-c-finish`, `cross-road-finish`
- `output/profiles/T08/area-c-intermediate` and `area-c-intermediate-cap-0`, `-60`, `-100`, `-150`, `-200`
- `output/profiles/T08/area-c-andy` (29.8704 m) and `area-c-andy-cap-0`, `-60`, `-100`, `-150`, `-200`
- `output/profiles/T08/area-c-andy-before` is the pre-change measurement and was not regenerated

Each directory has `stats.txt`, `trace.txt`, `summary.json`, and `measurement.txt`.

## Commit
Branch `profiles`. Work commit `ec57738`, message "Report blade-up as one driven hop, and judge curves over one turning radius."

## Processes
No `testhost` or `dotnet` process was left running after the suite, the reference runs, and the debug-trace re-run.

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

# T08c

## Summary
The cap now prices the hop the lifecycle drives, and a cut run that whole_plan splits out of one planner piece is omitted when that hop is over the cap. Cap off does neither, so the Finish haul lists are unchanged. On every capped Area C run the longest published blade-up gap is within the cap, and `gaps_over_cap` is 0. Shop 2 Finish still has the 64 m loaded-distance move from T08. The cause is below. It was not changed.

## Kept and reverted
Kept: one lifecycle measurement for the growth price (`MeasureCutHop`: exit straight, the connector `AppendWorkSequence` would keep, and the lineup). No second Dubins estimate. Intra-piece omission goes through the existing `cut_omitted` list. The haul is not split and nothing is re-planned after that.

Piece marks had to be carried onto the pass whole_plan actually sequences. A mark that dies when cleanup strips cells, a speck is merged, or a loose cell is spliced onto a run cannot tell an intra-piece split from an inter-piece join. The mark is rebuilt from the cells that remain. A thin-cut or cluster trip is one piece. Cap off does not read the mark, so this does not move a Finish list.

## Step A
The pre-change dumps (`output/profiles/T08c/area-c-andy-before`, `area-c-intermediate-before`) still priced with Dubins, and the piece marks were not on those passes (`marked_hauls=0`). They are not an inter/intra split. The phase strings are. Andy at 29.87 m had 51 published gaps, every one over 30 m. The longest is route 63: driven 205.02 m, Dubins price 209.07 m, straight 112.46 m, ExitCut 13.0 + Transit 179.1 + LineupCut 13.0. Transit is the long leg. A straight gap of 2.6 m still has about 50 m of transit, because the connector is the turnaround, not the chord. Exit and lineup are about a machine length. Intermediate at 30 m had 50 gaps of the same shape.

After the marks survive, those over-cap hops are intra-piece: one planner piece that whole_plan could not cut in one run. The lifecycle price of the hop matches the driven length (delta 0.00 m). On Andy at 100 m the inter-piece hops do too. Route 65, six pieces: driven 63.31 m, priced 63.31 m, straight 21.09 m, ExitCut 13.1 + Transit 37.1 + LineupCut 13.1. Six inter-piece gaps on that run, each with delta 0.00 m.

## Build and tests
- Build: pass (`ProfileReport` Release to `DotNET/ProfileReport/bin/T08c`, and the test project). ImageSharp 2.1.7 warnings are the pre-existing ones.
- Tests: fast suite `Category!=Slow` from the default output, 364 passed, 4 failed, 0 skipped, 368 total.
- The four failures are the same four that remained after T08:
  - `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup`
  - `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan`
  - `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut`
  - `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength`

## Reference runs
Finish passes `--plan-profile Finish` and does not set the cap. Area C Intermediate passes `--plan-profile Intermediate` and does not set the cap, so the preset stays 30 m. Andy's row is Finish, grade tolerance 25.4 mm, min load 25%, residue sweep on, cap 29.8704 m, lineup Current.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness | Drivability warnings | Hauls with cut but no dump | Matches baseline? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish | 3036 | 182.010 | 227.512 | 7824.31 | 99.9 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 mm | 8 | 0 | yes, `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68` |
| Area B | Finish | 86 | 6.077 | 7.597 | 262.50 | 64.7 | 856.621 | 713.837 | 22.890 / 52 | 0.913 / 21 | 18.606 mm | 0 | 0 | yes, `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b` |
| Area C | Finish | 163 | 11.193 | 13.991 | 487.43 | 40.6 | 1018.847 | 846.764 | 20.130 / 80 | 9.666 / 236 | 6.774 mm | 0 | 0 | yes, `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605` |
| Cross-road | Finish | 3043 | 191.122 | 238.902 | 8210.96 | 99.2 | 46447.352 | 38706.126 | 120.340 | — | 11.931 mm | 10 | 0 | yes, `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216` |

Shop 2 hours and diesel are the T08 figures, not the T07 figures. See the question. Area B, Area C Finish, and cross-road hours match T07.

### Cap sweep
`gaps_over_cap` counts published hops longer than the cap plus 5%. It is 0 when the cap is off. Cut BCY per deterministic hour is `cut_bcy / deterministic_hours`. Andy at 29.8704 m and Andy at 30 m are the same plan.

| Settings | Cap m | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | BCY / det. h | Residue BCY | Longest gap m | Longest haul sum m | Total blade-up m | Gaps over cap | Pieces declined |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Andy | off | 75 | 4.599 | 5.749 | 199.08 | 79.0 | 911.340 | 198.143 | 80.950 | 130.776 | 348.541 | 5213.980 | 0 | 0 |
| Andy | 29.8704 | 63 | 3.050 | 3.813 | 130.18 | 87.8 | 851.336 | 279.115 | 184.684 | 0.000 | 0.000 | 0.000 | 0 | 3959 |
| Andy | 30 | 63 | 3.050 | 3.813 | 130.18 | 87.8 | 851.336 | 279.115 | 184.684 | 0.000 | 0.000 | 0.000 | 0 | 3959 |
| Andy | 60 | 68 | 3.174 | 3.967 | 135.69 | 83.0 | 868.555 | 273.676 | 151.143 | 55.153 | 73.491 | 310.257 | 0 | 3223 |
| Andy | 100 | 75 | 4.342 | 5.427 | 187.34 | 79.1 | 912.209 | 210.111 | 78.355 | 90.406 | 256.856 | 3424.321 | 0 | 74 |
| Andy | 150 | 75 | 4.599 | 5.749 | 199.08 | 79.0 | 911.340 | 198.143 | 80.950 | 130.776 | 348.541 | 5213.980 | 0 | 0 |
| Andy | 200 | 75 | 4.599 | 5.749 | 199.08 | 79.0 | 911.340 | 198.143 | 80.950 | 130.776 | 348.541 | 5213.980 | 0 | 0 |
| Intermediate | off | 75 | 3.949 | 4.937 | 173.32 | 79.5 | 917.541 | 232.335 | 69.636 | 98.653 | 207.405 | 3505.527 | 0 | 0 |
| Intermediate | 30 (preset) | 67 | 2.922 | 3.653 | 125.86 | 84.0 | 866.227 | 296.402 | 163.469 | 26.508 | 26.508 | 72.223 | 0 | 3407 |
| Intermediate | 60 | 75 | 3.510 | 4.388 | 152.16 | 78.7 | 908.482 | 258.804 | 80.943 | 59.461 | 150.013 | 1613.029 | 0 | 31 |
| Intermediate | 100 | 75 | 3.949 | 4.937 | 173.32 | 79.5 | 917.541 | 232.335 | 69.636 | 98.653 | 207.405 | 3505.527 | 0 | 0 |
| Intermediate | 150 | 75 | 3.949 | 4.937 | 173.32 | 79.5 | 917.541 | 232.335 | 69.636 | 98.653 | 207.405 | 3505.527 | 0 | 0 |
| Intermediate | 200 | 75 | 3.949 | 4.937 | 173.32 | 79.5 | 917.541 | 232.335 | 69.636 | 98.653 | 207.405 | 3505.527 | 0 | 0 |

Andy at 150 m and 200 m is the cap-off plan (`d9750be4…`). Intermediate at 100 m, 150 m, and 200 m is the cap-off plan (`332ddf19…`). The preset was not edited.

## Acceptance checks
- Every published gap on a capped run is within the cap plus 5%, or listed with a reason: PASS. `gaps_over_cap` is 0 on every row above. The longest gap is inside the cap itself (Andy 60 m: 55.153 m; Andy 100 m: 90.406 m; Intermediate 30 m: 26.508 m; Andy 29.87 m and 30 m: no published gap).
- Inter-piece price equals the driven hop within 5%: PASS on the published inter-piece gaps. Andy at 100 m has 6, each with priced minus driven = 0.00 m.
- Intra-piece runs over the cap are omitted through `cut_omitted`, and the haul is not split: PASS. At 29.87 m every such fold was over the cap, so the published blade-up total is 0 m.
- Cap off skips both: PASS. Andy cap-off and Intermediate cap-off fingerprints match the T08 cap-off plans. Finish fingerprints match T07.
- Finish fingerprints: PASS. Shop 2, Area B, Area C, cross-road as in the table.
- Pre-existing failures did not grow: PASS. The same 4 of the original 10.
- Intermediate preset left at 30 m: PASS. Not edited.
- Processes closed: PASS.

## Anything outside the brief
The trace now counts how many hauls still carry a piece mark (`cut_piece_marks`) and names a haul that does not (`cut_piece_unmarked`). `measurement.txt` labels a hop inter, intra, or unmarked, and prints the lifecycle price next to the driven length.

## Questions / concerns for the architect
Shop 2 Finish, cap off, timing model reverted, haul list identical to T07, and the loaded guidance is still 64.287 m longer. This build: guidance distance 1,747,282.280 m (loaded 747,340.040 m, unloaded 999,942.2399 m). T07: 1,747,217.993 m (loaded 747,275.753 m, unloaded 999,942.2399 m). Unloaded matches to the recorded digit.

The phase table moves in two lines only. Transit 467,521.143 m to 467,599.225 m (+78.082 m). Manual assist 58,966.579 m to 58,952.784 m (−13.795 m). Net +64.287 m. Every other phase, including transit to the next cut, is the same length. Manual assists 655 to 653.

`LifecycleJoinRepair` keeps a replacement arc only when `DrivabilityCheck.CurvatureExceedsLimit` says it is legal. T08 changed that test from a half-metre chord to the heading change over one turning radius. An arc the short chord called too tight is now legal, so the repair keeps it and drops the manual assist. The kept arc is longer and is counted as transit. Two assists were removed. They are the two routes that no longer warn: route 1449 (T07: ExitFill meets ManualAssist, 136°) and route 2680 (T07: ExitCut meets ManualAssist, 171°). Routes 513, 2558, 2768, and 2890 still cannot be rebuilt. T07 reported one issue per route. T08 reports each join, so those four routes are eight warnings (ExitCut meets ManualAssist, and ManualAssist meets LineupCut). Not changed.

At a 30 m cap the turnaround itself is over the cap. A fold whose straight gap is 2–5 m still drives about 40–50 m of transit, so the extra run is omitted and the piece keeps its first cut run. Andy at 29.87 m therefore publishes no blade-up at all (T08 published 4,348.7 m). Deterministic hours fall from 3.814 to 3.050. Cut on the haul list is 851.336 BCY and residue is 184.684 BCY. The omitted cells use the existing omission path and are not rebalanced. I did not add a balancer.

## Output locations
- `output/profiles/T08c/shop2-finish`, `area-b-finish`, `area-c-finish`, `cross-road-finish`
- `output/profiles/T08c/area-c-andy-2987f` (29.8704 m) and `area-c-andy-cap-0`, `-30`, `-60`, `-100`, `-150`, `-200`
- `output/profiles/T08c/area-c-intermediate` and `area-c-intermediate-cap-0`, `-60`, `-100`, `-150`, `-200`
- `output/profiles/T08c/area-c-andy-before` and `area-c-intermediate-before` are the pre-change Dubins measurement

## Commit
Branch `profiles`. Work commit `e64db41`, message "Price the blade-up cap with the lifecycle hop, and omit an intra-piece run that still exceeds it."

## Processes
No `testhost` or `dotnet` process was left running after the suite and the reference runs.

# T08e

## Summary
The haul split is reverted. A run that is over the cap stays on the grid for a later haul, or it stays on the haul that already owned the cells. It is not moved onto a new haul. The tree keeps the removal of the T08c intra-piece omission, the run-level lifecycle price at the decline sites that already existed, and the unrecorded and guided cut stats. No new planner mechanism was added. The measurement below is a label on the haul. It does not accept or decline cells.

On this tree the cap does not hold. Andy at 30 m still publishes 41 gaps over the cap, the longest 256.00 m. Andy at 60 m publishes 14. Intermediate at 30 m publishes 26, the longest 203.04 m. Intermediate at 60 m publishes 2. Finish haul lists match T08c. Cap-off Area C matches the T08c cap-off plans.

## Kept and reverted
Reverted: the pass that took each over-cap run off its haul and appended a new haul (`SeparateOverCapRuns`). That was the split the decisions forbid.

Kept: intra-piece omission is gone. At the existing decline sites the first piece is broken with the same run builder whole_plan uses, the first run is kept, and each later run is priced with the lifecycle hop. A run over the cap goes back on the grid. The unrecorded cut is the sum of the whole_plan blocks. The guided cut is the cut on the plans guidance actually drives.

## Build and tests
- Build: pass (`ProfileReport` Release). ImageSharp 2.1.7 warnings are the pre-existing ones.
- Tests: fast suite `Category!=Slow` from the default output, 365 passed, 4 failed, 0 skipped, 369 total.
- The four failures are the same four that remained after T08:
  - `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup`
  - `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan`
  - `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut`
  - `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength`
- The extra test is `BladeUpAndLineupTests.SplitFirstPiece_KeepsTheFirstRun_AndLeavesTheFarRun`. It passed.

## Reference runs
Finish passes `--plan-profile Finish` and does not set the cap. Andy's row is Finish, grade tolerance 25.4 mm, min load 25%, residue sweep on, lineup Current, and the cap on the command line. Intermediate passes `--plan-profile Intermediate` and the same caps on the command line. The preset constant is still 30 m. It was not edited.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness | Drivability warnings | Hauls with cut but no dump | Matches baseline? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish | 3036 | 182.010 | 227.512 | 7824.31 | 99.9 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 mm | 8 | 0 | yes, `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68` |
| Area B | Finish | 86 | 6.077 | 7.597 | 262.50 | 64.7 | 856.621 | 713.837 | 22.890 / 52 | 0.913 / 21 | 18.606 mm | 0 | 0 | yes, `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b` |
| Area C | Finish | 163 | 11.193 | 13.991 | 487.43 | 40.6 | 1018.847 | 846.764 | 20.130 / 80 | 9.666 / 236 | 6.774 mm | 0 | 0 | yes, `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605` |
| Cross-road | Finish | 3043 | 191.122 | 238.902 | 8210.96 | 99.2 | 46447.352 | 38706.126 | 120.340 / 379 | 0.717 / 20 | 11.931 mm | 10 | 0 | yes, `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216` |

Shop 2 hours are the T08c figures. The 64 m loaded-distance move accepted in T08d is unchanged.

Finish, cap off. Unrecorded cut is the sum of the whole_plan blocks. Guided cut is the published plans.

| Field | Unrecorded cut BCY | Guided cut BCY | Guided BCY / det. h | Gaps over cap |
|---|---|---|---|---|
| Shop 2 | 2.654 | 46639.491 | 256.247 | 0 |
| Area B | 164.915 | 774.939 | 127.511 | 0 |
| Area C | 45.716 | 978.770 | 87.446 | 0 |
| Cross-road | 3.213 | 46317.907 | 242.348 | 0 |

### Cap sweep
`gaps_over_cap` counts published hops longer than the cap plus 5%. It is 0 when the cap is off. `cut_bcy_per_det_hour` uses the haul-list cut. `guided_cut_bcy_per_det_hour` uses the guided cut.

| Settings | Cap m | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | BCY / det. h | Residue BCY | Longest gap m | Longest haul sum m | Total blade-up m | Gaps over cap | Pieces declined | Unrecorded cut BCY | Guided cut BCY | Guided BCY / det. h |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Andy | off | 75 | 4.599 | 5.749 | 199.08 | 79.0 | 911.340 | 198.143 | 80.950 | 130.776 | 348.541 | 5213.980 | 0 | 0 | 43.242 | 848.133 | 184.401 |
| Andy | 30 | 71 | 4.640 | 5.800 | 204.12 | 80.4 | 878.318 | 189.279 | 142.183 | 256.003 | 948.689 | 3823.418 | 41 | 13873 | 57.684 | 812.296 | 175.051 |
| Andy | 60 | 74 | 4.088 | 5.110 | 177.26 | 78.3 | 891.389 | 218.034 | 114.450 | 103.620 | 185.235 | 2060.959 | 14 | 3847 | 24.731 | 818.660 | 200.244 |
| Andy | 100 | 80 | 4.498 | 5.623 | 194.39 | 73.4 | 903.720 | 200.909 | 84.756 | 102.963 | 530.640 | 3931.467 | 0 | 186 | 36.335 | 838.351 | 186.377 |
| Andy | 150 | 75 | 4.599 | 5.749 | 199.08 | 79.0 | 911.340 | 198.143 | 80.950 | 130.776 | 348.541 | 5213.980 | 0 | 0 | 43.242 | 848.133 | 184.401 |
| Andy | 200 | 75 | 4.599 | 5.749 | 199.08 | 79.0 | 911.340 | 198.143 | 80.950 | 130.776 | 348.541 | 5213.980 | 0 | 0 | 43.242 | 848.133 | 184.401 |
| Intermediate | off | 75 | 3.949 | 4.937 | 173.32 | 79.5 | 917.541 | 232.335 | 69.636 | 98.653 | 207.405 | 3505.527 | 0 | 0 | 38.497 | 847.918 | 214.705 |
| Intermediate | 30 | 77 | 3.706 | 4.633 | 162.77 | 74.3 | 880.332 | 237.511 | 140.940 | 203.044 | 203.044 | 1446.129 | 26 | 6115 | 30.390 | 818.158 | 220.737 |
| Intermediate | 60 | 80 | 3.756 | 4.695 | 163.75 | 73.7 | 907.351 | 241.583 | 87.576 | 65.692 | 284.758 | 2479.696 | 2 | 72 | 38.652 | 853.222 | 227.171 |
| Intermediate | 100 | 75 | 3.949 | 4.937 | 173.32 | 79.5 | 917.541 | 232.335 | 69.636 | 98.653 | 207.405 | 3505.527 | 0 | 3 | 38.497 | 847.918 | 214.705 |
| Intermediate | 150 | 75 | 3.949 | 4.937 | 173.32 | 79.5 | 917.541 | 232.335 | 69.636 | 98.653 | 207.405 | 3505.527 | 0 | 0 | 38.497 | 847.918 | 214.705 |
| Intermediate | 200 | 75 | 3.949 | 4.937 | 173.32 | 79.5 | 917.541 | 232.335 | 69.636 | 98.653 | 207.405 | 3505.527 | 0 | 0 | 38.497 | 847.918 | 214.705 |

Andy at 150 m and 200 m is the cap-off plan (`d9750be4e2364327bd443ea2bbc545fa3b03aa32d86bebc49510457afcf18682`). Intermediate at off, 100 m, 150 m, and 200 m is the cap-off plan (`332ddf19d6f9e2c1ed1eb917195f63fda347bc1a753b5aca830757c709cfaae3`). Intermediate at 100 m declined 3 pieces during the search and still published that list. Andy at 30 m is `bbc8783280a78ab1082c56943230d3412aabd9c8a3f4d502cd1b2f876f1b2d74` (71 hauls). Andy at 60 m is `b1b3114bb392336ce1025dffed3e4e91b74d3da01644762892353dbb6895ec3b`. Intermediate at 30 m is `5acf722da0c5c0044aa7989427ab5b090710a25cd680b5f879d9230230e29fc0`. Intermediate at 60 m is `fd3f28edfb2d5044bb409d47aac388a0bf6f2c122c6a9e4c24c1eb65a608eb88`.

### Folds the price misses
For each published hop longer than the cap plus 5%, the step is the last writer of that haul's cut cells. `showed yes` means the coverage plan of those cells already had the later run: the published run starts on either end of a run after the first. A ribbon haul is planned with `PlanRibbon`. Any other haul is planned with `Plan`. `showed no` means that plan does not have the run, and whole_plan still drove the hop. The later-run BCY is the bank volume of the run the hop arrives at.

`other (strip)` is the pass that removes cells a later sweep already owns (`StripAllocatedCellsFromPasses`). It is not one of the named builders. On these four runs every `other` gap is that strip. No over-cap gap was left by cluster, the leftover packer, a cleanup sweep, a speck merge, a loose-cell reorder, or a correcting merge.

Andy at 30 m, 41 hops, 88.211 BCY on the later runs.

| Step | Count | Later BCY | Showed yes | Showed no |
|---|---|---|---|---|
| residue sweep | 20 | 28.788 | 18 | 2 |
| other (strip) | 14 | 33.410 | 9 | 5 |
| thin-cut | 5 | 12.441 | 3 | 2 |
| loose-cell splice | 2 | 13.572 | 2 | 0 |

| Route | Step | Showed | Hop m | Later BCY |
|---|---|---|---|---|
| 45 | other (strip) | yes | 71.21 | 0.236 |
| 46 | other (strip) | no | 69.75 | 2.030 |
| 48 | loose-cell splice | yes | 72.75 | 0.628 |
| 49 | loose-cell splice | yes | 74.87 | 12.944 |
| 50 | other (strip) | yes | 61.45 | 2.115 |
| 51 | thin-cut | no | 67.79 | 1.755 |
| 51 | thin-cut | yes | 60.26 | 2.430 |
| 52 | other (strip) | yes | 69.51 | 2.997 |
| 52 | other (strip) | no | 58.63 | 2.427 |
| 52 | other (strip) | yes | 55.74 | 4.161 |
| 53 | other (strip) | yes | 66.35 | 2.614 |
| 53 | other (strip) | no | 60.08 | 2.736 |
| 53 | other (strip) | yes | 62.44 | 1.490 |
| 54 | other (strip) | no | 58.63 | 1.918 |
| 55 | thin-cut | yes | 60.26 | 2.032 |
| 55 | thin-cut | no | 50.92 | 2.475 |
| 55 | thin-cut | yes | 61.16 | 3.749 |
| 56 | other (strip) | no | 70.35 | 1.855 |
| 56 | other (strip) | yes | 62.70 | 2.102 |
| 58 | residue sweep | yes | 60.26 | 2.050 |
| 58 | residue sweep | yes | 49.58 | 3.451 |
| 58 | residue sweep | yes | 60.26 | 2.233 |
| 59 | other (strip) | yes | 72.81 | 4.132 |
| 60 | other (strip) | yes | 66.05 | 2.597 |
| 61 | residue sweep | yes | 67.79 | 2.082 |
| 62 | residue sweep | yes | 61.45 | 3.950 |
| 63 | residue sweep | no | 88.12 | 1.712 |
| 63 | residue sweep | yes | 66.01 | 1.175 |
| 68 | residue sweep | no | 68.43 | 1.161 |
| 68 | residue sweep | yes | 70.93 | 1.899 |
| 69 | residue sweep | yes | 253.17 | 2.147 |
| 69 | residue sweep | yes | 71.99 | 0.286 |
| 69 | residue sweep | yes | 74.68 | 0.536 |
| 70 | residue sweep | yes | 246.46 | 1.071 |
| 70 | residue sweep | yes | 238.47 | 2.397 |
| 70 | residue sweep | yes | 43.43 | 0.401 |
| 71 | residue sweep | yes | 246.46 | 0.951 |
| 71 | residue sweep | yes | 243.56 | 1.284 |
| 71 | residue sweep | yes | 70.23 | 0.000 |
| 71 | residue sweep | yes | 256.00 | 0.000 |
| 71 | residue sweep | yes | 132.44 | 0.000 |

Andy at 60 m, 14 hops, 39.915 BCY on the later runs.

| Step | Count | Later BCY | Showed yes | Showed no |
|---|---|---|---|---|
| other (strip) | 10 | 32.952 | 7 | 3 |
| residue sweep | 2 | 5.342 | 2 | 0 |
| thin-cut | 1 | 1.333 | 1 | 0 |
| flow ribbon | 1 | 0.288 | 1 | 0 |

| Route | Step | Showed | Hop m | Later BCY |
|---|---|---|---|---|
| 3 | other (strip) | yes | 69.75 | 5.355 |
| 41 | other (strip) | yes | 69.38 | 2.595 |
| 41 | other (strip) | yes | 65.20 | 1.071 |
| 42 | other (strip) | yes | 67.74 | 0.536 |
| 42 | other (strip) | yes | 74.30 | 10.171 |
| 48 | other (strip) | no | 69.01 | 0.854 |
| 51 | other (strip) | no | 67.52 | 1.906 |
| 52 | other (strip) | yes | 69.99 | 1.738 |
| 54 | flow ribbon | yes | 86.95 | 0.288 |
| 56 | thin-cut | yes | 103.62 | 1.333 |
| 57 | other (strip) | yes | 69.75 | 4.376 |
| 62 | other (strip) | no | 67.79 | 4.352 |
| 63 | residue sweep | yes | 68.46 | 2.127 |
| 67 | residue sweep | yes | 70.06 | 3.215 |

Intermediate at 30 m, 26 hops, 58.613 BCY on the later runs.

| Step | Count | Later BCY | Showed yes | Showed no |
|---|---|---|---|---|
| other (strip) | 14 | 31.506 | 11 | 3 |
| residue sweep | 7 | 15.102 | 2 | 5 |
| thin-cut | 5 | 12.005 | 4 | 1 |

| Route | Step | Showed | Hop m | Later BCY |
|---|---|---|---|---|
| 45 | thin-cut | yes | 46.48 | 3.098 |
| 48 | other (strip) | yes | 44.74 | 2.925 |
| 50 | other (strip) | yes | 44.31 | 4.327 |
| 51 | thin-cut | yes | 36.41 | 1.607 |
| 51 | thin-cut | yes | 45.08 | 1.488 |
| 52 | other (strip) | yes | 56.52 | 4.456 |
| 53 | other (strip) | yes | 57.62 | 2.127 |
| 53 | other (strip) | yes | 40.01 | 2.965 |
| 54 | other (strip) | yes | 52.08 | 1.607 |
| 54 | other (strip) | yes | 36.27 | 1.607 |
| 54 | other (strip) | yes | 34.91 | 2.498 |
| 55 | other (strip) | no | 36.24 | 1.089 |
| 55 | other (strip) | yes | 40.93 | 0.908 |
| 58 | thin-cut | yes | 47.55 | 4.112 |
| 58 | thin-cut | no | 41.85 | 1.700 |
| 60 | other (strip) | no | 41.97 | 2.906 |
| 61 | other (strip) | yes | 47.68 | 1.905 |
| 61 | other (strip) | no | 52.34 | 0.951 |
| 63 | residue sweep | no | 40.96 | 2.142 |
| 64 | other (strip) | yes | 47.55 | 1.235 |
| 70 | residue sweep | no | 46.06 | 1.899 |
| 71 | residue sweep | no | 44.91 | 2.613 |
| 72 | residue sweep | no | 43.39 | 2.368 |
| 73 | residue sweep | no | 41.97 | 1.854 |
| 74 | residue sweep | yes | 44.74 | 1.839 |
| 77 | residue sweep | yes | 203.04 | 2.387 |

Intermediate at 60 m, 2 hops, 13.292 BCY on the later runs. Both are flow ribbon and both showed.

| Route | Step | Showed | Hop m | Later BCY |
|---|---|---|---|---|
| 5 | flow ribbon | yes | 65.69 | 9.172 |
| 17 | flow ribbon | yes | 64.11 | 4.120 |

The long residue hops on Andy at 30 m (routes 69, 70, and 71, 238 m to 256 m) are on the cells the residue sweep committed, and the coverage plan of those cells has the run. The flow price runs on the ribbon before the volume match, and the residue haul is built later. The published list is the one whole_plan sequences.

## Acceptance checks
- Haul split reverted: PASS. Andy at 30 m has 71 hauls, against 75 with the cap off. The over-cap runs were not given their own hauls.
- Cap holds on the published gaps: FAIL. Counts are in the sweep table. Andy at 30 m has 41 gaps over the cap, longest 256.003 m.
- Unrecorded cut on a capped run is within the cap-off sum plus 10 BCY: FAIL on Andy at 30 m (57.684 against 43.242 + 10). PASS on Andy at 60 m (24.731) and Andy at 100 m (36.335). PASS on Intermediate at 30 m (30.390 against 38.497 + 10) and Intermediate at 60 m (38.652).
- Finish fingerprints: PASS. All four match the table.
- Cap off matches the T08c cap-off plans: PASS. Andy `d9750be4…`, Intermediate `332ddf19…`.
- Pre-existing failures did not grow: PASS. The same 4.
- Intermediate preset left at 30 m: PASS. `INTERMEDIATE_BLADE_UP_M` is 30. Not edited.
- Processes closed: PASS.

## Anything outside the brief
The measurement records the step that last wrote the cut cells, and whether the coverage plan of those cells had the later run. It is written into `measurement.txt` under `Missed folds`. It does not change which cells are kept. Cap off records the step name and does not plan.

## Questions / concerns for the architect
The decline sites do not see the cell list whole_plan sequences. On Andy at 30 m, 20 of the 41 over-cap hops are on residue-sweep hauls, and 18 of those 20 are runs the coverage plan of that haul already has. Fourteen more appear when the strip removes cells a later sweep owns. The flow ribbon itself accounts for one hop on Andy at 60 m and both hops on Intermediate at 60 m. I did not add a place that prices the list after the strip or after the residue sweep.

`pieces_declined` counts every refused run on every probe. Andy at 30 m records 13873 declines and publishes 71 hauls.

`showed no` (9 of 41 on Andy at 30 m, 3 of 14 on Andy at 60 m, 9 of 26 on Intermediate at 30 m) means a fresh plan of the cells that step wrote does not start the later run on the cell whole_plan started. The hop is still in the published guidance. I did not change the sequencer to chase those.

## Output locations
- `output/profiles/T08e/shop2-finish`, `area-b-finish`, `area-c-finish`, `cross-road-finish`
- `output/profiles/T08e/area-c-andy-cap-0`, `-30`, `-60`, `-100`, `-150`, `-200`
- `output/profiles/T08e/area-c-intermediate-cap-0`, `-30`, `-60`, `-100`, `-150`, `-200`
- `output/profiles/T08e-fold/` is the same 30 m and 60 m plans with the strip label spelled out. Fingerprints match the sweep.

## Commit
Branch `profiles`. Work commit `7806bba`, message "Revert the haul split, and report the folds the blade-up price still misses."

## Processes
No `testhost`, `ProfileReport`, or `dotnet` process was left running after the suite, the sweep, and the Finish baselines.

# T08f

## Summary
The Intermediate preset cap is off. `INTERMEDIATE_BLADE_UP_M` is 0. An explicit cap still wins. Nothing else in the planner changed. The strip, residue-sweep, and thin-cut folds were not chased.

The trace prints the shortest reversal this machine's lineup and turning circle actually drive, beside the cap. That hop is the lifecycle hop: both lineup straights plus the connector. On the Current lineup it is 76.261 m. On the 1 m lineup it is 51.219 m, because the exit straight is not drawn. When the cap is on and shorter than that hop, the trace says turnarounds inside one cut piece cannot be refused at this cap, so gaps over the cap are expected. When the cap is on, the trace and the stats file both print `Gaps over cap: N, longest X m`.

Area C Intermediate with the preset and no explicit cap is the T08e cap-off plan `332ddf19…`. Andy at 30 m and 60 m are the T08e plans, and both traces carry the warning. The four Finish fingerprints match.

## Kept and reverted
Kept: the T08e planner. The first run stays. A later run over the cap goes back on the grid. Nothing opens a new haul.

Changed: the Intermediate preset cap, from 30 m to off. The trace and the stats text. No haul was repriced by that text.

## Build and tests
- Build: pass (`ProfileReport` Release). ImageSharp 2.1.7 warnings are the pre-existing ones.
- Tests: fast suite `Category!=Slow` from the default output, 366 passed, 4 failed, 0 skipped, 370 total. The extra passing test is `BladeUpAndLineupTests.MinimumTurnaround_IsTheLifecycleHop`.
- A first pass of the same suite, run while Shop 2 and cross-road were still planning, also failed `GuidanceBuildProgressTests.Run_ReportsGuidanceProgressPercentages`. That is the T08d progress flake. The quiet re-run above did not fail it.
- The four failures are the same four that remained after T08:
  - `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup`
  - `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan`
  - `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut`
  - `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength`

## Reference runs
Finish passes `--plan-profile Finish` and does not set the cap. Area C Intermediate passes `--plan-profile Intermediate` and does not set the cap, so the preset is off. Andy's row is Finish, grade tolerance 25.4 mm, min load 25%, residue sweep on, lineup Current, and the cap on the command line.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness | Drivability warnings | Hauls with cut but no dump | Matches baseline? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish | 3036 | 182.010 | 227.512 | 7824.31 | 99.9 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 mm | 8 | 0 | yes, `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68` |
| Area B | Finish | 86 | 6.077 | 7.597 | 262.50 | 64.7 | 856.621 | 713.837 | 22.890 / 52 | 0.913 / 21 | 18.606 mm | 0 | 0 | yes, `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b` |
| Area C | Finish | 163 | 11.193 | 13.991 | 487.43 | 40.6 | 1018.847 | 846.764 | 20.130 / 80 | 9.666 / 236 | 6.774 mm | 0 | 0 | yes, `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605` |
| Cross-road | Finish | 3043 | 191.122 | 238.902 | 8210.96 | 99.2 | 46447.352 | 38706.126 | 120.340 / 379 | 0.717 / 20 | 11.931 mm | 10 | 0 | yes, `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216` |
| Area C | Intermediate, cap off | 75 | 3.949 | 4.937 | 173.32 | 79.5 | 917.541 | 764.609 | 69.636 / 167 | 141.622 / 1298 | 14.711 mm | 0 | 0 | yes, the T08e cap-off plan `332ddf19d6f9e2c1ed1eb917195f63fda347bc1a753b5aca830757c709cfaae3` |
| Area C | Andy 30 m | 71 | 4.640 | 5.800 | 204.12 | 80.4 | 878.318 | 731.938 | 142.183 / 350 | 144.253 / 1298 | 18.693 mm | 0 | 0 | yes, the T08e plan `bbc8783280a78ab1082c56943230d3412aabd9c8a3f4d502cd1b2d74` |
| Area C | Andy 60 m | 74 | 4.088 | 5.110 | 177.26 | 78.3 | 891.389 | 742.824 | 114.450 / 262 | 144.744 / 1323 | 17.001 mm | 0 | 0 | yes, the T08e plan `b1b3114bb392336ce1025dffed3e4e91b74d3da01644762892353dbb6895ec3b` |

Shop 2 hours are the T08c figures. The 64 m loaded-distance move accepted in T08d is unchanged. Area C Finish cycle violations are 8, the same as T08c.

### Trace lines
The minimum is measured on an open field, so the field does not clip the straight. Current uses the equipment-length lineup at both ends. Join1m uses no exit straight and a 1 m entry.

| Run | Cap | Lineup | Minimum turnaround | Warning | Gaps over cap |
|---|---|---|---|---|---|
| Area C Intermediate | 0 (profile) | Join1m | 51.219 m | no, the cap is off | not printed |
| Andy 30 m | 30 explicit | Current | 76.261 m | yes | `Gaps over cap: 41, longest 256.003 m` |
| Andy 60 m | 60 explicit | Current | 76.261 m | yes | `Gaps over cap: 14, longest 103.62 m` |
| Finish baselines | 0 | Current | 76.261 m | no, the cap is off | not printed |

Andy at 30 m, the header lines are: `Max blade-up transit: 30 m (explicit)`, `Minimum turnaround: 76.2609 m`, and `Turnarounds inside one cut piece cannot be refused at this cap, so gaps over the cap are expected.` The same gaps sentence is in `stats.txt`. The trace stats also keep `unrecorded_cut_bcy`, `guided_cut_bcy`, and `guided_cut_bcy_per_det_hour`.

## Acceptance checks
- Intermediate preset cap is off: PASS. The preset run is `332ddf19…`, 75 hauls, 3.949 det h, residue 69.636 BCY. The cap source is the profile.
- Explicit cap still available: PASS. Andy at 30 m and 60 m keep the T08e fingerprints.
- Minimum turnaround printed beside the cap, from the lifecycle hop: PASS. Current 76.261 m. Join1m 51.219 m.
- Warning when the cap is on and below that hop: PASS on Andy at 30 m and 60 m. Not printed when the cap is off.
- `Gaps over cap: N, longest X m` in the trace and in stats when the cap is on: PASS. Andy 30 m is 41 and 256.003 m. Andy 60 m is 14 and 103.62 m.
- Truth stats kept, and now in the trace: PASS. They do not change the plan.
- No other planning change: PASS. Finish fingerprints match. Folds were not chased.
- Pre-existing failures did not grow: PASS. The same 4. The progress flake appeared once while the baselines were running and did not appear on the re-run.
- Processes closed: PASS.

## Anything outside the brief
The warning and the gaps sentence are text written after the plan is finished. Measuring the turnaround pushes the run's options again so the lineup mode and the turning circle are the ones this run used. That push does not plan.

## Questions / concerns for the architect
None. The Join1m minimum is 51.219 m because that lineup does not draw the exit straight. The Current minimum is 76.261 m, which is the exit straight, the turn, and the entry straight. Both numbers come from the same hop builder. I did not change either lineup.

## Output locations
- `output/profiles/T08f/area-c-intermediate`
- `output/profiles/T08f/area-c-andy-30`, `area-c-andy-60`
- `output/profiles/T08f/shop2-finish`, `area-b-finish`, `area-c-finish`, `cross-road-finish`

## Commit
Branch `profiles`. Work commit `56367f6`, message "Turn the Intermediate blade-up cap off, and print the shortest turnaround beside it."

## Processes
No `testhost`, `ProfileReport`, or `dotnet` process was left running after the suite and the reference runs.

Reverted by T13br; see T13br.

# T13b results

## Summary

When `AllowLeaveField` is false, the published guidance is rewritten after the haul list is fixed and after join repair. A segment is only replaced. None is removed. A blade-up connector that leaves the mask is replaced by a forward Dubins word when one stays inside, otherwise by a forward lattice of straight steps and minimum-radius arcs on the mask shrunk by half the equipment width. If an end has no room because the lane runs into the wall, the last or first part of that blade-down lane is curved on the turning radius, blade down, and the connector is tried again. A lane parallel to the wall is shifted inward. If none of that produces a path that stays inside and meets the existing join rule, the existing path is kept and a drivability warning names the route and the location: "no forward in-field path". Cells a surviving curve or offset no longer covers stay on the haul list and are left off the end surface. A run with `AllowLeaveField` true is not rewritten.

Shop 2 Finish, Area C Finish leave-off, Area C Intermediate leave-off, and cross-road Finish keep their haul-list fingerprints. Leave-on Area C Finish, Area C Intermediate, and Area B match T11b on every `summary.json` field compared below. Deterministic hours rose on every leave-off field, by less than 15%. Residue rose only on Area C Intermediate, by 1.069%. The fast suite has 10 failures, above the budget of 4. Continuity does not pass on any leave-off field. The boundary measure is not 0 m. Not every acceptance check passed.

## Build and tests

- Build: pass (Release). The pre-existing SixLabors.ImageSharp 2.1.7 NU1902 and NU1903 warnings remain.
- Tests: `WallSafeGuidanceTests` — 5 passed, 0 failed, 0 skipped (45 ms). They cover continuity, a connector rebuilt inside the footprint, an early-turn curve, a parallel lane shifted inward, and an impossible connector that is kept and warned.
- Fast suite (`Category!=Slow`): 376 passed, 10 failed, 0 skipped, 386 total, 2 m 56 s.
- Failed test names:
  - `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup` — already failed at T13r. Message: `CUT exit lineup 0.00m < 0.95x2.59m`.
  - `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan` — already failed at T13r. Message: a field cell is more than the finish tolerance from the design (44 cells, worst -1222.8 mm at (0, 6)).
  - `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut` — already failed at T13r. This run throws from `PublishDrivability` before the old assertion, same "no forward in-field path" text as the new failures.
  - `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength` — already failed at T13r. Same new throw.
  - `MinimumWorkLengthTests.Run_MinimumWorkLengthOff_MatchesTinyPositiveLength` — new. `InvalidOperationException` from `HaulBuilderEngine.PublishDrivability` (`HaulBuilderEngine.cs:1495`). The message is a long list of `Route N is not drivable: no forward in-field path at …`, starting at 500000.3, 4427760.3.
  - `RouteGuidanceImageTests.RouteGuidanceImageCount_EmitsOnePngPerRoute` — new. Same throw site.
  - `GuidanceBuildProgressTests.Run_ReportsGuidanceProgressPercentages` — new. Same throw site.
  - `SkipGuidanceTests.Run_IncludeGuidanceCsvFalse_OmitsTextAndKeepsDistance` — new. Same throw site.
  - `MinimumWorkLengthTests.Run_ReportsCutFillImbalanceWarning` — new. Same throw site.
  - `EngineCacheReleaseTests.Run_Twice_LeavesNoCacheEntriesAndRepeatsThePlan` — new. Same throw site.

The new throw is decision 5. Tests set `DrivabilityCheck.ThrowOnViolation`. On the 24 by 24 cell AGD those tests build, one measured pass of the stage did 324 searches. 31 returned a centreline. 176 stopped because an endpoint had no room for the footprint (half width 2.1336 m). The first of those was a start at (500001.3, 4427766.9), heading -1.64 rad, with the goal 0.8 m away already inside. 117 searches expanded the 1500-node cap and still had no path. The first of those was 21.0 m apart, headings 0.82 rad and 0.06 rad. Early turn produced a curve whose other end still had no room 104 times. The first lane that could not be curved was 1.0 m long, shorter than the 2 m pull on the turning radius. 52 blade-down lanes started outside. The ones that shifted inward were put back, because the joint with the neighbour no longer met 0.05 m and 8°. The published offset count on that run was 0. I stopped there. I did not add another connector, delete a segment, or turn the throw off.

## Reference runs

Settings: Shop 2 Finish uses `settings/shop2.json` (`allowLeaveField` false). Both Area C leave-off runs use `output/profiles/T11b/area-c-noleave.json` (`allowLeaveField` false). Intermediate adds `--plan-profile Intermediate`. Leave-on Area C uses `settings/area-c.json` (`allowLeaveField` true). Area B uses `settings/area-b.json` (`allowLeaveField` true). Cross-road uses `settings/cross-road.json` (`allowLeaveField` false) with `--east-road`. AgGrade Designer was not edited.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness | Drivability warnings | Hauls with cut but no dump | Matches baseline? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish, leave off | 3036 | 183.20879220813976 | 229.01099026017468 | 7875.833769547153 | 99.860 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 | 4726 | 0 | yes, `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68` |
| Area C | Finish, leave off | 152 | 10.087073525800228 | 12.608841907250284 | 427.839880493785 | 43.190 | 1010.386 | 840.991 | 37.548 / 144 | 7.464 / 183 | 8.625 | 897 | 0 | yes, `75186f9b24323d58b3f65db91f422f51b58c42c07cd7f54c257e0eb1a96cd9f7` |
| Area C | Intermediate, leave off | 78 | 4.187537133962063 | 5.234421417452578 | 181.14396229577957 | 76.148 | 913.776 | 761.472 | 74.792 / 183 | 144.009 / 1309 | 15.017 | 246 | 0 | yes, `24c04d00c52c9e645fa271a11e38ec5dadba04289db208de524ee71a5e799640` |
| Shop 2 | Cross-road Finish, leave off | 3043 | 192.36025450000113 | 240.45031812500142 | 8264.186862568618 | 99.214 | 46447.352 | 38706.126 | 120.340 / 379 | 0.717 / 20 | 11.931 | 4909 | 0 | yes, `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216` |
| Area C | Finish, leave on | 163 | 11.192883502224522 | 13.991104377780653 | 487.4343500963713 | 40.629 | 1018.847 | 846.764 | 20.130 / 80 | 9.666 / 236 | 6.774 | 0 | 0 | yes, identical to T11b `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605` |
| Area C | Intermediate, leave on | 75 | 3.753057837822326 | 4.691322297277908 | 164.98203896521923 | 78.353 | 904.069 | 753.386 | 92.255 / 219 | 143.697 / 1342 | 16.492 | 0 | 0 | yes, identical to T11b `6ef939fe3168af34fd3f64aa07ba24b96455b878a2ce5772a2bde19c14a9fb06` |
| Area B | Finish, leave on | 86 | 6.0774286944519735 | 7.596785868064966 | 262.50340006107353 | 64.745 | 856.621 | 713.837 | 22.890 / 52 | 0.913 / 21 | 18.606 | 0 | 0 | yes, identical to T11b `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b` |

Manual assists, from the published lifecycle trace, are unchanged from T13r: Shop 2 653, Area C Finish leave-off 156, Area C Intermediate leave-off 26, cross-road 688.

`forward.txt` is the replacement report. Class hours are `GuidanceTiming` on the lifecycle, with that class's geometry put back. They are not the whole `summary.json` clock. On cross-road the lifecycle published deterministic hours in `forward.txt` are 191.498636 and the summary is 192.36025450000113.

| Field | Connectors | Early turns | Offsets | Decision-5 lines in forward.txt | Search s | Searches | Expansions | Connector det h | Early det h | Offset det h |
|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | 484 | 106 | 0 | 4716 | 31.057 | 4989 | 757895 | 0.997523 | -0.084114 | -0.041431 |
| Area C Finish leave-off | 67 | 28 | 0 | 888 | 7.291 | 912 | 191483 | 0.108509 | -0.020861 | -0.017954 |
| Area C Intermediate leave-off | 77 | 8 | 0 | 245 | 3.95 | 336 | 108735 | 0.196036 | -0.005692 | -0.00043 |
| Cross-road | 467 | 105 | 0 | 4897 | 32.166 | 5143 | 761544 | 0.972661 | -0.068942 | -0.046585 |

## Acceptance checks

- Shop 2 Finish fingerprint `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68`: PASS. Continuity: FAIL, 48 gaps, 8 heading jumps. Centreline outside 34693.879 m, footprint outside 60106.719 m. Those metres are the paths decision 5 kept. Decision-5 lines in `forward.txt`: 4716. Summary drivability warnings 4726 versus T13r 8. Deterministic hours 183.20879220813976 versus T13r 182.00968464817942 (+0.659%). Scheduled 229.01099026017468 versus 227.51210581022428 (+0.659%). Diesel $7875.833769547153 versus $7824.314742177686 (+0.659%). Manual assists 653, unchanged. Wall clock 556.2172724 s versus T13r 742.9288084 s (0.75×, under the 2× cap of about 1486 s). The lattice used 31.057 s of that.
- Area C Finish leave-off fingerprint `75186f9b24323d58b3f65db91f422f51b58c42c07cd7f54c257e0eb1a96cd9f7`: PASS. Continuity: FAIL, 3 gaps, 4 heading jumps. Centreline outside 6174.200 m, footprint outside 9166.664 m. Decision-5 lines: 888. Warnings 897 versus T13r 0. Deterministic hours 10.087073525800228 versus 9.917044229602318 (+1.715%). Scheduled 12.608841907250284 versus 12.396305287002898 (+1.715%). Diesel $427.839880493785 versus $420.59254693024 (+1.723%). Manual assists 156, unchanged. Wall clock 104.815649 s versus 159.3447675 s.
- Area C Intermediate leave-off fingerprint `24c04d00c52c9e645fa271a11e38ec5dadba04289db208de524ee71a5e799640`: PASS. Continuity: FAIL, 10 gaps, 1 heading jump. Centreline outside 665.927 m, footprint outside 1721.854 m. Decision-5 lines: 245. Warnings 246 versus T13r 0. Deterministic hours 4.187537133962063 versus 3.9698058251455612 (+5.485%). Scheduled 5.234421417452578 versus 4.962257281431952 (+5.485%). Diesel $181.14396229577957 versus $171.7399847015956 (+5.476%). Manual assists 26, unchanged. Wall clock 25.4371396 s versus 27.1646085 s.
- Decision 3 and 4 cells left on the end surface, from `forward.txt`. The published offset count is 0 on every leave-off field, so no parallel strip was withheld. A shift that opened a joint was put back with the original lane.
  - Shop 2: offset 0 cells, 0 BCY. Curved 0 cells, 0 BCY. Residue 118.58996171511757 BCY / 121 cells, unchanged from T13r. Roughness 8.47858957805003 mm, unchanged. Land plane 13.662039880771395 BCY / 455 cells, unchanged.
  - Area C Finish leave-off: offset 0, curved 0. Residue 37.54818522052344 / 144, unchanged. Roughness 8.624906179961043 mm, unchanged. Land plane 7.464390450124803 / 183, unchanged.
  - Area C Intermediate leave-off: offset 0. Curved 2 cells, 0.642332 BCY. Residue 74.79235243481565 / 183 versus T13r 74.00148521972218 / 181 (+1.069%). Roughness 15.016665486917816 mm versus 14.965752787619762 mm. Land plane 144.00944974177966 / 1309 versus 144.15798508348212 / 1310.
  - Cross-road: offset 0, curved 0. Residue 120.3397364635835 / 379, unchanged. Roughness 11.93067511187578 mm, unchanged. Land plane 0.7174111652318224 / 20, unchanged.
- Cross-road fingerprint `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216`: PASS. Continuity: FAIL, 44 gaps, 8 heading jumps. Centreline outside 35842.875 m, footprint outside 61822.304 m. Decision-5 lines: 4897. Warnings 4909 versus T13r 10. Deterministic hours 192.36025450000113 versus 191.19351696658106 (+0.610%). Scheduled 240.45031812500142 versus 238.99189620822634 (+0.610%). Diesel $8264.186862568618 versus $8213.966775850002 (+0.612%). Manual assists 688, unchanged. Wall clock 629.3927816 s versus 765.7216433 s.
- No field's deterministic or scheduled hours fell. The early-turn and offset class clocks in the table above are negative: those replacements are shorter than the geometry they replaced, and the connector class is longer by more than that. `forward.txt` lists each segment that got shorter by more than 0.5 m. Counts: Shop 2 91, Area C Finish 33, Intermediate 12. Cross-road's list is in its `forward.txt`.
- Hours rise above 15%: did not occur. The largest rise is Area C Intermediate, +5.485%.
- Residue rise above 25%: did not occur. The only rise is Area C Intermediate, +1.069%.
- Leave-on identical to T11b: PASS for Area C Finish, Area C Intermediate, and Area B. Every `summary.json` field matches except the run name, output directory, wall-clock seconds, and build commit.
- Fast suite failures stay at 4: FAIL. 10 failed, 376 passed, 386 total. The four T13r failures are still there. Six more throw from decision 5, as above.
- Decision 5 target of zero warnings: FAIL. Counts are in the table above. Every line is in that field's `forward.txt`.
- Unit tests for decisions 1–5: PASS. Five tests.
- Shop 2 under 2× T13r wall clock: PASS. 556.2172724 s versus 742.9288084 s.

## Anything outside the brief

The lattice tests the footprint with an extra 0.05 m of half-width, so a later 0.1 m sample does not sit on a cell edge that fails `ContainsWorldXy`. The final accept uses the exact half-width, the same test as the T12 measure.

The lattice closed set is a position-and-heading tuple. A packed integer key collided on eastings near 500000 and treated different poses as the same cell, so the search stopped. The tuple is the same binning (2 m, 16 headings) without the collision.

## Questions / concerns for the architect

The specified search does not keep the fast suite at 4 failures. On the small test field the lattice either has no legal start, because the blade already hangs off the mask, or it spends the 1500-node cap without a path. A lane of 1 m cannot take the 2 m early-turn pull. An inward shift that does clear the footprint is put back when the joint with the neighbour exceeds 0.05 m or 8°, so the published offset count on the reference fields is 0 and almost all of the old outside driving is still there, now as a decision-5 warning. Continuity fails on every leave-off field (Shop 2 has 48 gaps and 8 heading jumps). I did not replace that search, delete the segments, or disable the throw.

Shop 2's 8 heading jumps equal T13r's 8 drivability warnings. I did not check that they are the same eight joints. Cross-road has 8 heading jumps and T13r had 10 warnings, so the counts are not the same thing on that field.

## Output locations

- `output/profiles/T13b/shop2-finish/` — `summary.json`, `boundary.txt`, `forward.txt`, `trace.txt`
- `output/profiles/T13b/area-c-finish-noleave/` — same set
- `output/profiles/T13b/area-c-intermediate-noleave/` — same set
- `output/profiles/T13b/cross-road-finish/` — same set
- `output/profiles/T13b/area-c-finish-leave/` — `summary.json` and the usual report (no `forward.txt`; leaving is allowed)
- `output/profiles/T13b/area-c-intermediate-leave/` — same
- `output/profiles/T13b/area-b-finish/` — same

`boundary.txt` is the T12 measure plus the continuity counts. `forward.txt` is the replacement report and the decision-5 lines. Output dumps were not committed.

## Commit

Branch `profiles`. Work commit `e58fe9b`, message "Replace field-boundary crossings with forward in-field paths when leave-field is off, without deleting driving or changing the haul list."

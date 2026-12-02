# T10c results

## Summary
A Dubins grade lane now uses `FillSpeedMph`. A Dubins arc, including the lane quarter-circle and each connector arc, now uses `TurnSpeedMph`. The two 5 mph constants are deleted. The catalogue says fill speed is also the grade-lane speed, and turn speed is also the Dubins arc speed. The fill default is still 5 mph. The turn default is 4 mph, so a Dubins arc that used to be fixed at 5 mph is now 4 mph when the setting is left alone.

Every acceptance check passed. All five fingerprints match T10b. Hours, diesel, residue, warnings, manual assists, and every published phase line also match T10b. These fields have no road stage, and the published phase clock already used the turn speed and the grade-return speed.

## Build and tests
- Build: pass. `HaulBuilder.Tests` and `ProfileReport` Release, 0 errors. ImageSharp 2.1.7 vulnerability warnings are the pre-existing ones.
- Tests: 374 passed, 4 failed, 0 skipped, 378 total. Fast suite, `Category!=Slow`, from `bin/Release/net8.0`. Duration 3 m 54 s. T10b was 372 passed, 4 failed, 376 total. The two extra passes are the new speed tests.
- Failed test names (and one line each on why):
  - `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup` — cut exit lineup 0.00 m is under 0.95 of the equipment length.
  - `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan` — 44 cells off the finish tolerance, worst -1222.8 mm at (0, 6).
  - `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut` — no cut depth reported as left out.
  - `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength` — the deferred cells are labelled field-edge heading, not the short-run reason.

## What changed
`HaulSettingConstants.ArcSpeedMph` and `HaulSettingConstants.GradeLaneSpeedMph` are gone. `TripGuidance.AddLane` times a grade lane at `TimeParams.FillSpeedMph` and limits a quarter-circle to `TimeParams.TurnSpeedMph`. `TripGuidance.ConnectorSeconds` times a non-straight piece at `TimeParams.TurnSpeedMph`. The clock carries `TurnSpeedMph`, default `Constants.DEFAULT_TURN_SPEED_MPH` (4). Every clock built from `HaulBuilderOptions` copies `TurnSpeedMph`.

Catalogue text:
- Fill speed: "Fill speed. Also the grade-lane speed."
- Turn speed: "Speed at maximum steering. Also the Dubins arc speed."

`HaulBuilderApiTests.FixedGuidanceRulesMatchTheMeasuredDefaults` no longer names the deleted constants.

## Regression
Compared with the T10b `summary.json` and the phase lines in the T10b trace. The comparison skips the run name, build commit, output directory, wall-clock time, the settings-file note, and the lineup label. Hours, diesel, residue, warnings, and the fingerprint are in the compared set.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Warnings | Manual assists | Residue | Fingerprint | Matches T10b? |
|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish | 3036 | 182.010 | 227.512 | 7824.31 | 8 | 653 | 118.590 BCY / 121 | `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68` | yes, every compared number |
| Shop 2 | Finish, entry 1 m, exit 0 | 3036 | 158.986 | 198.733 | 6936.83 | 0 | 220 | 118.590 BCY / 121 | `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68` | yes, every compared number |
| Area C | Finish | 163 | 11.193 | 13.991 | 487.43 | 0 | 0 | 20.130 BCY / 80 | `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605` | yes, every compared number |
| Area C | Intermediate | 75 | 3.753 | 4.691 | 164.98 | 0 | 0 | 92.255 BCY / 219 | `6ef939fe3168af34fd3f64aa07ba24b96455b878a2ce5772a2bde19c14a9fb06` | yes, every compared number |
| Area B | Finish | 86 | 6.077 | 7.597 | 262.50 | 0 | 0 | 22.890 BCY / 52 | `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b` | yes, every compared number |

Shop 2 Finish deterministic hours are 182.00968464817942, the same raw value as T10b. The entry 1 m row is 158.98647418805032 h and $6936.826649069335. Area C Finish is 11.192883502224522 h and $487.4343500963713, with 8 cycle violations. Area C Intermediate is 3.753057837822326 h and $164.98203896521923. Area B Finish is 6.0774286944519735 h and $262.50340006107353. Each delta against T10b is zero.

No per-phase timing line moved on any of the five runs. The grade lines, which are the decision-1 check, are:

| Field | Grade line, T10c and T10b |
|---|---|
| Shop 2 Finish | Grade: 13.3742 h, 146538.0392 m |
| Shop 2 entry 1 m / exit 0 | Grade: 14.4021 h, 147249.0703 m |
| Area C Finish | Grade: 0.6928 h, 7281.7359 m |
| Area C Intermediate | Grade: 0.3512 h, 3153.8948 m |
| Area B Finish | Grade: 0.2575 h, 2378.0581 m |

Area C Intermediate and Area B grade lines were compared with the T10b traces and matched with the other eleven or twelve phase lines. `statusRoad` is 0 on all five summaries. `TripGuidance.Build` is called from the road stage only. The published phases come from `GuidanceTiming`, which already times a turn at `TurnSpeedMph` and the grade phase at `GradeSpeedMph` (8 mph in these traces). The old 5 mph arc was not that clock.

## Tests added
- `TripGuidanceTests.FillSpeedMph_ChangesGradeLaneTime`. A straight grade lane at 10 mph takes half the seconds it takes at 5 mph. The turn speed stays 4.
- `TripGuidanceTests.TurnSpeedMph_ChangesArcTime`. A grade lane with a 20 m quarter-circle takes 10 m at 5 mph plus 20 m at 4 mph. At a turn speed of 8 mph the quarter-circle is limited by the 5 mph lane speed instead, and the turnaround is shorter.

## Acceptance checks
- Grade-lane speed is `FillSpeedMph`: PASS. Default 5 mph. The five grade lines match T10b. `FillSpeedMph_ChangesGradeLaneTime` passed.
- Arc speed is `TurnSpeedMph`, including the lane-speed minimum and the arc-piece seconds: PASS. Default 4 mph. `TurnSpeedMph_ChangesArcTime` passed.
- The two constants are deleted: PASS. No remaining reference. Catalogue descriptions name the extra duty of each speed.
- Fingerprints unchanged: PASS. All five match T10b. No fingerprint stop.
- Hour and diesel deltas reported: PASS. Every delta is zero, for the reason in the regression section.
- Grade-lane timing with defaults matches T10b: PASS. Grade lines above.
- Fast-suite failures did not grow: PASS. Same four failures. 374 passed, 4 failed, 378 total.
- Designer was not edited: PASS.

## Anything outside the brief
none

## Questions / concerns for the architect
The published hours did not move. These five jobs have no road cells, so they never timed a Dubins arc at the old 5 mph constant. The phase lines already used the 4 mph turn speed.

`TripGuidance.AddStraight` still times a blade-up grade gap at `Constants.DEFAULT_FILL_SPEED_MPH`. That gap did not read `GradeLaneSpeedMph`. It is unchanged.

`TripGuidance.TURN_SPEED_MPH` is still 5 and is no longer read. The brief said to delete the two constants, so this one remains.

## Output locations
- `output/profiles/T10c/shop2-finish/`
- `output/profiles/T10c/shop2-entry1m-exit0/`
- `output/profiles/T10c/area-c-finish/`
- `output/profiles/T10c/area-c-intermediate/`
- `output/profiles/T10c/area-b-finish/`

Each directory has `summary.json`, `stats.txt`, `trace.txt`, and `predicted.agd`.

## Commit
Branch `profiles`. Work commit `c4cec7d`, message "Time Dubins grade lanes and arcs from the fill and turn speeds."

## Processes
No `dotnet`, `testhost`, or `ProfileReport` process from this task is still running.

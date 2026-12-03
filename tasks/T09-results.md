# T09 results

## Summary
Lineup mode is now two lengths on the same path. `EntryLineupFt` is the straight before the blade drops. `ExitStraightFt` is the straight after it lifts. Unset means the equipment length. Current is the equipment length at both ends. Join1m is 1 m in and no straight out. The Intermediate preset sets those two lengths and leaves the mode alone. The drawn straight is the minimum of the length the caller asked for and the configured length, which is the old cap: a fill repack asks for the lineup already achieved, and a first draw asks for the equipment length. A separate leftover trip is priced as the entry plus the exit plus the half-turn. Finish, where the two lengths are equal, keeps the old price of two equipment lengths. Intermediate pays 1 m. That is the haul-list change.

Every acceptance check passed.

## Build and tests
- Build: pass. `ProfileReport` Release, 0 errors. ImageSharp 2.1.7 vulnerability warnings are the pre-existing ones.
- Tests: 372 passed, 4 failed, 0 skipped, 376 total. Fast suite, `Category!=Slow`, from `bin/Release/net8.0`. Duration 3 m 17 s. T08f was 366 passed, 4 failed, 370 total. The six new tests are `LineupLengthTests`.
- Failed test names (and one line each on why):
  - `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup` — cut exit lineup 0.00 m is under 0.95 of the equipment length.
  - `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan` — 44 cells off the finish tolerance, worst -1222.8 mm at (0, 6).
  - `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut` — no cut depth reported as left out.
  - `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength` — the deferred cells are labelled field-edge heading, not the short-run reason.

## Reference runs
Settings are the T08f files. Finish passes `--plan-profile Finish` and sets neither length, so both are the equipment length (43 ft). Intermediate passes `--plan-profile Intermediate`. Join1m passes `--lineup-mode Join1m`. The explicit pair passes `--entry-lineup-ft 3.280839895013123 --exit-straight-ft 0`, the round-trip of 1 m. Cross-road also passes `--east-road`.

| Field | Profile/options | Hauls | Det. h | Sched. h | Diesel $ | Mean load % | Cut BCY | Dumped BCY | Residue >tol (BCY / cells) | Land plane (BCY / cells) | Roughness | Drivability warnings | Hauls with cut but no dump | Matches baseline? |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| Shop 2 | Finish | 3036 | 182.010 | 227.512 | 7824.31 | 99.9 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 mm | 8 | 0 | yes, `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68` |
| Area B | Finish | 86 | 6.077 | 7.597 | 262.50 | 64.7 | 856.621 | 713.837 | 22.890 / 52 | 0.913 / 21 | 18.606 mm | 0 | 0 | yes, `5b499caabcd365b78d6be286ffa8d087049de0323de9a63aacfbe68e6589754b` |
| Area C | Finish | 163 | 11.193 | 13.991 | 487.43 | 40.6 | 1018.847 | 846.764 | 20.130 / 80 | 9.666 / 236 | 6.774 mm | 0 | 0 | yes, `31992f7ccfb17e6dc27c5c727b2a229bfe2e847d58a1074eb5d12829fe2d7605` |
| Cross-road | Finish | 3043 | 191.122 | 238.902 | 8210.96 | 99.2 | 46447.352 | 38706.126 | 120.340 / 379 | 0.717 / 20 | 11.931 mm | 10 | 0 | yes, `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216` |
| Area C | Intermediate | 75 | 3.753 | 4.691 | 164.98 | 78.4 | 904.069 | 753.386 | 92.255 / 219 | 143.697 / 1342 | 16.492 mm | 0 | 0 | new baseline `6ef939fe3168af34fd3f64aa07ba24b96455b878a2ce5772a2bde19c14a9fb06`. T08f was `332ddf19d6f9e2c1ed1eb917195f63fda347bc1a753b5aca830757c709cfaae3`, 3.949 det h, residue 69.636 / 167 |
| Shop 2 | Finish, Join1m | 3036 | 158.986 | 198.733 | 6936.83 | 99.9 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 mm | 0 | 0 | same plan as the explicit row. Fingerprint `44540fe7…` |
| Shop 2 | Finish, entry 1 m, exit 0 | 3036 | 158.986 | 198.733 | 6936.83 | 99.9 | 46642.145 | 38868.454 | 118.590 / 121 | 13.662 / 455 | 8.479 mm | 0 | 0 | identical plan numbers to Join1m |
| Area B | Finish, Join1m | 97 | 5.599 | 6.999 | 243.65 | 57.4 | 856.531 | 713.776 | 23.233 / 49 | 1.126 / 27 | 18.733 mm | 0 | 0 | same plan as the explicit row, `c77c714d75c9a43b80dc01f1d4be2629c883206b08c7a694ac2e9a685fee2ea4` |
| Area B | Finish, entry 1 m, exit 0 | 97 | 5.599 | 6.999 | 243.65 | 57.4 | 856.531 | 713.776 | 23.233 / 49 | 1.126 / 27 | 18.733 mm | 0 | 0 | identical plan numbers to Join1m |
| Area C | Finish, Join1m | 194 | 11.436 | 14.295 | 500.84 | 34.1 | 1017.705 | 845.587 | 28.678 / 109 | 9.583 / 246 | 8.111 mm | 0 | 0 | same plan as the explicit row, `987d2b28f8f8022cd71e2498ab5bff4572a9b629328a28577ab56e58e79089e1` |
| Area C | Finish, entry 1 m, exit 0 | 194 | 11.436 | 14.295 | 500.84 | 34.1 | 1017.705 | 845.587 | 28.678 / 109 | 9.583 / 246 | 8.111 mm | 0 | 0 | identical plan numbers to Join1m |
| Cross-road | Finish, Join1m | 3043 | 167.898 | 209.873 | 7321.32 | 99.2 | 46447.352 | 38706.126 | 120.340 / 379 | 0.717 / 20 | 11.931 mm | 7 | 0 | same plan as the explicit row. Fingerprint `9684d1c2…` |
| Cross-road | Finish, entry 1 m, exit 0 | 3043 | 167.898 | 209.873 | 7321.32 | 99.2 | 46447.352 | 38706.126 | 120.340 / 379 | 0.717 / 20 | 11.931 mm | 7 | 0 | identical plan numbers to Join1m |

Finish hours, diesel, cut, dumped, residue, land plane, roughness, warnings, manual assists, and fingerprints match the T08f summaries on every compared field. Shop 2 Finish manual assists 653. Cross-road Finish manual assists 688. Both match the T08f traces. Finish traces print entry 43 ft (equipment length), exit 43 ft (equipment length), minimum turnaround 76.2609 m.

Area C Intermediate trace: entry 3.2808 ft (profile), exit 0 ft (profile), minimum turnaround 51.2189 m, manual assists 0, guided cut 833.453 BCY. Raw deterministic hours 3.753057837822326, scheduled 4.691322297277908, diesel 164.98203896521923.

Shop 2 Join1m beside T07: T07 was 3036 hauls, 158.98647418805123 det h, 198.73309273506402 sched h, $6936.826649069372, 0 warnings, fingerprint `44540fe7…`, residue 118.58996171511757 / 121, manual assists 220. This run is 158.98647418805032 det h, 198.73309273506288 sched h, $6936.826649069335, the same hauls, fingerprint, residue, warnings, and 220 manual assists. The published figures match. The leftover-price change did not move this field.

### Information runs
Area C Intermediate, overriding only the two lengths. Manual assists are 0 on every row. Drivability warnings are 0 on every row.

| Entry ft | Exit ft | Hauls | Det. h | Sched. h | Diesel $ | Guided cut BCY | Residue BCY | Warnings | Manual assists | Minimum turnaround m | Fingerprint |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 3.28 | 0 | 75 | 3.753 | 4.691 | 164.98 | 833.453 | 92.255 | 0 | 0 | 50.7502 | `6ef939fe…` (same haul list as the preset) |
| 10 | 0 | 78 | 4.062 | 5.078 | 177.87 | 842.130 | 66.157 | 0 | 0 | 52.8849 | `0942bb99bfbd558d84b7cce81de94444a3d452ac520216db2502b61509415a24` |
| 10 | 10 | 74 | 3.765 | 4.706 | 164.99 | 835.177 | 93.423 | 0 | 0 | 56.2609 | `b5b3353e5f903d5d521669e7597a798589f65bed0382ffe0c6bcbf67c8f54c1d` |
| 20 | 10 | 74 | 4.450 | 5.563 | 194.05 | 843.534 | 73.167 | 0 | 0 | 58.8849 | `c90bd101e774a453173cc4a9a1b3363294ac845fdd0aac0a3022bd5a17fc6f91` |
| 43 | 43 | 75 | 4.617 | 5.771 | 200.37 | 847.918 | 69.636 | 0 | 0 | 76.2609 | `332ddf19…` (T08f Intermediate haul list) |

The 3.28 ft row is the validation floor, 0.256 mm short of 1.000 m. It keeps the preset fingerprint, volumes, residue, and guided cut. Raw deterministic hours are 3.753052692528941 against the preset’s 3.753057837822326. The turnaround is 50.7502 m against the preset’s 51.2189 m.

Entry 43 ft and exit 43 ft reproduces the T08f Intermediate haul list and volumes (cut 917.541 BCY, dumped 764.609, residue 69.636 / 167, land plane 141.622 / 1298, roughness 14.711 mm, guided cut 847.918). Hours are 4.617 det h against T08f’s 3.949, because both straights are the equipment length. At that pair the leftover trip is priced as two equipment lengths, which is the price T08f used.

## Acceptance checks
- Two length options, unset means the equipment length, entry minimum 3.28 ft, exit minimum 0: PASS. `LineupLengthTests` rejects 3.27 ft and a negative exit, and accepts 3.28 ft and exit 0.
- One path. Current is the equipment length at both ends. Join1m is 1 m and 0: PASS. On Shop 2, Area B, Area C, and cross-road the Join1m plan matches the explicit 1 m / 0 plan in every plan number.
- `LineupMode` stays, explicit lengths win, Intermediate sets 1 m and 0 from the profile: PASS. The Intermediate trace says profile. The explicit pair says explicit. The mode test and the explicit-wins test passed.
- Minimum work length 0 stays half the equipment length: PASS. `LineupLengthTests.MinimumWorkLength_StaysHalfTheEquipmentLength`, equipment 40 ft, entry 10 ft, exit 0, minimum work 20 ft.
- Trace prints `Entry lineup` and `Exit straight` with the source, and the minimum turnaround uses those lengths: PASS. Finish 76.2609 m. Join1m and Intermediate 51.2189 m.
- Finish defaults identical to T08f in every number: PASS. Four fingerprints, hours, diesel, volumes, residue, land plane, roughness, warnings, and manual assists.
- Area C Intermediate is the new baseline from T09b: PASS. `6ef939fe3168af34fd3f64aa07ba24b96455b878a2ce5772a2bde19c14a9fb06`, 75 hauls, 3.753 det h, residue 92.255 BCY / 219 cells. Reported beside T08f above.
- Shop 2 Join1m equals explicit 1 m / 0, and is reported beside T07: PASS. 3036 hauls, 158.986 det h, $6936.83, 0 warnings, 220 manual assists, residue 118.590 / 121, fingerprint `44540fe7…`. The raw doubles differ from T07 in the last bit. See the question below.
- Information runs: PASS. Five rows above.
- Fast-suite failures did not grow: PASS. Still the same four failures. 372 passed, 4 failed, 376 total.

## Anything outside the brief
none

## Questions / concerns for the architect
Shop 2 Finish with Join1m did not move off the T07 published figures. The corrected leftover price changed Area C Intermediate, where the residue sweep is on. It did not change the Shop 2 haul list or the Shop 2 hours past the last bit.

Cross-road Join1m keeps the Finish fingerprint and the T07 hours to the printed digit (167.898 h, $7321.32). Warnings are 7. T07 recorded 4. The four joins are the same: routes 540, 2654, and 2860 where ExitCut meets ManualAssist, and route 2978 where Fill meets Grade at 180°. The three added lines are the far side of those manual assists, ManualAssist meeting LineupCut, on routes 540 (17°), 2654 (177°), and 2860 (180°). That is the check T08 already uses on Finish, which reports both sides. Shop 2 Join1m stays at 0 warnings.

A configured entry longer than the length the caller asks for is not drawn. Production asks for the equipment length. The fill repack asks for the lineup already achieved. None of these runs set an entry above 43 ft.

## Output locations
- `output/profiles/T09/shop2-finish/`
- `output/profiles/T09/area-b-finish/`
- `output/profiles/T09/area-c-finish/`
- `output/profiles/T09/cross-road-finish/`
- `output/profiles/T09/area-c-intermediate/`
- `output/profiles/T09/shop2-join1m/`
- `output/profiles/T09/shop2-entry1m-exit0/`
- `output/profiles/T09/area-b-join1m/`
- `output/profiles/T09/area-b-entry1m-exit0/`
- `output/profiles/T09/area-c-join1m/`
- `output/profiles/T09/area-c-entry1m-exit0/`
- `output/profiles/T09/cross-road-join1m/`
- `output/profiles/T09/cross-road-entry1m-exit0/`
- `output/profiles/T09/area-c-entry-3.28-exit-0/`
- `output/profiles/T09/area-c-entry-10-exit-0/`
- `output/profiles/T09/area-c-entry-10-exit-10/`
- `output/profiles/T09/area-c-entry-20-exit-10/`
- `output/profiles/T09/area-c-entry-43-exit-43/`

Each directory has `summary.json`, `stats.txt`, and `trace.txt`.

## Commit
Branch `profiles`. Work commit `1d1540c`, message "Replace the lineup mode with entry and exit lengths."

## Processes
No `testhost`, `ProfileReport`, or `dotnet` process was left running after the suite and the reference runs.

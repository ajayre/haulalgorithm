# T09b architect decisions

Good stop. Decisions:

1. Accept the shared lineup path with the capped request (drawn straight = min(requested, configured)). It reproduces both old rules exactly.

2. LeftoverPacker.TripOverheadSeconds follows the lineup lengths: entry + exit + the half-turn, using the same lengths as everything else. One source of truth. The old Join1m price (two equipment lengths for a trip that drives 1 m + 0) was wrong, and Intermediate inherits the corrected price.

3. Acceptance, revised:
   - Finish defaults (nothing set): identical to T08f in every number for Shop 2, Area B, Area C Finish and cross-road. Unchanged requirement: entry = exit = equipment length, so the price is the same.
   - LineupMode Join1m and explicit (1 m, 0) must give identical plans to each other on every field.
   - Area C Intermediate becomes a new baseline. Expect the run you already made (`6ef939fe…`, 3.753 det h, residue 92.25 BCY). Report it beside T08f.
   - Shop 2 Finish with Join1m / (1 m, 0): report it beside the T07 figures (158.99 h, $6,937, 0 warnings). It will differ because of decision 2; that is expected. Report hauls, hours, diesel, warnings, manual assists, residue and fingerprint.

4. Then the T09 information runs (five entry/exit pairs on Area C Intermediate), tests, results and commit as in the T09 brief.

# T11 — Remove dead code and fix the audit bugs (architect decisions)

Read PROFILES_PLAN.md first, including Roles.

## Part 1 — Remove dead code (implement)
1. Delete `HaulMultiRouteExchangeOptimizer` and `HaulCycleChainOptimizer` and anything only they use (their tests, the null placeholder left in T10b, helpers with no other caller). Nothing calls them since T10b.
2. Ponding: `WhiteBoxToolsWorkDirectory` is never read (only copied), and `WhiteBoxToolsPath` only checks the file exists and then the in-process analyser is used either way (T10: `Ponding.cs:1168-1179`). Confirm that again; if confirmed, remove both settings and that check. No other ponding change.

## Part 2 — Bugs
A. `AllowLeaveField = false` throws on Area C Finish and Intermediate ("Required endpoint heading correction ... exceeds the 30.0 deg operator limit"), while Shop 2 Finish runs with it false and gets 653 manual assists.
   - First diagnose: which path throws, and why Shop 2 does not reach it (or handles it). Evidence with pass/route numbers.
   - Decision: when an in-field transition cannot meet the operator limit, the guidance must fall back to the existing manual-assist mechanism (as Shop 2 does), never throw. Implement that only if the cause is a missing or bypassed manual-assist fallback. If the cause is something else, stop and report.
   - After the fix: Area C Finish and Intermediate with AllowLeaveField false complete; report hauls, hours, manual assists, drivability warnings beside the allow-leave-true runs.
B. `ClusterModeLoadFraction = 0` throws "The flow ribbon left work deferred beyond the exact material imbalance" on Area C Intermediate but works on Finish.
   - Diagnose only: what 0 means in the code, why Intermediate (publish floor 25%, residue sweep, grade band) trips the check, with numbers. Do not fix. Report under Questions for the architect.

## Regression (must be identical in every number to T10e)
Shop 2 Finish (182.010 h, $7824.31, 653 assists), Shop 2 entry 1 m / exit 0 (158.986 h), cross-road Finish (191.122 h, $8210.96), Area C Finish `31992f7c…`, Area C Intermediate `6ef939fe…`, Area B `5b499caa…`. The bug-A fix must not change any run that completes today. Add one ponding run (Optimize on, on Area C Finish) before and after Part 1 and show the ponding results are identical.
Fast suite failures must not grow beyond the current 4 (list deleted tests). Close every process you start.

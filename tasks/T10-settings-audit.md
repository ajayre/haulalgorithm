# T10 — Settings audit (measure and report only)

Read PROFILES_PLAN.md first, including the Roles section. This task changes no planning code. It produces the evidence the architect uses to decide which settings to keep, group, demote or remove.

## Why
Andy: the haul settings are overwhelming for users. We want a short primary set, logical groups, and fewer settings overall: remove unused ones, and remove ones whose effect is negligible.

## 1. Inventory
List every public setting of HaulBuilderOptions and its nested groups (Optimization, Guidance, Ponding, Diesel, roads, pads, pivot, animation, output/images, debug, profile-related, etc.). For each:
- name, type, units, default, the Finish and Intermediate preset values if any;
- every reader in the library (file:line), classified as: changes the plan, changes guidance/timing only, changes reports/images/output only, validation only, or never read (dead);
- whether the AgGrade Designer code reads or sets it (read-only grep of the Designer folder: HaulOptionsBuilder, HaulSettings, AgDesignSerializer, view models). Do not edit Designer;
- whether ProfileReport/settings files set it.
Also list settings that are read but whose value can never change the outcome (e.g. a branch that is unreachable, or a value always overwritten).

## 2. Sensitivity
For every setting that can change the plan or timing, measure its effect, one setting at a time from the baseline:
- Fields: Area C Intermediate (preset) and Area C Finish. Use Area B Finish as a third field for any setting whose effect on Area C is zero but which a reader says should matter. Do not run Shop 2 for the sweep (too slow); for the top ~10 most influential settings, also run Shop 2 Finish at one perturbed value each.
- Perturbation: numeric settings at about −50% and +50% of the default (or a sensible physical range if 0 or unbounded; say what you used); booleans flipped; enums each value.
- Record: fingerprint changed (yes/no), hauls, det h, sched h, diesel, guided cut BCY, residue BCY, roughness, drivability warnings, cycle violations. Express the change as a % of baseline.
- Machine/physical inputs (speeds, capacity, swell, cut/fill ratio, turning diameter, equipment length, blade width, max depth, lineup lengths, diesel prices) are describing the rig, not tuning knobs: measure them too, but mark them as "machine".

## 3. Evidence summary (not decisions)
Give tables, not recommendations dressed as decisions:
- dead settings;
- settings with no measurable effect on any field (fingerprint unchanged, every metric within 0.5%);
- settings with a small effect (< 2% on hours and residue on every field);
- settings that interact (one only matters when another is on);
- duplicates or near-duplicates (two settings that control the same thing, e.g. two min-trip-load settings, Tolerance vs grade tolerance);
- a draft grouping by what the user is thinking about (machine, field/design, plan goal, advanced optimisation, guidance details, reports/output, roads and pads, pivot, ponding, debug).
Put any opinion on what to remove under Questions for the architect.

## Rules
- Change no planning code. Instrumentation added only to measure must not change any fingerprint; Shop 2 Finish, Area C Finish and Area C Intermediate fingerprints must stay at the T09 values.
- Do not edit the AgGrade Designer code.
- Close every process you start. Write tasks/T10-results.md and commit it (and any measurement-only code) on profiles.

## Amendments from Andy (override anything above)
- Designer compatibility is not a constraint. Still record which settings Designer reads or sets (so Designer can be fixed later), but a Designer reference is not a reason to keep a setting.
- Pivot and Ponding settings are out of scope for classification, grouping and sensitivity; they stay as they are, in their existing "pivot" and "ponding" groups. Only check that every pivot and ponding setting is actually read by the library, and list any that are not (with file:line evidence), as a question for the architect.


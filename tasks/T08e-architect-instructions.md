# T08e architect instructions — report only

T08d was stopped. You were about to "split those runs off into their own hauls before guidance sequences the final cell list". That is a new mechanism, and it is the haul-splitting the lessons forbid (519 splits, ~500 extra trips). The T08d decision said: if the planner cannot know whole_plan's runs, stop and report with evidence.

## Do
1. Revert any code that moves runs or cells from one haul into a new haul. Keep: removal of the T08c whole_plan omission, run-level pricing with PlanRibbon at the existing decline sites, and the Decision 3 stats (unrecorded/guided cut).
2. With that tree, run the cap sweep (off, 30, 60, 100, 150, 200) on Andy's settings and Intermediate, and the four Finish baselines. Table columns: T08c columns plus unrecorded_cut_bcy, guided_cut_bcy, guided BCY per det. hour, gaps over cap.
3. Measure the folds the planner's pricing misses. For each published gap still over the cap on the 30 m and 60 m runs: route, which planner step put the cells together (flow ribbon, thin-cut, cluster, leftover packer, cleanup sweep, speck merge, loose-cell splice, residue sweep, or other), whether PlanRibbon on the haul's cells at decision time would have shown that run, and the hop length. Give counts and BCY per step.

## Do not
Invent or implement any fix for the missed folds. Put any idea under Questions for the architect. I decide.

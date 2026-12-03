# T08f architect decisions — close out T08

T08e accepted as a measurement. Conclusions:
- The cap is now measured truthfully. At 100 m and above it holds (0 gaps over cap). Below about 70 m it cannot hold, because the shortest driven hop between two runs is a turnaround: exit straight (~13 m) + turn (~35–55 m) + lineup (~13 m). Most remaining over-cap hops are 55–75 m turnarounds, plus residue-sweep cleanup hauls.
- On guided cut, the cap buys little. Intermediate off: 3.95 det h, 848 BCY guided, 215 BCY/h, residue 70 BCY. Intermediate 60 m: 3.76 h, 853 BCY, 227 BCY/h, residue 88 BCY. Intermediate 30 m: 3.71 h, 818 BCY, residue 141 BCY. The 4–5 h Area C goal is met with the cap off, and that leaves the least residue.

## Decision 1 — Intermediate preset cap = off (0)
Change the Intermediate preset's MaxBladeUpTransitM to 0. The option stays available for explicit use.

## Decision 2 — the trace tells the truth about the cap
- Compute the minimum turnaround hop from the machine settings (turning diameter, equipment length/lineup straights) using the same lifecycle hop builder, and print it in the trace header next to the cap.
- When the cap is on and below that minimum, the trace says so in one line: turnarounds inside one cut piece cannot be refused at this cap, so gaps over the cap are expected.
- Print `Gaps over cap: N, longest X m` in the trace and stats whenever the cap is on.
- No change to planning beyond Decision 1. Do not chase the strip, residue-sweep or thin-cut folds.

## Decision 3 — keep the truth stats
Keep unrecorded_cut_bcy, guided_cut_bcy and guided BCY per det. hour in stats and trace (they are measurements and do not change plans).

## Runs
- Area C Intermediate (preset, now cap off) — expect the T08e Intermediate-off plan `332ddf19…`.
- Andy's settings at 30 m and 60 m, to show the new trace lines.
- The four Finish baselines; fingerprints must match.
- Fast test suite; failures must not grow. Close every process.

# T10d — Hidden machine constants audit (report only)

Andy's concern: the plan and its time/diesel must use his machine settings, not built-in defaults. T10c tied arc and grade-lane speed to the settings. A grep shows other places that read `Constants.DEFAULT_*` machine values directly, for example:
- `FlowRibbonSearch.cs:953-956` passes the default cut, loaded, fill and unloaded speeds;
- `ResidualPairing.cs:1600` uses the default turn speed;
- `SmallLoadRules.cs:386-402` and `449-461`;
- `GuidanceTiming.cs:148,152` (acceleration/deceleration from default speeds and times);
- `Routing.cs` default parameters (71-72, 121-122, 514-515) and `TimeModel.cs:31`;
- `TripGuidance.AddStraight` timing a blade-up grade gap at the default fill speed.

## Do (no code changes)
For every place in the library where a machine quantity (any speed, acceleration/deceleration time, capacity, swell, cut/fill ratio, turning diameter, equipment length/width, blade width, max depth) comes from a `Constants.DEFAULT_*` value or a hard-coded number instead of the run's options, report:
- file:line, what it computes, and whether it affects planning choices, published time/diesel, or only a fallback when no options exist;
- whether the user's value is reachable there (passed in, on an ambient like SmallLoadRules, or not available);
- whether every production caller passes the user's value (for default parameters like Routing's), with the callers listed;
- a measurement: on Area C Finish and Area C Intermediate, set all four travel speeds and turn speed to 75% of default, and report whether hours and the fingerprint change as expected, and which of the listed sites would have given a different answer if they had used the user's value. A simple way: run once with defaults and once at 75%, and also log at each listed site the value it used vs the user's value (temporary logging, not committed, or committed behind the debug trace only).
Put any opinion on fixes under Questions for the architect.

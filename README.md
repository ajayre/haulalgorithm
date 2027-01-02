# Haul Builder

Plans the hauls that level a field with a tractor and scraper, for the least diesel. It reads an AGD survey and design
and returns the exact line to drive: every cut, haul, dump, grading run and return.

## How it works

1. **The ground is the survey points.** Each point knows how far it is above or below the design. Nothing is averaged
   into cells, so a pass changes exactly the ground the blade covers. (`Ground`)
2. **Roads and pads raise the design** along their own lines, at any angle. The field is lowered just enough to supply
   the dirt. Dirt the machine cannot reach is not counted on. (`RoadPads`)
3. **One map says where the machine may be.** The field edge, wells and keep-out areas are all in it. (`Clearance`)
   The ground inside a keep-out area is left as it is, and its dirt is not counted.
4. **The field is ruled into straight lanes** one blade wide, side by side, square with its longest edges, both ways.
   Each road and pad has lanes of its own. (`FieldLanes`) So has each straight stretch of the field edge that
   runs at another angle, because lanes that meet an edge at a slant stop short of it. The sides of keep-out areas
   get lanes the same way. (`FieldEdges`)
5. **The least total carrying** from cut to fill is worked out exactly over the whole field. It guides which cut should
   go to which fill. It does not set the direction of the blade. (`DirtGuide`)
6. **Hauls are chosen one at a time.** Each one considered is a whole trip: drive in, dig, carry, dump, turn, grade back.
   If any part cannot be driven, it is not considered. Of the rest, the cheapest way to move dirt wins. (`HaulPlanner`)
7. **The finished route is driven again over the original survey** by code that knows nothing about the planner. Every
   number reported comes from that drive. (`RouteCheck`)

### Rules worth keeping

- **There is no repair stage.** If a route looks wrong, a general rule or a cost is wrong. Fix that. Do not add a special
  case that patches the route afterwards. That is how the last version reached 118,000 lines.
- **There are no tuning settings.** Options describe the job, the machine and the fuel.
- **`RouteCheck` must be good on every field, every time.**

## When it stops

Hauling ends when the cut left where the machine can reach falls to `StopBcyPerAcre` (20). It also ends when only loads
smaller than `SmallestLoadPct` (25% of a bowl) are left. Ground within `ToleranceMm` (10) of the design is finished.
Corners the machine cannot drive over are reported separately. Roads and pads are finished after the field.

When the cut within reach cannot make the fills, all the fills stop the same depth below the design, so the low ground
ends up even instead of part finished and part in holes. Roads and pads still get their full height. `LeftLowM` is that
depth, and `SurplusBcy` is the shortage. A shortage that would leave the fills no more than `ToleranceMm` low is ignored.
`FindReach` tells which places the machine can work, so that a design can be balanced without the rest.

`LeaveFieldFt` is how far the machine may drive past the field edge. Zero keeps it inside.

## Keeping the field level while it is worked

Repeating one lane is the cheapest way to fill the bowl, but it digs a trench that is hard to drive and holds water.
`MaxStepMm` (304.8, one foot) is the most a lane may be cut below the ground beside it, or filled above it. Past that, the ground
beside it has to catch up first. Zero sets no limit. The limit is lifted for a haul only when nothing else is left to do.
Roads and pads may be built up past it, since they are meant to stand above the field. (`StepLimit`)

`RouteCheck` measures the deepest trench as the route is driven, and the summary reports it.

## Keeping rain from being trapped

A half-leveled field holds rain: in the holes that are being dug, and even more in low ground that is not filled yet,
where strips of fresh fill dam it up. Every few hauls the planner finds the hollows that water cannot run out of. Filling
them is then worth more than its dirt, digging them deeper is worth less, and so is cutting through what holds the water in
worth more. It only changes the order of the work, so the field still ends up the same. (`Hollows`)

`Options.FieldExits` says where water can leave the field: a line along the edge for a ditch, or one point for a pipe or a gap
in a bank. Everywhere else the edge then holds water. Without exits water runs off every edge.

## Working around a center pivot

`Options.Pivot` puts a pivot in the field. The machine stays 25 ft from the arm and 10 ft from the pivot point.
The arm stays parked while every haul worth making beside it is made. Then the rest is planned with the arm in several
places, and the place where the most dirt gets moved is kept. The arm is not moved for fewer than five full loads.
The first place is left while there is still dirt to fill the ground under the arm, so it does not end up as a deep strip.
To finish roads and pads the arm is moved once at most, and only if it has not been moved before.
`PivotStops` lists where to park it, and for which hauls.

## Running it

```powershell
dotnet run -c Release --project DotNET/HaulRun -- DotNET/TheShop2_2ft.agd settings/shop2.json --out output/shop2
dotnet test DotNET/HaulBuilder.Tests -c Release --filter "Speed!=Slow"
```

`--out` writes `summary.txt`, `route.csv`, `runs.csv` and `surface.csv`.

`--debug trace.txt`, or `Options.DebugTracePath`, writes down what the planner did: every option, the lanes, each haul as
it was chosen with what it beat and what was dropped, pivot arm trials, why it stopped, where any route fault is, and each
haul as driven. The file is written as the run goes, so a run that hangs or fails still leaves one. It never changes the plan.

```csharp
HaulBuilderResult Plan = new HaulBuilderEngine().Run(new HaulBuilderOptions { AgdPath = "field.agd" });
Console.WriteLine(Plan.Summary());
```

## Not done

- How the scraper trails inside the tractor's line on a turn.
- Building the crown and side slopes. The scraper builds a flat with the same volume, and the blade shapes it.
- How much water a storm leaves behind. The planner only looks for hollows. Designer has a storm model.

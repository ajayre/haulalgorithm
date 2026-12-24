# Haul Builder

Plans the hauls that level a field with a tractor and scraper, for the least diesel. It reads an AGD survey and design
and returns the exact line to drive: every cut, haul, dump, grading run and return.

## How it works

1. **The ground is the survey points.** Each point knows how far it is above or below the design. Nothing is averaged
   into cells, so a pass changes exactly the ground the blade covers. (`Ground`)
2. **Roads and pads raise the design** along their own lines, at any angle. The field is lowered just enough to supply
   the dirt. (`RoadPads`)
3. **One map says where the machine may be.** The field edge, wells and keep-out areas are all in it. (`Clearance`)
4. **The field is ruled into straight lanes** one blade wide, side by side, square with its longest edges, both ways.
   Each road and pad has lanes of its own. (`FieldLanes`)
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

`LeaveFieldFt` is how far the machine may drive past the field edge. Zero keeps it inside.

## Running it

```powershell
dotnet run -c Release --project DotNET/HaulRun -- DotNET/TheShop2_2ft.agd settings/shop2.json --out output/shop2
dotnet test DotNET/HaulBuilder.Tests -c Release --filter "Speed!=Slow"
```

`--out` writes `summary.txt`, `route.csv`, `runs.csv` and `surface.csv`.

```csharp
HaulBuilderResult Plan = new HaulBuilderEngine().Run(new HaulBuilderOptions { AgdPath = "field.agd" });
Console.WriteLine(Plan.Summary());
```

## Not done

- How the scraper trails inside the tractor's line on a turn.
- Building the crown and side slopes. The scraper builds a flat with the same volume, and the blade shapes it.
- Center pivots and ponding, which the old engine had.
- AgGrade Designer still uses the old engine's DLL.

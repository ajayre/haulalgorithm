# T13br results

Reverted T13b work commit `e58fe9b` as `c51780c`. `tasks/T13b-results.md` is kept, with "Reverted by T13br; see T13br." at the top. The T12 boundary measure is still in the tree. `git diff 4835934 c51780c` is only that results file. AgGrade Designer was not edited.

## Commands

```
git revert --no-edit e58fe9b
```

The revert stopped on `tasks/T13b-results.md` (deleted by the parent of `e58fe9b`, modified in HEAD). The HEAD file was kept, the revert line was added, and `git revert --continue --no-edit` finished the commit.

```
dotnet build DotNET/ProfileReport/ProfileReport.csproj -c Release
dotnet build DotNET/HaulBuilder.Tests/HaulBuilder.Tests.csproj -c Release
dotnet test DotNET/HaulBuilder.Tests/HaulBuilder.Tests.csproj -c Release --filter Category!=Slow --no-build
dotnet run -c Release --project DotNET/ProfileReport/ProfileReport.csproj --no-build -- run --name shop2-finish --agd DotNET/TheShop2_2ft.agd --out output/profiles/T13br/shop2-finish --settings settings/shop2.json
dotnet run -c Release --project DotNET/ProfileReport/ProfileReport.csproj --no-build -- run --name area-c-finish-noleave --agd "C:\Users\andy\OneDrive\Documents\AgGrade Designer\Test Data\Shop Test Area C.agd" --out output/profiles/T13br/area-c-finish-noleave --settings output/profiles/T11b/area-c-noleave.json
dotnet run -c Release --project DotNET/ProfileReport/ProfileReport.csproj --no-build -- run --name area-c-intermediate-noleave --agd "C:\Users\andy\OneDrive\Documents\AgGrade Designer\Test Data\Shop Test Area C.agd" --out output/profiles/T13br/area-c-intermediate-noleave --settings output/profiles/T11b/area-c-noleave.json --plan-profile Intermediate
dotnet run -c Release --project DotNET/ProfileReport/ProfileReport.csproj --no-build -- run --name cross-road-finish --agd DotNET/TheShop2_2ft.agd --out output/profiles/T13br/cross-road-finish --settings settings/cross-road.json --east-road
```

## Runs

Each `summary.json` matches its T13r baseline on every field except the run name, output directory, wall-clock seconds, and build commit (`c51780c`).

| Run | Baseline | Hauls | Det. h | Sched. h | Diesel $ | Residue BCY | Warnings | Assists | Fingerprint |
|---|---|---|---|---|---|---|---|---|---|
| Shop 2 Finish | T13r | 3036 | 182.00968464817942 | 227.51210581022428 | 7824.314742177686 | 118.58996171511757 | 8 | 653 | `44540fe7e104bb76d64e42a0d97388f3f26a5607eaf49e26dba94ba9d733cd68` |
| Area C Finish leave-off | T13r | 152 | 9.917044229602318 | 12.396305287002898 | 420.59254693024 | 37.54818522052344 | 0 | 156 | `75186f9b24323d58b3f65db91f422f51b58c42c07cd7f54c257e0eb1a96cd9f7` |
| Area C Intermediate leave-off | T13r | 78 | 3.9698058251455612 | 4.962257281431952 | 171.7399847015956 | 74.00148521972218 | 0 | 26 | `24c04d00c52c9e645fa271a11e38ec5dadba04289db208de524ee71a5e799640` |
| Cross-road Finish | T13r | 3043 | 191.19351696658106 | 238.99189620822634 | 8213.966775850002 | 120.3397364635835 | 10 | 688 | `9684d1c26909969ca86e23e87f9c22825238ec457f20aee668f6ae0fcfec3216` |

## Tests

Fast suite, second run: 377 passed, 4 failed, 0 skipped, 381 total, 3 m 28 s. The four failures are the same four as T13r:

- `EquipmentLineupTests.Guidance_CutRun_HasEntryAndExitLineup`
- `RoadPadTests.CrossedRoadsOnASlopeFinishOnThePan`
- `GuidanceCoverageOmittedTests.Run_ReportsDepthThatGuidanceLeavesOut`
- `MinimumWorkLengthTests.Run_DefersShortGuidanceRunsBelowMinimumLength`

The first suite run also failed `GuidanceBuildProgressTests.Run_ReportsGuidanceProgressPercentages` (progress percent not monotonic, `Assert.True` at line 111). That test passed when run alone (25 s) and did not fail on the second full run.

## Commit

Branch `profiles`. Revert commit `c51780c`. This results file is the following commit.

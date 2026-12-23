using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using HaulBuilder;

namespace ProfileReport
{
    /// <summary>
    /// Runs one reference field, or merges those runs into the baseline file.
    /// A settings file supplies Andy's Designer options. Library defaults stay available
    /// for the recorded default fingerprint. The cross-road field still adds the east road.
    /// Drivability violations warn and do not throw, which is how Designer runs.
    /// </summary>
    internal static class Program
    {
        /// <summary>
        /// Dispatches <c>run</c> or <c>baseline</c>.
        /// </summary>
        /// <param name="Args">Command and flags.</param>
        /// <returns>Zero on success, 1 on a failed run, 2 when two fingerprints differ.</returns>
        private static Int32 Main
            (
            String[] Args
            )
        {
            if ((Args.Length == 0) || String.Equals(Args[0], "run", StringComparison.OrdinalIgnoreCase))
            {
                return Run(Args.Skip(1).ToArray());
            }

            if (String.Equals(Args[0], "baseline", StringComparison.OrdinalIgnoreCase))
            {
                return Baseline(Args.Skip(1).ToArray());
            }

            if (String.Equals(Args[0], "sequence", StringComparison.OrdinalIgnoreCase))
            {
                return Sequence(Args.Skip(1).ToArray());
            }

            if (String.Equals(Args[0], "sweep", StringComparison.OrdinalIgnoreCase))
            {
                // Measurement only. The planner is the same Run path the other commands use.
                return SettingsSweep.Run(Args.Skip(1).ToArray());
            }

            if (String.Equals(Args[0], "gridsize", StringComparison.OrdinalIgnoreCase))
            {
                // Measurement only. Bins the survey and does not plan.
                return GridSizeMeasure.Sample(Args.Skip(1).ToArray());
            }

            if (String.Equals(Args[0], "survey", StringComparison.OrdinalIgnoreCase))
            {
                // Measurement only. Reads a predicted surface and does not plan.
                return GridSizeMeasure.Survey(Args.Skip(1).ToArray());
            }

            if (String.Equals(Args[0], "bladegeom", StringComparison.OrdinalIgnoreCase))
            {
                // Measurement only. No field and no plan.
                return BladeCoverageMeasure.Geometry(Args.Skip(1).ToArray());
            }

            Console.Error.WriteLine("Use: ProfileReport run --name <field> --agd <path> --out <dir> [--settings <file> | --library-defaults] [--east-road] [--max-depth-mm <mm>] [--grade-tolerance-mm <mm>] [--min-trip-load-pct <fraction>] [--residue-sweep] [--max-blade-up-m <m>] [--lineup-mode Current|Join1m] [--entry-lineup-ft <ft>] [--exit-straight-ft <ft>] [--plan-profile Finish|Intermediate] [--grid-size-ft <ft>] [--repeat] [--expect <summary.json>] [--blade-coverage] [--heading-best <file>] [--blade-images <dir>]");
            Console.Error.WriteLine("  or: ProfileReport sequence --agd <path> --settings <file> --out <dir> --grade-tolerance-mm <mm> [--expect-first <summary>] [--expect-second <summary>]");
            Console.Error.WriteLine("  or: ProfileReport baseline --out <baseline.json> --shop2 <summary> --shop2-repeat <summary> --area-b <summary> --cross-road <summary> --area-c <summary>");
            Console.Error.WriteLine("  or: ProfileReport sweep --name <field> --agd <path> --out <dir> [--settings <file>] [--plan-profile Finish|Intermediate] [--expect-fingerprint <hex>]");
            Console.Error.WriteLine("  or: ProfileReport gridsize --agd <path> --out <file> [--sizes 2,3,4.25,6,8.5,12]");
            Console.Error.WriteLine("  or: ProfileReport survey --agd <path> --predicted <predicted.agd> --grid-ft <ft> --out <file>");
            Console.Error.WriteLine("  or: ProfileReport bladegeom --out <file> [--heading-best <file>]");
            return 1;
        }

        /// <summary>
        /// Plans one field and writes the trace, the predicted surface, stats, and summary.json.
        /// </summary>
        /// <param name="Args">Flags after the run command.</param>
        /// <returns>Zero, 1, or 2.</returns>
        private static Int32 Run
            (
            String[] Args
            )
        {
            String Name = Required(Args, "--name");
            String Agd = Path.GetFullPath(Required(Args, "--agd"));
            String OutDir = Path.GetFullPath(Required(Args, "--out"));
            Boolean EastRoad = Has(Args, "--east-road");
            Boolean LibraryDefaults = Has(Args, "--library-defaults");
            String? SettingsPath = Optional(Args, "--settings");
            String? MaxDepthText = Optional(Args, "--max-depth-mm");
            String? GradeBandText = Optional(Args, "--grade-tolerance-mm");
            String? FloorText = Optional(Args, "--min-trip-load-pct");
            Boolean ResidueSweep = Has(Args, "--residue-sweep");
            String? BladeUpText = Optional(Args, "--max-blade-up-m");
            String? LineupText = Optional(Args, "--lineup-mode");
            String? EntryLineupText = Optional(Args, "--entry-lineup-ft");
            String? ExitStraightText = Optional(Args, "--exit-straight-ft");
            String? ProfileText = Optional(Args, "--plan-profile");
            String? GridSizeText = Optional(Args, "--grid-size-ft");
            Boolean Repeat = Has(Args, "--repeat");
            String? Expect = Optional(Args, "--expect");
            Boolean BladeCoverage = Has(Args, "--blade-coverage");
            String? HeadingBest = Optional(Args, "--heading-best");
            String? BladeImages = Optional(Args, "--blade-images");
            if (LibraryDefaults && !String.IsNullOrWhiteSpace(SettingsPath))
            {
                Console.Error.WriteLine("Pass either --settings or --library-defaults.");
                return 1;
            }

            if (!File.Exists(Agd))
            {
                Console.Error.WriteLine("AGD not found: " + Agd);
                return 1;
            }

            Directory.CreateDirectory(OutDir);
            HaulBuilderOptions Options = new HaulBuilderOptions
            {
                AgdPath = Agd,
                EnableDebugTrace = true,
                DebugTracePath = Path.Combine(OutDir, "trace.txt"),
                PredictedSurfaceAgdPath = Path.Combine(OutDir, "predicted.agd"),
            };
            String SettingsSource = "library defaults";
            if (!String.IsNullOrWhiteSpace(SettingsPath))
            {
                String FullSettings = Path.GetFullPath(SettingsPath);
                FieldSettings Settings = FieldSettings.Load(FullSettings);
                Settings.Apply(Options);
                SettingsSource = Settings.Source;
                SettingsPath = FullSettings;
                foreach (IgnoredOption Ignored in Settings.IgnoredAtHead)
                {
                    Console.WriteLine("Ignored at HEAD: " + Ignored.Option + " = " + Ignored.TraceValue + ". " + Ignored.Reason);
                }
            }

            if (!String.IsNullOrWhiteSpace(MaxDepthText))
            {
                Options.MaxDepthMm = Double.Parse(MaxDepthText, CultureInfo.InvariantCulture);
            }

            if (!String.IsNullOrWhiteSpace(GradeBandText))
            {
                Options.GradeToleranceMm = Double.Parse(GradeBandText, CultureInfo.InvariantCulture);
            }

            if (!String.IsNullOrWhiteSpace(FloorText))
            {
                // 0.25 and 25 both mean a quarter of the bowl. The library stores a fraction.
                Double Floor = Double.Parse(FloorText, CultureInfo.InvariantCulture);
                Options.MinTripLoadPct = Floor > 1.0 ? Floor / 100.0 : Floor;
            }

            if (ResidueSweep)
            {
                Options.ResidueSweep = true;
            }

            if (!String.IsNullOrWhiteSpace(BladeUpText))
            {
                Options.MaxBladeUpTransitM = Double.Parse(BladeUpText, CultureInfo.InvariantCulture);
            }

            if (String.Equals(LineupText, "Join1m", StringComparison.OrdinalIgnoreCase))
            {
                // Old scripts named the short join. Explicit lengths below still win.
                Options.EntryLineupFt = LineupLengths.JOIN_ENTRY_FT;
                Options.ExitStraightFt = 0.0;
            }
            else if (!String.IsNullOrWhiteSpace(LineupText)
                && !String.Equals(LineupText, "Current", StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine("Lineup mode must be Current or Join1m.");
                return 1;
            }

            if (!String.IsNullOrWhiteSpace(EntryLineupText))
            {
                Options.EntryLineupFt = Double.Parse(EntryLineupText, CultureInfo.InvariantCulture);
            }

            if (!String.IsNullOrWhiteSpace(ExitStraightText))
            {
                Options.ExitStraightFt = Double.Parse(ExitStraightText, CultureInfo.InvariantCulture);
            }

            if (!String.IsNullOrWhiteSpace(ProfileText))
            {
                if (!Enum.TryParse(ProfileText, ignoreCase: true, out PlanProfile Profile))
                {
                    Console.Error.WriteLine("Plan profile must be Finish or Intermediate.");
                    return 1;
                }

                Options.PlanProfile = Profile;
            }

            if (!String.IsNullOrWhiteSpace(GridSizeText))
            {
                // Measurement override. Omitted, the settings file and the library default are unchanged.
                Options.GridSizeFt = Double.Parse(GridSizeText, CultureInfo.InvariantCulture);
            }

            HaulOptimizationOptions Finish = Options.Optimization;
            if (Has(Args, "--finish-stop"))
            {
                // Every finishing rule at the values the task tested. A flag below replaces its value.
                Finish.ScaleCostBaseline = true;
                Finish.LateCostRatio = 3.0;
                Finish.StopHaulingBcyPerAcre = 20.0;
                Finish.DeepSpotMm = 91.44;
                Finish.FinishDragPass = true;
                Finish.MaxLoadedDetourRatio = 3.0;
            }

            Finish.ScaleCostBaseline |= Has(Args, "--scale-cost-baseline");
            Finish.FinishDragPass |= Has(Args, "--drag-pass");
            Finish.LateCostRatio = Number(Args, "--late-cost-ratio", Finish.LateCostRatio);
            Finish.StopHaulingBcyPerAcre = Number(Args, "--stop-bcy-per-acre", Finish.StopHaulingBcyPerAcre);
            Finish.DeepSpotMm = Number(Args, "--deep-spot-mm", Finish.DeepSpotMm);
            Finish.MaxLoadedDetourRatio = Number(Args, "--max-detour-ratio", Finish.MaxLoadedDetourRatio);

            if (EastRoad)
            {
                EastRoadField.Apply(Options);
            }

            Console.WriteLine("Running " + Name + " -> " + OutDir);
            Console.WriteLine("Drivability: warn, do not throw (Designer leaves ThrowOnViolation false).");
            Stopwatch Clock = Stopwatch.StartNew();
            HaulBuilderResult? Result = null;
            String? Error = null;
            // The test host turns undrivable routes into exceptions. Designer never sets the flag,
            // and the default is false, so a reference run warns and returns the plan.
            Boolean PreviousThrow = DrivabilityCheck.ThrowOnViolation;
            Boolean PreviousCycleThrow = CycleCheck.ThrowOnViolation;
            DrivabilityCheck.ThrowOnViolation = false;
            CycleCheck.ThrowOnViolation = false;
            String? RepeatFingerprint = null;
            try
            {
                Result = new HaulBuilderEngine().Run(Options, Progress());
                if (Repeat && (Result != null) && !String.IsNullOrEmpty(Result.PlanFingerprint))
                {
                    // Same process, same options. A leaked profile or lineup would change the second hash.
                    HaulBuilderOptions Again = Options.Clone();
                    Again.EnableDebugTrace = false;
                    Again.DebugTracePath = String.Empty;
                    Again.PredictedSurfaceAgdPath = String.Empty;
                    HaulBuilderResult Second = new HaulBuilderEngine().Run(Again, Progress());
                    RepeatFingerprint = Second.PlanFingerprint ?? String.Empty;
                    Console.WriteLine("Repeat fingerprint: " + RepeatFingerprint);
                }
            }
            catch (Exception Ex)
            {
                Error = Ex.GetType().Name + ": " + Ex.Message;
                Console.Error.WriteLine(Error);
            }
            finally
            {
                DrivabilityCheck.ThrowOnViolation = PreviousThrow;
                CycleCheck.ThrowOnViolation = PreviousCycleThrow;
            }

            Clock.Stop();
            MeasurementDump.Write(Result, OutDir);
            FieldSummary Summary = BuildSummary(
                Name,
                Agd,
                OutDir,
                EastRoad,
                SettingsPath,
                SettingsSource,
                Result,
                Error,
                Clock.Elapsed.TotalSeconds);
            Summary.RepeatFingerprint = RepeatFingerprint ?? String.Empty;
            if (Result == null)
            {
                // The engine still writes the trace and the surface file before the exception leaves.
                FillFromTrace(Summary, Path.Combine(OutDir, "trace.txt"));
                Summary.PlanNote =
                    "The run threw before it returned. Hours were not built. "
                    + "The fingerprint is the haul list at the throw, before bowl close.";
            }

            if ((Result != null) && (Result.Grid != null))
            {
                try
                {
                    EndSurfaceReport.WriteAgd(Result, Path.Combine(OutDir, "predicted.agd"));
                }
                catch (Exception Ex)
                {
                    Summary.PredictedAgdError = Ex.GetType().Name + ": " + Ex.Message;
                    Console.Error.WriteLine("Predicted AGD was not written: " + Summary.PredictedAgdError);
                }
            }

            WriteTexts(OutDir, Result, Summary);
            String SummaryPath = Path.Combine(OutDir, "summary.json");
            File.WriteAllText(SummaryPath, JsonSerializer.Serialize(Summary, JsonOptions()), new UTF8Encoding(false));
            if ((Result != null) && !Has(Args, "--no-boundary"))
            {
                // After the summary is on disk. The measure reads the published path and does not rewrite it.
                Console.WriteLine("Measuring field-boundary crossings.");
                BoundaryCrossingMeasure.Write(Result, OutDir);
            }

            if (Has(Args, "--replay") && (Result != null) && (Result.Grid != null)) BladeCoverageMeasure.Replay(Result, Options, Agd, OutDir);
            if (BladeCoverage && (Result != null) && (Result.Grid != null))
            {
                // Re-scores the published lanes. The engine options are unchanged.
                Console.WriteLine("Measuring blade coverage. The plan is not rewritten.");
                BladeCoverageMeasure.Write(Result, Agd, OutDir, HeadingBest, BladeImages, Name);
            }
            Console.WriteLine(String.Format(
                CultureInfo.InvariantCulture,
                "Done {0}. hauls={1} fingerprint={2} roughness={3:F3} mm",
                Name,
                Summary.Hauls,
                Summary.Fingerprint,
                Summary.RoughnessMm));
            if (Error != null)
            {
                return 1;
            }

            if (Repeat && (Result != null) && !String.IsNullOrEmpty(RepeatFingerprint)
                && !String.Equals(Result.PlanFingerprint, RepeatFingerprint, StringComparison.Ordinal))
            {
                Console.Error.WriteLine("Repeat fingerprint mismatch.");
                Console.Error.WriteLine("  first:  " + Result.PlanFingerprint);
                Console.Error.WriteLine("  second: " + RepeatFingerprint);
                return 2;
            }

            if (!String.IsNullOrEmpty(Expect))
            {
                FieldSummary Other = JsonSerializer.Deserialize<FieldSummary>(File.ReadAllText(Expect), JsonOptions())
                    ?? throw new InvalidOperationException("Expected summary was empty.");
                if (!String.Equals(Other.Fingerprint, Summary.Fingerprint, StringComparison.Ordinal))
                {
                    Console.Error.WriteLine("Fingerprint mismatch.");
                    Console.Error.WriteLine("  this:   " + Summary.Fingerprint);
                    Console.Error.WriteLine("  expect: " + Other.Fingerprint);
                    return 2;
                }

                Console.WriteLine("Fingerprint matches " + Expect);
            }

            return 0;
        }

        /// <summary>True when a run used any finishing rule.</summary>
        /// <param name="Options">Options the run used.</param>
        /// <returns>True when a rule was on.</returns>
        private static Boolean FinishRulesOn
            (
            HaulBuilderOptions? Options
            )
        {
            HaulOptimizationOptions? Rules = Options?.Optimization;
            return (Rules != null)
                && (Rules.ScaleCostBaseline
                    || Rules.FinishDragPass
                    || (Rules.LateCostRatio > 0.0)
                    || (Rules.StopHaulingBcyPerAcre > 0.0)
                    || (Rules.DeepSpotMm > 0.0)
                    || (Rules.MaxLoadedDetourRatio > 0.0));
        }

        /// <summary>Reads a numeric flag, or keeps the value when the flag is absent.</summary>
        /// <param name="Args">Command flags.</param>
        /// <param name="Name">Flag name.</param>
        /// <param name="Fallback">Value kept when the flag is absent.</param>
        /// <returns>The number.</returns>
        private static Double Number
            (
            String[] Args,
            String Name,
            Double Fallback
            )
        {
            String? Text = Optional(Args, Name);
            return String.IsNullOrWhiteSpace(Text)
                ? Fallback
                : Double.Parse(Text, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Writes baseline.json from the four field summaries and records whether the Shop 2 repeat matched.
        /// </summary>
        /// <param name="Args">Flags after the baseline command.</param>
        /// <returns>Zero when the repeat matches, 2 when it does not.</returns>
        private static Int32 Baseline
            (
            String[] Args
            )
        {
            String Out = Path.GetFullPath(Required(Args, "--out"));
            FieldSummary Shop2 = ReadSummary(Required(Args, "--shop2"));
            FieldSummary Repeat = ReadSummary(Required(Args, "--shop2-repeat"));
            FieldSummary AreaB = ReadSummary(Required(Args, "--area-b"));
            FieldSummary Cross = ReadSummary(Required(Args, "--cross-road"));
            FieldSummary AreaC = ReadSummary(Required(Args, "--area-c"));
            Boolean Match = String.Equals(Shop2.Fingerprint, Repeat.Fingerprint, StringComparison.Ordinal)
                && !String.IsNullOrEmpty(Shop2.Fingerprint);
            BaselineFile FileBody = new BaselineFile
            {
                BuildCommit = PlanFingerprint.BuildCommit,
                Shop2Deterministic = Match,
                Shop2RepeatFingerprint = Repeat.Fingerprint,
                Fields = new Dictionary<String, FieldSummary>
                {
                    ["shop2"] = Shop2,
                    ["areaB"] = AreaB,
                    ["crossRoad"] = Cross,
                    ["areaC"] = AreaC,
                },
            };
            String? Folder = Path.GetDirectoryName(Out);
            if (!String.IsNullOrEmpty(Folder))
            {
                Directory.CreateDirectory(Folder);
            }

            File.WriteAllText(Out, JsonSerializer.Serialize(FileBody, JsonOptions()), new UTF8Encoding(false));
            Console.WriteLine("Wrote " + Out + (Match ? " (Shop 2 repeat matches)." : " (Shop 2 repeat does not match)."));
            return Match ? 0 : 2;
        }

        /// <summary>Reads one summary.json.</summary>
        /// <param name="Path">Path of the summary.</param>
        /// <returns>The summary.</returns>
        private static FieldSummary ReadSummary
            (
            String Path
            )
        {
            return JsonSerializer.Deserialize<FieldSummary>(File.ReadAllText(Path), JsonOptions())
                ?? throw new InvalidOperationException("Empty summary: " + Path);
        }

        /// <summary>Copies the result figures into the summary row.</summary>
        /// <param name="Name">Field key.</param>
        /// <param name="Agd">Full AGD path.</param>
        /// <param name="OutDir">Output directory.</param>
        /// <param name="EastRoad">Whether the east-road placement was applied.</param>
        /// <param name="SettingsPath">Settings file, or null for library defaults.</param>
        /// <param name="SettingsSource">Where the applied values came from.</param>
        /// <param name="Result">Run result, or null when the engine threw before returning.</param>
        /// <param name="Error">Exception text, or null.</param>
        /// <param name="WallSeconds">Wall-clock seconds.</param>
        /// <returns>The summary.</returns>
        private static FieldSummary BuildSummary
            (
            String Name,
            String Agd,
            String OutDir,
            Boolean EastRoad,
            String? SettingsPath,
            String SettingsSource,
            HaulBuilderResult? Result,
            String? Error,
            Double WallSeconds
            )
        {
            FieldSummary Summary = new FieldSummary
            {
                Name = Name,
                AgdPath = Agd,
                AgdSha256 = File.Exists(Agd) ? PlanFingerprint.HashFile(Agd) : String.Empty,
                BuildCommit = PlanFingerprint.BuildCommit,
                OutputDirectory = OutDir,
                EastRoad = EastRoad,
                SettingsPath = SettingsPath ?? String.Empty,
                SettingsSource = SettingsSource,
                DrivabilityThrows = false,
                WallClockSeconds = WallSeconds,
                Error = Error,
                RoadFinish = EastRoad ? "fail" : "not checked",
            };
            if (Result == null)
            {
                return Summary;
            }

            Summary.Fingerprint = Result.PlanFingerprint ?? String.Empty;
            Summary.Hauls = Result.Route?.OrderedPasses?.Count ?? 0;
            Summary.DrivabilityWarnings = Result.DrivabilityIssues?.Count ?? 0;
            Summary.CycleViolations = Result.CycleViolations?.Count ?? 0;
            if (Result.Metrics != null)
            {
                Summary.DeterministicHours = Result.Metrics.DeterministicHours;
                Summary.ScheduledHours = Result.Metrics.ScheduledHours;
            }

            if (Result.DieselEstimate != null)
            {
                Summary.DieselCost = Result.DieselEstimate.TotalCost;
                Summary.MeanDieselLoadPercent = Result.DieselEstimate.AverageLoadPercent;
            }

            EndSurfaceReport? Surface = Result.EndSurface;
            if (Surface != null)
            {
                Summary.MeanLoadPercent = Surface.MeanLoadPercent;
                Summary.CutBcy = Surface.CutBcy;
                Summary.DumpedBcy = Surface.DumpedBcy;
                Summary.ResidueBcy = Surface.ResidueBeyondToleranceBcy;
                Summary.ResidueCells = Surface.ResidueBeyondToleranceCells;
                Summary.LandPlaneBcy = Surface.LandPlaneBcy;
                Summary.LandPlaneCells = Surface.LandPlaneCells;
                Summary.LandPlaneCutBcy = Surface.LandPlaneCutBcy;
                Summary.LandPlaneFillBcy = Surface.LandPlaneFillBcy;
                Summary.LandPlaneMaxDeviationMm = Surface.LandPlaneMaxDeviationMm;
                Summary.ResidueMaxDeviationMm = Surface.ResidueMaxDeviationMm;
                Summary.StatusScraperDone = Surface.StatusScraperDone;
                Summary.StatusLandPlane = Surface.StatusLandPlane;
                Summary.StatusResidue = Surface.StatusResidue;
                Summary.StatusRoad = Surface.StatusRoad;
                Summary.ResidueCutBcy = Surface.ResidueCutBcy;
                Summary.ResidueFillBcy = Surface.ResidueFillBcy;
                Summary.RoughnessMm = Surface.RoughnessMm;
                Summary.RmsDeviationMm = Surface.RmsDeviationMm;
                Summary.MaxAbsDeviationMm = Surface.MaxAbsDeviationMm;
                Summary.CellsBeyondTolerance = Surface.CellsBeyondTolerance;
                Summary.CellsBeyond25Mm = Surface.CellsBeyond25Mm;
                Summary.CellsBeyond61Mm = Surface.CellsBeyond61Mm;
                Summary.ValidCells = Surface.ValidCells;
                Summary.HaulsWithCutAndNoDump = Surface.HaulsWithCutAndNoDump;
            }

            if (Result.LeaveField != null)
            {
                Summary.LeavingConnectors = Result.LeaveField.ConnectorCount;
                Summary.LeavingOutsideMetres = Result.LeaveField.OutsideMetres;
                Summary.LeavingFarthestMetres = Result.LeaveField.FarthestMetres;
                Summary.LeavingFarthestSide = Result.LeaveField.FarthestSide;
                Summary.LeavingSides = Result.LeaveField.Sides;
                Summary.LeavingNorth = Result.LeaveField.North;
                Summary.LeavingEast = Result.LeaveField.East;
                Summary.LeavingSouth = Result.LeaveField.South;
                Summary.LeavingWest = Result.LeaveField.West;
                Summary.WarningsIfLeavingForbidden = Result.LeaveField.WarningsIfLeavingForbidden;
            }

            if (Result.RoadPads != null)
            {
                Summary.MaxFieldAbsErrorMm = Result.RoadPads.MaxFieldAbsErrorMm;
                Summary.MaxPanAbsErrorMm = Result.RoadPads.MaxPanAbsErrorMm;
            }

            Summary.GradeToleranceMm = Result.Options?.GradeToleranceMm ?? 0.0;
            Summary.MinTripLoadPct = Result.Options?.MinTripLoadPct ?? 0.0;
            Summary.ResidueSweep = Result.Options?.ResidueSweep ?? false;
            Summary.MaxBladeUpTransitM = Result.Options?.MaxBladeUpTransitM ?? 0.0;
            Summary.LineupMode = DescribeLineup(Result.Options);
            if (Result.Options != null)
            {
                Summary.EntryLineupFt = LineupLengths.EntryFeet(Result.Options);
                Summary.ExitStraightFt = LineupLengths.ExitFeet(Result.Options);
                Summary.EntryLineupSource = LineupLengths.EntrySource(Result.Options);
                Summary.ExitStraightSource = LineupLengths.ExitSource(Result.Options);
            }
            Summary.BladeUpTotalM = Result.BladeUpTotalM;
            Summary.BladeUpMaxM = Result.BladeUpMaxM;
            Summary.BladeUpHaulMaxM = Result.BladeUpHaulMaxM;
            Summary.PiecesDeclined = Result.PiecesDeclinedByCap;
            Summary.UnrecordedCutBcy = Result.UnrecordedCutBcy;
            Summary.UnrecordedFillBcy = Result.UnrecordedFillBcy;
            Summary.GuidedCutBcy = Result.GuidedCutBcy;
            Summary.UnpublishedHauls = Result.UnpublishedHaulCount;
            Summary.UnpublishedBcy = Result.UnpublishedLoadBcy;
            Summary.SweepHauls = Result.ResidueSweepHaulCount;
            Summary.SweepBcy = Result.ResidueSweepBcy;
            Summary.HaulsUnder15Pct = CountUnderLoad(Result, 0.15);
            Summary.HaulsAtLeast90Pct = CountAtLeastLoad(Result, 0.90);
            Summary.PlanProfile = (Result.Options?.PlanProfile ?? PlanProfile.Finish).ToString();
            ProfileSources? Sources = Result.Options?.ProfileSources;
            if (Sources != null)
            {
                Summary.GradeToleranceSource = ProfileSources.Word(Sources.GradeToleranceFromProfile);
                Summary.MinTripLoadSource = ProfileSources.Word(Sources.MinTripLoadFromProfile);
                Summary.ResidueSweepSource = ProfileSources.Word(Sources.ResidueSweepFromProfile);
                Summary.MaxBladeUpSource = ProfileSources.Word(Sources.MaxBladeUpFromProfile);
                Summary.LineupSource = Summary.EntryLineupSource;
                Summary.AllowLeaveSource = ProfileSources.Word(Sources.AllowLeaveFromProfile);
            }
            if (EastRoad && (Error == null))
            {
                // A miss is a warning on the result, so a returned run may still have failed the finish check.
                Summary.RoadFinish = (Result.FieldTargetMiss == null) && (Result.PanTargetMiss == null)
                    ? "pass"
                    : "fail";
            }
            else if (EastRoad)
            {
                Summary.RoadFinish = "fail";
            }

            return Summary;
        }

        /// <summary>
        /// Copies fingerprint and surface figures out of a trace when the engine threw.
        /// Hours are left at zero: they are built only after guidance returns.
        /// </summary>
        /// <param name="Summary">Row to fill. Fingerprint is replaced only when the trace has one.</param>
        /// <param name="TracePath">Debug trace written by the failed run.</param>
        private static void FillFromTrace
            (
            FieldSummary Summary,
            String TracePath
            )
        {
            if (!File.Exists(TracePath))
            {
                return;
            }

            foreach (String Line in File.ReadLines(TracePath))
            {
                String Trimmed = Line.Trim();
                if (TryValue(Trimmed, "Plan fingerprint: ", out String Fingerprint)
                    && !String.Equals(Fingerprint, "not built", StringComparison.Ordinal)
                    && String.IsNullOrEmpty(Summary.Fingerprint))
                {
                    Summary.Fingerprint = Fingerprint;
                }
                else if (TryValue(Trimmed, "Published hauls: ", out String Hauls))
                {
                    Summary.Hauls = Int32.Parse(Hauls, CultureInfo.InvariantCulture);
                }
                else if (TryValue(Trimmed, "End surface cells: ", out String Cells))
                {
                    Summary.ValidCells = Int32.Parse(Cells, CultureInfo.InvariantCulture);
                }
                else if (TryValue(Trimmed, "RMS deviation: ", out String Rms))
                {
                    Summary.RmsDeviationMm = ParseLeadingNumber(Rms);
                }
                else if (TryValue(Trimmed, "Max absolute deviation: ", out String MaxAbs))
                {
                    Summary.MaxAbsDeviationMm = ParseLeadingNumber(MaxAbs);
                }
                else if (TryValue(Trimmed, "Roughness: ", out String Roughness))
                {
                    Summary.RoughnessMm = ParseLeadingNumber(Roughness);
                }
                else if (TryValue(Trimmed, "Cells beyond tolerance: ", out String Beyond))
                {
                    Summary.CellsBeyondTolerance = Int32.Parse(Beyond, CultureInfo.InvariantCulture);
                }
                else if (TryValue(Trimmed, "Cells beyond 25 mm: ", out String Beyond25))
                {
                    Summary.CellsBeyond25Mm = Int32.Parse(Beyond25, CultureInfo.InvariantCulture);
                }
                else if (TryValue(Trimmed, "Cells beyond 61 mm: ", out String Beyond61))
                {
                    Summary.CellsBeyond61Mm = Int32.Parse(Beyond61, CultureInfo.InvariantCulture);
                }
                else if (TryValue(Trimmed, "Residue beyond tolerance: ", out String Residue))
                {
                    Summary.ResidueBcy = ParseLeadingNumber(Residue);
                    Summary.ResidueCells = ParseTrailingCount(Residue);
                }
                else if (TryValue(Trimmed, "Land plane: ", out String LandPlane))
                {
                    Summary.LandPlaneBcy = ParseLeadingNumber(LandPlane);
                    Summary.LandPlaneCells = ParseTrailingCount(LandPlane);
                }
                else if (TryValue(Trimmed, "Cut: ", out String Cut))
                {
                    Summary.CutBcy = ParseLeadingNumber(Cut);
                }
                else if (TryValue(Trimmed, "Dumped: ", out String Dumped))
                {
                    Summary.DumpedBcy = ParseLeadingNumber(Dumped);
                }
                else if (TryValue(Trimmed, "Mean load: ", out String Load))
                {
                    Summary.MeanLoadPercent = ParseLeadingNumber(Load);
                }
                else if (TryValue(Trimmed, "Hauls with cut and no dump: ", out String NoDump))
                {
                    Summary.HaulsWithCutAndNoDump = Int32.Parse(NoDump, CultureInfo.InvariantCulture);
                }
                else if (TryValue(Trimmed, "Drivability warnings: ", out String Drivability))
                {
                    Summary.DrivabilityWarnings = Int32.Parse(Drivability, CultureInfo.InvariantCulture);
                }
            }
        }

        /// <summary>Reads the text after a fixed label.</summary>
        /// <param name="Line">One trimmed trace line.</param>
        /// <param name="Label">Label including the trailing space.</param>
        /// <param name="Value">The remainder of the line.</param>
        /// <returns>True when the line starts with the label.</returns>
        private static Boolean TryValue
            (
            String Line,
            String Label,
            out String Value
            )
        {
            if (!Line.StartsWith(Label, StringComparison.Ordinal))
            {
                Value = String.Empty;
                return false;
            }

            Value = Line.Substring(Label.Length).Trim();
            return true;
        }

        /// <summary>Parses the first number on a trace value such as "15.9714 mm".</summary>
        /// <param name="Text">Value after the label.</param>
        /// <returns>The number.</returns>
        private static Double ParseLeadingNumber
            (
            String Text
            )
        {
            Int32 End = 0;
            while ((End < Text.Length) && (Text[End] == '-' || Text[End] == '.' || Char.IsDigit(Text[End])))
            {
                End += 1;
            }

            return Double.Parse(Text.Substring(0, End), CultureInfo.InvariantCulture);
        }

        /// <summary>Parses the cell count at the end of a "BCY, N cells" value.</summary>
        /// <param name="Text">Value after the label.</param>
        /// <returns>The integer before "cells".</returns>
        private static Int32 ParseTrailingCount
            (
            String Text
            )
        {
            Int32 CellsAt = Text.LastIndexOf(" cells", StringComparison.Ordinal);
            if (CellsAt < 0)
            {
                return 0;
            }

            Int32 Start = Text.LastIndexOf(' ', CellsAt - 1);
            String Count = Start < 0 ? Text.Substring(0, CellsAt) : Text.Substring(Start + 1, CellsAt - Start - 1);
            return Int32.Parse(Count, CultureInfo.InvariantCulture);
        }

        /// <summary>Writes stats.txt and messages.txt beside the summary.</summary>
        /// <param name="OutDir">Output directory.</param>
        /// <param name="Result">Run result, or null.</param>
        /// <param name="Summary">Figures already copied off the result.</param>
        private static void WriteTexts
            (
            String OutDir,
            HaulBuilderResult? Result,
            FieldSummary Summary
            )
        {
            StringBuilder Stats = new StringBuilder();
            Stats.AppendLine("name=" + Summary.Name);
            Stats.AppendLine("agd=" + Summary.AgdPath);
            Stats.AppendLine("agd_sha256=" + Summary.AgdSha256);
            Stats.AppendLine("build_commit=" + Summary.BuildCommit);
            Stats.AppendLine("fingerprint=" + Summary.Fingerprint);
            Stats.AppendLine("hauls=" + Summary.Hauls.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("deterministic_hours=" + Summary.DeterministicHours.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("scheduled_hours=" + Summary.ScheduledHours.ToString("0.000", CultureInfo.InvariantCulture));
            if ((Result != null) && FinishRulesOn(Result.Options))
            {
                // Only on a run that used them, so an older stats file still compares line for line.
                Double DragHours = Result.DragPass?.Hours ?? 0.0;
                Stats.AppendLine("finish_stop_hauls=" + Result.FinishStopHaulCount.ToString(CultureInfo.InvariantCulture));
                Stats.AppendLine("finish_stop_bcy=" + Result.FinishStopBcy.ToString("0.000", CultureInfo.InvariantCulture));
                Stats.AppendLine("deep_spot_hauls=" + Result.DeepSpotHaulCount.ToString(CultureInfo.InvariantCulture));
                Stats.AppendLine("deep_spot_bcy=" + Result.DeepSpotBcy.ToString("0.000", CultureInfo.InvariantCulture));
                Stats.AppendLine("deep_spot_cells_left=" + Result.DeepSpotCellCount.ToString(CultureInfo.InvariantCulture));
                Stats.AppendLine("drag_hours=" + DragHours.ToString("0.000", CultureInfo.InvariantCulture));
                Stats.AppendLine("drag_m=" + (Result.DragPass?.DistanceM ?? 0.0).ToString("0.0", CultureInfo.InvariantCulture));
                Stats.AppendLine("drag_bcy=" + (Result.DragPass?.MovedBcy ?? 0.0).ToString("0.000", CultureInfo.InvariantCulture));
                Stats.AppendLine("haul_plus_drag_hours=" + (Summary.DeterministicHours + DragHours).ToString("0.000", CultureInfo.InvariantCulture));
            }

            Stats.AppendLine("diesel_cost=" + (Summary.DieselCost.HasValue ? Summary.DieselCost.Value.ToString("0.00", CultureInfo.InvariantCulture) : "not calculated"));
            Stats.AppendLine("mean_load_percent=" + Summary.MeanLoadPercent.ToString("0.0", CultureInfo.InvariantCulture));
            Stats.AppendLine("cut_bcy=" + Summary.CutBcy.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("dumped_bcy=" + Summary.DumpedBcy.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("residue_bcy=" + Summary.ResidueBcy.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("residue_cells=" + Summary.ResidueCells.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("land_plane_bcy=" + Summary.LandPlaneBcy.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("land_plane_cells=" + Summary.LandPlaneCells.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("land_plane_cut_bcy=" + Summary.LandPlaneCutBcy.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("land_plane_fill_bcy=" + Summary.LandPlaneFillBcy.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("land_plane_max_mm=" + Summary.LandPlaneMaxDeviationMm.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("residue_cut_bcy=" + Summary.ResidueCutBcy.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("residue_fill_bcy=" + Summary.ResidueFillBcy.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("grade_tolerance_mm=" + Summary.GradeToleranceMm.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("min_trip_load_pct=" + Summary.MinTripLoadPct.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("residue_sweep=" + (Summary.ResidueSweep ? "yes" : "no"));
            Stats.AppendLine("max_blade_up_m=" + Summary.MaxBladeUpTransitM.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("lineup_mode=" + Summary.LineupMode);
            Stats.AppendLine("entry_lineup_ft=" + Summary.EntryLineupFt.ToString("0.####", CultureInfo.InvariantCulture));
            Stats.AppendLine("entry_lineup_source=" + Summary.EntryLineupSource);
            Stats.AppendLine("exit_straight_ft=" + Summary.ExitStraightFt.ToString("0.####", CultureInfo.InvariantCulture));
            Stats.AppendLine("exit_straight_source=" + Summary.ExitStraightSource);
            Stats.AppendLine("blade_up_total_m=" + Summary.BladeUpTotalM.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("blade_up_max_m=" + Summary.BladeUpMaxM.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("blade_up_haul_max_m=" + Summary.BladeUpHaulMaxM.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("pieces_declined=" + Summary.PiecesDeclined.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("gaps_over_cap=" + (Result?.BladeUpGapsOverCap ?? 0).ToString(CultureInfo.InvariantCulture));
            if (Summary.MaxBladeUpTransitM > 0.0)
            {
                Stats.AppendLine(String.Format(
                    CultureInfo.InvariantCulture,
                    "Gaps over cap: {0}, longest {1} m",
                    (Result?.BladeUpGapsOverCap ?? 0).ToString(CultureInfo.InvariantCulture),
                    (Result?.BladeUpMaxM ?? 0.0).ToString("0.###", CultureInfo.InvariantCulture)));
            }
            Double PerHour = Summary.DeterministicHours > 0.0
                ? Summary.CutBcy / Summary.DeterministicHours
                : 0.0;
            Stats.AppendLine("cut_bcy_per_det_hour=" + PerHour.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("unrecorded_cut_bcy=" + Summary.UnrecordedCutBcy.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("unrecorded_fill_bcy=" + Summary.UnrecordedFillBcy.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("guided_cut_bcy=" + Summary.GuidedCutBcy.ToString("0.000", CultureInfo.InvariantCulture));
            Double GuidedPerHour = Summary.DeterministicHours > 0.0
                ? Summary.GuidedCutBcy / Summary.DeterministicHours
                : 0.0;
            Stats.AppendLine("guided_cut_bcy_per_det_hour=" + GuidedPerHour.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("unpublished_hauls=" + Summary.UnpublishedHauls.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("unpublished_bcy=" + Summary.UnpublishedBcy.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("sweep_hauls=" + Summary.SweepHauls.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("sweep_bcy=" + Summary.SweepBcy.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("hauls_under_15_pct=" + Summary.HaulsUnder15Pct.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("hauls_at_least_90_pct=" + Summary.HaulsAtLeast90Pct.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("residue_max_mm=" + Summary.ResidueMaxDeviationMm.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("status_scraper_done=" + Summary.StatusScraperDone.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("status_land_plane=" + Summary.StatusLandPlane.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("status_residue=" + Summary.StatusResidue.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("status_road=" + Summary.StatusRoad.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("plan_profile=" + Summary.PlanProfile);
            Stats.AppendLine("grade_tolerance_source=" + Summary.GradeToleranceSource);
            Stats.AppendLine("min_trip_load_source=" + Summary.MinTripLoadSource);
            Stats.AppendLine("residue_sweep_source=" + Summary.ResidueSweepSource);
            Stats.AppendLine("max_blade_up_source=" + Summary.MaxBladeUpSource);
            Stats.AppendLine("lineup_source=" + Summary.LineupSource);
            Stats.AppendLine("allow_leave_source=" + Summary.AllowLeaveSource);
            if (!String.IsNullOrEmpty(Summary.RepeatFingerprint))
            {
                Stats.AppendLine("repeat_fingerprint=" + Summary.RepeatFingerprint);
            }
            Stats.AppendLine("leaving_connectors=" + Summary.LeavingConnectors.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("leaving_outside_m=" + Summary.LeavingOutsideMetres.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("leaving_farthest_m=" + Summary.LeavingFarthestMetres.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("leaving_farthest_side=" + Summary.LeavingFarthestSide);
            Stats.AppendLine("leaving_sides=" + Summary.LeavingSides);
            Stats.AppendLine("warnings_if_leaving_forbidden=" + Summary.WarningsIfLeavingForbidden.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("max_field_error_mm=" + Summary.MaxFieldAbsErrorMm.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("max_pan_error_mm=" + Summary.MaxPanAbsErrorMm.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("roughness_mm=" + Summary.RoughnessMm.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("rms_deviation_mm=" + Summary.RmsDeviationMm.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("max_abs_deviation_mm=" + Summary.MaxAbsDeviationMm.ToString("0.000", CultureInfo.InvariantCulture));
            Stats.AppendLine("cells_beyond_tolerance=" + Summary.CellsBeyondTolerance.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("cells_beyond_25mm=" + Summary.CellsBeyond25Mm.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("cells_beyond_61mm=" + Summary.CellsBeyond61Mm.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("drivability_warnings=" + Summary.DrivabilityWarnings.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("cycle_violations=" + Summary.CycleViolations.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("hauls_with_cut_and_no_dump=" + Summary.HaulsWithCutAndNoDump.ToString(CultureInfo.InvariantCulture));
            Stats.AppendLine("road_finish=" + Summary.RoadFinish);
            Stats.AppendLine("east_road=" + (Summary.EastRoad ? "yes" : "no"));
            Stats.AppendLine("drivability_throws=" + (Summary.DrivabilityThrows ? "yes" : "no"));
            Stats.AppendLine("settings=" + Summary.SettingsPath);
            Stats.AppendLine("wall_clock_s=" + Summary.WallClockSeconds.ToString("0.0", CultureInfo.InvariantCulture));
            if (!String.IsNullOrEmpty(Summary.PlanNote))
            {
                Stats.AppendLine("plan_note=" + Summary.PlanNote);
            }

            if (!String.IsNullOrEmpty(Summary.Error))
            {
                Stats.AppendLine("error=" + Summary.Error);
            }

            File.WriteAllText(Path.Combine(OutDir, "stats.txt"), Stats.ToString(), new UTF8Encoding(false));
            IEnumerable<String> Messages = Result?.Messages ?? new List<String>();
            File.WriteAllLines(Path.Combine(OutDir, "messages.txt"), Messages, new UTF8Encoding(false));
            WriteDrivabilityBreakdown(OutDir, Result);
            WriteCycleViolations(OutDir, Result);
        }

        /// <summary>
        /// Groups drivability warnings by kind, the phases that meet, and the haul stage.
        /// Two example haul numbers are kept for each row.
        /// </summary>
        /// <param name="OutDir">Output directory.</param>
        /// <param name="Result">Run result, or null.</param>
        private static void WriteDrivabilityBreakdown
            (
            String OutDir,
            HaulBuilderResult? Result
            )
        {
            List<String> Lines = new List<String>();
            List<DrivabilityIssue> Issues = Result?.DrivabilityIssues ?? new List<DrivabilityIssue>();
            Lines.Add("count=" + Issues.Count.ToString(CultureInfo.InvariantCulture));
            Dictionary<String, List<Int32>> Groups = new Dictionary<String, List<Int32>>();
            foreach (DrivabilityIssue Issue in Issues)
            {
                String Kind = ClassifyWarning(Issue.Warning);
                String Stage = StageOf(Result, Issue.RouteNumber);
                String Key = Kind + " | " + Stage;
                if (!Groups.TryGetValue(Key, out List<Int32>? Hauls))
                {
                    Hauls = new List<Int32>();
                    Groups[Key] = Hauls;
                }

                Hauls.Add(Issue.RouteNumber);
            }

            List<String> Keys = new List<String>(Groups.Keys);
            Keys.Sort((Left, Right) => Groups[Right].Count.CompareTo(Groups[Left].Count));
            foreach (String Key in Keys)
            {
                List<Int32> Hauls = Groups[Key];
                String Examples = Hauls.Count == 1
                    ? Hauls[0].ToString(CultureInfo.InvariantCulture)
                    : Hauls[0].ToString(CultureInfo.InvariantCulture)
                        + ", "
                        + Hauls[1].ToString(CultureInfo.InvariantCulture);
                Lines.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "{0}\t{1}\t{2}",
                    Hauls.Count,
                    Key,
                    Examples));
            }

            File.WriteAllLines(Path.Combine(OutDir, "drivability.txt"), Lines, new UTF8Encoding(false));
        }

        /// <summary>Writes one cycle violation per line.</summary>
        /// <param name="OutDir">Output directory.</param>
        /// <param name="Result">Run result, or null.</param>
        private static void WriteCycleViolations
            (
            String OutDir,
            HaulBuilderResult? Result
            )
        {
            List<String> Lines = new List<String>();
            List<CycleViolation> Violations = Result?.CycleViolations ?? new List<CycleViolation>();
            Lines.Add("count=" + Violations.Count.ToString(CultureInfo.InvariantCulture));
            foreach (CycleViolation Violation in Violations)
            {
                Lines.Add(Violation.Warning);
            }

            File.WriteAllLines(Path.Combine(OutDir, "cycle.txt"), Lines, new UTF8Encoding(false));
        }

        /// <summary>Turns a drivability warning into a kind and the phases it names.</summary>
        /// <param name="Warning">Warning text from the check.</param>
        /// <returns>A short group label.</returns>
        private static String ClassifyWarning
            (
            String Warning
            )
        {
            const String Jump = "heading jumps ";
            Int32 JumpAt = Warning.IndexOf(Jump, StringComparison.Ordinal);
            if (JumpAt >= 0)
            {
                Int32 Where = Warning.IndexOf(" where ", JumpAt, StringComparison.Ordinal);
                String Tail = Where >= 0 ? Warning.Substring(Where + " where ".Length).Trim().TrimEnd('.') : "unknown";
                return "heading jump where " + Tail;
            }

            const String On = " on ";
            Int32 OnAt = Warning.LastIndexOf(On, StringComparison.Ordinal);
            if ((OnAt >= 0) && Warning.Contains("curvature", StringComparison.Ordinal))
            {
                String Phase = Warning.Substring(OnAt + On.Length).Trim().TrimEnd('.');
                return "curvature on " + Phase;
            }

            return Warning;
        }

        /// <summary>Stage of a 1-based haul, or unknown when the route has no pass.</summary>
        /// <param name="Result">Run result.</param>
        /// <param name="RouteNumber">1-based haul.</param>
        /// <returns>The stage name.</returns>
        private static String StageOf
            (
            HaulBuilderResult? Result,
            Int32 RouteNumber
            )
        {
            List<Pass>? Passes = Result?.Route?.OrderedPasses;
            if ((Passes == null) || (RouteNumber < 1) || (RouteNumber > Passes.Count))
            {
                return "unknown";
            }

            return Passes[RouteNumber - 1].Stage.ToString();
        }

        /// <summary>Progress printer that skips a repeated phase line.</summary>
        /// <returns>The progress sink.</returns>
        private static IProgress<GuidanceBuildProgress> Progress
            (
            )
        {
            String Last = String.Empty;
            Object Gate = new Object();
            return new Progress<GuidanceBuildProgress>(Snapshot =>
            {
                String Line = String.Format(
                    CultureInfo.InvariantCulture,
                    "{0:0}% {1} {2}/{3}",
                    Snapshot.PercentComplete,
                    Snapshot.Phase,
                    Snapshot.Completed,
                    Snapshot.Total);
                lock (Gate)
                {
                    if (String.Equals(Last, Line, StringComparison.Ordinal))
                    {
                        return;
                    }

                    Last = Line;
                }

                Console.WriteLine(Line);
            });
        }

        /// <summary>JSON options shared by the summary and the baseline file.</summary>
        /// <returns>Indented camel-case options.</returns>
        private static JsonSerializerOptions JsonOptions
            (
            )
        {
            return new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            };
        }

        /// <summary>
        /// Plans the same field twice in this process: first with the grade band, then with it off.
        /// The two fingerprints are compared with the standalone runs when those summaries are named.
        /// </summary>
        /// <param name="Args">Flags after the sequence command.</param>
        /// <returns>Zero when both runs match, 2 when a fingerprint differs, 1 when a run throws.</returns>
        private static Int32 Sequence
            (
            String[] Args
            )
        {
            String Agd = Required(Args, "--agd");
            String Settings = Required(Args, "--settings");
            String OutDir = Required(Args, "--out");
            String Band = Required(Args, "--grade-tolerance-mm");
            String? ExpectFirst = Optional(Args, "--expect-first");
            String? ExpectSecond = Optional(Args, "--expect-second");
            String FirstDir = Path.Combine(OutDir, "first");
            String SecondDir = Path.Combine(OutDir, "second");
            // Band on first. A leaked band would make the second fingerprint the band-on plan.
            Int32 First = Run(new String[]
            {
                "--name", "sequence-band",
                "--agd", Agd,
                "--settings", Settings,
                "--out", FirstDir,
                "--grade-tolerance-mm", Band,
            });
            Int32 Second = Run(new String[]
            {
                "--name", "sequence-off",
                "--agd", Agd,
                "--settings", Settings,
                "--out", SecondDir,
            });
            if ((First != 0) || (Second != 0))
            {
                return First != 0 ? First : Second;
            }

            Int32 Compared = CompareFingerprint(Path.Combine(FirstDir, "summary.json"), ExpectFirst, "band");
            if (Compared != 0)
            {
                return Compared;
            }

            return CompareFingerprint(Path.Combine(SecondDir, "summary.json"), ExpectSecond, "off");
        }

        /// <summary>
        /// Compares one sequence fingerprint with a standalone summary.
        /// A missing expect file is a pass: the sequence still wrote its own summary.
        /// </summary>
        /// <param name="ActualPath">Summary written by this sequence.</param>
        /// <param name="ExpectPath">Standalone summary. Null skips the compare.</param>
        /// <param name="Label">Which half of the sequence this is.</param>
        /// <returns>Zero when they match or no expect file was named. Two when they differ.</returns>
        private static Int32 CompareFingerprint
            (
            String ActualPath,
            String? ExpectPath,
            String Label
            )
        {
            if (String.IsNullOrWhiteSpace(ExpectPath))
            {
                return 0;
            }

            FieldSummary Actual = JsonSerializer.Deserialize<FieldSummary>(File.ReadAllText(ActualPath), JsonOptions())
                ?? throw new InvalidOperationException("Sequence summary was empty.");
            FieldSummary Expect = JsonSerializer.Deserialize<FieldSummary>(File.ReadAllText(ExpectPath), JsonOptions())
                ?? throw new InvalidOperationException("Expected summary was empty.");
            if (String.Equals(Actual.Fingerprint, Expect.Fingerprint, StringComparison.Ordinal))
            {
                Console.WriteLine("Sequence " + Label + " matches " + ExpectPath);
                return 0;
            }

            Console.Error.WriteLine("Sequence " + Label + " fingerprint mismatch.");
            Console.Error.WriteLine("  this:   " + Actual.Fingerprint);
            Console.Error.WriteLine("  expect: " + Expect.Fingerprint);
            return 2;
        }

        /// <summary>
        /// Counts published hauls under a share of the bowl. Finishing passes are not scraper loads.
        /// </summary>
        /// <param name="Result">Finished run.</param>
        /// <param name="Fraction">Share of the bowl. 0.15 is 15 percent.</param>
        /// <returns>The count. Zero when the bowl is not positive.</returns>
        private static Int32 CountUnderLoad
            (
            HaulBuilderResult Result,
            Double Fraction
            )
        {
            if ((Result.Route == null) || (Result.Route.OrderedPasses == null) || (Result.Options == null))
            {
                return 0;
            }

            if (!(Result.Options.SwellFactor > 0.0))
            {
                return 0;
            }

            Double Bowl = Result.Options.ScraperCapacityLcy / Result.Options.SwellFactor;
            if (!(Bowl > 0.0))
            {
                return 0;
            }

            Double Limit = Fraction * Bowl;
            Int32 Count = 0;
            foreach (Pass Pass in Result.Route.OrderedPasses)
            {
                if ((Pass == null) || Pass.Finishing)
                {
                    continue;
                }

                if (Pass.LoadBcy + 1e-6 < Limit)
                {
                    Count += 1;
                }
            }

            return Count;
        }

        /// <summary>
        /// Counts published hauls at or above a share of the bowl. Finishing passes are not scraper loads.
        /// </summary>
        /// <param name="Result">Finished run.</param>
        /// <param name="Fraction">Share of the bowl. 0.90 is 90 percent.</param>
        /// <returns>The count. Zero when the bowl is not positive.</returns>
        private static Int32 CountAtLeastLoad
            (
            HaulBuilderResult Result,
            Double Fraction
            )
        {
            if ((Result.Route == null) || (Result.Route.OrderedPasses == null) || (Result.Options == null))
            {
                return 0;
            }

            if (!(Result.Options.SwellFactor > 0.0))
            {
                return 0;
            }

            Double Bowl = Result.Options.ScraperCapacityLcy / Result.Options.SwellFactor;
            if (!(Bowl > 0.0))
            {
                return 0;
            }

            Double Limit = Fraction * Bowl;
            Int32 Count = 0;
            foreach (Pass Pass in Result.Route.OrderedPasses)
            {
                if ((Pass == null) || Pass.Finishing)
                {
                    continue;
                }

                if (Pass.LoadBcy + 1e-6 >= Limit)
                {
                    Count += 1;
                }
            }

            return Count;
        }

        /// <summary>Reads a required <c>--flag value</c> pair.</summary>
        /// <param name="Args">Argument list.</param>
        /// <param name="Flag">Flag including the dashes.</param>
        /// <returns>The value.</returns>
        private static String Required
            (
            String[] Args,
            String Flag
            )
        {
            String? Value = Optional(Args, Flag);
            if (String.IsNullOrWhiteSpace(Value))
            {
                throw new ArgumentException("Missing " + Flag);
            }

            return Value;
        }

        /// <summary>Reads an optional flag value.</summary>
        /// <param name="Args">Argument list.</param>
        /// <param name="Flag">Flag including the dashes.</param>
        /// <returns>The value, or null when the flag is absent.</returns>
        private static String? Optional
            (
            String[] Args,
            String Flag
            )
        {
            for (Int32 Index = 0; Index < Args.Length - 1; Index += 1)
            {
                if (String.Equals(Args[Index], Flag, StringComparison.OrdinalIgnoreCase))
                {
                    return Args[Index + 1];
                }
            }

            return null;
        }

        /// <summary>True when a switch flag is present.</summary>
        /// <param name="Args">Argument list.</param>
        /// <param name="Flag">Flag including the dashes.</param>
        /// <returns>True when the flag is present.</returns>
        private static Boolean Has
            (
            String[] Args,
            String Flag
            )
        {
            for (Int32 Index = 0; Index < Args.Length; Index += 1)
            {
                if (String.Equals(Args[Index], Flag, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Describes the entry and exit lengths for the stats line.
        /// </summary>
        /// <param name="Options">Options of the run, or null.</param>
        /// <returns>The two lengths, or Current when both are unset.</returns>
        private static String DescribeLineup
            (
            HaulBuilderOptions? Options
            )
        {
            if (Options == null)
            {
                return "Current";
            }

            Double Entry = LineupLengths.EntryFeet(Options);
            Double Exit = LineupLengths.ExitFeet(Options);
            return String.Format(
                CultureInfo.InvariantCulture,
                "entry {0:0.###} ft, exit {1:0.###} ft",
                Entry,
                Exit);
        }
    }

    /// <summary>
    /// One reference-field row. Property names become the baseline JSON.
    /// </summary>
    public sealed class FieldSummary
    {
        /// <summary>Gets or sets the field key.</summary>
        public String Name { get; set; } = String.Empty;

        /// <summary>Gets or sets the AGD path that was planned.</summary>
        public String AgdPath { get; set; } = String.Empty;

        /// <summary>Gets or sets the SHA-256 of that AGD.</summary>
        public String AgdSha256 { get; set; } = String.Empty;

        /// <summary>Gets or sets the commit that compiled the planner.</summary>
        public String BuildCommit { get; set; } = String.Empty;

        /// <summary>Gets or sets the output directory.</summary>
        public String OutputDirectory { get; set; } = String.Empty;

        /// <summary>Gets or sets the published-haul fingerprint.</summary>
        public String Fingerprint { get; set; } = String.Empty;

        /// <summary>Gets or sets how many hauls were published.</summary>
        public Int32 Hauls { get; set; }

        /// <summary>Gets or sets deterministic hours.</summary>
        public Double DeterministicHours { get; set; }

        /// <summary>Gets or sets scheduled hours.</summary>
        public Double ScheduledHours { get; set; }

        /// <summary>Gets or sets the diesel cost in dollars. Null when diesel inputs were not set.</summary>
        public Double? DieselCost { get; set; }

        /// <summary>Gets or sets the diesel model's average load percent. Null when diesel was not priced.</summary>
        public Double? MeanDieselLoadPercent { get; set; }

        /// <summary>Gets or sets the mean haul load as a percent of the bowl.</summary>
        public Double MeanLoadPercent { get; set; }

        /// <summary>Gets or sets published cut volume in bank cubic yards.</summary>
        public Double CutBcy { get; set; }

        /// <summary>Gets or sets published fill volume in bank cubic yards.</summary>
        public Double DumpedBcy { get; set; }

        /// <summary>Gets or sets end-surface volume beyond the finish tolerance, in BCY.</summary>
        public Double ResidueBcy { get; set; }

        /// <summary>Gets or sets cells beyond the finish tolerance.</summary>
        public Int32 ResidueCells { get; set; }

        /// <summary>Gets or sets end-surface volume inside the tolerance but off grade, in BCY.</summary>
        public Double LandPlaneBcy { get; set; }

        /// <summary>Gets or sets cells inside the tolerance but off grade.</summary>
        public Int32 LandPlaneCells { get; set; }

        /// <summary>Gets or sets land-plane cut in bank cubic yards.</summary>
        public Double LandPlaneCutBcy { get; set; }

        /// <summary>Gets or sets land-plane fill in bank cubic yards.</summary>
        public Double LandPlaneFillBcy { get; set; }

        /// <summary>Gets or sets the largest land-plane deviation in millimetres.</summary>
        public Double LandPlaneMaxDeviationMm { get; set; }

        /// <summary>Gets or sets residue cut in bank cubic yards.</summary>
        public Double ResidueCutBcy { get; set; }

        /// <summary>Gets or sets residue fill in bank cubic yards.</summary>
        public Double ResidueFillBcy { get; set; }

        /// <summary>Gets or sets the grade band used for the run, in millimetres. Zero is off.</summary>
        public Double GradeToleranceMm { get; set; }

        /// <summary>Gets or sets the publish floor as a fraction of the bowl. Zero is off.</summary>
        public Double MinTripLoadPct { get; set; }

        /// <summary>Gets or sets whether the residue sweep ran.</summary>
        public Boolean ResidueSweep { get; set; }

        /// <summary>Gets or sets the blade-up cap in metres. Zero is off.</summary>
        public Double MaxBladeUpTransitM { get; set; }

        /// <summary>Gets or sets the lineup mode name. Current is today's straight.</summary>
        public String LineupMode { get; set; } = "Current";

        /// <summary>Gets or sets the entry straight in feet. The equipment length when that is the source.</summary>
        public Double EntryLineupFt { get; set; }

        /// <summary>Gets or sets where the entry straight came from.</summary>
        public String EntryLineupSource { get; set; } = String.Empty;

        /// <summary>Gets or sets the exit straight in feet. The equipment length when that is the source.</summary>
        public Double ExitStraightFt { get; set; }

        /// <summary>Gets or sets where the exit straight came from.</summary>
        public String ExitStraightSource { get; set; } = String.Empty;

        /// <summary>Gets or sets blade-up between cut pieces, summed over the hauls, in metres.</summary>
        public Double BladeUpTotalM { get; set; }

        /// <summary>Gets or sets the longest single driven blade-up hop between two cut pieces, in metres.</summary>
        public Double BladeUpMaxM { get; set; }

        /// <summary>Gets or sets the most blade-up one haul drives between its cut pieces, in metres.</summary>
        public Double BladeUpHaulMaxM { get; set; }

        /// <summary>Gets or sets pieces the cap left for another haul.</summary>
        public Int32 PiecesDeclined { get; set; }

        /// <summary>Gets or sets unrecorded cut summed over every whole_plan block, in bank cubic yards.</summary>
        public Double UnrecordedCutBcy { get; set; }

        /// <summary>Gets or sets unrecorded fill summed over every whole_plan block, in bank cubic yards.</summary>
        public Double UnrecordedFillBcy { get; set; }

        /// <summary>Gets or sets the cut guidance drove, summed over every whole_plan block, in bank cubic yards.</summary>
        public Double GuidedCutBcy { get; set; }

        /// <summary>Gets or sets hauls the floor left unpublished.</summary>
        public Int32 UnpublishedHauls { get; set; }

        /// <summary>Gets or sets the load those hauls were carrying, in bank cubic yards.</summary>
        public Double UnpublishedBcy { get; set; }

        /// <summary>Gets or sets hauls the residue sweep published.</summary>
        public Int32 SweepHauls { get; set; }

        /// <summary>Gets or sets the load those sweep hauls carry, in bank cubic yards.</summary>
        public Double SweepBcy { get; set; }

        /// <summary>Gets or sets published hauls whose load is under 15 percent of the bowl.</summary>
        public Int32 HaulsUnder15Pct { get; set; }

        /// <summary>Gets or sets published hauls whose load is at least 90 percent of the bowl.</summary>
        public Int32 HaulsAtLeast90Pct { get; set; }

        /// <summary>Gets or sets the deepest residue cell, in millimetres.</summary>
        public Double ResidueMaxDeviationMm { get; set; }

        /// <summary>Gets or sets grid rows commented scraper-done.</summary>
        public Int32 StatusScraperDone { get; set; }

        /// <summary>Gets or sets grid rows commented land plane.</summary>
        public Int32 StatusLandPlane { get; set; }

        /// <summary>Gets or sets grid rows commented residue not planned.</summary>
        public Int32 StatusResidue { get; set; }

        /// <summary>Gets or sets grid rows commented road.</summary>
        public Int32 StatusRoad { get; set; }

        /// <summary>Gets or sets the plan profile name.</summary>
        public String PlanProfile { get; set; } = "Finish";

        /// <summary>Gets or sets whether the grade band came from the profile.</summary>
        public String GradeToleranceSource { get; set; } = String.Empty;

        /// <summary>Gets or sets whether the publish floor came from the profile.</summary>
        public String MinTripLoadSource { get; set; } = String.Empty;

        /// <summary>Gets or sets whether the residue sweep came from the profile.</summary>
        public String ResidueSweepSource { get; set; } = String.Empty;

        /// <summary>Gets or sets whether the blade-up cap came from the profile.</summary>
        public String MaxBladeUpSource { get; set; } = String.Empty;

        /// <summary>Gets or sets whether the lineup came from the profile.</summary>
        public String LineupSource { get; set; } = String.Empty;

        /// <summary>Gets or sets whether leave-field permission came from the profile.</summary>
        public String AllowLeaveSource { get; set; } = String.Empty;

        /// <summary>Gets or sets the fingerprint of a second run in the same process. Empty when not requested.</summary>
        public String RepeatFingerprint { get; set; } = String.Empty;

        /// <summary>Gets or sets rebuilt connectors whose centreline leaves the field.</summary>
        public Int32 LeavingConnectors { get; set; }

        /// <summary>Gets or sets metres of those centrelines outside the field.</summary>
        public Double LeavingOutsideMetres { get; set; }

        /// <summary>Gets or sets the farthest outside point, in metres.</summary>
        public Double LeavingFarthestMetres { get; set; }

        /// <summary>Gets or sets the side of that farthest point.</summary>
        public String LeavingFarthestSide { get; set; } = String.Empty;

        /// <summary>Gets or sets the sides any leaving connector reached.</summary>
        public String LeavingSides { get; set; } = String.Empty;

        /// <summary>Gets or sets connectors that reach north of the field.</summary>
        public Int32 LeavingNorth { get; set; }

        /// <summary>Gets or sets connectors that reach east of the field.</summary>
        public Int32 LeavingEast { get; set; }

        /// <summary>Gets or sets connectors that reach south of the field.</summary>
        public Int32 LeavingSouth { get; set; }

        /// <summary>Gets or sets connectors that reach west of the field.</summary>
        public Int32 LeavingWest { get; set; }

        /// <summary>Gets or sets drivability warnings if leaving curves were refused. Negative when not measured.</summary>
        public Int32 WarningsIfLeavingForbidden { get; set; } = -1;

        /// <summary>Gets or sets the largest field-cell error the road finish check measured, in millimetres.</summary>
        public Double MaxFieldAbsErrorMm { get; set; }

        /// <summary>Gets or sets the largest pan-cell error the road finish check measured, in millimetres.</summary>
        public Double MaxPanAbsErrorMm { get; set; }

        /// <summary>Gets or sets roughness in millimetres.</summary>
        public Double RoughnessMm { get; set; }

        /// <summary>Gets or sets RMS deviation in millimetres.</summary>
        public Double RmsDeviationMm { get; set; }

        /// <summary>Gets or sets the largest absolute deviation in millimetres.</summary>
        public Double MaxAbsDeviationMm { get; set; }

        /// <summary>Gets or sets cells beyond the finish tolerance.</summary>
        public Int32 CellsBeyondTolerance { get; set; }

        /// <summary>Gets or sets cells beyond 25 mm.</summary>
        public Int32 CellsBeyond25Mm { get; set; }

        /// <summary>Gets or sets cells beyond 61 mm.</summary>
        public Int32 CellsBeyond61Mm { get; set; }

        /// <summary>Gets or sets valid cells scored.</summary>
        public Int32 ValidCells { get; set; }

        /// <summary>Gets or sets drivability warnings.</summary>
        public Int32 DrivabilityWarnings { get; set; }

        /// <summary>Gets or sets cycle-check violations.</summary>
        public Int32 CycleViolations { get; set; }

        /// <summary>Gets or sets hauls that cut and do not dump.</summary>
        public Int32 HaulsWithCutAndNoDump { get; set; }

        /// <summary>Gets or sets whether the east road was added.</summary>
        public Boolean EastRoad { get; set; }

        /// <summary>Gets or sets the settings file. Empty when the run used library defaults.</summary>
        public String SettingsPath { get; set; } = String.Empty;

        /// <summary>Gets or sets where the applied values came from.</summary>
        public String SettingsSource { get; set; } = String.Empty;

        /// <summary>
        /// Gets or sets whether an undrivable route throws.
        /// Reference runs leave this false, matching Designer.
        /// </summary>
        public Boolean DrivabilityThrows { get; set; }

        /// <summary>Gets or sets the road finish-check outcome.</summary>
        public String RoadFinish { get; set; } = "not checked";

        /// <summary>Gets or sets wall-clock seconds.</summary>
        public Double WallClockSeconds { get; set; }

        /// <summary>Gets or sets the exception text when the run did not return.</summary>
        public String? Error { get; set; }

        /// <summary>
        /// Gets or sets a note when the fingerprint is not the returned plan.
        /// Empty when the engine returned the plan after bowl close.
        /// </summary>
        public String PlanNote { get; set; } = String.Empty;

        /// <summary>Gets or sets an error from writing the predicted AGD.</summary>
        public String? PredictedAgdError { get; set; }
    }

    /// <summary>
    /// The baseline file later tasks compare against. One entry per reference field.
    /// </summary>
    public sealed class BaselineFile
    {
        /// <summary>Gets or sets the commit that wrote the file.</summary>
        public String BuildCommit { get; set; } = String.Empty;

        /// <summary>Gets or sets whether the second Shop 2 run hashed the same as the first.</summary>
        public Boolean Shop2Deterministic { get; set; }

        /// <summary>Gets or sets the second Shop 2 fingerprint.</summary>
        public String Shop2RepeatFingerprint { get; set; } = String.Empty;

        /// <summary>Gets or sets the four reference fields.</summary>
        public Dictionary<String, FieldSummary> Fields { get; set; } = new Dictionary<String, FieldSummary>();
    }
}

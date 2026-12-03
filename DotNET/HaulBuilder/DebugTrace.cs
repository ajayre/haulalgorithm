using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace HaulBuilder
{
    /// <summary>
    /// Writes the human-readable debug trace for one haul-builder run.
    /// The file lists every option, then the decisions recorded on the result,
    /// then the plan stats and one line per published haul.
    /// </summary>
    internal static class DebugTrace
    {
        /// <summary>True while the run in progress asked for a trace file.</summary>
        private static volatile Boolean Recording;

        /// <summary>Notes collected for the machine-quantity section.</summary>
        private static readonly List<String> Notes = new List<String>();

        /// <summary>Keys already noted, so a hot reader records one line.</summary>
        private static readonly ConcurrentDictionary<String, Byte> Noted =
            new ConcurrentDictionary<String, Byte>();

        /// <summary>Guards the note list.</summary>
        private static readonly Object NoteGate = new Object();

        /// <summary>
        /// Starts or clears the machine-quantity notes for one run.
        /// </summary>
        /// <param name="Options">Options about to be planned.</param>
        internal static void Begin
            (
            HaulBuilderOptions Options
            )
        {
            lock (NoteGate)
            {
                Notes.Clear();
                Noted.Clear();
                Recording = (Options != null) && Options.EnableDebugTrace;
            }
        }

        /// <summary>
        /// Records one machine quantity the first time a site reads it.
        /// </summary>
        /// <param name="Key">Site name. Later reads with the same key are dropped.</param>
        /// <param name="Line">The value the site used.</param>
        internal static void NoteOnce
            (
            String Key,
            String Line
            )
        {
            if (!Recording)
            {
                return;
            }

            if (!Noted.TryAdd(Key, 0))
            {
                return;
            }

            lock (NoteGate)
            {
                Notes.Add(Line);
            }
        }

        /// <summary>
        /// Checks the trace path when the trace is on, and creates its folder.
        /// A run with the trace off does not need a path.
        /// </summary>
        /// <param name="Options">Options about to be planned.</param>
        /// <exception cref="ArgumentException">
        /// Thrown when the trace is on and the path is empty, a folder, or not a file path.
        /// </exception>
        internal static void RequirePath
            (
            HaulBuilderOptions Options
            )
        {
            Begin(Options);
            if ((Options == null) || !Options.EnableDebugTrace)
            {
                return;
            }

            ResolvePath(Options.DebugTracePath);
        }

        /// <summary>
        /// Writes the trace file for a finished or failed run.
        /// </summary>
        /// <param name="Options">Options used for the run, including the trace path.</param>
        /// <param name="Result">Result collected so far. May be only partly filled when the run failed.</param>
        /// <param name="Failure">Exception that stopped the run, or null when the run finished.</param>
        /// <param name="Elapsed">Wall-clock time from the start of the run until the trace is written.</param>
        internal static void Write
            (
            HaulBuilderOptions Options,
            HaulBuilderResult Result,
            Exception? Failure,
            TimeSpan Elapsed
            )
        {
            String FullPath = ResolvePath(Options.DebugTracePath);
            StringBuilder Text = new StringBuilder();
            WriteHeader(Text, FullPath, Failure, Elapsed, Options, Result);
            WriteLine(Text, 0, "Options");
            WriteCatalogue(Text, Options);
            WriteMachineQuantities(Text);
            WriteDecisions(Text, Result);
            WriteStats(Text, Options, Result);
            WriteHauls(Text, Options, Result);
            File.WriteAllText(FullPath, Text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        /// <summary>
        /// Turns the caller's path into a full file path and creates the parent folder.
        /// </summary>
        /// <param name="PathText">Directory plus file name from the options.</param>
        /// <returns>The full path of the trace file.</returns>
        private static String ResolvePath
            (
            String PathText
            )
        {
            if (String.IsNullOrWhiteSpace(PathText))
            {
                throw new ArgumentException(
                    "Debug trace is on, so DebugTracePath must name the text file to write.",
                    nameof(HaulBuilderOptions.DebugTracePath));
            }

            if (PathText.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                throw new ArgumentException(
                    "Debug trace path contains a character the file system does not allow.",
                    nameof(HaulBuilderOptions.DebugTracePath));
            }

            String FullPath;
            try
            {
                FullPath = Path.GetFullPath(PathText);
            }
            catch (Exception Ex) when (Ex is ArgumentException || Ex is NotSupportedException || Ex is PathTooLongException)
            {
                throw new ArgumentException(
                    "Debug trace path is not a usable file path.",
                    nameof(HaulBuilderOptions.DebugTracePath),
                    Ex);
            }

            // A trailing slash is a folder. The trace is one text file, so the name is required.
            if (String.IsNullOrWhiteSpace(Path.GetFileName(FullPath)) || Directory.Exists(FullPath))
            {
                throw new ArgumentException(
                    "Debug trace path must include the file name, not only a folder.",
                    nameof(HaulBuilderOptions.DebugTracePath));
            }

            String? Folder = Path.GetDirectoryName(FullPath);
            if (!String.IsNullOrEmpty(Folder))
            {
                Directory.CreateDirectory(Folder);
            }

            return FullPath;
        }

        /// <summary>Writes the title, the build identity, the input file, the outcome, and the clock.</summary>
        /// <param name="Text">Trace being built.</param>
        /// <param name="FullPath">Trace file path.</param>
        /// <param name="Failure">Exception that stopped the run, or null.</param>
        /// <param name="Elapsed">Wall-clock time of the run.</param>
        /// <param name="Options">Options used for the run, including the AGD path.</param>
        /// <param name="Result">Result that may already hold the plan fingerprint.</param>
        private static void WriteHeader
            (
            StringBuilder Text,
            String FullPath,
            Exception? Failure,
            TimeSpan Elapsed,
            HaulBuilderOptions Options,
            HaulBuilderResult Result
            )
        {
            WriteLine(Text, 0, "Haul Builder debug trace");
            WriteLine(Text, 0, "Build commit: " + PlanFingerprint.BuildCommit);
            WriteLine(Text, 0, "AGD file: " + AgdFullPath(Options.AgdPath));
            WriteLine(Text, 0, "AGD SHA-256: " + AgdSha256(Options.AgdPath));
            WriteLine(Text, 0, "Status: " + ((Failure == null) ? "completed" : "failed"));
            WriteLine(Text, 0, "Written: " + DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " UTC");
            WriteLine(Text, 0, "Wall clock: " + Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s");
            WriteLine(Text, 0, "Trace file: " + FullPath);
            if (!String.IsNullOrEmpty(Result.PlanFingerprint))
            {
                WriteLine(Text, 0, "Plan fingerprint: " + Result.PlanFingerprint);
            }

            if (Failure != null)
            {
                WriteLine(Text, 0, "Failure: " + Failure.GetType().Name + ": " + Failure.Message);
            }

            WriteProfileSources(Text, Options);
            Text.AppendLine();
        }

        /// <summary>
        /// Writes which profile options came from the preset and which the caller set.
        /// Absent when the preset was not applied.
        /// </summary>
        /// <param name="Text">Trace being built.</param>
        /// <param name="Options">Options the run read, after the preset.</param>
        private static void WriteProfileSources
            (
            StringBuilder Text,
            HaulBuilderOptions Options
            )
        {
            ProfileSources? Sources = Options.ProfileSources;
            if (Sources == null)
            {
                return;
            }

            WriteLine(Text, 0, "Plan profile: " + Options.PlanProfile);
            WriteLine(Text, 0, "Grade tolerance: " + FormatNumber(Options.GradeToleranceMm) + " mm (" + ProfileSources.Word(Sources.GradeToleranceFromProfile) + ")");
            WriteLine(Text, 0, "Min trip load: " + FormatNumber(Options.MinTripLoadPct * 100.0) + "% (" + ProfileSources.Word(Sources.MinTripLoadFromProfile) + ")");
            WriteLine(Text, 0, "Residue sweep: " + YesNo(Options.ResidueSweep) + " (" + ProfileSources.Word(Sources.ResidueSweepFromProfile) + ")");
            WriteLine(Text, 0, "Max blade-up transit: " + FormatNumber(Options.MaxBladeUpTransitM) + " m (" + ProfileSources.Word(Sources.MaxBladeUpFromProfile) + ")");
            // The same hop the lifecycle drives. Printed beside the cap so a short cap is visible.
            Double TurnaroundM = GuidancePlanner.MinimumTurnaroundM(Options);
            WriteLine(Text, 0, "Minimum turnaround: " + FormatNumber(TurnaroundM) + " m");
            if ((Options.MaxBladeUpTransitM > 0.0) && (Options.MaxBladeUpTransitM < TurnaroundM))
            {
                WriteLine(Text, 0, "Turnarounds inside one cut piece cannot be refused at this cap, so gaps over the cap are expected.");
            }
            WriteLine(Text, 0, "Entry lineup: " + FormatNumber(LineupLengths.EntryFeet(Options)) + " ft (" + LineupLengths.EntrySource(Options) + ")");
            WriteLine(Text, 0, "Exit straight: " + FormatNumber(LineupLengths.ExitFeet(Options)) + " ft (" + LineupLengths.ExitSource(Options) + ")");
            WriteLine(Text, 0, "Allow leave field: " + YesNo(Options.AllowLeaveField) + " (" + ProfileSources.Word(Sources.AllowLeaveFromProfile) + ")");
        }

        /// <summary>Full path of the AGD, or the original text when it cannot be resolved.</summary>
        /// <param name="PathText">Path from the options.</param>
        /// <returns>The path to print.</returns>
        private static String AgdFullPath
            (
            String? PathText
            )
        {
            if (String.IsNullOrWhiteSpace(PathText))
            {
                return "not set";
            }

            try
            {
                return Path.GetFullPath(PathText);
            }
            catch (Exception Ex) when (Ex is ArgumentException || Ex is NotSupportedException || Ex is PathTooLongException)
            {
                return PathText;
            }
        }

        /// <summary>SHA-256 of the AGD bytes, or a short reason when the file cannot be hashed.</summary>
        /// <param name="PathText">Path from the options.</param>
        /// <returns>Lower-case hex, or an explanation.</returns>
        private static String AgdSha256
            (
            String? PathText
            )
        {
            if (String.IsNullOrWhiteSpace(PathText) || !File.Exists(PathText))
            {
                return "not available";
            }

            try
            {
                return PlanFingerprint.HashFile(PathText);
            }
            catch (Exception Ex) when (Ex is IOException || Ex is UnauthorizedAccessException)
            {
                return "not available";
            }
        }

        /// <summary>Writes the machine quantities the scrap-trip and geometry sites actually used.</summary>
        /// <param name="Text">Trace being built.</param>
        private static void WriteMachineQuantities
            (
            StringBuilder Text
            )
        {
            List<String> Copy;
            lock (NoteGate)
            {
                if (Notes.Count == 0)
                {
                    return;
                }

                Copy = new List<String>(Notes);
            }

            Text.AppendLine();
            WriteLine(Text, 0, "Machine quantities");
            for (Int32 Index = 0; Index < Copy.Count; Index += 1)
            {
                WriteLine(Text, 2, Copy[Index]);
            }
        }

        /// <summary>Writes every message the run recorded, in order.</summary>
        /// <param name="Text">Trace being built.</param>
        /// <param name="Result">Result that holds the messages.</param>
        private static void WriteDecisions
            (
            StringBuilder Text,
            HaulBuilderResult Result
            )
        {
            Text.AppendLine();
            WriteLine(Text, 0, "Decisions");
            if ((Result.Messages == null) || (Result.Messages.Count == 0))
            {
                WriteLine(Text, 2, "No decisions were recorded.");
                return;
            }

            for (Int32 Index = 0; Index < Result.Messages.Count; Index += 1)
            {
                WriteLine(Text, 2, (Index + 1).ToString(CultureInfo.InvariantCulture) + ". " + Result.Messages[Index]);
            }
        }

        /// <summary>Writes field, balance, search, time, and diesel figures.</summary>
        /// <param name="Text">Trace being built.</param>
        /// <param name="Options">Options used to size the bowl.</param>
        /// <param name="Result">Completed or partial result.</param>
        private static void WriteStats
            (
            StringBuilder Text,
            HaulBuilderOptions Options,
            HaulBuilderResult Result
            )
        {
            Text.AppendLine();
            WriteLine(Text, 0, "Stats");
            HaulAnalysisMetrics? Metrics = Result.Metrics;
            if (Metrics == null)
            {
                WriteLine(Text, 2, "Plan metrics were not built.");
            }
            else
            {
                WriteLine(Text, 2, "Field area: " + FormatNumber(Metrics.FieldAreaAcres) + " acres");
                WriteLine(Text, 2, "Valid areas: " + Metrics.ValidAreas.ToString(CultureInfo.InvariantCulture));
                WriteLine(Text, 2, "Moved: " + FormatNumber(Metrics.MoveVolumeBcy) + " BCY");
                WriteLine(Text, 2, "Moved per acre: " + FormatNumber(Metrics.MoveVolumeBcyPerAcre) + " BCY/acre");
                WriteLine(Text, 2, "Deterministic hours: " + FormatNumber(Metrics.DeterministicHours) + " h");
                WriteLine(Text, 2, "Scheduled hours: " + FormatNumber(Metrics.ScheduledHours) + " h");
                WriteLine(Text, 2, "Deterministic rate: " + FormatNumber(Metrics.DeterministicMoveRateBcyPerHour) + " BCY/h");
                WriteLine(Text, 2, "Scheduled rate: " + FormatNumber(Metrics.ScheduledMoveRateBcyPerHour) + " BCY/h");
                WriteLine(Text, 2, "Area rate: " + FormatNumber(Metrics.AreaRateAcresPerHour) + " acres/h");
                WriteLine(Text, 2, "Average move: " + FormatNumber(Metrics.AverageMoveDistanceYards) + " yd");
                WriteLine(Text, 2, "Lane axis: " + FormatNumber(Metrics.LaneAxisHeadingDeg) + " deg");
                WriteLine(Text, 2, "Golden target: " + FormatNumber(Metrics.GoldenMoveRateTargetBcyPerHour) + " BCY/h (" + FormatNumber(Metrics.GoldenMoveRateAchievementPercent) + "%, " + (Metrics.MeetsGoldenMoveRateTarget ? "met" : "not met") + ")");
                WriteLine(Text, 2, "Manual cleanup: " + FormatNumber(Metrics.ManualCleanupBcy) + " BCY");
                WriteLine(Text, 2, "Deferred cut: " + FormatNumber(Metrics.DeferredCutBcy) + " BCY");
                WriteLine(Text, 2, "Deferred fill: " + FormatNumber(Metrics.DeferredFillBcy) + " BCY");
            }

            if (Result.Balance == null)
            {
                WriteLine(Text, 2, "Balance: not calculated");
            }
            else
            {
                WriteLine(Text, 2, "Supply: " + FormatNumber(Result.Balance.TotalSupplyBcy) + " BCY");
                WriteLine(Text, 2, "Demand: " + FormatNumber(Result.Balance.TotalDemandBcy) + " BCY");
                WriteLine(Text, 2, "Imbalance: " + FormatNumber(Result.Balance.RelativeImbalance * 100.0) + "%");
                WriteLine(Text, 2, "Balance mode: " + Result.Balance.Mode);
            }

            WriteLine(Text, 2, "Search state: " + SplitWords(Result.State.ToString()));
            WriteLine(Text, 2, "Cluster handoff route: " + Result.ClusterModeStartsAtRoute.ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "Thin-cut handoff route: " + Result.ThinCutStartsAtRoute.ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "Correcting handoff route: " + Result.CorrectingStartsAtRoute.ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "Stopped on ceiling: " + YesNo(Result.StoppedOnCeiling));
            WriteLine(Text, 2, "Cut left at ceiling: " + FormatNumber(Result.CeilingCutLeftBcy) + " BCY");
            WriteLine(Text, 2, "Fill left at ceiling: " + FormatNumber(Result.CeilingFillLeftBcy) + " BCY");
            WriteLine(Text, 2, "Published hauls: " + PublishedCount(Result).ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "Bowl: " + FormatNumber(BowlBcy(Options)) + " BCY");
            WriteLine(Text, 2, "Cleanup routes: " + Result.CleanupRouteCount.ToString(CultureInfo.InvariantCulture) + " (" + FormatNumber(Result.CleanupRouteBcy) + " BCY)");
            WriteLine(Text, 2, "Finishing handed: " + FormatNumber(Result.FinishingHandedBcy) + " BCY, deepest " + FormatNumber(Result.FinishingMaxDepthM * 1000.0) + " mm, cells " + (Result.FinishingCells == null ? "0" : Result.FinishingCells.Count.ToString(CultureInfo.InvariantCulture)));
            WriteLine(Text, 2, "Guidance sequence failures: " + Result.GuidanceSequenceFailureCount.ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "Unsequenceable passes: " + Result.UnsequenceablePassCount.ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "Failed routes: " + Result.FailedRouteCount.ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "Repacked routes: " + Result.RepackedRouteCount.ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "Guidance points: " + (Result.GuidancePoints == null ? "0" : Result.GuidancePoints.Count.ToString(CultureInfo.InvariantCulture)));
            WriteLine(Text, 2, "unrecorded_cut_bcy: " + FormatNumber(Result.UnrecordedCutBcy) + " BCY");
            WriteLine(Text, 2, "guided_cut_bcy: " + FormatNumber(Result.GuidedCutBcy) + " BCY");
            Double GuidedPerHour = (Metrics != null) && (Metrics.DeterministicHours > 0.0)
                ? Result.GuidedCutBcy / Metrics.DeterministicHours
                : 0.0;
            WriteLine(Text, 2, "guided_cut_bcy_per_det_hour: " + FormatNumber(GuidedPerHour) + " BCY/h");
            if (Options.MaxBladeUpTransitM > 0.0)
            {
                WriteLine(Text, 2, String.Format(
                    CultureInfo.InvariantCulture,
                    "Gaps over cap: {0}, longest {1} m",
                    Result.BladeUpGapsOverCap.ToString(CultureInfo.InvariantCulture),
                    FormatNumber(Result.BladeUpMaxM)));
            }
            WriteLine(Text, 2, "Manual assists: " + (Result.LifecycleGuidance == null ? "not built" : Result.LifecycleGuidance.ManualAssistCount.ToString(CultureInfo.InvariantCulture)));
            WriteGuidanceTime(Text, Result);
            WriteDiesel(Text, Result);
            WriteSurface(Text, Result);
            WriteIssues(Text, Result);
        }

        /// <summary>Writes the plan fingerprint and the end-surface deviation when they were built.</summary>
        /// <param name="Text">Trace being built.</param>
        /// <param name="Result">Result that may hold the report.</param>
        private static void WriteSurface
            (
            StringBuilder Text,
            HaulBuilderResult Result
            )
        {
            if (String.IsNullOrEmpty(Result.PlanFingerprint))
            {
                WriteLine(Text, 2, "Plan fingerprint: not built");
            }
            else
            {
                WriteLine(Text, 2, "Plan fingerprint: " + Result.PlanFingerprint);
            }

            EndSurfaceReport? Surface = Result.EndSurface;
            if (Surface == null)
            {
                WriteLine(Text, 2, "End surface: not built");
                return;
            }

            WriteLine(Text, 2, "End surface cells: " + Surface.ValidCells.ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "RMS deviation: " + FormatNumber(Surface.RmsDeviationMm) + " mm");
            WriteLine(Text, 2, "Max absolute deviation: " + FormatNumber(Surface.MaxAbsDeviationMm) + " mm");
            WriteLine(Text, 2, "Roughness: " + FormatNumber(Surface.RoughnessMm) + " mm");
            WriteLine(Text, 2, "Cells beyond tolerance: " + Surface.CellsBeyondTolerance.ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "Cells beyond 25 mm: " + Surface.CellsBeyond25Mm.ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "Cells beyond 61 mm: " + Surface.CellsBeyond61Mm.ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "Residue beyond tolerance: " + FormatNumber(Surface.ResidueBeyondToleranceBcy) + " BCY, " + Surface.ResidueBeyondToleranceCells.ToString(CultureInfo.InvariantCulture) + " cells");
            WriteLine(Text, 2, "Residue cut: " + FormatNumber(Surface.ResidueCutBcy) + " BCY");
            WriteLine(Text, 2, "Residue fill: " + FormatNumber(Surface.ResidueFillBcy) + " BCY");
            WriteLine(Text, 2, "Land plane: " + FormatNumber(Surface.LandPlaneBcy) + " BCY, " + Surface.LandPlaneCells.ToString(CultureInfo.InvariantCulture) + " cells");
            WriteLine(Text, 2, "Land plane cut: " + FormatNumber(Surface.LandPlaneCutBcy) + " BCY");
            WriteLine(Text, 2, "Land plane fill: " + FormatNumber(Surface.LandPlaneFillBcy) + " BCY");
            WriteLine(Text, 2, "Land plane max deviation: " + FormatNumber(Surface.LandPlaneMaxDeviationMm) + " mm");
            WriteLine(Text, 2, "Residue max deviation: " + FormatNumber(Surface.ResidueMaxDeviationMm) + " mm");
            WriteLine(Text, 2, "Status scraper-done: " + Surface.StatusScraperDone.ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "Status land plane: " + Surface.StatusLandPlane.ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "Status residue not planned: " + Surface.StatusResidue.ToString(CultureInfo.InvariantCulture));
            WriteLine(Text, 2, "Status road: " + Surface.StatusRoad.ToString(CultureInfo.InvariantCulture));
            if (Result.LeaveField != null)
            {
                WriteLine(Text, 2, Result.LeaveField.Format());
            }
            WriteLine(Text, 2, "Cut: " + FormatNumber(Surface.CutBcy) + " BCY");
            WriteLine(Text, 2, "Dumped: " + FormatNumber(Surface.DumpedBcy) + " BCY");
            WriteLine(Text, 2, "Mean load: " + FormatNumber(Surface.MeanLoadPercent) + " %");
            WriteLine(Text, 2, "Hauls with cut and no dump: " + Surface.HaulsWithCutAndNoDump.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Writes guidance distance and phase time when guidance was timed.</summary>
        /// <param name="Text">Trace being built.</param>
        /// <param name="Result">Result that may hold the timing.</param>
        private static void WriteGuidanceTime
            (
            StringBuilder Text,
            HaulBuilderResult Result
            )
        {
            GuidanceTiming.Result? Timing = Result.DetailedGuidanceTime;
            if (Timing == null)
            {
                WriteLine(Text, 2, "Guidance timing: not built");
                return;
            }

            WriteLine(Text, 2, "Guidance distance: " + FormatNumber(Timing.DistanceM) + " m (loaded " + FormatNumber(Timing.LoadedDistanceM) + " m, unloaded " + FormatNumber(Timing.UnloadedDistanceM) + " m)");
            WriteLine(Text, 2, "Guidance time: " + FormatNumber(Timing.TotalSeconds / 3600.0) + " h");
            WriteLine(Text, 2, "Curvature-limited distance: " + FormatNumber(Timing.CurvatureLimitedDistanceM) + " m");
            // The same window the drivability check uses. The timing chord radius is not this number.
            WriteLine(Text, 2, "Minimum curve radius: " + FormatNumber(Result.WindowMinimumRadiusM) + " m");
            WriteLine(Text, 2, "Curves tighter than the tractor: " + CountOf(Result.DrivabilityIssues));
            foreach (KeyValuePair<LifecyclePlanner.Phase, Double> Phase in Timing.PhaseSeconds)
            {
                Timing.PhaseDistanceM.TryGetValue(Phase.Key, out Double DistanceM);
                WriteLine(Text, 4, SplitWords(Phase.Key.ToString()) + ": " + FormatNumber(Phase.Value / 3600.0) + " h, " + FormatNumber(DistanceM) + " m");
            }
        }

        /// <summary>Writes the diesel estimate, or notes that pricing did not run.</summary>
        /// <param name="Text">Trace being built.</param>
        /// <param name="Result">Result that may hold the estimate.</param>
        private static void WriteDiesel
            (
            StringBuilder Text,
            HaulBuilderResult Result
            )
        {
            DieselCost.Result? Diesel = Result.DieselEstimate;
            if (Diesel == null)
            {
                WriteLine(Text, 2, "Diesel: not calculated");
                return;
            }

            WriteLine(Text, 2, "Diesel: " + FormatNumber(Diesel.TotalGallons) + " gal, " + FormatNumber(Diesel.AverageFuelGalPerHour) + " gal/h, " + FormatNumber(Diesel.AverageLoadPercent) + "% of full load, $" + FormatNumber(Diesel.TotalCost));
            if (Diesel.Blocked)
            {
                WriteLine(Text, 4, "Pricing was refused.");
            }
        }

        /// <summary>Writes soil-balance, tiny-load, drivability, and unroutable warnings.</summary>
        /// <param name="Text">Trace being built.</param>
        /// <param name="Result">Result that holds the warning lists.</param>
        private static void WriteIssues
            (
            StringBuilder Text,
            HaulBuilderResult Result
            )
        {
            Text.AppendLine();
            WriteLine(Text, 2, "Soil balance warnings: " + CountOf(Result.RouteBalanceIssues));
            if (Result.RouteBalanceIssues != null)
            {
                foreach (RouteSoilIssue Issue in Result.RouteBalanceIssues)
                {
                    WriteLine(Text, 4, "Haul " + Issue.RouteNumber.ToString(CultureInfo.InvariantCulture) + " " + Issue.Stage + " cut " + FormatNumber(Issue.CutBcy) + " BCY, spread " + FormatNumber(Issue.SpreadBcy) + " BCY");
                }
            }

            WriteLine(Text, 2, "Tiny loads: " + CountOf(Result.TinyLoadIssues));
            if (Result.TinyLoadIssues != null)
            {
                foreach (RouteSoilIssue Issue in Result.TinyLoadIssues)
                {
                    WriteLine(Text, 4, "Haul " + Issue.RouteNumber.ToString(CultureInfo.InvariantCulture) + " " + Issue.Stage + " cut " + FormatNumber(Issue.CutBcy) + " BCY");
                }
            }

            WriteLine(Text, 2, "Cycle violations: " + CountOf(Result.CycleViolations));
            if (Result.CycleViolations != null)
            {
                foreach (CycleViolation Violation in Result.CycleViolations)
                {
                    WriteLine(Text, 4, Violation.Warning);
                }
            }

            WriteLine(Text, 2, "Drivability warnings: " + CountOf(Result.DrivabilityIssues));
            if (Result.DrivabilityIssues != null)
            {
                foreach (DrivabilityIssue Issue in Result.DrivabilityIssues)
                {
                    WriteLine(Text, 4, "Haul " + Issue.RouteNumber.ToString(CultureInfo.InvariantCulture) + ": " + Issue.Warning);
                }
            }

            WriteLine(Text, 2, "Unroutable scraps: " + CountOf(Result.Unroutable));
        }

        /// <summary>Writes one line for each published haul.</summary>
        /// <param name="Text">Trace being built.</param>
        /// <param name="Options">Options used to size the bowl.</param>
        /// <param name="Result">Result that holds the published route.</param>
        private static void WriteHauls
            (
            StringBuilder Text,
            HaulBuilderOptions Options,
            HaulBuilderResult Result
            )
        {
            Text.AppendLine();
            WriteLine(Text, 0, "Hauls");
            List<Pass>? Passes = Result.Route?.OrderedPasses;
            if ((Passes == null) || (Passes.Count == 0))
            {
                WriteLine(Text, 2, "No hauls were published.");
                return;
            }

            Double Bowl = BowlBcy(Options);
            WriteLine(Text, 2, "number  stage        load %     BCY    haul m  cut cells  fill cells  ribbon  finishing");
            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                Pass Pass = Passes[Index];
                Double LoadPercent = (Bowl > 0.0) ? (100.0 * Pass.LoadBcy / Bowl) : 0.0;
                WriteLine(Text, 2, String.Format(
                    CultureInfo.InvariantCulture,
                    "{0,6}  {1,-11} {2,7:0.0} {3,7:0.00} {4,9:0.0} {5,10} {6,11}  {7,-6}  {8}",
                    Index + 1,
                    Pass.Stage,
                    LoadPercent,
                    Pass.LoadBcy,
                    Pass.HaulDistanceM,
                    Pass.CutCells == null ? 0 : Pass.CutCells.Count,
                    Pass.FillCells == null ? 0 : Pass.FillCells.Count,
                    Pass.RibbonOrder ? "yes" : "no",
                    Pass.Finishing ? "yes" : "no"));
            }
        }

        /// <summary>Writes every public option on one object, including nested groups and lists.</summary>
        /// <param name="Text">Trace being built.</param>
        /// <param name="Value">Options object, road, or pad.</param>
        /// <param name="Indent">Spaces before each line.</param>
        /// <summary>
        /// Writes the options in catalogue order, with a heading for each group.
        /// </summary>
        /// <param name="Text">Trace being built.</param>
        /// <param name="Options">Options of the run.</param>
        private static void WriteCatalogue
            (
            StringBuilder Text,
            HaulBuilderOptions Options
            )
        {
            SettingGroup? Last = null;
            foreach (SettingCatalogueEntry Entry in SettingCatalogue.Entries)
            {
                if (Last != Entry.Group)
                {
                    WriteLine(Text, 2, GroupHeading(Entry.Group));
                    Last = Entry.Group;
                }

                Object? Owner = Options;
                String Name = Entry.Name;
                Int32 Dot = Name.IndexOf('.');
                if (Dot > 0)
                {
                    // Nested groups are properties of the options, not of the catalogue name.
                    String ContainerName = Name.Substring(0, Dot);
                    PropertyInfo? Container = typeof(HaulBuilderOptions).GetProperty(ContainerName);
                    Owner = Container?.GetValue(Options);
                    Name = Name.Substring(Dot + 1);
                }

                if (Owner == null)
                {
                    WriteLine(Text, 4, SplitWords(Name) + ": not set");
                    continue;
                }

                PropertyInfo? Property = Owner.GetType().GetProperty(Name);
                if (Property == null)
                {
                    WriteLine(Text, 4, SplitWords(Name) + ": not set");
                    continue;
                }

                WriteProperty(Text, Owner, Property, 4);
            }
        }

        /// <summary>Heading printed before a catalogue group.</summary>
        /// <param name="Group">Group whose settings follow.</param>
        /// <returns>The heading text.</returns>
        private static String GroupHeading
            (
            SettingGroup Group
            )
        {
            return Group switch
            {
                SettingGroup.Plan => "Plan",
                SettingGroup.Field => "Field",
                SettingGroup.Machine => "Machine",
                SettingGroup.Diesel => "Diesel",
                SettingGroup.AdvancedOptimisation => "Advanced optimisation",
                SettingGroup.RoadsAndPads => "Roads and pads",
                SettingGroup.OutputAndImages => "Output and images",
                SettingGroup.Debug => "Debug",
                SettingGroup.Pivot => "Pivot",
                SettingGroup.Ponding => "Ponding",
                _ => Group.ToString() ?? String.Empty,
            };
        }

        private static void WriteObject
            (
            StringBuilder Text,
            Object Value,
            Int32 Indent
            )
        {
            PropertyInfo[] Properties = Value.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            Array.Sort(Properties, (Left, Right) => Left.MetadataToken.CompareTo(Right.MetadataToken));
            foreach (PropertyInfo Property in Properties)
            {
                if (!Property.CanRead || (Property.GetIndexParameters().Length > 0))
                {
                    continue;
                }

                WriteProperty(Text, Value, Property, Indent);
            }
        }

        /// <summary>Writes one option in a form a person can read.</summary>
        /// <param name="Text">Trace being built.</param>
        /// <param name="Owner">Object that owns the property.</param>
        /// <param name="Property">Property to write.</param>
        /// <param name="Indent">Spaces before the line.</param>
        private static void WriteProperty
            (
            StringBuilder Text,
            Object Owner,
            PropertyInfo Property,
            Int32 Indent
            )
        {
            Object? Value = Property.GetValue(Owner);
            (String Label, String Unit, Double Scale) = Describe(Property.Name);
            Type Type = Property.PropertyType;
            if (TryGetListItemType(Type, out Type ItemType))
            {
                WriteLine(Text, Indent, Label);
                WriteList(Text, Value, ItemType, Indent + 2);
                return;
            }

            Type Scalar = Nullable.GetUnderlyingType(Type) ?? Type;
            if (IsOptionsObject(Scalar))
            {
                WriteLine(Text, Indent, Label);
                if (Value == null)
                {
                    WriteLine(Text, Indent + 2, "not set");
                    return;
                }

                WriteObject(Text, Value, Indent + 2);
                return;
            }

            WriteLine(Text, Indent, Label + ": " + FormatScalar(Value, Scalar, Unit, Scale));
        }

        /// <summary>Writes a list of text, points, or nested option objects.</summary>
        /// <param name="Text">Trace being built.</param>
        /// <param name="Value">The list, or null.</param>
        /// <param name="ItemType">Type of one item.</param>
        /// <param name="Indent">Spaces before each item.</param>
        private static void WriteList
            (
            StringBuilder Text,
            Object? Value,
            Type ItemType,
            Int32 Indent
            )
        {
            if (Value is not IEnumerable Items)
            {
                WriteLine(Text, Indent, "not set");
                return;
            }

            Int32 Count = 0;
            foreach (Object? Item in Items)
            {
                Count += 1;
                if (ItemType == typeof(String))
                {
                    WriteLine(Text, Indent, "- " + (String.IsNullOrEmpty(Item as String) ? "not set" : Item));
                }
                else if (IsTupleType(ItemType))
                {
                    WriteLine(Text, Indent, "- " + FormatTuple(Item as ITuple));
                }
                else if (IsOptionsObject(ItemType))
                {
                    WriteLine(Text, Indent, Count.ToString(CultureInfo.InvariantCulture));
                    if (Item == null)
                    {
                        WriteLine(Text, Indent + 2, "not set");
                    }
                    else
                    {
                        WriteObject(Text, Item, Indent + 2);
                    }
                }
                else
                {
                    WriteLine(Text, Indent, "- " + (Item?.ToString() ?? "not set"));
                }
            }

            if (Count == 0)
            {
                WriteLine(Text, Indent, "none");
            }
        }

        /// <summary>Formats one option value that is not a list or a nested group.</summary>
        /// <param name="Value">Property value. Null means the caller left it unset.</param>
        /// <param name="Type">Value type with nullable stripped.</param>
        /// <param name="Unit">Unit suffix, or empty.</param>
        /// <param name="Scale">Multiplier applied to a number before it is written. Load fractions use 100 so 0.15 reads as 15%.</param>
        /// <returns>The text to put after the colon.</returns>
        private static String FormatScalar
            (
            Object? Value,
            Type Type,
            String Unit,
            Double Scale
            )
        {
            if (Value == null)
            {
                return String.IsNullOrEmpty(Unit) ? "not set" : "not set (" + Unit + ")";
            }

            if (Type == typeof(Boolean))
            {
                return YesNo((Boolean)Value);
            }

            if (Type == typeof(String))
            {
                String Text = (String)Value;
                return String.IsNullOrWhiteSpace(Text) ? "not set" : Text;
            }

            if (Type.IsEnum)
            {
                return SplitWords(Value.ToString() ?? String.Empty);
            }

            if ((Type == typeof(Double)) || (Type == typeof(Single)))
            {
                return WithUnit(FormatNumber(Convert.ToDouble(Value, CultureInfo.InvariantCulture) * Scale), Unit);
            }

            if ((Type == typeof(Int32)) || (Type == typeof(Int64)) || (Type == typeof(Int16)))
            {
                return WithUnit(Convert.ToInt64(Value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture), Unit);
            }

            return Value.ToString() ?? "not set";
        }

        /// <summary>Formats one point or other value tuple.</summary>
        /// <param name="Tuple">Tuple value, or null.</param>
        /// <returns>Comma-separated numbers.</returns>
        private static String FormatTuple
            (
            ITuple? Tuple
            )
        {
            if (Tuple == null)
            {
                return "not set";
            }

            String[] Parts = new String[Tuple.Length];
            for (Int32 Index = 0; Index < Tuple.Length; Index += 1)
            {
                Object? Part = Tuple[Index];
                Parts[Index] = (Part is Double Number) || (Part is Single)
                    ? FormatNumber(Convert.ToDouble(Part, CultureInfo.InvariantCulture))
                    : (Part?.ToString() ?? "not set");
            }

            return String.Join(", ", Parts);
        }

        /// <summary>
        /// Splits a property name into words and a unit.
        /// A name this table does not recognise is still written, without a unit.
        /// </summary>
        /// <param name="Name">Public property name.</param>
        /// <returns>The label, the unit, and the number scale. The unit is empty when the name has none.</returns>
        private static (String Label, String Unit, Double Scale) Describe
            (
            String Name
            )
        {
            if (String.Equals(Name, "AgdPath", StringComparison.Ordinal))
            {
                return ("AGD file", String.Empty, 1.0);
            }

            if (String.Equals(Name, "CutFillRatio", StringComparison.Ordinal))
            {
                return ("Cut/fill ratio", String.Empty, 1.0);
            }

            if (String.Equals(Name, "DebugTracePath", StringComparison.Ordinal))
            {
                return ("Debug trace file", String.Empty, 1.0);
            }

            if (String.Equals(Name, "X", StringComparison.Ordinal))
            {
                return ("Easting", "m", 1.0);
            }

            if (String.Equals(Name, "Y", StringComparison.Ordinal))
            {
                return ("Northing", "m", 1.0);
            }

            // These two store a fraction of the bowl. 0.15 is 15 percent, not 0.15 percent.
            if (String.Equals(Name, "MinTripLoadPct", StringComparison.Ordinal)
                || String.Equals(Name, "PackingMinLoadPct", StringComparison.Ordinal)
                || String.Equals(Name, "RoadMinTripLoadPct", StringComparison.Ordinal))
            {
                return (SplitWords(Name.Substring(0, Name.Length - 3)), "%", 100.0);
            }

            (String Stem, String Unit) = StripUnit(Name);
            return (SplitWords(Stem), Unit, 1.0);
        }

        /// <summary>Removes a known unit ending from a property name.</summary>
        /// <param name="Name">Property name.</param>
        /// <returns>The name without the unit ending, and the unit text.</returns>
        private static (String Stem, String Unit) StripUnit
            (
            String Name
            )
        {
            // "Hours per foot" is a rate. Stripping the final Ft would call the value a length.
            if (Name.Contains("Per", StringComparison.Ordinal)
                && !Name.EndsWith("GalPerHour", StringComparison.Ordinal)
                && !Name.EndsWith("LbPerBcy", StringComparison.Ordinal)
                && !Name.EndsWith("PerGallon", StringComparison.Ordinal))
            {
                return (Name, String.Empty);
            }

            (String Suffix, String Unit)[] Endings =
            {
                ("GalPerHour", "gal/h"),
                ("LbPerBcy", "lb/BCY"),
                ("PerGallon", "$/gal"),
                ("Mph", "mph"),
                ("Mm", "mm"),
                ("Lcy", "LCY"),
                ("Bcy", "BCY"),
                ("Deg", "deg"),
                ("Pct", "%"),
                ("Hours", "h"),
                ("Seconds", "s"),
                ("Ft", "ft"),
                ("Hp", "hp"),
                ("Lb", "lb"),
            };
            foreach ((String Suffix, String Unit) Ending in Endings)
            {
                if (Name.EndsWith(Ending.Suffix, StringComparison.Ordinal) && (Name.Length > Ending.Suffix.Length))
                {
                    return (Name.Substring(0, Name.Length - Ending.Suffix.Length), Ending.Unit);
                }
            }

            // Seconds are stored as names ending in TimeS or PenaltyS. Metres end in a lone M.
            if ((Name.EndsWith("TimeS", StringComparison.Ordinal) || Name.EndsWith("PenaltyS", StringComparison.Ordinal))
                && (Name.Length > 1))
            {
                return (Name.Substring(0, Name.Length - 1), "s");
            }

            if (Name.EndsWith("M", StringComparison.Ordinal)
                && (Name.Length > 2)
                && Char.IsLower(Name[Name.Length - 2]))
            {
                return (Name.Substring(0, Name.Length - 1), "m");
            }

            if (Name.EndsWith("In", StringComparison.Ordinal)
                && (Name.Length > 2)
                && Char.IsLower(Name[Name.Length - 3]))
            {
                return (Name.Substring(0, Name.Length - 2), "in");
            }

            return (Name, String.Empty);
        }

        /// <summary>Turns PascalCase into words, leaving the first word capitalised.</summary>
        /// <param name="Name">Name with no unit suffix.</param>
        /// <returns>Words separated by spaces.</returns>
        private static String SplitWords
            (
            String Name
            )
        {
            if (String.IsNullOrEmpty(Name))
            {
                return Name;
            }

            StringBuilder Words = new StringBuilder();
            for (Int32 Index = 0; Index < Name.Length; Index += 1)
            {
                Char Current = Name[Index];
                if ((Index > 0) && Char.IsUpper(Current))
                {
                    Char Previous = Name[Index - 1];
                    Boolean NextIsLower = (Index + 1 < Name.Length) && Char.IsLower(Name[Index + 1]);
                    // Break before a new word, and before the last capital of an acronym (NrcsMin -> Nrcs Min).
                    if (Char.IsLower(Previous) || (Char.IsUpper(Previous) && NextIsLower))
                    {
                        Words.Append(' ');
                    }
                }

                Words.Append(Current);
            }

            String Raw = Words.ToString();
            if (Raw.Length == 1)
            {
                return Raw;
            }

            return Char.ToUpperInvariant(Raw[0]) + Raw.Substring(1).ToLowerInvariant();
        }

        /// <summary>True when the type is a haul-builder options object rather than a list or a string.</summary>
        /// <param name="Type">Type to test.</param>
        /// <returns>True for a nested options, road, or pad class.</returns>
        private static Boolean IsOptionsObject
            (
            Type Type
            )
        {
            return Type.IsClass
                && (Type != typeof(String))
                && String.Equals(Type.Namespace, "HaulBuilder", StringComparison.Ordinal)
                && !typeof(IEnumerable).IsAssignableFrom(Type);
        }

        /// <summary>True when the type is a value tuple.</summary>
        /// <param name="Type">List item type.</param>
        /// <returns>True for a tuple of coordinates.</returns>
        private static Boolean IsTupleType
            (
            Type Type
            )
        {
            return typeof(ITuple).IsAssignableFrom(Type);
        }

        /// <summary>Reads the item type of a list-shaped property.</summary>
        /// <param name="Type">Property type.</param>
        /// <param name="ItemType">Item type when this returns true.</param>
        /// <returns>True when the property is a generic list.</returns>
        private static Boolean TryGetListItemType
            (
            Type Type,
            out Type ItemType
            )
        {
            if (Type.IsGenericType)
            {
                Type Definition = Type.GetGenericTypeDefinition();
                if ((Definition == typeof(List<>)) || (Definition == typeof(IReadOnlyList<>)) || (Definition == typeof(IList<>)))
                {
                    ItemType = Type.GetGenericArguments()[0];
                    return true;
                }
            }

            ItemType = Type;
            return false;
        }

        /// <summary>Appends a unit when the property name carried one.</summary>
        /// <param name="Number">Already formatted number.</param>
        /// <param name="Unit">Unit text, or empty.</param>
        /// <returns>The number, with the unit when there is one.</returns>
        private static String WithUnit
            (
            String Number,
            String Unit
            )
        {
            if (String.IsNullOrEmpty(Unit))
            {
                return Number;
            }

            if (String.Equals(Unit, "%", StringComparison.Ordinal))
            {
                return Number + "%";
            }

            return Number + " " + Unit;
        }

        /// <summary>Formats a finite number without trailing scientific notation.</summary>
        /// <param name="Value">Number to format.</param>
        /// <returns>Up to four decimal places.</returns>
        private static String FormatNumber
            (
            Double Value
            )
        {
            if (!Double.IsFinite(Value))
            {
                return Value.ToString(CultureInfo.InvariantCulture);
            }

            return Value.ToString("0.####", CultureInfo.InvariantCulture);
        }

        /// <summary>Published haul count, or zero when the route was not built.</summary>
        /// <param name="Result">Result to read.</param>
        /// <returns>How many hauls are on the route.</returns>
        private static Int32 PublishedCount
            (
            HaulBuilderResult Result
            )
        {
            return Result.Route?.OrderedPasses?.Count ?? 0;
        }

        /// <summary>Bowl capacity in bank cubic yards.</summary>
        /// <param name="Options">Options that carry capacity and swell.</param>
        /// <returns>Zero when swell is not positive.</returns>
        private static Double BowlBcy
            (
            HaulBuilderOptions Options
            )
        {
            if ((Options.SwellFactor <= 0.0) || !Double.IsFinite(Options.SwellFactor))
            {
                return 0.0;
            }

            return Options.ScraperCapacityLcy / Options.SwellFactor;
        }

        /// <summary>Count of a list that may be null.</summary>
        /// <param name="Items">List to count.</param>
        /// <returns>Zero when the list is null.</returns>
        private static String CountOf
            (
            ICollection? Items
            )
        {
            return (Items == null ? 0 : Items.Count).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Yes or no for a flag.</summary>
        /// <param name="Value">Flag value.</param>
        /// <returns><c>yes</c> or <c>no</c>.</returns>
        private static String YesNo
            (
            Boolean Value
            )
        {
            return Value ? "yes" : "no";
        }

        /// <summary>Appends one indented line.</summary>
        /// <param name="Text">Trace being built.</param>
        /// <param name="Indent">Spaces before the text.</param>
        /// <param name="Line">Line without a trailing newline.</param>
        private static void WriteLine
            (
            StringBuilder Text,
            Int32 Indent,
            String Line
            )
        {
            if (Indent > 0)
            {
                Text.Append(' ', Indent);
            }

            Text.AppendLine(Line);
        }
    }
}

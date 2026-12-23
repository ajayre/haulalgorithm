using System;
using System.Threading;

namespace HaulBuilder
{
    /// <summary>
    /// Ambient rules for short loads. The engine sets them for the whole run.
    /// A search that was not given a scope keeps the older ribbon behaviour.
    /// </summary>
    internal static class SmallLoadRules
    {
        /// <summary>A trip carries once the bowl holds this share of its capacity.</summary>
        public const Double CARRY_LOAD_FRACTION = 0.90;

        /// <summary>Flow and thin-cut trips under this share of the bowl are topped up.</summary>
        public const Double DEFAULT_MIN_TRIP_LOAD_PCT = 0.15;

        /// <summary>A cell this far above design may use the bulk depth cap.</summary>
        public const Double DEEP_CUT_FT = 0.5;

        /// <summary>Lane changes one cut may make before it hauls. Stops one load taking the field.</summary>
        public const Int32 MAX_LANE_CHANGES = 12;

        /// <summary>Extra lifts on the same strip. Each one has to beat a later trip.</summary>
        public const Int32 MAX_RECUT_LIFTS = 4;

        /// <summary>Seconds the same-strip loop must save before it is taken.</summary>
        public const Double RECUT_FASTER_MARGIN_S = 0.5;

        /// <summary>Most fragments one packed trip may visit.</summary>
        public const Int32 DEFAULT_MAX_FRAGMENTS_PER_TRIP = 8;

        /// <summary>How many leftover headings may be swept before the rest is finished.</summary>
        public const Int32 DEFAULT_MAX_CLEANUP_SWEEPS = 2;

        /// <summary>Rules for the haul run now executing on this flow.</summary>
        private static readonly AsyncLocal<Snapshot> Ambient = new AsyncLocal<Snapshot>();

        /// <summary>True when this run set a scope. Direct searches stay on the old rules.</summary>
        internal static Boolean IsActive => Ambient.Value != null;

        /// <summary>Bowl capacity in bank cubic yards. Zero when no scope is set.</summary>
        internal static Double BowlBcy => Ambient.Value?.BowlBcy ?? 0.0;

        /// <summary>
        /// Reach in feet. Zero means twice the turning diameter, including when no scope is set.
        /// </summary>
        internal static Double MultiPassReachFt => Ambient.Value?.MultiPassReachFt ?? 0.0;

        /// <summary>Bulk bite in feet. Zero keeps the grid depth cap.</summary>
        internal static Double BulkMaxDepthPerPassFt => Ambient.Value?.BulkMaxDepthPerPassFt ?? 0.0;

        /// <summary>Cut speed in metres per second.</summary>
        internal static Double CutSpeedMps => Ambient.Value?.CutSpeedMps ?? DefaultCutMps;

        /// <summary>Turn speed in metres per second.</summary>
        internal static Double TurnSpeedMps => Ambient.Value?.TurnSpeedMps ?? DefaultTurnMps;

        /// <summary>Loaded haul speed in metres per second.</summary>
        internal static Double LoadedSpeedMps => Ambient.Value?.LoadedSpeedMps ?? DefaultLoadedMps;

        /// <summary>Empty return speed in metres per second.</summary>
        internal static Double ReturnSpeedMps => Ambient.Value?.ReturnSpeedMps ?? DefaultReturnMps;

        /// <summary>Fill speed in metres per second.</summary>
        internal static Double FillSpeedMps => Ambient.Value?.FillSpeedMps ?? DefaultFillMps;

        /// <summary>Most fragments one packed trip may visit. Eight when no scope is set.</summary>
        internal static Int32 MaxFragmentsPerTrip =>
            Ambient.Value?.MaxFragmentsPerTrip ?? DEFAULT_MAX_FRAGMENTS_PER_TRIP;

        /// <summary>Leftover headings swept before the rest goes to finishing. Two when no scope is set.</summary>
        internal static Int32 MaxCleanupSweeps =>
            Ambient.Value?.MaxCleanupSweeps ?? DEFAULT_MAX_CLEANUP_SWEEPS;

        /// <summary>
        /// Grade band in metres. A remaining cut or fill inside this is done.
        /// Zero when no scope is set, or when the option is off, so a direct search keeps the old dust test.
        /// The value lives on this run's snapshot. The next run's <see cref="Push"/> replaces it.
        /// </summary>
        internal static Double GradeToleranceM =>
            Ambient.Value?.GradeToleranceM ?? 0.0;

        /// <summary>
        /// Finish tolerance in metres. Zero when no scope is set.
        /// ResidueSweep uses this when the grade band is off. Selectors use the same line.
        /// </summary>
        internal static Double FinishToleranceM =>
            Ambient.Value?.FinishToleranceM ?? 0.0;

        /// <summary>
        /// Publish floor for this run, as a fraction of the bowl.
        /// Zero when no scope is set or the option is off.
        /// </summary>
        internal static Double PublishFloor =>
            Ambient.Value?.PublishFloor ?? 0.0;

        /// <summary>
        /// True when this run asked for the residue sweep.
        /// False when no scope is set.
        /// </summary>
        internal static Boolean ResidueSweep =>
            Ambient.Value?.ResidueSweep ?? false;

        /// <summary>
        /// Blade-up cap for this run, in metres.
        /// Zero when no scope is set or the option is off, so a piece is added exactly as today.
        /// </summary>
        internal static Double MaxBladeUpTransitM =>
            Ambient.Value?.MaxBladeUpTransitM ?? 0.0;

        /// <summary>
        /// Longest loaded drive to the next piece, as a multiple of the straight distance.
        /// Zero when no scope is set or the option is off.
        /// </summary>
        internal static Double MaxLoadedDetourRatio =>
            Ambient.Value?.MaxLoadedDetourRatio ?? 0.0;

        /// <summary>
        /// True when a hop between pieces has a limit. The cap and the detour ratio share the same checks.
        /// </summary>
        internal static Boolean HopLimitIsOn =>
            (MaxBladeUpTransitM > 0.0) || (MaxLoadedDetourRatio > 0.0);

        /// <summary>True when this run ends with a drag coverage.</summary>
        internal static Boolean FinishDragPass =>
            Ambient.Value?.FinishDragPass ?? false;

        /// <summary>
        /// Soil, in bank cubic yards per acre, light enough for the drag coverage.
        /// The stop rule when it is on, or 20.
        /// </summary>
        internal static Double DragBcyPerAcre
        {
            get
            {
                Double Limit = Ambient.Value?.StopHaulingBcyPerAcre ?? 0.0;
                return Limit > 0.0 ? Limit : DEFAULT_DRAG_BCY_PER_ACRE;
            }
        }

        /// <summary>Soil a drag coverage is given when no stop rule is set, in bank cubic yards per acre.</summary>
        private const Double DEFAULT_DRAG_BCY_PER_ACRE = 20.0;

        /// <summary>
        /// Entry straight for this run, in metres.
        /// The equipment length when no scope is set.
        /// </summary>
        internal static Double EntryLineupM
        {
            get
            {
                Snapshot? Current = Ambient.Value;
                if (Current == null)
                {
                    return DefaultEquipmentLengthM;
                }

                return Current.EntryLineupM;
            }
        }

        /// <summary>
        /// Exit straight for this run, in metres.
        /// The equipment length when no scope is set. Zero draws no exit straight.
        /// </summary>
        internal static Double ExitStraightM
        {
            get
            {
                Snapshot? Current = Ambient.Value;
                if (Current == null)
                {
                    return DefaultEquipmentLengthM;
                }

                return Current.ExitStraightM;
            }
        }

        /// <summary>
        /// Pieces this run left off a growing bowl because the cap could not reach them.
        /// Zero when no scope is set.
        /// </summary>
        internal static Int32 PiecesDeclined =>
            Ambient.Value?.PiecesDeclined ?? 0;

        /// <summary>
        /// Counts one piece the cap refused.
        /// A run with no scope ignores the call. The haul already built is not split.
        /// </summary>
        internal static void AddDeclinedPiece
            (
            )
        {
            Snapshot? Current = Ambient.Value;
            if (Current == null)
            {
                return;
            }

            Interlocked.Increment(ref Current.PiecesDeclined);
        }

        /// <summary>
        /// Hauls a guidance repack left unpublished on this run.
        /// Zero when no scope is set. The engine copies this onto the result.
        /// </summary>
        internal static Int32 UnpublishedHauls =>
            Ambient.Value?.UnpublishedHauls ?? 0;

        /// <summary>
        /// Load those repack hauls were carrying, in bank cubic yards.
        /// </summary>
        internal static Double UnpublishedBcy =>
            Ambient.Value?.UnpublishedBcy ?? 0.0;

        /// <summary>
        /// Adds hauls the guidance repack did not publish.
        /// The cells stay off the route. The count is this run's snapshot only.
        /// </summary>
        /// <param name="Count">Hauls left off the route.</param>
        /// <param name="LoadBcy">Load they were carrying, in bank cubic yards.</param>
        internal static void AddUnpublished
            (
            Int32 Count,
            Double LoadBcy
            )
        {
            Snapshot? Current = Ambient.Value;
            if (Current == null)
            {
                return;
            }

            Current.UnpublishedHauls += Count;
            Current.UnpublishedBcy += LoadBcy;
        }

        /// <summary>
        /// Cut the haul list still holds that no whole_plan block drove, summed over every block.
        /// Zero when no scope is set.
        /// </summary>
        internal static Double UnrecordedCutBcy =>
            Ambient.Value?.UnrecordedCutBcy ?? 0.0;

        /// <summary>
        /// Fill the haul list still holds that no whole_plan block drove, summed over every block.
        /// Zero when no scope is set.
        /// </summary>
        internal static Double UnrecordedFillBcy =>
            Ambient.Value?.UnrecordedFillBcy ?? 0.0;

        /// <summary>
        /// Cut that guidance drove, summed over every whole_plan block, in bank cubic yards.
        /// Zero when no scope is set.
        /// </summary>
        internal static Double GuidedCutBcy =>
            Ambient.Value?.GuidedCutBcy ?? 0.0;

        /// <summary>
        /// Adds one whole_plan block's unrecorded cut, unrecorded fill, and driven cut.
        /// A run with no scope ignores the call.
        /// </summary>
        /// <param name="UnrecordedCut">Unrecorded cut in this block, in bank cubic yards.</param>
        /// <param name="UnrecordedFill">Unrecorded fill in this block, in bank cubic yards.</param>
        /// <param name="GuidedCut">Cut the block's runs drive, in bank cubic yards.</param>
        internal static void AddWholePlanVolumes
            (
            Double UnrecordedCut,
            Double UnrecordedFill,
            Double GuidedCut
            )
        {
            Snapshot? Current = Ambient.Value;
            if (Current == null)
            {
                return;
            }

            Current.UnrecordedCutBcy += UnrecordedCut;
            Current.UnrecordedFillBcy += UnrecordedFill;
            Current.GuidedCutBcy += GuidedCut;
        }

        /// <summary>
        /// Replaces the summed driven cut with the cut the published plans actually drive.
        /// Earlier whole_plan blocks are kept in the unrecorded totals and are not part of this figure.
        /// A run with no scope ignores the call.
        /// </summary>
        /// <param name="GuidedCut">Driven cut of the plans guidance will publish, in bank cubic yards.</param>
        internal static void SetGuidedCutBcy
            (
            Double GuidedCut
            )
        {
            Snapshot? Current = Ambient.Value;
            if (Current == null)
            {
                return;
            }

            Current.GuidedCutBcy = GuidedCut;
        }

        /// <summary>
        /// Road tolerance in metres. Zero when this run has no road cells marked.
        /// </summary>
        internal static Double RoadToleranceM =>
            Ambient.Value?.RoadToleranceM ?? 0.0;

        /// <summary>
        /// True when this cell is held to the road tolerance.
        /// False when the run has no roads, or the scope is not set.
        /// </summary>
        /// <param name="By">Row.</param>
        /// <param name="Bx">Column.</param>
        /// <returns>True when the road tolerance applies.</returns>
        internal static Boolean IsRoadCell
            (
            Int32 By,
            Int32 Bx
            )
        {
            Boolean[,] Mask = Ambient.Value?.RoadCell;
            if (Mask == null)
            {
                return false;
            }

            if ((By < 0) || (Bx < 0) || (By >= Mask.GetLength(0)) || (Bx >= Mask.GetLength(1)))
            {
                return false;
            }

            return Mask[By, Bx];
        }

        /// <summary>
        /// Holds the named cells to the road tolerance for the rest of this scope.
        /// Open field keeps the grade band. A run with no scope ignores the call.
        /// </summary>
        /// <param name="RoadCell">True where the road tolerance replaces the grade band.</param>
        /// <param name="ToleranceM">Road tolerance in metres.</param>
        internal static void UseRoadTolerance
            (
            Boolean[,] RoadCell,
            Double ToleranceM
            )
        {
            Snapshot Current = Ambient.Value;
            if (Current == null)
            {
                return;
            }

            Current.RoadCell = RoadCell;
            Current.RoadToleranceM = ToleranceM > 0.0 ? ToleranceM : 0.0;
        }

        /// <summary>
        /// Land-plane band in metres. Cells no farther than this from target can be
        /// finished instead of hauled. Twenty-five millimetres when no scope is set.
        /// </summary>
        internal static Double LandPlaneMaxMoveM
        {
            get
            {
                Double Metres = Ambient.Value?.LandPlaneMaxMoveM ?? 0.0;
                return Metres > 0.0 ? Metres : (DEFAULT_LAND_PLANE_MAX_MOVE_MM / 1000.0);
            }
        }

        /// <summary>Tractor and scraper length in metres. The default equipment length when no scope is set.</summary>
        internal static Double EquipmentLengthM
        {
            get
            {
                Double Metres = Ambient.Value?.EquipmentLengthM ?? 0.0;
                return Metres > 0.0 ? Metres : DefaultEquipmentLengthM;
            }
        }

        /// <summary>
        /// Blade width in metres. The default blade when the run did not set one.
        /// The growth-time cap uses it to split a piece the same way guidance does.
        /// </summary>
        internal static Double BladeWidthM
        {
            get
            {
                Double Metres = Ambient.Value?.BladeWidthM ?? 0.0;
                return Metres > 0.0
                    ? Metres
                    : Constants.DEFAULT_BLADE_WIDTH_MM / Constants.MILLIMETERS_PER_METER;
            }
        }

        /// <summary>Minimum turning radius in metres. Half the default turning diameter when no scope is set.</summary>
        internal static Double TurningRadiusM
        {
            get
            {
                Double Metres = Ambient.Value?.TurningRadiusM ?? 0.0;
                return Metres > 0.0 ? Metres : DefaultTurningRadiusM;
            }
        }

        /// <summary>Turning diameter in feet. 45 ft when no scope is set.</summary>
        internal static Double TurningDiameterFt =>
            TurningRadiusM / (Constants.HALF_SCALE * Constants.FEET_TO_METERS);

        /// <summary>Turning diameter in metres. The 45 ft circle when no scope is set.</summary>
        internal static Double TurningDiameterM =>
            TurningRadiusM / Constants.HALF_SCALE;

        /// <summary>Minimum blade-down run in metres. Zero when no scope is set, which keeps every run.</summary>
        internal static Double MinimumWorkLengthM =>
            Ambient.Value?.MinimumWorkLengthM ?? 0.0;

        /// <summary>Default land-plane band, in millimetres.</summary>
        internal const Double DEFAULT_LAND_PLANE_MAX_MOVE_MM = 25.0;

        /// <summary>Equipment length used when a scope did not name one.</summary>
        private static readonly Double DefaultEquipmentLengthM =
            Constants.DEFAULT_EQUIPMENT_LENGTH_FT * Constants.FEET_TO_METERS;

        /// <summary>Turning radius used when a scope did not name one.</summary>
        private static readonly Double DefaultTurningRadiusM =
            Constants.DEFAULT_TURNING_CIRCLE_FT * Constants.HALF_SCALE * Constants.FEET_TO_METERS;

        /// <summary>Cut speed used when a scope did not name one.</summary>
        private static readonly Double DefaultCutMps =
            Constants.DEFAULT_CUT_SPEED_MPH * Constants.MPH_TO_MPS;

        /// <summary>Turn speed used when a scope did not name one.</summary>
        private static readonly Double DefaultTurnMps =
            Constants.DEFAULT_TURN_SPEED_MPH * Constants.MPH_TO_MPS;

        /// <summary>Loaded speed used when a scope did not name one.</summary>
        private static readonly Double DefaultLoadedMps =
            Constants.DEFAULT_LOADED_TRAVEL_SPEED_MPH * Constants.MPH_TO_MPS;

        /// <summary>Return speed used when a scope did not name one.</summary>
        private static readonly Double DefaultReturnMps =
            Constants.DEFAULT_UNLOADED_TRAVEL_SPEED_MPH * Constants.MPH_TO_MPS;

        /// <summary>Fill speed used when a scope did not name one.</summary>
        private static readonly Double DefaultFillMps =
            Constants.DEFAULT_FILL_SPEED_MPH * Constants.MPH_TO_MPS;

        /// <summary>
        /// Turns a reach setting into metres. A non-positive reach is twice the turning diameter.
        /// </summary>
        /// <param name="MultiPassReachFt">Reach in feet. Zero selects the default.</param>
        /// <param name="TurningDiameterFt">Machine turning diameter in feet.</param>
        /// <returns>Reach in metres.</returns>
        internal static Double ReachMetres
            (
            Double MultiPassReachFt,
            Double TurningDiameterFt
            )
        {
            Double ReachFt = MultiPassReachFt;
            if (!(ReachFt > 0.0))
            {
                // Zero is the documented default, not a reach of nothing.
                Double Diameter = TurningDiameterFt > 0.0
                    ? TurningDiameterFt
                    : Constants.DEFAULT_TURNING_CIRCLE_FT;
                ReachFt = 2.0 * Diameter;
            }

            return ReachFt * Constants.FEET_TO_METERS;
        }

        /// <summary>
        /// Applies these rules until the returned scope is disposed.
        /// Nested calls restore the previous rules.
        /// </summary>
        /// <param name="Options">Production options for this run.</param>
        /// <returns>Scope that restores the previous rules.</returns>
        internal static IDisposable Push
            (
            HaulBuilderOptions Options
            )
        {
            Snapshot Previous = Ambient.Value;
            Double Swell = Options.SwellFactor > 0.0 ? Options.SwellFactor : 1.0;
            Ambient.Value = new Snapshot
            {
                BowlBcy = Options.ScraperCapacityLcy / Swell,
                MultiPassReachFt = Options.Optimization.MultiPassReachFt,
                BulkMaxDepthPerPassFt = Options.Optimization.BulkMaxDepthPerPassFt,
                CutSpeedMps = MetresPerSecond(
                    Options.CutSpeedMph,
                    Constants.DEFAULT_CUT_SPEED_MPH),
                TurnSpeedMps = MetresPerSecond(
                    Options.TurnSpeedMph,
                    Constants.DEFAULT_TURN_SPEED_MPH),
                LoadedSpeedMps = MetresPerSecond(
                    Options.LoadedTravelSpeedMph,
                    Constants.DEFAULT_LOADED_TRAVEL_SPEED_MPH),
                ReturnSpeedMps = MetresPerSecond(
                    Options.UnloadedTravelSpeedMph,
                    Constants.DEFAULT_UNLOADED_TRAVEL_SPEED_MPH),
                FillSpeedMps = MetresPerSecond(
                    Options.FillSpeedMph,
                    Constants.DEFAULT_FILL_SPEED_MPH),
                MaxFragmentsPerTrip = Options.Optimization.MaxFragmentsPerTrip,
                MaxCleanupSweeps = Options.Optimization.MaxCleanupSweeps < 0
                    ? DEFAULT_MAX_CLEANUP_SWEEPS
                    : Options.Optimization.MaxCleanupSweeps,
                GradeToleranceM = Options.GradeToleranceMm > 0.0
                    ? Options.GradeToleranceMm / 1000.0
                    : 0.0,
                FinishToleranceM = Options.ToleranceMm > 0.0
                    ? Options.ToleranceMm / 1000.0
                    : 0.0,
                PublishFloor = Options.MinTripLoadPct > 0.0 ? Options.MinTripLoadPct : 0.0,
                ResidueSweep = Options.ResidueSweep,
                MaxBladeUpTransitM = Options.MaxBladeUpTransitM > 0.0
                    ? Options.MaxBladeUpTransitM
                    : 0.0,
                MaxLoadedDetourRatio = Math.Max(0.0, Options.Optimization.MaxLoadedDetourRatio),
                FinishDragPass = Options.Optimization.FinishDragPass,
                StopHaulingBcyPerAcre = Math.Max(0.0, Options.Optimization.StopHaulingBcyPerAcre),
                EntryLineupM = LineupLengths.EntryMetres(Options),
                ExitStraightM = LineupLengths.ExitMetres(Options),
                LandPlaneMaxMoveM = HaulSettingConstants.LandPlaneMaxMoveMm / 1000.0,
                EquipmentLengthM = Options.EquipmentLengthFt > 0.0
                    ? Options.EquipmentLengthFt * Constants.FEET_TO_METERS
                    : DefaultEquipmentLengthM,
                TurningRadiusM = Options.MinimumTurningDiameterFt > 0.0
                    ? Options.MinimumTurningDiameterFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS
                    : DefaultTurningRadiusM,
                BladeWidthM = Options.BladeWidthMm > 0.0
                    ? Options.BladeWidthMm / Constants.MILLIMETERS_PER_METER
                    : Constants.DEFAULT_BLADE_WIDTH_MM / Constants.MILLIMETERS_PER_METER,
                MinimumWorkLengthM = Math.Max(0.0, Options.ResolveMinimumWorkLengthM()),
            };
            return new RuleScope(Previous);
        }

        /// <summary>Miles per hour to metres per second, with a positive fallback.</summary>
        /// <param name="MilesPerHour">Speed from the options. Non-positive is replaced.</param>
        /// <param name="FallbackMph">Speed used when the option is not positive.</param>
        /// <returns>Metres per second.</returns>
        private static Double MetresPerSecond
            (
            Double MilesPerHour,
            Double FallbackMph
            )
        {
            Double Mph = MilesPerHour > 0.0 ? MilesPerHour : FallbackMph;
            return Mph * Constants.MPH_TO_MPS;
        }

        /// <summary>Values one haul run reads.</summary>
        private sealed class Snapshot
        {
            /// <summary>Bowl capacity in bank cubic yards.</summary>
            public Double BowlBcy;

            /// <summary>Reach in feet. Zero means twice the turning diameter.</summary>
            public Double MultiPassReachFt;

            /// <summary>Bulk bite in feet. Zero keeps the grid cap.</summary>
            public Double BulkMaxDepthPerPassFt;

            /// <summary>Cut speed in metres per second.</summary>
            public Double CutSpeedMps;

            /// <summary>Turn speed in metres per second.</summary>
            public Double TurnSpeedMps;

            /// <summary>Loaded haul speed in metres per second.</summary>
            public Double LoadedSpeedMps;

            /// <summary>Empty return speed in metres per second.</summary>
            public Double ReturnSpeedMps;

            /// <summary>Fill speed in metres per second.</summary>
            public Double FillSpeedMps;

            /// <summary>Most fragments one packed trip may visit.</summary>
            public Int32 MaxFragmentsPerTrip;

            /// <summary>Leftover headings swept before the rest goes to finishing.</summary>
            public Int32 MaxCleanupSweeps;

            /// <summary>Land-plane band in metres.</summary>
            public Double LandPlaneMaxMoveM;

            /// <summary>Grade band in metres. Zero keeps the existing finish tolerance.</summary>
            public Double GradeToleranceM;

            /// <summary>Finish tolerance in metres. The residue line when the grade band is off.</summary>
            public Double FinishToleranceM;

            /// <summary>Publish floor as a fraction of the bowl. Zero leaves every haul published.</summary>
            public Double PublishFloor;

            /// <summary>True when leftover scraper-depth cells are packed after the floor.</summary>
            public Boolean ResidueSweep;

            /// <summary>Blade-up cap in metres. Zero does not limit a growing bowl.</summary>
            public Double MaxBladeUpTransitM;

            /// <summary>Loaded detour limit as a multiple of the straight distance. Zero is off.</summary>
            public Double MaxLoadedDetourRatio;

            /// <summary>True when the run ends with a drag coverage.</summary>
            public Boolean FinishDragPass;

            /// <summary>Stop rule in bank cubic yards per acre. Zero is off.</summary>
            public Double StopHaulingBcyPerAcre;

            /// <summary>Entry straight in metres. The equipment length when the option is unset.</summary>
            public Double EntryLineupM;

            /// <summary>Exit straight in metres. Zero draws no straight after the blade lifts.</summary>
            public Double ExitStraightM;

            /// <summary>Pieces the cap left for another haul.</summary>
            public Int32 PiecesDeclined;

            /// <summary>Unrecorded cut summed over every whole_plan block, in bank cubic yards.</summary>
            public Double UnrecordedCutBcy;

            /// <summary>Unrecorded fill summed over every whole_plan block, in bank cubic yards.</summary>
            public Double UnrecordedFillBcy;

            /// <summary>Cut the whole_plan blocks drove, in bank cubic yards.</summary>
            public Double GuidedCutBcy;

            /// <summary>Hauls the guidance repack left unpublished.</summary>
            public Int32 UnpublishedHauls;

            /// <summary>Load those hauls were carrying, in bank cubic yards.</summary>
            public Double UnpublishedBcy;

            /// <summary>Road tolerance in metres. Zero when no road cells are marked.</summary>
            public Double RoadToleranceM;

            /// <summary>True where the road tolerance replaces the grade band. Null when this run has no roads.</summary>
            public Boolean[,]? RoadCell;

            /// <summary>Tractor and scraper length in metres.</summary>
            public Double EquipmentLengthM;

            /// <summary>Minimum turning radius in metres.</summary>
            public Double TurningRadiusM;

            /// <summary>Blade width in metres.</summary>
            public Double BladeWidthM;

            /// <summary>Minimum blade-down run in metres. Zero keeps every run.</summary>
            public Double MinimumWorkLengthM;
        }

        /// <summary>Restores the previous small-load rules.</summary>
        private sealed class RuleScope : IDisposable
        {
            /// <summary>Rules to restore.</summary>
            private readonly Snapshot Previous;

            /// <summary>True after the first dispose.</summary>
            private Boolean Disposed;

            /// <summary>
            /// Initializes one restore scope.
            /// </summary>
            /// <param name="Previous">Rules that were active before this scope.</param>
            public RuleScope
                (
                Snapshot Previous
                )
            {
                this.Previous = Previous;
            }

            /// <summary>Restores the prior small-load rules.</summary>
            public void Dispose
                (
                )
            {
                if (Disposed)
                {
                    return;
                }

                Ambient.Value = Previous;
                Disposed = true;
            }
        }
    }
}

using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Decides whether one more detached cut piece may join a bowl that is still being grown.
    /// The priced hop is the exit straight, connector, and lineup the lifecycle will drive.
    /// There is no second estimate. A cap of zero accepts every piece. This type never
    /// rewrites a haul after it has been built.
    /// </summary>
    internal static class BladeUpCap
    {
        /// <summary>A heading shorter than this is treated as unknown.</summary>
        private const Double HEADING_EPSILON = 1e-9;

        /// <summary>
        /// True when this one hop can be driven without passing the cap.
        /// Earlier hops on the same haul do not add up: the tractor is limited between
        /// one cut piece and the next, not on the sum of every hop.
        /// A cap of zero, or a run with no scope, accepts the piece and does not count a decline.
        /// </summary>
        /// <param name="UsedM">
        /// Blade-up already accepted on this haul, in metres. Kept so callers can pass the
        /// running total. The decision does not add it, because the cap is one hop.
        /// </param>
        /// <param name="GapM">Driven blade-up to reach the piece being considered, in metres.</param>
        /// <param name="CountDecline">
        /// True when a refusal is a piece left off a haul. A volume probe passes false so it does not count.
        /// </param>
        /// <returns>True when the piece may be added.</returns>
        internal static Boolean Allows
            (
            Double UsedM,
            Double GapM,
            Boolean CountDecline = true
            )
        {
            Double CapM = SmallLoadRules.MaxBladeUpTransitM;
            // Off is unlimited. The caller adds the piece exactly as it does today.
            if (!(CapM > 0.0))
            {
                return true;
            }

            // One hop. Earlier hops stay on the haul; they do not consume this piece's allowance.
            Double HopM = GapM > 0.0 ? GapM : 0.0;
            if (HopM <= (CapM + 1e-6))
            {
                return true;
            }

            // The piece stays on the grid for another haul. The haul already grown is not split.
            if (CountDecline)
            {
                SmallLoadRules.AddDeclinedPiece();
            }

            return false;
        }

        /// <summary>
        /// Driven blade-up from the end of one cut piece to the start of the next.
        /// The exit straight, the forward connector, and the entry straight are included.
        /// That is the path the lifecycle drives with the blade up.
        /// </summary>
        /// <param name="Grid">Field grid. Cell centres are the piece ends.</param>
        /// <param name="FromCells">The piece already on the haul, in drive order.</param>
        /// <param name="ToCells">The piece being considered, in drive order.</param>
        /// <returns>Metres. Zero when either piece has no cells.</returns>
        internal static Double DrivenBetweenCells
            (
            Grid Grid,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> FromCells,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> ToCells
            )
        {
            if ((Grid == null) || (FromCells == null) || (ToCells == null)
                || (FromCells.Count == 0) || (ToCells.Count == 0))
            {
                return 0.0;
            }

            (Double X, Double Y) From = Grid.CellCenterXy(
                FromCells[FromCells.Count - 1].Cell.Bx,
                FromCells[FromCells.Count - 1].Cell.By);
            (Double X, Double Y) To = Grid.CellCenterXy(
                ToCells[0].Cell.Bx,
                ToCells[0].Cell.By);
            // The lifecycle splits each piece into runs, then joins the last run of this
            // piece to the first run of the next. Price that join, not a chord between the cells.
            Double BladeM = SmallLoadRules.BladeWidthM;
            Double CircleFt = SmallLoadRules.TurningRadiusM
                / (Constants.HALF_SCALE * Constants.FEET_TO_METERS);
            CoveragePlanner.PlanResult FromPlan = CoveragePlanner.PlanRibbon(
                CopyCells(FromCells),
                Grid,
                BladeM,
                CircleFt);
            CoveragePlanner.PlanResult ToPlan = CoveragePlanner.PlanRibbon(
                CopyCells(ToCells),
                Grid,
                BladeM,
                CircleFt);
            if ((FromPlan.Runs.Count == 0) || (ToPlan.Runs.Count == 0))
            {
                return 0.0;
            }

            Double SpacingM = Math.Min(Constants.HALF_SCALE, Grid.GridSizeM);
            Double LineupM = SmallLoadRules.EquipmentLengthM;
            RunSequencer.SequencedRun Previous = GuidancePlanner.PrepareCutRun(
                FromPlan.Runs[FromPlan.Runs.Count - 1],
                SpacingM,
                Grid,
                LineupM);
            RunSequencer.SequencedRun Next = GuidancePlanner.PrepareCutRun(
                ToPlan.Runs[0],
                SpacingM,
                Grid,
                LineupM);
            return LifecyclePlanner.MeasureCutHop(
                Previous,
                Next,
                null,
                SmallLoadRules.TurningRadiusM,
                SpacingM,
                Grid).Metres;
        }

        /// <summary>Copies cells so the ribbon planner can own the list.</summary>
        /// <param name="Cells">Cells in drive order.</param>
        /// <returns>A new list with the same entries.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> CopyCells
            (
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            return new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(Cells);
        }

        /// <summary>
        /// Driven blade-up between two work ends, including the lineup the active mode will draw.
        /// The poses are turned into the same prepared runs the lifecycle builds, then measured
        /// with <see cref="LifecyclePlanner.MeasureCutHop"/>.
        /// </summary>
        /// <param name="Grid">Field the connector is planned on.</param>
        /// <param name="FromX">Easting where the previous cut ends.</param>
        /// <param name="FromY">Northing where the previous cut ends.</param>
        /// <param name="FromEast">East component of the heading the previous cut was driving.</param>
        /// <param name="FromNorth">North component of that heading.</param>
        /// <param name="ToX">Easting where the next cut starts.</param>
        /// <param name="ToY">Northing where the next cut starts.</param>
        /// <param name="ToEast">East component of the heading the next cut will drive.</param>
        /// <param name="ToNorth">North component of that heading.</param>
        /// <returns>Metres along the exit, the connector, and the entry.</returns>
        internal static Double DrivenMetres
            (
            Grid Grid,
            Double FromX,
            Double FromY,
            Double FromEast,
            Double FromNorth,
            Double ToX,
            Double ToY,
            Double ToEast,
            Double ToNorth
            )
        {
            if (Grid == null)
            {
                return 0.0;
            }

            (Double East, Double North) FromHeading = Unit(FromEast, FromNorth, ToX - FromX, ToY - FromY);
            (Double East, Double North) ToHeading = Unit(ToEast, ToNorth, ToX - FromX, ToY - FromY);
            Double SpacingM = Math.Min(Constants.HALF_SCALE, Grid.GridSizeM);
            Double LineupM = SmallLoadRules.EquipmentLengthM;
            // A short step gives the run a heading. The work end stays on the pose that was priced.
            CoveragePlanner.Run FromRun = StraightRun(
                FromX - FromHeading.East,
                FromY - FromHeading.North,
                FromX,
                FromY,
                Compass(FromHeading.East, FromHeading.North));
            CoveragePlanner.Run ToRun = StraightRun(
                ToX,
                ToY,
                ToX + ToHeading.East,
                ToY + ToHeading.North,
                Compass(ToHeading.East, ToHeading.North));
            return LifecyclePlanner.MeasureCutHop(
                GuidancePlanner.PrepareCutRun(FromRun, SpacingM, Grid, LineupM),
                GuidancePlanner.PrepareCutRun(ToRun, SpacingM, Grid, LineupM),
                null,
                SmallLoadRules.TurningRadiusM,
                SpacingM,
                Grid).Metres;
        }

        /// <summary>One straight step used only to price a hop. It carries no cells.</summary>
        /// <param name="StartX">Step start easting.</param>
        /// <param name="StartY">Step start northing.</param>
        /// <param name="EndX">Step end easting.</param>
        /// <param name="EndY">Step end northing.</param>
        /// <param name="HeadingDeg">Compass heading, 0 north.</param>
        /// <returns>A run whose centerline is that step.</returns>
        private static CoveragePlanner.Run StraightRun
            (
            Double StartX,
            Double StartY,
            Double EndX,
            Double EndY,
            Double HeadingDeg
            )
        {
            return new CoveragePlanner.Run(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                (StartX, StartY),
                (EndX, EndY),
                HeadingDeg,
                0.0);
        }

        /// <summary>Compass heading, 0 north, clockwise.</summary>
        /// <param name="East">East component.</param>
        /// <param name="North">North component.</param>
        /// <returns>Degrees in 0..360.</returns>
        private static Double Compass
            (
            Double East,
            Double North
            )
        {
            if (((East * East) + (North * North)) < HEADING_EPSILON)
            {
                return 0.0;
            }

            Double Degrees = Math.Atan2(East, North) * Constants.DEGREES_PER_HALF_TURN / Math.PI;
            if (Degrees < 0.0)
            {
                Degrees += Constants.DEGREES_PER_TURN;
            }

            return Degrees;
        }

        /// <summary>
        /// Unit vector. A zero vector is replaced by the fallback, then by east.
        /// </summary>
        /// <param name="East">East component.</param>
        /// <param name="North">North component.</param>
        /// <param name="FallbackEast">East component used when the first vector is zero.</param>
        /// <param name="FallbackNorth">North component used when the first vector is zero.</param>
        /// <returns>A unit vector.</returns>
        private static (Double East, Double North) Unit
            (
            Double East,
            Double North,
            Double FallbackEast,
            Double FallbackNorth
            )
        {
            Double Length = Math.Sqrt((East * East) + (North * North));
            if (Length < HEADING_EPSILON)
            {
                East = FallbackEast;
                North = FallbackNorth;
                Length = Math.Sqrt((East * East) + (North * North));
            }

            if (Length < HEADING_EPSILON)
            {
                return (1.0, 0.0);
            }

            return (East / Length, North / Length);
        }
    }
}

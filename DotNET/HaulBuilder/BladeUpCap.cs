using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Decides whether one more detached cut piece may join a bowl that is still being grown.
    /// The cap is the driven blade-up between that piece and the previous one, including the
    /// turn and the lineups. A cap of zero accepts every piece. This type never rewrites a
    /// haul after it has been built.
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
            (Double East, Double North) FromHeading = CellHeading(Grid, FromCells, To.X - From.X, To.Y - From.Y);
            (Double East, Double North) ToHeading = CellHeading(Grid, ToCells, To.X - From.X, To.Y - From.Y);
            return DrivenMetres(
                From.X,
                From.Y,
                FromHeading.East,
                FromHeading.North,
                To.X,
                To.Y,
                ToHeading.East,
                ToHeading.North);
        }

        /// <summary>
        /// Driven blade-up between two poses, including the lineup the active mode will draw.
        /// Join1m adds a 1 m entry and no exit. Current adds an equipment-length straight on both ends.
        /// The connector is the shortest forward path at the tractor's turning radius.
        /// </summary>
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
            // The lineups are what the sequencer will attach. A short cell gap still drives them.
            Double ExitM = SmallLoadRules.Join1mLineup ? 0.0 : SmallLoadRules.EquipmentLengthM;
            Double EntryM = SmallLoadRules.Join1mLineup
                ? SmallLoadRules.JOIN_LINEUP_M
                : SmallLoadRules.EquipmentLengthM;
            (Double East, Double North) FromHeading = Unit(FromEast, FromNorth, ToX - FromX, ToY - FromY);
            (Double East, Double North) ToHeading = Unit(ToEast, ToNorth, ToX - FromX, ToY - FromY);
            Double FromRad = Math.Atan2(FromHeading.North, FromHeading.East);
            Double ToRad = Math.Atan2(ToHeading.North, ToHeading.East);
            DubinsConnector.Pose Start = new DubinsConnector.Pose(
                FromX + (FromHeading.East * ExitM),
                FromY + (FromHeading.North * ExitM),
                FromRad);
            DubinsConnector.Pose End = new DubinsConnector.Pose(
                ToX - (ToHeading.East * EntryM),
                ToY - (ToHeading.North * EntryM),
                ToRad);
            DubinsConnector.Path Connector = DubinsConnector.Connect(
                Start,
                End,
                SmallLoadRules.TurningRadiusM,
                null);
            return ExitM + Connector.LengthM + EntryM;
        }

        /// <summary>
        /// Direction a piece is driven, from its first cell to its last.
        /// A one-cell piece uses the fallback, which is the hop being priced.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Cells">Cells in drive order.</param>
        /// <param name="FallbackEast">East component used when the piece has no length.</param>
        /// <param name="FallbackNorth">North component used when the piece has no length.</param>
        /// <returns>A unit heading.</returns>
        private static (Double East, Double North) CellHeading
            (
            Grid Grid,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double FallbackEast,
            Double FallbackNorth
            )
        {
            if (Cells.Count >= 2)
            {
                (Double X, Double Y) Start = Grid.CellCenterXy(Cells[0].Cell.Bx, Cells[0].Cell.By);
                (Double X, Double Y) End = Grid.CellCenterXy(
                    Cells[Cells.Count - 1].Cell.Bx,
                    Cells[Cells.Count - 1].Cell.By);
                (Double East, Double North) Along = Unit(End.X - Start.X, End.Y - Start.Y, FallbackEast, FallbackNorth);
                return Along;
            }

            return Unit(FallbackEast, FallbackNorth, 1.0, 0.0);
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

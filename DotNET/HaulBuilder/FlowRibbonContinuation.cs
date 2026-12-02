using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Boundary turns and same-strip re-cuts for the flow ribbon.
    /// Active only while <see cref="SmallLoadRules"/> is in scope.
    /// </summary>
    static public partial class FlowRibbonSearch
    {
        /// <summary>
        /// True when the ribbon is still short of a carry load.
        /// Without the small-load scope, short means more than a twentieth of a yard under the bowl.
        /// </summary>
        /// <param name="VolumeBcy">Volume already on the ribbon.</param>
        /// <param name="BowlBcy">Bowl capacity.</param>
        /// <returns>True when the search should keep filling this load.</returns>
        private static Boolean BowlIsShort
            (
            Double VolumeBcy,
            Double BowlBcy
            )
        {
            if (!SmallLoadRules.IsActive)
            {
                return VolumeBcy < (BowlBcy - 0.05);
            }

            return VolumeBcy
                < ((SmallLoadRules.CARRY_LOAD_FRACTION * BowlBcy) - VOLUME_TOLERANCE_BCY);
        }

        /// <summary>
        /// True when this ribbon still has room under the carry line.
        /// The amount already in the bowl is the capacity minus what this walk has not yet taken.
        /// </summary>
        /// <param name="LeftBcy">Capacity this walk has not taken.</param>
        /// <param name="QuotaBcy">Capacity this walk started with.</param>
        /// <returns>True when a boundary turn should be tried.</returns>
        private static Boolean BowlNeedsAnotherLane
            (
            Double LeftBcy,
            Double QuotaBcy
            )
        {
            if (!SmallLoadRules.IsActive)
            {
                return false;
            }

            Double Bowl = SmallLoadRules.BowlBcy;
            if (Bowl <= VOLUME_TOLERANCE_BCY)
            {
                return false;
            }

            Double Filled = (Bowl - QuotaBcy) + (QuotaBcy - LeftBcy);
            return Filled < ((SmallLoadRules.CARRY_LOAD_FRACTION * Bowl) - VOLUME_TOLERANCE_BCY);
        }

        /// <summary>
        /// Depth one pass may take. Deep cells use the bulk cap when that option is on.
        /// </summary>
        /// <param name="Have">Depth still in the cell.</param>
        /// <param name="MaxDepthM">Grid cap in metres.</param>
        /// <returns>The cap for this cell, in metres.</returns>
        private static Double PassDepthCap
            (
            Double Have,
            Double MaxDepthM
            )
        {
            Double BulkFt = SmallLoadRules.BulkMaxDepthPerPassFt;
            if (SmallLoadRules.IsActive
                && (BulkFt > 0.0)
                && (Have > (SmallLoadRules.DEEP_CUT_FT * Constants.FEET_TO_METERS)))
            {
                return Math.Max(MaxDepthM, BulkFt * Constants.FEET_TO_METERS);
            }

            return MaxDepthM;
        }

        /// <summary>
        /// Takes another layer from a cell already on this ribbon.
        /// The first layer is what <see cref="TakeAt"/> refused to repeat.
        /// </summary>
        /// <param name="Bx">Column.</param>
        /// <param name="By">Row.</param>
        /// <param name="Remaining">Depth still available. Reduced by the layer taken.</param>
        /// <param name="BcyPerDepthM">Bank cubic yards per metre of depth.</param>
        /// <param name="MaxDepthM">Grid cap in metres.</param>
        /// <param name="LeftBcy">Volume still allowed on this ribbon.</param>
        /// <param name="Output">Drive-order list. The new layer is appended.</param>
        /// <param name="Obstacles">Exclusion obstacles.</param>
        /// <param name="Grid">Field grid.</param>
        private static void TakeAgain
            (
            Int32 Bx,
            Int32 By,
            Double[,] Remaining,
            Double BcyPerDepthM,
            Double MaxDepthM,
            ref Double LeftBcy,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Output,
            ObstacleField Obstacles,
            Grid Grid
            )
        {
            if ((Bx < 0) || (By < 0) || (Bx >= Grid.Width) || (By >= Grid.Height))
            {
                return;
            }

            if (!Grid.Valid[By, Bx])
            {
                return;
            }

            if (InsideObstacle(Grid, Obstacles, Bx, By))
            {
                return;
            }

            Double Have = Remaining[By, Bx];
            if (Have <= DEPTH_TOLERANCE_M)
            {
                return;
            }

            if (GradeWork.Reject(By, Bx, Have))
            {
                return;
            }

            Double DepthM = Math.Min(Have, PassDepthCap(Have, MaxDepthM));
            Double Bcy = DepthM * BcyPerDepthM;
            if (Bcy > LeftBcy)
            {
                DepthM = LeftBcy / BcyPerDepthM;
                Bcy = LeftBcy;
            }

            if (DepthM <= DEPTH_TOLERANCE_M)
            {
                return;
            }

            Remaining[By, Bx] = Have - DepthM;
            GradeWork.DropFinished(Remaining, By, Bx);
            LeftBcy -= Bcy;
            Output.Add(((Bx, By), DepthM));
        }

        /// <summary>
        /// Turns onto the next lane of cut when the trace has left the field
        /// and the bowl is still under a carry load.
        /// </summary>
        /// <param name="X">Current column, in cell coordinates. Moved to the new lane.</param>
        /// <param name="Y">Current row, in cell coordinates. Moved to the new lane.</param>
        /// <param name="HeadingX">Unit east heading. Reversed onto the new lane.</param>
        /// <param name="HeadingY">Unit north heading. Reversed onto the new lane.</param>
        /// <param name="OriginX">Column the return check measures from. Reset to the new lane.</param>
        /// <param name="OriginY">Row the return check measures from. Reset to the new lane.</param>
        /// <param name="Misses">Empty steps. Cleared after a successful turn.</param>
        /// <param name="ReverseSteps">Steps back toward the origin. Cleared after a successful turn.</param>
        /// <param name="LaneChanges">Turns already made on this ribbon.</param>
        /// <param name="LeftBcy">Capacity this walk has not taken.</param>
        /// <param name="QuotaBcy">Capacity this walk started with.</param>
        /// <param name="Remaining">Cut depth still available.</param>
        /// <param name="Taken">Cells already on this ribbon.</param>
        /// <param name="BladeWidthM">Blade width in metres.</param>
        /// <param name="MinimumRadiusM">Tightest blade-down radius, in metres.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Obstacles">Exclusion obstacles.</param>
        /// <param name="BladeUpM">Blade-up already accepted on this bowl, in metres. Increased when the lane is taken and the cap is on.</param>
        /// <param name="CountDecline">True when a refusal is counted. A volume probe passes false.</param>
        /// <param name="LandBx">Column of the cell the turn lands on.</param>
        /// <param name="LandBy">Row of the cell the turn lands on.</param>
        /// <returns>True when the walk should continue on the next lane.</returns>
        private static Boolean TryTurnOntoNextLane
            (
            ref Double X,
            ref Double Y,
            ref Double HeadingX,
            ref Double HeadingY,
            ref Double OriginX,
            ref Double OriginY,
            ref Int32 Misses,
            ref Int32 ReverseSteps,
            ref Int32 LaneChanges,
            Double LeftBcy,
            Double QuotaBcy,
            Double[,] Remaining,
            HashSet<(Int32 Bx, Int32 By)> Taken,
            Double BladeWidthM,
            Double MinimumRadiusM,
            Grid Grid,
            ObstacleField Obstacles,
            ref Double BladeUpM,
            Boolean CountDecline,
            out Int32 LandBx,
            out Int32 LandBy
            )
        {
            LandBx = 0;
            LandBy = 0;
            if (!BowlNeedsAnotherLane(LeftBcy, QuotaBcy))
            {
                return false;
            }

            if (LaneChanges >= SmallLoadRules.MAX_LANE_CHANGES)
            {
                return false;
            }

            Double Length = Math.Sqrt((HeadingX * HeadingX) + (HeadingY * HeadingY));
            if (Length <= Constants.STRICT_NUMERIC_COMPARISON_TOLERANCE)
            {
                return false;
            }

            Double Hx = HeadingX / Length;
            Double Hy = HeadingY / Length;
            Double Px = -Hy;
            Double Py = Hx;
            Double BladeCells = 1.0;
            if (Grid.GridSizeM > Constants.STRICT_NUMERIC_COMPARISON_TOLERANCE)
            {
                BladeCells = Math.Max(1.0, BladeWidthM / Grid.GridSizeM);
            }

            Double RadiusCells = 1.0;
            if (Grid.GridSizeM > Constants.STRICT_NUMERIC_COMPARISON_TOLERANCE)
            {
                RadiusCells = Math.Max(MinimumRadiusM / Grid.GridSizeM, 0.5);
            }

            Boolean Found = false;
            Double BestDist = Double.MaxValue;
            for (Int32 SideIndex = 0; SideIndex < 2; SideIndex += 1)
            {
                Double Side = SideIndex == 0 ? 1.0 : -1.0;
                (Int32 Bx, Int32 By, Double Dist)? Landing = FindLaneLanding(
                    X,
                    Y,
                    Hx,
                    Hy,
                    Px,
                    Py,
                    Side,
                    BladeCells,
                    Remaining,
                    Taken,
                    Grid,
                    Obstacles);
                if (!Landing.HasValue)
                {
                    continue;
                }

                // Leaving the field is the headland bulb. Inside the field, the arc has to fit.
                if (!TurnIsAllowed(X, Y, Side, Px, Py, RadiusCells, Grid, Obstacles))
                {
                    continue;
                }

                if (Landing.Value.Dist < BestDist)
                {
                    BestDist = Landing.Value.Dist;
                    LandBx = Landing.Value.Bx;
                    LandBy = Landing.Value.By;
                    Found = true;
                }
            }

            if (!Found)
            {
                return false;
            }

            // The cap is the path the tractor drives onto the next lane, lineups included.
            // A straight cell hop is shorter than that path. Zero skips this and the turn is unchanged.
            if (SmallLoadRules.MaxBladeUpTransitM > 0.0)
            {
                Double FromX = Grid.MinX + (X * Grid.GridSizeM);
                Double FromY = Grid.MinY + (Y * Grid.GridSizeM);
                (Double X, Double Y) Landing = Grid.CellCenterXy(LandBx, LandBy);
                Double GapM = BladeUpCap.DrivenMetres(
                    Grid,
                    FromX,
                    FromY,
                    Hx,
                    Hy,
                    Landing.X,
                    Landing.Y,
                    -Hx,
                    -Hy);
                if (!BladeUpCap.Allows(BladeUpM, GapM, CountDecline))
                {
                    return false;
                }

                BladeUpM += GapM;
            }

            // The new lane is driven back the way we came, so the return check
            // must start here or the reverse heading ends the ribbon at once.
            LaneChanges += 1;
            X = LandBx + 0.5;
            Y = LandBy + 0.5;
            HeadingX = -Hx;
            HeadingY = -Hy;
            OriginX = X;
            OriginY = Y;
            Misses = 0;
            ReverseSteps = 0;
            return true;
        }

        /// <summary>
        /// Nearest untaken cut on one side of the heading, about one blade away.
        /// </summary>
        /// <param name="X">Current column.</param>
        /// <param name="Y">Current row.</param>
        /// <param name="Hx">Unit east heading.</param>
        /// <param name="Hy">Unit north heading.</param>
        /// <param name="Px">Unit east perpendicular.</param>
        /// <param name="Py">Unit north perpendicular.</param>
        /// <param name="Side">+1 or -1 along the perpendicular.</param>
        /// <param name="BladeCells">Blade width in cells.</param>
        /// <param name="Remaining">Cut depth still available.</param>
        /// <param name="Taken">Cells already on this ribbon.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Obstacles">Exclusion obstacles.</param>
        /// <returns>The landing cell and its distance, or null when that side has no cut.</returns>
        private static (Int32 Bx, Int32 By, Double Dist)? FindLaneLanding
            (
            Double X,
            Double Y,
            Double Hx,
            Double Hy,
            Double Px,
            Double Py,
            Double Side,
            Double BladeCells,
            Double[,] Remaining,
            HashSet<(Int32 Bx, Int32 By)> Taken,
            Grid Grid,
            ObstacleField Obstacles
            )
        {
            Double AimX = X + (Side * Px * BladeCells);
            Double AimY = Y + (Side * Py * BladeCells);
            Int32 Window = Math.Max(2, (Int32)Math.Ceiling(BladeCells) + 1);
            if (Window > 6)
            {
                Window = 6;
            }

            Int32 Ax = (Int32)Math.Floor(AimX);
            Int32 Ay = (Int32)Math.Floor(AimY);
            Boolean Found = false;
            Int32 BestBx = 0;
            Int32 BestBy = 0;
            Double BestD = Double.MaxValue;
            for (Int32 Dy = -Window; Dy <= Window; Dy += 1)
            {
                for (Int32 Dx = -Window; Dx <= Window; Dx += 1)
                {
                    Int32 Bx = Ax + Dx;
                    Int32 By = Ay + Dy;
                    if ((Bx < 0) || (By < 0) || (Bx >= Grid.Width) || (By >= Grid.Height))
                    {
                        continue;
                    }

                    if (!Grid.Valid[By, Bx])
                    {
                        continue;
                    }

                    if (Taken.Contains((Bx, By)))
                    {
                        continue;
                    }

                    if (Remaining[By, Bx] <= DEPTH_TOLERANCE_M)
                    {
                        continue;
                    }

                    if (GradeWork.Reject(By, Bx, Remaining[By, Bx]))
                    {
                        continue;
                    }

                    if (InsideObstacle(Grid, Obstacles, Bx, By))
                    {
                        continue;
                    }

                    Double Vx = (Bx + 0.5) - X;
                    Double Vy = (By + 0.5) - Y;
                    Double Across = (Vx * Px) + (Vy * Py);
                    // The other side of the heading is the other lane.
                    if ((Side * Across) < 0.45)
                    {
                        continue;
                    }

                    Double Along = (Vx * Hx) + (Vy * Hy);
                    // Ahead of the boundary is off the field. A long way back is the lane we just cut.
                    if ((Along > 1.25) || (Along < (-BladeCells - 1.0)))
                    {
                        continue;
                    }

                    Double Dist = (Vx * Vx) + (Vy * Vy);
                    if (Dist < BestD)
                    {
                        BestD = Dist;
                        BestBx = Bx;
                        BestBy = By;
                        Found = true;
                    }
                }
            }

            if (!Found)
            {
                return null;
            }

            return (BestBx, BestBy, Math.Sqrt(BestD));
        }

        /// <summary>
        /// True when this turn may be driven. Leaving the field allows the bulb.
        /// Staying inside requires the turning arc to stay on valid ground.
        /// </summary>
        /// <param name="X">Current column.</param>
        /// <param name="Y">Current row.</param>
        /// <param name="Side">+1 or -1 along the perpendicular.</param>
        /// <param name="Px">Unit east perpendicular.</param>
        /// <param name="Py">Unit north perpendicular.</param>
        /// <param name="RadiusCells">Turning radius in cells.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Obstacles">Exclusion obstacles.</param>
        /// <returns>True when the turn is allowed.</returns>
        private static Boolean TurnIsAllowed
            (
            Double X,
            Double Y,
            Double Side,
            Double Px,
            Double Py,
            Double RadiusCells,
            Grid Grid,
            ObstacleField Obstacles
            )
        {
            if (GuidanceOptions.LeaveFieldAllowed)
            {
                return true;
            }

            Double CenterX = X + (Side * Px * RadiusCells);
            Double CenterY = Y + (Side * Py * RadiusCells);
            Double OffsetX = X - CenterX;
            Double OffsetY = Y - CenterY;
            for (Int32 Sample = 1; Sample <= 8; Sample += 1)
            {
                Double Theta = Math.PI * (Sample / 8.0);
                Double Cos = Math.Cos(Theta);
                Double Sin = Math.Sin(Theta);
                Double RotX = (OffsetX * Cos) - (Side * OffsetY * Sin);
                Double RotY = (Side * OffsetX * Sin) + (OffsetY * Cos);
                if (!PointOnField(CenterX + RotX, CenterY + RotY, Grid, Obstacles))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// True when a sample of the turning arc is on the field and clear of obstacles.
        /// </summary>
        /// <param name="X">Column coordinate.</param>
        /// <param name="Y">Row coordinate.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Obstacles">Exclusion obstacles.</param>
        /// <returns>True when the point may be driven.</returns>
        private static Boolean PointOnField
            (
            Double X,
            Double Y,
            Grid Grid,
            ObstacleField Obstacles
            )
        {
            Int32 Bx = (Int32)Math.Floor(X);
            Int32 By = (Int32)Math.Floor(Y);
            if ((Bx < 0) || (By < 0) || (Bx >= Grid.Width) || (By >= Grid.Height))
            {
                return false;
            }

            if (!Grid.Valid[By, Bx])
            {
                return false;
            }

            return !InsideObstacle(Grid, Obstacles, Bx, By);
        }

        /// <summary>
        /// Adds another lift on this strip when that beats sending the dirt on a later trip.
        /// </summary>
        /// <param name="Away">Cells already on the ribbon. New layers are appended.</param>
        /// <param name="Remaining">Depth still available.</param>
        /// <param name="LeftBcy">Capacity this walk has not taken.</param>
        /// <param name="BcyPerDepthM">Bank cubic yards per metre of depth.</param>
        /// <param name="QuotaBcy">Capacity this walk started with.</param>
        /// <param name="MaxDepthM">Grid cap in metres.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Obstacles">Exclusion obstacles.</param>
        /// <param name="Fill">Fill the later trip would haul to, in cell coordinates.</param>
        /// <param name="EndX">Column where this strip ends.</param>
        /// <param name="EndY">Row where this strip ends.</param>
        /// <param name="MinimumRadiusM">Tightest blade-down radius, in metres.</param>
        private static void MaybeRecut
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Away,
            Double[,] Remaining,
            ref Double LeftBcy,
            Double BcyPerDepthM,
            Double QuotaBcy,
            Double MaxDepthM,
            Grid Grid,
            ObstacleField Obstacles,
            (Double X, Double Y) Fill,
            Double EndX,
            Double EndY,
            Double MinimumRadiusM
            )
        {
            if (!SmallLoadRules.IsActive || (Away.Count == 0))
            {
                return;
            }

            Double Bowl = SmallLoadRules.BowlBcy;
            if (Bowl <= VOLUME_TOLERANCE_BCY)
            {
                return;
            }

            List<(Int32 Bx, Int32 By)> Cells = new List<(Int32 Bx, Int32 By)>();
            HashSet<(Int32 Bx, Int32 By)> Seen = new HashSet<(Int32 Bx, Int32 By)>();
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Away)
            {
                if (Seen.Add(Entry.Cell))
                {
                    Cells.Add(Entry.Cell);
                }
            }

            for (Int32 Lift = 0; Lift < SmallLoadRules.MAX_RECUT_LIFTS; Lift += 1)
            {
                Double RibbonBcy = 0.0;
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Away)
                {
                    RibbonBcy += Entry.DepthM * BcyPerDepthM;
                }

                Double Already = (Bowl - QuotaBcy) + RibbonBcy;
                if (Already >= ((SmallLoadRules.CARRY_LOAD_FRACTION * Bowl) - VOLUME_TOLERANCE_BCY))
                {
                    return;
                }

                if (!StripStillDeep(Cells, Remaining))
                {
                    return;
                }

                // A later trip pays the haul and the empty return. The loop pays a U-turn.
                if (!RecutIsFaster(Cells.Count, EndX, EndY, Fill, Grid, MinimumRadiusM))
                {
                    return;
                }

                Double Room = QuotaBcy - RibbonBcy;
                if (Room <= VOLUME_TOLERANCE_BCY)
                {
                    return;
                }

                Int32 Before = Away.Count;
                foreach ((Int32 Bx, Int32 By) Cell in Cells)
                {
                    TakeAgain(
                        Cell.Bx,
                        Cell.By,
                        Remaining,
                        BcyPerDepthM,
                        MaxDepthM,
                        ref Room,
                        Away,
                        Obstacles,
                        Grid);
                }

                Double Taken = (QuotaBcy - RibbonBcy) - Room;
                if (Taken > 0.0)
                {
                    LeftBcy = Math.Max(0.0, LeftBcy - Taken);
                }

                if (Away.Count == Before)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// Counts a second lift the way <see cref="MaybeRecut"/> would take it, without writing the ledger.
        /// </summary>
        /// <param name="Kept">Cells that stay on the strip.</param>
        /// <param name="Counted">Probe counts. New layers are appended.</param>
        /// <param name="Remaining">Depth still available. Not modified.</param>
        /// <param name="BcyPerDepthM">Bank cubic yards per metre of depth.</param>
        /// <param name="QuotaBcy">Capacity this walk started with.</param>
        /// <param name="KeptBcy">Volume already counted on the kept cells.</param>
        /// <param name="MaxDepthM">Grid cap in metres.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Obstacles">Exclusion obstacles.</param>
        /// <param name="Fill">Fill the later trip would haul to, in cell coordinates.</param>
        /// <param name="EndX">Column where this strip ends.</param>
        /// <param name="EndY">Row where this strip ends.</param>
        /// <param name="MinimumRadiusM">Tightest blade-down radius, in metres.</param>
        /// <returns>Extra bank cubic yards the second lift would add.</returns>
        private static Double ProbeRecut
            (
            HashSet<(Int32 Bx, Int32 By)> Kept,
            List<((Int32 Bx, Int32 By) Cell, Double Bcy)> Counted,
            Double[,] Remaining,
            Double BcyPerDepthM,
            Double QuotaBcy,
            Double KeptBcy,
            Double MaxDepthM,
            Grid Grid,
            ObstacleField Obstacles,
            (Double X, Double Y) Fill,
            Double EndX,
            Double EndY,
            Double MinimumRadiusM
            )
        {
            if (!SmallLoadRules.IsActive || (Kept.Count == 0) || (BcyPerDepthM <= VOLUME_TOLERANCE_BCY))
            {
                return 0.0;
            }

            Double Bowl = SmallLoadRules.BowlBcy;
            if (Bowl <= VOLUME_TOLERANCE_BCY)
            {
                return 0.0;
            }

            Dictionary<(Int32 Bx, Int32 By), Double> CountedDepth =
                new Dictionary<(Int32 Bx, Int32 By), Double>();
            foreach (((Int32 Bx, Int32 By) Cell, Double Bcy) Entry in Counted)
            {
                CountedDepth.TryGetValue(Entry.Cell, out Double Already);
                CountedDepth[Entry.Cell] = Already + (Entry.Bcy / BcyPerDepthM);
            }

            Double Extra = 0.0;
            Double KeptNow = KeptBcy;
            for (Int32 Lift = 0; Lift < SmallLoadRules.MAX_RECUT_LIFTS; Lift += 1)
            {
                Double AlreadyBowl = (Bowl - QuotaBcy) + KeptNow;
                if (AlreadyBowl >= ((SmallLoadRules.CARRY_LOAD_FRACTION * Bowl) - VOLUME_TOLERANCE_BCY))
                {
                    return Extra;
                }

                if (!RecutIsFaster(Kept.Count, EndX, EndY, Fill, Grid, MinimumRadiusM))
                {
                    return Extra;
                }

                if (!ProbeStripStillDeep(Kept, Remaining, CountedDepth))
                {
                    return Extra;
                }

                Double Room = QuotaBcy - KeptNow;
                if (Room <= VOLUME_TOLERANCE_BCY)
                {
                    return Extra;
                }

                Double Added = 0.0;
                foreach ((Int32 Bx, Int32 By) Cell in Kept)
                {
                    if (Room <= VOLUME_TOLERANCE_BCY)
                    {
                        break;
                    }

                    if ((Cell.Bx < 0) || (Cell.By < 0) || (Cell.Bx >= Grid.Width) || (Cell.By >= Grid.Height))
                    {
                        continue;
                    }

                    if (InsideObstacle(Grid, Obstacles, Cell.Bx, Cell.By))
                    {
                        continue;
                    }

                    CountedDepth.TryGetValue(Cell, out Double TakenM);
                    Double Have = Remaining[Cell.By, Cell.Bx] - TakenM;
                    if (Have <= DEPTH_TOLERANCE_M)
                    {
                        continue;
                    }

                    if (GradeWork.Reject(Cell.By, Cell.Bx, Have))
                    {
                        continue;
                    }

                    Double DepthM = Math.Min(Have, PassDepthCap(Have, MaxDepthM));
                    Double Bcy = DepthM * BcyPerDepthM;
                    if (Bcy > Room)
                    {
                        DepthM = Room / BcyPerDepthM;
                        Bcy = Room;
                    }

                    if (DepthM <= DEPTH_TOLERANCE_M)
                    {
                        continue;
                    }

                    CountedDepth[Cell] = TakenM + DepthM;
                    Counted.Add((Cell, Bcy));
                    Room -= Bcy;
                    Added += Bcy;
                }

                if (Added <= VOLUME_TOLERANCE_BCY)
                {
                    return Extra;
                }

                Extra += Added;
                KeptNow += Added;
            }

            return Extra;
        }

        /// <summary>
        /// True when a U-turn and another cut beat hauling this lift and coming back empty.
        /// </summary>
        /// <param name="CellCount">Cells on the strip.</param>
        /// <param name="EndX">Column where the strip ends, in cell coordinates.</param>
        /// <param name="EndY">Row where the strip ends, in cell coordinates.</param>
        /// <param name="Fill">Fill centroid, in cell coordinates.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="MinimumRadiusM">Tightest blade-down radius, in metres.</param>
        /// <returns>True when the loop is the faster way to move the next lift.</returns>
        private static Boolean RecutIsFaster
            (
            Int32 CellCount,
            Double EndX,
            Double EndY,
            (Double X, Double Y) Fill,
            Grid Grid,
            Double MinimumRadiusM
            )
        {
            if (!SmallLoadRules.IsActive || (CellCount <= 0))
            {
                return false;
            }

            Double StripM = Math.Max(Grid.GridSizeM, CellCount * Grid.GridSizeM);
            Double UturnM = Math.PI * Math.Max(MinimumRadiusM, Grid.GridSizeM);
            Double Dx = (Fill.X - EndX) * Grid.GridSizeM;
            Double Dy = (Fill.Y - EndY) * Grid.GridSizeM;
            Double HaulM = Math.Sqrt((Dx * Dx) + (Dy * Dy));
            Double CutSpeed = Math.Max(SmallLoadRules.CutSpeedMps, 0.1);
            Double TurnSpeed = Math.Max(SmallLoadRules.TurnSpeedMps, 0.1);
            Double Loaded = Math.Max(SmallLoadRules.LoadedSpeedMps, 0.1);
            Double ReturnSpeed = Math.Max(SmallLoadRules.ReturnSpeedMps, 0.1);
            Double CutS = StripM / CutSpeed;
            Double LoopS = (UturnM / TurnSpeed) + CutS;
            Double LaterS = CutS + (HaulM / Loaded) + (HaulM / ReturnSpeed);
            return (LoopS + SmallLoadRules.RECUT_FASTER_MARGIN_S) < LaterS;
        }

        /// <summary>
        /// True when any cell on the strip still holds depth.
        /// </summary>
        /// <param name="Cells">Cells on the strip.</param>
        /// <param name="Remaining">Depth still available.</param>
        /// <returns>True when another lift can take soil.</returns>
        private static Boolean StripStillDeep
            (
            List<(Int32 Bx, Int32 By)> Cells,
            Double[,] Remaining
            )
        {
            foreach ((Int32 Bx, Int32 By) Cell in Cells)
            {
                if ((Cell.By < 0) || (Cell.Bx < 0))
                {
                    continue;
                }

                if ((Cell.By >= Remaining.GetLength(0)) || (Cell.Bx >= Remaining.GetLength(1)))
                {
                    continue;
                }

                if ((Remaining[Cell.By, Cell.Bx] > DEPTH_TOLERANCE_M)
                    && !GradeWork.Reject(Cell.By, Cell.Bx, Remaining[Cell.By, Cell.Bx]))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// True when a kept cell still has depth the probe has not counted.
        /// </summary>
        /// <param name="Kept">Cells that stay on the strip.</param>
        /// <param name="Remaining">Depth still available.</param>
        /// <param name="CountedDepth">Depth the probe has already counted.</param>
        /// <returns>True when another lift can take soil.</returns>
        private static Boolean ProbeStripStillDeep
            (
            HashSet<(Int32 Bx, Int32 By)> Kept,
            Double[,] Remaining,
            Dictionary<(Int32 Bx, Int32 By), Double> CountedDepth
            )
        {
            foreach ((Int32 Bx, Int32 By) Cell in Kept)
            {
                if ((Cell.By < 0) || (Cell.Bx < 0))
                {
                    continue;
                }

                if ((Cell.By >= Remaining.GetLength(0)) || (Cell.Bx >= Remaining.GetLength(1)))
                {
                    continue;
                }

                CountedDepth.TryGetValue(Cell, out Double TakenM);
                if (((Remaining[Cell.By, Cell.Bx] - TakenM) > DEPTH_TOLERANCE_M)
                    && !GradeWork.Reject(Cell.By, Cell.Bx, Remaining[Cell.By, Cell.Bx] - TakenM))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// True when one cell is listed more than once. That is a second lift.
        /// </summary>
        /// <param name="Cells">Cut or fill cells.</param>
        /// <returns>True when a cell repeats.</returns>
        private static Boolean CellsRepeat
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            HashSet<(Int32 Bx, Int32 By)> Seen = new HashSet<(Int32 Bx, Int32 By)>();
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (!Seen.Add(Entry.Cell))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Records every cell the probe kept.
        /// </summary>
        /// <param name="Kept">Set to fill. Null does nothing.</param>
        /// <param name="Cells">Cells the probe counted.</param>
        private static void RememberKept
            (
            HashSet<(Int32 Bx, Int32 By)> Kept,
            List<((Int32 Bx, Int32 By) Cell, Double Bcy)> Cells
            )
        {
            if (Kept == null)
            {
                return;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double Bcy) Entry in Cells)
            {
                Kept.Add(Entry.Cell);
            }
        }
    }
}

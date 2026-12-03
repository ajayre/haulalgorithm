using System;
using System.Collections.Generic;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// The blade-up cap and the short lineup are off by default.
    /// Off adds every piece and keeps the equipment-length straight. On refuses a far piece and draws a 1 m join.
    /// </summary>
    public sealed class BladeUpAndLineupTests
    {
        /// <summary>
        /// A new options object does not limit blade-up and does not shorten the lineup.
        /// </summary>
        [Fact]
        public void Defaults_AreOff
            (
            )
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Assert.Equal(0.0, Options.MaxBladeUpTransitM);
            Assert.Null(Options.EntryLineupFt);
            Assert.Null(Options.ExitStraightFt);
        }

        /// <summary>
        /// A cap of zero accepts a long hop and does not count a decline.
        /// The next scope does not keep the previous cap or the short lineup.
        /// </summary>
        [Fact]
        public void CapOff_AcceptsTheHop_AndDoesNotLeak
            (
            )
        {
            Assert.True(BladeUpCap.Allows(0.0, 1000.0));
            Assert.Equal(0, SmallLoadRules.PiecesDeclined);

            HaulBuilderOptions On = new HaulBuilderOptions();
            On.MaxBladeUpTransitM = 30.0;
            On.EntryLineupFt = LineupLengths.JOIN_ENTRY_FT;
            On.ExitStraightFt = 0.0;
            using (SmallLoadRules.Push(On))
            {
                Assert.Equal(30.0, SmallLoadRules.MaxBladeUpTransitM);
                Assert.Equal(1.0, SmallLoadRules.EntryLineupM, 9);
                Assert.Equal(0.0, SmallLoadRules.ExitStraightM);
                // The cap is one hop. Ten metres already driven does not shrink the next hop.
                Assert.True(BladeUpCap.Allows(10.0, 20.0));
                Assert.True(BladeUpCap.Allows(10.0, 25.0));
                Assert.False(BladeUpCap.Allows(0.0, 31.0));
                Assert.Equal(1, SmallLoadRules.PiecesDeclined);
            }

            HaulBuilderOptions Off = new HaulBuilderOptions();
            using (SmallLoadRules.Push(Off))
            {
                Assert.Equal(0.0, SmallLoadRules.MaxBladeUpTransitM);
                Assert.True(SmallLoadRules.ExitStraightM > 1.0);
                Assert.True(BladeUpCap.Allows(0.0, 1000.0));
                Assert.Equal(0, SmallLoadRules.PiecesDeclined);
            }

            Assert.Equal(0.0, SmallLoadRules.MaxBladeUpTransitM);
            Assert.True(SmallLoadRules.ExitStraightM > 1.0);
        }

        /// <summary>
        /// A far piece is left off the haul that is growing. That haul is not split afterwards.
        /// With the cap off, the same two pieces share one haul.
        /// </summary>
        [Fact]
        public void CapOn_LeavesTheFarPieceForAnotherHaul
            (
            )
        {
            Grid Grid = MakeGrid(40);
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut = Blocks();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill = FillBlock();
            LeftoverPacker.CellPackResult Open = LeftoverPacker.PackCells(Grid, Cut, Fill, 8.0, 80.0);
            Assert.Contains(Open.Passes, Pass => HasCell(Pass, 2, 2) && HasCell(Pass, 2, 8));

            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.MaxBladeUpTransitM = 2.0;
            using (SmallLoadRules.Push(Options))
            {
                LeftoverPacker.CellPackResult Capped = LeftoverPacker.PackCells(
                    Grid, Cut, Fill, 8.0, 80.0);
                Assert.Empty(Capped.Passes.FindAll(Pass => HasCell(Pass, 2, 2) && HasCell(Pass, 2, 8)));
                Assert.Contains(Capped.Passes, Pass => HasCell(Pass, 2, 2));
                Assert.Contains(Capped.Passes, Pass => HasCell(Pass, 2, 8));
                Assert.True(SmallLoadRules.PiecesDeclined > 0);
            }
        }

        /// <summary>
        /// Join1m draws at most one metre into the work and no straight out of it.
        /// Current, with no scope, still draws the longer straight the field can hold.
        /// </summary>
        [Fact]
        public void Join1m_CapsTheEntry_AndDropsTheExit
            (
            )
        {
            Grid Grid = MakeGrid(40);
            CoveragePlanner.Run Run = new CoveragePlanner.Run(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((20, 20), 0.05),
                },
                (500020.0, 4000020.0),
                (500020.0, 4000024.0),
                0.0,
                0.0);
            RunSequencer.SequencedRun Current = RunSequencer.Prepare(Run, 15.0, 0.5, Grid);
            Assert.True(Current.EntryLineupM > 1.0);
            Assert.True(Current.ExitLineupM > 1.0);

            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.EntryLineupFt = LineupLengths.JOIN_ENTRY_FT;
            Options.ExitStraightFt = 0.0;
            using (SmallLoadRules.Push(Options))
            {
                RunSequencer.SequencedRun Short = RunSequencer.Prepare(Run, 15.0, 0.5, Grid);
                Assert.True(Short.EntryLineupM <= 1.0 + 1e-6);
                Assert.True(Short.EntryLineupM > 0.5);
                Assert.Equal(0.0, Short.ExitLineupM);
            }

            RunSequencer.SequencedRun After = RunSequencer.Prepare(Run, 15.0, 0.5, Grid);
            Assert.True(After.ExitLineupM > 1.0);
        }

        /// <summary>
        /// Blade-up between two cuts is counted. The path from the last cut to the fill is not.
        /// </summary>
        [Fact]
        public void Measure_CountsBladeUpBetweenCutsOnly
            (
            )
        {
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Piece(LifecyclePlanner.Phase.Cut, true, 10.0, 1),
                Piece(LifecyclePlanner.Phase.ExitCut, false, 3.0, 1),
                Piece(LifecyclePlanner.Phase.Transit, false, 4.0, 1),
                Piece(LifecyclePlanner.Phase.LineupCut, false, 3.0, 1),
                Piece(LifecyclePlanner.Phase.Cut, true, 8.0, 1),
                Piece(LifecyclePlanner.Phase.ExitCut, false, 5.0, 1),
                Piece(LifecyclePlanner.Phase.Transit, false, 9.0, 1),
                Piece(LifecyclePlanner.Phase.Fill, true, 6.0, 1),
                Piece(LifecyclePlanner.Phase.Cut, true, 4.0, 2),
                Piece(LifecyclePlanner.Phase.ExitCut, false, 2.0, 2),
                Piece(LifecyclePlanner.Phase.Transit, false, 2.0, 2),
                Piece(LifecyclePlanner.Phase.LineupCut, false, 1.0, 2),
                Piece(LifecyclePlanner.Phase.Cut, true, 4.0, 2),
            };
            (Double TotalM, Double MaxGapM, Double MaxHaulM) = BladeUpMeasure.BetweenCuts(Segments);
            Assert.Equal(15.0, TotalM, 6);
            Assert.Equal(10.0, MaxGapM, 6);
            Assert.Equal(10.0, MaxHaulM, 6);
        }

        /// <summary>
        /// The longest figure is one hop. Two hops on one haul are not added into it.
        /// </summary>
        [Fact]
        public void Measure_LongestGapIsOneHop
            (
            )
        {
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Piece(LifecyclePlanner.Phase.Cut, true, 4.0, 1),
                Piece(LifecyclePlanner.Phase.Transit, false, 4.0, 1),
                Piece(LifecyclePlanner.Phase.Cut, true, 4.0, 1),
                Piece(LifecyclePlanner.Phase.Transit, false, 9.0, 1),
                Piece(LifecyclePlanner.Phase.Cut, true, 4.0, 1),
            };
            (Double TotalM, Double MaxGapM, Double MaxHaulM) = BladeUpMeasure.BetweenCuts(Segments);
            Assert.Equal(13.0, TotalM, 6);
            Assert.Equal(9.0, MaxGapM, 6);
            Assert.Equal(13.0, MaxHaulM, 6);
        }

        /// <summary>
        /// The first run of a piece is kept. A later run whose lifecycle hop is over the cap
        /// is returned to the grid. A cap of zero, and a cap the hop fits, keep both runs.
        /// </summary>
        [Fact]
        public void SplitFirstPiece_KeepsTheFirstRun_AndLeavesTheFarRun
            (
            )
        {
            // Eighty metres between the strips. The lineups do not close that, so the hop is over 30 m.
            Grid Field = MakeGrid(200);
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            for (Int32 X = 20; X <= 35; X += 1)
            {
                Cells.Add(((X, 40), 0.10));
            }

            for (Int32 X = 120; X <= 135; X += 1)
            {
                Cells.Add(((X, 40), 0.10));
            }

            HaulBuilderOptions Off = new HaulBuilderOptions();
            using (SmallLoadRules.Push(Off))
            {
                BladeUpCap.RunSplit Open = BladeUpCap.SplitFirstPiece(Field, Cells, true, null);
                Assert.Equal(Cells.Count, Open.Kept.Count);
                Assert.Empty(Open.Declined);
                Assert.Equal(0, SmallLoadRules.PiecesDeclined);
            }

            HaulBuilderOptions On = new HaulBuilderOptions();
            On.MaxBladeUpTransitM = 30.0;
            using (SmallLoadRules.Push(On))
            {
                BladeUpCap.RunSplit Capped = BladeUpCap.SplitFirstPiece(Field, Cells, true, null);
                Assert.Contains(Capped.Kept, Entry => (Entry.Cell.Bx == 20) && (Entry.Cell.By == 40));
                Assert.DoesNotContain(Capped.Kept, Entry => Entry.Cell.Bx == 120);
                Assert.Contains(Capped.Declined, Entry => Entry.Cell.Bx == 120);
                Assert.True(SmallLoadRules.PiecesDeclined > 0);
            }

            HaulBuilderOptions Wide = new HaulBuilderOptions();
            Wide.MaxBladeUpTransitM = 500.0;
            using (SmallLoadRules.Push(Wide))
            {
                BladeUpCap.RunSplit Both = BladeUpCap.SplitFirstPiece(Field, Cells, true, null);
                Assert.Equal(Cells.Count, Both.Kept.Count);
                Assert.Empty(Both.Declined);
                Assert.Equal(0, SmallLoadRules.PiecesDeclined);
            }
        }

        /// <summary>
        /// A short same-direction hop still drives the equipment-length lineups.
        /// Those lineups make the hop longer than a 30 m cap. Join1m does not.
        /// </summary>
        [Fact]
        public void DrivenGap_IncludesTheLineup
            (
            )
        {
            // The lineup and the connector are planned on the field, so the hop needs a grid.
            Grid Field = MakeGrid(200);
            HaulBuilderOptions Current = new HaulBuilderOptions();
            Current.MaxBladeUpTransitM = 30.0;
            using (SmallLoadRules.Push(Current))
            {
                Double HopM = BladeUpCap.DrivenMetres(Field, 500050.0, 4000050.0, 1.0, 0.0, 500060.0, 4000050.0, 1.0, 0.0);
                Assert.True(HopM > 30.0);
            }

            HaulBuilderOptions Short = new HaulBuilderOptions();
            Short.MaxBladeUpTransitM = 30.0;
            Short.EntryLineupFt = LineupLengths.JOIN_ENTRY_FT;
            Short.ExitStraightFt = 0.0;
            using (SmallLoadRules.Push(Short))
            {
                Double HopM = BladeUpCap.DrivenMetres(Field, 500050.0, 4000050.0, 1.0, 0.0, 500060.0, 4000050.0, 1.0, 0.0);
                Assert.InRange(HopM, 9.5, 10.5);
            }
        }

        /// <summary>True when the haul still has that cell.</summary>
        /// <param name="Pass">Haul to look through.</param>
        /// <param name="Column">Column.</param>
        /// <param name="Row">Row.</param>
        /// <returns>True when the cell is on the cut.</returns>
        private static Boolean HasCell
            (
            Pass Pass,
            Int32 Column,
            Int32 Row
            )
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.CutCells)
            {
                if ((Entry.Cell.Bx == Column) && (Entry.Cell.By == Row))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Two cut blocks about five metres apart.</summary>
        /// <returns>The cells.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Blocks
            (
            )
        {
            return new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
            {
                ((2, 2), 0.20),
                ((3, 2), 0.20),
                ((2, 3), 0.20),
                ((3, 3), 0.20),
                ((2, 8), 0.15),
                ((3, 8), 0.15),
                ((2, 9), 0.15),
                ((3, 9), 0.15),
            };
        }

        /// <summary>Fill beside the cuts, close enough to be worth hauling.</summary>
        /// <returns>The cells.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> FillBlock
            (
            )
        {
            return new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
            {
                ((8, 2), 0.20),
                ((9, 2), 0.20),
                ((8, 3), 0.20),
                ((9, 3), 0.20),
                ((8, 8), 0.15),
                ((9, 8), 0.15),
                ((8, 9), 0.15),
                ((9, 9), 0.15),
            };
        }

        /// <summary>One lifecycle segment of a known length on one haul.</summary>
        /// <param name="Phase">Phase.</param>
        /// <param name="BladeDown">True when the blade is down.</param>
        /// <param name="LengthM">Centreline length in metres.</param>
        /// <param name="Route">One-based haul number.</param>
        /// <returns>The segment.</returns>
        private static LifecyclePlanner.Segment Piece
            (
            LifecyclePlanner.Phase Phase,
            Boolean BladeDown,
            Double LengthM,
            Int32 Route
            )
        {
            LifecyclePlanner.Segment Segment = new LifecyclePlanner.Segment(
                Phase,
                BladeDown,
                new List<(Double X, Double Y)>
                {
                    (0.0, 0.0),
                    (LengthM, 0.0),
                });
            Segment.RouteNumber = Route;
            return Segment;
        }

        /// <summary>
        /// The shortest reversal is longer than a 60 m cap on the default machine,
        /// and the 1 m lineup shortens that same hop.
        /// </summary>
        [Fact]
        public void MinimumTurnaround_IsTheLifecycleHop
            (
            )
        {
            HaulBuilderOptions Current = new HaulBuilderOptions();
            Double CurrentM = GuidancePlanner.MinimumTurnaroundM(Current);
            HaulBuilderOptions Join = new HaulBuilderOptions();
            Join.EntryLineupFt = LineupLengths.JOIN_ENTRY_FT;
            Join.ExitStraightFt = 0.0;
            Double JoinM = GuidancePlanner.MinimumTurnaroundM(Join);
            Assert.True(CurrentM > 60.0);
            Assert.True(CurrentM < 120.0);
            Assert.True(JoinM > 0.0);
            Assert.True(JoinM < CurrentM);
        }

        /// <summary>
        /// Builds a flat grid of one-metre cells.
        /// </summary>
        /// <param name="Size">Width and height in cells.</param>
        /// <returns>The grid.</returns>
        private static Grid MakeGrid
            (
            Int32 Size
            )
        {
            Boolean[,] Valid = new Boolean[Size, Size];
            Double[,] Existing = new Double[Size, Size];
            Double[,] Target = new Double[Size, Size];
            for (Int32 By = 0; By < Size; By += 1)
            {
                for (Int32 Bx = 0; Bx < Size; Bx += 1)
                {
                    Valid[By, Bx] = true;
                }
            }

            return new Grid(
                1.0,
                Size,
                Size,
                500000.0,
                4000000.0,
                12,
                true,
                0.0,
                0.0,
                Existing,
                Target,
                Valid,
                1.3,
                1.2,
                61.0,
                new List<List<(Double X, Double Y)>>());
        }
    }
}

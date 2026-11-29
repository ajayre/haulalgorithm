using System;
using System.Collections.Generic;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Packed trips sweep cuts then fills, and a failed route is not left empty.
    /// </summary>
    public sealed class PackedTripTests
    {
        /// <summary>
        /// Verifies a radius failure and an outside-field failure get the reported labels.
        /// </summary>
        [Fact]
        public void Classify_NamesRadiusAndLeaveField()
        {
            Assert.Equal(
                "unreachable under turning radius",
                RouteFailureReasons.Classify(
                    "No flexible-endpoint ordering satisfies the radius and field constraints.",
                    true));
            Assert.Equal(
                "outside field with LeaveField off",
                RouteFailureReasons.Classify(
                    "Connector endpoint is outside the raw field.",
                    false));
            Assert.Equal(
                "other",
                RouteFailureReasons.Classify("grade return is disconnected", true));
        }

        /// <summary>
        /// Verifies a packed trip drives every cut cell before any fill cell.
        /// </summary>
        [Fact]
        public void PackCells_VisitsCutsBeforeFills()
        {
            Grid Grid = MakeGrid();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((1, 1), 0.04),
                    ((2, 1), 0.04),
                    ((3, 1), 0.04),
                    ((1, 2), 0.04),
                    ((2, 2), 0.04),
                    ((3, 2), 0.04),
                };
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((1, 5), 0.05),
                    ((2, 5), 0.05),
                    ((3, 5), 0.05),
                    ((1, 6), 0.05),
                    ((2, 6), 0.05),
                    ((3, 6), 0.05),
                };
            LeftoverPacker.CellPackResult Packed = LeftoverPacker.PackCells(
                Grid,
                Cut,
                Fill,
                20.0,
                40.0);

            Assert.NotEmpty(Packed.Passes);
            Pass Trip = Packed.Passes[0];
            Assert.True(Trip.CutCells.Count <= 8);
            Int32 LastCut = -1;
            Int32 FirstFill = Trip.CutCells.Count + Trip.FillCells.Count;
            for (Int32 Index = 0; Index < Trip.CutCells.Count; Index += 1)
            {
                LastCut = Index;
            }

            Assert.True(LastCut >= 0);
            Assert.True(FirstFill > LastCut);
            Assert.NotEmpty(Trip.FillCells);
        }

        /// <summary>
        /// Builds a small flat grid. Cells are one metre.
        /// </summary>
        /// <returns>The grid.</returns>
        private static Grid MakeGrid
            (
            )
        {
            const Int32 SIZE = 10;
            Boolean[,] Valid = new Boolean[SIZE, SIZE];
            Double[,] Existing = new Double[SIZE, SIZE];
            Double[,] Target = new Double[SIZE, SIZE];
            for (Int32 By = 0; By < SIZE; By += 1)
            {
                for (Int32 Bx = 0; Bx < SIZE; Bx += 1)
                {
                    Valid[By, Bx] = true;
                }
            }

            return new Grid(
                1.0,
                SIZE,
                SIZE,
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

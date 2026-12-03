using System;
using System.Collections.Generic;

using HaulBuilder;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// The guided path may not turn tighter than the machine, and segments must meet heading-to-heading.
    /// </summary>
    public sealed class DrivabilityTests
    {
        /// <summary>
        /// A straight line and a minimum-radius arc are drivable.
        /// A square corner and a heading jump are not.
        /// </summary>
        [Fact]
        public void Check_AcceptsARadiusArcAndRejectsACorner()
        {
            const Double Radius = 10.0;
            LifecyclePlanner.Result Smooth = LifecycleOf(
                Arc(Radius, 0.0, Math.PI / 2.0, 0.4),
                1);
            Assert.Empty(DrivabilityCheck.Check(Smooth, Radius));

            // Dense samples of a true minimum-radius arc stay under the 2% allowance.
            LifecyclePlanner.Result Dense = LifecycleOf(
                Arc(Radius, 0.0, Math.PI / 2.0, 0.05),
                4);
            Assert.Empty(DrivabilityCheck.Check(Dense, Radius));

            // The window is one turning radius, so the tight arc has to be longer than that.
            LifecyclePlanner.Result Tight = LifecycleOf(
                Arc(Radius * 0.5, 0.0, Math.PI, 0.2),
                5);
            Assert.Contains(
                DrivabilityCheck.Check(Tight, Radius),
                Issue => Issue.Warning.Contains("curvature"));

            LifecyclePlanner.Result Straight = new LifecyclePlanner.Result(
                true,
                new List<LifecyclePlanner.Segment>
                {
                    Segment(new List<(Double X, Double Y)> { (0.0, 0.0), (10.0, 0.0) }, 6),
                    Segment(new List<(Double X, Double Y)> { (10.0, 0.0), (20.0, 0.0) }, 6),
                },
                0,
                20.0,
                String.Empty);
            Assert.Empty(DrivabilityCheck.Check(Straight, Radius));

            LifecyclePlanner.Result Corner = LifecycleOf(
                new List<(Double X, Double Y)>
                {
                    (0.0, 0.0),
                    (20.0, 0.0),
                    (20.0, 20.0),
                },
                2);
            Assert.NotEmpty(DrivabilityCheck.Check(Corner, Radius));

            LifecyclePlanner.Segment First = Segment(
                new List<(Double X, Double Y)> { (0.0, 0.0), (10.0, 0.0) },
                3);
            LifecyclePlanner.Segment Second = Segment(
                new List<(Double X, Double Y)> { (10.0, 0.0), (10.0, 10.0) },
                3);
            LifecyclePlanner.Result Jump = new LifecyclePlanner.Result(
                true,
                new List<LifecyclePlanner.Segment> { First, Second },
                0,
                20.0,
                String.Empty);
            List<DrivabilityIssue> Issues = DrivabilityCheck.Check(Jump, Radius);
            Assert.Contains(Issues, Issue => Issue.Warning.Contains("heading jumps"));
            Assert.Contains(Issues, Issue => Issue.Warning.Contains("Cut"));
        }

        /// <summary>
        /// A continuous bend of a few degrees per step is one tight window.
        /// An isolated kink of five degrees inside a long straight is not.
        /// </summary>
        [Fact]
        public void Check_WindowCatchesAContinuousBendAndNotAnIsolatedKink
            (
            )
        {
            const Double Radius = 6.858;
            List<(Double X, Double Y)> Bend = new List<(Double X, Double Y)>();
            Double Heading = 0.0;
            Double X = 0.0;
            Double Y = 0.0;
            Bend.Add((X, Y));
            for (Int32 Step = 0; Step < 40; Step += 1)
            {
                Heading += 10.0 * Math.PI / 180.0;
                X += 0.4 * Math.Cos(Heading);
                Y += 0.4 * Math.Sin(Heading);
                Bend.Add((X, Y));
            }

            List<DrivabilityIssue> BendIssues = DrivabilityCheck.Check(LifecycleOf(Bend, 1), Radius);
            Assert.Contains(BendIssues, Issue => Issue.Warning.Contains("curvature"));

            Double Kink = 5.0 * Math.PI / 180.0;
            List<(Double X, Double Y)> KinkPoints = new List<(Double X, Double Y)>
            {
                (0.0, 0.0),
                (30.0, 0.0),
                (30.0 + (30.0 * Math.Cos(Kink)), 30.0 * Math.Sin(Kink)),
            };
            Assert.Empty(DrivabilityCheck.Check(LifecycleOf(KinkPoints, 2), Radius));
        }

        /// <summary>
        /// Builds a lifecycle with one segment on the given route.
        /// </summary>
        /// <param name="Points">Centerline.</param>
        /// <param name="RouteNumber">1-based route.</param>
        /// <returns>The lifecycle.</returns>
        private static LifecyclePlanner.Result LifecycleOf
            (
            List<(Double X, Double Y)> Points,
            Int32 RouteNumber
            )
        {
            return new LifecyclePlanner.Result(
                true,
                new List<LifecyclePlanner.Segment> { Segment(Points, RouteNumber) },
                0,
                1.0,
                String.Empty);
        }

        /// <summary>
        /// Builds one segment and tags its route.
        /// </summary>
        /// <param name="Points">Centerline.</param>
        /// <param name="RouteNumber">1-based route.</param>
        /// <returns>The segment.</returns>
        private static LifecyclePlanner.Segment Segment
            (
            List<(Double X, Double Y)> Points,
            Int32 RouteNumber
            )
        {
            LifecyclePlanner.Segment Built = new LifecyclePlanner.Segment(
                LifecyclePlanner.Phase.Cut,
                true,
                Points);
            Built.RouteNumber = RouteNumber;
            return Built;
        }

        /// <summary>
        /// Samples a circular arc of the given radius.
        /// </summary>
        /// <param name="Radius">Radius in metres.</param>
        /// <param name="Start">Start angle, radians.</param>
        /// <param name="End">End angle, radians.</param>
        /// <param name="StepM">Chord spacing.</param>
        /// <returns>The polyline.</returns>
        private static List<(Double X, Double Y)> Arc
            (
            Double Radius,
            Double Start,
            Double End,
            Double StepM
            )
        {
            List<(Double X, Double Y)> Points = new List<(Double X, Double Y)>();
            Double Turn = End - Start;
            Double Length = Math.Abs(Turn) * Radius;
            Int32 Count = Math.Max(2, (Int32)Math.Ceiling(Length / StepM));
            for (Int32 Index = 0; Index <= Count; Index += 1)
            {
                Double Angle = Start + (Turn * Index / Count);
                Points.Add((Radius * Math.Cos(Angle), Radius * Math.Sin(Angle)));
            }

            return Points;
        }
    }
}

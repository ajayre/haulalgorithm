namespace HaulBuilder
{
    /// <summary>One way of driving: how fast, and what a second of it costs in diesel.</summary>
    internal readonly struct Gait
    {
        public Gait(Double SpeedMph, Double EngineLoad, HaulBuilderOptions Options)
        {
            Speed = SpeedMph * Constants.MPH_TO_MPS;

            // An engine turning over but not pulling still burns 30% of full-load fuel.
            Double Share = IDLE_SHARE + ((1.0 - IDLE_SHARE) * EngineLoad);
            GallonsPerSecond = Options.MaxFuelGalPerHour * Share / Constants.SECONDS_PER_HOUR;
            CostPerMetre = GallonsPerSecond * Options.DieselPricePerGallon / Speed;
        }

        private const Double IDLE_SHARE = 0.30;

        public Double Speed { get; }

        public Double GallonsPerSecond { get; }

        public Double CostPerMetre { get; }
    }

    /// <summary>The scraper in metres, bank yards and dollars.</summary>
    internal sealed class Machine
    {
        public Machine(HaulBuilderOptions Options)
        {
            Bowl = Options.ScraperCapacityLcy / Options.SwellFactor;
            Blade = Options.BladeWidthMm / Constants.MILLIMETERS_PER_METER;
            Lift = Options.MaxDepthMm / Constants.MILLIMETERS_PER_METER;
            MaxStep = Options.MaxStepMm / Constants.MILLIMETERS_PER_METER;
            Tolerance = Options.ToleranceMm / Constants.MILLIMETERS_PER_METER;
            Shrink = Options.CutFillRatio;
            Radius = Options.MinimumTurningDiameterFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS;
            Lead = Options.EquipmentLengthFt * Constants.FEET_TO_METERS;
            HalfWidth = Options.EquipmentWidthFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS;
            Cut = new Gait(Options.CutSpeedMph, Options.CutEngineLoad, Options);
            Fill = new Gait(Options.FillSpeedMph, Options.FillEngineLoad, Options);
            Grade = new Gait(Options.GradeSpeedMph, Options.GradeEngineLoad, Options);
            Haul = new Gait(Options.LoadedTravelSpeedMph, Options.HaulEngineLoad, Options);
            HaulTurn = new Gait(Math.Min(Options.TurnSpeedMph, Options.LoadedTravelSpeedMph), Options.HaulEngineLoad, Options);
            Return = new Gait(Options.UnloadedTravelSpeedMph, Options.ReturnEngineLoad, Options);
            ReturnTurn = new Gait(Math.Min(Options.TurnSpeedMph, Options.UnloadedTravelSpeedMph), Options.ReturnEngineLoad, Options);
        }

        /// <summary>Bank yards in a full bowl.</summary>
        public Double Bowl { get; }

        public Double Blade { get; }

        /// <summary>Most a lane may end up below or above the ground beside it. Zero is no limit.</summary>
        public Double MaxStep { get; }

        public Double Lift { get; }

        public Double Tolerance { get; }

        /// <summary>Bank yards of cut that make one yard of finished fill.</summary>
        public Double Shrink { get; }

        public Double Radius { get; }

        /// <summary>Straight driven before the blade drops and after it lifts.</summary>
        public Double Lead { get; }

        public Double HalfWidth { get; }

        public Gait Cut { get; }

        public Gait Fill { get; }

        public Gait Grade { get; }

        public Gait Haul { get; }

        public Gait HaulTurn { get; }

        public Gait Return { get; }

        public Gait ReturnTurn { get; }
    }
}

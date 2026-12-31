using System.Text.Json;

using HaulBuilder;

namespace HaulRun
{
    /// <summary>
    /// Reads a settings file. Any engine option may be named. Roads and pads are given in latitude and longitude.
    /// </summary>
    internal static class FieldSettings
    {
        private const Double FEET = 0.3048;

        public static void Apply(String Path, HaulBuilderOptions Options)
        {
            using JsonDocument File = JsonDocument.Parse(
                System.IO.File.ReadAllText(Path),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (JsonProperty Item in File.RootElement.EnumerateObject())
            {
                switch (Item.Name)
                {
                    case "field":
                    case "note":
                        break;
                    case "roads":
                        foreach (JsonElement Road in Item.Value.EnumerateArray())
                        {
                            Options.Roads.Add(ReadRoad(Road));
                        }

                        break;
                    case "pads":
                        foreach (JsonElement Pad in Item.Value.EnumerateArray())
                        {
                            Options.WellPads.Add(ReadPad(Pad, Options));
                        }

                        break;
                    case "keepOut":
                        foreach (JsonElement Ring in Item.Value.EnumerateArray())
                        {
                            Options.KeepOut.Add(Ring.EnumerateArray().Select(ReadPlace).ToList());
                        }

                        break;
                    case "fieldExits":
                        foreach (JsonElement Exit in Item.Value.EnumerateArray())
                        {
                            Options.FieldExits.Add(Exit.EnumerateArray().Select(ReadPlace).ToList());
                        }

                        break;
                    default:
                        Set(Options, Item);
                        break;
                }
            }
        }

        private static void Set(HaulBuilderOptions Options, JsonProperty Item)
        {
            System.Reflection.PropertyInfo? Property = typeof(HaulBuilderOptions).GetProperties()
                .FirstOrDefault(P => P.CanWrite && P.Name.Equals(Item.Name, StringComparison.OrdinalIgnoreCase));
            if (Property == null)
            {
                throw new InvalidDataException("There is no setting called " + Item.Name + ".");
            }

            Object? Value = JsonSerializer.Deserialize(Item.Value.GetRawText(), Property.PropertyType);
            Property.SetValue(Options, Value);
        }

        private static (Double X, Double Y) ReadPlace(JsonElement Place)
        {
            UtmCoord At = Agd.UtmFromLatlon(Place[0].GetDouble(), Place[1].GetDouble());
            return (At.Easting, At.Northing);
        }

        private static RoadCentreline ReadRoad(JsonElement Road)
        {
            RoadCentreline Line = new RoadCentreline(Road.GetProperty("latLon").EnumerateArray().Select(ReadPlace).ToList());
            if (Road.TryGetProperty("bedWidthM", out JsonElement Bed))
            {
                Line.MinRoadbedFt = Bed.GetDouble() / FEET;
                Line.MinLanes = 1;
            }

            if (Road.TryGetProperty("heightM", out JsonElement Height))
            {
                Line.HeightFt = Height.GetDouble() / FEET;
            }

            if (Road.TryGetProperty("sideSlope", out JsonElement Slope))
            {
                Line.SideSlope = Slope.GetDouble();
            }

            return Line;
        }

        private static WellPad ReadPad(JsonElement Pad, HaulBuilderOptions Options)
        {
            UtmCoord At = Agd.UtmFromLatlon(Pad.GetProperty("lat").GetDouble(), Pad.GetProperty("lon").GetDouble());
            WellPad Built = new WellPad(At.Easting, At.Northing);
            if (Pad.TryGetProperty("padDiameterM", out JsonElement Diameter))
            {
                Double Radius = Diameter.GetDouble() / FEET / 2.0;
                Built.DesignTurnRadiusFt = Math.Max(0.0, Radius - Options.PadClearanceFt);
                Built.ClearanceFt = Math.Min(Radius, Options.PadClearanceFt);
            }

            return Built;
        }
    }
}

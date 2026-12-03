using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace HaulBuilder
{
    /// <summary>
    /// Stable identity of a published haul list.
    /// Same hauls, in the same order, with the same cell volumes, always hash the same.
    /// Planning does not read the hash.
    /// </summary>
    public static class PlanFingerprint
    {
        /// <summary>Bank-cubic-yard decimals kept in the canonical text. Finer than one millimetre on a cell.</summary>
        public const Int32 VOLUME_DECIMALS = 6;

        /// <summary>
        /// First line of the canonical text. A later change of fields can take a new version.
        /// </summary>
        private const String VERSION = "v1";

        /// <summary>
        /// Gets the commit that compiled this assembly.
        /// </summary>
        public static String BuildCommit
        {
            get
            {
                return BuildIdentity.Commit;
            }
        }

        /// <summary>
        /// Stores <see cref="HaulBuilderResult.PlanFingerprint"/> from the published route.
        /// A missing grid or route is the hash of an empty haul list.
        /// </summary>
        /// <param name="Result">Finished or failed run. Not null.</param>
        public static void Attach
            (
            HaulBuilderResult Result
            )
        {
            if (Result == null)
            {
                throw new ArgumentNullException(nameof(Result));
            }

            Result.PlanFingerprint = Compute(Result.Route?.OrderedPasses, Result.Grid);
        }

        /// <summary>
        /// Hashes the published hauls. Each haul contributes its stage, then each cut cell, then each fill cell.
        /// Cell volume is depth times cell area, in bank cubic yards, rounded to <see cref="VOLUME_DECIMALS"/>.
        /// </summary>
        /// <param name="Passes">Published hauls in drive order. Null is an empty list.</param>
        /// <param name="Grid">Grid that supplies the cell area. Required when any haul names a cell.</param>
        /// <returns>Lower-case SHA-256 hex of the canonical UTF-8 text.</returns>
        public static String Compute
            (
            IReadOnlyList<Pass>? Passes,
            Grid? Grid
            )
        {
            String Text = Canonical(Passes, Grid);
            Byte[] Hash = SHA256.HashData(Encoding.UTF8.GetBytes(Text));
            return Convert.ToHexString(Hash).ToLowerInvariant();
        }

        /// <summary>
        /// SHA-256 of a file's bytes, lower-case hex.
        /// </summary>
        /// <param name="Path">File to hash.</param>
        /// <returns>Lower-case SHA-256 hex.</returns>
        public static String HashFile
            (
            String Path
            )
        {
            using FileStream Stream = File.OpenRead(Path);
            Byte[] Hash = SHA256.HashData(Stream);
            return Convert.ToHexString(Hash).ToLowerInvariant();
        }

        /// <summary>
        /// Builds the text that is hashed. Lines use <c>\n</c> only, so the hash does not depend on the OS.
        /// </summary>
        /// <param name="Passes">Published hauls. Null is empty.</param>
        /// <param name="Grid">Cell area. Required when a haul has a cell.</param>
        /// <returns>Canonical text, ending in a newline.</returns>
        private static String Canonical
            (
            IReadOnlyList<Pass>? Passes,
            Grid? Grid
            )
        {
            StringBuilder Text = new StringBuilder();
            Text.Append(VERSION);
            Text.Append('\n');
            if (Passes == null)
            {
                return Text.ToString();
            }

            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                Pass? Trip = Passes[Index];
                if (Trip == null)
                {
                    Text.Append((Index + 1).ToString(CultureInfo.InvariantCulture));
                    Text.Append(" missing\n");
                    continue;
                }

                // Stage is the only haul label in the hash. Cell order is the published order.
                Text.Append((Index + 1).ToString(CultureInfo.InvariantCulture));
                Text.Append(' ');
                Text.Append(Trip.Stage.ToString());
                Text.Append('\n');
                AppendCells(Text, "C", Trip.CutCells, Grid);
                AppendCells(Text, "F", Trip.FillCells, Grid);
            }

            return Text.ToString();
        }

        /// <summary>
        /// Appends one line per cell. A null list appends nothing.
        /// </summary>
        /// <param name="Text">Canonical text being built.</param>
        /// <param name="Side"><c>C</c> for cut or <c>F</c> for fill.</param>
        /// <param name="Cells">Cells in published order.</param>
        /// <param name="Grid">Cell area used to turn depth into bank cubic yards.</param>
        private static void AppendCells
            (
            StringBuilder Text,
            String Side,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)>? Cells,
            Grid? Grid
            )
        {
            if ((Cells == null) || (Cells.Count == 0))
            {
                return;
            }

            if (Grid == null)
            {
                throw new ArgumentNullException(nameof(Grid), "A haul names cells, so the grid is required to size them.");
            }

            Double AreaFactor = Grid.AreaM2 * Constants.M3_TO_CY;
            for (Int32 Index = 0; Index < Cells.Count; Index += 1)
            {
                ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = Cells[Index];
                Double Volume = Math.Round(
                    Entry.DepthM * AreaFactor,
                    VOLUME_DECIMALS,
                    MidpointRounding.AwayFromZero);
                Text.Append(Side);
                Text.Append(' ');
                Text.Append(Entry.Cell.Bx.ToString(CultureInfo.InvariantCulture));
                Text.Append(' ');
                Text.Append(Entry.Cell.By.ToString(CultureInfo.InvariantCulture));
                Text.Append(' ');
                Text.Append(Volume.ToString("0.000000", CultureInfo.InvariantCulture));
                Text.Append('\n');
            }
        }
    }
}

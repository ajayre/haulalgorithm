using System.Globalization;
using System.Text;

using HaulBuilder;

namespace ProfileReport
{
    internal static partial class BladeCoverageMeasure
    {
        /// <summary>Every blade-down cut or fill run. A point's action belongs to the segment that arrives at it.</summary>
        private static List<Lane> DrivenLanes(HaulBuilderResult Result)
        {
            List<Lane> Lanes = new();
            List<GuidancePoint> Points = Result.GuidancePoints;
            List<(Double X, Double Y)> Run = new();
            GuidancePoint? Last = null;
            void Close()
            {
                if (Run.Count >= 2 && Last != null)
                {
                    Lane L = new Lane { PassIndex = Last.PassNo - 1, Cut = Last.Action == "CUT", X = Run.Select(P => P.X).ToArray(), Y = Run.Select(P => P.Y).ToArray() };
                    for (Int32 I = 1; I < Run.Count; I += 1) L.LengthM += Distance(Run[I - 1], Run[I]);
                    Lanes.Add(L);
                }
                Run.Clear(); Last = null;
            }
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                GuidancePoint P = Points[Index], Q = Points[Index - 1];
                Boolean Down = P.Blade == "DOWN" && (P.Action == "CUT" || P.Action == "FILL");
                if (!Down) { Close(); continue; }
                if (Last != null && (Last.PassNo != P.PassNo || Last.Action != P.Action)) Close();
                if (Run.Count == 0) Run.Add((Q.X, Q.Y));
                Run.Add((P.X, P.Y));
                Last = P;
            }
            Close();
            return Lanes;
        }

        /// <summary>
        /// Drives the published blade-down lanes, in order, over the survey points.
        /// Each point under the blade is cut or filled by at most the pass depth and never past design.
        /// A load is only what the blade really picked up. The planner's cell depths are not read.
        /// </summary>
        public static void Replay(HaulBuilderResult Result, HaulBuilderOptions Options, String AgdPath, String OutDir)
        {
            Grid Grid = Result.Grid!;
            Double Half = Options.BladeWidthMm / 1000.0 * 0.5;
            Double Lift = Options.MaxDepthMm / 1000.0;
            Double BowlM3 = Options.ScraperCapacityLcy / Options.SwellFactor / M3_TO_CY;
            Double Shrink = Options.CutFillRatio;
            AgdField Field = Agd.Parse(AgdPath);
            (Double EastM, Double NorthM) Space = LatticeSpacing(Field.Points);
            Double Area = Space.EastM * Space.NorthM;
            List<Double> Px = new(), Py = new(), D = new();
            Dictionary<(Int32, Int32), List<Int32>> Bins = new();
            foreach (AgdPoint P in Field.Points)
            {
                if (P.IsBoundary) continue;
                Int32 Bx = (Int32)Math.Floor((P.Easting - Grid.MinX) / Grid.GridSizeM);
                Int32 By = (Int32)Math.Floor((P.Northing - Grid.MinY) / Grid.GridSizeM);
                if (Bx < 0 || By < 0 || Bx >= Grid.Width || By >= Grid.Height || !Grid.Valid[By, Bx]) continue;
                var Key = ((Int32)Math.Floor(P.Easting), (Int32)Math.Floor(P.Northing));
                if (!Bins.TryGetValue(Key, out List<Int32>? L)) Bins[Key] = L = new();
                L.Add(Px.Count); Px.Add(P.Easting); Py.Add(P.Northing); D.Add(P.Existing - P.Proposed);
            }
            Int32 N = D.Count;
            Double Vol(Func<Double, Double> F) { Double S = 0; foreach (Double V in D) S += F(V); return S * Area * M3_TO_CY; }
            Double Cut0 = Vol(V => Math.Max(0, V)), Fill0 = Vol(V => Math.Max(0, -V));
            Int32[] Stamp = new Int32[N];
            Int32 Number = 0, Pass = -1;
            Double Bowl = 0, CutM3 = 0, FillM3 = 0, Undumped = 0;
            Double CutLen = 0, FillLen = 0;
            Dictionary<Int32, Double> Load = new();
            Dictionary<Int32, (Int32 N, Double M)> PieceCount = new();
            foreach (Lane Lane in DrivenLanes(Result))
            {
                if (Lane.Grade) continue;
                if (Lane.PassIndex != Pass) { Undumped += Bowl; Bowl = 0; Pass = Lane.PassIndex; }
                Number += 1;
                if (Lane.Cut) { PieceCount.TryGetValue(Pass, out (Int32 N, Double M) Was); PieceCount[Pass] = (Was.N + 1, Was.M + Lane.LengthM); }
                if (Lane.Cut) CutLen += Lane.LengthM; else FillLen += Lane.LengthM;
                for (Int32 I = 1; I < Lane.X.Length; I += 1)
                {
                    Double Ax = Lane.X[I - 1], Ay = Lane.Y[I - 1], Bx = Lane.X[I], By = Lane.Y[I];
                    Double Dx = Bx - Ax, Dy = By - Ay, Sq = Dx * Dx + Dy * Dy;
                    if (Sq < 1e-9) continue;
                    Double Len = Math.Sqrt(Sq);
                    for (Int32 Ex = (Int32)Math.Floor(Math.Min(Ax, Bx) - Half); Ex <= (Int32)Math.Floor(Math.Max(Ax, Bx) + Half); Ex += 1)
                    for (Int32 Ny = (Int32)Math.Floor(Math.Min(Ay, By) - Half); Ny <= (Int32)Math.Floor(Math.Max(Ay, By) + Half); Ny += 1)
                    {
                        if (!Bins.TryGetValue((Ex, Ny), out List<Int32>? L)) continue;
                        foreach (Int32 Q in L)
                        {
                            if (Stamp[Q] == Number) continue;
                            Double Vx = Px[Q] - Ax, Vy = Py[Q] - Ay, T = (Vx * Dx + Vy * Dy) / Sq;
                            // A little slack at the joints so a bend does not leave a wedge.
                            Double Slack = 0.15 / Len;
                            if (T < -Slack || T > 1 + Slack || Math.Abs(Vx * Dy - Vy * Dx) / Len > Half) continue;
                            Stamp[Q] = Number;
                            if (Lane.Cut)
                            {
                                Double Take = Math.Min(Lift, Math.Max(0, D[Q]));
                                Take = Math.Min(Take, Math.Max(0, BowlM3 - Bowl) / Area);
                                D[Q] -= Take; Bowl += Take * Area; CutM3 += Take * Area;
                                Load[Pass] = Load.GetValueOrDefault(Pass) + Take * Area;
                            }
                            else
                            {
                                Double Put = Math.Min(Lift, Math.Max(0, -D[Q]));
                                Put = Math.Min(Put, Bowl / Shrink / Area);
                                D[Q] += Put; Bowl -= Put * Area * Shrink; FillM3 += Put * Area;
                            }
                        }
                    }
                }
            }
            Undumped += Bowl;
            StringBuilder Csv = new("pass,stage,ribbon,cells,claimed,real,cutm,cutpieces" + Environment.NewLine);
            for (Int32 K = 0; K < Result.Route!.OrderedPasses.Count; K += 1)
            {
                Pass G = Result.Route.OrderedPasses[K];
                PieceCount.TryGetValue(K, out (Int32 N, Double M) Pc);
                Csv.AppendLine(FormattableString.Invariant($"{K + 1},{G.Stage},{G.RibbonOrder},{G.CutCells.Count},{G.LoadBcy:0.00},{Load.GetValueOrDefault(K) * M3_TO_CY:0.00},{Pc.M:0.0},{Pc.N}"));
            }
            File.WriteAllText(Path.Combine(OutDir, "passes.csv"), Csv.ToString());
            Double[] Loads = Load.Values.Select(V => V / BowlM3 * 100).OrderBy(V => V).ToArray();
            Double Acres = N * Area / 4046.8564224;
            Double Claimed = Result.Route!.OrderedPasses.Where(P => !P.IsDragCoverage).Sum(P => P.LoadBcy);
            StringBuilder S = new();
            void Put2(String K, Double V, String Fm = "0.0") => S.AppendLine(K + "=" + V.ToString(Fm, CultureInfo.InvariantCulture));
            Put2("acres", Acres); Put2("survey_cut_bcy", Cut0); Put2("survey_fill_bcy", Fill0);
            Put2("claimed_cut_bcy", Claimed); Put2("real_cut_bcy", CutM3 * M3_TO_CY); Put2("claimed_over_real", Claimed / Math.Max(1e-9, CutM3 * M3_TO_CY), "0.000");
            Put2("real_fill_bcy", FillM3 * M3_TO_CY); Put2("undumped_bcy", Undumped * M3_TO_CY);
            Put2("real_mean_load_pct", Loads.Length == 0 ? 0 : Loads.Average()); Put2("real_median_load_pct", Loads.Length == 0 ? 0 : Loads[Loads.Length / 2]);
            Put2("cut_lane_m", CutLen, "0"); Put2("fill_lane_m", FillLen, "0");
            Double Cl = Vol(V => Math.Max(0, V)), Fl = Vol(V => Math.Max(0, -V));
            Put2("cut_left_bcy", Cl); Put2("fill_left_bcy", Fl); Put2("cut_left_pct", 100 * Cl / Math.Max(1e-9, Cut0)); Put2("fill_left_pct", 100 * Fl / Math.Max(1e-9, Fill0));
            foreach (Double Band in new[] { 0.010, 0.025, 0.0305, 0.061, 0.0914 })
                Put2("within_" + (Band * 1000).ToString("0", CultureInfo.InvariantCulture) + "mm_pct", 100.0 * D.Count(V => Math.Abs(V) <= Band) / N);
            Put2("cut_past_25mm_bcy_per_acre", Vol(V => V > 0.025 ? V : 0) / Acres); Put2("fill_past_25mm_bcy_per_acre", Vol(V => V < -0.025 ? -V : 0) / Acres);
            Put2("rms_mm", 1000 * Math.Sqrt(D.Sum(V => V * V) / N)); Put2("worst_high_mm", 1000 * D.Max()); Put2("worst_low_mm", 1000 * D.Min());
            File.WriteAllText(Path.Combine(OutDir, "replay.txt"), S.ToString());
            using (BinaryWriter W = new(File.Create(Path.Combine(OutDir, "replay.bin"))))
                for (Int32 Q = 0; Q < N; Q += 1) { W.Write((Single)(Px[Q] - Grid.MinX)); W.Write((Single)(Py[Q] - Grid.MinY)); W.Write((Single)(D[Q] * 1000)); }
            Console.Write(S.ToString());
        }
    }
}
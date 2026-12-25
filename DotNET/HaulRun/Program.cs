using System.Diagnostics;
using System.Globalization;
using System.Text;

using HaulBuilder;

namespace HaulRun
{
    /// <summary>
    /// Plans one field from a settings file.
    /// HaulRun survey.agd [settings.json] [--out folder] [--leave-ft 33] [--stop 20] [--debug trace.txt]
    /// </summary>
    internal static class Program
    {
        private static Int32 Main(String[] Args)
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            String Out = String.Empty;
            for (Int32 I = 0; I < Args.Length; I += 1)
            {
                switch (Args[I])
                {
                    case "--out":
                        Out = Args[++I];
                        break;
                    case "--debug":
                        Options.DebugTracePath = Args[++I];
                        break;
                    case "--leave-ft":
                        Options.LeaveFieldFt = Double.Parse(Args[++I], CultureInfo.InvariantCulture);
                        break;
                    case "--pivot":
                        String[] Xy = Args[++I].Split(',');
                        Options.Pivot = new CenterPivot(Double.Parse(Xy[0], CultureInfo.InvariantCulture), Double.Parse(Xy[1], CultureInfo.InvariantCulture)) { ClearanceFt = Double.Parse(Xy[2], CultureInfo.InvariantCulture) };
                        break;
                    case "--stop":
                        Options.StopBcyPerAcre = Double.Parse(Args[++I], CultureInfo.InvariantCulture);
                        break;
                    default:
                        if (Args[I].EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                        {
                            FieldSettings.Apply(Args[I], Options);
                        }
                        else
                        {
                            Options.AgdPath = Args[I];
                        }

                        break;
                }
            }

            if (Options.AgdPath.Length == 0)
            {
                Console.Error.WriteLine("HaulRun survey.agd [settings.json] [--out folder] [--leave-ft 33] [--stop 20] [--debug trace.txt]");
                return 2;
            }

            Stopwatch Clock = Stopwatch.StartNew();
            HaulBuilderResult Result = new HaulBuilderEngine().Run(Options);
            String Summary = Result.Summary() + String.Format(CultureInfo.InvariantCulture, "Planning took    {0:F0} s", Clock.Elapsed.TotalSeconds) + Environment.NewLine;
            Console.Write(Summary);
            if (Out.Length > 0)
            {
                Directory.CreateDirectory(Out);
                File.WriteAllText(Path.Combine(Out, "summary.txt"), Summary);
                WriteRoute(Path.Combine(Out, "route.csv"), Result);
                WriteRuns(Path.Combine(Out, "runs.csv"), Result);
                WriteSurface(Path.Combine(Out, "surface.csv"), Result);
            }

            return Result.Check.Good ? 0 : 1;
        }

        private static void WriteRoute(String File, HaulBuilderResult Result)
        {
            using StreamWriter Text = new StreamWriter(File, false, Encoding.ASCII);
            Text.WriteLine("haul,phase,x,y,heading,turning,run");
            foreach (RoutePoint P in Result.Route)
            {
                Text.WriteLine(String.Format(CultureInfo.InvariantCulture, "{0},{1},{2:F3},{3:F3},{4:F2},{5},{6}", P.Haul, P.Phase, P.X, P.Y, P.HeadingDeg, P.Turning ? 1 : 0, P.Run));
            }
        }

        private static void WriteRuns(String File, HaulBuilderResult Result)
        {
            using StreamWriter Text = new StreamWriter(File, false, Encoding.ASCII);
            Text.WriteLine("run,haul,phase,bcy,width_m,surface");
            foreach (RouteRun R in Result.Runs)
            {
                Text.WriteLine(String.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3:F3},{4:F3},{5}", R.Run, R.Haul, R.Phase, R.Bcy, R.WidthM, R.Surface));
            }
        }

        private static void WriteSurface(String File, HaulBuilderResult Result)
        {
            using StreamWriter Text = new StreamWriter(File, false, Encoding.ASCII);
            Text.WriteLine("x,y,start_m,end_m,surface");
            foreach (SurfacePoint P in Result.Surface)
            {
                Text.WriteLine(String.Format(CultureInfo.InvariantCulture, "{0:F3},{1:F3},{2:F4},{3:F4},{4}", P.X, P.Y, P.StartM, P.EndM, P.Surface));
            }
        }
    }
}

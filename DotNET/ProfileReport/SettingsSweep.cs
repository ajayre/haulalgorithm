using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using HaulBuilder;

namespace ProfileReport
{
    /// <summary>
    /// Measures one public setting at a time. It assigns options and calls the
    /// existing engine. It does not change how a setting is read.
    /// </summary>
    internal static class SettingsSweep
    {
        /// <summary>JSON options for the sweep file. One object per line.</summary>
        private static readonly JsonSerializerOptions Json = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            WriteIndented = false,
        };

        /// <summary>
        /// Runs the sweep described on the command line.
        /// </summary>
        /// <param name="Args">Flags after the sweep command.</param>
        /// <returns>Zero when the baseline fingerprint matches. Two when it does not. One when the baseline throws.</returns>
        public static Int32 Run
            (
            String[] Args
            )
        {
            String Name = Required(Args, "--name");
            String Agd = Path.GetFullPath(Required(Args, "--agd"));
            String OutDir = Path.GetFullPath(Required(Args, "--out"));
            String? SettingsPath = Optional(Args, "--settings");
            String? ProfileText = Optional(Args, "--plan-profile");
            String? ExpectFingerprint = Optional(Args, "--expect-fingerprint");
            Boolean Interactions = !Has(Args, "--no-interactions");
            Int32 MaxCases = ParseInt(Optional(Args, "--max-cases"), 0);
            Int32 Top = ParseInt(Optional(Args, "--top"), 10);
            List<String> Influence = All(Args, "--from-influence");
            HashSet<String> Only = new HashSet<String>(
                Split(Optional(Args, "--only")),
                StringComparer.Ordinal);
            if (!File.Exists(Agd))
            {
                Console.Error.WriteLine("AGD not found: " + Agd);
                return 1;
            }

            PlanProfile Profile = PlanProfile.Finish;
            if (!String.IsNullOrWhiteSpace(ProfileText)
                && !Enum.TryParse(ProfileText, ignoreCase: true, out Profile))
            {
                Console.Error.WriteLine("Plan profile must be Finish or Intermediate.");
                return 1;
            }

            Directory.CreateDirectory(OutDir);
            String JsonlPath = Path.Combine(OutDir, "sweep.jsonl");
            HaulBuilderOptions Probe = Fresh(Agd, SettingsPath, Profile);
            // The probe is not planned. It only shows the values the engine would fill in.
            PlanProfilePresets.Apply(Probe);
            List<Case> Cases = Influence.Count > 0
                ? InfluenceCases(Influence, Top)
                : BuildCases(Probe, Interactions, Only);
            if (MaxCases > 0 && (Cases.Count > MaxCases))
            {
                Cases = Cases.Take(MaxCases).ToList();
            }

            Console.WriteLine("Sweep " + Name + " cases=" + Cases.Count.ToString(CultureInfo.InvariantCulture));
            SweepRow? Baseline = null;
            Int32 Exit = 0;
            using (StreamWriter Writer = new StreamWriter(JsonlPath, append: false, new UTF8Encoding(false)))
            {
                for (Int32 Index = 0; Index < Cases.Count; Index += 1)
                {
                    Case One = Cases[Index];
                    SweepRow Row = Execute(Name, Agd, SettingsPath, Profile, One);
                    if (Baseline == null)
                    {
                        Baseline = Row;
                        if (!String.IsNullOrEmpty(Row.Error))
                        {
                            Exit = 1;
                        }
                        else if (!String.IsNullOrEmpty(ExpectFingerprint)
                            && !String.Equals(Row.Fingerprint, ExpectFingerprint, StringComparison.Ordinal))
                        {
                            Console.Error.WriteLine("Baseline fingerprint mismatch.");
                            Console.Error.WriteLine("  this:   " + Row.Fingerprint);
                            Console.Error.WriteLine("  expect: " + ExpectFingerprint);
                            Exit = 2;
                        }
                    }
                    else
                    {
                        FillChange(Row, Baseline);
                    }

                    Writer.WriteLine(JsonSerializer.Serialize(Row, Json));
                    Writer.Flush();
                    Console.WriteLine(String.Format(
                        CultureInfo.InvariantCulture,
                        "{0}/{1} {2} {3} hauls={4} det={5:F3} fp={6} {7:F1}s {8}",
                        Index + 1,
                        Cases.Count,
                        One.Setting,
                        One.Label,
                        Row.Hauls,
                        Row.DeterministicHours,
                        Row.FingerprintChanged ? "changed" : "same",
                        Row.WallSeconds,
                        Row.Error ?? String.Empty));
                    if ((Baseline == Row) && (Exit != 0))
                    {
                        // A wrong baseline makes every later percent meaningless.
                        break;
                    }
                }
            }

            Console.WriteLine("Wrote " + JsonlPath);
            return Exit;
        }

        /// <summary>
        /// Builds the baseline, then one perturbation per setting, then the interaction rows.
        /// </summary>
        /// <param name="Probe">Options after the preset. Not planned.</param>
        /// <param name="Interactions">True when the combined rows are included.</param>
        /// <param name="Only">Empty, or the setting paths to keep.</param>
        /// <returns>The cases, baseline first.</returns>
        private static List<Case> BuildCases
            (
            HaulBuilderOptions Probe,
            Boolean Interactions,
            HashSet<String> Only
            )
        {
            List<Case> Cases = new List<Case>
            {
                new Case
                {
                    Setting = "(baseline)",
                    Label = "baseline",
                    Group = "baseline",
                    Note = "Settings file and plan profile, no extra assignment.",
                },
            };
            foreach (Spec Spec in Catalog())
            {
                if ((Only.Count > 0) && !Only.Contains(Spec.Path))
                {
                    continue;
                }

                foreach (Case One in Perturb(Probe, Spec))
                {
                    Cases.Add(One);
                }
            }

            if (Interactions && (Only.Count == 0))
            {
                Cases.AddRange(InteractionCases());
            }

            return Cases;
        }

        /// <summary>
        /// Picks the perturbations with the largest hour or residue move and replays those assignments.
        /// </summary>
        /// <param name="Paths">Sweep files already written for the small fields.</param>
        /// <param name="Top">How many settings to replay.</param>
        /// <returns>A baseline plus one case per chosen setting.</returns>
        private static List<Case> InfluenceCases
            (
            List<String> Paths,
            Int32 Top
            )
        {
            List<SweepRow> Rows = new List<SweepRow>();
            foreach (String Path in Paths)
            {
                foreach (String Line in File.ReadLines(Path))
                {
                    if (String.IsNullOrWhiteSpace(Line))
                    {
                        continue;
                    }

                    SweepRow? Row = JsonSerializer.Deserialize<SweepRow>(Line, Json);
                    if (Row != null)
                    {
                        Rows.Add(Row);
                    }
                }
            }

            List<Case> Cases = new List<Case>
            {
                new Case
                {
                    Setting = "(baseline)",
                    Label = "baseline",
                    Group = "baseline",
                    Note = "Settings file and plan profile, no extra assignment.",
                },
            };
            // SkipHaulPlan and SkipGuidance zero the plan. They are run switches, not the
            // influential settings this replay is choosing among.
            IEnumerable<SweepRow> Ranked = Rows
                .Where(Row => !Row.Baseline && !Row.Interaction && !Row.Skipped && String.IsNullOrEmpty(Row.Error))
                .Where(Row => (Row.Setting != "SkipHaulPlan") && (Row.Setting != "SkipGuidance"))
                .GroupBy(Row => Row.Setting, StringComparer.Ordinal)
                .Select(Group => Group.OrderByDescending(Score).First())
                .OrderByDescending(Score)
                .Take(Top);
            foreach (SweepRow Row in Ranked)
            {
                Case One = new Case
                {
                    Setting = Row.Setting,
                    Label = Row.Label,
                    Group = Row.Group,
                    Machine = Row.Machine,
                    Note = "Replayed from the small-field sweep. " + Row.Note,
                    Interaction = false,
                };
                foreach (Assignment Set in Row.Sets)
                {
                    One.Sets.Add(new Assignment { Path = Set.Path, Value = Set.Value });
                }

                Cases.Add(One);
            }

            return Cases;
        }

        /// <summary>
        /// Ranks a perturbation. Hours come first, then residue. A fingerprint change
        /// still ranks when the hours happen to match.
        /// </summary>
        /// <param name="Row">One finished perturbation.</param>
        /// <returns>A larger number for a larger effect.</returns>
        private static Double Score
            (
            SweepRow Row
            )
        {
            Double Hours = Math.Max(Math.Abs(Row.DetPct ?? 0.0), Math.Abs(Row.SchedPct ?? 0.0));
            Double Residue = Math.Abs(Row.ResiduePct ?? 0.0);
            if (Row.FingerprintChanged)
            {
                Hours = Math.Max(Hours, 0.5);
            }

            return (Hours * 1000.0) + Residue;
        }

        /// <summary>
        /// Plans one case and copies the figures the report compares.
        /// </summary>
        /// <param name="Name">Field key written on the row.</param>
        /// <param name="Agd">AGD path.</param>
        /// <param name="SettingsPath">Settings file, or null.</param>
        /// <param name="Profile">Plan profile applied before the perturbation.</param>
        /// <param name="One">The assignments for this case.</param>
        /// <returns>The measured row. Errors are stored on it.</returns>
        private static SweepRow Execute
            (
            String Name,
            String Agd,
            String? SettingsPath,
            PlanProfile Profile,
            Case One
            )
        {
            SweepRow Row = new SweepRow
            {
                Field = Name,
                Setting = One.Setting,
                Label = One.Label,
                Group = One.Group,
                Machine = One.Machine,
                Note = One.Note,
                Baseline = One.Label == "baseline",
                Interaction = One.Interaction,
                Sets = One.Sets,
            };
            if (One.Skipped)
            {
                Row.Skipped = true;
                return Row;
            }

            HaulBuilderOptions Options = Fresh(Agd, SettingsPath, Profile);
            try
            {
                foreach (Assignment Set in One.Sets)
                {
                    Assign(Options, Set.Path, Set.Value);
                }
            }
            catch (Exception Ex)
            {
                Row.Error = Trim(Ex.GetType().Name + ": " + Ex.Message);
                return Row;
            }

            Boolean PreviousThrow = DrivabilityCheck.ThrowOnViolation;
            Boolean PreviousCycle = CycleCheck.ThrowOnViolation;
            DrivabilityCheck.ThrowOnViolation = false;
            CycleCheck.ThrowOnViolation = false;
            System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                HaulBuilderResult Result = new HaulBuilderEngine().Run(Options);
                Clock.Stop();
                Row.WallSeconds = Clock.Elapsed.TotalSeconds;
                Row.Fingerprint = Result.PlanFingerprint ?? String.Empty;
                Row.Hauls = Result.Route?.OrderedPasses?.Count ?? 0;
                Row.DrivabilityWarnings = Result.DrivabilityIssues?.Count ?? 0;
                Row.CycleViolations = Result.CycleViolations?.Count ?? 0;
                if (Result.Metrics != null)
                {
                    Row.DeterministicHours = Result.Metrics.DeterministicHours;
                    Row.ScheduledHours = Result.Metrics.ScheduledHours;
                }

                if (Result.DieselEstimate != null)
                {
                    Row.DieselCost = Result.DieselEstimate.TotalCost;
                }

                if (Result.EndSurface != null)
                {
                    Row.ResidueBcy = Result.EndSurface.ResidueBeyondToleranceBcy;
                    Row.RoughnessMm = Result.EndSurface.RoughnessMm;
                }

                Row.GuidedCutBcy = Result.GuidedCutBcy;
            }
            catch (Exception Ex)
            {
                Clock.Stop();
                Row.WallSeconds = Clock.Elapsed.TotalSeconds;
                Row.Error = Trim(Ex.GetType().Name + ": " + Ex.Message);
            }
            finally
            {
                DrivabilityCheck.ThrowOnViolation = PreviousThrow;
                CycleCheck.ThrowOnViolation = PreviousCycle;
            }

            return Row;
        }

        /// <summary>
        /// Fills the percent columns from the baseline row.
        /// A zero baseline stays a zero percent when the value is still zero, and is left blank when it is not.
        /// </summary>
        /// <param name="Row">The perturbation.</param>
        /// <param name="Baseline">The unperturbed row for this field.</param>
        private static void FillChange
            (
            SweepRow Row,
            SweepRow Baseline
            )
        {
            Row.FingerprintChanged = !String.IsNullOrEmpty(Row.Fingerprint)
                && !String.Equals(Row.Fingerprint, Baseline.Fingerprint, StringComparison.Ordinal);
            if (Row.Skipped || !String.IsNullOrEmpty(Row.Error))
            {
                return;
            }

            Row.HaulPct = Percent(Row.Hauls, Baseline.Hauls);
            Row.DetPct = Percent(Row.DeterministicHours, Baseline.DeterministicHours);
            Row.SchedPct = Percent(Row.ScheduledHours, Baseline.ScheduledHours);
            Row.DieselPct = Percent(Row.DieselCost, Baseline.DieselCost);
            Row.GuidedPct = Percent(Row.GuidedCutBcy, Baseline.GuidedCutBcy);
            Row.ResiduePct = Percent(Row.ResidueBcy, Baseline.ResidueBcy);
            Row.RoughnessPct = Percent(Row.RoughnessMm, Baseline.RoughnessMm);
            Row.WarningDelta = Row.DrivabilityWarnings - Baseline.DrivabilityWarnings;
            Row.CycleDelta = Row.CycleViolations - Baseline.CycleViolations;
        }

        /// <summary>
        /// Percent change from the baseline. Blank when the baseline is zero and this value is not.
        /// </summary>
        /// <param name="Value">The perturbed figure.</param>
        /// <param name="Baseline">The baseline figure.</param>
        /// <returns>The percent, or null when a percent of zero is not defined.</returns>
        private static Double? Percent
            (
            Double Value,
            Double Baseline
            )
        {
            if (Math.Abs(Baseline) < 1e-9)
            {
                return Math.Abs(Value) < 1e-9 ? 0.0 : null;
            }

            return ((Value - Baseline) / Math.Abs(Baseline)) * 100.0;
        }

        /// <summary>
        /// Builds a fresh option object the same way the reference runs do.
        /// Tracing and the predicted-surface file stay off so the sweep does not write those artefacts.
        /// </summary>
        /// <param name="Agd">AGD path.</param>
        /// <param name="SettingsPath">Settings file, or null for library defaults plus the profile.</param>
        /// <param name="Profile">Finish or Intermediate.</param>
        /// <returns>Options before the one perturbation.</returns>
        private static HaulBuilderOptions Fresh
            (
            String Agd,
            String? SettingsPath,
            PlanProfile Profile
            )
        {
            HaulBuilderOptions Options = new HaulBuilderOptions
            {
                AgdPath = Agd,
                EnableDebugTrace = false,
                PredictedSurfaceAgdPath = String.Empty,
            };
            if (!String.IsNullOrWhiteSpace(SettingsPath))
            {
                FieldSettings.Load(Path.GetFullPath(SettingsPath)).Apply(Options);
            }

            Options.PlanProfile = Profile;
            return Options;
        }

        /// <summary>
        /// Writes one public property. A dotted path walks into a nested group.
        /// </summary>
        /// <param name="Options">The options for this case.</param>
        /// <param name="Path">Property path, such as <c>Optimization.MinTripLoadPct</c>.</param>
        /// <param name="Value">Invariant text. <c>null</c> clears a nullable value.</param>
        private static void Assign
            (
            HaulBuilderOptions Options,
            String Path,
            String Value
            )
        {
            String[] Parts = Path.Split('.');
            Object Target = Options;
            for (Int32 Index = 0; Index < Parts.Length - 1; Index += 1)
            {
                System.Reflection.PropertyInfo? Step = Target.GetType().GetProperty(Parts[Index]);
                if (Step == null)
                {
                    throw new InvalidOperationException("No property " + Parts[Index] + " on " + Path);
                }

                Object? Next = Step.GetValue(Target);
                if (Next == null)
                {
                    throw new InvalidOperationException("Null group " + Parts[Index]);
                }

                Target = Next;
            }

            System.Reflection.PropertyInfo? Property = Target.GetType().GetProperty(Parts[Parts.Length - 1]);
            if (Property == null)
            {
                throw new InvalidOperationException("No property " + Path);
            }

            Property.SetValue(Target, ConvertValue(Value, Property.PropertyType));
        }

        /// <summary>
        /// Reads one public property back, for the baseline value the perturbation is taken from.
        /// </summary>
        /// <param name="Options">The probe, after the preset.</param>
        /// <param name="Path">Property path.</param>
        /// <returns>The stored value. Null when the property is unset.</returns>
        private static Object? Read
            (
            HaulBuilderOptions Options,
            String Path
            )
        {
            String[] Parts = Path.Split('.');
            Object Target = Options;
            for (Int32 Index = 0; Index < Parts.Length - 1; Index += 1)
            {
                System.Reflection.PropertyInfo Step = Target.GetType().GetProperty(Parts[Index])
                    ?? throw new InvalidOperationException("No property " + Path);
                Target = Step.GetValue(Target) ?? throw new InvalidOperationException("Null group " + Path);
            }

            System.Reflection.PropertyInfo Property = Target.GetType().GetProperty(Parts[Parts.Length - 1])
                ?? throw new InvalidOperationException("No property " + Path);
            return Property.GetValue(Target);
        }

        /// <summary>
        /// Converts the sweep text into the property's type.
        /// </summary>
        /// <param name="Value">Invariant text.</param>
        /// <param name="Type">The property type, possibly nullable.</param>
        /// <returns>The value to assign.</returns>
        private static Object? ConvertValue
            (
            String Value,
            Type Type
            )
        {
            Type Underlying = Nullable.GetUnderlyingType(Type) ?? Type;
            if (String.Equals(Value, "null", StringComparison.Ordinal))
            {
                return null;
            }

            if (Underlying == typeof(Double))
            {
                return Double.Parse(Value, CultureInfo.InvariantCulture);
            }

            if (Underlying == typeof(Int32))
            {
                return Int32.Parse(Value, CultureInfo.InvariantCulture);
            }

            if (Underlying == typeof(Boolean))
            {
                return Boolean.Parse(Value);
            }

            if (Underlying.IsEnum)
            {
                return Enum.Parse(Underlying, Value, ignoreCase: true);
            }

            if (Underlying == typeof(String))
            {
                return Value;
            }

            throw new InvalidOperationException("Unsupported type " + Type.FullName);
        }

        /// <summary>
        /// Builds the legal perturbations for one setting from the probed baseline.
        /// </summary>
        /// <param name="Probe">Options after the preset.</param>
        /// <param name="Spec">How this setting is moved.</param>
        /// <returns>One case per value. A skipped case is recorded when no legal value exists.</returns>
        private static List<Case> Perturb
            (
            HaulBuilderOptions Probe,
            Spec Spec
            )
        {
            Object? Stored = Read(Probe, Spec.Path);
            String Shown = Format(Stored);
            List<(String Label, String Value, String Note)> Values = ValuesFor(Probe, Spec, Stored, Shown);
            List<Case> Cases = new List<Case>();
            if (Values.Count == 0)
            {
                Cases.Add(new Case
                {
                    Setting = Spec.Path,
                    Label = "not-run",
                    Group = Spec.Group,
                    Machine = Spec.Machine,
                    Note = "No legal perturbation from baseline " + Shown + ". " + Spec.Note,
                    Skipped = true,
                });
                return Cases;
            }

            foreach ((String Label, String Value, String Note) in Values)
            {
                Cases.Add(new Case
                {
                    Setting = Spec.Path,
                    Label = Label,
                    Group = Spec.Group,
                    Machine = Spec.Machine,
                    Note = Note,
                    Sets = new List<Assignment>
                    {
                        new Assignment { Path = Spec.Path, Value = Value },
                    },
                });
            }

            return Cases;
        }

        /// <summary>
        /// Chooses the numbers or names for one setting.
        /// Zero and null baselines use the physical stand-in named on the spec, because half of zero is still zero.
        /// </summary>
        /// <param name="Probe">Options after the preset. Equipment length and turning diameter come from here.</param>
        /// <param name="Spec">How this setting is moved.</param>
        /// <param name="Stored">The value on the probe.</param>
        /// <param name="Shown">That value as text.</param>
        /// <returns>Label, assigned text, and the note for the row.</returns>
        private static List<(String Label, String Value, String Note)> ValuesFor
            (
            HaulBuilderOptions Probe,
            Spec Spec,
            Object? Stored,
            String Shown
            )
        {
            List<(String Label, String Value, String Note)> Values =
                new List<(String Label, String Value, String Note)>();
            if (Spec.Kind == "Bool")
            {
                Boolean Current = Stored is Boolean Flag && Flag;
                Values.Add(("flip", Current ? "false" : "true", "Flipped from " + Shown + ". " + Spec.Note));
                return Values;
            }

            if ((Spec.Kind == "Enum") || (Spec.Kind == "String"))
            {
                foreach (String Name in Spec.Names)
                {
                    if (String.Equals(Name, Shown, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    Values.Add((Name, Name, "Baseline " + Shown + ". " + Spec.Note));
                }

                return Values;
            }

            if (Spec.Kind == "Entry")
            {
                Double? Feet = Stored as Double?;
                Double Basis = Feet ?? Probe.EquipmentLengthFt;
                String Why = Feet.HasValue
                    ? "Baseline entry " + Format(Basis) + " ft."
                    : "Unset entry means the equipment length, " + Format(Basis) + " ft.";
                AddRelative(Values, Basis, Spec, Why);
                return Values;
            }

            if (Spec.Kind == "Exit")
            {
                Double? Feet = Stored as Double?;
                if (!Feet.HasValue)
                {
                    AddRelative(Values, Probe.EquipmentLengthFt, Spec,
                        "Unset exit means the equipment length, " + Format(Probe.EquipmentLengthFt) + " ft.");
                    return Values;
                }

                if (Math.Abs(Feet.Value) < 1e-9)
                {
                    AddFixed(Values, Spec.Fixed, "Exit baseline is 0. These lengths were used instead of ±50% of zero. " + Spec.Note);
                    return Values;
                }

                AddRelative(Values, Feet.Value, Spec, "Baseline exit " + Format(Feet.Value) + " ft.");
                return Values;
            }

            if (Spec.Kind == "HalfEquipment")
            {
                Double StoredFeet = Convert.ToDouble(Stored, CultureInfo.InvariantCulture);
                if (StoredFeet <= 0.0)
                {
                    Double Half = Probe.EquipmentLengthFt * 0.5;
                    AddRelative(Values, Half, Spec,
                        "Stored 0 means half the equipment length, " + Format(Half) + " ft. That length was perturbed. " + Spec.Note);
                    return Values;
                }

                AddRelative(Values, StoredFeet, Spec, "Baseline " + Shown + ". " + Spec.Note);
                return Values;
            }

            if (Spec.Kind == "TwiceDiameter")
            {
                Double StoredFeet = Convert.ToDouble(Stored, CultureInfo.InvariantCulture);
                if (StoredFeet <= 0.0)
                {
                    Double Reach = 2.0 * Probe.MinimumTurningDiameterFt;
                    AddRelative(Values, Reach, Spec,
                        "Stored 0 means twice the turning diameter, " + Format(Reach) + " ft. That reach was perturbed. " + Spec.Note);
                    return Values;
                }

                AddRelative(Values, StoredFeet, Spec, "Baseline " + Shown + ". " + Spec.Note);
                return Values;
            }

            if (Spec.Kind == "NullFixed")
            {
                if (Stored == null)
                {
                    AddFixed(Values, Spec.Fixed, "Baseline is unset. " + Spec.Note);
                    return Values;
                }

                AddRelative(Values, Convert.ToDouble(Stored, CultureInfo.InvariantCulture), Spec, "Baseline " + Shown + ". " + Spec.Note);
                return Values;
            }

            if (Spec.Kind == "NullEffective")
            {
                if (Stored == null)
                {
                    AddRelative(Values, Spec.Effective, Spec,
                        "Unset means " + Format(Spec.Effective) + ". That value was perturbed. " + Spec.Note);
                    return Values;
                }

                AddRelative(Values, Convert.ToDouble(Stored, CultureInfo.InvariantCulture), Spec, "Baseline " + Shown + ". " + Spec.Note);
                return Values;
            }

            Double Number = Convert.ToDouble(Stored, CultureInfo.InvariantCulture);
            if ((Spec.Kind == "ZeroFixed") && (Math.Abs(Number) < 1e-12))
            {
                AddFixed(Values, Spec.Fixed, "Baseline is 0. " + Spec.Note);
                return Values;
            }

            AddRelative(Values, Number, Spec, "Baseline " + Shown + ". " + Spec.Note);
            if (Spec.AlsoZero && (Math.Abs(Number) > 1e-12))
            {
                Values.Add(("zero", "0", "Zero is a documented off or alias. Baseline " + Shown + ". " + Spec.Note));
            }

            return Values;
        }

        /// <summary>
        /// Adds the −50% and +50% values that survive the legal range.
        /// Integers round half away from zero. A value that lands on the baseline is not run again.
        /// </summary>
        /// <param name="Values">The list being built.</param>
        /// <param name="Basis">The number ±50% is taken from. This may be an effective stand-in, not the stored zero.</param>
        /// <param name="Spec">Clamp and integer rules.</param>
        /// <param name="Why">The note that explains the basis.</param>
        private static void AddRelative
            (
            List<(String Label, String Value, String Note)> Values,
            Double Basis,
            Spec Spec,
            String Why
            )
        {
            AddOne(Values, "-50%", Basis * 0.5, Basis, Spec, Why);
            AddOne(Values, "+50%", Basis * 1.5, Basis, Spec, Why);
        }

        /// <summary>
        /// Adds one side when the clamped value is legal and different from the basis.
        /// </summary>
        /// <param name="Values">The list being built.</param>
        /// <param name="Label">Which side.</param>
        /// <param name="Raw">The unclamped perturbation.</param>
        /// <param name="Basis">The number it must differ from.</param>
        /// <param name="Spec">Clamp and integer rules.</param>
        /// <param name="Why">The note that explains the basis.</param>
        private static void AddOne
            (
            List<(String Label, String Value, String Note)> Values,
            String Label,
            Double Raw,
            Double Basis,
            Spec Spec,
            String Why
            )
        {
            Double Value = Raw;
            String Clamp = String.Empty;
            if (Spec.Integer)
            {
                Value = Math.Round(Value, MidpointRounding.AwayFromZero);
            }

            if (Value < Spec.Min)
            {
                Clamp = " Clamped from " + Format(Value) + " to " + Format(Spec.Min) + ".";
                Value = Spec.Min;
            }

            if (Value > Spec.Max)
            {
                Clamp = " Clamped from " + Format(Raw) + " to " + Format(Spec.Max) + ".";
                Value = Spec.Max;
            }

            if (Spec.Integer)
            {
                Value = Math.Round(Value, MidpointRounding.AwayFromZero);
            }

            if (Math.Abs(Value - Basis) < 1e-9)
            {
                return;
            }

            String Text = Spec.Integer
                ? ((Int32)Value).ToString(CultureInfo.InvariantCulture)
                : Value.ToString("G17", CultureInfo.InvariantCulture);
            Values.Add((Label, Text, Why + Clamp));
        }

        /// <summary>
        /// Adds the named stand-in values for a zero or unset baseline.
        /// </summary>
        /// <param name="Values">The list being built.</param>
        /// <param name="Fixed">The stand-in numbers.</param>
        /// <param name="Why">Why ±50% was not used.</param>
        private static void AddFixed
            (
            List<(String Label, String Value, String Note)> Values,
            Double[] Fixed,
            String Why
            )
        {
            foreach (Double Value in Fixed)
            {
                Values.Add((
                    Format(Value),
                    Value.ToString("G17", CultureInfo.InvariantCulture),
                    Why));
            }
        }

        /// <summary>
        /// Combined rows. Each one is a setting that the one-at-a-time sweep leaves unread
        /// because another setting has it switched off.
        /// </summary>
        /// <returns>The interaction cases.</returns>
        private static List<Case> InteractionCases
            (
            )
        {
            List<Case> Cases = new List<Case>();
            AddInteraction(Cases, "interaction exchange rounds",
                "Multi-route exchange is off, so its round count is not read. This turns the exchange on and sets the rounds.",
                ("Optimization.EnableMultiRouteExchange", "true"),
                ("Optimization.MultiRouteExchangeRounds", "1"));
            AddInteraction(Cases, "interaction exchange rounds",
                "Multi-route exchange is off, so its round count is not read. This turns the exchange on and sets the rounds.",
                ("Optimization.EnableMultiRouteExchange", "true"),
                ("Optimization.MultiRouteExchangeRounds", "3"));
            AddInteraction(Cases, "interaction exchange improvement",
                "Multi-route exchange is off, so its improvement gate is not read. This turns the exchange on and sets the gate.",
                ("Optimization.EnableMultiRouteExchange", "true"),
                ("Optimization.MultiRouteExchangeMinimumImprovementM", "0.5"));
            AddInteraction(Cases, "interaction exchange improvement",
                "Multi-route exchange is off, so its improvement gate is not read. This turns the exchange on and sets the gate.",
                ("Optimization.EnableMultiRouteExchange", "true"),
                ("Optimization.MultiRouteExchangeMinimumImprovementM", "1.5"));
            AddInteraction(Cases, "interaction cycle candidates",
                "Cycle-chain optimisation is off, so its candidate count is not read. This turns it on and sets the count.",
                ("Optimization.EnableCycleChainOptimization", "true"),
                ("Optimization.CycleChainCandidatesPerRoute", "2"));
            AddInteraction(Cases, "interaction cycle improvement",
                "Cycle-chain optimisation is off, so its improvement gate is not read. This turns it on and sets the gate.",
                ("Optimization.EnableCycleChainOptimization", "true"),
                ("Optimization.CycleChainMinimumImprovementSeconds", "0.125"));
            AddInteraction(Cases, "interaction cycle improvement",
                "Cycle-chain optimisation is off, so its improvement gate is not read. This turns it on and sets the gate.",
                ("Optimization.EnableCycleChainOptimization", "true"),
                ("Optimization.CycleChainMinimumImprovementSeconds", "0.375"));
            AddInteraction(Cases, "interaction floor and sweep",
                "Publish floor 0.25 and residue sweep on, assigned together. On Intermediate this is the preset written explicitly.",
                ("MinTripLoadPct", "0.25"),
                ("ResidueSweep", "true"));
            AddInteraction(Cases, "interaction fraction and window",
                "Load fraction 0 keeps the flow ribbon, so the cluster window should not be read. The window is 10 beside that zero.",
                ("Optimization.ClusterModeLoadFraction", "0"),
                ("Optimization.ClusterModeAverageWindow", "10"));
            AddInteraction(Cases, "interaction mode and entry",
                "Join1m with an explicit 43 ft entry. The explicit entry wins. The exit still follows the mode.",
                ("LineupMode", "Join1m"),
                ("EntryLineupFt", "43"));
            AddInteraction(Cases, "interaction work length off",
                "Minimum work length 10 ft while the switch is off. The length is ignored in that state.",
                ("EnableMinimumWorkLength", "false"),
                ("MinimumWorkLengthFt", "10"));
            return Cases;
        }

        /// <summary>
        /// Adds one interaction case.
        /// </summary>
        /// <param name="Cases">The list being built.</param>
        /// <param name="Setting">Short name for the pair.</param>
        /// <param name="Note">Why the two assignments are together.</param>
        /// <param name="Sets">Path and value pairs.</param>
        private static void AddInteraction
            (
            List<Case> Cases,
            String Setting,
            String Note,
            params (String Path, String Value)[] Sets
            )
        {
            Case One = new Case
            {
                Setting = Setting,
                Label = "interaction",
                Group = "interaction",
                Note = Note,
                Interaction = true,
            };
            foreach ((String Path, String Value) in Sets)
            {
                One.Sets.Add(new Assignment { Path = Path, Value = Value });
            }

            Cases.Add(One);
        }

        /// <summary>
        /// The settings that can change the plan, the hours, or the diesel figure.
        /// Pivot and ponding are not here. Image renders are not here.
        /// </summary>
        /// <returns>The catalogue, in the order the sweep runs.</returns>
        private static List<Spec> Catalog
            (
            )
        {
            List<Spec> Specs = new List<Spec>();
            void Add(String Path, String Group, Boolean Machine, String Kind,
                Double Min = Double.NegativeInfinity, Double Max = Double.PositiveInfinity,
                Boolean Integer = false, Double[]? Fixed = null, String[]? Names = null,
                Boolean AlsoZero = false, Double Effective = 0.0, String Note = "")
            {
                Specs.Add(new Spec
                {
                    Path = Path,
                    Group = Group,
                    Machine = Machine,
                    Kind = Kind,
                    Min = Min,
                    Max = Max,
                    Integer = Integer,
                    Fixed = Fixed ?? Array.Empty<Double>(),
                    Names = Names ?? Array.Empty<String>(),
                    AlsoZero = AlsoZero,
                    Effective = Effective,
                    Note = Note,
                });
            }

            // Field and plan. Zeros use a physical stand-in, named in the note.
            Add("GridSizeFt", "field/design", false, "Relative", Min: 0.01, Note: "Grid spacing.");
            Add("ToleranceMm", "field/design", false, "Relative", Min: 0.0, Note: "Finish tolerance. The settings file sets this field.");
            Add("PlanProfile", "plan goal", false, "Enum", Names: new[] { "Finish", "Intermediate" },
                Note: "The preset writes several options at once.");
            Add("GradeToleranceMm", "plan goal", false, "ZeroFixed", Min: 0.0, Fixed: new[] { 25.0, 50.0 },
                Note: "0 is off. 25 mm and 50 mm were used on a zero baseline. A non-zero baseline uses ±50%.");
            Add("MinTripLoadPct", "plan goal", false, "ZeroFixed", Min: 0.0, Max: 1.0, AlsoZero: true,
                Fixed: new[] { 0.15, 0.25 },
                Note: "Publish floor. 0 is off. Not Optimization.MinTripLoadPct.");
            Add("ResidueSweep", "plan goal", false, "Bool", Note: "Packs leftover scraper-depth cells after the floor.");
            Add("MaxBladeUpTransitM", "plan goal", false, "ZeroFixed", Min: 0.0, Fixed: new[] { 30.0, 60.0 },
                Note: "0 is off (unlimited). 30 m and 60 m were used.");
            Add("LineupMode", "plan goal", false, "Enum", Names: new[] { "Current", "Join1m" },
                Note: "Join1m is 1 m in and no exit, unless an explicit length wins.");
            Add("EntryLineupFt", "machine", true, "Entry", Min: LineupLengths.MIN_ENTRY_FT,
                Note: "Lineup length. The shortest legal entry is 3.28 ft.");
            Add("ExitStraightFt", "machine", true, "Exit", Min: 0.0, Fixed: new[] { 10.0, 43.0 },
                Note: "Lineup length. A zero baseline uses 10 ft and 43 ft.");
            Add("Guidance.AllowLeaveField", "plan goal", false, "Bool", Note: "The Area C and Area B settings files set this true.");

            // Rig. The brief calls these machine inputs.
            Add("ScraperCapacityLcy", "machine", true, "Relative", Min: 0.01, Note: "Bowl, loose cubic yards.");
            Add("SwellFactor", "machine", true, "Relative", Min: 0.01, Note: "LCY per BCY.");
            Add("CutFillRatio", "machine", true, "Relative", Min: 0.01, Note: "Bank cut per bank fill.");
            Add("MaxDepthMm", "machine", true, "Relative", Min: 0.01, Note: "Deepest cut or fill in one pass. The settings file sets this field.");
            Add("BladeWidthMm", "machine", true, "Relative", Min: 0.01, Note: "Blade width.");
            Add("CutSpeedMph", "machine", true, "Relative", Min: 0.01, Note: "Cut speed.");
            Add("LoadedTravelSpeedMph", "machine", true, "Relative", Min: 0.01, Note: "Loaded travel speed.");
            Add("FillSpeedMph", "machine", true, "Relative", Min: 0.01, Note: "Fill speed.");
            Add("UnloadedTravelSpeedMph", "machine", true, "Relative", Min: 0.01, Note: "Empty return speed.");
            Add("AccelerationTimeS", "machine", true, "Relative", Min: 0.01, Note: "Acceleration time.");
            Add("DecelerationTimeS", "machine", true, "Relative", Min: 0.01, Note: "Deceleration time.");
            Add("TurnSpeedMph", "machine", true, "Relative", Min: 0.01, Note: "Turn speed used by route order and production guidance.");
            Add("GradeSpeedMph", "machine", true, "Relative", Min: 0.01, Note: "Grade-return speed of the production guidance planner.");
            Add("MinimumTurningDiameterFt", "machine", true, "Relative", Min: 0.01, Note: "Turning diameter.");
            Add("EquipmentLengthFt", "machine", true, "Relative", Min: 0.01, Note: "Tractor and scraper length. An unset lineup uses this.");
            Add("EquipmentWidthFt", "machine", true, "Relative", Min: 0.01, Note: "Width used to buffer obstacles.");
            Add("FieldEfficiency", "plan goal", false, "Relative", Min: 0.01, Max: 1.0,
                Note: "Scheduled hours divide by this. Values above 1 are rejected, so +50% of 0.8 is clamped to 1.");

            // Guidance geometry and the work-length rule.
            Add("MinimumWorkLengthFt", "guidance details", false, "HalfEquipment", Min: 0.0,
                Note: "0 means half the equipment length while the switch is on.");
            Add("EnableMinimumWorkLength", "guidance details", false, "Bool",
                Note: "Off keeps every coverage run, however short.");
            Add("WaypointTurnThresholdDeg", "guidance details", false, "Relative", Min: 0.0, Max: 180.0,
                Note: "Heading change counted as a turn.");
            Add("Guidance.ShortJointRadii", "guidance details", false, "Relative", Min: 0.0);
            Add("Guidance.ConnectorTieFraction", "guidance details", false, "Relative", Min: 0.0);
            Add("Guidance.ConnectorTieRadii", "guidance details", false, "Relative", Min: 0.0);
            Add("Guidance.SteerHeadingDeg", "guidance details", false, "Relative", Min: 0.0, Max: 180.0);
            Add("Guidance.MaxCorrectingLines", "guidance details", false, "Relative", Integer: true, Min: 1.0);
            Add("Guidance.LeftoverRatio", "guidance details", false, "Relative", Min: 0.01);
            Add("Guidance.MergeRouteRadii", "guidance details", false, "Relative", Min: 0.0);
            Add("Guidance.EndFragmentSpanRadii", "guidance details", false, "Relative", Min: 0.0);
            Add("Guidance.EndFragmentGapRadii", "guidance details", false, "Relative", Min: 0.0);
            Add("Guidance.NearEmptyRadii", "guidance details", false, "Relative", Min: 0.0);
            Add("Guidance.NearEmptyBowlFraction", "guidance details", false, "Relative", Min: 0.0, Max: 1.0);
            Add("Guidance.ArcSpeedMph", "machine", true, "Relative", Min: 0.01, Note: "Dubins arc speed. Separate from TurnSpeedMph.");
            Add("Guidance.GradeLaneSpeedMph", "machine", true, "Relative", Min: 0.01, Note: "Grade-lane speed. Separate from GradeSpeedMph.");

            // Optimiser. Several of these are unread while their switch is off.
            Add("Optimization.EnableRouteConsolidation", "advanced optimisation", false, "Bool");
            Add("Optimization.RouteConsolidationGroupSize", "advanced optimisation", false, "Relative", Integer: true, Min: 1.0);
            Add("Optimization.RouteConsolidationMaximumCycles", "advanced optimisation", false, "Relative", Integer: true, Min: 1.0);
            Add("Optimization.PairRefinementRounds", "advanced optimisation", false, "Relative", Integer: true, Min: 0.0, AlsoZero: true,
                Note: "Zero skips refinement on a plan that is not already a ribbon.");
            Add("Optimization.EnableMultiRouteExchange", "advanced optimisation", false, "Bool",
                Note: "Off at the default, so the exchange counts below are not read until this is on.");
            Add("Optimization.MultiRouteExchangeRounds", "advanced optimisation", false, "Relative", Integer: true, Min: 1.0);
            Add("Optimization.MultiRouteExchangeGroupSize", "advanced optimisation", false, "Relative", Integer: true, Min: 1.0);
            Add("Optimization.MultiRouteExchangeMaximumGroups", "advanced optimisation", false, "Relative", Integer: true, Min: 1.0);
            Add("Optimization.MultiRouteExchangeMinimumImprovementM", "advanced optimisation", false, "Relative", Min: 0.0);
            Add("Optimization.EnableCycleChainOptimization", "advanced optimisation", false, "Bool",
                Note: "Off at the default, so the chain counts below are not read until this is on.");
            Add("Optimization.CycleChainRounds", "advanced optimisation", false, "Relative", Integer: true, Min: 1.0);
            Add("Optimization.CycleChainCandidatesPerRoute", "advanced optimisation", false, "Relative", Integer: true, Min: 1.0);
            Add("Optimization.CycleChainMinimumImprovementSeconds", "advanced optimisation", false, "Relative", Min: 0.0);
            Add("Optimization.RouteReorderWindow", "advanced optimisation", false, "Relative", Integer: true, Min: 0.0, AlsoZero: true,
                Note: "Zero disables relocation.");
            Add("Optimization.EnableEarlyFullStripBanding", "advanced optimisation", false, "Bool");
            Add("Optimization.OptimizeRouteOrderByDistance", "advanced optimisation", false, "Bool");
            Add("Optimization.ClusterModeAverageWindow", "advanced optimisation", false, "Relative", Integer: true, Min: 1.0,
                Note: "Validation rejects a window below 1, so the documented zero is not a legal value.");
            Add("Optimization.ClusterModeLoadFraction", "advanced optimisation", false, "Relative", Min: 0.0, Max: 1.0, AlsoZero: true,
                Note: "Zero keeps hauling on the flow ribbon.");
            Add("Optimization.MinTripLoadPct", "advanced optimisation", false, "Relative", Min: 0.0, Max: 1.0,
                Note: "Top-up threshold. Not the publish floor.");
            Add("Optimization.MultiPassReachFt", "advanced optimisation", false, "TwiceDiameter", Min: 0.0,
                Note: "0 means twice the turning diameter.");
            Add("Optimization.BulkMaxDepthPerPassFt", "advanced optimisation", false, "ZeroFixed", Min: 0.0, Fixed: new[] { 0.1, 0.3 },
                Note: "0 keeps the grid depth cap. 0.1 ft and 0.3 ft were used.");
            Add("Optimization.MaxFragmentsPerTrip", "advanced optimisation", false, "Relative", Integer: true, Min: 1.0,
                Note: "Validation rejects a count below 1, so the fallback in SmallLoadRules is not reached.");
            Add("Optimization.MaxCleanupSweeps", "advanced optimisation", false, "Relative", Integer: true, Min: 0.0, AlsoZero: true,
                Note: "Zero sends every leftover cell to finishing.");
            Add("Optimization.LandPlaneMaxMoveMm", "advanced optimisation", false, "Relative", Min: 0.0, AlsoZero: true,
                Note: "Zero uses the 25 mm default, so it is an alias of the baseline.");

            // Roads and pads. These fields have no road and no pad, so a reader that needs one stays idle.
            Add("RoadNrcsMinRoadbedFt", "roads and pads", false, "Relative", Min: 0.01);
            Add("RoadMinLanes", "roads and pads", false, "Relative", Integer: true, Min: 1.0);
            Add("RoadHeightFt", "roads and pads", false, "Relative", Min: 0.0);
            Add("RoadSideSlope", "roads and pads", false, "Relative", Min: 0.01);
            Add("RoadCrossSlopePct", "roads and pads", false, "Relative", Min: 0.0);
            Add("RoadMaxGradePct", "roads and pads", false, "Relative", Min: 0.0);
            Add("PadDesignTurnRadiusFt", "roads and pads", false, "Relative", Min: 0.01);
            Add("PadClearanceFt", "roads and pads", false, "Relative", Min: 0.0);
            Add("PadExclusionRadiusFt", "roads and pads", false, "Relative", Min: 0.0);
            Add("PadSlopeAwayPct", "roads and pads", false, "Relative", Min: 0.0);
            Add("PadSideSlope", "roads and pads", false, "Relative", Min: 0.01);
            Add("BladeShapingHoursPerFt", "roads and pads", false, "ZeroFixed", Min: 0.0, Fixed: new[] { 0.01, 0.05 },
                Note: "0 until a measured rate is known. 0.01 and 0.05 hours per foot were used.");
            Add("BladeShapingHoursPerPad", "roads and pads", false, "ZeroFixed", Min: 0.0, Fixed: new[] { 0.25, 1.0 },
                Note: "0 until a measured rate is known. 0.25 h and 1 h per pad were used.");
            Add("RoadMinTripLoadPct", "roads and pads", false, "Relative", Min: 0.0, Max: 1.0);
            Add("RoadBladeMoveMaxFt", "roads and pads", false, "Relative", Min: 0.0);
            Add("ReserveMaxDepthFt", "roads and pads", false, "Relative", Min: 0.0);

            // Reports, zones, and the two run switches. PNG renders are not swept.
            Add("PixelsPerCell", "reports/output", false, "Relative", Integer: true, Min: 1.0);
            Add("FlowArrowStrideCells", "reports/output", false, "Relative", Integer: true, Min: 0.0, AlsoZero: true,
                Note: "Zero disables flow arrows.");
            Add("ZoneCount", "reports/output", false, "Relative", Integer: true, Min: 0.0, AlsoZero: true,
                Note: "Zero disables zones.");
            Add("RandomSeed", "reports/output", false, "Relative", Integer: true, Note: "Seed for zones and random renders.");
            Add("IncludeCutFillPairCsv", "reports/output", false, "Bool");
            Add("IncludeGuidanceCsv", "reports/output", false, "Bool", Note: "The settings files set this false.");
            Add("AnimationStride", "reports/output", false, "Relative", Integer: true, Min: 1.0);
            Add("AnimationPixelsPerCell", "reports/output", false, "Relative", Integer: true, Min: 1.0);
            Add("AnimationMode", "reports/output", false, "String", Names: new[] { "cutfill", "topology" });
            Add("SkipHaulPlan", "debug", false, "Bool", Note: "Skips the haul plan.");
            Add("SkipGuidance", "debug", false, "Bool", Note: "Skips exact guidance. Hours then use the time-model estimate.");

            // Diesel. Prices are rig inputs. The other fields change the fuel figure, not the haul list.
            Add("Diesel.MaxFuelGalPerHour", "machine", true, "Relative", Min: 0.01, Note: "Diesel price inputs are rig description.");
            Add("Diesel.MaxDrawbarHp", "machine", true, "Relative", Min: 0.01);
            Add("Diesel.PricePerGallon", "machine", true, "Relative", Min: 0.0, Note: "Diesel price.");
            Add("Diesel.EmptyRigWeightLb", "machine", true, "NullFixed", Fixed: new[] { 40000.0, 80000.0 },
                Note: "Unset. 40000 lb and 80000 lb were used. A weight lets haul and return load factors be calculated.");
            Add("Diesel.LoadFactorLoad", "machine", true, "NullFixed", Min: 0.0, Max: 1.0, Fixed: new[] { 0.5, 1.0 },
                Note: "Unset means full load. Overrides must sit in 0 to 1.");
            Add("Diesel.LoadFactorHaul", "machine", true, "NullFixed", Min: 0.0, Max: 1.0, Fixed: new[] { 0.5, 1.0 },
                Note: "Unset. 0.5 and 1.0 were used.");
            Add("Diesel.LoadFactorDump", "machine", true, "NullFixed", Min: 0.0, Max: 1.0, Fixed: new[] { 0.5, 1.0 },
                Note: "Unset. 0.5 and 1.0 were used.");
            Add("Diesel.LoadFactorGrade", "machine", true, "NullFixed", Min: 0.0, Max: 1.0, Fixed: new[] { 0.5, 1.0 },
                Note: "Unset. 0.5 and 1.0 were used.");
            Add("Diesel.LoadFactorReturn", "machine", true, "NullFixed", Min: 0.0, Max: 1.0, Fixed: new[] { 0.5, 1.0 },
                Note: "Unset. 0.5 and 1.0 were used.");
            Add("Diesel.SoilCondition", "machine", true, "Enum", Names: new[] { "Firm", "Tilled", "Soft" },
                Note: "Unset uses the same 0.06 rolling resistance as Tilled.");
            Add("Diesel.RollingResistance", "machine", true, "NullEffective", Min: 0.0, Effective: 0.06,
                Note: "Unset means 0.06.");
            Add("Diesel.SoilDensityLbPerBcy", "machine", true, "NullEffective", Min: 0.01, Effective: 2700.0,
                Note: "Unset means 2700 lb per bank cubic yard.");
            Add("Diesel.ReducedThrottleLoad", "machine", true, "Bool");
            Add("Diesel.ReducedThrottleHaul", "machine", true, "Bool");
            Add("Diesel.ReducedThrottleDump", "machine", true, "Bool");
            Add("Diesel.ReducedThrottleGrade", "machine", true, "Bool");
            Add("Diesel.ReducedThrottleReturn", "machine", true, "Bool");
            Add("Diesel.IdleHours", "machine", true, "ZeroFixed", Min: 0.0, Fixed: new[] { 0.5, 1.0 },
                Note: "0 means the engine is off when the tractor is not driving. 0.5 h and 1 h were used.");
            return Specs;
        }

        /// <summary>Formats a number for a note. Not used as the assigned value.</summary>
        /// <param name="Value">The number.</param>
        /// <returns>A short invariant string.</returns>
        private static String Format
            (
            Double Value
            )
        {
            return Value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>Formats a stored property for the note.</summary>
        /// <param name="Value">The stored value.</param>
        /// <returns>Invariant text, or <c>null</c>.</returns>
        private static String Format
            (
            Object? Value
            )
        {
            if (Value == null)
            {
                return "null";
            }

            if (Value is Double Number)
            {
                return Number.ToString("G17", CultureInfo.InvariantCulture);
            }

            if (Value is Boolean Flag)
            {
                return Flag ? "true" : "false";
            }

            return Convert.ToString(Value, CultureInfo.InvariantCulture) ?? String.Empty;
        }

        /// <summary>Keeps an exception message on one line.</summary>
        /// <param name="Text">The raw message.</param>
        /// <returns>At most 500 characters.</returns>
        private static String Trim
            (
            String Text
            )
        {
            String One = Text.Replace('\r', ' ').Replace('\n', ' ');
            return One.Length <= 500 ? One : One.Substring(0, 500);
        }

        /// <summary>Reads a required flag.</summary>
        /// <param name="Args">The flags.</param>
        /// <param name="Flag">The flag name.</param>
        /// <returns>The following argument.</returns>
        private static String Required
            (
            String[] Args,
            String Flag
            )
        {
            String? Value = Optional(Args, Flag);
            if (String.IsNullOrWhiteSpace(Value))
            {
                throw new InvalidOperationException("Missing " + Flag);
            }

            return Value;
        }

        /// <summary>Reads an optional flag.</summary>
        /// <param name="Args">The flags.</param>
        /// <param name="Flag">The flag name.</param>
        /// <returns>The following argument, or null.</returns>
        private static String? Optional
            (
            String[] Args,
            String Flag
            )
        {
            for (Int32 Index = 0; Index < Args.Length - 1; Index += 1)
            {
                if (String.Equals(Args[Index], Flag, StringComparison.OrdinalIgnoreCase))
                {
                    return Args[Index + 1];
                }
            }

            return null;
        }

        /// <summary>True when the flag is present.</summary>
        /// <param name="Args">The flags.</param>
        /// <param name="Flag">The flag name.</param>
        /// <returns>True when it appears.</returns>
        private static Boolean Has
            (
            String[] Args,
            String Flag
            )
        {
            return Args.Any(Arg => String.Equals(Arg, Flag, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Every value passed under a repeated flag.</summary>
        /// <param name="Args">The flags.</param>
        /// <param name="Flag">The flag name.</param>
        /// <returns>The values, in order.</returns>
        private static List<String> All
            (
            String[] Args,
            String Flag
            )
        {
            List<String> Values = new List<String>();
            for (Int32 Index = 0; Index < Args.Length - 1; Index += 1)
            {
                if (String.Equals(Args[Index], Flag, StringComparison.OrdinalIgnoreCase))
                {
                    Values.Add(Args[Index + 1]);
                }
            }

            return Values;
        }

        /// <summary>Splits a comma list.</summary>
        /// <param name="Text">The list, or null.</param>
        /// <returns>The pieces. Empty when the text is missing.</returns>
        private static IEnumerable<String> Split
            (
            String? Text
            )
        {
            if (String.IsNullOrWhiteSpace(Text))
            {
                return Array.Empty<String>();
            }

            return Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        }

        /// <summary>Parses an optional integer flag.</summary>
        /// <param name="Text">The text, or null.</param>
        /// <param name="Fallback">The value when the text is missing.</param>
        /// <returns>The integer.</returns>
        private static Int32 ParseInt
            (
            String? Text,
            Int32 Fallback
            )
        {
            if (String.IsNullOrWhiteSpace(Text))
            {
                return Fallback;
            }

            return Int32.Parse(Text, CultureInfo.InvariantCulture);
        }

        /// <summary>How one catalogue entry is perturbed.</summary>
        private sealed class Spec
        {
            /// <summary>Gets or sets the property path.</summary>
            public String Path = String.Empty;

            /// <summary>Gets or sets the draft user group.</summary>
            public String Group = String.Empty;

            /// <summary>Gets or sets whether this describes the rig.</summary>
            public Boolean Machine;

            /// <summary>Gets or sets the perturbation rule.</summary>
            public String Kind = "Relative";

            /// <summary>Gets or sets the lowest legal value.</summary>
            public Double Min = Double.NegativeInfinity;

            /// <summary>Gets or sets the highest legal value.</summary>
            public Double Max = Double.PositiveInfinity;

            /// <summary>Gets or sets whether the value is an integer.</summary>
            public Boolean Integer;

            /// <summary>Gets or sets the stand-in values for a zero or unset baseline.</summary>
            public Double[] Fixed = Array.Empty<Double>();

            /// <summary>Gets or sets the enum or string names.</summary>
            public String[] Names = Array.Empty<String>();

            /// <summary>Gets or sets whether zero is also run when the baseline is not zero.</summary>
            public Boolean AlsoZero;

            /// <summary>Gets or sets the number an unset value stands for.</summary>
            public Double Effective;

            /// <summary>Gets or sets the note copied onto each row.</summary>
            public String Note = String.Empty;
        }

        /// <summary>One sweep case before it is planned.</summary>
        private sealed class Case
        {
            /// <summary>Gets or sets the setting path, or the interaction name.</summary>
            public String Setting = String.Empty;

            /// <summary>Gets or sets the side, such as <c>-50%</c> or <c>flip</c>.</summary>
            public String Label = String.Empty;

            /// <summary>Gets or sets the draft user group.</summary>
            public String Group = String.Empty;

            /// <summary>Gets or sets whether this describes the rig.</summary>
            public Boolean Machine;

            /// <summary>Gets or sets why this value was chosen.</summary>
            public String Note = String.Empty;

            /// <summary>Gets or sets the assignments. Empty on the baseline.</summary>
            public List<Assignment> Sets = new List<Assignment>();

            /// <summary>Gets or sets whether this row combines two settings.</summary>
            public Boolean Interaction;

            /// <summary>Gets or sets whether no legal value existed.</summary>
            public Boolean Skipped;
        }

        /// <summary>One property assignment.</summary>
        private sealed class Assignment
        {
            /// <summary>Gets or sets the property path.</summary>
            public String Path { get; set; } = String.Empty;

            /// <summary>Gets or sets the invariant value text.</summary>
            public String Value { get; set; } = String.Empty;
        }

        /// <summary>One measured row, also the JSON line.</summary>
        private sealed class SweepRow
        {
            /// <summary>Gets or sets the field key.</summary>
            public String Field { get; set; } = String.Empty;

            /// <summary>Gets or sets the setting path.</summary>
            public String Setting { get; set; } = String.Empty;

            /// <summary>Gets or sets the side label.</summary>
            public String Label { get; set; } = String.Empty;

            /// <summary>Gets or sets the draft user group.</summary>
            public String Group { get; set; } = String.Empty;

            /// <summary>Gets or sets whether this describes the rig.</summary>
            public Boolean Machine { get; set; }

            /// <summary>Gets or sets why this value was chosen.</summary>
            public String Note { get; set; } = String.Empty;

            /// <summary>Gets or sets whether this is the unperturbed row.</summary>
            public Boolean Baseline { get; set; }

            /// <summary>Gets or sets whether two settings were assigned together.</summary>
            public Boolean Interaction { get; set; }

            /// <summary>Gets or sets whether the case was not planned.</summary>
            public Boolean Skipped { get; set; }

            /// <summary>Gets or sets the assignments.</summary>
            public List<Assignment> Sets { get; set; } = new List<Assignment>();

            /// <summary>Gets or sets the haul-list fingerprint.</summary>
            public String Fingerprint { get; set; } = String.Empty;

            /// <summary>Gets or sets whether the fingerprint differs from the baseline.</summary>
            public Boolean FingerprintChanged { get; set; }

            /// <summary>Gets or sets the published haul count.</summary>
            public Int32 Hauls { get; set; }

            /// <summary>Gets or sets deterministic hours.</summary>
            public Double DeterministicHours { get; set; }

            /// <summary>Gets or sets scheduled hours.</summary>
            public Double ScheduledHours { get; set; }

            /// <summary>Gets or sets the diesel cost in dollars.</summary>
            public Double DieselCost { get; set; }

            /// <summary>Gets or sets guided cut in bank cubic yards.</summary>
            public Double GuidedCutBcy { get; set; }

            /// <summary>Gets or sets residue beyond tolerance in bank cubic yards.</summary>
            public Double ResidueBcy { get; set; }

            /// <summary>Gets or sets roughness in millimetres.</summary>
            public Double RoughnessMm { get; set; }

            /// <summary>Gets or sets the drivability warning count.</summary>
            public Int32 DrivabilityWarnings { get; set; }

            /// <summary>Gets or sets the cycle-violation count.</summary>
            public Int32 CycleViolations { get; set; }

            /// <summary>Gets or sets the haul-count change in percent.</summary>
            public Double? HaulPct { get; set; }

            /// <summary>Gets or sets the deterministic-hour change in percent.</summary>
            public Double? DetPct { get; set; }

            /// <summary>Gets or sets the scheduled-hour change in percent.</summary>
            public Double? SchedPct { get; set; }

            /// <summary>Gets or sets the diesel-cost change in percent.</summary>
            public Double? DieselPct { get; set; }

            /// <summary>Gets or sets the guided-cut change in percent.</summary>
            public Double? GuidedPct { get; set; }

            /// <summary>Gets or sets the residue change in percent.</summary>
            public Double? ResiduePct { get; set; }

            /// <summary>Gets or sets the roughness change in percent.</summary>
            public Double? RoughnessPct { get; set; }

            /// <summary>Gets or sets the warning-count change.</summary>
            public Int32 WarningDelta { get; set; }

            /// <summary>Gets or sets the cycle-violation change.</summary>
            public Int32 CycleDelta { get; set; }

            /// <summary>Gets or sets the wall-clock seconds.</summary>
            public Double WallSeconds { get; set; }

            /// <summary>Gets or sets the error text. Empty when the run returned.</summary>
            public String? Error { get; set; }
        }
    }
}

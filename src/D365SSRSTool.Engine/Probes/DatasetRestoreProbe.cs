using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D365SSRSTool.Engine.Metadata;
using D365KnowledgeBase.Devbox;
using Microsoft.Dynamics.AX.Metadata.Core.Collections;        // KeyedObjectCollection
using Microsoft.Dynamics.AX.Metadata.MetaModel;               // AxReport, AxReportDataSet...

namespace D365SSRSTool.Engine.Probes
{
    /// <summary>
    /// Check over many reports: does the designer's dataset "Restore" (fields and parameters computed from the data provider
    /// class, the query or the enum) run outside Visual Studio? Each report is restored with
    /// <see cref="ReportRefresher.WithRestoredDataSets"/>, as stored (what the designer's command does) or with every
    /// dataset emptied first, and compared with what Visual Studio stored. Nothing is saved.
    /// </summary>
    internal static class DatasetRestoreProbe
    {
        public static int Run(string packagesFolder, IList<string> reportNames, int sample, int seed, bool emptyFirst, bool offline, string outputFolder)
        {
            List<string> names = reportNames.Count > 0 ? reportNames.ToList() : ReportSample.Pick(packagesFolder, sample, seed);
            if (names.Count == 0)
            {
                Console.Error.WriteLine("No report to probe: pass --report <name> or --sample <n>.");
                return 2;
            }

            MetaModelUtils.Init(packagesFolder);   // ReportRefresher starts the design-time services it needs outside Visual Studio
            if (offline) OfflineQueries.Use();
            if (outputFolder != null) Directory.CreateDirectory(outputFolder);
            int same = 0, renamed = 0, different = 0, failed = 0;
            Console.WriteLine($"Dataset restore of {names.Count} report(s), {(emptyFirst ? "datasets emptied first" : "datasets as stored (the designer's Restore)")}");
            foreach (string name in names)
            {
                try
                {
                    AxReport stored = MetaModelUtils.MetaModelService.GetReport(name)
                                      ?? throw new InvalidOperationException("report not found");
                    string kinds = string.Join(",", stored.DataSets.Select(d => d.DataSourceType.ToString()).Distinct());

                    AxReport input = MetaModelUtils.MetaModelService.GetReport(name);
                    if (emptyFirst)
                    {
                        foreach (AxReportDataSet dataSet in input.DataSets)
                        {
                            dataSet.Fields = new KeyedObjectCollection<AxReportDataSetField>();
                            dataSet.Parameters = new KeyedObjectCollection<AxReportDataSetParameter>();
                        }
                    }
                    AxReport restored = ReportRefresher.WithRestoredDataSets(input, MetaModelUtils.ServiceProvider, null);
                    if (outputFolder != null) File.WriteAllLines(Path.Combine(outputFolder, name + ".txt"), Signature(restored, withNames: true));

                    // What the data is (dataset, query path, type), then what it is called.
                    List<string> expected = Signature(stored, withNames: false);
                    List<string> actual = Signature(restored, withNames: false);
                    List<string> missing = expected.Except(actual, StringComparer.Ordinal).ToList();
                    List<string> extra = actual.Except(expected, StringComparer.Ordinal).ToList();
                    int nameChanges = Signature(stored, withNames: true)
                        .Except(Signature(restored, withNames: true), StringComparer.Ordinal)
                        .Count();

                    if (missing.Count == 0 && extra.Count == 0)
                    {
                        if (nameChanges == 0) same++; else renamed++;
                        Console.WriteLine(nameChanges == 0
                            ? $"SAME   {name} [{kinds}]: {expected.Count} fields and parameters"
                            : $"NAMES  {name} [{kinds}]: {expected.Count} fields and parameters, {nameChanges} named differently");
                    }
                    else
                    {
                        different++;
                        Console.WriteLine($"DIFF   {name} [{kinds}]: {expected.Count} stored, {actual.Count} restored; {missing.Count} missing, {extra.Count} extra");
                        foreach (string m in missing.Take(5)) Console.WriteLine($"         - {m}");
                        foreach (string e in extra.Take(5)) Console.WriteLine($"         + {e}");
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    Console.WriteLine($"FAIL   {name}: {ex.GetType().Name}: {ex.Message}");
                    foreach (string frame in (ex.StackTrace ?? "").Split('\n').Take(12)) Console.WriteLine("         " + frame.Trim());
                }
            }

            Console.WriteLine();
            Console.WriteLine($"Reports: {same} same, {renamed} same data under other names, {different} different, {failed} failed.");
            return failed == 0 && different == 0 ? 0 : 1;
        }

        /// <summary>One line per dataset field and parameter: dataset, query path (alias) and type, plus the name if asked.</summary>
        private static List<string> Signature(AxReport report, bool withNames)
        {
            var lines = new List<string>();
            foreach (AxReportDataSet dataSet in report.DataSets)
            {
                foreach (AxReportDataSetField field in dataSet.Fields)
                    lines.Add($"{dataSet.Name}.{field.Alias} : {field.DataType}{(withNames ? " as " + field.Name : "")}");
                foreach (AxReportDataSetParameter parameter in dataSet.Parameters)
                    lines.Add($"{dataSet.Name}?{parameter.Alias} : {parameter.DataType}{(withNames ? " as " + parameter.Name : "")}");
            }
            return lines;
        }
    }
}

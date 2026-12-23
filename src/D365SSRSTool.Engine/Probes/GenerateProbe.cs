using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using D365KnowledgeBase.Devbox;
using D365SSRSTool.Engine.Reports;

namespace D365SSRSTool.Engine.Probes
{
    /// <summary>
    /// Check over many reports: does <see cref="ServerRdlGenerator"/> write what the build wrote? For each report, generates
    /// its server RDL into a scratch folder and compares every design with <c>&lt;Package&gt;\Reports</c>, the last
    /// build's output. Nothing under the packages folder is written.
    /// </summary>
    internal static class GenerateProbe
    {
        public static int Run(string packagesFolder, IList<string> reportNames, int sample, int seed, string outputFolder)
        {
            List<string> names = reportNames.Count > 0 ? reportNames.ToList() : ReportSample.Pick(packagesFolder, sample, seed, withBuildOutputOnly: true);
            if (names.Count == 0)
            {
                Console.Error.WriteLine("No report to probe: pass --report <name> or --sample <n>.");
                return 2;
            }

            Directory.CreateDirectory(outputFolder);
            var generator = new ServerRdlGenerator(packagesFolder);
            int identical = 0, different = 0, failed = 0, noReference = 0;

            Console.WriteLine($"Generating {names.Count} report(s) into {outputFolder}");
            foreach (string name in names)
            {
                var watch = Stopwatch.StartNew();
                ServerRdlResult result;
                try
                {
                    result = generator.Generate(name, outputFolder);
                }
                catch (Exception ex)
                {
                    failed++;
                    Console.WriteLine($"FAIL   {name}: {ex.GetType().Name}: {ex.Message}");
                    continue;
                }

                foreach (string diagnostic in result.Diagnostics) Console.WriteLine($"  diag {name}: {diagnostic}");
                if (result.Module == null || result.Files.Count == 0)
                {
                    failed++;
                    Console.WriteLine($"FAIL   {name}: no file written ({watch.ElapsedMilliseconds} ms)");
                    continue;
                }

                foreach (string file in result.Files)
                {
                    string reference = Path.Combine(packagesFolder, result.Module, "Reports", Path.GetFileName(file));
                    if (!File.Exists(reference))
                    {
                        noReference++;
                        Console.WriteLine($"NOREF  {Path.GetFileName(file)}: the build left no {reference}");
                        continue;
                    }

                    RdlComparison c = RdlComparison.Compare(reference, file);
                    string kind = result.IsPrecisionDesign.TryGetValue(file, out bool precision) && precision ? "precision" : "auto";
                    if (c.Identical)
                    {
                        identical++;
                        Console.WriteLine($"SAME   {kind,-9} {Path.GetFileName(file)} ({c.ExpectedLineCount} lines{(c.ByteIdentical ? ", byte-identical" : ", data source ids aside")}, {watch.ElapsedMilliseconds} ms)");
                    }
                    else
                    {
                        different++;
                        Console.WriteLine($"DIFF   {kind,-9} {Path.GetFileName(file)}: {c.DifferentLines} line(s) differ, {c.ExpectedLineCount} -> {c.ActualLineCount} lines; first at {c.FirstDifference}");
                        Console.WriteLine($"         build: {Shorten(c.ExpectedLine)}");
                        Console.WriteLine($"         probe: {Shorten(c.ActualLine)}");
                    }
                }
            }

            Console.WriteLine();
            Console.WriteLine($"Designs: {identical} same, {different} different, {noReference} without build output; reports failed: {failed}.");
            return failed == 0 && different == 0 ? 0 : 1;
        }

        private static string Shorten(string line)
        {
            if (line == null) return "(no line)";
            line = line.Trim();
            return line.Length <= 160 ? line : line.Substring(0, 160) + "...";
        }
    }
}

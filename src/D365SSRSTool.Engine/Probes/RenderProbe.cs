using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using D365KnowledgeBase.Labels;
using D365SSRSTool.Engine.Preview;
using D365SSRSTool.Engine.Reports;

namespace D365SSRSTool.Engine.Probes
{
    /// <summary>
    /// Check over many reports: can Microsoft's <c>LocalReport</c> render a server RDL without D365? For each report: the server
    /// RDL (<see cref="ServerRdlGenerator"/>), its preview copy (<see cref="PreviewRdl"/>), random data, then PDF and
    /// a PNG of page 1. Writes only to the output folder.
    /// </summary>
    internal static class RenderProbe
    {
        public static int Run(string packagesFolder, IList<string> reportNames, int sample, int seed, int rows, string outputFolder)
        {
            List<string> names = reportNames.Count > 0 ? reportNames.ToList() : ReportSample.Pick(packagesFolder, sample, seed);
            if (names.Count == 0)
            {
                Console.Error.WriteLine("No report to probe: pass --report <name> or --sample <n>.");
                return 2;
            }

            var watch = Stopwatch.StartNew();
            // As the preview: only the label files the reports name, read when first resolved.
            LabelResolver labels = LabelResolver.OnDemand(packagesFolder, "en-US");
            string Resolve(string reference) => labels.TryResolve(reference, out string text) ? LabelText.Unescape(text) : null;

            Directory.CreateDirectory(outputFolder);
            var generator = new ServerRdlGenerator(packagesFolder);
            var metadata = new PreviewMetadata();
            int rendered = 0, failed = 0;
            var unknownMethods = new SortedSet<string>(StringComparer.Ordinal);

            Console.WriteLine($"Rendering {names.Count} report(s) into {outputFolder}, {rows} random row(s) per dataset");
            foreach (string name in names)
            {
                ServerRdlResult generated;
                try
                {
                    generated = generator.Generate(name, outputFolder);
                }
                catch (Exception ex)
                {
                    failed++;
                    Console.WriteLine($"FAIL   {name}: generation: {ex.GetType().Name}: {ex.Message}");
                    continue;
                }
                if (generated.Files.Count == 0)
                {
                    failed++;
                    Console.WriteLine($"FAIL   {name}: generation wrote nothing; {string.Join(" | ", generated.Diagnostics)}");
                    continue;
                }

                foreach (string file in generated.Files)
                {
                    string design = Path.GetFileNameWithoutExtension(file);
                    watch.Restart();
                    var steps = new ReportServerSteps(metadata.Edt, metadata.Field, new System.Globalization.CultureInfo("en-US", false));
                    PreviewRdl preview = PreviewRdl.Build(File.ReadAllText(file), Resolve, steps);
                    File.WriteAllText(Path.Combine(outputFolder, design + ".preview.rdl"), preview.Xml);
                    unknownMethods.UnionWith(preview.UnknownMethods);

                    string facts = $"{preview.DataSets.Count} dataset(s), {preview.Parameters.Count} parameter(s), "
                                 + $"{preview.StubbedCalls.Values.Sum()} stubbed call(s), labels {preview.LabelsResolved} resolved / {preview.LabelsUnresolved.Count} not, "
                                 + $"EDT formats {steps.Formats}, alignments {steps.Alignments}";
                    try
                    {
                        RenderResult result = PreviewRenderer.Render(preview, rows);
                        File.WriteAllBytes(Path.Combine(outputFolder, design + ".pdf"), result.Pdf);
                        File.WriteAllBytes(Path.Combine(outputFolder, design + ".png"), result.FirstPagePng);
                        rendered++;
                        Console.WriteLine($"OK     {design}: {result.Pages} page(s), {result.Warnings.Count} warning(s), {watch.ElapsedMilliseconds} ms; {facts}");
                        foreach (string warning in result.Warnings.Take(5)) Console.WriteLine($"         {warning}");
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        Console.WriteLine($"FAIL   {design}: {facts}");
                        foreach (string message in PreviewRenderer.Messages(ex)) Console.WriteLine($"         {Shorten(message)}");
                    }

                    if (preview.LeftoverCalls.Count > 0) Console.WriteLine($"         left in expressions: {string.Join(", ", preview.LeftoverCalls)}");
                    if (preview.LabelsUnresolved.Count > 0) Console.WriteLine($"         unresolved labels: {string.Join(", ", preview.LabelsUnresolved.Take(10))}");
                }
            }

            Console.WriteLine();
            if (unknownMethods.Count > 0) Console.WriteLine($"Stubbed with Nothing (no known contract): {string.Join(", ", unknownMethods)}");
            Console.WriteLine($"Designs: {rendered} rendered, {failed} failed.");
            Console.WriteLine($"Label files read: {labels.ContentFiles.Count} ({string.Join(", ", labels.ContentFiles.Keys)})");
            return failed == 0 ? 0 : 1;
        }

        private static string Shorten(string line)
        {
            line = line.Replace("\r", " ").Replace("\n", " ");
            return line.Length <= 400 ? line : line.Substring(0, 400) + "...";
        }
    }
}

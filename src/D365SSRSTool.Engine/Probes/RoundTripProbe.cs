using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using D365KnowledgeBase.Devbox;
using D365SSRSTool.Engine.Reports;
using Microsoft.Dynamics.AX.Metadata.MetaModel;               // AxReport, ModelInfo, ModelSaveInfo
using Microsoft.Dynamics.AX.Metadata.Providers;               // IMetadataProvider
using Microsoft.Dynamics.AX.Metadata.Service;                 // IMetaModelService, MetaModelServiceFactory
using Microsoft.Dynamics.AX.Metadata.Storage;                 // MetadataProviderFactory

namespace D365SSRSTool.Engine.Probes
{
    /// <summary>
    /// Check over many reports: does saving a report through the F&amp;O metadata API (what Visual Studio does on save) leave an
    /// unchanged report file as it was? Each report's descriptor and element file are copied into a scratch
    /// PackagesLocalDirectory, loaded and saved there with a disk provider of that folder only, and compared byte for
    /// byte with the original. The real packages folder is only read.
    /// </summary>
    internal static class RoundTripProbe
    {
        public static int Run(string packagesFolder, IList<string> reportNames, int sample, int seed, string outputFolder)
        {
            Dictionary<string, MetadataElementRef> all = ModelStore.EnumerateElements(packagesFolder, new[] { AxElementTypes.Report })
                .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var random = new Random(seed);
            List<string> names = reportNames.Count > 0
                ? reportNames.ToList()
                : all.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).OrderBy(_ => random.Next()).Take(Math.Max(sample, 0)).ToList();
            if (names.Count == 0)
            {
                Console.Error.WriteLine("No report to probe: pass --report <name> or --sample <n>.");
                return 2;
            }

            int same = 0, different = 0, failed = 0;
            Console.WriteLine($"Round trip of {names.Count} report(s) in {outputFolder}");
            foreach (string name in names)
            {
                if (!all.TryGetValue(name, out MetadataElementRef element))
                {
                    failed++;
                    Console.WriteLine($"FAIL   {name}: no AxReport file of that name");
                    continue;
                }

                try
                {
                    string copy = SaveThroughMetadataApi(packagesFolder, element, Path.Combine(outputFolder, Guid.NewGuid().ToString("N")));
                    RdlComparison c = RdlComparison.Compare(element.FilePath, copy);
                    if (c.ByteIdentical)
                    {
                        same++;
                        Console.WriteLine($"SAME   {name} ({element.Model}, {new FileInfo(copy).Length:N0} bytes, byte-identical)");
                    }
                    else
                    {
                        different++;
                        Console.WriteLine($"DIFF   {name} ({element.Model}): {c.DifferentLines} line(s) differ{(c.Identical ? " (line endings or encoding only)" : "")}; first at {c.FirstDifference}");
                        Console.WriteLine($"         file:  {Shorten(c.ExpectedLine)}");
                        Console.WriteLine($"         saved: {Shorten(c.ActualLine)}");
                    }
                }
                catch (Exception ex)
                {
                    failed++;
                    Console.WriteLine($"FAIL   {name}: {ex.GetType().Name}: {ex.Message}");
                }
            }

            Console.WriteLine();
            Console.WriteLine($"Reports: {same} byte-identical, {different} different, {failed} failed.");
            return failed == 0 && different == 0 ? 0 : 1;
        }

        /// <summary>Copies the report and its model's descriptor under <paramref name="scratchRoot"/>, loads it, saves it unchanged, and returns the saved file.</summary>
        private static string SaveThroughMetadataApi(string packagesFolder, MetadataElementRef element, string scratchRoot)
        {
            string descriptor = ModelStoreLayout.DescriptorFile(Path.Combine(packagesFolder, element.Package), element.Model);
            string scratchDescriptor = ModelStoreLayout.DescriptorFile(Path.Combine(scratchRoot, element.Package), element.Model);
            string scratchFile = Path.Combine(scratchRoot, element.Package, element.Model, AxElementTypes.Report, Path.GetFileName(element.FilePath));

            Directory.CreateDirectory(Path.GetDirectoryName(scratchDescriptor));
            Directory.CreateDirectory(Path.GetDirectoryName(scratchFile));
            File.Copy(descriptor, scratchDescriptor);
            File.Copy(element.FilePath, scratchFile);
            File.SetAttributes(scratchFile, FileAttributes.Normal);   // files under source control can be read-only

            IMetadataProvider provider = new MetadataProviderFactory().CreateDiskProvider(scratchRoot);
            IMetaModelService service = new MetaModelServiceFactory().Create(provider);

            AxReport report = service.GetReport(element.Name) ?? throw new InvalidOperationException("The disk provider did not load the copy.");
            ModelInfo model = service.GetReportModelInfo(element.Name).First();
            service.UpdateReport(report, new ModelSaveInfo(model));
            return scratchFile;
        }

        private static string Shorten(string line)
        {
            if (line == null) return "(no line)";
            line = line.Trim();
            return line.Length <= 160 ? line : line.Substring(0, 160) + "...";
        }
    }
}

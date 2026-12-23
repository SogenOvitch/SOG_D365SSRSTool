using System;
using System.Collections.Generic;
using System.Linq;
using D365KnowledgeBase.Devbox;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Engine.Reports;

namespace D365SSRSTool.Engine.Probes
{
    /// <summary>
    /// <c>probe-validate</c>: the precision designs of reports checked against the report definition schema of their
    /// version, as stored (what the app's save checks an edited design against). Writes nothing.
    /// </summary>
    internal static class ValidateProbe
    {
        public static int Run(string packagesFolder, IList<string> reportNames, int sample, int seed)
        {
            var names = new HashSet<string>(reportNames, StringComparer.OrdinalIgnoreCase);
            names.UnionWith(ReportSample.Pick(packagesFolder, sample, seed));
            if (names.Count == 0)
            {
                Console.Error.WriteLine("No report to probe: pass --report <name> or --sample <n>.");
                return 2;
            }

            int valid = 0, invalid = 0, unknown = 0;
            var messages = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (MetadataElementRef report in ModelStore.EnumerateElements(packagesFolder, new[] { AxElementTypes.Report })
                         .Where(r => names.Contains(r.Name)))
            {
                foreach (AxReportDesignEntry design in AxReportFile.Read(report.FilePath).Designs.Where(d => d.IsPrecisionDesign && !string.IsNullOrEmpty(d.Text)))
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    List<string> errors;
                    string schema;
                    try
                    {
                        errors = RdlSchemaValidator.Validate(RdlDocument.Parse(design.Text).ToText(), out schema);
                    }
                    catch (System.Xml.XmlException ex)
                    {
                        Console.WriteLine($"NOXML  {report.Name}.{design.Name}: {ex.Message}");
                        continue;
                    }
                    string version = schema == null ? "no schema" : schema.Split('/').Reverse().Skip(2).FirstOrDefault();
                    if (schema == null) unknown++;
                    else if (errors.Count == 0) valid++;
                    else invalid++;
                    Console.WriteLine($"{(errors.Count == 0 ? "OK   " : "ERR  ")}  {report.Name}.{design.Name} ({version}): {errors.Count} error(s), {watch.ElapsedMilliseconds} ms");
                    foreach (string error in errors.Take(3)) Console.WriteLine("         " + error);
                    foreach (string error in errors)
                    {
                        string message = error.Substring(error.IndexOf(')') + 1).Trim();
                        messages[message] = messages.TryGetValue(message, out int n) ? n + 1 : 1;
                    }
                }
            }

            Console.WriteLine();
            Console.WriteLine($"Designs: {valid} valid, {invalid} with errors, {unknown} of a version with no schema.");
            foreach (KeyValuePair<string, int> message in messages.OrderByDescending(m => m.Value).Take(10))
                Console.WriteLine($"  {message.Value,5}  {message.Key}");
            return 0;
        }
    }
}

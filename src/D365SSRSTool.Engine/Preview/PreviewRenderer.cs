using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Reporting.WinForms;

namespace D365SSRSTool.Engine.Preview
{
    internal sealed class RenderResult
    {
        public byte[] Pdf { get; set; }
        public byte[] FirstPagePng { get; set; }
        public int Pages { get; set; }
        public List<string> Warnings { get; } = new List<string>();
    }

    /// <summary>The files of a rendered preview: the PDF and one PNG per page, up to the limit asked.</summary>
    internal sealed class PagesResult
    {
        public string Pdf { get; set; }
        public int Pages { get; set; }
        public List<string> PageImages { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
    }

    /// <summary>The preview copy of a report a subreport shows, with one table per dataset.</summary>
    internal sealed class SubreportData
    {
        public SubreportData(PreviewRdl preview, List<DataTable> tables)
        {
            Preview = preview;
            Tables = tables;
        }

        public PreviewRdl Preview { get; }
        public List<DataTable> Tables { get; }
    }

    /// <summary>
    /// Renders a <see cref="PreviewRdl"/> with Microsoft's <see cref="LocalReport"/> (ReportViewer 150), which runs the
    /// expressions in a sandboxed application domain. Subreports show the copies given for them, each instance with
    /// the same tables; one without a copy shows the renderer's error.
    /// </summary>
    internal static class PreviewRenderer
    {
        private const string FirstPageAsPng =
            "<DeviceInfo><OutputFormat>PNG</OutputFormat><StartPage>1</StartPage><EndPage>1</EndPage><DpiX>96</DpiX><DpiY>96</DpiY></DeviceInfo>";

        /// <summary>The report ready to render: definition, parameter values, one table per dataset (named after it).</summary>
        /// <param name="subreports">The copies of the subreports, by <c>Subreport/ReportName</c>; null for none.</param>
        public static LocalReport Load(PreviewRdl preview, IEnumerable<DataTable> tables, IReadOnlyDictionary<string, SubreportData> subreports = null)
        {
            var report = new LocalReport();
            report.LoadReportDefinition(new StringReader(preview.Xml));
            report.EnableHyperlinks = true;   // drill-through links: their stand-ins return Nothing, so they go nowhere
            report.EnableExternalImages = true;   // else any image at an address fails the report; see ExternalImages for the wait
            report.ShowDetailedSubreportMessages = true;   // a subreport that fails shows why, in its place on the page
            foreach (KeyValuePair<string, SubreportData> sub in subreports ?? new Dictionary<string, SubreportData>())
                report.LoadSubreportDefinition(sub.Key, new StringReader(sub.Value.Preview.Xml));
            report.SubreportProcessing += (s, e) =>
            {
                if (subreports == null || !subreports.TryGetValue(e.ReportPath, out SubreportData data)) return;
                foreach (DataTable table in data.Tables) e.DataSources.Add(new ReportDataSource(table.TableName, table));
            };
            report.SetParameters(preview.Parameters.Select(p => new ReportParameter(p.Name, p.Value)));
            foreach (DataTable table in tables) report.DataSources.Add(new ReportDataSource(table.TableName, table));
            return report;
        }

        /// <summary>The probe's render: random data, the PDF and a 96 dpi PNG of page 1, in memory.</summary>
        /// <exception cref="LocalProcessingException">The definition, an expression or the data could not be processed.</exception>
        public static RenderResult Render(PreviewRdl preview, int rowsPerDataSet)
        {
            LocalReport report = Load(preview, preview.DataSets.Select(set => RandomData.Build(set, rowsPerDataSet)));

            using (ExternalImages images = ExternalImages.Limit())
            {
                var result = new RenderResult();
                result.Pdf = report.Render("PDF", null, out _, out _, out _, out _, out Warning[] warnings);
                result.Pages = PdfPageCount(result.Pdf);   // GetTotalPages() stays 0 after a PDF render
                AddWarnings(result.Warnings, warnings, images);
                result.FirstPagePng = report.Render("IMAGE", FirstPageAsPng, out _, out _, out _, out _, out _);
                return result;
            }
        }

        /// <summary>
        /// Writes <c>report.pdf</c> and <c>page001.png</c>... (at most <paramref name="maxPages"/>, at
        /// <paramref name="dpi"/>) into <paramref name="folder"/>.
        /// </summary>
        /// <exception cref="LocalProcessingException">The definition, an expression or the data could not be processed.</exception>
        public static PagesResult RenderPages(LocalReport report, string folder, int dpi, int maxPages)
        {
            Directory.CreateDirectory(folder);
            var result = new PagesResult { Pdf = Path.Combine(folder, "report.pdf") };

            using (ExternalImages images = ExternalImages.Limit())
            {
                byte[] pdf = report.Render("PDF", null, out _, out _, out _, out _, out Warning[] warnings);
                File.WriteAllBytes(result.Pdf, pdf);
                result.Pages = PdfPageCount(pdf);
                AddWarnings(result.Warnings, warnings, images);

                string resolution = Math.Max(48, Math.Min(dpi, 600)).ToString(CultureInfo.InvariantCulture);
                for (int page = 1; page <= Math.Min(result.Pages, maxPages); page++)
                {
                    string deviceInfo = "<DeviceInfo><OutputFormat>PNG</OutputFormat>" +
                                        $"<StartPage>{page}</StartPage><EndPage>{page}</EndPage>" +
                                        $"<DpiX>{resolution}</DpiX><DpiY>{resolution}</DpiY></DeviceInfo>";
                    string file = Path.Combine(folder, $"page{page:000}.png");
                    File.WriteAllBytes(file, report.Render("IMAGE", deviceInfo, out _, out _, out _, out _, out _));
                    result.PageImages.Add(file);
                }
            }
            return result;
        }

        // The servers that did not answer first: the renderer only says their requests were canceled.
        private static void AddWarnings(List<string> to, Warning[] warnings, ExternalImages images)
        {
            to.AddRange(images.Silent.Select(server => $"No answer from {server} within {ExternalImages.Wait.TotalSeconds:0} s: its images are not shown."));
            to.AddRange(warnings.Select(Describe));
        }

        private static string Describe(Warning w) => $"{w.Severity} {w.Code} {w.ObjectName}: {w.Message}";

        private static int PdfPageCount(byte[] pdf)
        {
            Match count = Regex.Match(Encoding.ASCII.GetString(pdf), @"/Type\s*/Pages\b[^>]*?/Count\s+(\d+)");
            return count.Success ? int.Parse(count.Groups[1].Value) : 0;
        }

        /// <summary>Every message of an exception chain, outermost first.</summary>
        public static IEnumerable<string> Messages(Exception ex)
        {
            for (Exception e = ex; e != null; e = e.InnerException) yield return $"{e.GetType().Name}: {e.Message}";
        }
    }
}

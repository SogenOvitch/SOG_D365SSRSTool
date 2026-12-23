using System.Diagnostics;
using System.Text;
using D365KnowledgeBase.Devbox;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;
using Xunit.Abstractions;

namespace D365SSRSTool.Tests;

/// <summary>
/// The viewer's reading path against every report of a devbox (see <see cref="CorpusFactAttribute"/>): each
/// AxReport file read with <see cref="AxReportFile"/>, each precision design parsed and laid out.
/// </summary>
public sealed class DesignCorpusTests(ITestOutputHelper output)
{
    [CorpusFact]
    public void Every_report_file_reads_and_every_design_lays_out()
    {
        var failures = new StringBuilder();
        int files = 0, designs = 0, laidOut = 0, boxes = 0, notXml = 0;
        TimeSpan slowest = TimeSpan.Zero;
        string slowestName = string.Empty;

        foreach (MetadataElementRef report in ModelStore.EnumerateElements(CorpusFactAttribute.Folder!, [AxElementTypes.Report]))
        {
            files++;
            AxReportFile file;
            try
            {
                file = AxReportFile.Read(report.FilePath);
            }
            catch (Exception ex)
            {
                failures.AppendLine($"{report.Name}: file not read: {ex.Message}");
                continue;
            }
            if (!string.Equals(file.Name, report.Name, StringComparison.OrdinalIgnoreCase))
                failures.AppendLine($"{report.Name}: the file names itself {file.Name}");

            foreach (AxReportDesignEntry design in file.Designs.Where(d => d.IsPrecisionDesign && !string.IsNullOrWhiteSpace(d.Text)))
            {
                designs++;
                var clock = Stopwatch.StartNew();
                if (!RdlDocument.TryParse(design.Text, out RdlDocument document, out _))
                {
                    notXml++;
                    continue;
                }
                try
                {
                    foreach (RdlSection section in document.Sections)
                    {
                        DesignLayout layout = DesignLayout.Build(section);
                        boxes += layout.Boxes.Count;
                        foreach (LayoutBox box in layout.Boxes)
                        {
                            LayoutRect r = box.Rect;
                            if (!double.IsFinite(r.X) || !double.IsFinite(r.Y) || !double.IsFinite(r.Width) || !double.IsFinite(r.Height))
                                failures.AppendLine($"{report.Name}/{design.Name}: {box.Item.Kind} {box.Item.Name} at {r}");
                        }
                    }
                    laidOut++;
                }
                catch (Exception ex)
                {
                    failures.AppendLine($"{report.Name}/{design.Name}: layout failed: {ex.GetType().Name} {ex.Message}");
                }
                if (clock.Elapsed > slowest)
                {
                    slowest = clock.Elapsed;
                    slowestName = report.Name + "/" + design.Name;
                }
            }
        }

        string summary = $"{files} report files, {designs} precision designs, {laidOut} laid out ({boxes} items placed), " +
                         $"{notXml} not XML; slowest parse and layout {slowest.TotalMilliseconds:N0} ms ({slowestName})";
        output.WriteLine(summary);
        Assert.True(failures.Length == 0, summary + Environment.NewLine + failures);
        Assert.True(laidOut > 0);
    }
}

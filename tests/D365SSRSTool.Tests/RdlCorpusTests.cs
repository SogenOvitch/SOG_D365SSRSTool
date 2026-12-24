using System.Text;
using System.Xml;
using D365KnowledgeBase.Devbox;
using D365KnowledgeBase.Reports;
using Xunit.Abstractions;

namespace D365SSRSTool.Tests;

/// <summary>
/// D365KnowledgeBase.Reports against every precision design of a devbox (see <see cref="CorpusFactAttribute"/>).
/// A failure writes the details to a report file whose path is in the message.
/// </summary>
public sealed class RdlCorpusTests(ITestOutputHelper output)
{
    private const string Xsi = "http://www.w3.org/2001/XMLSchema-instance";

    /// <summary>
    /// Designs Microsoft ships that are not well-formed XML: neither the report designer nor this model can read them.
    /// </summary>
    private static readonly HashSet<string> KnownMalformed = new(StringComparer.OrdinalIgnoreCase)
    {
        "AssetLeaseForecastReport",
    };

    private sealed record Design(string Report, string Name, string Text);

    /// <summary>
    /// Every precision design, its text read either as the AxReport file holds it (<paramref name="normalized"/>
    /// false: carriage returns kept) or as the metadata API hands it over (true: line breaks read as LF).
    /// </summary>
    private static IEnumerable<Design> Designs(bool normalized)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
        foreach (MetadataElementRef report in ModelStore.EnumerateElements(CorpusFactAttribute.Folder!, [AxElementTypes.Report]))
        {
            var file = new XmlDocument { XmlResolver = null };
            if (normalized)
            {
                using XmlReader reader = XmlReader.Create(report.FilePath, settings);
                file.Load(reader);
            }
            else
            {
                file.Load(report.FilePath);
            }

            foreach (XmlElement design in file.SelectNodes("//*[local-name()='AxReportDesign']")!.Cast<XmlElement>())
            {
                if (design.GetAttribute("type", Xsi) != "AxReportPrecisionDesign") continue;
                string name = design.SelectSingleNode("*[local-name()='Name']")?.InnerText ?? "?";
                string text = design.SelectSingleNode("*[local-name()='Text']")?.InnerText ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(text)) yield return new Design(report.Name, name, text);
            }
        }
    }

    [CorpusFact]
    public void Every_page_header_and_footer_is_found_whatever_the_schema()
    {
        var missed = new List<string>();
        int bands = 0;
        foreach (Design design in Designs(normalized: true))
        {
            if (!RdlDocument.TryParse(design.Text, out RdlDocument? document, out _)) continue;
            int written = document!.Xml.SelectNodes("//*[local-name()='PageHeader' or local-name()='PageFooter']")!.Count;
            int found = document.Sections.Sum(s => (s.PageHeader is null ? 0 : 1) + (s.PageFooter is null ? 0 : 1));
            bands += written;
            if (found != written) missed.Add($"{design.Report}/{design.Name} ({document.Version}): {found} of {written}");
        }
        output.WriteLine($"{bands} page headers and footers");
        Assert.True(missed.Count == 0, $"{missed.Count} designs: {string.Join("; ", missed.Take(10))}");
    }

    [CorpusFact]
    public void Every_design_writes_back_byte_for_byte_whichever_way_it_was_read()
    {
        var failures = new StringBuilder();
        int designs = 0, same = 0, parseErrors = 0, leading = 0;
        foreach (bool normalized in new[] { false, true })
        {
            foreach (Design design in Designs(normalized))
            {
                designs++;
                if (!RdlDocument.TryParse(design.Text, out RdlDocument? document, out string? error))
                {
                    parseErrors++;
                    if (!KnownMalformed.Contains(design.Report))
                        failures.AppendLine($"{design.Report}/{design.Name} ({(normalized ? "LF" : "as stored")}): PARSE {error}");
                    continue;
                }

                if (document!.LeadingText.Length > 0) leading++;
                string back = document.ToText();
                if (back == design.Text)
                {
                    same++;
                    continue;
                }
                int at = 0;
                while (at < back.Length && at < design.Text.Length && back[at] == design.Text[at]) at++;
                failures.AppendLine($"{design.Report}/{design.Name} ({(normalized ? "LF" : "as stored")}): differs at {at}");
                failures.AppendLine("  read:  " + Excerpt(design.Text, at));
                failures.AppendLine("  wrote: " + Excerpt(back, at));
            }
        }

        output.WriteLine($"{designs} designs read (each twice: as stored, then LF), {same} identical, {parseErrors} not XML, {leading} with text before the declaration");
        Assert.True(designs > 0, "No precision design found under " + CorpusFactAttribute.Folder);
        Assert.True(failures.Length == 0, $"{designs - same} of {designs} designs did not round-trip: see {Report("roundtrip", failures)}");
    }

    [CorpusFact]
    public void The_model_reads_every_design_and_its_tablixes_add_up()
    {
        var failures = new StringBuilder();
        int designs = 0, items = 0, tablixes = 0, expressions = 0, references = 0, unknownTokens = 0;
        foreach (Design design in Designs(normalized: true))
        {
            if (!RdlDocument.TryParse(design.Text, out RdlDocument? document, out _)) continue;
            designs++;
            string where = design.Report + "/" + design.Name;

            if (document!.Version == RdlSchemaVersion.Unknown) failures.AppendLine($"{where}: unknown namespace {document.NamespaceUri}");
            if (document.Sections.Count == 0) failures.AppendLine($"{where}: no section");

            foreach (RdlReportItem item in document.AllItems())
            {
                items++;
                if (string.IsNullOrEmpty(item.Name)) failures.AppendLine($"{where}: {item.Kind} without a name");
                RdlTablix? tablix = item.AsTablix();
                if (tablix == null) continue;

                tablixes++;
                int columns = tablix.ColumnWidths.Count, rows = tablix.RowHeights.Count;
                if (tablix.ColumnLeaves.Count != columns || tablix.RowLeaves.Count != rows)
                    failures.AppendLine($"{where}: tablix {item.Name} has {columns}x{rows} cells for {tablix.ColumnLeaves.Count}x{tablix.RowLeaves.Count} leaf members");
                if (tablix.Rows.Any(r => r.Count != columns))
                    failures.AppendLine($"{where}: tablix {item.Name} has a row whose cell count is not {columns}");
            }

            foreach (RdlExpressionUse use in document.Expressions())
            {
                expressions++;
                references += use.References.Count;
                foreach (RdlToken token in RdlExpression.Tokenize(use.Text).Where(t => t.Kind == RdlTokenKind.Unknown))
                {
                    unknownTokens++;
                    failures.AppendLine($"{where}: {use.Owner?.Name}/{use.Property}: unknown token '{token.Text}' in {Excerpt(use.Text, token.Start)}");
                }
            }
        }

        string summary = $"{designs} designs, {items} items, {tablixes} tablixes, {expressions} expressions, {references} references, {unknownTokens} unknown tokens";
        output.WriteLine(summary);
        Assert.True(failures.Length == 0, $"{summary}: see {Report("model", failures.Insert(0, summary + Environment.NewLine))}");
    }

    private static string Excerpt(string text, int at)
    {
        int start = Math.Max(0, at - 30);
        return text.Substring(start, Math.Min(text.Length - start, 80)).Replace("\r", "\\r").Replace("\n", "\\n");
    }

    private static string Report(string name, StringBuilder content)
    {
        string folder = Path.Combine(Path.GetTempPath(), "D365SSRSTool.Tests");
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, $"rdl-corpus-{name}-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        File.WriteAllText(path, content.ToString());
        return path;
    }
}

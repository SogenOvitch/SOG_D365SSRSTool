using System.Text.RegularExpressions;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;

namespace D365SSRSTool.Core.Preview;

/// <summary>
/// Turns a <see cref="CapturedData"/> into a data profile of a report: each of the report's datasets that reads the
/// captured provider (<c>SELECT * FROM SalesInvoiceDP.SalesInvoiceTmp</c>) gets the rows of the captured table of that
/// name, each field the column its alias names (<c>SalesInvoiceTmp.1.InvoiceId</c> reads <c>InvoiceId</c>). Datasets
/// of other providers or queries stay random; contract members set the report parameters they feed
/// (<c>SalesInvoiceDS_CountryRegionISOCode</c>, or one shared by name).
/// </summary>
public static partial class CaptureImport
{
    [GeneratedRegex(@"^\s*SELECT\s+\*\s+FROM\s+(\w+)\.(\w+)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DataProviderQuery();

    /// <summary>The profile, named after the capture; what did not fit is described in <paramref name="notes"/>.</summary>
    /// <param name="rows">Random rows for the datasets the capture does not give.</param>
    public static PreviewProfile ToProfile(CapturedData capture, string report, AxReportFile file, int rows, ICollection<string> notes)
    {
        var profile = new PreviewProfile { Report = report, Name = NameOf(capture), Rows = rows };
        var tables = capture.DataSets
            .GroupBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
        var read = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var given = new List<string>();

        foreach (AxReportDataSetEntry dataSet in file.DataSets)
        {
            if (!string.Equals(dataSet.DataSourceType, AxReportDataSetEntry.ReportDataProvider, StringComparison.OrdinalIgnoreCase)) continue;
            Match query = DataProviderQuery().Match(dataSet.Query ?? string.Empty);
            if (!query.Success || !string.Equals(query.Groups[1].Value, capture.DataProvider, StringComparison.OrdinalIgnoreCase)) continue;

            string table = query.Groups[2].Value;
            if (!tables.TryGetValue(table, out DataSetRows? captured))
            {
                notes.Add($"{dataSet.Name}: the capture has no {table}, it stays random.");
                continue;
            }
            read.Add(table);
            given.Add(dataSet.Name);
            profile.DataSets.Add(Rows(dataSet, table, captured, notes));
        }

        foreach (string table in tables.Keys.Where(t => !read.Contains(t)))
            notes.Add($"{capture.DataProvider}.{table} is not read by {report}: left out.");

        profile.Parameters.AddRange(Parameters(capture, file, given));
        return profile;
    }

    /// <summary>"Capture USMF 2026-12-31 08.30": the company and time of the capture, as far as it gives them.</summary>
    public static string NameOf(CapturedData capture)
    {
        string at = capture.CapturedAt is { Length: >= 16 } time ? time[..16].Replace('T', ' ').Replace(':', '.') : string.Empty;
        return string.Join(" ", new[] { "Capture", capture.Company ?? string.Empty, at }.Where(p => p.Length > 0));
    }

    /// <summary>The dataset's rows: one column per field the capture has, by field name.</summary>
    private static DataSetRows Rows(AxReportDataSetEntry dataSet, string table, DataSetRows captured, ICollection<string> notes)
    {
        List<string> columns = captured.Columns ?? [];
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < columns.Count; i++) index.TryAdd(columns[i], i);

        string prefix = table + ".1.";
        var result = new DataSetRows(dataSet.Name);
        var sources = new List<int>();
        var missing = new List<string>();
        foreach (AxReportFieldEntry field in dataSet.Fields.Where(f => !f.IsCalculated))
        {
            string alias = string.IsNullOrEmpty(field.Alias) ? field.Name : field.Alias;
            string column = alias.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? alias[prefix.Length..] : alias;
            if (!index.TryGetValue(column, out int source))
            {
                missing.Add(field.Name);
                continue;
            }
            result.Columns.Add(field.Name);
            sources.Add(source);
        }

        foreach (List<string>? row in captured.Rows ?? [])
            result.Rows.Add(sources.Select(s => row is not null && s < row.Count ? Value(row[s]) : null).ToList()!);

        if (missing.Count > 0)
            notes.Add($"{dataSet.Name}: {missing.Count} field(s) not in the capture, left empty: {string.Join(", ", missing.Take(5))}"
                      + (missing.Count > 5 ? $" and {missing.Count - 5} more." : "."));
        return result;
    }

    /// <summary>A captured value; the helper's first version wrote a date and time never set as its time alone: no value.</summary>
    private static string? Value(string? text) => text == "T00:00:00" ? null : text;

    /// <summary>A contract member sets the report parameter named after a given dataset and it, or after it alone.</summary>
    private static IEnumerable<NameValue> Parameters(CapturedData capture, AxReportFile file, IReadOnlyList<string> dataSets)
    {
        var names = file.Parameters.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (NameValue member in capture.Parameters.Where(p => !string.IsNullOrEmpty(p?.Name) && p.Value is not null))
        {
            foreach (string name in dataSets.Select(d => $"{d}_{member.Name}").Append(member.Name))
            {
                if (!names.Contains(name) || !set.Add(name)) continue;
                yield return new NameValue(file.Parameters.First(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).Name, member.Value);
            }
        }
    }
}

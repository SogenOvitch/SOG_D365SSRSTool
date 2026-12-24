using D365KnowledgeBase.Devbox;

namespace D365SSRSTool.Core.Catalog;

/// <summary>
/// The reports of a PackagesLocalDirectory, listed by path (Application Suite alone holds about 900 report files
/// and 326 MB: a report is read only when it is opened).
/// </summary>
public sealed class ReportCatalog
{
    private ReportCatalog(string packagesFolder, IReadOnlyList<ReportEntry> reports)
    {
        PackagesFolder = packagesFolder;
        Reports = reports;
        Models = reports.Select(r => r.Model).Distinct(StringComparer.OrdinalIgnoreCase)
                        .Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public string PackagesFolder { get; }

    /// <summary>Every report, sorted by name then model.</summary>
    public IReadOnlyList<ReportEntry> Reports { get; }

    /// <summary>The models that hold at least one report, sorted.</summary>
    public IReadOnlyList<string> Models { get; }

    public static ReportCatalog Empty { get; } = new(string.Empty, []);

    /// <summary>Walks every model of <paramref name="packagesFolder"/> for its <c>AxReport</c> files.</summary>
    public static ReportCatalog Load(string packagesFolder)
    {
        List<ReportEntry> reports = ModelStore.EnumerateElements(packagesFolder, [AxElementTypes.Report])
            .Select(e => new ReportEntry(e.Name, e.Model, e.Package, e.FilePath))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Model, StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new ReportCatalog(packagesFolder, reports);
    }

    /// <summary>This catalog with one more report, just created.</summary>
    public ReportCatalog With(ReportEntry report) =>
        new(PackagesFolder, [.. Reports.Append(report).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Model, StringComparer.OrdinalIgnoreCase)]);

    /// <summary>
    /// The reports of <paramref name="model"/> (null or empty: every model) whose name contains
    /// <paramref name="text"/> (null or empty: all), case ignored.
    /// </summary>
    public IEnumerable<ReportEntry> Filter(string? model, string? text)
    {
        IEnumerable<ReportEntry> result = Reports;
        if (!string.IsNullOrEmpty(model))
            result = result.Where(r => string.Equals(r.Model, model, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(text))
        {
            string trimmed = text.Trim();
            result = result.Where(r => r.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase));
        }
        return result;
    }
}

using D365SSRSTool.Contracts;

namespace D365SSRSTool.Core.Preview;

/// <summary>
/// A data profile: what a preview of one report renders with, saved per user (never in a repository: it may hold
/// captured business data). The JSON file is the exchange format too: export, import, and later the X++ capture helper.
/// Values are written as <see cref="PreviewValues"/> formats them.
/// </summary>
public sealed class PreviewProfile
{
    /// <summary>The file format this version writes and reads; a newer one is refused.</summary>
    public const int CurrentFormat = 1;

    public int Format { get; set; } = CurrentFormat;

    /// <summary>The report it is for (the AxReport name).</summary>
    public string Report { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>Random rows for every dataset <see cref="DataSets"/> does not give.</summary>
    public int Rows { get; set; } = 3;

    /// <summary>Report parameter values set here; the others keep the value the preview chooses.</summary>
    public List<NameValue> Parameters { get; set; } = [];

    /// <summary>The datasets given row by row (by field name); a dataset given with no rows is empty.</summary>
    public List<DataSetRows> DataSets { get; set; } = [];
}

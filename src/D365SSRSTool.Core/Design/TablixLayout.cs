using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// A tablix's grid: every cell (body, headers, corner, empty ones included) and, per body row and column, the group
/// its leaf member belongs to (the handles Visual Studio shows beside a selected tablix).
/// </summary>
public sealed record TablixLayout(RdlReportItem Tablix, LayoutRect Rect, IReadOnlyList<LayoutRect> Cells,
                                  IReadOnlyList<TablixBand> Rows, IReadOnlyList<TablixBand> Columns);

/// <summary>
/// One body row (or column) of a tablix: where it is, and its member path, such as <c>Customer / Details</c>;
/// <c>(static)</c> for a member without a group.
/// </summary>
public sealed record TablixBand(double Start, double Size, string Groups)
{
    /// <summary>The groups around the band, outermost first (what the bars draw as brackets).</summary>
    public IReadOnlyList<string> Path { get; init; } = [];

    /// <summary>The innermost group is a details group (no group expression): Visual Studio marks its row with three lines.</summary>
    public bool Details { get; init; }
}

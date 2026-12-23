using System.Text.RegularExpressions;
using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// Add total, by the rules of Visual Studio's designer (its <c>TablixReportItem.AddTotalForMember</c>): a row beside a
/// row group, kept with it, or a column beside a column group, each cell totalling the cell of the group's row (column)
/// it is styled as. A textbox showing one numeric field gives its <c>Sum</c>, one starting with an aggregate that same
/// expression, any other an empty cell; <c>Total</c> goes in the group's header cell (else in the first header inside
/// it: the groups added here have none of their own), and the headers inside the group that are constants or labels
/// (the names of its columns) are repeated under it. Differences: rows of the group with nothing to total get no
/// row (Visual Studio adds an empty one for each); an aggregate over the group itself is left out (out of its
/// scope there, the report would not publish); and, for D365's reports, a field shown blank when it is zero is summed
/// too, and a total also takes the format and alignment its field has by an expression valid in any scope (Visual
/// Studio copies a constant <c>Format</c> only), else the format of the field's extended data type
/// (<see cref="NumberFormats"/>), which the server only gives a field shown alone.
/// </summary>
public sealed partial class TablixEditor
{
    private static readonly Regex FieldPattern = new(@"^=\s*Fields!(\w+)\.Value\s*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // What a total cell shows; Format is the one its field has from D365, null for a copied aggregate (it looks as its source).
    private sealed record Total(string Expression, string? Format);

    // =iif(Fields!X.Value = 0, "", Fields!X.Value), or space(0): how D365's reports leave a zero blank.
    private static readonly Regex BlankZeroPattern = new(
        @"^=\s*iif\s*\(\s*Fields!(\w+)\.Value\s*=\s*0\s*,\s*(?:""""|space\s*\(\s*0\s*\))\s*,\s*Fields!\1\.Value\s*\)\s*$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    // Functions that depend on where they are evaluated, without reading a field.
    private static readonly HashSet<string> ScopeFunctions = new(StringComparer.OrdinalIgnoreCase)
        { "RowNumber", "CountRows", "InScope", "Level", "RunningValue", "Previous", "Aggregate" };

    // The functions Visual Studio takes for an aggregate.
    private static readonly Regex AggregatePattern = new(
        @"^=\s*(Sum|Avg|Max|Min|Count|CountDistinct|StDev|StDevP|Var|VarP|First|Last|Previous|Aggregate)\s*\(", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// Adds a total row (column) before or after the group around body row (column) <paramref name="index"/>, or the
    /// group <paramref name="named"/>: one per row (column) of the group that shows something to total. Not totalled: the
    /// header and footer rows kept with a subgroup, the static columns beside one. Refused when nothing is.
    /// </summary>
    /// <param name="isNumeric">Whether a field of the tablix's dataset is a number.</param>
    /// <param name="formatOf">The <c>Format</c> a field of that dataset has from its extended data type, null when none.</param>
    /// <param name="newIndex">The first total row (column) in the body.</param>
    /// <param name="totals">The totals written, by column (row), of the first total row (column) and the next ones.</param>
    public IReadOnlyList<RdlChange> AddTotal(TablixAxis axis, int index, bool before, Func<string, bool> isNumeric, Func<string, string?> formatOf,
                                             out int newIndex, out IReadOnlyList<(int Across, string Expression)> totals, string? named = null)
    {
        bool byRow = axis == TablixAxis.Row;
        string line = byRow ? "row" : "column";
        IReadOnlyList<RdlTablixMember> leaves = Leaves(axis);
        CheckIndex(axis, index, leaves.Count);
        RdlTablixMember group = (named is not null ? FindGroup(named, out _) : NearestGroup(leaves[index]))
            ?? throw new TablixEditException($"{(byRow ? "Row" : "Column")} {index + 1} of {_item.Name} is in no {line} group: a total goes beside a group.");
        int first = IndexOf(leaves, FirstLeaf(group)), last = IndexOf(leaves, LastLeaf(group));
        IReadOnlyList<IReadOnlyList<RdlTablixCell>> rows = _tablix.Rows;
        RdlTablixCell?[,] owners = Owners(rows, Count(TablixAxis.Column));
        if (byRow) CheckNoRowSpanAcross(rows, before ? first : last + 1);

        HashSet<string> inside = new(GroupNames(group), StringComparer.OrdinalIgnoreCase);
        var sources = new List<(RdlTablixMember Leaf, int At, Dictionary<int, Total> Totals)>();
        foreach (RdlTablixMember leaf in TotalledLeaves(axis, group))
        {
            int at = IndexOf(leaves, leaf);
            var found = new Dictionary<int, Total>();
            for (int across = 0; across < owners.GetLength(byRow ? 1 : 0); across++)
            {
                (int r, int c) = byRow ? (at, across) : (across, at);
                if (owners[r, c] is { } cell && (cell.Row, cell.Column) == (r, c) && TotalOf(cell.Content, isNumeric, formatOf, inside) is { } total) found[across] = total;
            }
            if (found.Count > 0) sources.Add((leaf, at, found));
        }
        if (sources.Count == 0)
            throw new TablixEditException($"No cell of the group {group.GroupName} shows a numeric field alone or an aggregate: nothing to total. " +
                                          $"Insert {line}, outside the group, adds an empty {line}.");
        newIndex = before ? first : last + 1;
        totals = [.. sources.SelectMany(s => s.Totals.OrderBy(t => t.Key).Select(t => (t.Key, t.Value.Expression)))];

        Begin();
        try
        {
            double grown = 0;
            for (int i = 0; i < sources.Count; i++)
            {
                // Rows (columns) added before the group move its own: read again.
                if (i > 0) (rows, owners) = (_tablix.Rows, Owners(_tablix.Rows, Count(TablixAxis.Column)));
                (_, int at, Dictionary<int, Total> values) = sources[i];
                int reference = before ? at + i : at;
                grown += Inches(byRow ? InsertRow(rows, owners, reference, newIndex + i, totals: values) : InsertColumn(rows, owners, reference, newIndex + i, values));
            }

            bool repeats = byRow && RepeatsBeside(group, !before);
            List<XmlElement> members = byRow
                ? [.. sources.Select((s, i) => NewMember(PathFrom(group, s.Leaf), before ? "After" : "Before", null, i == 0 ? "Total" : null, repeats, staticHeaders: true))]
                : MirroredMembers(group, [.. sources.Select(s => s.Leaf.Element)], "Total");
            XmlElement anchor = group.Element;
            foreach (XmlElement member in members)
            {
                // Before the group, each goes right before it; after it, each after the one just added.
                _changes.Add(RdlChange.InsertElement(before ? group.Element : anchor, member, after: !before));
                anchor = member;
            }
            Resize(axis, grown);
            return [.. _changes];
        }
        catch
        {
            Rollback();
            throw;
        }
    }

    // The rows a total sums: the group's, without those kept with a subgroup (its headers and footers). Columns are
    // never kept with a group: the static ones beside a subgroup (its totals) are left out instead.
    private IEnumerable<RdlTablixMember> TotalledLeaves(TablixAxis axis, RdlTablixMember member)
    {
        if (member.IsLeaf) return [member];
        bool groupsOnly = axis == TablixAxis.Column && !member.IsStatic && member.Children.Any(HoldsGroup);
        return member.Children.Where(c => (Child(c.Element, "KeepWithGroup") is not { } keep || keep.InnerText.Trim() == "None") && (!groupsOnly || HoldsGroup(c)))
                              .SelectMany(c => TotalledLeaves(axis, c));
    }

    private static bool HoldsGroup(RdlTablixMember member) => !member.IsStatic || member.Children.Any(HoldsGroup);

    // Static members laid out as those of a group that lead to the given leaves, a header wherever they have one: one
    // for a group with a header (it spans the total columns, as in Visual Studio), else one per leaf.
    private List<XmlElement> MirroredMembers(RdlTablixMember member, HashSet<XmlElement> leaves, string? headerValue)
    {
        bool header = Child(member.Element, "TablixHeader") is not null;
        List<XmlElement> inner = [.. member.Children.SelectMany(c => MirroredMembers(c, leaves, StaticHeader(c) ?? (header ? null : headerValue)))];
        if (inner.Count == 0 && !leaves.Contains(member.Element)) return [];
        if (!header) return member.IsLeaf ? [E("TablixMember")] : inner;

        XmlElement mirrored = E("TablixMember", E("TablixHeader", E("Size", member.HeaderSize ?? "1in"), E("CellContents", NewTextbox(member.HeaderContent, headerValue))));
        if (inner.Count > 1 || inner is [{ HasChildNodes: true }]) mirrored.AppendChild(E("TablixMembers", [.. inner]));
        return [mirrored];
    }

    // The text of a static member's header when it says the same anywhere, a constant or a label (=Labels!@SYS1, which
    // Visual Studio leaves out): the name of its column, true beside the group too.
    private static string? StaticHeader(RdlTablixMember member) =>
        member.IsStatic && member.HeaderContent is { Kind: "Textbox", TextRuns: [{ Value: { } value }] } && (!value.TrimStart().StartsWith('=') || IsScopeFree(value.Trim())) ? value : null;

    private static IEnumerable<string> GroupNames(RdlTablixMember member) =>
        (member.GroupName is { } name ? [name] : Array.Empty<string>()).Concat(member.Children.SelectMany(GroupNames));

    private static Total? TotalOf(RdlReportItem? source, Func<string, bool> isNumeric, Func<string, string?> formatOf, HashSet<string> inside)
    {
        if (source is not { Kind: "Textbox", TextRuns: [var run] } || run.Value is not { } value) return null;
        if (AggregatePattern.IsMatch(value))
            return RdlExpression.Tokenize(value).Any(t => t.Text.Length > 2 && t.Text[0] == '"' && inside.Contains(t.Text[1..^1])) ? null : new Total(value.Trim(), null);
        Match field = FieldPattern.Match(value);
        if (!field.Success) field = BlankZeroPattern.Match(value);
        string name = field.Groups[1].Value;
        return field.Success && isNumeric(name) ? new Total($"=Sum(Fields!{name}.Value)", formatOf(name)) : null;
    }

    // An expression that gives the same in any row: a constant (="Right"), or one of parameters and globals only
    // (D365's GetExtendedDataTypeFormat("AmountMST", Parameters!AX_RenderingCulture.Value)).
    private static bool IsScopeFree(string expression) =>
        RdlExpression.References(expression).All(r => r.Collection is "Parameters" or "Globals" or "User" or "Labels")
        && !RdlExpression.Tokenize(expression).Any(t => t.Kind == RdlTokenKind.Identifier && ScopeFunctions.Contains(t.Text));

    // The static rows between two groups must all have the same RepeatOnNewPage, or the report does not publish
    // (rsInvalidRepeatOnNewPage): a row put beside a group takes that of the static row already there.
    private bool RepeatsBeside(RdlTablixMember group, bool after)
    {
        XmlNode? node = group.Element;
        do node = after ? node.NextSibling : node.PreviousSibling;
        while (node is not null and not XmlElement);
        return node is XmlElement { LocalName: "TablixMember" } beside && Child(beside, "Group") is null
               && Child(beside, "RepeatOnNewPage")?.InnerText.Trim() == "true";
    }
}

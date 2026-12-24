using System.Text.RegularExpressions;
using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// The sorts and filters of what is selected, a tablix group or a whole tablix: the same rows of the properties panel
/// and the same slots of the bottom pane, one undo step an edit. A row per entry and an empty one that adds; an entry
/// emptied goes. A filter lacking its value waits in the panel.
/// </summary>
public sealed partial class DesignViewModel
{
    private const string SortGroup = "Sort", FilterGroup = "Filters";

    private static readonly string[] Directions = ["Ascending", "Descending"];

    // Filters typed but not complete yet, by index (the count: a new one), for the element and the filters they were typed on.
    private readonly Dictionary<int, TablixGroupFilter> _pendingFilters = [];
    private XmlElement? _pendingOwner;
    private IReadOnlyList<TablixGroupFilter> _pendingOn = [];

    /// <summary>What sorts and filters: a group's member or a tablix, and the tablix it is of.</summary>
    private sealed record DataOwner(RdlReportItem Tablix, XmlElement Element, TablixDataProperties Data);

    private DataOwner? SelectedDataOwner()
    {
        if (Document is not { } document) return null;
        if (SelectedGroup is { } group)
        {
            TablixGroupProperties read = new TablixEditor(document, group.Tablix).GroupProperties(group.Name, out _);
            return new DataOwner(group.Tablix, group.Member.Element, new TablixDataProperties(read.Sorts, read.Filters ?? []));
        }
        return SelectedItem is { Kind: "Tablix" } tablix && _selection.Count == 1 && tablix.AsTablix() is not null
            ? new DataOwner(tablix, tablix.Element, new TablixEditor(document, tablix).DataProperties())
            : null;
    }

    private string? SetData(Func<TablixDataProperties, TablixDataProperties> change)
    {
        if (Document is not { } document || SelectedDataOwner() is not { } owner) return Refuse("Select a table or a group first.");
        TablixDataProperties wanted = change(owner.Data);
        if (SelectedGroup is not null) return SetGroup(p => p with { Sorts = wanted.Sorts, Filters = wanted.Filters });
        try
        {
            var editor = new TablixEditor(document, owner.Tablix);
            IReadOnlyList<RdlChange> changes = editor.SetDataProperties(wanted);
            if (changes.Count == 0) return null;
            TablixDataProperties after = editor.DataProperties();
            Do(new DesignEdit($"{owner.Tablix.Name} changed", changes));
            Status = $"Changed {owner.Tablix.Name}: {string.Join("; ", Differences(owner.Data, after))}.";
            return null;
        }
        catch (TablixEditException ex)
        {
            return Refuse(ex.Message);
        }
    }

    private static IEnumerable<string> Differences(TablixDataProperties before, TablixDataProperties after)
    {
        if (!after.Sorts.SequenceEqual(before.Sorts))
            yield return after.Sorts.Count == 0 ? "not sorted" : "sorted by " + string.Join(", ", after.Sorts.Select(s => s.Expression + (s.Descending ? " (descending)" : "")));
        if (!after.Filters.SequenceEqual(before.Filters))
            yield return after.Filters.Count == 0 ? "not filtered" : "filtered on " + string.Join(", ", after.Filters.Select(f => $"{f.Expression} {f.Operator} {string.Join(" | ", f.Values)}"));
    }

    private IEnumerable<PropertyRow> SortRows(DataOwner owner)
    {
        IReadOnlyList<string> fields = FieldExpressions(owner.Tablix);
        IReadOnlyList<TablixGroupSort> sorts = owner.Data.Sorts;
        for (int i = 0; i < sorts.Count; i++)
        {
            int at = i;
            yield return new PropertyRow(SortGroup, $"Sort {i + 1}", sorts[i].Expression) { Suggestions = fields, Set = SetSort(i), CanRemove = true };
            yield return new PropertyRow(SortGroup, "  Direction", Directions[sorts[i].Descending ? 1 : 0])
            {
                Choices = Directions,
                Set = text => SetData(d => d with { Sorts = Edited(d.Sorts, at, d.Sorts[at] with { Descending = text == Directions[1] }) }),
            };
        }
        yield return new PropertyRow(SortGroup, "Add sort", string.Empty) { Suggestions = fields, Set = SetSort(sorts.Count) };
    }

    private IEnumerable<PropertyRow> FilterRows(DataOwner owner)
    {
        IReadOnlyList<string> fields = FieldExpressions(owner.Tablix);
        IReadOnlyList<TablixGroupFilter> filters = PendingOver(owner);
        for (int i = 0; i < filters.Count; i++)
        {
            int at = i;
            TablixGroupFilter filter = filters[i];
            yield return new PropertyRow(FilterGroup, $"Filter {i + 1}", filter.Expression)
                { Suggestions = fields, Set = text => SetFilter(at, f => f with { Expression = text }), CanRemove = true };
            yield return new PropertyRow(FilterGroup, "  Operator", filter.Operator)
                { Choices = TablixEditor.FilterOperators, Set = text => SetFilter(at, f => WithOperator(f, text.Length == 0 ? "Equal" : text)) };
            // One row a value; an empty one more where the operator takes more.
            int values = Math.Max(filter.Values.Count, filter.Operator == "Between" ? 2 : filter.Operator == "In" ? filter.Values.Count + 1 : 1);
            for (int v = 0; v < values; v++)
            {
                int value = v;
                yield return new PropertyRow(FilterGroup, values == 1 ? "  Value" : $"  Value {v + 1}", v < filter.Values.Count ? filter.Values[v].Text : string.Empty)
                    { Set = text => SetFilter(at, f => WithValue(f, value, text)) };
            }
            if (filter.Values.FirstOrDefault(v => v.IsConstant) is { } constant)
                yield return new PropertyRow(FilterGroup, "  Value type", constant.TypeName)
                    { Choices = TablixFilterValue.Types, Set = text => SetFilter(at, f => WithType(f, text.Length == 0 ? TablixFilterValue.Types[0] : text)) };
        }
        if (filters.Count == owner.Data.Filters.Count)                           // one new filter at a time
            yield return new PropertyRow(FilterGroup, "Add filter", string.Empty)
                { Suggestions = fields, Set = text => SetFilter(filters.Count, f => f with { Expression = text }) };
    }

    // The bottom pane's slots of the sorts and filters.
    private List<ExpressionSlot> SortSlots(XmlElement? sortExpressions)
    {
        List<XmlElement> sorts = [.. Under(sortExpressions, "SortExpression").Select(s => RdlItems.Child(s, "Value")).OfType<XmlElement>()];
        List<ExpressionSlot> slots = [.. sorts.Select((s, i) => ListSlot(SortGroup, $"Sort {i + 1}", s, SetSort(i)))];
        slots.Add(ListSlot(SortGroup, "Add sort", null, Then($"{SortGroup}/Sort {sorts.Count + 1}", SetSort(sorts.Count))));
        return slots;
    }

    private List<ExpressionSlot> FilterSlots(XmlElement? filtersElement)
    {
        var slots = new List<ExpressionSlot>();
        List<XmlElement> filters = Under(filtersElement, "Filter");
        for (int i = 0; i < filters.Count; i++)
        {
            int at = i;
            if (RdlItems.Child(filters[i], "FilterExpression") is { } expression)
                slots.Add(ListSlot(FilterGroup, $"Filter {i + 1}", expression, text => SetFilter(at, f => f with { Expression = text })));
            List<XmlElement> values = Under(RdlItems.Child(filters[i], "FilterValues"), "FilterValue");
            for (int v = 0; v < values.Count; v++)
            {
                int value = v;
                slots.Add(ListSlot(FilterGroup, $"Filter {i + 1} value" + (values.Count == 1 ? string.Empty : $" {v + 1}"), values[v], text => SetFilter(at, f => WithValue(f, value, text))));
            }
        }
        return slots;
    }

    private static List<XmlElement> Under(XmlElement? parent, string name) =>
        [.. parent?.ChildNodes.OfType<XmlElement>().Where(e => e.LocalName == name) ?? []];

    // An entry of a list of expressions as a slot: set through the list it is in, not on its element.
    private static ExpressionSlot ListSlot(string kind, string name, XmlElement? element, Func<string, string?> set) =>
        new(kind, name, element?.ParentNode is XmlElement parent ? [new SlotTarget(parent, element.LocalName, element)] : []) { Set = set };

    private Func<string, string?> SetSort(int index) => text => SetData(d => d with
    {
        Sorts = Edited(d.Sorts, index, text.Trim().Length == 0 ? null : index < d.Sorts.Count ? d.Sorts[index] with { Expression = text } : new TablixGroupSort(text)),
    });

    // A filter's expression, operator or value: written once the filter is complete, kept in the panel until then.
    private string? SetFilter(int index, Func<TablixGroupFilter, TablixGroupFilter> change)
    {
        if (SelectedDataOwner() is not { } owner) return Refuse("Select a table or a group first.");
        IReadOnlyList<TablixGroupFilter> written = owner.Data.Filters, shown = PendingOver(owner);
        TablixGroupFilter filter = change(index < shown.Count ? shown[index] : new TablixGroupFilter(string.Empty, "Equal", []));

        bool emptied = filter.Expression.Trim().Length == 0;
        if (!emptied && TablixEditor.FilterProblem(filter) is { } problem)
        {
            _pendingFilters[index] = filter;
            ShowSelectionPanels();
            Status = $"{problem} Not applied until then.";
            return null;
        }
        if (emptied && index >= written.Count)
        {
            _pendingFilters.Remove(index);
            ShowSelectionPanels();
            return null;
        }
        _pendingFilters.Remove(index);
        Dictionary<int, TablixGroupFilter> others = emptied ? [] : new(_pendingFilters);     // the ones after a removed one would move
        string? refused = SetData(d => d with { Filters = Edited(d.Filters, index, emptied ? null : filter) });
        if (refused is not null || others.Count == 0) return refused;
        KeepPending(others);
        return null;
    }

    // A value typed: a constant is what the one it replaces was, else what the filter's field is.
    private TablixGroupFilter WithValue(TablixGroupFilter filter, int index, string text)
    {
        if (text.Trim().Length == 0) return filter with { Values = Edited(filter.Values, index, null) };
        var value = new TablixFilterValue(text.Trim());
        if (value.IsConstant)
            value = value with { Type = index < filter.Values.Count && filter.Values[index].IsConstant ? filter.Values[index].Type : ConstantType(filter) };
        return filter with { Values = Edited(filter.Values, index, value) };
    }

    private static TablixGroupFilter WithType(TablixGroupFilter filter, string type) =>
        filter with { Values = [.. filter.Values.Select(v => v.IsConstant ? v with { Type = type == TablixFilterValue.Types[0] ? null : type } : v)] };

    // TopN and the like count: their value is a number whatever the field is.
    private static TablixGroupFilter WithOperator(TablixGroupFilter filter, string op) =>
        Counts(op) && !Counts(filter.Operator) ? WithType(filter, "Integer") with { Operator = op } : filter with { Operator = op };

    private static bool Counts(string op) => op is "TopN" or "BottomN" or "TopPercent" or "BottomPercent";

    [GeneratedRegex(@"^=\s*(?:(\w+)\s*\(\s*)?Fields!(\w+)\.Value\s*(?:,\s*""[^""]*""\s*)?\)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex FieldOrAggregate();

    // What a constant compared with the filter's expression is: as its field, or the aggregate of one; null (text) when unknown.
    private string? ConstantType(TablixGroupFilter filter)
    {
        if (Counts(filter.Operator)) return "Integer";
        if (filter.Operator == "Like" || SelectedDataOwner() is not { } owner || FieldOrAggregate().Match(filter.Expression) is not { Success: true } read) return null;
        if (read.Groups[1].Value.StartsWith("Count", StringComparison.OrdinalIgnoreCase)) return "Integer";
        return FieldsOf(owner.Tablix.DataSetName ?? _onlyDataSet).FirstOrDefault(f => f.Name.Equals(read.Groups[2].Value, StringComparison.OrdinalIgnoreCase))?.Detail switch
        {
            "Byte" or "Int16" or "Int32" or "Int64" => "Integer",
            "Decimal" or "Double" or "Single" => "Float",
            "Boolean" => "Boolean",
            "DateTime" => "DateTime",
            _ => null,
        };
    }

    // The filters as the panel shows them: those written, with the incomplete ones typed over them. Typed on other
    // filters (another group or table, an undo), they are dropped.
    private IReadOnlyList<TablixGroupFilter> PendingOver(DataOwner owner)
    {
        IReadOnlyList<TablixGroupFilter> written = owner.Data.Filters;
        if (_pendingOwner != owner.Element || !_pendingOn.SequenceEqual(written))
        {
            _pendingFilters.Clear();
            _pendingOwner = owner.Element;
            _pendingOn = written;
        }
        List<TablixGroupFilter> shown = [.. written];
        foreach ((int index, TablixGroupFilter filter) in _pendingFilters.OrderBy(p => p.Key)) shown = Edited(shown, index, filter);
        return shown;
    }

    // Another filter was written: the incomplete ones stay in the panel, on the filters as they are now.
    private void KeepPending(Dictionary<int, TablixGroupFilter> pending)
    {
        foreach ((int index, TablixGroupFilter filter) in pending) _pendingFilters[index] = filter;
        string status = Status;
        ShowSelectionPanels();
        Status = status;
    }
}

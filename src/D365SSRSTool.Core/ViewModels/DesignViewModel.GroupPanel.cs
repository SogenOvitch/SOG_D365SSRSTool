using System.Xml;
using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// Step D: a tablix group selected (in the outline, or from the design's menu) as items and page parts are. Its
/// properties are rows of the properties panel, its expressions are also slots of the bottom pane; both write through
/// <see cref="SetGroupProperties"/>, one undo step an edit. A list (group expressions, sorts, filters, variables) has a
/// row per entry and an empty one that adds; an entry emptied goes. A filter lacking its value waits in the panel.
/// </summary>
public sealed partial class DesignViewModel
{
    private static readonly string[] Directions = ["Ascending", "Descending"];

    /// <summary>The tablix group selected; null when items or a page part are, or nothing. Selecting one clears those.</summary>
    [ObservableProperty]
    public partial TablixGroup? SelectedGroup { get; set; }

    // Filters typed but not complete yet, by index (the count: a new one), for the group and the filters they were typed on.
    private readonly Dictionary<int, TablixGroupFilter> _pendingFilters = [];
    private XmlElement? _pendingMember;
    private IReadOnlyList<TablixGroupFilter> _pendingOn = [];

    partial void OnSelectedGroupChanged(TablixGroup? value)
    {
        if (value is not null) ShowSectionOf(value.Tablix.Element);
        if (value is not null) SelectedPart = null;
        if (value is not null) SelectedLines = null;
        if (value is not null && _selection.Count > 0) SetSelection([]);      // shows the group
        else ShowSelectionPanels();
    }

    /// <summary>Selects the group of that name (names are unique in a report). False when there is none.</summary>
    public bool SelectGroup(string name)
    {
        TablixGroup? group = Document?.AllItems().Where(i => i.Kind == "Tablix").SelectMany(TablixGroup.In)
                                      .FirstOrDefault(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (group is null) return false;
        SelectedGroup = group;
        return true;
    }

    /// <summary>What an edit's title says it is of: the item, "3 items", the page part, the group, "row 3 of Lines".</summary>
    private string SelectionTitle() =>
        _selection.Count > 1 ? $"{_selection.Count} items"
        : SelectedItem?.Name ?? (SelectedPart is { } part ? PartTitle(part) : SelectedGroup is { } group ? $"the group {group.Name}" : SelectedLines?.Title ?? "the design");

    // The body cell the tablix commands start from when a group is selected: its first row (column).
    private static TablixCellRef? CellOf(TablixGroup group)
    {
        if (group.Tablix.AsTablix() is not { } tablix) return null;
        IReadOnlyList<RdlTablixMember> leaves = group.Axis == TablixAxis.Row ? tablix.RowLeaves : tablix.ColumnLeaves;
        for (int i = 0; i < leaves.Count; i++)
            if (IsUnder(leaves[i].Element, group.Member.Element))
                return new TablixCellRef(group.Tablix, group.Axis == TablixAxis.Row ? i : 0, group.Axis == TablixAxis.Row ? 0 : i);
        return null;
    }

    // The group selected when it is on that axis: the commands act on it, not on the nearest group of its first row.
    private string? NamedGroup(TablixAxis axis) => SelectedGroup is { } group && group.Axis == axis ? group.Name : null;

    // The panels show the group: its properties, its expressions, its RDL; the outline marks its node.
    private void ShowGroup(TablixGroup group)
    {
        if (Document is not { } document) return;
        SelectNode(group.Member.Element);
        TablixGroupProperties properties = new TablixEditor(document, group.Tablix).GroupProperties(group.Name, out _);
        foreach (PropertyRow row in GroupRows(group, properties)) Properties.Add(row);
        FillSlots(GroupSlots(group, properties));
        string xml = string.Join(Environment.NewLine + Environment.NewLine,
                                 group.Member.Element.ChildNodes.OfType<XmlElement>().Where(e => e.LocalName is not ("TablixMembers" or "TablixHeader")).Select(e => e.OuterXml));
        SelectedXml = xml.Length <= MaxXmlLength ? xml : xml[..MaxXmlLength] + $"{Environment.NewLine}... ({xml.Length:N0} characters, cut)";
    }

    private IEnumerable<PropertyRow> GroupRows(TablixGroup group, TablixGroupProperties read)
    {
        const string General = "General", On = "Group on", Sort = "Sort", Visibility = "Visibility", Filters = "Filters", Variables = "Variables";
        IReadOnlyList<string> fields = FieldExpressions(group.Tablix);

        yield return new PropertyRow(General, "Kind", $"{group.Kind} of {group.Tablix.Name}");
        yield return new PropertyRow(General, "Name", read.Name) { Set = text => SetGroup(p => p with { Name = text }) };
        (int first, int last) = GroupLines(group);
        yield return new PropertyRow(General, group.Axis == TablixAxis.Row ? "Rows" : "Columns", first == last ? $"{first + 1}" : $"{first + 1} to {last + 1}");
        int uses = ScopeUses(read.Name).Count();
        if (uses > 0) yield return new PropertyRow(General, "Scope of", uses == 1 ? "1 expression (follows a rename)" : $"{uses} expressions (follow a rename)");

        for (int i = 0; i < read.Expressions.Count; i++)
            yield return new PropertyRow(On, $"Group on {i + 1}", read.Expressions[i]) { Suggestions = fields, Set = SetExpression(i), CanRemove = true };
        yield return new PropertyRow(On, "Add group on", string.Empty) { Suggestions = fields, Set = SetExpression(read.Expressions.Count) };

        for (int i = 0; i < read.Sorts.Count; i++)
        {
            int at = i;
            yield return new PropertyRow(Sort, $"Sort {i + 1}", read.Sorts[i].Expression) { Suggestions = fields, Set = SetSort(i), CanRemove = true };
            yield return new PropertyRow(Sort, "  Direction", Directions[read.Sorts[i].Descending ? 1 : 0])
            {
                Choices = Directions,
                Set = text => SetGroup(p => p with { Sorts = Edited(p.Sorts, at, p.Sorts[at] with { Descending = text == Directions[1] }) }),
            };
        }
        yield return new PropertyRow(Sort, "Add sort", string.Empty) { Suggestions = fields, Set = SetSort(read.Sorts.Count) };

        yield return new PropertyRow("Page break", "PageBreak", read.PageBreak)
            { Choices = TablixEditor.PageBreaks, Set = text => SetGroup(p => p with { PageBreak = text.Length == 0 ? "None" : text }) };

        yield return new PropertyRow(Visibility, "Hidden", read.Hidden) { Suggestions = Booleans, Set = text => SetGroup(p => p with { Hidden = text }) };
        yield return new PropertyRow(Visibility, "ToggleItem", read.ToggleItem) { Suggestions = TextboxNames(), Set = text => SetGroup(p => p with { ToggleItem = text }) };

        IReadOnlyList<TablixGroupFilter> filters = PendingOver(group, read.Filters ?? []);
        for (int i = 0; i < filters.Count; i++)
        {
            int at = i;
            TablixGroupFilter filter = filters[i];
            yield return new PropertyRow(Filters, $"Filter {i + 1}", filter.Expression)
                { Suggestions = fields, Set = text => SetFilter(at, f => f with { Expression = text }), CanRemove = true };
            yield return new PropertyRow(Filters, "  Operator", filter.Operator)
                { Choices = TablixEditor.FilterOperators, Set = text => SetFilter(at, f => f with { Operator = text.Length == 0 ? "Equal" : text }) };
            // One row a value; an empty one more where the operator takes more.
            int values = Math.Max(filter.Values.Count, filter.Operator == "Between" ? 2 : filter.Operator == "In" ? filter.Values.Count + 1 : 1);
            for (int v = 0; v < values; v++)
            {
                int value = v;
                yield return new PropertyRow(Filters, values == 1 ? "  Value" : $"  Value {v + 1}", v < filter.Values.Count ? filter.Values[v] : string.Empty)
                    { Set = text => SetFilter(at, f => f with { Values = Edited(f.Values, value, text.Length == 0 ? null : text) }) };
            }
        }
        if (filters.Count == (read.Filters?.Count ?? 0))                         // one new filter at a time
            yield return new PropertyRow(Filters, "Add filter", string.Empty)
                { Suggestions = fields, Set = text => SetFilter(filters.Count, f => f with { Expression = text }) };

        IReadOnlyList<TablixGroupVariable> variables = read.Variables ?? [];
        for (int i = 0; i < variables.Count; i++)
        {
            int at = i;
            yield return new PropertyRow(Variables, $"Variable {i + 1}", variables[i].Name) { Set = SetVariable(i), CanRemove = true };
            yield return new PropertyRow(Variables, "  Value", variables[i].Value)
                { Set = text => SetGroup(p => p with { Variables = Edited(p.Variables!, at, p.Variables![at] with { Value = text }) }) };
        }
        yield return new PropertyRow(Variables, "Add variable", string.Empty) { Set = SetVariable(variables.Count) };
    }

    // The bottom pane's slots: what is written once in the group, then its lists of expressions.
    private IReadOnlyList<ExpressionSlot> GroupSlots(TablixGroup group, TablixGroupProperties read)
    {
        const string On = "Group on", Sort = "Sort", Filters = "Filters", Variables = "Variables";
        XmlElement member = group.Member.Element;
        var slots = new List<ExpressionSlot>();
        void Add(string kind, string name, XmlElement? element, Func<string, string?> set) =>
            slots.Add(new ExpressionSlot(kind, name, element?.ParentNode is XmlElement parent ? [new SlotTarget(parent, element.LocalName, element)] : []) { Set = set });
        List<XmlElement> At(string path) => [.. member.SelectNodes(string.Concat(path.Split('/').Select(n => $"/*[local-name()='{n}']"))[1..])!.Cast<XmlElement>()];

        List<XmlElement> expressions = At("Group/GroupExpressions/GroupExpression");
        for (int i = 0; i < expressions.Count; i++) Add(On, $"Group on {i + 1}", expressions[i], SetExpression(i));
        Add(On, "Add group on", null, Then($"{On}/Group on {expressions.Count + 1}", SetExpression(expressions.Count)));

        List<XmlElement> sorts = At("SortExpressions/SortExpression/Value");
        for (int i = 0; i < sorts.Count; i++) Add(Sort, $"Sort {i + 1}", sorts[i], SetSort(i));
        Add(Sort, "Add sort", null, Then($"{Sort}/Sort {sorts.Count + 1}", SetSort(sorts.Count)));

        List<XmlElement> filters = At("Group/Filters/Filter");
        for (int i = 0; i < filters.Count; i++)
        {
            int at = i;
            if (RdlItems.Child(filters[i], "FilterExpression") is { } expression)
                Add(Filters, $"Filter {i + 1}", expression, text => SetFilter(at, f => f with { Expression = text }));
            List<XmlElement> values = [.. RdlItems.Child(filters[i], "FilterValues")?.ChildNodes.OfType<XmlElement>() ?? []];
            for (int v = 0; v < values.Count; v++)
            {
                int value = v;
                Add(Filters, $"Filter {i + 1} value" + (values.Count == 1 ? string.Empty : $" {v + 1}"), values[v],
                    text => SetFilter(at, f => f with { Values = Edited(f.Values, value, text.Length == 0 ? null : text) }));
            }
        }

        List<XmlElement> variables = At("Group/Variables/Variable");
        for (int i = 0; i < variables.Count; i++)
        {
            int at = i;
            Add(Variables, variables[i].GetAttribute("Name"), RdlItems.Child(variables[i], "Value"),
                text => SetGroup(p => p with { Variables = Edited(p.Variables!, at, p.Variables![at] with { Value = text }) }));
        }
        slots.AddRange(SlotCatalog.Of(group.Member));
        return slots;
    }

    // An entry added from its empty slot: the slot it becomes is chosen next.
    private Func<string, string?> Then(string key, Func<string, string?> set) => text =>
    {
        (string? before, _preferredSlot) = (_preferredSlot, key);
        string? refused = set(text);
        if (refused is not null || text.Trim().Length == 0) _preferredSlot = before;
        return refused;
    };

    private Func<string, string?> SetExpression(int index) =>
        text => SetGroup(p => p with { Expressions = Edited(p.Expressions, index, text.Trim().Length == 0 ? null : text) });

    private Func<string, string?> SetSort(int index) => text => SetGroup(p => p with
    {
        Sorts = Edited(p.Sorts, index, text.Trim().Length == 0 ? null : index < p.Sorts.Count ? p.Sorts[index] with { Expression = text } : new TablixGroupSort(text)),
    });

    private Func<string, string?> SetVariable(int index) => text => SetGroup(p => p with
    {
        Variables = Edited(p.Variables!, index, text.Trim().Length == 0 ? null : index < p.Variables!.Count ? p.Variables[index] with { Name = text } : new TablixGroupVariable(text, string.Empty)),
    });

    // The list with one entry replaced, added (index past the end) or, for null, taken away.
    private static List<T> Edited<T>(IReadOnlyList<T> list, int index, T? entry) where T : class
    {
        List<T> edited = [.. list];
        if (index < edited.Count)
        {
            if (entry is null) edited.RemoveAt(index);
            else edited[index] = entry;
        }
        else if (entry is not null) edited.Add(entry);
        return edited;
    }

    private string? SetGroup(Func<TablixGroupProperties, TablixGroupProperties> change)
    {
        if (Document is not { } document || SelectedGroup is not { } group) return Refuse("Select a group first.");
        string name = group.Name;
        return SetGroupProperties(name, change(new TablixEditor(document, group.Tablix).GroupProperties(name, out _)));
    }

    // A filter's expression, operator or value: written once the filter is complete, kept in the panel until then.
    private string? SetFilter(int index, Func<TablixGroupFilter, TablixGroupFilter> change)
    {
        if (Document is not { } document || SelectedGroup is not { } group) return Refuse("Select a group first.");
        IReadOnlyList<TablixGroupFilter> written = new TablixEditor(document, group.Tablix).GroupProperties(group.Name, out _).Filters ?? [];
        IReadOnlyList<TablixGroupFilter> shown = PendingOver(group, written);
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
        string? refused = SetGroup(p => p with { Filters = Edited(p.Filters!, index, emptied ? null : filter) });
        if (refused is not null || others.Count == 0) return refused;
        KeepPending(group, others);
        return null;
    }

    // The filters as the panel shows them: those written, with the incomplete ones typed over them. Typed on other
    // filters (another group, an undo), they are dropped.
    private IReadOnlyList<TablixGroupFilter> PendingOver(TablixGroup group, IReadOnlyList<TablixGroupFilter> written)
    {
        if (_pendingMember != group.Member.Element || !_pendingOn.SequenceEqual(written))
        {
            _pendingFilters.Clear();
            _pendingMember = group.Member.Element;
            _pendingOn = written;
        }
        List<TablixGroupFilter> shown = [.. written];
        foreach ((int index, TablixGroupFilter filter) in _pendingFilters.OrderBy(p => p.Key)) shown = Edited(shown, index, filter);
        return shown;
    }

    // Another filter was written: the incomplete ones stay in the panel, on the filters as they are now.
    private void KeepPending(TablixGroup group, Dictionary<int, TablixGroupFilter> pending)
    {
        foreach ((int index, TablixGroupFilter filter) in pending) _pendingFilters[index] = filter;
        _pendingMember = group.Member.Element;
        string status = Status;
        ShowSelectionPanels();
        Status = status;
    }

    private List<string> TextboxNames() =>
        [.. Document!.AllItems().Where(i => i.Kind == "Textbox").Select(i => i.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)];

    /// <summary>The first and last body row (column) of a group.</summary>
    public static (int First, int Last) GroupLines(TablixGroup group)
    {
        if (group.Tablix.AsTablix() is not { } tablix) return (0, 0);
        List<int> lines = [.. (group.Axis == TablixAxis.Row ? tablix.RowLeaves : tablix.ColumnLeaves)
            .Select((leaf, i) => IsUnder(leaf.Element, group.Member.Element) ? i : -1).Where(i => i >= 0)];
        return lines.Count == 0 ? (0, 0) : (lines[0], lines[^1]);
    }
}

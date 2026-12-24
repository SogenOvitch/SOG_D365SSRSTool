using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>A sort of a tablix or of one of its groups: the expression and its direction.</summary>
public sealed record TablixGroupSort(string Expression, bool Descending = false);

/// <summary>
/// The properties of a tablix group D365's designs set (a sample of 14 reports: group expressions, sorting, page
/// breaks, visibility): its name, the expressions it groups by (none: a details group), its sorts, where pages break
/// (<c>None</c>, <c>Start</c>, <c>End</c>, <c>StartAndEnd</c>, <c>Between</c>), and its member's visibility: <c>Hidden</c>
/// (empty: shown; <c>true</c>, <c>false</c> or an expression) and the textbox that toggles it (empty: none); its filters
/// and variables (null: left as they are).
/// </summary>
public sealed record TablixGroupProperties(string Name, IReadOnlyList<string> Expressions, IReadOnlyList<TablixGroupSort> Sorts,
                                           string PageBreak = "None", string Hidden = "", string ToggleItem = "",
                                           IReadOnlyList<TablixGroupFilter>? Filters = null, IReadOnlyList<TablixGroupVariable>? Variables = null);


/// <summary>A variable of a group: <c>Variables!Name.Value</c> in the group's scope, computed once per instance.</summary>
public sealed record TablixGroupVariable(string Name, string Value);

/// <summary>A group of a tablix and the hierarchy it is in.</summary>
public sealed record TablixGroupRef(TablixAxis Axis, string Name);

/// <summary>
/// A group's properties read and changed. Only what changed is written, each part where Visual Studio puts it: the
/// <c>Group</c> element (name, expressions, page break) is replaced by an edited copy, the member's
/// <c>SortExpressions</c> and <c>Visibility</c> by new ones; other content (filters, variables, data element names)
/// stays as it is. Undo puts the original elements back.
/// </summary>
public sealed partial class TablixEditor
{
    /// <summary>The values <c>BreakLocation</c> takes, <c>None</c> first.</summary>
    public static IReadOnlyList<string> PageBreaks { get; } = ["None", "Start", "End", "StartAndEnd", "Between"];

    /// <summary>The operators of a filter (the RDL schema's), as Visual Studio lists them.</summary>
    public static IReadOnlyList<string> FilterOperators { get; } =
        ["Equal", "NotEqual", "GreaterThan", "GreaterThanOrEqual", "LessThan", "LessThanOrEqual", "Like", "In", "Between",
         "TopN", "BottomN", "TopPercent", "BottomPercent"];

    // A tablix member's elements in the order Visual Studio writes them (new ones are put in their place).
    private static readonly string[] MemberOrder =
        ["Group", "SortExpressions", "TablixHeader", "TablixMembers", "CustomProperties", "FixedData", "Visibility",
         "HideIfNoRows", "KeepWithGroup", "RepeatOnNewPage", "DataElementName", "DataElementOutput", "KeepTogether"];

    /// <summary>The groups around body row (column) <paramref name="index"/>, innermost first.</summary>
    public IReadOnlyList<TablixGroupRef> GroupsAround(TablixAxis axis, int index)
    {
        IReadOnlyList<RdlTablixMember> leaves = Leaves(axis);
        CheckIndex(axis, index, leaves.Count);
        var groups = new List<TablixGroupRef>();
        for (RdlTablixMember? m = leaves[index]; m is not null; m = m.Parent)
            if (!m.IsStatic) groups.Add(new TablixGroupRef(axis, m.GroupName!));
        return groups;
    }

    /// <summary>The properties of the group <paramref name="name"/> of this tablix, and its hierarchy.</summary>
    public TablixGroupProperties GroupProperties(string name, out TablixAxis axis)
    {
        RdlTablixMember member = FindGroup(name, out axis);
        XmlElement group = member.Group;
        XmlElement? visibility = Child(member.Element, "Visibility");
        return new TablixGroupProperties(
            member.GroupName!,
            member.GroupExpressions,
            SortsIn(Child(member.Element, "SortExpressions")),
            Child(Child(group, "PageBreak"), "BreakLocation")?.InnerText ?? "None",
            Child(visibility, "Hidden")?.InnerText ?? string.Empty,
            Child(visibility, "ToggleItem")?.InnerText ?? string.Empty,
            FiltersIn(Child(group, "Filters")),
            Elements(Child(group, "Variables")).Where(e => e.LocalName == "Variable")
                .Select(v => new TablixGroupVariable(v.GetAttribute("Name"), Child(v, "Value")?.InnerText ?? string.Empty))
                .ToList());
    }

    private List<TablixGroupSort> SortsIn(XmlElement? sorts) =>
        [.. Elements(sorts).Where(e => e.LocalName == "SortExpression")
            .Select(e => new TablixGroupSort(Child(e, "Value")?.InnerText ?? string.Empty, Child(e, "Direction")?.InnerText == "Descending"))];

    private List<TablixGroupFilter> FiltersIn(XmlElement? filters) =>
        [.. Elements(filters).Where(e => e.LocalName == "Filter")
            .Select(f => new TablixGroupFilter(Child(f, "FilterExpression")?.InnerText ?? string.Empty, Child(f, "Operator")?.InnerText ?? "Equal",
                                               [.. Elements(Child(f, "FilterValues")).Select(v => new TablixFilterValue(v.InnerText, v.HasAttribute("DataType") ? v.GetAttribute("DataType") : null))]))];

    // The sorts wanted, those without an expression left out.
    private static List<TablixGroupSort> Sorts(IReadOnlyList<TablixGroupSort> wanted) =>
        [.. wanted.Select(s => s with { Expression = s.Expression.Trim() }).Where(s => s.Expression.Length > 0)];

    // Sorts and filters as RDL writes them; none: null.
    private XmlElement? SortsElement(IReadOnlyList<TablixGroupSort> sorts) => sorts.Count == 0
        ? null
        : E("SortExpressions", [.. sorts.Select(s => E("SortExpression", E("Value", s.Expression), s.Descending ? E("Direction", "Descending") : null))]);

    private XmlElement? FiltersElement(IReadOnlyList<TablixGroupFilter> filters) => filters.Count == 0
        ? null
        : E("Filters", [.. filters.Select(f => E("Filter", E("FilterExpression", f.Expression), E("Operator", f.Operator), E("FilterValues", [.. f.Values.Select(FilterValue)])))]);

    private XmlElement FilterValue(TablixFilterValue value)
    {
        XmlElement element = value.Text.Length == 0 ? E("FilterValue") : E("FilterValue", value.Text);
        if (value.Type is { } type) element.SetAttribute("DataType", type);
        return element;
    }

    /// <summary>
    /// Changes the group <paramref name="name"/> to <paramref name="wanted"/>: only the parts that differ. Empty
    /// expressions and sorts are left out; refused for a name not free or not a name, an unknown page break, or a toggle
    /// item that is no textbox of the report. No change at all: an empty list.
    /// </summary>
    public IReadOnlyList<RdlChange> SetGroupProperties(string name, TablixGroupProperties wanted)
    {
        TablixGroupProperties current = GroupProperties(name, out _);
        RdlTablixMember member = FindGroup(name, out _);
        string newName = wanted.Name.Trim();
        List<string> expressions = wanted.Expressions.Select(e => e.Trim()).Where(e => e.Length > 0).ToList();
        List<TablixGroupSort> sorts = Sorts(wanted.Sorts);
        string pageBreak = PageBreaks.FirstOrDefault(p => p.Equals(wanted.PageBreak.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new TablixEditException($"\"{wanted.PageBreak}\" is no page break: {string.Join(", ", PageBreaks)}.");
        string hidden = wanted.Hidden.Trim(), toggle = wanted.ToggleItem.Trim();
        List<TablixGroupFilter> filters = Filters(wanted.Filters ?? current.Filters!, current.Filters!);
        List<TablixGroupVariable> variables = Variables(wanted.Variables ?? current.Variables!);

        bool renamed = !newName.Equals(current.Name, StringComparison.Ordinal);
        if (renamed)
        {
            if (!NamePattern.IsMatch(newName)) throw new TablixEditException($"\"{newName}\" is not a group name: a letter first, then letters, digits or _.");
            if (!newName.Equals(current.Name, StringComparison.OrdinalIgnoreCase) && _names.Contains(newName))
                throw new TablixEditException($"The name {newName} is already used in this report.");
        }
        if (toggle.Length > 0 && _xml.SelectSingleNode($"//*[local-name()='Textbox'][@Name='{toggle.Replace("'", "")}']") is null)
            throw new TablixEditException($"{toggle} is no textbox of this report: the toggle item is a textbox that shows or hides the group.");

        bool filtersChanged = !filters.SequenceEqual(current.Filters!), variablesChanged = !variables.SequenceEqual(current.Variables!);
        bool groupChanged = renamed || !expressions.SequenceEqual(current.Expressions) || pageBreak != current.PageBreak || filtersChanged || variablesChanged;
        bool sortsChanged = !sorts.SequenceEqual(current.Sorts);
        bool visibilityChanged = hidden != current.Hidden || toggle != current.ToggleItem;

        Begin();
        try
        {
            XmlElement group = member.Group;
            if (groupChanged)
            {
                XmlElement copy = RdlItems.Unindented(group);
                if (renamed) copy.SetAttribute("Name", newName);
                if (!expressions.SequenceEqual(current.Expressions))
                {
                    if (Child(copy, "GroupExpressions") is { } old) copy.RemoveChild(old);
                    if (expressions.Count > 0)
                        copy.PrependChild(E("GroupExpressions", [.. expressions.Select(e => E("GroupExpression", e))]));
                }
                if (pageBreak != current.PageBreak) SetPageBreak(copy, pageBreak);
                if (filtersChanged) SetFilters(copy, filters);
                if (variablesChanged) SetVariables(copy, variables);
                _changes.Add(RdlChange.InsertElement(group, copy, after: false));
                _changes.Add(RdlChange.RemoveElement(group));
                group = copy;
            }
            if (sortsChanged)
            {
                if (Child(member.Element, "SortExpressions") is { } old) _changes.Add(RdlChange.RemoveElement(old));
                if (SortsElement(sorts) is { } element) _changes.Add(RdlChange.InsertElement(group, element, after: true));
            }
            if (visibilityChanged)
            {
                XmlElement? old = Child(member.Element, "Visibility");
                XmlElement? element = hidden.Length == 0 && toggle.Length == 0
                    ? null
                    : E("Visibility", hidden.Length > 0 ? E("Hidden", hidden) : null, toggle.Length > 0 ? E("ToggleItem", toggle) : null);
                if (element is not null) _changes.Add(old is not null ? RdlChange.InsertElement(old, element, after: false) : InsertInOrder(member.Element, element));
                if (old is not null) _changes.Add(RdlChange.RemoveElement(old));
            }
            if (renamed)
            {
                _names.Remove(current.Name);
                _names.Add(newName);
            }
            return [.. _changes];
        }
        catch
        {
            Rollback();
            throw;
        }
    }

    // The filters wanted, checked: lines without an expression left out, the operator one of the schema's (in its case),
    // values trimmed and empty ones left out, as many as the operator takes. One there already is kept as it is.
    private static List<TablixGroupFilter> Filters(IReadOnlyList<TablixGroupFilter> wanted, IReadOnlyList<TablixGroupFilter> current)
    {
        var filters = new List<TablixGroupFilter>();
        foreach (TablixGroupFilter filter in wanted.Where(f => f.Expression.Trim().Length > 0))
        {
            if (current.Contains(filter))
            {
                filters.Add(filter);
                continue;
            }
            if (FilterProblem(filter) is { } problem) throw new TablixEditException(problem);
            filters.Add(new TablixGroupFilter(filter.Expression.Trim(), FilterOperator(filter)!, FilterValues(filter)));
        }
        return filters;
    }

    /// <summary>What keeps a filter from being written (an unknown operator, too few or too many values, one of another type), null when nothing does.</summary>
    public static string? FilterProblem(TablixGroupFilter filter)
    {
        if (FilterOperator(filter) is not { } op) return $"\"{filter.Operator}\" is no filter operator: {string.Join(", ", FilterOperators)}.";
        List<TablixFilterValue> given = FilterValues(filter);
        int values = given.Count;
        return (op == "Between" ? values == 2 : op == "In" ? values > 0 : values == 1)
            ? given.Select(v => v.Problem).FirstOrDefault(p => p is not null)
            : $"The filter on {filter.Expression.Trim()} ({op}) takes {(op == "Between" ? "two values" : op == "In" ? "one value or more" : "one value")}.";
    }

    private static string? FilterOperator(TablixGroupFilter filter) =>
        FilterOperators.FirstOrDefault(o => o.Equals(filter.Operator.Trim(), StringComparison.OrdinalIgnoreCase));

    private static List<TablixFilterValue> FilterValues(TablixGroupFilter filter) =>
        [.. filter.Values.Select(v => v with { Text = v.Text.Trim(), Type = v.IsConstant ? v.Type : null }).Where(v => v.Text.Length > 0)];

    // The variables wanted, checked: lines without a name left out, names valid and not repeated.
    private static List<TablixGroupVariable> Variables(IReadOnlyList<TablixGroupVariable> wanted)
    {
        var variables = new List<TablixGroupVariable>();
        foreach (TablixGroupVariable variable in wanted.Where(v => v.Name.Trim().Length > 0))
        {
            string name = variable.Name.Trim();
            if (!NamePattern.IsMatch(name)) throw new TablixEditException($"\"{name}\" is not a variable name: a letter first, then letters, digits or _.");
            if (variables.Any(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new TablixEditException($"The group has two variables {name}.");
            variables.Add(new TablixGroupVariable(name, variable.Value.Trim()));
        }
        return variables;
    }

    // The filters of a group copy replaced: after its expressions and page break, as Visual Studio writes them; none: no Filters.
    private void SetFilters(XmlElement group, IReadOnlyList<TablixGroupFilter> filters)
    {
        Replace(group, Child(group, "Filters"), FiltersElement(filters), Child(group, "PageBreak") ?? Child(group, "GroupExpressions"));
    }

    // The variables of a group copy replaced: last in it, where Visual Studio writes them; none: no Variables.
    private void SetVariables(XmlElement group, IReadOnlyList<TablixGroupVariable> variables)
    {
        XmlElement? old = Child(group, "Variables");
        XmlElement? element = null;
        if (variables.Count > 0)
        {
            element = E("Variables");
            foreach (TablixGroupVariable variable in variables)
            {
                XmlElement v = E("Variable", E("Value", variable.Value));
                v.SetAttribute("Name", variable.Name);
                element.AppendChild(v);
            }
        }
        Replace(group, old, element, group.ChildNodes.OfType<XmlElement>().LastOrDefault(e => e != old));
    }

    // An element of a group copy put in the place of the old one, else after another (first when none); the old one removed.
    private static void Replace(XmlElement group, XmlElement? old, XmlElement? element, XmlElement? after)
    {
        if (element is not null)
        {
            if (old is not null) group.InsertBefore(element, old);
            else if (after is not null) group.InsertAfter(element, after);
            else group.PrependChild(element);
        }
        if (old is not null) group.RemoveChild(old);
    }

    // The page break of a group copy: BreakLocation set, or taken away with its PageBreak when nothing else is in it.
    private void SetPageBreak(XmlElement group, string location)
    {
        XmlElement? pageBreak = Child(group, "PageBreak");
        if (location == "None")
        {
            if (pageBreak is null) return;
            if (Child(pageBreak, "BreakLocation") is { } old) pageBreak.RemoveChild(old);
            if (!pageBreak.ChildNodes.OfType<XmlElement>().Any()) group.RemoveChild(pageBreak);
            return;
        }
        if (pageBreak is null)
        {
            pageBreak = E("PageBreak");
            if (Child(group, "GroupExpressions") is { } expressions) group.InsertAfter(pageBreak, expressions);
            else group.PrependChild(pageBreak);
        }
        if (Child(pageBreak, "BreakLocation") is { } breakLocation) breakLocation.InnerText = location;
        else pageBreak.PrependChild(E("BreakLocation", location));
    }

    // A new element of a member, before the first one Visual Studio writes after it.
    private RdlChange InsertInOrder(XmlElement member, XmlElement element)
    {
        int rank = Array.IndexOf(MemberOrder, element.LocalName);
        List<XmlElement> children = Elements(member).ToList();
        if (children.FirstOrDefault(c => Array.IndexOf(MemberOrder, c.LocalName) is var r && (r < 0 || r > rank)) is { } next)
            return RdlChange.InsertElement(next, element, after: false);
        return children.Count > 0 ? RdlChange.InsertElement(children[^1], element, after: true) : RdlChange.AddElement(member, element);
    }

    private RdlTablixMember FindGroup(string name, out TablixAxis axis)
    {
        foreach ((TablixAxis on, IReadOnlyList<RdlTablixMember> members) in new[] { (TablixAxis.Row, _tablix.RowMembers), (TablixAxis.Column, _tablix.ColumnMembers) })
        {
            if (Descendants(members).FirstOrDefault(m => m.GroupName == name) is { } found)
            {
                axis = on;
                return found;
            }
        }
        throw new TablixEditException($"{_item.Name} has no group {name}.");
    }

    private static IEnumerable<RdlTablixMember> Descendants(IReadOnlyList<RdlTablixMember> members) =>
        members.SelectMany(m => new[] { m }.Concat(Descendants(m.Children)));
}

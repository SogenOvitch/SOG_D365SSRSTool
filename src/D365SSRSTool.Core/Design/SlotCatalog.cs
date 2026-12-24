using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// The slots the bottom pane lists for what is selected: the properties that take an expression, from
/// <see cref="RdlExpressionProperties"/> (which ones, their defaults, what the design's schema has). Several items: the
/// slots they all have, each targeting all of them.
/// </summary>
public static class SlotCatalog
{
    /// <summary>The slots of one item.</summary>
    public static IReadOnlyList<ExpressionSlot> Of(RdlReportItem item) => Slots(RdlExpressionProperties.Of(item));

    /// <summary>The slots of a tablix group written once (its lists of expressions apart).</summary>
    public static IReadOnlyList<ExpressionSlot> Of(RdlTablixMember group) => Slots(RdlExpressionProperties.Of(group));

    /// <summary>The slot of tablix rows or columns, by their leaf members: when they are hidden, targeting all of them.</summary>
    public static IReadOnlyList<ExpressionSlot> OfLines(IReadOnlyList<RdlTablixMember> leaves) =>
        Shared([.. leaves.Select(m => (IReadOnlyList<ExpressionSlot>)[.. Of(m).Where(s => s.Key == "Visibility/Hidden")])]);

    /// <summary>The slots of a page part (the page, a band): its style's background and borders.</summary>
    public static IReadOnlyList<ExpressionSlot> OfPart(XmlElement element) => Slots(RdlExpressionProperties.OfBand(element));

    /// <summary>The slots several items all have, each targeting all of them; one item: its own.</summary>
    public static IReadOnlyList<ExpressionSlot> Shared(IReadOnlyList<RdlReportItem> items) => Shared([.. items.Select(Of)]);

    private static IReadOnlyList<ExpressionSlot> Shared(IReadOnlyList<IReadOnlyList<ExpressionSlot>> each)
    {
        if (each.Count == 0) return [];
        if (each.Count == 1) return each[0];
        return [.. each[0].Where(s => each.All(slots => slots.Any(o => o.Key == s.Key)))
                          .Select(s => s with { Targets = [.. each.SelectMany(slots => slots.First(o => o.Key == s.Key).Targets)] })];
    }

    /// <summary>
    /// The expressions of an item that no slot of <paramref name="listed"/> holds: a chart's series, a textbox's interactive
    /// sort, those of a tablix's groups. Each is edited on its own element. One in a tablix is named after what it applies
    /// to (<c>SortExpression (group Details)</c>, <c>Hidden (rows 1 to 2)</c>); no two have the same name, which is also
    /// what finds the slot again after an edit. Those of one row or column are left out: they are the row's
    /// (<see cref="OfLines"/>), which is selected itself.
    /// </summary>
    public static IReadOnlyList<ExpressionSlot> Others(RdlReportItem item, IEnumerable<RdlExpressionUse> uses, IReadOnlyList<ExpressionSlot> listed)
    {
        var held = new HashSet<XmlElement>(listed.SelectMany(s => s.Targets).Select(t => t.Current).OfType<XmlElement>());
        RdlTablix? tablix = item.AsTablix();
        Dictionary<XmlElement, string> places = Places(tablix);
        HashSet<XmlElement> lines = tablix is null ? [] : [.. tablix.RowLeaves.Concat(tablix.ColumnLeaves).Where(m => m.IsStatic).Select(m => m.Element)];
        var named = new Dictionary<string, int>();
        var others = new List<ExpressionSlot>();
        foreach (RdlExpressionUse use in uses.Where(u => u.Owner?.Element == item.Element && !held.Contains(u.Element)))
        {
            if (use.Element.ParentNode is not XmlElement parent || parent.ParentNode is XmlElement member && lines.Contains(member)) continue;
            string name = PlaceOf(use.Element) is { } place ? $"{Property(use.Element)} ({place})" : use.Property;
            int count = named[name] = named.GetValueOrDefault(name) + 1;
            if (count > 1) name += $" {count}";
            others.Add(new ExpressionSlot("Expressions", name, [new SlotTarget(parent, use.Element.LocalName, use.Element)]) { KeepWhenEmpty = true });
        }
        return others;

        string? PlaceOf(XmlElement element)
        {
            for (XmlNode? node = element; node is not null && node != item.Element; node = node.ParentNode)
                if (node is XmlElement e && places.TryGetValue(e, out string? place)) return place;
            return null;
        }

        // SortExpression/Value, PageBreak/Disabled: the parent says what it is.
        static string Property(XmlElement element) =>
            element.LocalName is "Value" or "Disabled" ? element.ParentNode!.LocalName : element.LocalName;
    }

    // What each member of a tablix's hierarchies covers: its group, or the rows or columns (from 1) of a static one.
    private static Dictionary<XmlElement, string> Places(RdlTablix? tablix)
    {
        var places = new Dictionary<XmlElement, string>();
        if (tablix is null) return places;
        Add(tablix.ColumnMembers, "column", 0);
        Add(tablix.RowMembers, "row", 0);
        return places;

        int Add(IReadOnlyList<RdlTablixMember> members, string line, int before)
        {
            foreach (RdlTablixMember member in members)
            {
                int last = member.IsLeaf ? before + 1 : Add(member.Children, line, before);
                places[member.Element] = !member.IsStatic ? $"group {member.GroupName}"
                                       : last - before == 1 ? $"{line} {last}"
                                       : $"{line}s {before + 1} to {last}";
                before = last;
            }
            return before;
        }
    }

    private static IReadOnlyList<ExpressionSlot> Slots(IReadOnlyList<RdlExpressionProperty> properties) =>
        [.. properties.Select(p => new ExpressionSlot(p.Group, p.Name, [.. p.Owners.Select(o => new SlotTarget(o, p.Path))])
            { Default = p.Default, IsSize = p.IsSize, KeepWhenEmpty = p.IsRequired, Values = p.Values })];
}

using System.Xml;
using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// <c>KeepWithGroup</c> and <c>RepeatOnNewPage</c> of the static rows beside a group (its header and footer rows). The
/// report is refused unless the static rows between two groups are kept <c>Before</c>, then <c>None</c>, then
/// <c>After</c>, and all repeat or none does: an edit of some of them changes the others it has to. The rules are those
/// of <c>Tablix.ValidateKeepWithGroup</c> (ReportViewer 15.0), each case rendered with LocalReport.
/// <c>KeepTogether</c> of any row: whether a page break may split it.
/// </summary>
public sealed partial class TablixEditor
{
    /// <summary>The values of <c>KeepWithGroup</c>: kept with no group, with the one above the row, with the one below it.</summary>
    public static IReadOnlyList<string> KeepWithGroupValues { get; } = ["None", "Before", "After"];

    /// <summary>
    /// The member whose <c>KeepWithGroup</c> and <c>RepeatOnNewPage</c> count for a body row, given its leaf member: the
    /// nearest static one, itself included, that stands beside a group. Null when there is none: the row of a group
    /// itself, or one with no group beside it.
    /// </summary>
    public static RdlTablixMember? KeptMember(RdlTablixMember row)
    {
        for (RdlTablixMember? m = row; m is not null && !HoldsGroup(m); m = m.Parent)
            if (Siblings(m.Element).Any(IsGrouped)) return m;
        return null;
    }

    /// <summary>The <c>KeepWithGroup</c> a body row has: that of its <see cref="KeptMember"/>, <c>None</c> when not written.</summary>
    public static string KeepWithGroupOf(RdlTablixMember row) => Keep((KeptMember(row) ?? row).Element);

    /// <summary>The <c>RepeatOnNewPage</c> a body row has, <c>false</c> when not written.</summary>
    public static string RepeatOnNewPageOf(RdlTablixMember row) => Repeats((KeptMember(row) ?? row).Element) ? "true" : "false";

    /// <summary>
    /// Keeps body <paramref name="rows"/> with the group above them (<c>Before</c>), below them (<c>After</c>) or none.
    /// The rows between them and that group follow; for <c>None</c>, those kept across them no longer are.
    /// </summary>
    /// <param name="others">The other rows changed.</param>
    public IReadOnlyList<RdlChange> SetKeepWithGroup(IReadOnlyList<int> rows, string value, out IReadOnlyList<int> others)
    {
        var changed = new List<XmlElement>();
        List<XmlElement> members = KeptMembers(rows);
        Begin();
        try
        {
            foreach (IReadOnlyList<XmlElement> run in Runs(members))
            {
                List<int> at = [.. Enumerable.Range(0, run.Count).Where(i => members.Contains(run[i]))];
                if (value != "None" && !IsGrouped(Beside(run, after: value == "After")))
                    throw new TablixEditException($"{RowsTitle(run[at[0]])} of {_item.Name} has no group {(value == "After" ? "below" : "above")} it: {value} keeps a row with that group.");

                for (int i = 0; i < run.Count; i++)
                {
                    bool follows = value switch
                    {
                        "After" => i > at[0],
                        "Before" => i < at[^1],
                        _ => i < at[^1] && Keep(run[i]) == "After" || i > at[0] && Keep(run[i]) == "Before",
                    };
                    if (!(at.Contains(i) || follows) || Keep(run[i]) == value) continue;
                    // A fixed member around a group is in the run too: the report is refused when that one is kept.
                    if (value != "None" && run[i].SelectSingleNode(".//*[local-name()='Group']") is XmlElement inner)
                        throw new TablixEditException($"The group {inner.GetAttribute("Name")} of {_item.Name}, inside a fixed row of its own, stands between: no row is kept across it.");
                    SetMember(run[i], "KeepWithGroup", value == "None" ? null : value, changed);
                }
            }
        }
        catch
        {
            Rollback();
            throw;
        }
        others = [.. RowsOf(changed).Except(rows)];
        return [.. _changes];
    }

    /// <summary>
    /// Repeats body <paramref name="rows"/> on each page their group goes on to, or no longer. Every static row between
    /// the same two groups follows. A row repeats only when it is kept with the group (<see cref="SetKeepWithGroup"/>).
    /// </summary>
    /// <param name="others">The other rows changed.</param>
    public IReadOnlyList<RdlChange> SetRepeatOnNewPage(IReadOnlyList<int> rows, bool repeats, out IReadOnlyList<int> others)
    {
        var changed = new List<XmlElement>();
        List<XmlElement> members = KeptMembers(rows);
        Begin();
        try
        {
            foreach (XmlElement member in Runs(members).SelectMany(r => r).Where(m => Repeats(m) != repeats).ToList())
                SetMember(member, "RepeatOnNewPage", repeats ? "true" : null, changed);
        }
        catch
        {
            Rollback();
            throw;
        }
        others = [.. RowsOf(changed).Except(rows)];
        return [.. _changes];
    }

    /// <summary>
    /// Whether a page break never splits a body row, given its index and its leaf member. SSRS keeps a row whole when an
    /// item filling one of its cells has <c>KeepTogether</c>, whatever the row has (Visual Studio writes it on every
    /// textbox). The row's own counts for a fixed row; on the row of a group itself it does not always.
    /// </summary>
    public static bool KeepsTogether(RdlReportItem tablix, RdlTablixMember row, int index) =>
        row.IsStatic && IsTrue(row.Element, "KeepTogether") || CellItems(tablix.AsTablix(), index).Any(i => IsTrue(i, "KeepTogether"));

    /// <summary>
    /// Keeps body <paramref name="rows"/> whole on one page when they fit, or lets a page break split them. What fills
    /// their cells follows where the row's own property is not enough (<see cref="KeepsTogether"/>).
    /// </summary>
    /// <param name="items">The names of the items in the cells changed too.</param>
    public IReadOnlyList<RdlChange> SetKeepTogether(IReadOnlyList<int> rows, bool together, out IReadOnlyList<string> items)
    {
        IReadOnlyList<RdlTablixMember> leaves = Leaves(TablixAxis.Row);
        var changed = new List<XmlElement>();
        Begin();
        try
        {
            foreach (int row in rows)
            {
                CheckIndex(TablixAxis.Row, row, leaves.Count);
                if (together && KeepsTogether(_item, leaves[row], row)) continue;
                if (IsTrue(leaves[row].Element, "KeepTogether") != together)
                    SetMember(leaves[row].Element, "KeepTogether", together ? "true" : null, []);
                if (together && leaves[row].IsStatic) continue;

                foreach (XmlElement item in CellItems(_tablix, row).Where(i => IsTrue(i, "KeepTogether") != together))
                {
                    if (!together) Add(RdlChange.SetProperty(item, "KeepTogether", null!));
                    else if (item.LocalName is not ("Textbox" or "Rectangle")) continue;
                    else if (Child(item, "KeepTogether") is not null) Add(RdlChange.SetProperty(item, "KeepTogether", "true"));
                    // Where Visual Studio writes it: after what a textbox can do, or what a rectangle holds.
                    else if (Elements(item).LastOrDefault(e => e.LocalName is "CanGrow" or "CanShrink" or "ReportItems") is { } before)
                        Add(RdlChange.InsertElement(before, E("KeepTogether", "true"), after: true));
                    else if (Elements(item).FirstOrDefault() is { } first)
                        Add(RdlChange.InsertElement(first, E("KeepTogether", "true"), after: false));
                    else Add(RdlChange.AddElement(item, E("KeepTogether", "true")));
                    changed.Add(item);
                }
            }
        }
        catch
        {
            Rollback();
            throw;
        }
        items = [.. changed.Select(i => i.GetAttribute("Name"))];
        return [.. _changes];
    }

    // What fills the cells of a body row, a cell spanning several rows being of its first one.
    private static IEnumerable<XmlElement> CellItems(RdlTablix? tablix, int row) =>
        tablix is not null && row < tablix.Rows.Count
            ? tablix.Rows[row].Where(c => c.CellContents is not null).SelectMany(c => c.CellContents!.ChildNodes.OfType<XmlElement>()).Where(e => e.HasAttribute("Name"))
            : [];

    // The members to set for these rows, each once.
    private List<XmlElement> KeptMembers(IReadOnlyList<int> rows)
    {
        IReadOnlyList<RdlTablixMember> leaves = Leaves(TablixAxis.Row);
        var members = new List<XmlElement>();
        foreach (int row in rows)
        {
            CheckIndex(TablixAxis.Row, row, leaves.Count);
            if (KeptMember(leaves[row]) is not { } member)
                throw new TablixEditException($"Row {row + 1} of {_item.Name} " +
                                              (leaves[row].IsStatic ? "has no group beside it" : $"is the row of the group {leaves[row].GroupName} itself") +
                                              ": only the header and footer rows of a group are kept with it or repeated.");
            if (!members.Contains(member.Element)) members.Add(member.Element);
        }
        return members;
    }

    // The static members between two groups that hold one of these, each run once, in order.
    private static List<IReadOnlyList<XmlElement>> Runs(List<XmlElement> members)
    {
        var runs = new List<IReadOnlyList<XmlElement>>();
        foreach (XmlElement member in members)
        {
            if (runs.Any(r => r.Contains(member))) continue;
            List<XmlElement> siblings = Siblings(member);
            int first = siblings.IndexOf(member), last = first;
            while (first > 0 && !IsGrouped(siblings[first - 1])) first--;
            while (last < siblings.Count - 1 && !IsGrouped(siblings[last + 1])) last++;
            runs.Add(siblings.GetRange(first, last - first + 1));
        }
        return runs;
    }

    private static XmlElement? Beside(IReadOnlyList<XmlElement> run, bool after)
    {
        List<XmlElement> siblings = Siblings(run[0]);
        return siblings.ElementAtOrDefault(after ? siblings.IndexOf(run[^1]) + 1 : siblings.IndexOf(run[0]) - 1);
    }

    private void SetMember(XmlElement member, string name, string? value, List<XmlElement> changed)
    {
        Add(value is null || Child(member, name) is not null ? RdlChange.SetProperty(member, name, value!) : InsertInOrder(member, E(name, value)));
        changed.Add(member);
    }

    private IEnumerable<int> RowsOf(List<XmlElement> members)
    {
        IReadOnlyList<RdlTablixMember> leaves = Leaves(TablixAxis.Row);
        for (int i = 0; i < leaves.Count; i++)
            for (RdlTablixMember? m = leaves[i]; m is not null; m = m.Parent)
                if (members.Contains(m.Element))
                {
                    yield return i;
                    break;
                }
    }

    private string RowsTitle(XmlElement member) => $"Row {RowsOf([member]).First() + 1}";

    private static List<XmlElement> Siblings(XmlElement member) => [.. member.ParentNode!.ChildNodes.OfType<XmlElement>().Where(e => e.LocalName == "TablixMember")];

    private static bool IsGrouped(XmlElement? member) => RdlItems.Child(member, "Group") is not null;

    private static string Keep(XmlElement member) => RdlItems.PathText(member, "KeepWithGroup")?.Trim() is { Length: > 0 } keep ? keep : "None";

    private static bool Repeats(XmlElement member) => IsTrue(member, "RepeatOnNewPage");

    private static bool IsTrue(XmlElement element, string name) => string.Equals(RdlItems.PathText(element, name)?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
}

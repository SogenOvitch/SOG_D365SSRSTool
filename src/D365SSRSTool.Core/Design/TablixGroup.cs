using D365KnowledgeBase.Reports;

namespace D365SSRSTool.Core.Design;

/// <summary>
/// A group of a tablix, on its row or column hierarchy. The member's element identifies it, so it stays the same group
/// through a rename; its name is read from the design each time.
/// </summary>
public sealed record TablixGroup(RdlReportItem Tablix, TablixAxis Axis, RdlTablixMember Member)
{
    public string Name => Member.GroupName ?? string.Empty;

    /// <summary>Without a group expression: one instance per row of data.</summary>
    public bool IsDetails => Member.GroupExpressions.Count == 0;

    /// <summary>What it is called beside its name: <c>Row group</c>, <c>Column group</c>, <c>Row group (details)</c>.</summary>
    public string Kind => $"{Axis} group" + (IsDetails ? " (details)" : string.Empty);

    /// <summary>The groups of a tablix: those of its rows then those of its columns, each before the groups inside it.</summary>
    public static IEnumerable<TablixGroup> In(RdlReportItem tablix)
    {
        if (tablix.AsTablix() is not { } t) return [];
        IEnumerable<TablixGroup> Groups(TablixAxis axis, IReadOnlyList<RdlTablixMember> members) =>
            members.SelectMany(m => (m.IsStatic ? Enumerable.Empty<TablixGroup>() : [new TablixGroup(tablix, axis, m)]).Concat(Groups(axis, m.Children)));
        return Groups(TablixAxis.Row, t.RowMembers).Concat(Groups(TablixAxis.Column, t.ColumnMembers));
    }

    public bool Equals(TablixGroup? other) => other is not null && other.Member.Element == Member.Element;

    public override int GetHashCode() => Member.Element.GetHashCode();
}

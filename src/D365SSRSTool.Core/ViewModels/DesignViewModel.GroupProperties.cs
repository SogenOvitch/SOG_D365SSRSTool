using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// Editing: the properties of the group selected, or of one around the selected cell, changed, one undo step
/// (<see cref="TablixEditor.SetGroupProperties"/>); a rename carries the expressions naming the group as a scope with it.
/// </summary>
public sealed partial class DesignViewModel
{
    /// <summary>The groups around the selected cell: its row's, innermost first, then its column's; of a row (column) selected, its own.</summary>
    public IReadOnlyList<TablixGroupRef> SelectedCellGroups()
    {
        if (Document is not { } document || SelectedCell is not { } cell) return [];
        try
        {
            var editor = new TablixEditor(document, cell.Tablix);
            return [.. SelectedLines is { Axis: TablixAxis.Column } ? [] : editor.GroupsAround(TablixAxis.Row, cell.Row),
                    .. SelectedLines is { Axis: TablixAxis.Row } ? [] : editor.GroupsAround(TablixAxis.Column, cell.Column)];
        }
        catch (TablixEditException)
        {
            return [];
        }
    }


    /// <summary>
    /// Changes the group <paramref name="group"/> of the selected cell's tablix to <paramref name="wanted"/>. Renamed, the
    /// expressions elsewhere that name it as a scope are changed with it. Returns why it was refused, or null.
    /// </summary>
    public string? SetGroupProperties(string group, TablixGroupProperties wanted)
    {
        if (Document is not { } document) return Refuse("Open a report first.");
        if (SelectedCell is not { } cell) return Refuse("Select a cell of a tablix first (a header or corner cell will not do).");

        try
        {
            var editor = new TablixEditor(document, cell.Tablix);
            TablixGroupProperties before = editor.GroupProperties(group, out _);
            string newName = wanted.Name.Trim();

            // A rename carries the expressions naming the group with it: those still in the report after the edit (the
            // group's own elements it replaced are written from the form).
            List<RdlExpressionUse> uses = newName == group ? [] : ScopeUses(group).ToList();
            List<XmlElement> references = newName == group ? [] : NameReferences(document, group);
            var changes = new List<RdlChange>(editor.SetGroupProperties(group, wanted));
            List<RdlExpressionUse> follow = uses.Where(u => u.Element.OwnerDocument.DocumentElement is { } root && IsUnder(u.Element, root)).ToList();
            var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [group] = newName };
            foreach (RdlExpressionUse use in follow)
                if (RdlChange.SetText(use.Element, RdlRenames.InExpression(use.Text, renamed)) is { } change) changes.Add(change);
            foreach (XmlElement reference in references)
                if (RdlChange.SetText(reference, newName) is { } change) changes.Add(change);
            if (changes.Count == 0)
            {
                Status = $"The group {group} already has these properties.";
                return null;
            }

            TablixGroupProperties after = new TablixEditor(document, cell.Tablix).GroupProperties(newName, out _);
            Do(new DesignEdit($"Group {group} of {cell.Tablix.Name} changed", changes));
            Status = $"Changed the group {group} of {cell.Tablix.Name}: {string.Join("; ", Differences(before, after, follow.Count + references.Count))}.";
            return null;
        }
        catch (TablixEditException ex)
        {
            return Refuse(ex.Message);
        }
    }

    private static IEnumerable<string> Differences(TablixGroupProperties before, TablixGroupProperties after, int followed)
    {
        if (after.Name != before.Name)
            yield return $"renamed {after.Name}" + (followed == 0 ? string.Empty : $" ({followed} reference{(followed == 1 ? "" : "s")} to it changed too)");
        if (!after.Expressions.SequenceEqual(before.Expressions))
            yield return after.Expressions.Count == 0 ? "no group expression (details)" : "grouped by " + string.Join(", ", after.Expressions);
        if (!after.Sorts.SequenceEqual(before.Sorts))
            yield return after.Sorts.Count == 0 ? "not sorted" : "sorted by " + string.Join(", ", after.Sorts.Select(s => s.Expression + (s.Descending ? " (descending)" : "")));
        if (after.PageBreak != before.PageBreak) yield return "page break " + after.PageBreak;
        if (after.Hidden != before.Hidden || after.ToggleItem != before.ToggleItem)
            yield return (after.Hidden.Length == 0 ? "shown" : "hidden " + after.Hidden) + (after.ToggleItem.Length == 0 ? string.Empty : $", toggled by {after.ToggleItem}");
        if (!(after.Filters ?? []).SequenceEqual(before.Filters ?? []))
            yield return after.Filters is { Count: > 0 } filters
                ? "filtered on " + string.Join(", ", filters.Select(f => $"{f.Expression} {f.Operator} {string.Join(" | ", f.Values)}"))
                : "not filtered";
        if (!(after.Variables ?? []).SequenceEqual(before.Variables ?? []))
            yield return after.Variables is { Count: > 0 } variables ? "variables " + string.Join(", ", variables.Select(v => v.Name)) : "no variables";
    }
}

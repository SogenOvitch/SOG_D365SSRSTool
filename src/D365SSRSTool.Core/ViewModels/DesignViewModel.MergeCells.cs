using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>Tablix cells merged into one and split again (<see cref="TablixEditor.Merge"/>), each one undo step.</summary>
public sealed partial class DesignViewModel
{
    /// <summary>Several cells of a tablix are selected: the menu offers to merge them.</summary>
    public bool CanMergeCells => _selection.Count > 1 && SelectedCells() is not null;

    /// <summary>A merged cell is among those selected: the menu offers to split it.</summary>
    public bool CanSplitCells => SelectedCells() is { } cells && cells.Any(c => c.ColSpan > 1 || c.RowSpan > 1);

    /// <summary>
    /// Merges the cells selected: the first one's item is kept, over all of them. Refused, with the reason, for cells SSRS
    /// cannot merge or while something else reads an item that would go.
    /// </summary>
    public string? MergeCells()
    {
        if (Document is not { } document) return Refuse("Open a report first.");
        if (TablixOfSelection() is not { } tablix) return Refuse("Select the cells to merge first: Shift+click the last one.");
        try
        {
            var editor = new TablixEditor(document, tablix);
            HashSet<XmlElement> items = [.. _selection.Select(i => i.Element)];
            IReadOnlyList<RdlChange> changes = editor.Merge(items, gone => ReadElsewhere(document, gone), out IReadOnlyList<XmlElement> removed);
            RdlReportItem kept = _selection.First(i => IsAttached(i.Element));
            SetSelection([kept]);
            Do(new DesignEdit($"Cells of {tablix.Name} merged", changes));
            Status = $"Merged {items.Count} cells of {tablix.Name} into that of {kept.Name}; gone with the others: {string.Join(", ", removed.Select(i => i.GetAttribute("Name")))}.";
            return null;
        }
        catch (TablixEditException ex)
        {
            return Refuse(ex.Message);
        }
    }

    /// <summary>Splits the merged cells selected: each cell they covered gets an empty textbox styled as theirs.</summary>
    public string? SplitCells()
    {
        if (Document is not { } document) return Refuse("Open a report first.");
        if (TablixOfSelection() is not { } tablix) return Refuse("Select a merged cell first.");
        try
        {
            var editor = new TablixEditor(document, tablix);
            List<RdlReportItem> kept = [.. _selection];
            IReadOnlyList<RdlChange> changes = editor.Split([.. kept.Select(i => i.Element)]);
            List<string> created = [.. editor.Created];
            Do(new DesignEdit($"Cell of {tablix.Name} split", changes));
            SetSelection([.. created.Select(n => Document!.FindItem(n)).OfType<RdlReportItem>(), .. kept]);
            Status = $"Split {string.Join(", ", kept.Select(i => i.Name))}: {created.Count} new textbox{(created.Count == 1 ? "" : "es")} ({string.Join(", ", created)}).";
            return null;
        }
        catch (TablixEditException ex)
        {
            return Refuse(ex.Message);
        }
    }

    // The tablix all the items selected are directly in; null when they are not.
    private RdlReportItem? TablixOfSelection() =>
        _selection.Count > 0 && _selection[0].Parent is { Kind: "Tablix" } tablix && _selection.All(i => i.Parent?.Element == tablix.Element) ? tablix : null;

    private IReadOnlyList<RdlTablixCell>? SelectedCells() =>
        TablixOfSelection()?.AsTablix() is { } tablix ? TablixEditor.CellsFilled(tablix, [.. _selection.Select(i => i.Element)]) : null;
}

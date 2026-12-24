using System.Xml;
using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// Tablix rows and columns selected as themselves (a click on their bar), which is not the items of their cells
/// (<see cref="SelectTablixBands"/>): the panels show their size, visibility and, of rows, how they stay with their
/// group across pages, the bottom pane their Hidden expression, and the tablix commands act on them.
/// </summary>
public sealed partial class DesignViewModel
{
    /// <summary>The tablix rows or columns selected; null when items, a page part or a group are, or nothing. Selecting some clears those.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRemoveSelection))]
    public partial TablixLines? SelectedLines { get; set; }

    /// <summary>What Remove (Delete) takes away: the items or the tablix rows or columns selected.</summary>
    public bool CanRemoveSelection => SelectedItem is not null || SelectedLines is not null;

    // The item the selection is on: the one selected, or the tablix of the group, rows or columns selected.
    private RdlReportItem? SelectionItem => SelectedItem ?? SelectedGroup?.Tablix ?? SelectedLines?.Tablix;

    partial void OnSelectedLinesChanged(TablixLines? value)
    {
        if (value is not null)
        {
            ShowSectionOf(value.Tablix.Element);
            SelectedPart = null;
            SelectedGroup = null;
        }
        if (value is not null && _selection.Count > 0) SetSelection([]);      // shows the rows
        else ShowSelectionPanels();
    }

    /// <summary>
    /// Selects body rows (or columns) <paramref name="from"/>..<paramref name="to"/> of a tablix, from 0, either order;
    /// <paramref name="toggle"/> (Ctrl): in or out of those selected in the same tablix and direction. False when the
    /// tablix has none there.
    /// </summary>
    public bool SelectLines(RdlReportItem tablix, TablixAxis axis, int from, int to, bool toggle = false)
    {
        IReadOnlyList<RdlTablixMember> leaves = TablixLines.Leaves(tablix, axis);
        (from, to) = (Math.Min(from, to), Math.Max(from, to));
        if (from < 0 || to >= leaves.Count) return false;

        IEnumerable<int> wanted = Enumerable.Range(from, to - from + 1);
        if (toggle && SelectedLines is { } now && now.Axis == axis && now.Tablix.Element == tablix.Element)
        {
            IReadOnlyList<int> selected = now.Indexes;
            wanted = wanted.All(selected.Contains) ? selected.Except(wanted) : selected.Union(wanted);
        }
        List<RdlTablixMember> members = [.. wanted.Order().Select(i => leaves[i])];
        SelectedLines = members.Count == 0 ? null : new TablixLines(tablix, axis, members);
        if (SelectedLines is not { } lines) return true;

        string title = lines.Title;
        Status = $"{char.ToUpperInvariant(title[0])}{title[1..]} selected; double-click {(members.Count == 1 ? "its bar" : "a bar")} to select the cells.";
        return true;
    }

    /// <summary>Selects the items filling the cells of the rows (columns) selected, instead of those.</summary>
    public void SelectCellsOfLines()
    {
        if (SelectedLines is not { } lines) return;
        IReadOnlyList<int> at = lines.Indexes;
        for (int i = 0; i < at.Count; i++) SelectTablixBands(lines.Tablix, lines.Axis, at[i], at[i], add: i > 0);
    }

    // The body cell the tablix commands start from when rows or columns are selected: in the last one, or the first one
    // for what goes before them.
    private static TablixCellRef? CellOf(TablixLines lines, bool first = false)
    {
        IReadOnlyList<int> at = lines.Indexes;
        if (at.Count == 0) return null;
        int index = first ? at[0] : at[^1];
        return lines.Axis == TablixAxis.Row ? new TablixCellRef(lines.Tablix, index, 0) : new TablixCellRef(lines.Tablix, 0, index);
    }

    // After a command that made a row (column): it is selected when rows or columns were, else its cell in line with the one selected.
    private void SelectMade(TablixCellRef cell, TablixAxis axis, int at, bool asLine)
    {
        if (asLine && Document?.FindItem(cell.Tablix.Name) is { } tablix && SelectLines(tablix, axis, at, at)) return;
        SelectedItem = CellItem(cell.Tablix.Name, axis == TablixAxis.Row ? at : cell.Row, axis == TablixAxis.Row ? cell.Column : at);
    }

    // After an edit: the rows (columns) still there, and still rows of their own, stay selected.
    private void ShowLinesAfterEdit(TablixLines lines)
    {
        List<RdlTablixMember> kept = [.. lines.Members.Where(m => IsAttached(m.Element) && m.IsLeaf)];
        if (kept.Count == lines.Members.Count) ShowSelectionPanels();
        else SelectedLines = kept.Count == 0 ? null : lines with { Members = kept };
    }

    // The panels show the rows (columns): their size and visibility, their Hidden expression, their RDL.
    private void ShowLines(TablixLines lines)
    {
        foreach (PropertyRow row in LineRows(lines)) Properties.Add(row);
        FillSlots(SlotCatalog.OfLines(lines.Members));

        string container = lines.Axis == TablixAxis.Row ? "TablixRows/TablixRow" : "TablixColumns/TablixColumn";
        XmlElement[] bodies = [.. lines.Tablix.Element.SelectNodes("*[local-name()='TablixBody']/" + string.Join("/", container.Split('/').Select(n => $"*[local-name()='{n}']")))!.Cast<XmlElement>()];
        string xml = string.Join(Environment.NewLine + Environment.NewLine,
                                 lines.Indexes.Where(i => i < bodies.Length).Zip(lines.Members).Select(p => p.Second.Element.OuterXml + Environment.NewLine + bodies[p.First].OuterXml));
        SelectedXml = xml.Length <= MaxXmlLength ? xml : xml[..MaxXmlLength] + $"{Environment.NewLine}... ({xml.Length:N0} characters, cut)";
    }

    private IEnumerable<PropertyRow> LineRows(TablixLines lines)
    {
        const string General = "General", Visibility = "Visibility";
        bool rows = lines.Axis == TablixAxis.Row;
        IReadOnlyList<int> at = lines.Indexes;
        string title = lines.Title;
        yield return new PropertyRow(General, "Kind", char.ToUpperInvariant(title[0]) + title[1..]);

        if (Layout?.Tablixes.FirstOrDefault(t => t.Tablix.Element == lines.Tablix.Element) is { } layout)
        {
            IReadOnlyList<TablixBand> bands = rows ? layout.Rows : layout.Columns;
            yield return new PropertyRow(General, "Group", Common(at.Where(i => i < bands.Count).Select(i => bands[i].Groups)));
        }
        if (TablixSizes(lines.Tablix, lines.Axis, out IReadOnlyList<XmlElement> sizes))
            yield return new PropertyRow(General, rows ? "Height" : "Width", Common(at.Where(i => i < sizes.Count).Select(i => sizes[i].InnerText.Trim())))
                { IsSize = true, RemoveWhenEmpty = false, Set = text => SizeLines(lines, text) };

        string Shared(string name) => Common(lines.Members.Select(m => RdlItems.PathText(m.Element, "Visibility/" + name) ?? string.Empty));
        yield return new PropertyRow(Visibility, "Hidden", Shared("Hidden")) { Suggestions = Booleans, Set = text => SetLineVisibility(lines, "Hidden", text) };
        yield return new PropertyRow(Visibility, "ToggleItem", Shared("ToggleItem")) { Suggestions = TextboxNames(), Set = text => SetLineVisibility(lines, "ToggleItem", text) };

        // Of rows only: SSRS refuses the first two on a column.
        if (!rows) yield break;
        const string Pages = "Pages";
        yield return new PropertyRow(Pages, "KeepWithGroup", Common(lines.Members.Select(TablixEditor.KeepWithGroupOf)))
            { Choices = TablixEditor.KeepWithGroupValues, Set = text => SetRowPaging(lines, "KeepWithGroup", text.Length == 0 ? "None" : text) };
        yield return new PropertyRow(Pages, "RepeatOnNewPage", Common(lines.Members.Select(TablixEditor.RepeatOnNewPageOf)))
            { Choices = Booleans, Set = text => SetRowPaging(lines, "RepeatOnNewPage", text.Length == 0 ? "false" : text) };
        yield return new PropertyRow(Pages, "KeepTogether", Common(at.Zip(lines.Members).Select(p => KeepsTogether(lines, p.First, p.Second) ? "true" : "false")))
            { Choices = Booleans, Set = text => SetRowsKeptTogether(lines, text == "true") };
    }

    private static bool KeepsTogether(TablixLines lines, int index, RdlTablixMember row) => TablixEditor.KeepsTogether(lines.Tablix, row, index);

    // KeepTogether of the rows selected, and of what fills their cells where it takes that; the status bar names them.
    private string? SetRowsKeptTogether(TablixLines lines, bool together)
    {
        if (Document is not { } document) return Refuse("Open a report first.");
        try
        {
            IReadOnlyList<RdlChange> changes = new TablixEditor(document, lines.Tablix).SetKeepTogether(lines.Indexes, together, out IReadOnlyList<string> items);
            if (changes.Count == 0) return null;
            Do(new DesignEdit($"KeepTogether of {lines.Title}", changes));

            string status = $"KeepTogether of {lines.Title}: {(together ? "true" : "false")}.";
            if (items.Count > 0)
                status += $" {string.Join(", ", items)} too: "
                          + (together ? "SSRS can split the row of a group when only the row has it." : "one item kept together in a cell keeps the row whole.");
            else if (lines.Indexes.Zip(lines.Members).Any(p => KeepsTogether(lines, p.First, p.Second) != together))
                status += " No cell holds a textbox or a rectangle to keep together: SSRS can still split the row of a group.";
            Status = status;
            return null;
        }
        catch (TablixEditException ex)
        {
            return Refuse(ex.Message);
        }
    }

    // KeepWithGroup or RepeatOnNewPage of the rows selected, and of those that have to follow, which the status bar names.
    private string? SetRowPaging(TablixLines lines, string name, string value)
    {
        if (Document is not { } document) return Refuse("Open a report first.");
        try
        {
            var editor = new TablixEditor(document, lines.Tablix);
            IReadOnlyList<int> others;
            IReadOnlyList<RdlChange> changes = name == "KeepWithGroup"
                ? editor.SetKeepWithGroup(lines.Indexes, value, out others)
                : editor.SetRepeatOnNewPage(lines.Indexes, value == "true", out others);
            if (changes.Count == 0) return null;
            Do(new DesignEdit($"{name} of {lines.Title}", changes));

            string status = $"{name} of {lines.Title}: {value}.";
            if (others.Count > 0)
                status += $" Row{(others.Count == 1 ? "" : "s")} {string.Join(", ", others.Select(i => i + 1))} too: "
                          + (name == "KeepWithGroup" ? "no row between a kept row and its group can be left out." : "the rows between two groups all repeat, or none does.");
            if (lines.Members.Any(m => TablixEditor.RepeatOnNewPageOf(m) == "true" && TablixEditor.KeepWithGroupOf(m) == "None"))
                status += " A row repeats only when kept with its group: set KeepWithGroup to After (a header) or Before (a footer).";
            Status = status;
            return null;
        }
        catch (TablixEditException ex)
        {
            return Refuse(ex.Message);
        }
    }

    private static string Common(IEnumerable<string> values)
    {
        List<string> different = [.. values.Distinct(StringComparer.Ordinal)];
        return different.Count == 1 ? different[0] : different.Count == 0 ? string.Empty : Mixed;
    }

    // Every row (column) selected given that height (width), as typed; the tablix's own follows.
    private string? SizeLines(TablixLines lines, string text)
    {
        string own = lines.Axis == TablixAxis.Row ? "Height" : "Width";
        if (!RdlSize.TryParse(text, out RdlSize wanted) || !TablixSizes(lines.Tablix, lines.Axis, out IReadOnlyList<XmlElement> sizes))
            return Refuse($"{own}: \"{text}\" is not a size (1.5in, 2cm, 10mm, 12pt).");

        var changes = new List<RdlChange>();
        double grown = 0;
        foreach (XmlElement size in lines.Indexes.Where(i => i < sizes.Count).Select(i => sizes[i]))
        {
            RdlSize.TryParse(size.InnerText.Trim(), out RdlSize current);
            if (RdlChange.SetText(size, text) is not { } change) continue;
            changes.Add(change);
            grown += wanted.Inches - current.Inches;
        }
        if (changes.Count == 0) return null;
        if (RdlItems.Child(lines.Tablix.Element, own) is { } total && RdlSize.TryParse(total.InnerText.Trim(), out RdlSize totalSize)
            && RdlChange.SetText(total, Format(Math.Max(0, totalSize.Inches + grown), totalSize.Unit)) is { } totalChange)
            changes.Insert(0, totalChange);
        DoPlaced([lines.Tablix.Element], $"{own} of {lines.Title}", changes);
        return null;
    }

    // Hidden or ToggleItem of every row (column) selected; emptied, it goes, and Visibility with its last one.
    private string? SetLineVisibility(TablixLines lines, string name, string text)
    {
        text = text.Trim();
        if (name == "ToggleItem" && text.Length > 0 && !TextboxNames().Contains(text, StringComparer.Ordinal))
            return Refuse($"{text} is no textbox of this report: the toggle item is a textbox that shows or hides the {Line(lines.Axis)}.");
        string path = "Visibility/" + name;
        List<RdlChange> changes = [.. lines.Members.Select(m => text.Length == 0 ? Removed(new SlotTarget(m.Element, path)) : RdlChange.SetProperty(m.Element, path, text)).OfType<RdlChange>()];
        if (changes.Count == 0) return null;
        Do(new DesignEdit($"{name} of {lines.Title}", changes));
        return null;
    }
}

using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>A field a new table can show: its name, type, and what its header cell would hold (a label, its caption, or its name in words).</summary>
public sealed record TableField(string Name, string? Type, string Header);

/// <summary>
/// A new table before its fields are chosen: a dataset dropped on the design, or Table picked in Add. Where it goes
/// (<see cref="Where"/>), a free name, the dataset's fields, and the width left there.
/// </summary>
public sealed record TableDraft(string DataSet, string Where, string Name, IReadOnlyList<TableField> Fields, double Room)
{
    /// <summary>The datasets it could read instead (<see cref="DesignViewModel.TableDraftOn"/>), its own included.</summary>
    public IReadOnlyList<string> DataSets { get; init; } = [DataSet];

    internal DesignViewModel.DropPlace Place { get; init; } = null!;
}

/// <summary>
/// Editing: a dataset dragged from the report data onto the design becomes a table, one undo step, after its fields are
/// chosen (<see cref="TableRequested"/>; <see cref="AddTable"/>). The table is placed as a dropped field's textbox is.
/// Table in Add makes the same, where Add puts items.
/// </summary>
public sealed partial class DesignViewModel
{
    /// <summary>A dataset was dropped, or Table picked in Add: the window asks which fields it shows, then calls <see cref="AddTable"/>.</summary>
    public event EventHandler<TableDraft>? TableRequested;

    /// <summary>The table a dataset dropped at (<paramref name="x"/>, <paramref name="y"/>) would start from; null, with why, when it cannot go there.</summary>
    public TableDraft? NewTableDraft(DataNode dataSet, double x, double y, out string? refusal)
    {
        return TablePlace(dataSet, x, y, out refusal) is { } place ? TableDraftAt(Document!, dataSet.Name, place, [dataSet.Name]) : null;
    }

    /// <summary>The same new table on another of its <see cref="TableDraft.DataSets"/>.</summary>
    public TableDraft TableDraftOn(TableDraft draft, string dataSet) => draft with { DataSet = dataSet, Fields = TableFields(dataSet) };

    private TableDraft TableDraftAt(RdlDocument document, string dataSet, DropPlace place, IReadOnlyList<string> dataSets) =>
        new(dataSet, place.Where, UniqueName(document, "table"), TableFields(dataSet), Math.Max(0, place.Origin.Width - place.Left))
        {
            DataSets = dataSets,
            Place = place,
        };

    private List<TableField> TableFields(string dataSet) =>
        [.. FieldsOf(dataSet).Select(f => new TableField(f.Name, f.Detail, HeaderValue(f)))];

    /// <summary>
    /// Adds the table of <paramref name="draft"/> named <paramref name="name"/>, a column for each of <paramref name="fields"/>
    /// in that order, and selects it. Returns why it was refused, or null.
    /// </summary>
    public string? AddTable(TableDraft draft, string name, IReadOnlyList<string> fields)
    {
        if (Document is not { } document) return Refuse("Open a report first.");
        if (Data.FirstOrDefault(n => n.IsDataSet && n.Name == draft.DataSet) is not { } dataSet) return Refuse($"This report has no dataset {draft.DataSet}.");
        DropPlace place = draft.Place;

        name = name.Trim();
        if (!Identifier.IsMatch(name)) return Refuse($"\"{name}\" is not a name: a letter first, then letters, digits or _.");
        HashSet<string> used = UsedNames(document);
        foreach (string taken in new[] { name, name + "_Details_Group" })
            if (used.Contains(taken)) return Refuse($"The name {taken} is already used in this report.");
        if (fields.Count == 0) return Refuse("Tick the fields the table shows.");
        var columns = new List<TableColumnSpec>();
        foreach (string field in fields)
        {
            if (dataSet.Children.FirstOrDefault(f => f.Name == field) is not { } node) return Refuse($"{draft.DataSet} has no field {field}.");
            columns.Add(new TableColumnSpec(field, UniqueName(used, "Textbox"), HeaderValue(node),
                                            UniqueName(used, Identifier.IsMatch(field) ? field : "Textbox", plainFirst: true)));
        }

        var spec = new TableSpec(name, draft.DataSet, columns, place.Top, place.Left, DominantLook(document));
        XmlElement tablix = TableBuilder.Build(document.Xml, place.Container.NamespaceURI, spec);
        List<RdlChange> changes = [AddTo(document, place.Container, tablix)];
        string grown = Grow(changes, [tablix]);
        Do(new DesignEdit($"Table {name} added", changes));
        SelectedItem = Document?.FindItem(name);

        // The body grows to hold it, a rectangle does not.
        double width = TableBuilder.Size(columns.Count).Width, room = Math.Max(0, place.Origin.Width - place.Left);
        string wider = place.Scope is not null && width > room + 1e-9
            ? $"; at {Format(width, "in")} wide it is wider than the {Format(room, "in")} left in {place.Where}" : string.Empty;
        Status = $"Added the table {name} on {draft.DataSet} to {place.Where}: {columns.Count} column{(columns.Count == 1 ? "" : "s")} ({string.Join(", ", fields)}){wider}.{grown}";
        return null;
    }

    /// <summary>The texts of label ids (<c>@SYS7149</c>) in the label language, each once; an id with no text maps to null.</summary>
    public async Task<IReadOnlyDictionary<string, string?>> LabelTextsAsync(IReadOnlyCollection<string> labelIds)
    {
        if (labelIds.Count == 0 || string.IsNullOrEmpty(PackagesFolder)) return new Dictionary<string, string?>();
        return await _labels.ReadAsync(PackagesFolder, LabelLanguage, [.. labelIds.Distinct(StringComparer.OrdinalIgnoreCase)]);
    }

    // A dataset's table goes where a field's textbox would (a rectangle in a tablix cell included), not onto a cell's
    // own item, nor inside a data region on another dataset (a nested data region reads its parent's dataset: SSRS's
    // rule as commonly stated, not tested here).
    private DropPlace? TablePlace(DataNode dataSet, double x, double y, out string? refusal)
    {
        refusal = null;
        if (Document is not { } document || Layout is not { } layout) return FailPlace("Open a report first.", out refusal);
        if (document.Version == RdlSchemaVersion.Rdl2005) return FailPlace("This design uses the RDL 2005 schema: items are added to 2008 designs and later.", out refusal);
        if (dataSet.Children.Count == 0) return FailPlace($"{dataSet.Name} has no field to show.", out refusal);
        if (layout.Bands.FirstOrDefault(b => b.Rect.Contains(x, y)) is not { } band)
            return FailPlace("Drop it on the page header, the body or the page footer.", out refusal);
        if (band.Area != RdlArea.Body)
            return FailPlace($"A table goes in the body: SSRS takes no data region in the {band.Title.ToLowerInvariant()}.", out refusal);

        LayoutBox? hit = layout.HitTest(x, y, 0);
        if (hit is { InCell: true } && hit.Item.Kind != "Rectangle")
            return FailPlace($"{hit.Item.Name} fills a tablix cell: drop the table on a rectangle or on empty space.", out refusal);
        if (PlaceAt(document, layout, band, hit, x, y, out refusal) is not { } place) return null;
        if (ScopeDataSet(place.Scope) is { } outer && !outer.Equals(dataSet.Name, StringComparison.OrdinalIgnoreCase))
            return FailPlace($"{place.Where} is inside a data region on {outer}: a table there reads {outer} too. Drop {dataSet.Name} outside it.", out refusal);
        return DetailsRefusal(place, "A table") is { } details ? FailPlace(details, out refusal) : place;
    }

    // A header cell's value: the field's caption label (=Labels!@SYS7576), else its caption text, else its name in words.
    private static string HeaderValue(DataNode field)
    {
        string caption = field.Caption?.Trim() ?? string.Empty;
        if (caption.StartsWith('@') && RdlExpression.TryGetLabelOnly("=Labels!" + caption, out _)) return "=Labels!" + caption;
        if (caption.Length > 0 && !caption.StartsWith('@') && !caption.StartsWith('=')) return caption;
        return WordBreak.Replace(field.Name, " ").Trim();
    }

    // The font most of the report's text runs use, family and size apart: a new table looks like the rest.
    private static TextLook DominantLook(RdlDocument document)
    {
        string? Commonest(string property) => document.Xml
            .SelectNodes($"//*[local-name()='TextRun']/*[local-name()='Style']/*[local-name()='{property}']")!.Cast<XmlElement>()
            .Select(e => e.InnerText.Trim()).Where(t => t.Length > 0 && !t.StartsWith('='))
            .GroupBy(t => t, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        return new TextLook(Commonest("FontFamily"), Commonest("FontSize"));
    }

    private static DropPlace? FailPlace(string reason, out string? refusal)
    {
        refusal = reason;
        return null;
    }
}

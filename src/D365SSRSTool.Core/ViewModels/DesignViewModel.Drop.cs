using System.Text.RegularExpressions;
using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>Where a field, parameter or dataset dragged over the design would land (<see cref="LayoutRect"/>, inches) and what it would do.</summary>
public sealed record DataDrop(LayoutRect Target, string Description);

/// <summary>
/// Editing: a field or report parameter dragged from the report data onto the design, one undo step. Onto a textbox:
/// its value becomes the field (<c>=Fields!Name.Value</c> in a data region on its dataset, else
/// <c>=First(Fields!Name.Value, "DataSet")</c>) or <c>=Parameters!Name.Value</c>; in a tablix cell under an empty static
/// cell above a grouped row, that cell gets the field's name as its header. Anywhere else: a new textbox, named after
/// it, at the drop point, in the rectangle or band there.
/// </summary>
public sealed partial class DesignViewModel
{
    // What a drop does: a textbox's text run set (Run), or a new textbox (Container, Left, Top, Name); a header with it.
    private sealed record DropPlan(LayoutRect Target, string Description, string Expression, RdlTextRun? Run, string? TextboxName,
                                   XmlElement? Container, string? Where, double Left, double Top, string? Name,
                                   RdlTextRun? HeaderRun, string? HeaderName, string? HeaderText);

    private const double DropWidth = 1, DropHeight = 0.25;     // a new textbox's size, as AddItem makes it

    private static readonly Regex Identifier = new("^[A-Za-z][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);
    private static readonly Regex WordBreak = new("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])|_+", RegexOptions.CultureInvariant);

    /// <summary>
    /// What dropping <paramref name="node"/> (a field, report parameter or dataset) at (<paramref name="x"/>, <paramref name="y"/>),
    /// inches on the design, would do; null when it cannot land there (<see cref="DropData"/> says why).
    /// </summary>
    public DataDrop? DropTarget(DataNode node, double x, double y)
    {
        if (node.IsDataSet)
        {
            if (TablePlace(node, x, y, out _) is not { } place) return null;
            (double width, double height) = TableBuilder.Size(1);
            return new DataDrop(new LayoutRect(place.Origin.X + place.Left, place.Origin.Y + place.Top, width, height),
                                $"New table on {node.Name} in {place.Where}: choose its fields");
        }
        if (ColumnAt(node, x, y) is { } column) return new DataDrop(column.Strip, Describe(column));
        return Plan(node, x, y, out _) is { } plan ? new DataDrop(plan.Target, plan.Description) : null;
    }

    /// <summary>
    /// Drops <paramref name="node"/> at (<paramref name="x"/>, <paramref name="y"/>) and selects what shows it; a dataset
    /// asks for its table's fields first (<see cref="TableRequested"/>). Returns why it was refused, or null.
    /// </summary>
    public string? DropData(DataNode node, double x, double y)
    {
        if (node.IsDataSet)
        {
            if (NewTableDraft(node, x, y, out string? why) is not { } draft) return Refuse(why!);
            Status = $"Choose the fields of the table {draft.Name} on {node.Name}.";
            TableRequested?.Invoke(this, draft);
            return null;
        }
        if (Document is not null && ColumnAt(node, x, y) is { } column) return DropColumn(node, column);
        if (Plan(node, x, y, out string? refusal) is not { } plan) return Refuse(refusal!);
        RdlDocument document = Document!;

        var changes = new List<RdlChange>();
        string select, grown = string.Empty;
        if (plan.Run is { } run)
        {
            if (RdlChange.SetProperty(run.Element, "Value", plan.Expression) is { } change) changes.Add(change);
            select = plan.TextboxName!;
        }
        else
        {
            XmlElement element = RdlItems.New(document.Xml, plan.Container!.NamespaceURI, "Textbox", plan.Name!,
                                         Format(plan.Top, "in"), Format(plan.Left, "in"));
            element.SelectSingleNode(".//*[local-name()='TextRun']/*[local-name()='Value']")!.InnerText = plan.Expression;
            changes.Add(AddTo(document, plan.Container, element));
            grown = Grow(changes, [element]);
            select = plan.Name!;
        }
        if (plan.HeaderRun is { } header && RdlChange.SetProperty(header.Element, "Value", plan.HeaderText!) is { } headerChange)
            changes.Add(headerChange);
        if (changes.Count == 0)
        {
            Status = $"{plan.TextboxName} already shows {plan.Expression}.";
            return null;
        }

        Do(new DesignEdit($"{node.Name} dropped on {select}", changes));
        SelectedItem = Document?.FindItem(select);
        Status = plan.Run is not null
            ? $"{select} now shows {plan.Expression}" + (plan.HeaderName is null ? "." : $"; its header {plan.HeaderName} reads \"{plan.HeaderText}\".")
            : $"Added Textbox {select} to {plan.Where}: {plan.Expression}.{grown}";
        return null;
    }

    private DropPlan? Plan(DataNode node, double x, double y, out string? refusal)
    {
        refusal = null;
        if (Document is not { } document || Layout is not { } layout) return Fail("Open a report first.", out refusal);
        if (document.Version == RdlSchemaVersion.Rdl2005) return Fail("This design uses the RDL 2005 schema: items are added to 2008 designs and later.", out refusal);
        bool field = node.Kind == DataNodeKind.Field && node.DataSet is not null;
        if (!field && node.Kind != DataNodeKind.Parameter) return Fail("Drag a field, a parameter or a dataset onto the design.", out refusal);
        if (layout.Bands.FirstOrDefault(b => b.Rect.Contains(x, y)) is not { } band)
            return Fail("Drop it on the page header, the body or the page footer.", out refusal);

        LayoutBox? hit = layout.HitTest(x, y, 0);
        if (hit is { Item.Kind: "Textbox" })
            return IntoTextbox(layout, node, field, hit, out refusal);
        if (hit is { InCell: true } && hit.Item.Kind != "Rectangle")
            return Fail($"{hit.Item.Name} fills a tablix cell and is a {hit.Item.Kind}: drop onto a textbox or a rectangle.", out refusal);

        if (PlaceAt(document, layout, band, hit, x, y, out refusal) is not { } place) return null;
        string name = UniqueName(document, Identifier.IsMatch(node.Name) ? node.Name : "Textbox", plainFirst: true);
        string expression = Expression(node, field, ScopeDataSet(place.Scope));
        return new DropPlan(new LayoutRect(place.Origin.X + place.Left, place.Origin.Y + place.Top, DropWidth, DropHeight),
                            $"New textbox {name} in {place.Where}: {expression}", expression, null, null,
                            place.Container, place.Where, place.Left, place.Top, name, null, null, null);
    }

    // Where a new item dropped at (x, y) goes: its container (the rectangle there, else the container of the item there,
    // else the band), that container's place on the design, the item around it (null: a band) and its position in it.
    internal sealed record DropPlace(XmlElement Container, string Where, LayoutRect Origin, RdlReportItem? Scope, double Left, double Top);

    private DropPlace? PlaceAt(RdlDocument document, DesignLayout layout, LayoutBand band, LayoutBox? hit, double x, double y, out string? refusal)
    {
        refusal = null;
        XmlElement container;
        string where;
        LayoutRect origin;
        RdlReportItem? scope;
        if (hit is { Item.Kind: "Rectangle" })
        {
            (container, where, origin, scope) = (hit.Item.Element, hit.Item.Name, hit.Rect.Normalized, hit.Item);
        }
        else if (hit?.Item.Parent is { Kind: "Rectangle" } rectangle && layout.Find(rectangle) is { } parentBox)
        {
            (container, where, origin, scope) = (rectangle.Element, rectangle.Name, parentBox.Rect.Normalized, rectangle);
        }
        else if (BandElement(band.Area) is { } bandElement)
        {
            (container, where, origin, scope) = (bandElement, band.Title, band.Rect, null);
        }
        else
        {
            refusal = $"This design has no {band.Title.ToLowerInvariant()} to add to.";
            return null;
        }

        double left = Math.Max(0, Math.Round((x - origin.X) / Snap) * Snap), top = Math.Max(0, Math.Round((y - origin.Y) / Snap) * Snap);
        return new DropPlace(container, where, origin, scope, left, top);
    }

    // A field or parameter into a textbox, its value replaced; in a tablix cell under the empty static cell above a
    // grouped row, that cell gets the field's name as its header.
    private DropPlan? IntoTextbox(DesignLayout layout, DataNode node, bool field, LayoutBox hit, out string? refusal)
    {
        refusal = null;
        RdlReportItem textbox = hit.Item;
        if (textbox.TextRuns.Count != 1)
            return Fail($"{textbox.Name} holds {textbox.TextRuns.Count} text runs: edit its value instead.", out refusal);

        string expression = Expression(node, field, ScopeDataSet(textbox));
        RdlTextRun? headerRun = null;
        string? headerName = null, headerText = null;
        if (field && hit.InCell && CellOf(textbox) is { } cell && cell.Row > 0 && layout.TablixAround(textbox) is { } tablix
            && cell.Row < tablix.Rows.Count && tablix.Rows[cell.Row].Groups != "(static)" && tablix.Rows[cell.Row - 1].Groups == "(static)"
            && CellItem(cell.Tablix.Name, cell.Row - 1, cell.Column) is { Kind: "Textbox" } above
            && above.TextRuns.Count == 1 && above.TextRuns[0].Value.Length == 0)
        {
            headerRun = above.TextRuns[0];
            headerName = above.Name;
            headerText = WordBreak.Replace(node.Name, " ").Trim();
        }
        string description = $"{textbox.Name}: {expression}" + (headerName is null ? string.Empty : $"; header {headerName}: {headerText}");
        return new DropPlan(hit.Rect, description, expression, textbox.TextRuns[0], textbox.Name,
                            null, null, 0, 0, null, headerRun, headerName, headerText);
    }

    // A parameter's value; a field's, read in its row when the scope reads its dataset, else from its dataset's first row.
    private static string Expression(DataNode node, bool field, string? scopeDataSet)
    {
        if (!field) return $"=Parameters!{node.Name}.Value";
        return string.Equals(scopeDataSet, node.DataSet, StringComparison.OrdinalIgnoreCase)
            ? $"=Fields!{node.Name}.Value"
            : $"=First(Fields!{node.Name}.Value, \"{node.DataSet}\")";
    }

    // The dataset a bare Fields! reads at an item: its data region's (one without DataSetName: the report's only dataset);
    // null outside any data region, where a field needs an aggregate naming its dataset.
    private string? ScopeDataSet(RdlReportItem? item)
    {
        for (RdlReportItem? x = item; x is not null; x = x.Parent)
            if (x.IsDataRegion || x.Kind is "Tablix" or "Chart" or "GaugePanel" or "Map") return x.DataSetName ?? _onlyDataSet;
        return null;
    }

    // A band of the section shown.
    private XmlElement? BandElement(RdlArea area) => Section is { } section ? PartElement(section, PartOf(area)) : null;

    private static DropPlan? Fail(string reason, out string? refusal)
    {
        refusal = reason;
        return null;
    }
}

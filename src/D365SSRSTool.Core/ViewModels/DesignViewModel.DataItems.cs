using System.Globalization;
using System.IO;
using System.Xml;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// An item about to be added, before what it shows is chosen: its kind, a free name, where it goes, and the datasets it
/// can read (one inside a data region: SSRS lets a nested one read no other).
/// </summary>
public sealed record ItemDraft(AddableKind Kind, string Name, string Where, IReadOnlyList<string> DataSets)
{
    internal DesignViewModel.AddTarget Target { get; init; } = null!;
}

/// <summary>
/// Editing: items that show data (matrix, list, chart, data bar, sparkline, gauge, indicator) and subreports, one undo
/// step each, after what they show is chosen (<see cref="ItemRequested"/>; <see cref="AddItem(ItemDraft, string, string?, IReadOnlyDictionary{ItemInput, string})"/>).
/// </summary>
public sealed partial class DesignViewModel
{
    // The report last read for a subreport: its designs are listed, then its parameters passed.
    private AxReportFile? _subreport;

    /// <summary>A kind picked in Add asks what it shows: the window does, then calls <c>AddItem</c>.</summary>
    public event EventHandler<ItemDraft>? ItemRequested;

    /// <summary>The reports of the packages folder, for a subreport; none when not set.</summary>
    public Func<IReadOnlyList<ReportEntry>>? ListReports { get; set; }

    // Asks what an item of this kind shows; the item is added once that is answered.
    private string? AskFor(RdlDocument document, AddableKind kind, AddTarget target)
    {
        IReadOnlyList<string> dataSets = kind.IsDataRegion ? DataSetsFor(target.Place) : [];
        if (kind.IsDataRegion && dataSets.Count == 0) return Refuse($"This report has no dataset with fields: {kind.Phrase} reads one.");
        if (kind.Name == "Table")
        {
            TableDraft table = TableDraftAt(document, dataSets[0], target.Place, dataSets);
            Status = $"Choose the fields of the table {table.Name}.";
            TableRequested?.Invoke(this, table);
            return null;
        }
        var draft = new ItemDraft(kind, UniqueName(document, kind.Stem), target.Place.Where, dataSets) { Target = target };
        Status = $"Choose what {draft.Name} shows.";
        ItemRequested?.Invoke(this, draft);
        return null;
    }

    // The datasets a region put there can read: the one of the region around it, else any with fields.
    private List<string> DataSetsFor(DropPlace place)
    {
        string? outer = ScopeDataSet(place.Scope);
        return Data.Where(n => n.IsDataSet && n.Children.Count > 0 && (outer is null || n.Name.Equals(outer, StringComparison.OrdinalIgnoreCase)))
                   .Select(n => n.Name).ToList();
    }

    private IReadOnlyList<DataNode> FieldsOf(string? dataSet) =>
        Data.FirstOrDefault(n => n.IsDataSet && n.Name.Equals(dataSet, StringComparison.OrdinalIgnoreCase)) is { } node ? node.Children : [];

    /// <summary>
    /// What <paramref name="input"/> can be on <paramref name="dataSet"/>, and what it starts as: fields to group by,
    /// aggregates to show, a list of types, reports. Anything else can be typed, but for a type.
    /// </summary>
    public (IReadOnlyList<string> Choices, string Default) InputChoices(ItemDraft draft, ItemInput input, string? dataSet)
    {
        AddableKind kind = draft.Kind;
        IReadOnlyList<DataNode> fields = FieldsOf(dataSet);
        List<string> groups = [.. fields.Select(f => $"=Fields!{f.Name}.Value")];
        // It starts with what reads like a name, not a figure, and has more than one value there: not what a row around it is grouped by.
        HashSet<string> around = [.. GroupsAround(draft.Target.Place.Scope).SelectMany(g => g.SelectNodes(".//*[local-name()='GroupExpression']")!.Cast<XmlElement>()).Select(e => e.InnerText.Trim())];
        List<string> texts = [.. fields.Where(f => !IsNumeric(f)).Select(f => $"=Fields!{f.Name}.Value").OrderBy(around.Contains)];
        bool ranged = kind.Name == "Gauge" || !SharesRange(draft.Target);
        string Nth(int n) => texts.Count > n ? texts[n] : groups.Except(texts.Take(n)).FirstOrDefault() ?? string.Empty;
        switch (input)
        {
            case ItemInput.Type:
                return (kind.Types, kind.Types[0]);
            case ItemInput.Rows or ItemInput.Category:
                return (groups, Nth(0));
            case ItemInput.Columns:
                return (groups, Nth(1));
            case ItemInput.Series or ItemInput.GroupBy:
                return (groups, string.Empty);
            case ItemInput.Value:
                DataNode? figure = fields.FirstOrDefault(f => f.Detail is "Decimal" or "Double") ?? fields.FirstOrDefault(IsNumeric) ?? fields.FirstOrDefault();
                return ([.. fields.OrderByDescending(IsNumeric).Select(Aggregate)], figure is null ? string.Empty : Aggregate(figure));
            case ItemInput.Minimum:
                return ([], ranged ? "0" : string.Empty);
            case ItemInput.Maximum:
                return ([], ranged ? "100" : string.Empty);
            case ItemInput.Source:
                return (ImageSources, ImageSources[0]);
            case ItemInput.Sizing:
                return (Sizings, Sizings[0]);
            case ItemInput.MimeType:
                return (ImageFile.MimeTypes, DefaultMimeType);
            case ItemInput.Report:
                return ([.. (ListReports?.Invoke() ?? []).Select(r => r.Name).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)], string.Empty);
            default:
                return ([], string.Empty);
        }
    }

    /// <summary>The precision designs of a report of the packages folder, for a subreport; none when it cannot be read.</summary>
    public IReadOnlyList<string> SubreportDesigns(string report) =>
        ReadSubreport(report) is { } file ? [.. file.Designs.Where(d => d.IsPrecisionDesign).Select(d => d.Name)] : [];

    private AxReportFile? ReadSubreport(string report)
    {
        report = report.Trim();
        if (_subreport is { } last && last.Name.Equals(report, StringComparison.OrdinalIgnoreCase)) return last;
        if ((ListReports?.Invoke() ?? []).FirstOrDefault(r => r.Name.Equals(report, StringComparison.OrdinalIgnoreCase)) is not { } entry) return null;
        try
        {
            return _subreport = AxReportFile.Read(entry.FilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            return null;
        }
    }

    /// <summary>
    /// Adds the item of <paramref name="draft"/> named <paramref name="name"/>, reading <paramref name="dataSet"/> and
    /// showing <paramref name="inputs"/> (expressions, or the names of fields), and selects it. Returns why it was refused, or null.
    /// </summary>
    public string? AddItem(ItemDraft draft, string name, string? dataSet, IReadOnlyDictionary<ItemInput, string> inputs)
    {
        if (Document is not { } document) return Refuse("Open a report first.");
        AddableKind kind = draft.Kind;
        AddTarget target = draft.Target;
        name = name.Trim();
        HashSet<string> used = UsedNames(document);
        if (!Identifier.IsMatch(name)) return Refuse($"\"{name}\" is not a name: a letter first, then letters, digits or _.");
        if (used.Contains(name)) return Refuse($"The name {name} is already used in this report.");
        if (kind.IsDataRegion && !draft.DataSets.Contains(dataSet, StringComparer.OrdinalIgnoreCase)) return Refuse($"Choose the dataset {kind.Phrase} reads.");
        used.Add(name);
        if (kind.IsImage) return AddImage(document, draft, name, used, inputs);

        var given = new Dictionary<ItemInput, string>();
        foreach (ItemInput input in kind.Inputs)
        {
            if (Resolve(draft, input, inputs.GetValueOrDefault(input, string.Empty), dataSet, out string text) is { } wrong) return Refuse(wrong);
            given[input] = text;
        }

        IReadOnlyList<(string, string)> parameters = [];
        string notPassed = string.Empty;
        if (kind.IsSubreport && SubreportParameters(given, out parameters, out notPassed) is { } unknown) return Refuse(unknown);

        string ns = target.Place.Container.NamespaceURI;
        (double top, double left) = (target.Place.Top, target.Place.Left);
        TextLook look = DominantLook(document);
        XmlElement element = kind.Name switch
        {
            "Matrix" => TableBuilder.BuildMatrix(document.Xml, ns, name, dataSet!, (GroupName(ItemInput.Rows), given[ItemInput.Rows]),
                                                 (GroupName(ItemInput.Columns), given[ItemInput.Columns]), given[ItemInput.Value],
                                                 (UniqueName(used, "Textbox"), UniqueName(used, "Textbox"), UniqueName(used, "Textbox"), UniqueName(used, "Textbox")),
                                                 top, left, look),
            "List" => TableBuilder.BuildList(document.Xml, ns, name, dataSet!, (GroupName(ItemInput.GroupBy), given[ItemInput.GroupBy]),
                                             UniqueName(used, "Rectangle"), top, left, kind.Width, kind.Height),
            _ => DataItemBuilder.Build(document.Xml, ns, new DataItemSpec(kind, name, dataSet, given, look)
            {
                Place = target.Replaced is null ? (top, left) : null,
                Around = document.Version >= RdlSchemaVersion.Rdl2010 ? TablixAround(target.Place.Scope) : null,
                ValueText = Caption(given.GetValueOrDefault(ItemInput.Value), dataSet),
                CategoryText = Caption(given.GetValueOrDefault(ItemInput.Category), dataSet),
                Parameters = parameters,
            }),
        };
        string grown = AddMade(document, target, element);

        string shows = kind.IsSubreport ? $"{given[ItemInput.Report]}.{given[ItemInput.Design]}"
            : kind.Name == "List" ? $"{dataSet}, {(given[ItemInput.GroupBy].Length == 0 ? "once for each row" : "once for each " + given[ItemInput.GroupBy])}"
            : $"{given[ItemInput.Value]} of {dataSet}";
        Status = $"Added {kind.Name} {name} to {target.Place.Where}{InPlaceOf(target)}: {shows}.{notPassed}{grown}";
        return null;

        // table1's groups in D365's reports: table1_Details_Group, table1_Item.
        string GroupName(ItemInput input) =>
            UniqueName(used, $"{name}_{(given[input].Length == 0 ? "Details_Group" : FieldIn(given[input], dataSet)?.Name ?? (input == ItemInput.Columns ? "Column_Group" : "Row_Group"))}", plainFirst: true);
    }

    // What was typed as RDL holds it: an expression as it is, once its fields are known; the name of a field as its value
    // (a group) or its aggregate (a figure). Returns why not, or null.
    private string? Resolve(ItemDraft draft, ItemInput input, string typed, string? dataSet, out string text)
    {
        AddableKind kind = draft.Kind;
        text = typed.Trim();
        string label = InputLabel(kind, input);
        if (text.Length == 0)
        {
            if (input is ItemInput.Series or ItemInput.GroupBy or ItemInput.Title) return null;
            if (kind.Name != "Indicator" || input is not (ItemInput.Minimum or ItemInput.Maximum)) return $"{label}: nothing is chosen.";
            return SharesRange(draft.Target) ? null : $"{label}: outside a tablix there are no other rows to range over, give one.";
        }
        switch (input)
        {
            case ItemInput.Type:
                return kind.Types.Contains(text) ? null : $"{label}: {text} is none of {string.Join(", ", kind.Types)}.";
            case ItemInput.Title or ItemInput.Report or ItemInput.Design when !text.StartsWith('='):
                return null;
            case ItemInput.Report or ItemInput.Design:
                return $"{label}: give its name, not an expression.";
        }
        if (text.StartsWith('='))
        {
            IReadOnlyList<DataNode> fields = FieldsOf(dataSet);
            RdlReference? unknown = RdlExpression.References(text)
                .FirstOrDefault(r => r.Collection == "Fields" && r.Scope is null && !fields.Any(f => f.Name.Equals(r.Name, StringComparison.OrdinalIgnoreCase)));
            return unknown is null ? null : $"{label}: {dataSet} has no field {unknown.Name}.";
        }
        string name = text;
        if (input is ItemInput.Minimum or ItemInput.Maximum && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return null;
        if (FieldsOf(dataSet).FirstOrDefault(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is not { } field)
            return $"{label}: \"{name}\" is neither a field of {dataSet} nor an expression (=...).";
        text = input is ItemInput.Value or ItemInput.Minimum or ItemInput.Maximum ? Aggregate(field) : $"=Fields!{field.Name}.Value";
        return null;
    }

    // In a tablix, an indicator can take its range from the other rows: the server asks for that scope, or for both ends.
    private static bool SharesRange(AddTarget target) => TablixAround(target.Place.Scope) is not null;

    /// <summary>What an input is called in the dialog and in messages.</summary>
    public static string InputLabel(AddableKind kind, ItemInput input) => input switch
    {
        ItemInput.Type when kind.Name == "Indicator" => "Icons",
        ItemInput.GroupBy => "Group by",
        ItemInput.Picture => "Image",
        ItemInput.MimeType => "MIME type",
        ItemInput.Category when kind.Name == "Sparkline" => "Points",
        _ => input.ToString(),
    };

    // A subreport's design checked, and the parameters it is given: those of its own this report has too, by name.
    private string? SubreportParameters(Dictionary<ItemInput, string> given, out IReadOnlyList<(string, string)> parameters, out string notPassed)
    {
        (parameters, notPassed) = ([], string.Empty);
        string report = given[ItemInput.Report], design = given[ItemInput.Design];
        if (ReadSubreport(report) is not { } file) return $"No report {report} in this packages folder.";
        if (file.Designs.FirstOrDefault(d => d.IsPrecisionDesign && d.Name.Equals(design, StringComparison.OrdinalIgnoreCase)) is not { } found)
            return $"{file.Name} has no precision design {design}.";
        (given[ItemInput.Report], given[ItemInput.Design]) = (file.Name, found.Name);
        List<string> names = file.Parameters.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        parameters = [.. names.Where(_parameterNodes.ContainsKey).Select(n => (n, $"=Parameters!{_parameterNodes[n].Name}.Value"))];
        List<string> others = names.Where(n => !_parameterNodes.ContainsKey(n)).ToList();
        if (others.Count > 0)
            notPassed = $" Not passed, this report having none of the name: {string.Join(", ", others.Take(6))}{(others.Count > 6 ? $" and {others.Count - 6} more" : string.Empty)}.";
        return null;
    }

    private static bool IsNumeric(DataNode field) => field.Detail is { } type && NumericTypes.Contains(type);

    private static string Aggregate(DataNode field) => $"={(IsNumeric(field) ? "Sum" : "Count")}(Fields!{field.Name}.Value)";

    // The field an expression reads first; null when it reads none of the dataset.
    private DataNode? FieldIn(string? expression, string? dataSet) =>
        RdlExpression.References(expression ?? string.Empty).Where(r => r.Collection == "Fields")
            .Select(r => FieldsOf(dataSet).FirstOrDefault(f => f.Name.Equals(r.Name, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(f => f is not null);

    // What an axis or a legend calls an expression: its field, as a table's header does.
    private string Caption(string? expression, string? dataSet) => FieldIn(expression, dataSet) is { } field ? HeaderValue(field) : string.Empty;

    private static string? TablixAround(RdlReportItem? item)
    {
        for (RdlReportItem? x = item; x is not null; x = x.Parent)
            if (x.Kind == "Tablix") return x.Name;
        return null;
    }
}

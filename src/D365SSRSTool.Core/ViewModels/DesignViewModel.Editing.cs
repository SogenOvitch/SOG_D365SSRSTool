using System.Collections.ObjectModel;
using System.Xml;
using CommunityToolkit.Mvvm.ComponentModel;
using D365KnowledgeBase.Devbox;
using D365KnowledgeBase.Reports;
using D365SSRSTool.Contracts;
using D365SSRSTool.Core.Catalog;
using D365SSRSTool.Core.Design;
using D365SSRSTool.Core.Preview;
using WpfKit.Status;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// Editing the design shown: properties and expressions set through <see cref="RdlChange"/> (undone and done again
/// by <see cref="History"/>), and saving the design back into its AxReport file.
/// </summary>
public sealed partial class DesignViewModel
{
    // The texts of the designs saved since the report was opened, by design name: the entries of Designs keep the text
    // read at opening.
    private readonly Dictionary<string, string> _savedTexts = new(StringComparer.OrdinalIgnoreCase);
    private FileStamp _fileStamp;
    private string? _openedText;              // the design's RDL as read or last saved: its own schema errors are not an edit's

    /// <summary>The edits of the design shown, for Undo and Redo; another design shown forgets them.</summary>
    public EditHistory History { get; } = new();

    /// <summary>The reference beside the expression editor (constants, built-in fields, the report's data, operators, functions).</summary>
    public ExpressionReferenceViewModel Reference { get; }

    /// <summary>A label finder over <see cref="PackagesFolder"/>, in <see cref="LabelLanguage"/> to start with.</summary>
    public LabelFinderViewModel CreateLabelFinder(string text) =>
        new(language => _labels.LabelFilesAsync(PackagesFolder, language), LabelLanguage, text);

    /// <summary>Starts listing the label files of <see cref="LabelLanguage"/> (the finder then opens on them at once).</summary>
    public void PrefetchLabelFiles()
    {
        if (!string.IsNullOrEmpty(PackagesFolder)) _ = _labels.LabelFilesAsync(PackagesFolder, LabelLanguage);
    }

    /// <summary>Changes at each edit, undo, redo and save: the preview renders again.</summary>
    [ObservableProperty]
    public partial int EditVersion { get; private set; }

    /// <summary>Why the report cannot be saved where it is (a model that is not customizable); null when it can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDuplicateDesign))]
    public partial string? SaveBlocker { get; private set; }

    [ObservableProperty]
    public partial bool IsSaving { get; private set; }

    /// <summary>The schema errors that stopped the last save; empty otherwise.</summary>
    public ObservableCollection<string> SaveErrors { get; } = [];

    /// <summary>Checks a design's RDL against its schema before a save (the engine's); null: not checked.</summary>
    public Func<string, CancellationToken, Task<ValidateResponse>>? ValidateRdl { get; set; }

    /// <summary>Asked before edits not saved are dropped (the question in, true to drop them); null: dropped without asking.</summary>
    public Func<string, bool>? ConfirmDiscard { get; set; }

    /// <summary>The text of <see cref="SelectedExpression"/> being edited; Apply sets it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDraftChanged), nameof(CanSplitText))]
    public partial string ExpressionDraft { get; set; } = string.Empty;

    public bool IsDraftChanged => SelectedSlot is { } slot
        ? Normalize(ExpressionDraft) != (slot.Text ?? string.Empty)
        : SelectedExpression is not null && Normalize(ExpressionDraft) != SelectedExpression.Text;

    /// <summary>What the expression editor offers to insert: the fields of the dataset in scope, then the parameters.</summary>
    public ObservableCollection<string> InsertableFields { get; } = [];

    public ObservableCollection<string> InsertableParameters { get; } = [];

    /// <summary>
    /// True when the design shown may be left (another design or report, closing): nothing unsaved, or the user lets the
    /// edits go.
    /// </summary>
    public bool CanLeave()
    {
        if (!HasUnsavedChanges) return true;
        string question = $"The edits of {Report?.Name} / {SelectedDesign?.Name} are not saved. Discard them?";
        return ConfirmDiscard?.Invoke(question) ?? true;
    }

    /// <summary>
    /// Sets a property from the properties panel. Returns why it was refused (not a size...), also put in <see cref="Status"/>,
    /// or null when it was set or nothing changed.
    /// </summary>
    public string? EditProperty(PropertyRow row, string text)
    {
        if (Document is null || !row.IsEditable) return Refuse($"{row.Name.Trim()} cannot be edited here.");
        text = Normalize(text);
        if (text == row.Value) return null;

        string name = row.Name.Trim();
        string? value = text.Length == 0 && row.RemoveWhenEmpty ? null : text;
        if (value is not null && row.IsSize && !(row.AllowsExpression && RdlExpression.IsExpression(value)))
        {
            if (!RdlSize.TryParse(value, out RdlSize size)) return Refuse($"{name}: \"{value}\" is not a size (1.5in, 2cm, 10mm, 12pt).");
            if (size.Value < 0) return Refuse($"{name}: a size cannot be negative.");
            if (SelectedPart is { } sized && TooSmallFor(sized, name, size) is { } tooSmall) return Refuse(tooSmall);
        }
        if (value is not null && row.IsColor && !RdlExpression.IsExpression(value) && !StyleSuggestions.IsColor(value))
            return Refuse($"{name}: \"{value}\" is not a color (a name such as SteelBlue, #RRGGBB, or #AARRGGBB for a transparent one).");
        if (value is not null && row.Choices is { } choices && !(row.AllowsExpression && RdlExpression.IsExpression(value)))
        {
            if (choices.FirstOrDefault(c => string.Equals(c, value, StringComparison.OrdinalIgnoreCase)) is not { } choice)
                return Refuse($"{name}: {string.Join(" or ", choices)}.");
            value = choice;
        }
        if (value is not null && row.IsCount && (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int count) || count < 1))
            return Refuse($"{name}: a whole number from 1.");

        if (row.Set is { } set) return set(value ?? string.Empty);
        List<RdlChange> changes = row.Targets.Select(target => RdlChange.SetProperty(target, row.Path!, value)).OfType<RdlChange>().ToList();
        if (changes.Count == 0) return null;
        string title = $"{name} of {SelectionTitle()}";
        if (_selection.Count > 0 && row.Path is "Top" or "Left" or "Width" or "Height")
        {
            DoPlaced(row.Targets, title, changes);
            return null;
        }
        Do(new DesignEdit(title, changes));
        if (SelectedPart is not null) Status += FitNote();
        return null;
    }

    /// <summary>Sets <see cref="ExpressionDraft"/> as the text of <see cref="SelectedExpression"/>.</summary>
    public string? ApplyExpressionDraft()
    {
        if (SelectedSlot is { } slot) return ApplySlot(slot, Normalize(ExpressionDraft));
        if (Document is null || SelectedExpression is not { } use) return Refuse("Select an expression first.");
        string text = Normalize(ExpressionDraft);
        RdlChange? change = RdlChange.SetText(use.Element, text);
        if (change is null) return null;
        string property = use.Property[(use.Property.LastIndexOf('/') + 1)..];
        Do(new DesignEdit($"{property} of {use.Owner?.Name ?? "the report"}", [change]));
        return null;
    }

    /// <summary>Puts the expression's own text back in the editor.</summary>
    public void ResetExpressionDraft() => ExpressionDraft = SelectedSlot?.Text ?? SelectedExpression?.Text ?? string.Empty;

    public void Undo()
    {
        if (History.Undo() is not { } edit) return;
        AfterEdit();
        Status = $"Undone: {edit.Title}.";
    }

    public void Redo()
    {
        if (History.Redo() is not { } edit) return;
        AfterEdit();
        Status = $"Done again: {edit.Title}.";
    }

    /// <summary>
    /// Writes the design shown into its AxReport file: that design's RDL, and the pictures it embeds the report has not
    /// (the build takes them from the report element); nothing else changes. Refused, with the reason in
    /// <see cref="Status"/>, when the model is not customizable, the file changed on disk since it was read, or the
    /// edits break the RDL schema; written, the file is read back and put back as it was if anything differs.
    /// </summary>
    public async Task<bool> SaveAsync(CancellationToken cancellationToken = default)
    {
        SaveErrors.Clear();
        if (Document is null || Report is not { } report || SelectedDesign is not { } design) return false;
        if (!HasUnsavedChanges)
        {
            Status = "Nothing to save.";
            return true;
        }
        if (SaveBlocker is { } blocker)
        {
            Status = $"Not saved: {blocker}";
            return false;
        }

        string title = $"{report.Name} / {design.Name}";
        using ActivityTracker.Activity activity = Activities.Begin($"Saving {title}...");
        IsSaving = true;
        try
        {
            string path = report.FilePath;
            if (FileStamp.Of(path) != _fileStamp)
            {
                Status = $"Not saved: {path} changed on disk since it was read (saved in Visual Studio?). Reopening it shows " +
                         "that version and drops these edits.";
                return false;
            }

            string rdl = Document.ToText();
            activity.Text = $"Saving {title}: checking the RDL schema...";
            if (await SchemaBrokenAsync(rdl, cancellationToken) is { } broken)
            {
                Status = $"Not saved: {broken}";
                return false;
            }

            activity.Text = $"Saving {title}: writing {Path.GetFileName(path)}...";
            (AxReportFile written, string? problem) = await WriteCheckedAsync(path, design.Name, rdl, text => AxReportDesignText.Replace(text, design.Name, rdl), cancellationToken);
            if (problem is not null)
            {
                Status = $"Not saved: {problem}";
                return false;
            }

            _file = written;
            _fileStamp = FileStamp.Of(path);
            _savedTexts[design.Name] = rdl;
            _openedText = rdl;
            History.MarkSaved();
            HasUnsavedChanges = false;
            EditVersion++;
            Status = $"Saved {title} in {path}.";
            return true;
        }
        catch (EngineException ex)
        {
            Status = $"Not saved: the RDL schema could not be checked: {ex.Message}";
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or InvalidOperationException)
        {
            Status = $"Not saved: {ex.Message}";
            return false;
        }
        finally
        {
            IsSaving = false;
        }
    }

    /// <summary>The surface's grid: moved and resized edges land on 1/32 in.</summary>
    public const double Snap = 1.0 / 32;

    /// <summary>The smallest width or height a resize leaves.</summary>
    public const double MinimumSize = 1.0 / 16;

    /// <summary>
    /// Moves and resizes an item placed on its own (not in a tablix cell), by deltas in inches from its Top, Left,
    /// Width and Height: one undo step. Each value changed is snapped to <see cref="Snap"/> and written in the unit the
    /// item already uses (inches for a missing one). A line is only moved. A band the item reaches past grows to hold it.
    /// Returns why it was refused, or null.
    /// </summary>
    public string? Place(RdlReportItem item, double left, double top, double width = 0, double height = 0) =>
        Place([item], left, top, width, height);

    /// <summary>
    /// Moves and resizes several items placed on their own by the same deltas, as one undo step (see the one-item <c>Place</c>);
    /// <paramref name="snap"/> false: the deltas as given (a mouse drag snapped already, <see cref="SnapGuides"/>).
    /// </summary>
    public string? Place(IReadOnlyList<RdlReportItem> items, double left, double top, double width = 0, double height = 0, bool snap = true)
    {
        if (Document is null || items.Count == 0) return Refuse("Select an item on the design first.");
        var boxes = new List<LayoutBox>();
        foreach (RdlReportItem item in items)
        {
            if (Layout?.Find(item) is not { } box) return Refuse("Select an item on the design first.");
            if (box.InCell) return Refuse($"{item.Name} fills its tablix cell: size the row or the column instead.");
            boxes.Add(box);
        }

        var changes = new List<RdlChange>();
        foreach (LayoutBox box in boxes)
            changes.AddRange(box.Item.Kind == "Tablix" ? TablixPlaceChanges(box, left, top, width, height, snap) : PlaceChanges(box, left, top, width, height, snap));
        if (changes.Count == 0) return null;

        string what = items.Count == 1 ? items[0].Name : $"{items.Count} items";
        DoPlaced(Elements(boxes), $"{(width != 0 || height != 0 ? "Size" : "Position")} of {what}", changes);
        return null;
    }

    // The changes moving and sizing one box by deltas in inches: each value snapped to the grid (or kept as computed),
    // written in the unit the item uses; a line only moves.
    private static IEnumerable<RdlChange> PlaceChanges(LayoutBox box, double left, double top, double width, double height, bool snap)
    {
        RdlReportItem item = box.Item;
        RdlChange? Shift(string name, string? current, double delta, double minimum)
        {
            if (Math.Abs(delta) < 1e-9) return null;
            RdlSize.TryParse(current ?? "0in", out RdlSize size);
            double inches = size.Inches + delta;
            return RdlChange.SetProperty(item.Element, name, Format(Math.Max(minimum, snap ? Math.Round(inches / Snap) * Snap : inches), size.Unit));
        }
        var changes = new List<RdlChange?> { Shift("Left", item.Left, left, 0), Shift("Top", item.Top, top, 0) };
        if (!box.IsLine) changes.AddRange([Shift("Width", item.Width, width, MinimumSize), Shift("Height", item.Height, height, MinimumSize)]);
        return changes.OfType<RdlChange>();
    }

    // One undo step for items moved or sized and the bands that grow to hold them; the status says the item's change, then what grew.
    private void DoPlaced(IReadOnlyCollection<XmlElement> items, string title, List<RdlChange> changes)
    {
        RdlChange last = changes[^1];
        string grown = Grow(changes, items);
        Do(new DesignEdit(title, changes));
        Status = $"{title}: {Describe(last)}.{grown}";
    }

    private static List<XmlElement> Elements(IEnumerable<LayoutBox> boxes) => [.. boxes.Select(b => b.Item.Element)];

    private static bool Inside(LayoutRect rect, LayoutRect band) =>
        rect.X >= band.X - 1e-6 && rect.Y >= band.Y - 1e-6 && rect.Right <= band.Right + 1e-6 && rect.Bottom <= band.Bottom + 1e-6;

    private static string Format(double inches, string? unit) => SizeText.Format(inches, unit);

    private string Refuse(string reason)
    {
        Status = reason;
        return reason;
    }

    private void Do(DesignEdit edit)
    {
        History.Record(edit);
        AfterEdit();
        Status = $"{edit.Title}: {Describe(edit.Changes[^1])}.";
    }

    /// <summary>What depends on the RDL, read again after an edit, undo or redo: layout, expressions, usage, the item's panels.</summary>
    private void AfterEdit()
    {
        if (Document is null) return;
        if (Section is { } section) Layout = DesignLayout.Build(section);
        _styles = null;
        _uses = Document.Expressions().ToList();
        CountUses();
        OnSelectedDataChanged(SelectedData);
        RefreshOutline(Document);
        OutlineSearch.TreeChanged();
        ShowSelectionAfterEdit();

        HasUnsavedChanges = History.IsDirty;
        EditVersion++;
        DisplayVersion++;
        if (ShowLabelText) _ = RefreshLabelsAsync();         // a label just typed
    }

    /// <summary>The expression editor follows the expression chosen: its text, and what can be inserted in it.</summary>
    private void FillExpressionEditor(RdlExpressionUse? use)
    {
        ExpressionDraft = use?.Text ?? string.Empty;
        OnPropertyChanged(nameof(IsDraftChanged));          // the same text as before: the draft did not change, the expression did
        InsertableFields.Clear();
        InsertableParameters.Clear();
        if (use is not null) FillInsertables(use.DataSetName ?? _onlyDataSet);
    }

    // What the editor offers to insert: the fields of the dataset in scope first (bare), the others with First(); the parameters.
    private void FillInsertables(string? dataSet)
    {
        InsertableFields.Clear();
        InsertableParameters.Clear();
        IEnumerable<DataNode> folders = Data.Where(f => f.Kind == DataNodeKind.Folder && f.DataSet is not null);
        foreach (DataNode folder in folders.OrderBy(f => IsScope(f, dataSet) ? 0 : 1))
            foreach (DataNode field in folder.Children) InsertableFields.Add(FieldText(folder, field, dataSet));
        foreach (DataNode parameter in _parameterNodes.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase))
            InsertableParameters.Add($"Parameters!{parameter.Name}.Value");
        ScopeReference(dataSet);
    }

    /// <summary>The text of a label id (<c>@SYS7149</c>, <c>@File:Id</c>) in the label language, for the label picker; null when unknown.</summary>
    public async Task<string?> LabelTextAsync(string labelId)
    {
        if (string.IsNullOrWhiteSpace(labelId) || string.IsNullOrEmpty(PackagesFolder)) return null;
        IReadOnlyDictionary<string, string?> texts = await _labels.ReadAsync(PackagesFolder, LabelLanguage, [labelId.Trim()]);
        return texts.Values.FirstOrDefault();
    }

    // Why the report cannot be saved in place: its model is Microsoft's (Customization DoNotAllow) or unknown.
    private static string? WhyNotSaved(ReportEntry report)
    {
        ModelDescriptor? model = DescriptorOf(report);
        if (model is null) return $"the descriptor of the model {report.Model} could not be read.";
        return model.IsCustomizable
            ? null
            : $"{report.Model} is not a model you can change (Customization: {model.Customization}): edits can be previewed, not saved. " +
              "Duplicate the report into one of your models to change it.";
    }

    // Why the edits cannot be written: the schema errors they add to those the design had (all in SaveErrors); null when none.
    private async Task<string?> SchemaBrokenAsync(string rdl, CancellationToken cancellationToken)
    {
        if (ValidateRdl is not { } validate) return null;
        ValidateResponse before = await validate(_openedText ?? string.Empty, cancellationToken);
        ValidateResponse after = await validate(rdl, cancellationToken);
        var known = before.Errors.Select(WithoutPosition).ToHashSet(StringComparer.Ordinal);
        List<string> added = after.Errors.Where(e => !known.Contains(WithoutPosition(e))).ToList();
        if (added.Count == 0) return null;
        foreach (string error in added) SaveErrors.Add(error);
        return $"the edits break the RDL schema: {added[0]}" + (added.Count > 1 ? $" (and {added.Count - 1} more)" : string.Empty);
    }

    // The report file written (its text changed, then the pictures the design embeds added to the report's), then read
    // back; put back as it was, with the reason, when a design other than designName changed, or that one is not the RDL written.
    private async Task<(AxReportFile Written, string? Problem)> WriteCheckedAsync(string path, string designName, string rdl, Func<string, string> change, CancellationToken cancellationToken)
    {
        IReadOnlyList<RdlEmbeddedImage> images = Document?.EmbeddedImages ?? [];
        byte[] original = await File.ReadAllBytesAsync(path, cancellationToken);
        AxReportFile written = await Task.Run(() =>
        {
            AxReportDesignText.Rewrite(path, text => AxReportDesignText.AddImages(change(text), images));
            return AxReportFile.Read(path);
        }, CancellationToken.None);
        if (WrittenAsExpected(written, designName, rdl) is not { } problem) return (written, null);
        await File.WriteAllBytesAsync(path, original, CancellationToken.None);
        return (written, $"{problem} The file was put back as it was.");
    }

    // What differs from what was meant to be written, read back from the file; null when nothing does.
    private string? WrittenAsExpected(AxReportFile written, string designName, string rdl)
    {
        AxReportDesignEntry? saved = written.Designs.FirstOrDefault(d => string.Equals(d.Name, designName, StringComparison.OrdinalIgnoreCase));
        if (saved?.Text != rdl) return $"read back, the design {designName} is not what was written.";
        if (_file is null) return null;
        foreach (AxReportDesignEntry before in _file.Designs.Where(d => !string.Equals(d.Name, designName, StringComparison.OrdinalIgnoreCase)))
        {
            if (written.Designs.FirstOrDefault(d => d.Name == before.Name)?.Text != before.Text)
                return $"read back, the design {before.Name} changed too.";
        }
        if (written.DataSets.Count != _file.DataSets.Count || written.Parameters.Count != _file.Parameters.Count)
            return "read back, the datasets or parameters changed.";
        if (!written.EmbeddedImages.Take(_file.EmbeddedImages.Count).Select(i => (i.Name, i.Base64Data)).SequenceEqual(_file.EmbeddedImages.Select(i => (i.Name, i.Base64Data))))
            return "read back, the report's embedded images changed.";
        return null;
    }

    private static string Describe(RdlChange change) =>
        change.NewText is null ? "removed" : change.OldText is null ? $"set to \"{Shorten(change.NewText)}\"" : $"\"{Shorten(change.NewText)}\"";

    private static string Shorten(string text) => text.Length <= 60 ? text : text[..57] + "...";

    // A line break typed in a text box is CRLF; the design's own are LF.
    private static string Normalize(string text) => text.Replace("\r\n", "\n");

    // "(line 12, 5) message" -> "message": the same error moves when lines are added above it.
    private static string WithoutPosition(string error) =>
        error.StartsWith("(line ", StringComparison.Ordinal) && error.IndexOf(") ", StringComparison.Ordinal) is int end and > 0
            ? error[(end + 2)..]
            : error;
}

/// <summary>When a file was last written and its length: a file saved by someone else since has another.</summary>
public readonly record struct FileStamp(DateTime WrittenUtc, long Length)
{
    public static FileStamp Of(string path)
    {
        var info = new FileInfo(path);
        return new FileStamp(info.LastWriteTimeUtc, info.Length);
    }
}

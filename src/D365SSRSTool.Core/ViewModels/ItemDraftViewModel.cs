using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>A line of the new item's dialog: something it asks for, what it can be, and what it is.</summary>
public sealed partial class ItemInputChoice(ItemInput input, string label, string toolTip) : ObservableObject
{
    public ItemInput Input { get; } = input;

    public string Label { get; } = label;

    public string ToolTip { get; } = toolTip;

    /// <summary>Anything can be typed; a type, a source or a sizing is one of the list.</summary>
    public bool IsEditable => Input is not (ItemInput.Type or ItemInput.Source or ItemInput.Sizing or ItemInput.MimeType);

    /// <summary>Asked for: false when another choice leaves it without a meaning (the MIME type of an image no field holds).</summary>
    [ObservableProperty]
    public partial bool IsAsked { get; set; } = true;

    /// <summary>A file can be picked for it (an image to embed).</summary>
    [ObservableProperty]
    public partial bool TakesFile { get; set; }

    public ObservableCollection<string> Choices { get; } = [];

    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;
}

/// <summary>
/// The dialog of an item picked in Add (<see cref="DesignViewModel.ItemRequested"/>): its name, its dataset and what it
/// shows; <see cref="Add"/> puts it into the design (<c>DesignViewModel.AddItem</c>).
/// </summary>
public sealed partial class ItemDraftViewModel : ObservableObject
{
    private readonly DesignViewModel _design;
    private readonly ItemDraft _draft;

    public ItemDraftViewModel(DesignViewModel design, ItemDraft draft)
    {
        _design = design;
        _draft = draft;
        Name = draft.Name;
        foreach (ItemInput input in draft.Kind.Inputs)
        {
            var choice = new ItemInputChoice(input, DesignViewModel.InputLabel(draft.Kind, input), Hint(draft.Kind, input));
            choice.PropertyChanged += Input_PropertyChanged;
            Inputs.Add(choice);
        }
        DataSet = draft.DataSets.FirstOrDefault();
        if (DataSet is null) Fill();
    }

    public string Title => $"New {_draft.Kind.Name.ToLowerInvariant()}";

    /// <summary>What is added, and where.</summary>
    public string Where => $"{char.ToUpperInvariant(_draft.Kind.Phrase[0])}{_draft.Kind.Phrase[1..]} in {_draft.Where}{Says(_draft.Kind)}";

    [ObservableProperty]
    public partial string Name { get; set; }

    /// <summary>The datasets it can read; the choice is shown when there are several.</summary>
    public IReadOnlyList<string> DataSets => _draft.DataSets;

    public bool ReadsData => DataSets.Count > 0;

    public bool CanChooseDataSet => DataSets.Count > 1;

    [ObservableProperty]
    public partial string? DataSet { get; set; }

    public ObservableCollection<ItemInputChoice> Inputs { get; } = [];

    /// <summary>Why the last <see cref="Add"/> was refused; null when it was not.</summary>
    [ObservableProperty]
    public partial string? Outcome { get; private set; }

    /// <summary>Adds the item as set; false, with <see cref="Outcome"/> saying why, when refused.</summary>
    public bool Add()
    {
        Outcome = _design.AddItem(_draft, Name, DataSet, Inputs.ToDictionary(i => i.Input, i => i.Text));
        return Outcome is null;
    }

    partial void OnDataSetChanged(string? value) => Fill();

    // What each input can be on the dataset chosen; a type picked stays.
    private void Fill()
    {
        foreach (ItemInputChoice input in Inputs)
        {
            if (input is { Input: ItemInput.Type or ItemInput.Title, Text.Length: > 0 }) continue;
            if (input.Input == ItemInput.Picture) continue;          // filled by the source
            Offer(input, _design.InputChoices(_draft, input.Input, DataSet));
        }
    }

    private static void Offer(ItemInputChoice input, (IReadOnlyList<string> Choices, string Text) offered)
    {
        input.Choices.Clear();
        foreach (string choice in offered.Choices) input.Choices.Add(choice);
        input.Text = offered.Text;
    }

    private ItemInputChoice? Input(ItemInput input) => Inputs.FirstOrDefault(i => i.Input == input);

    // A report chosen for a subreport: its designs are listed, the first taken. A source chosen for an image: what it can show.
    private void Input_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ItemInputChoice.Text) || sender is not ItemInputChoice changed) return;
        if (changed.Input == ItemInput.Report && Input(ItemInput.Design) is { } design)
        {
            IReadOnlyList<string> names = _design.SubreportDesigns(changed.Text);
            Offer(design, (names, names.FirstOrDefault() ?? string.Empty));
        }
        if (changed.Input == ItemInput.Source && Input(ItemInput.Picture) is { } picture && Input(ItemInput.MimeType) is { } type)
        {
            Offer(picture, _design.ImageChoices(_draft, changed.Text));
            picture.TakesFile = changed.Text == "Embedded";
            type.IsAsked = changed.Text == "Database";
        }
    }

    private static string Says(AddableKind kind) => kind.Name switch
    {
        "Matrix" => ": a row for each value of one field, a column for each value of another, a figure where they meet.",
        "List" => ": a rectangle repeated down the page; add items into it.",
        "Chart" => ": a point for each value of the category, a series for each value of the series.",
        "Data bar" => ": one bar, as long as its value; in a tablix, its rows share one scale.",
        "Sparkline" => ": a small chart without axes.",
        "Gauge" => ": a value on a ring, from its minimum to its maximum.",
        "Indicator" => ": an icon for the third of its range the value is in.",
        "Subreport" => ": another report. The parameters both reports have are passed by name.",
        "Image" => ": a picture put in the report, in a field of its data, or at an address.",
        _ => ".",
    };

    private static string Hint(AddableKind kind, ItemInput input) => input switch
    {
        ItemInput.Type => kind.Name == "Indicator" ? "The icons: low, middle and high." : "How the values are drawn.",
        ItemInput.Rows => "A field, or any expression: one row for each of its values.",
        ItemInput.Columns => "A field, or any expression: one column for each of its values.",
        ItemInput.GroupBy => "A field, or any expression: the rectangle comes once for each of its values. Empty: once for each row of data.",
        ItemInput.Category => "A field, or any expression: one point for each of its values.",
        ItemInput.Series => "A field, or any expression: one series for each of its values. Empty: a single series.",
        ItemInput.Value => "An aggregate of a field (=Sum(...), =Count(...), =Avg(...)), or any expression; a field's name alone is summed, or counted when it is no number.",
        ItemInput.Minimum => kind.Name == "Indicator" ? "Where the range starts; a value outside it shows no icon. Empty, in a tablix: the lowest value of its rows." : "Where the scale starts: a number or an expression.",
        ItemInput.Maximum => kind.Name == "Indicator" ? "Where the range ends; a value outside it shows no icon. Empty, in a tablix: the highest value of its rows." : "Where the scale ends: a number or an expression.",
        ItemInput.Title => "Shown above the chart; empty: no title. A label works too: =Labels!@SYS7576.",
        ItemInput.Report => "A report of the packages folder.",
        ItemInput.Source => "Embedded: a file, copied into the report. Database: a field that holds the picture, as the company logo of D365's documents. External: an address the report server reads when it prints.",
        ItemInput.Picture => "Embedded: an image already in the report, or the path of a file (PNG, JPEG, GIF, BMP). Database: a field. External: an address (https://...). An expression works for all three.",
        ItemInput.MimeType => "What kind of picture the field holds. Microsoft's reports say image/bmp for the company logo.",
        ItemInput.Sizing => "FitProportional: as large as its box allows, undistorted. Fit: stretched to the box. AutoSize: the box grows to the picture. Clip: its real size, cut at the box.",
        _ => "Its precision design.",
    };
}

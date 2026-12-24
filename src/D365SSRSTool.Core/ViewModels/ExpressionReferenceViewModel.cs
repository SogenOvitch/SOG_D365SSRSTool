using CommunityToolkit.Mvvm.ComponentModel;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// The reference beside the expression editor: the categories of the SSRS expression dialog, the items of the one
/// picked (or of all, matching <see cref="Search"/>), and the syntax and description of the item picked.
/// Built on the first <see cref="LoadAsync"/>, off the UI thread (Visual Studio's help texts are read then); those of
/// the report shown (<see cref="OfReport"/>, its data, and <see cref="Links"/>) are read again at each <see cref="ReportChanged"/>.
/// </summary>
public sealed partial class ExpressionReferenceViewModel : ObservableObject
{
    private readonly Func<IReadOnlyList<ExpressionCategory>> _build;
    private IReadOnlyList<ExpressionCategory>? _fixed;
    private Task? _loading;

    public ExpressionReferenceViewModel()
        : this(BuildFromVisualStudio)
    {
    }

    public ExpressionReferenceViewModel(Func<IReadOnlyList<ExpressionCategory>> build) => _build = build;

    [ObservableProperty] public partial IReadOnlyList<ExpressionCategory> Categories { get; private set; } = [];
    [ObservableProperty] public partial ExpressionCategory? SelectedCategory { get; set; }
    [ObservableProperty] public partial IReadOnlyList<ExpressionItem> Items { get; private set; } = [];
    [ObservableProperty] public partial ExpressionItem? SelectedItem { get; set; }

    /// <summary>Filters every category's items by name, function or description; empty shows the category picked.</summary>
    [ObservableProperty] public partial string Search { get; set; } = "";

    /// <summary>Why there are no descriptions, when Visual Studio's report designer could not be read.</summary>
    [ObservableProperty] public partial string? Note { get; private set; }

    /// <summary>The report's own categories (parameters, fields, datasets, variables), listed after the built-in fields; null: none.</summary>
    public Func<IReadOnlyList<ExpressionCategory>>? OfReport { get; init; }

    /// <summary>The links to D365's forms, listed last; null: none.</summary>
    public Func<ExpressionCategory>? Links { get; init; }

    /// <summary>The values of the property edited (<see cref="ExpressionCategory.IsValues"/>), listed first; null when it takes any.</summary>
    public Func<ExpressionCategory?>? OfProperty { get; init; }

    private string? _chosen;                        // the category the user last picked, the property's values aside

    public Task LoadAsync() => _loading ??= LoadCoreAsync();

    private async Task LoadCoreAsync()
    {
        _fixed = await Task.Run(_build);
        Compose();
        SelectedCategory = Categories.FirstOrDefault(c => c.IsValues) ?? Categories.FirstOrDefault(c => c.Name == "Text") ?? Categories.FirstOrDefault();
    }

    /// <summary>Another report, or an expression on another dataset: its categories are read again, the choice kept by name.</summary>
    /// <param name="ofProperty">Another property is edited: its values, when it has a list, are what is shown.</param>
    public void ReportChanged(bool ofProperty = false)
    {
        if (_fixed is null) return;                 // the editor was never opened
        (string? category, string? item) = (SelectedCategory?.Title, SelectedItem?.Name);
        Compose();
        SelectedCategory = (ofProperty ? Categories.FirstOrDefault(c => c.IsValues) : null)
                           ?? Categories.FirstOrDefault(c => c.Title == category) ?? Categories.FirstOrDefault(c => c.Title == _chosen)
                           ?? Categories.FirstOrDefault(c => c.Name == "Text") ?? Categories.FirstOrDefault();
        Refresh();
        SelectedItem = Items.FirstOrDefault(i => i.Name == item) ?? SelectedItem;
    }

    // As the dialog orders them: the property's values, constants and built-in fields, the report's own, operators and functions.
    private void Compose()
    {
        IReadOnlyList<ExpressionCategory> known = _fixed ?? [];
        int before = known.TakeWhile(c => c.Group.Length == 0).Count();
        Categories = [.. OfProperty?.Invoke() is { } values ? [values] : Array.Empty<ExpressionCategory>(), .. known.Take(before), .. OfReport?.Invoke() ?? [], .. known.Skip(before), .. Links is { } links ? [links()] : Array.Empty<ExpressionCategory>()];
    }

    private static string? _note;

    private static IReadOnlyList<ExpressionCategory> BuildFromVisualStudio()
    {
        IReadOnlyDictionary<string, string> texts = ReportDesignerHelpText.Load(out _note);
        return ExpressionReference.Build(key => texts.TryGetValue(key, out string? text) ? text : null);
    }

    partial void OnCategoriesChanged(IReadOnlyList<ExpressionCategory> value) => Note = _note;

    partial void OnSelectedCategoryChanged(ExpressionCategory? value)
    {
        if (value is { IsValues: false }) _chosen = value.Title;
        Refresh();
    }

    partial void OnSearchChanged(string value) => Refresh();

    private void Refresh()
    {
        string search = Search.Trim();
        Items = search.Length == 0
            ? SelectedCategory?.Items ?? []
            : Categories.SelectMany(c => c.Items)
                        .Where(i => i.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                                    || i.Syntax.Split('(')[0].Contains(search, StringComparison.OrdinalIgnoreCase)     // not its arguments
                                    || i.Description.Contains(search, StringComparison.OrdinalIgnoreCase))
                        .DistinctBy(i => (i.Name, i.Syntax))
                        .OrderBy(i => !i.Name.StartsWith(search, StringComparison.OrdinalIgnoreCase))
                        .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList();
        SelectedItem = Items.FirstOrDefault();
    }
}

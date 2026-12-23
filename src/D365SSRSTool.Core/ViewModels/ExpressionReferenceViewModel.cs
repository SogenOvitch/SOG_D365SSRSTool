using CommunityToolkit.Mvvm.ComponentModel;
using D365SSRSTool.Core.Design;

namespace D365SSRSTool.Core.ViewModels;

/// <summary>
/// The reference beside the expression editor: the categories of the SSRS expression dialog, the items of the one
/// picked (or of all, matching <see cref="Search"/>), and the syntax and description of the item picked.
/// Built on the first <see cref="LoadAsync"/>, off the UI thread (Visual Studio's help texts are read then).
/// </summary>
public sealed partial class ExpressionReferenceViewModel : ObservableObject
{
    private readonly Func<IReadOnlyList<ExpressionCategory>> _build;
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

    /// <summary>Filters every category's items by name or description; empty shows the category picked.</summary>
    [ObservableProperty] public partial string Search { get; set; } = "";

    /// <summary>Why there are no descriptions, when Visual Studio's report designer could not be read.</summary>
    [ObservableProperty] public partial string? Note { get; private set; }

    public Task LoadAsync() => _loading ??= LoadCoreAsync();

    private async Task LoadCoreAsync()
    {
        Categories = await Task.Run(_build);
        SelectedCategory = Categories.FirstOrDefault(c => c.Name == "Text") ?? Categories.FirstOrDefault();
    }

    private static string? _note;

    private static IReadOnlyList<ExpressionCategory> BuildFromVisualStudio()
    {
        IReadOnlyDictionary<string, string> texts = ReportDesignerHelpText.Load(out _note);
        return ExpressionReference.Build(key => texts.TryGetValue(key, out string? text) ? text : null);
    }

    partial void OnCategoriesChanged(IReadOnlyList<ExpressionCategory> value) => Note = _note;

    partial void OnSelectedCategoryChanged(ExpressionCategory? value) => Refresh();

    partial void OnSearchChanged(string value) => Refresh();

    private void Refresh()
    {
        string search = Search.Trim();
        Items = search.Length == 0
            ? SelectedCategory?.Items ?? []
            : Categories.SelectMany(c => c.Items)
                        .Where(i => i.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                                    || i.Description.Contains(search, StringComparison.OrdinalIgnoreCase))
                        .DistinctBy(i => (i.Name, i.Syntax))
                        .OrderBy(i => !i.Name.StartsWith(search, StringComparison.OrdinalIgnoreCase))
                        .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList();
        SelectedItem = Items.FirstOrDefault();
    }
}
